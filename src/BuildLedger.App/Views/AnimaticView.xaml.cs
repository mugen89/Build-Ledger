using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

public partial class AnimaticView : UserControl
{
    AnimaticViewModel? _vm;

    public AnimaticView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.FrameShown -= OnFrameShown;
            _vm = DataContext as AnimaticViewModel;
            if (_vm != null) _vm.FrameShown += OnFrameShown;
        };
        Unloaded += (_, _) =>
        {
            if (_vm != null) _vm.FrameShown -= OnFrameShown;
        };
    }

    /// <summary>Fades and dissolves ease the next panel in; everything else is a hard cut.</summary>
    void OnFrameShown(AnimaticFrame frame)
    {
        if (!frame.FadesIn)
        {
            Frame.BeginAnimation(OpacityProperty, null);
            Frame.Opacity = 1;
            return;
        }
        Frame.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450)) { EasingFunction = new QuadraticEase() });
    }

    /// <summary>Clicking the picture pauses or plays.</summary>
    void OnStageClick(object sender, MouseButtonEventArgs e)
    {
        _vm?.TogglePlayCommand.Execute(null);
        e.Handled = true;
    }
}
