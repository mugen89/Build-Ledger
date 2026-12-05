using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

public partial class StoryView : UserControl
{
    StoryViewModel? _story;

    public StoryView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_story != null) _story.FocusTitleRequested -= FocusTitle;
            _story = DataContext as StoryViewModel;
            if (_story != null) _story.FocusTitleRequested += FocusTitle;
        };
        Unloaded += (_, _) => _story?.Flush();
        // Not enough room for the outline and the panel side by side: the panel floats over the outline.
        SizeChanged += (_, e) => Responsive.FloatWhenNarrow(SidePanel, e.NewSize.Width < 900);
    }

    /// <summary>A new card was created: put the caret in its title, ready to type.</summary>
    void FocusTitle() =>
        Dispatcher.BeginInvoke(() =>
        {
            CardTitle.Focus();
            CardTitle.SelectAll();
        }, DispatcherPriority.Loaded);
}
