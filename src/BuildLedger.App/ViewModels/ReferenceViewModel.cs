using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

/// <summary>A picture shown in a reference window (pixel size when known, for the first window size).</summary>
public sealed record RefPicture(string Path, string Title, string? AssetId = null, int Width = 0, int Height = 0);

/// <summary>A line of an entry's spec sheet, as the reference sheet shows it.</summary>
public sealed record RefField(string Label, string Value);

/// <summary>
/// A floating reference window: pictures to keep in view while working elsewhere (zoom, flip, grey, always on top),
/// and, for an entry, its sheet: the picture on top, the fields, the notes.
/// </summary>
public sealed partial class ReferenceViewModel : ObservableObject, IDisposable
{
    static Ledger Ledger => AppServices.Ledger;

    readonly DispatcherTimer _refresh;
    /// <summary>The pictures are the entry's own and follow it (an entry pulled out), not a fixed set.</summary>
    readonly bool _followEntry;
    BitmapSource? _original;
    int _loadVersion;

    public ReferenceViewModel(IReadOnlyList<RefPicture> pictures, int index, string title, string? entryId, bool followEntry, bool showSheet)
    {
        foreach (var p in pictures) Pictures.Add(p);
        this.index = Math.Clamp(index, 0, Math.Max(0, pictures.Count - 1));
        this.title = title;
        EntryId = entryId;
        _followEntry = followEntry;
        MdContext = new MarkdownContext
        {
            LinkExists = t => Ledger.ResolveLink(t, ProjectId) != null,
            OpenLink = t =>
            {
                _ = AppServices.Main.OpenLinkAsync(t, ProjectId);
                if (System.Windows.Application.Current.MainWindow is MainWindow w) w.BringToFront();
            },
            ResolveImage = t => Pictures.FirstOrDefault(p => string.Equals(Path.GetFileName(p.Path), Path.GetFileName(t.Replace('/', Path.DirectorySeparatorChar)), StringComparison.OrdinalIgnoreCase))?.Path,
        };
        isTopmost = AppServices.Settings.ReferenceOnTop;
        showStrip = AppServices.Settings.ReferenceStrip;
        _refresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        _refresh.Tick += (_, _) =>
        {
            _refresh.Stop();
            Refresh();
        };
        if (entryId != null)
        {
            LoadSheet();
            AppServices.LedgerChanged += OnLedgerChanged;
        }
        isSheet = showSheet && HasEntry || Pictures.Count == 0;
        Pictures.CollectionChanged += (_, _) => PicturesChanged();
        _ = LoadAsync();
    }

    // ---- pictures ------------------------------------------------------------------------

    public ObservableCollection<RefPicture> Pictures { get; } = [];
    [ObservableProperty] int index;
    [ObservableProperty] BitmapSource? image;
    [ObservableProperty] bool isLoading;
    [ObservableProperty] bool failed;
    [ObservableProperty] bool isFlipped;
    [ObservableProperty] bool isGrayscale;
    [ObservableProperty] bool showStrip;

    public RefPicture? Current => Index >= 0 && Index < Pictures.Count ? Pictures[Index] : null;
    public bool HasPictures => Pictures.Count > 0;
    public bool HasMany => Pictures.Count > 1;
    public string Counter => Pictures.Count == 0 ? "" : $"{Index + 1} / {Pictures.Count}";
    /// <summary>The strip of the other pictures, when there are some and it is switched on.</summary>
    public bool IsStripShown => ShowStrip && HasMany && !IsSheet;

    // ---- window --------------------------------------------------------------------------

    [ObservableProperty] string title;
    [ObservableProperty] bool isTopmost;
    [ObservableProperty] double windowOpacity = 1;
    /// <summary>Showing the entry sheet (true) or the picture (false).</summary>
    [ObservableProperty] bool isSheet;

    public string WindowTitle => IsSheet || Current == null ? Title : $"{Current.Title} — {Title}";
    public string Caption => IsSheet || Current == null ? Title : Current.Title;

    // ---- entry sheet ---------------------------------------------------------------------

    public string? EntryId { get; }
    public bool HasEntry => EntryId != null;
    /// <summary>For [[links]] and pictures in the notes.</summary>
    public MarkdownContext MdContext { get; }
    string? ProjectId => EntryId == null ? null : Ledger.GetEntry(EntryId)?.ProjectId;
    [ObservableProperty] string kindLabel = "";
    [ObservableProperty] string kindGlyph = "";
    [ObservableProperty] string kindColor = "";
    [ObservableProperty] string summary = "";
    [ObservableProperty] string status = "";
    [ObservableProperty] string notes = "";
    [ObservableProperty] bool isGone;
    public ObservableCollection<RefField> Fields { get; } = [];
    public bool HasFields => Fields.Count > 0;
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    partial void OnIndexChanged(int value)
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(Counter));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(Caption));
        _ = LoadAsync();
    }

    partial void OnIsSheetChanged(bool value)
    {
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(Caption));
        OnPropertyChanged(nameof(IsStripShown));
    }

    partial void OnTitleChanged(string value)
    {
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(Caption));
    }

    partial void OnNotesChanged(string value) => OnPropertyChanged(nameof(HasNotes));
    partial void OnIsGrayscaleChanged(bool value) => ApplyLook();

    partial void OnShowStripChanged(bool value)
    {
        AppServices.Settings.ReferenceStrip = value;
        AppServices.SaveSettingsSoon();
        OnPropertyChanged(nameof(IsStripShown));
    }

    partial void OnIsTopmostChanged(bool value)
    {
        AppServices.Settings.ReferenceOnTop = value;
        AppServices.SaveSettingsSoon();
    }

    void PicturesChanged()
    {
        OnPropertyChanged(nameof(HasPictures));
        OnPropertyChanged(nameof(HasMany));
        OnPropertyChanged(nameof(Counter));
        OnPropertyChanged(nameof(IsStripShown));
    }

    async Task LoadAsync()
    {
        int version = ++_loadVersion;
        var pic = Current;
        if (pic == null)
        {
            _original = null;
            Image = null;
            IsLoading = false;
            return;
        }
        IsLoading = true;
        Failed = false;
        var bmp = await Task.Run(() => ImageIO.Load(pic.Path, 4096));
        if (version != _loadVersion) return;
        IsLoading = false;
        _original = bmp;
        Failed = bmp == null;
        ApplyLook();
    }

    /// <summary>Grey shows the values only (handy to check a drawing's light and dark).</summary>
    void ApplyLook()
    {
        if (_original == null)
        {
            Image = null;
            return;
        }
        if (!IsGrayscale)
        {
            Image = _original;
            return;
        }
        var gray = new FormatConvertedBitmap(_original, PixelFormats.Gray8, null, 0);
        gray.Freeze();
        Image = gray;
    }

    // ---- commands ------------------------------------------------------------------------

    [RelayCommand]
    void Next()
    {
        if (Pictures.Count > 1) Index = (Index + 1) % Pictures.Count;
    }

    [RelayCommand]
    void Prev()
    {
        if (Pictures.Count > 1) Index = (Index - 1 + Pictures.Count) % Pictures.Count;
    }

    /// <summary>Shows a picture (from the strip or the sheet) in the picture view.</summary>
    [RelayCommand]
    void Show(RefPicture? p)
    {
        if (p == null) return;
        int i = Pictures.IndexOf(p);
        if (i >= 0) Index = i;
        IsSheet = false;
    }

    /// <summary>Switches the picture on top of the sheet without leaving it.</summary>
    [RelayCommand]
    void Pick(RefPicture? p)
    {
        if (p == null) return;
        int i = Pictures.IndexOf(p);
        if (i >= 0) Index = i;
    }

    [RelayCommand] void ToggleSheet() { if (HasEntry) IsSheet = !IsSheet; }
    [RelayCommand] void ToggleFlip() => IsFlipped = !IsFlipped;
    [RelayCommand] void ToggleGrayscale() => IsGrayscale = !IsGrayscale;
    [RelayCommand] void ToggleTopmost() => IsTopmost = !IsTopmost;
    [RelayCommand] void ToggleStrip() => ShowStrip = !ShowStrip;
    [RelayCommand] void SetOpacity(double value) => WindowOpacity = Math.Clamp(value, 0.2, 1);

    public void NudgeOpacity(double delta) => WindowOpacity = Math.Clamp(Math.Round((WindowOpacity + delta) * 10) / 10, 0.2, 1);

    [RelayCommand]
    void OpenInApp()
    {
        if (EntryId != null) AppServices.Main.OpenEntry(EntryId);
        if (System.Windows.Application.Current.MainWindow is MainWindow w) w.BringToFront();
    }

    [RelayCommand] void OpenExternal() { if (Current != null) Shell.Open(Current.Path); }
    [RelayCommand] void Reveal() { if (Current != null) Shell.Reveal(Current.Path); }
    [RelayCommand] void Copy() { if (Current != null) Shell.CopyImage(Current.Path); }

    /// <summary>Takes the picture out of this window (the file itself stays).</summary>
    [RelayCommand]
    void RemoveCurrent()
    {
        if (Current == null || _followEntry) return;
        int i = Index;
        Pictures.RemoveAt(i);
        if (Pictures.Count == 0)
        {
            Index = 0;
            _ = LoadAsync();
            return;
        }
        if (i >= Pictures.Count) Index = Pictures.Count - 1;
        else
        {
            OnIndexChanged(Index);
        }
    }

    /// <summary>Pictures dropped on the window join it; the first of them is shown.</summary>
    public void Add(IReadOnlyList<RefPicture> pictures)
    {
        RefPicture? first = null;
        foreach (var p in pictures)
        {
            var existing = Pictures.FirstOrDefault(x => string.Equals(x.Path, p.Path, StringComparison.OrdinalIgnoreCase));
            if (existing == null) Pictures.Add(p);
            first ??= existing ?? p;
        }
        if (first != null) Show(first);
    }

    // ---- live updates from the entry ----------------------------------------------------

    void OnLedgerChanged(object? sender, LedgerChange c)
    {
        if ((c.Kind is ChangeKind.Entry or ChangeKind.Entries or ChangeKind.Assets or ChangeKind.All)
            && (c.Id == null || c.Id == EntryId || c.Kind == ChangeKind.Assets))
        {
            _refresh.Stop();
            _refresh.Start();
        }
    }

    void Refresh()
    {
        LoadSheet();
        if (!_followEntry || EntryId == null || Ledger.GetEntry(EntryId) is not { } e) return;
        var current = Current?.Path;
        var fresh = EntryPictures(e);
        if (fresh.Select(p => p.Path).SequenceEqual(Pictures.Select(p => p.Path), StringComparer.OrdinalIgnoreCase)) return;
        Pictures.Clear();
        foreach (var p in fresh) Pictures.Add(p);
        int i = current == null ? -1 : fresh.FindIndex(p => string.Equals(p.Path, current, StringComparison.OrdinalIgnoreCase));
        int next = Math.Clamp(i < 0 ? 0 : i, 0, Math.Max(0, fresh.Count - 1));
        if (next == Index) OnIndexChanged(Index);
        else Index = next;
    }

    void LoadSheet()
    {
        if (EntryId == null) return;
        var e = Ledger.GetEntry(EntryId);
        if (e == null || e.IsDiscarded)
        {
            IsGone = true;
            return;
        }
        IsGone = false;
        var kind = EntryKinds.Get(e.Kind);
        Title = e.Title;
        KindLabel = kind.Singular;
        KindGlyph = kind.Glyph;
        KindColor = kind.Color;
        Summary = e.Summary;
        Status = Statuses.Get(e.Status).Name;
        // The notes as they read: each titled note under its heading.
        Notes = EntryNotes.ToMarkdown(e.Body, 3);
        Fields.Clear();
        foreach (var f in Ledger.GetFields(e.Id).Where(f => !string.IsNullOrWhiteSpace(f.Value)))
            Fields.Add(new RefField(f.Label, f.Value.Trim()));
        OnPropertyChanged(nameof(HasFields));
    }

    /// <summary>The pictures of an entry, cover first.</summary>
    public static List<RefPicture> EntryPictures(Entry e)
    {
        var dir = Ledger.OwnerDir(AssetOwner.Of(e));
        var list = Ledger.GetAssets(AssetOwner.Of(e))
            .Where(a => a.IsImage)
            .Select(a => (Asset: a, Path: Ledger.AssetPath(a, dir)))
            .Where(x => File.Exists(x.Path))
            .Select(x => new RefPicture(x.Path, string.IsNullOrWhiteSpace(x.Asset.Caption) ? x.Asset.FileName : x.Asset.Caption, x.Asset.Id, x.Asset.Width, x.Asset.Height))
            .ToList();
        int cover = list.FindIndex(p => p.AssetId == e.CoverAssetId);
        if (cover > 0)
        {
            var c = list[cover];
            list.RemoveAt(cover);
            list.Insert(0, c);
        }
        return list;
    }

    public void Dispose()
    {
        _refresh.Stop();
        AppServices.LedgerChanged -= OnLedgerChanged;
    }
}
