using System.Windows;
using System.Windows.Controls;

namespace BuildLedger.App.Infrastructure;

/// <summary>
/// A row for tab strips: items keep <see cref="Spacing"/> between them while they fit, the gaps shrink down to
/// <see cref="MinSpacing"/> when the row gets tight, and only then the items wrap onto a second row. Nothing is cut off.
/// </summary>
public sealed class TightRowPanel : Panel
{
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(TightRowPanel),
        new FrameworkPropertyMetadata(22.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MinSpacingProperty = DependencyProperty.Register(nameof(MinSpacing), typeof(double), typeof(TightRowPanel),
        new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double MinSpacing
    {
        get => (double)GetValue(MinSpacingProperty);
        set => SetValue(MinSpacingProperty, value);
    }

    double _gap;
    readonly List<(int Start, int End, double Height)> _rows = [];

    protected override Size MeasureOverride(Size available)
    {
        var any = new Size(double.PositiveInfinity, double.PositiveInfinity);
        double sum = 0, maxHeight = 0;
        int count = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(any);
            if (child.Visibility == Visibility.Collapsed) continue;
            sum += child.DesiredSize.Width;
            maxHeight = Math.Max(maxHeight, child.DesiredSize.Height);
            count++;
        }
        _rows.Clear();
        if (count == 0) return new Size(0, 0);

        double width = available.Width;
        double gaps = Math.Max(1, count - 1);
        if (double.IsInfinity(width) || sum + Spacing * (count - 1) <= width)
        {
            _gap = Spacing;
            _rows.Add((0, InternalChildren.Count, maxHeight));
            return new Size(sum + Spacing * (count - 1), maxHeight);
        }
        if ((width - sum) / gaps >= MinSpacing)
        {
            _gap = (width - sum) / gaps;
            _rows.Add((0, InternalChildren.Count, maxHeight));
            return new Size(width, maxHeight);
        }

        // Still too wide with the smallest gaps: wrap.
        _gap = MinSpacing;
        double x = 0, rowHeight = 0, total = 0;
        int start = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (child.Visibility == Visibility.Collapsed) continue;
            double w = child.DesiredSize.Width;
            if (x > 0 && x + w > width)
            {
                _rows.Add((start, i, rowHeight));
                total += rowHeight;
                start = i;
                x = 0;
                rowHeight = 0;
            }
            x += w + _gap;
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
        }
        _rows.Add((start, InternalChildren.Count, rowHeight));
        total += rowHeight;
        return new Size(width, total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        foreach (var (start, end, height) in _rows)
        {
            double x = 0;
            for (int i = start; i < end && i < InternalChildren.Count; i++)
            {
                var child = InternalChildren[i];
                if (child.Visibility == Visibility.Collapsed) continue;
                child.Arrange(new Rect(x, y, child.DesiredSize.Width, height));
                x += child.DesiredSize.Width + _gap;
            }
            y += height;
        }
        return finalSize;
    }
}
