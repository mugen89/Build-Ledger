using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

public partial class EntryView : UserControl
{
    public EntryView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyWidth(e.NewSize.Width);
        DataContextChanged += (_, _) => ApplyWidth(ActualWidth);
        PreviewMouseLeftButtonDown += OnPreviewDown;
    }

    /// <summary>On a narrow page the links panel floats over the content instead of squeezing it.</summary>
    void ApplyWidth(double width)
    {
        if (DataContext is not EntryViewModel vm || width <= 0) return;
        vm.IsNarrow = width < 860;
        Responsive.FloatWhenNarrow(SidePanel, vm.IsNarrow);
    }

    /// <summary>A click outside the floating panel puts it away.</summary>
    void OnPreviewDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is EntryViewModel { IsNarrow: true, IsFloatingPanelOpen: true } vm
            && e.OriginalSource is DependencyObject d && !Visuals.IsInside(d, SidePanel) && !Visuals.IsInside(d, PanelToggle))
            vm.IsFloatingPanelOpen = false;
    }
}
