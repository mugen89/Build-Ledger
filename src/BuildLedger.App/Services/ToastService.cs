using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.Services;

public enum ToastKind { Info, Success, Warning, Error }

public sealed partial class Toast : ObservableObject
{
    public required string Message { get; init; }
    public ToastKind Kind { get; init; }
    public string? ActionText { get; init; }
    public Action? Action { get; init; }
    internal DispatcherTimer? Timer { get; set; }

    public string Glyph => Kind switch
    {
        ToastKind.Success => "",
        ToastKind.Warning => "",
        ToastKind.Error => "",
        _ => "",
    };

    public string KindName => Kind.ToString();
    public bool HasAction => ActionText != null;
    /// <summary>A "deleted" note: it offers to stop showing these (quiet deleting).</summary>
    public bool CanMute { get; init; }
}

/// <summary>Small non-blocking notifications with an optional action (e.g. Undo).</summary>
public sealed partial class ToastService : ObservableObject
{
    public ObservableCollection<Toast> Items { get; } = [];

    public Toast Show(string message, ToastKind kind = ToastKind.Info, string? actionText = null, Action? action = null, double seconds = 0) =>
        Add(new Toast { Message = message, Kind = kind, ActionText = actionText, Action = action }, seconds);

    Toast Add(Toast t, double seconds = 0)
    {
        if (seconds <= 0) seconds = t.Action != null ? 7 : t.Kind == ToastKind.Error ? 7 : 4;
        Items.Add(t);
        while (Items.Count > 4) Dismiss(Items[0]);
        t.Timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Timer.Tick += (_, _) => Dismiss(t);
        t.Timer.Start();
        return t;
    }

    public Toast Info(string message) => Show(message);
    public Toast Success(string message) => Show(message, ToastKind.Success);
    public Toast Warn(string message) => Show(message, ToastKind.Warning);
    public Toast Error(string message) => Show(message, ToastKind.Error);
    public Toast Undoable(string message, Action undo) => Show(message, ToastKind.Info, "Undo", undo);

    // ---- deleting ------------------------------------------------------------------------

    /// <summary>An undo kept for Ctrl+Z, whether or not its note is showing.</summary>
    sealed class UndoEntry(string message, Action undo)
    {
        public string Message { get; } = message;
        public DateTime At { get; } = DateTime.UtcNow;
        public bool Done { get; private set; }

        public void Run()
        {
            if (Done) return;
            Done = true;
            undo();
        }
    }

    readonly List<UndoEntry> _undos = [];

    /// <summary>
    /// After something was deleted: a note with Undo. With quiet deleting on, no note shows,
    /// but Ctrl+Z (outside text boxes) still brings it back.
    /// </summary>
    public void Deleted(string message, Action undo)
    {
        var entry = new UndoEntry(message, undo);
        _undos.Add(entry);
        if (_undos.Count > 40) _undos.RemoveAt(0);
        if (AppServices.Settings.QuietDeletes) return;
        Add(new Toast { Message = message, Kind = ToastKind.Info, ActionText = "Undo", Action = entry.Run, CanMute = true }, 7);
    }

    /// <summary>Ctrl+Z: undoes the most recent delete that is not undone yet (from the last half hour).</summary>
    public bool UndoLastDelete()
    {
        while (_undos.Count > 0)
        {
            var entry = _undos[^1];
            _undos.RemoveAt(_undos.Count - 1);
            if (entry.Done || DateTime.UtcNow - entry.At > TimeSpan.FromMinutes(30)) continue;
            foreach (var t in Items.Where(t => t.Action is { } a && ReferenceEquals(a.Target, entry)).ToList()) Dismiss(t);
            try { entry.Run(); }
            catch (Exception ex) { Error(ex.Message); }
            return true;
        }
        return false;
    }

    /// <summary>The moon on a "deleted" note: turns quiet deleting on.</summary>
    [RelayCommand]
    void Mute(Toast? t)
    {
        Dismiss(t);
        AppServices.Main.QuietDeletes = true;
        Show("Quiet deleting is on: no more questions or notes when you delete. Ctrl+Z still undoes the last one.", ToastKind.Info, "Turn off",
            () => AppServices.Main.QuietDeletes = false, seconds: 8);
    }

    [RelayCommand]
    public void Dismiss(Toast? t)
    {
        if (t == null) return;
        t.Timer?.Stop();
        Items.Remove(t);
    }

    [RelayCommand]
    void Run(Toast? t)
    {
        if (t == null) return;
        Dismiss(t);
        try { t.Action?.Invoke(); }
        catch (Exception ex) { Error(ex.Message); }
    }

    /// <summary>Pauses auto-dismiss while hovered.</summary>
    public void Hold(Toast t, bool hold)
    {
        if (t.Timer == null) return;
        if (hold) t.Timer.Stop(); else t.Timer.Start();
    }
}
