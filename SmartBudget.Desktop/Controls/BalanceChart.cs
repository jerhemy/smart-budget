using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartBudget.Desktop.Controls;

/// <param name="IsProjected">Forecast rather than statement data; drawn dashed.</param>
public sealed record BalanceChartPoint(DateOnly Date, decimal Balance, bool IsProjected);

/// <summary>
/// An account's daily balance as a line. Real days are solid and projected days dashed; anything under zero
/// switches to the spending colour, and the first day the balance goes negative gets a marker.
/// </summary>
public sealed class BalanceChart : DrawnControl
{
    public static readonly StyledProperty<IReadOnlyList<BalanceChartPoint>?> PointsProperty =
        AvaloniaProperty.Register<BalanceChart, IReadOnlyList<BalanceChartPoint>?>(nameof(Points));

    private const double Left = 56, Right = 12, Top = 10, Bottom = 24;
    private int _hover = -1;

    static BalanceChart() => AffectsRender<BalanceChart>(PointsProperty);

    public IReadOnlyList<BalanceChartPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PointsProperty) return;
        _hover = -1;
        ToolTip.SetIsOpen(this, false);
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // hit-testable everywhere
        var points = Points;
        if (points is null || points.Count < 2) return;

        var w = Bounds.Width - Left - Right;
        var h = Bounds.Height - Top - Bottom;
        if (w <= 0 || h <= 0) return;

        var lineBrush = this.Brush("Chart1Brush");
        var belowBrush = this.Brush("ChartSpendingBrush");
        var textBrush = this.Brush("TextMutedBrush");
        var gridPen = new Pen(this.Brush("ChartGridBrush"), 1);
        var zeroPen = new Pen(this.Brush("ChartAxisBrush"), 1);
        var ringPen = new Pen(this.Brush("SurfaceBrush"), 2);
        var typeface = this.Typeface();

        var (lo, hi, step) = Scale((double)points.Min(p => p.Balance), (double)points.Max(p => p.Balance));
        double X(int i) => Left + w * i / (points.Count - 1);
        double Y(double v) => Top + h - (v - lo) / (hi - lo) * h;

        // Grid + y labels; the zero line is the one that matters, so it is drawn stronger.
        for (var v = lo; v <= hi + step / 2; v += step)
        {
            var isZero = Math.Abs(v) < step / 1000;
            var y = Math.Round(Y(v)) + 0.5;
            ctx.DrawLine(isZero ? zeroPen : gridPen, new Point(Left, y), new Point(Left + w, y));
            var label = Text(Compact(isZero ? 0 : v), typeface, textBrush);
            ctx.DrawText(label, new Point(Left - 10 - label.Width, y - label.Height / 2));
        }

        // Month labels on the 1st; ones that would collide are skipped.
        var labelEnd = double.NegativeInfinity;
        for (var i = 0; i < points.Count; i++)
        {
            var d = points[i].Date;
            if (d.Day != 1) continue;
            var month = Text(d.ToString(d.Month == 1 ? "MMM yy" : "MMM", CultureInfo.CurrentCulture), typeface, textBrush);
            var x = Math.Min(X(i) - month.Width / 2, Left + w - month.Width);
            if (x < labelEnd + 8) continue;
            ctx.DrawText(month, new Point(x, Top + h + 8));
            labelEnd = x + month.Width;
        }

        var xy = new Point[points.Count];
        for (var i = 0; i < points.Count; i++) xy[i] = new Point(X(i), Y((double)points[i].Balance));

        // The projected part starts at the last real point so the two strokes join.
        var firstProjected = Enumerable.Range(0, points.Count).FirstOrDefault(i => points[i].IsProjected, points.Count);
        var actual = Line(xy, 0, firstProjected - 1);
        var projected = Line(xy, Math.Max(firstProjected - 1, 0), points.Count - 1);

        var zeroY = Math.Clamp(Y(0), Top, Top + h);
        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(xy[0].X, zeroY), isFilled: true);
            foreach (var p in xy) g.LineTo(p);
            g.LineTo(new Point(xy[^1].X, zeroY));
            g.EndFigure(isClosed: true);
        }

        // Everything is drawn twice, clipped at zero: once in the line colour above, once in red below.
        var above = new Rect(Left - 3, Top - 3, w + 6, zeroY - Top + 3);
        var below = new Rect(Left - 3, zeroY, w + 6, Top + h - zeroY + 3);
        foreach (var (clip, brush) in new[] { (above, lineBrush), (below, belowBrush) })
        {
            if (clip.Height <= 0) continue;
            using var _ = ctx.PushClip(clip);
            var color = (brush as ISolidColorBrush)?.Color ?? Colors.Gray;
            ctx.DrawGeometry(new SolidColorBrush(color, 0.12), null, area);
            if (actual is not null)
                ctx.DrawGeometry(null, new Pen(brush, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), actual);
            if (projected is not null)
                ctx.DrawGeometry(null, new Pen(brush, 2, new DashStyle([3, 3], 0), lineJoin: PenLineJoin.Round), projected);
        }

        // First day the balance is below zero.
        var firstNegative = Enumerable.Range(0, points.Count).FirstOrDefault(i => points[i].Balance < 0, -1);
        if (firstNegative >= 0)
            ctx.DrawEllipse(belowBrush, ringPen, xy[firstNegative], 4.5, 4.5);

        if (_hover >= 0 && _hover < points.Count)
        {
            var x = Math.Round(xy[_hover].X) + 0.5;
            ctx.DrawLine(zeroPen, new Point(x, Top), new Point(x, Top + h));
            ctx.DrawEllipse(points[_hover].Balance < 0 ? belowBrush : lineBrush, ringPen, xy[_hover], 4.5, 4.5);
        }
    }

    private static StreamGeometry? Line(Point[] xy, int from, int to)
    {
        if (to <= from) return null;
        var line = new StreamGeometry();
        using var g = line.Open();
        g.BeginFigure(xy[from], isFilled: false);
        for (var i = from + 1; i <= to; i++) g.LineTo(xy[i]);
        g.EndFigure(isClosed: false);
        return line;
    }

    /// <summary>
    /// Round axis bounds and tick step. Zero joins the axis when the balance comes anywhere near it, so the
    /// distance to an overdraft is visible; a large, steady balance keeps a tight axis that shows its growth.
    /// </summary>
    internal static (double Lo, double Hi, double Step) Scale(double min, double max)
    {
        var span = Math.Max(max - min, 1);
        if (min > 0 && min < span * 2) min = 0;
        if (max < 0 && -max < span * 2) max = 0;

        var raw = Math.Max(max - min, 1) / 4;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.Select(m => m * magnitude).First(s => s >= raw);

        var lo = Math.Floor(min / step) * step;
        var hi = Math.Ceiling(max / step) * step;
        if (hi <= lo) hi = lo + step;
        return (lo, hi, step);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var points = Points;
        if (points is null || points.Count < 2) return;

        var x = e.GetPosition(this).X - Left;
        var w = Bounds.Width - Left - Right;
        var index = w <= 0 || x < -6 || x > w + 6
            ? -1
            : Math.Clamp((int)Math.Round(x / w * (points.Count - 1)), 0, points.Count - 1);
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
            $"{p.Date.ToString("ddd, MMM d, yyyy", c)}\n{p.Balance.ToString("C", c)}  {(p.IsProjected ? "Projected balance" : "Balance")}");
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

    private static string Compact(double v)
    {
        var sign = v < 0 ? "−" : "";
        var a = Math.Abs(v);
        var sym = CultureInfo.CurrentCulture.NumberFormat.CurrencySymbol;
        return a >= 1_000_000 ? $"{sign}{sym}{a / 1_000_000:0.##}M"
            : a >= 1000 ? $"{sign}{sym}{a / 1000:0.##}k"
            : $"{sign}{sym}{a:0.##}";
    }
}
