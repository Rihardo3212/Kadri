using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Kadri.App.Controls;

/// <summary>Progress as a ring, starting at the top.</summary>
public sealed class ProgressRing : Control
{
    public static readonly StyledProperty<double> PercentProperty = AvaloniaProperty.Register<ProgressRing, double>(nameof(Percent));
    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Track));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Fill));
    private const double Thickness = 12;

    static ProgressRing()
    {
        AffectsRender<ProgressRing>(PercentProperty, TrackProperty, FillProperty);
    }

    public double Percent
    {
        get => GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    public IBrush? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var centre = new Rect(Bounds.Size).Center;
        var radius = (Math.Min(Bounds.Width, Bounds.Height) - Thickness) / 2;
        if (radius <= 0)
        {
            return;
        }

        context.DrawEllipse(null, new Pen(Track, Thickness), centre, radius, radius);
        var part = Math.Clamp(Percent / 100, 0, 1);
        if (part >= 0.9999)
        {
            context.DrawEllipse(null, new Pen(Fill, Thickness), centre, radius, radius);
        }
        else if (part > 0)
        {
            var angle = part * 2 * Math.PI;
            var arc = new StreamGeometry();
            using (var draw = arc.Open())
            {
                draw.BeginFigure(centre + new Vector(0, -radius), isFilled: false);
                draw.ArcTo(
                    centre + new Vector(radius * Math.Sin(angle), -radius * Math.Cos(angle)),
                    new Size(radius, radius), 0, isLargeArc: part > 0.5, SweepDirection.Clockwise);
                draw.EndFigure(isClosed: false);
            }

            context.DrawGeometry(null, new Pen(Fill, Thickness, lineCap: PenLineCap.Round), arc);
        }
    }
}
