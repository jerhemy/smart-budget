using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SmartBudget.Desktop.Controls;

/// <summary>Small line chart with a faint fill underneath (port of BalanceCard.DrawSparkline).</summary>
public sealed class Sparkline : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Stroke), Brushes.CornflowerBlue);

    static Sparkline() => AffectsRender<Sparkline>(ValuesProperty, StrokeProperty);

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

        const double inset = 2; // keep the 3px round-capped stroke inside the bounds
        var w = Bounds.Width - inset * 2;
        var h = Bounds.Height - inset * 2;
        if (w <= 0 || h <= 0) return;

        var min = values.Min();
        var max = values.Max();
        if (max == min) max = min + 1;

        var points = new Point[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            var x = inset + w * i / (values.Count - 1);
            var y = inset + h - (values[i] - min) / (max - min) * h;
            points[i] = new Point(x, y);
        }

        var color = (Stroke as ISolidColorBrush)?.Color ?? Colors.CornflowerBlue;

        var fill = new StreamGeometry();
        using (var g = fill.Open())
        {
            g.BeginFigure(points[0], isFilled: true);
            foreach (var p in points.Skip(1)) g.LineTo(p);
            g.LineTo(new Point(points[^1].X, inset + h));
            g.LineTo(new Point(points[0].X, inset + h));
            g.EndFigure(isClosed: true);
        }
        context.DrawGeometry(new SolidColorBrush(color, 28 / 255.0), null, fill);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(points[0], isFilled: false);
            foreach (var p in points.Skip(1)) g.LineTo(p);
            g.EndFigure(isClosed: false);
        }
        var pen = new Pen(new SolidColorBrush(color, 180 / 255.0), 3, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        context.DrawGeometry(null, pen, line);
    }
}
