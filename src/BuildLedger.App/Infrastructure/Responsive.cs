using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace BuildLedger.App.Infrastructure;

/// <summary>Small layout switches for narrow windows.</summary>
public static class Responsive
{
    static readonly DropShadowEffect Shadow = MakeShadow();

    static DropShadowEffect MakeShadow()
    {
        var s = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 0, Opacity = 0.4, Color = Colors.Black };
        s.Freeze();
        return s;
    }

    /// <summary>
    /// A side panel sits in its own grid column (<paramref name="dockedColumn"/>) next to the content, or floats over
    /// the right edge of the content (<paramref name="floatingColumn"/>) when there is not enough room for both.
    /// </summary>
    public static void FloatWhenNarrow(FrameworkElement panel, bool narrow, int dockedColumn = 1, int floatingColumn = 0)
    {
        int column = narrow ? floatingColumn : dockedColumn;
        if (Grid.GetColumn(panel) == column) return;
        Grid.SetColumn(panel, column);
        panel.HorizontalAlignment = narrow ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        panel.Effect = narrow ? Shadow : null;
        Panel.SetZIndex(panel, narrow ? 10 : 0);
    }
}
