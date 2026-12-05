using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

public partial class EntryView : UserControl
{
    EntryViewModel? _vm;

    public EntryView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyWidth(e.NewSize.Width);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null)
            {
                _vm.NoteTitleFocusRequested -= FocusNoteTitle;
                _vm.NoteSwitched -= ForgetNoteUndo;
            }
            _vm = DataContext as EntryViewModel;
            if (_vm != null)
            {
                _vm.NoteTitleFocusRequested += FocusNoteTitle;
                _vm.NoteSwitched += ForgetNoteUndo;
            }
            ApplyWidth(ActualWidth);
        };
        PreviewMouseLeftButtonDown += OnPreviewDown;
    }

    // ---- notes ----

    /// <summary>A note was added: the caret goes to its title.</summary>
    void FocusNoteTitle() =>
        Dispatcher.BeginInvoke(() =>
        {
            NoteTitle.Focus();
            NoteTitle.SelectAll();
        }, DispatcherPriority.Loaded);

    /// <summary>
    /// The boxes show another note now: Ctrl+Z must not bring back the text of the one before.
    /// Turning undo off and on again empties its list (after the bindings put the new note in).
    /// </summary>
    void ForgetNoteUndo() =>
        Dispatcher.BeginInvoke(() =>
        {
            foreach (var box in new[] { NoteTitle, NotesEditor })
            {
                box.IsUndoEnabled = false;
                box.IsUndoEnabled = true;
            }
        }, DispatcherPriority.DataBind);

    /// <summary>Enter (or the down arrow) in a note's title goes on to its text.</summary>
    void OnNoteTitleKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Down) || !NotesEditor.IsVisible) return;
        e.Handled = true;
        NotesEditor.Focus();
        NotesEditor.CaretIndex = 0;
    }

    /// <summary>On a narrow page the links panel floats over the content instead of squeezing it.</summary>
    void ApplyWidth(double width)
    {
        if (DataContext is not EntryViewModel vm || width <= 0) return;
        vm.IsNarrow = width < 860;
        Responsive.FloatWhenNarrow(SidePanel, vm.IsNarrow);
    }

    // ---- pictures from Explorer dropped on the cover: added to the gallery, the first one goes on top ----

    void OnCoverDragOver(object sender, DragEventArgs e)
    {
        if (e.Handled || e.Data.GetDataPresent(DragReorder.Format) || e.Data.GetDataPresent(ReferenceWindows.PullOutFormat)
            || !Shell.HasDroppableData(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        ItemDrop.SetIsOver(CoverBox, true);
    }

    void OnCoverDragLeave(object sender, DragEventArgs e) => ItemDrop.SetIsOver(CoverBox, false);

    async void OnCoverDrop(object sender, DragEventArgs e)
    {
        ItemDrop.SetIsOver(CoverBox, false);
        if (e.Handled || e.Data.GetDataPresent(DragReorder.Format) || e.Data.GetDataPresent(ReferenceWindows.PullOutFormat)
            || DataContext is not EntryViewModel vm || !Shell.HasDroppableData(e.Data)) return;
        e.Handled = true;
        try
        {
            var paths = await Shell.ResolveDropAsync(e.Data);
            if (paths.Count == 0) AppServices.Toasts.Warn("Nothing usable was dropped.");
            else await vm.CoverFromFilesAsync(paths);
        }
        catch (Exception ex)
        {
            BuildLedger.Core.Log.Error("Drop on the cover failed", ex);
            AppServices.Toasts.Error($"Could not add the dropped files: {ex.Message}");
        }
    }

    /// <summary>A click outside the floating panel puts it away.</summary>
    void OnPreviewDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is EntryViewModel { IsNarrow: true, IsFloatingPanelOpen: true } vm
            && e.OriginalSource is DependencyObject d && !Visuals.IsInside(d, SidePanel) && !Visuals.IsInside(d, PanelToggle))
            vm.IsFloatingPanelOpen = false;
    }
}
