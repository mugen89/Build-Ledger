using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;
using BuildLedger.Core;

namespace BuildLedger.App;

public partial class MainWindow : Window
{
    readonly MainViewModel _vm;
    readonly DispatcherTimer _dragLeaveTimer;
    readonly TranslateTransform _pageShift = new();

    public MainWindow()
    {
        InitializeComponent();
        _vm = AppServices.Main;
        DataContext = _vm;
        PageHost.RenderTransform = _pageShift;

        _dragLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _dragLeaveTimer.Tick += (_, _) =>
        {
            _dragLeaveTimer.Stop();
            _vm.IsDropActive = false;
        };

        _vm.PropertyChanged += OnVmChanged;
        AppServices.Dialogs.PropertyChanged += OnDialogsChanged;

        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseDown += OnPreviewMouseDown;
        // Prompt snippets can be put into the text box on the page that was typed in last.
        SnippetTarget.Track(this, PageHost);
        Scaled.SizeChanged += (_, _) => UpdateDrawerMode();
        // Handled drags too: an inner target (a board, a lane, a storyboard panel) shows its own feedback,
        // so the page-wide overlay hides over it, and every drop resets the overlay.
        AddHandler(DragEnterEvent, new DragEventHandler(OnDragOver), handledEventsToo: true);
        AddHandler(DragOverEvent, new DragEventHandler(OnDragOver), handledEventsToo: true);
        DragLeave += (_, _) => _dragLeaveTimer.Start();
        AddHandler(DropEvent, new DragEventHandler(OnDrop), handledEventsToo: true);
        StateChanged += (_, _) => UpdateMaximizedState();
        Closing += OnClosing;
        SourceInitialized += (_, _) => UpdateMaximizedState();

        if (AppServices.Args.Screenshot == null) RestorePlacement();
        _vm.Start();
    }

    // ------------------------------------------------------------------ window state

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    void UpdateMaximizedState()
    {
        if (WindowState == WindowState.Maximized)
        {
            // A WindowChrome window overhangs the screen by its frame when maximized.
            var t = SystemParameters.WindowResizeBorderThickness;
            Root.Margin = new Thickness(t.Left + 4, t.Top + 4, t.Right + 4, t.Bottom + 4);
            MaxButton.Content = "";
            MaxButton.ToolTip = "Restore";
        }
        else
        {
            Root.Margin = new Thickness(0);
            MaxButton.Content = "";
            MaxButton.ToolTip = "Maximize";
        }
    }

    void RestorePlacement()
    {
        var p = AppServices.Settings.Window;
        if (p == null || p.Width < 400 || p.Height < 300)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var area = SystemParameters.WorkArea;
            Width = Math.Min(1360, area.Width - 40);
            Height = Math.Min(880, area.Height - 40);
            return;
        }
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var rect = new Rect(p.Left, p.Top, p.Width, p.Height);
        if (!screen.IntersectsWith(rect) || rect.Left > screen.Right - 80 || rect.Top > screen.Bottom - 60 || rect.Top < screen.Top - 10)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = Math.Min(p.Width, SystemParameters.WorkArea.Width);
            Height = Math.Min(p.Height, SystemParameters.WorkArea.Height);
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = p.Left;
            Top = p.Top;
            Width = p.Width;
            Height = p.Height;
        }
        if (p.Maximized) WindowState = WindowState.Maximized;
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (AppServices.Args.Screenshot != null) return;
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!r.IsEmpty && r.Width > 0)
            AppServices.Settings.Window = new WindowPlacement
            {
                Left = r.Left, Top = r.Top, Width = r.Width, Height = r.Height, Maximized = WindowState == WindowState.Maximized,
            };
        _vm.CurrentPage?.Flush();
        AppServices.SaveSettings();
    }

    void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void OnClose(object sender, RoutedEventArgs e) => Close();

    // ------------------------------------------------------------------ view-model reactions

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.CurrentPage):
                AnimatePageIn();
                break;
            case nameof(MainViewModel.IsSidebarCollapsed):
                Dispatcher.BeginInvoke(UpdateDrawerMode, System.Windows.Threading.DispatcherPriority.Loaded);
                break;
            case nameof(MainViewModel.Palette) when _vm.Palette == null:
            case nameof(MainViewModel.Lightbox) when _vm.Lightbox == null:
            case nameof(MainViewModel.Editor) when _vm.Editor == null:
            case nameof(MainViewModel.Animatic) when _vm.Animatic == null:
                // Give the keyboard back to the page.
                Dispatcher.BeginInvoke(() => { if (Keyboard.FocusedElement == null || !IsKeyboardFocusWithin) Focus(); }, DispatcherPriority.Input);
                break;
            case nameof(MainViewModel.Lightbox) or nameof(MainViewModel.Editor) or nameof(MainViewModel.Animatic):
                // Take focus away from page editors so arrow keys / shortcuts go to the overlay.
                Dispatcher.BeginInvoke(() => { Keyboard.ClearFocus(); Focus(); }, DispatcherPriority.Input);
                break;
        }
    }

    void AnimatePageIn()
    {
        if (AppServices.Args.Screenshot != null) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
        _pageShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    void OnDialogsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DialogService.Current) || AppServices.Dialogs.Current == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            // Text dialogs focus their input themselves; otherwise move focus off the page.
            if (Keyboard.FocusedElement is TextBox tb && Visuals.FindAncestor<ContentControl>(tb) is { } host && host.Content is DialogViewModel) return;
            Keyboard.ClearFocus();
            Focus();
        }, DispatcherPriority.Loaded);
    }

    // ------------------------------------------------------------------ keyboard & mouse

    static bool IsTyping => Keyboard.FocusedElement is DependencyObject d && Visuals.IsInsideTextInput(d);

    /// <summary>
    /// The Scrambles drawer has a column of its own while the page keeps enough room; on a narrower window
    /// it floats over the right edge of the page instead.
    /// </summary>
    void UpdateDrawerMode()
    {
        double sidebar = Sidebar.IsVisible ? Sidebar.ActualWidth : 0;
        bool narrow = Scaled.ActualWidth - sidebar - ScramblesHost.Width < 720;
        Responsive.FloatWhenNarrow(ScramblesHost, narrow, dockedColumn: 2, floatingColumn: 1);
    }

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0, alt = (mods & ModifierKeys.Alt) != 0;

        if (key == Key.Escape)
        {
            if (InlineEdit.IsInlineEditor(Keyboard.FocusedElement)) return; // the name box cancels itself
            if (_vm.CloseTopOverlay()) e.Handled = true;
            else if (IsTyping) { Keyboard.ClearFocus(); Focus(); e.Handled = true; }
            return;
        }

        // Modal dialog: only confirm / cancel.
        if (AppServices.Dialogs.Current is { } dlg)
        {
            if (key == Key.Enter && (ctrl || !(Keyboard.FocusedElement is TextBox { AcceptsReturn: true } || Keyboard.FocusedElement is Button)))
            {
                dlg.ConfirmCommand.Execute(null);
                e.Handled = true;
            }
            return;
        }

        if (_vm.Palette != null) return; // the palette handles its own keys

        if (_vm.Editor is { } editor)
        {
            if (ctrl && key == Key.Z) { editor.UndoCommand.Execute(null); e.Handled = true; }
            else if (ctrl && key == Key.S) { editor.SaveCopyCommand.Execute(null); e.Handled = true; }
            else if (key == Key.Enter && editor.IsCropping && !IsTyping) { editor.ApplyCropCommand.Execute(null); e.Handled = true; }
            return;
        }

        if (_vm.Animatic is { } an)
        {
            switch (key)
            {
                case Key.Space or Key.K: an.TogglePlayCommand.Execute(null); break;
                case Key.Left or Key.PageUp or Key.J: an.PrevCommand.Execute(null); break;
                case Key.Right or Key.PageDown or Key.L: an.NextCommand.Execute(null); break;
                case Key.Home: an.RestartCommand.Execute(null); break;
                case Key.C: an.ToggleCaptionsCommand.Execute(null); break;
                case Key.R: an.ToggleLoopCommand.Execute(null); break;
                default: return;
            }
            e.Handled = true;
            return;
        }

        if (_vm.Lightbox is { } lb)
        {
            if (IsTyping) return; // renaming the picture
            switch (key)
            {
                case Key.F2: lb.BeginRenameCommand.Execute(null); break;
                case Key.Left or Key.Up or Key.PageUp: lb.PrevCommand.Execute(null); break;
                case Key.Right or Key.Down or Key.PageDown or Key.Space: lb.NextCommand.Execute(null); break;
                case Key.E: lb.EditCommand.Execute(null); break;
                case Key.I: lb.ToggleInfoCommand.Execute(null); break;
                case Key.D0 or Key.NumPad0 or Key.Z: lb.ToggleActualSizeCommand.Execute(null); break;
                case Key.D1 or Key.NumPad1: lb.ZoomActualCommand.Execute(null); break;
                case Key.OemPlus or Key.Add: lb.ZoomInCommand.Execute(null); break;
                case Key.OemMinus or Key.Subtract: lb.ZoomOutCommand.Execute(null); break;
                case Key.Delete: lb.DiscardCommand.Execute(null); break;
                case Key.P: lb.PullOutCommand.Execute(null); break;
                case Key.C when ctrl: lb.CopyCommand.Execute(null); break;
                default: return;
            }
            e.Handled = true;
            return;
        }

        if (alt && key == Key.Left) { _vm.GoBackCommand.Execute(null); e.Handled = true; return; }
        if (alt && key == Key.Right) { _vm.GoForwardCommand.Execute(null); e.Handled = true; return; }
        if (alt && key == Key.Home) { _vm.GoHome(); e.Handled = true; return; }

        if (!ctrl) return;
        switch (key)
        {
            case Key.Z when !shift && !IsTyping:
                // Brings back the last thing deleted (also when quiet deleting hid the note).
                if (!AppServices.Toasts.UndoLastDelete()) return;
                break;
            case Key.K:
            case Key.P when !shift:
                _vm.OpenPaletteCommand.Execute(null);
                break;
            case Key.N when shift:
                _vm.QuickNoteCommand.Execute(null);
                break;
            case Key.N:
                _ = _vm.NewEntryAsync(_vm.ContextKind, _vm.ActiveProjectId);
                break;
            case Key.P when shift:
                _vm.NewProjectCommand.Execute(null);
                break;
            case Key.S when shift:
                _vm.ToggleScramblesCommand.Execute(null);
                break;
            case Key.OemPipe or Key.Oem5 or Key.OemBackslash:
                _vm.ToggleSidebarCommand.Execute(null);
                break;
            case Key.OemComma:
                _vm.GoSettingsCommand.Execute(null);
                break;
            case Key.V when !IsTyping && _vm.CurrentPage is ScramblesPageViewModel scrambles:
                // The Scrambles page takes pictures, files and text into the pile it shows.
                scrambles.PasteCommand.Execute(null);
                break;
            case Key.V when !IsTyping || (!Clipboard.ContainsText() && Shell.ClipboardHasImportable()):
                if (_vm.DropHint == null || !Shell.ClipboardHasImportable()) return;
                _ = _vm.PasteFilesAsync();
                break;
            case >= Key.D1 and <= Key.D9 when !IsTyping || alt:
                _vm.OpenProjectAt(key - Key.D1);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1) { _vm.GoBackCommand.Execute(null); e.Handled = true; }
        else if (e.ChangedButton == MouseButton.XButton2) { _vm.GoForwardCommand.Execute(null); e.Handled = true; }
    }

    void OnPaletteBackdrop(object sender, MouseButtonEventArgs e) => _vm.ClosePalette();

    void OnToastEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Toast t }) AppServices.Toasts.Hold(t, true);
    }

    void OnToastLeave(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Toast t }) AppServices.Toasts.Hold(t, false);
    }

    // ------------------------------------------------------------------ files dropped from Explorer / browsers

    bool CanAcceptExternal(DragEventArgs e) =>
        !e.Data.GetDataPresent(DragReorder.Format) && _vm.DropHint != null && _vm.Editor == null && !AppServices.Dialogs.IsOpen && Shell.HasDroppableData(e.Data);

    /// <summary>A scrap from the Scrambles let go over a page that takes files (prompt snippets are words, not files).</summary>
    ScrapItem? DraggedScrap(DragEventArgs e) =>
        _vm.DropHint != null && _vm.Editor == null && !AppServices.Dialogs.IsOpen && e.Data.GetDataPresent(DragReorder.Format)
            && e.Data.GetData(DragReorder.Format) is ScrapItem { IsPrompt: false } scrap
            ? scrap
            : null;

    void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Handled)
        {
            _dragLeaveTimer.Stop();
            _vm.IsDropActive = false;
            return;
        }
        if (!CanAcceptExternal(e) && DraggedScrap(e) == null)
        {
            if (!e.Data.GetDataPresent(DragReorder.Format)) e.Effects = DragDropEffects.None;
            return;
        }
        _dragLeaveTimer.Stop();
        _vm.IsDropActive = true;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        _dragLeaveTimer.Stop();
        _vm.IsDropActive = false;
        if (e.Handled) return;
        if (DraggedScrap(e) is { } scrap)
        {
            e.Handled = true;
            await _vm.AcceptScrapAsync(scrap);
            return;
        }
        if (!CanAcceptExternal(e)) return;
        e.Handled = true;
        try
        {
            var paths = await Shell.ResolveDropAsync(e.Data);
            if (paths.Count == 0)
            {
                AppServices.Toasts.Warn("Nothing usable was dropped.");
                return;
            }
            await _vm.AcceptDropAsync(paths);
        }
        catch (Exception ex)
        {
            Log.Error("Drop failed", ex);
            AppServices.Toasts.Error($"Could not add the dropped files: {ex.Message}");
        }
    }
}
