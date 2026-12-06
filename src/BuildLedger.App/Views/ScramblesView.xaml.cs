using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

/// <summary>The Scrambles drawer: takes anything dropped on it (files, browser images, text, app items).</summary>
public partial class ScramblesView : UserControl
{
    readonly DispatcherTimer _leaveTimer;

    public ScramblesView()
    {
        InitializeComponent();
        _leaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        _leaveTimer.Tick += (_, _) =>
        {
            _leaveTimer.Stop();
            if (Vm != null) Vm.IsDropOver = false;
        };
        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => _leaveTimer.Start();
        Drop += OnDrop;
    }

    ScramblesViewModel? Vm => DataContext as ScramblesViewModel;

    string SectionAt(DragEventArgs e) => Vm is { HasSections: true } ? ScrambleDrop.SectionAt(e, this) ?? "" : "";

    void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Handled || Vm is not { } vm) return;
        var kind = ScrambleDrop.Classify(e, vm);
        // Anything else stays here: a scrap let go over the drawer must not land on the page behind it.
        e.Handled = true;
        if (kind == ScrambleDrop.None)
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        e.Effects = DragDropEffects.Copy;
        _leaveTimer.Stop();
        vm.DropLabel = ScrambleDrop.Label(e, kind, vm.Pile, SectionAt(e), vm.HasSections);
        vm.IsDropOver = true;
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        _leaveTimer.Stop();
        if (Vm is not { } vm) return;
        vm.IsDropOver = false;
        if (e.Handled) return;
        var kind = ScrambleDrop.Classify(e, vm);
        e.Handled = true;
        await ScrambleDrop.DropAsync(e, kind, vm, vm.Pile, SectionAt(e));
    }
}
