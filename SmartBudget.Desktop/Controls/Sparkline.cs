using Avalonia;
using Avalonia.Media;

namespace SmartBudget.Desktop.Controls;

/// <summary>Small trend line with a faint fill underneath. Stroke defaults to the accent token.</summary>
public sealed class Sparkline : DrawnControl
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Stroke));

    /// <summary>
    /// Scale from zero instead of from the smallest value, so the height of the line shows how big the values
    /// are and a small wobble in a steady series does not look like a swing. For amounts; leave off for balances.
    /// </summary>
    public static readonly StyledProperty<bool> FromZeroProperty =
        AvaloniaProperty.Register<Sparkline, bool>(nameof(FromZero));

    static Sparkline() => AffectsRender<Sparkline>(ValuesProperty, StrokeProperty, FromZeroProperty);

    public bool FromZero
    {
        get => GetValue(FromZeroProperty);
        set => SetValue(FromZeroProperty, value);
    }

    public IReadOnlyList<double>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var values = Values;
        if (values is null || values.Count < 2) return;

        const double inset = 2; // keep the round-capped stroke inside the bounds
        var w = Bounds.Width - inset * 2;
        var h = Bounds.Height - inset * 2;
        if (w <= 0 || h <= 0) return;

        var min = FromZero ? Math.Min(0, values.Min()) : values.Min();
        var max = FromZero ? Math.Max(0, values.Max()) : values.Max();
        if (max == min) max = min + 1;

        var points = new Point[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            var x = inset + w * i / (values.Count - 1);
            var y = inset + h - (values[i] - min) / (max - min) * h;
            points[i] = new Point(x, y);
        }

        var stroke = Stroke ?? this.Brush("AccentBrush");
        var color = (stroke as ISolidColorBrush)?.Color ?? Colors.Gray;

        var fill = new StreamGeometry();
        using (var g = fill.Open())
        {
            g.BeginFigure(points[0], isFilled: true);
            foreach (var p in points.Skip(1)) g.LineTo(p);
            g.LineTo(new Point(points[^1].X, inset + h));
            g.LineTo(new Point(points[0].X, inset + h));
            g.EndFigure(isClosed: true);
        }

        var wash = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(46, color.R, color.G, color.B), 0),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1),
            },
        };
        context.DrawGeometry(wash, null, fill);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(points[0], isFilled: false);
            foreach (var p in points.Skip(1)) g.LineTo(p);
            g.EndFigure(isClosed: false);
        }
        context.DrawGeometry(null, new Pen(stroke, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
    }
}
