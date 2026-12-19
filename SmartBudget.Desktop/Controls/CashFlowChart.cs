using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartBudget.Desktop.Controls;

public sealed record CashFlowPoint(string Label, string LongLabel, decimal Income, decimal Spending)
{
    public decimal Net => Income - Spending;
}

/// <summary>
/// Monthly cash flow on one axis: income grows up from zero, spending grows down, a dot marks net.
/// Follows the dataviz mark specs: bars ≤ 24px, 4px rounded data end, square at the baseline,
/// recessive grid, hover tooltip (values are also available in the table view).
/// </summary>
public sealed class CashFlowChart : DrawnControl
{
    public static readonly StyledProperty<IReadOnlyList<CashFlowPoint>?> PointsProperty =
        AvaloniaProperty.Register<CashFlowChart, IReadOnlyList<CashFlowPoint>?>(nameof(Points));

    private const double Left = 56, Right = 8, Top = 10, Bottom = 24;
    private int _hover = -1;

    static CashFlowChart() => AffectsRender<CashFlowChart>(PointsProperty);

    public IReadOnlyList<CashFlowPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // hit-testable everywhere
        var points = Points;
        if (points is null || points.Count == 0) return;

        var w = Bounds.Width - Left - Right;
        var h = Bounds.Height - Top - Bottom;
        if (w <= 0 || h <= 0) return;

        var incomeBrush = this.Brush("ChartIncomeBrush");
        var spendingBrush = this.Brush("ChartSpendingBrush");
        var netBrush = this.Brush("ChartInkBrush");
        var textBrush = this.Brush("TextMutedBrush");
        var gridPen = new Pen(this.Brush("ChartGridBrush"), 1);
        var zeroPen = new Pen(this.Brush("ChartAxisBrush"), 1);
        var ringPen = new Pen(this.Brush("SurfaceBrush"), 2);
        var typeface = this.Typeface();

        var max = NiceCeiling((double)points.Max(p => Math.Max(Math.Max(p.Income, p.Spending), Math.Abs(p.Net))));
        var zeroY = Top + h / 2;
        var scale = h / 2 / max;
        var slot = w / points.Count;

        if (_hover >= 0 && _hover < points.Count)
            ctx.DrawRectangle(this.Brush("SurfaceAltBrush"), null, new Rect(Left + slot * _hover, Top, slot, h), 6, 6);

        // Grid + y labels at ±max, ±max/2, 0
        foreach (var v in new[] { max, max / 2, 0, -max / 2, -max })
        {
            var y = Math.Round(zeroY - v * scale) + 0.5;
            ctx.DrawLine(v == 0 ? zeroPen : gridPen, new Point(Left, y), new Point(Left + w, y));
            var label = Text(Compact(v), typeface, textBrush);
            ctx.DrawText(label, new Point(Left - 10 - label.Width, y - label.Height / 2));
        }

        var barW = Math.Min(24, slot * 0.3);
        var labelEnd = double.NegativeInfinity; // month labels that would collide are skipped
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            var cx = Left + slot * i + slot / 2;

            var incomeH = (double)p.Income * scale;
            if (incomeH > 0.5) ctx.DrawGeometry(incomeBrush, null, Bar(cx - 1 - barW, zeroY, barW, incomeH, up: true));

            var spendH = (double)p.Spending * scale;
            if (spendH > 0.5) ctx.DrawGeometry(spendingBrush, null, Bar(cx + 1, zeroY, barW, spendH, up: false));

            var netY = zeroY - (double)p.Net * scale;
            ctx.DrawEllipse(netBrush, ringPen, new Point(cx, netY), 4.5, 4.5);

            var month = Text(p.Label, typeface, textBrush);
            var monthX = cx - month.Width / 2;
            if (monthX < labelEnd + 6) continue;
            ctx.DrawText(month, new Point(monthX, Top + h + 8));
            labelEnd = monthX + month.Width;
        }
    }

    /// <summary>A bar with a 4px rounded data end and a square end on the baseline.</summary>
    private static StreamGeometry Bar(double x, double baseline, double width, double height, bool up)
    {
        var r = Math.Min(4, Math.Min(width / 2, height));
        var end = up ? baseline - height : baseline + height;
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(x, baseline), isFilled: true);
        if (up)
        {
            c.LineTo(new Point(x, end + r));
            c.ArcTo(new Point(x + r, end), new Size(r, r), 0, false, SweepDirection.Clockwise);
            c.LineTo(new Point(x + width - r, end));
            c.ArcTo(new Point(x + width, end + r), new Size(r, r), 0, false, SweepDirection.Clockwise);
        }
        else
        {
            c.LineTo(new Point(x, end - r));
            c.ArcTo(new Point(x + r, end), new Size(r, r), 0, false, SweepDirection.CounterClockwise);
            c.LineTo(new Point(x + width - r, end));
            c.ArcTo(new Point(x + width, end - r), new Size(r, r), 0, false, SweepDirection.CounterClockwise);
        }
        c.LineTo(new Point(x + width, baseline));
        c.EndFigure(isClosed: true);
        return g;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var points = Points;
        if (points is null || points.Count == 0) return;

        var x = e.GetPosition(this).X - Left;
        var w = Bounds.Width - Left - Right;
        // x == w (the right edge pixel) would compute index == Count; clamp to the last slot.
        var index = w <= 0 || x < 0 || x > w ? -1 : Math.Min((int)(x / (w / points.Count)), points.Count - 1);
        if (index == _hover) return;

        _hover = index;
        InvalidateVisual();

        if (index < 0)
        {
            ToolTip.SetIsOpen(this, false);
            return;
        }

        var p = points[index];
        var c = CultureInfo.CurrentCulture;
        ToolTip.SetTip(this,
            $"{p.LongLabel}\n{p.Income.ToString("C0", c)}  Income\n{p.Spending.ToString("C0", c)}  Spending\n{p.Net.ToString("C0", c)}  Net");
        ToolTip.SetIsOpen(this, false);
        ToolTip.SetIsOpen(this, true);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }

    private static FormattedText Text(string s, Typeface typeface, IBrush brush) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11, brush);

    private static double NiceCeiling(double v)
    {
        if (v <= 0) return 100;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var step in new[] { 1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 })
            if (step * magnitude >= v) return step * magnitude;
        return 10 * magnitude;
    }

    private static string Compact(double v)
    {
        var sign = v < 0 ? "−" : "";
        var a = Math.Abs(v);
        var sym = CultureInfo.CurrentCulture.NumberFormat.CurrencySymbol;
        return a >= 1000 ? $"{sign}{sym}{a / 1000:0.#}k" : $"{sign}{sym}{a:0}";
    }
}
