using System.Windows;
using System.Windows.Controls;

namespace BuildLedger.App.Infrastructure;

/// <summary>
/// A toolbar: the first child sits on the left, the third on the right, and the second (say, a row of filter chips)
/// in between. When the middle does not fit at its natural width between the two, it moves to a row of its own
/// below them instead of being squeezed. Collapsed children take no room; the third child alone starts on the left.
/// </summary>
public sealed class ToolbarPanel : Panel
{
    public static readonly DependencyProperty RowGapProperty =
        DependencyProperty.Register(nameof(RowGap), typeof(double), typeof(ToolbarPanel),
            new FrameworkPropertyMetadata(8d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double RowGap
    {
        get => (double)GetValue(RowGapProperty);
        set => SetValue(RowGapProperty, value);
    }

    bool _stacked;

    UIElement? Child(int i) =>
        i < InternalChildren.Count && InternalChildren[i] is { Visibility: not Visibility.Collapsed } c ? c : null;

    static double W(UIElement? e) => e?.DesiredSize.Width ?? 0;
    static double H(UIElement? e) => e?.DesiredSize.Height ?? 0;

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement c in InternalChildren)
            if (c.Visibility == Visibility.Collapsed) c.Measure(new Size(0, 0));
        UIElement? lead = Child(0), middle = Child(1), trail = Child(2);
        double width = available.Width;
        lead?.Measure(available);
        trail?.Measure(available);
        middle?.Measure(new Size(double.PositiveInfinity, available.Height));

        _stacked = middle != null && !double.IsInfinity(width) && W(lead) + W(middle) + W(trail) > width;
        if (!_stacked)
        {
            double w = double.IsInfinity(width) ? W(lead) + W(middle) + W(trail) : width;
            return new Size(w, Math.Max(H(lead), Math.Max(H(middle), H(trail))));
        }

        // Lead and trail share the first row (the trail may wrap in what is left); the middle gets the next one.
        trail?.Measure(new Size(Math.Max(0, width - W(lead)), available.Height));
        middle!.Measure(new Size(width, available.Height));
        double first = Math.Max(H(lead), H(trail));
        return new Size(width, first + RowGap + H(middle));
    }

    protected override Size ArrangeOverride(Size final)
    {
        UIElement? lead = Child(0), middle = Child(1), trail = Child(2);
        if (_stacked)
        {
            double first = Math.Max(H(lead), H(trail));
            lead?.Arrange(new Rect(0, 0, W(lead), first));
            trail?.Arrange(new Rect(Math.Max(0, final.Width - W(trail)), 0, W(trail), first));
            middle?.Arrange(new Rect(0, first + RowGap, final.Width, H(middle)));
        }
        else
        {
            double h = final.Height;
            lead?.Arrange(new Rect(0, 0, W(lead), h));
            // Alone, the tools start on the left (where a floating side panel will not cover them).
            double trailX = lead == null && middle == null ? 0 : Math.Max(0, final.Width - W(trail));
            trail?.Arrange(new Rect(trailX, 0, W(trail), h));
            middle?.Arrange(new Rect(W(lead), 0, Math.Max(0, final.Width - W(lead) - W(trail)), h));
        }
        return final;
    }
}
