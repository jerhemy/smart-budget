using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartBudget.Desktop.Controls;

/// <summary>One slice: its label, its size, and the chart token that colours it (fixed per entity, never by rank).</summary>
public sealed record DonutSegment(string Label, double Value, string BrushKey, string ValueText);

/// <summary>
/// Share-of-total ring with a headline in the hole. Segments are separated by a 2px surface gap; hover
/// names the slice. Pair it with a legend: colour never carries identity alone.
/// </summary>
public sealed class DonutChart : DrawnControl
{
    public static readonly StyledProperty<IReadOnlyList<DonutSegment>?> SegmentsProperty =
        AvaloniaProperty.Register<DonutChart, IReadOnlyList<DonutSegment>?>(nameof(Segments));

    public static readonly StyledProperty<string?> CenterValueProperty =
        AvaloniaProperty.Register<DonutChart, string?>(nameof(CenterValue));

    public static readonly StyledProperty<string?> CenterLabelProperty =
        AvaloniaProperty.Register<DonutChart, string?>(nameof(CenterLabel));

    public static readonly StyledProperty<double> ThicknessProperty =
        AvaloniaProperty.Register<DonutChart, double>(nameof(Thickness), 18);

    private int _hover = -1;

    static DonutChart() =>
        AffectsRender<DonutChart>(SegmentsProperty, CenterValueProperty, CenterLabelProperty, ThicknessProperty);

    public IReadOnlyList<DonutSegment>? Segments { get => GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public string? CenterValue { get => GetValue(CenterValueProperty); set => SetValue(CenterValueProperty, value); }
    public string? CenterLabel { get => GetValue(CenterLabelProperty); set => SetValue(CenterLabelProperty, value); }
    public double Thickness { get => GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    private (Point Center, double Outer, double Inner) Geometry()
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        var outer = size / 2 - 1;
        return (new Point(Bounds.Width / 2, Bounds.Height / 2), outer, outer - Thickness);
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var (center, outer, inner) = Geometry();
        if (inner <= 0) return;

        var segments = Segments?.Where(s => s.Value > 0).ToArray() ?? [];
        var total = segments.Sum(s => s.Value);

        if (total <= 0)
        {
            var mid = (outer + inner) / 2;
            ctx.DrawEllipse(null, new Pen(this.Brush("ChartTrackBrush"), Thickness), center, mid, mid);
        }
        else
        {
            var gapPen = new Pen(this.Brush("SurfaceBrush"), 2);
            var start = -Math.PI / 2;
            for (var i = 0; i < segments.Length; i++)
            {
                var sweep = segments[i].Value / total * Math.PI * 2;
                var grow = i == _hover ? 2 : 0;
                ctx.DrawGeometry(this.Brush(segments[i].BrushKey), segments.Length > 1 ? gapPen : null,
                    Slice(center, outer + grow, inner, start, sweep));
                start += sweep;
            }
        }

        var value = CenterValue;
        if (string.IsNullOrEmpty(value)) return;

        var valueText = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            this.Typeface(FontWeight.SemiBold), 18, this.Brush("TextBrush"));
        var label = CenterLabel ?? string.Empty;
        var labelText = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            this.Typeface(), 11, this.Brush("TextMutedBrush"));

        var block = valueText.Height + (label.Length > 0 ? labelText.Height + 1 : 0);
        var top = center.Y - block / 2;
        ctx.DrawText(valueText, new Point(center.X - valueText.Width / 2, top));
        if (label.Length > 0)
            ctx.DrawText(labelText, new Point(center.X - labelText.Width / 2, top + valueText.Height + 1));
    }

    private static StreamGeometry Slice(Point c, double outer, double inner, double start, double sweep)
    {
        // A full circle cannot be drawn as a single arc; stop a hair short.
        sweep = Math.Min(sweep, Math.PI * 2 - 0.0001);
        var end = start + sweep;
        var large = sweep > Math.PI;

        Point At(double radius, double angle) => new(c.X + radius * Math.Cos(angle), c.Y + radius * Math.Sin(angle));

        var g = new StreamGeometry();
        using var ctx = g.Open();
        ctx.BeginFigure(At(outer, start), isFilled: true);
        ctx.ArcTo(At(outer, end), new Size(outer, outer), 0, large, SweepDirection.Clockwise);
        ctx.LineTo(At(inner, end));
        ctx.ArcTo(At(inner, start), new Size(inner, inner), 0, large, SweepDirection.CounterClockwise);
        ctx.EndFigure(isClosed: true);
        return g;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var segments = Segments?.Where(s => s.Value > 0).ToArray() ?? [];
        var total = segments.Sum(s => s.Value);
        var (center, outer, inner) = Geometry();

        var p = e.GetPosition(this);
        var dx = p.X - center.X;
        var dy = p.Y - center.Y;
        var distance = Math.Sqrt(dx * dx + dy * dy);

        var index = -1;
        if (total > 0 && distance >= inner - 4 && distance <= outer + 4)
        {
            var angle = Math.Atan2(dy, dx) + Math.PI / 2;
            if (angle < 0) angle += Math.PI * 2;
            var target = angle / (Math.PI * 2) * total;
            double running = 0;
            for (var i = 0; i < segments.Length; i++)
            {
                running += segments[i].Value;
                if (target <= running)
                {
                    index = i;
                    break;
                }
            }
        }

        if (index == _hover) return;
        _hover = index;
        InvalidateVisual();

        ToolTip.SetIsOpen(this, false);
        if (index < 0) return;

        var s = segments[index];
        ToolTip.SetTip(this, $"{s.Label}\n{s.ValueText}  •  {s.Value / total:P0}");
        ToolTip.SetIsOpen(this, true);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }
}
