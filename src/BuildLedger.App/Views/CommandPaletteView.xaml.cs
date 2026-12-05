using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

public partial class CommandPaletteView : UserControl
{
    public CommandPaletteView()
    {
        InitializeComponent();
        List.SelectionChanged += (_, _) =>
        {
            if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
        };
    }

    CommandPaletteViewModel? Vm => DataContext as CommandPaletteViewModel;

    void OnBoxKey(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        switch (e.Key)
        {
            case Key.Down:
                vm.Move(1);
                e.Handled = true;
                break;
            case Key.Up:
                vm.Move(-1);
                e.Handled = true;
                break;
            case Key.PageDown:
                vm.Move(8);
                e.Handled = true;
                break;
            case Key.PageUp:
                vm.Move(-8);
                e.Handled = true;
                break;
            case Key.Enter:
                vm.Execute(vm.Selected);
                e.Handled = true;
                break;
            case Key.Escape:
                vm.CloseCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    void OnListClick(object sender, MouseButtonEventArgs e)
    {
        if (Visuals.FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is { DataContext: PaletteItem item })
        {
            Vm?.Execute(item);
            e.Handled = true;
        }
    }
}
