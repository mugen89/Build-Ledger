using System.Windows.Controls;
using System.Windows.Input;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

public partial class LightboxView : UserControl
{
    public LightboxView() => InitializeComponent();

    LightboxViewModel? Vm => DataContext as LightboxViewModel;

    /// <summary>Clicking the dark area around the picture closes the lightbox.</summary>
    void OnStageClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == Stage) Vm?.CloseCommand.Execute(null);
    }

    /// <summary>Clicking the picture toggles between fit-to-window and actual pixels.</summary>
    void OnImageClick(object sender, MouseButtonEventArgs e)
    {
        Vm?.ToggleActualSizeCommand.Execute(null);
        e.Handled = true;
    }
}
