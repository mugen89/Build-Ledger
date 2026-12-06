using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

/// <summary>The Scrambles as a page: takes drops like the drawer, into the section under the pointer or the one shown.</summary>
public partial class ScramblesPageView : UserControl
{
    readonly DispatcherTimer _leaveTimer;

    public ScramblesPageView()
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

    ScramblesPageViewModel? Vm => DataContext as ScramblesPageViewModel;

    string SectionAt(DragEventArgs e) => Vm is { } vm ? ScrambleDrop.SectionAt(e, this) ?? vm.CurrentSection : "";

    void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Handled || Vm is not { } vm) return;
        var kind = ScrambleDrop.Classify(e, vm.Scrambles);
        if (kind == ScrambleDrop.None) return; // a card being reordered, or something nothing here takes
        e.Handled = true;
        e.Effects = DragDropEffects.Copy;
        _leaveTimer.Stop();
        vm.DropLabel = ScrambleDrop.Label(e, kind, vm.Pile, SectionAt(e), vm.Scrambles.SectionsOf(vm.Pile).Count > 0);
        vm.IsDropOver = true;
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        _leaveTimer.Stop();
        if (Vm is not { } vm) return;
        vm.IsDropOver = false;
        if (e.Handled) return;
        var kind = ScrambleDrop.Classify(e, vm.Scrambles);
        if (kind == ScrambleDrop.None) return;
        e.Handled = true;
        await ScrambleDrop.DropAsync(e, kind, vm.Scrambles, vm.Pile, SectionAt(e));
    }
}
