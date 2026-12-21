using Avalonia;
using Avalonia.Controls;

namespace Kadri.App.Controls;

/// <summary>Its children side by side, equally wide and high, or below each other when they would get too narrow.</summary>
public sealed class ColumnsPanel : Panel
{
    public static readonly StyledProperty<double> NarrowestProperty = AvaloniaProperty.Register<ColumnsPanel, double>(nameof(Narrowest), 270);
    private const double Gap = 16;

    static ColumnsPanel()
    {
        AffectsMeasure<ColumnsPanel>(NarrowestProperty);
    }

    public double Narrowest
    {
        get => GetValue(NarrowestProperty);
        set => SetValue(NarrowestProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? Narrowest * Children.Count : availableSize.Width;
        var column = Column(width);
        foreach (var child in Children)
        {
            child.Measure(new Size(column, double.PositiveInfinity));
        }

        var heights = Children.Select(c => c.DesiredSize.Height).DefaultIfEmpty(0);
        return new Size(width, column < width ? heights.Max() : heights.Sum() + (Gap * Math.Max(0, Children.Count - 1)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var column = Column(finalSize.Width);
        var sideBySide = column < finalSize.Width;
        double x = 0, y = 0;
        foreach (var child in Children)
        {
            var height = sideBySide ? finalSize.Height : child.DesiredSize.Height;
            child.Arrange(new Rect(x, y, column, height));
            if (sideBySide)
            {
                x += column + Gap;
            }
            else
            {
                y += height + Gap;
            }
        }

        return finalSize;
    }

    private double Column(double width)
    {
        var column = (width - (Gap * (Children.Count - 1))) / Math.Max(1, Children.Count);
        return column >= Narrowest ? column : width;
    }
}
