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
public sealed class CashFlowChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<CashFlowPoint>?> PointsProperty =
        AvaloniaProperty.Register<CashFlowChart, IReadOnlyList<CashFlowPoint>?>(nameof(Points));

    // Reference palette: categorical blue / red pair for income vs spending; ink for net.
    public static readonly IBrush IncomeBrush = new SolidColorBrush(Color.Parse("#2a78d6"));
    public static readonly IBrush SpendingBrush = new SolidColorBrush(Color.Parse("#e34948"));
    public static readonly IBrush NetBrush = new SolidColorBrush(Color.Parse("#1f2328"));

    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#52514e"));
    private static readonly IBrush HoverBrush = new SolidColorBrush(Color.Parse("#f1f3f6"));
    private static readonly Pen GridPen = new(new SolidColorBrush(Color.Parse("#ececec")), 1);
    private static readonly Pen ZeroPen = new(new SolidColorBrush(Color.Parse("#bdbdbd")), 1);
    private static readonly Pen RingPen = new(Brushes.White, 2);
    private static readonly Typeface Typeface = new(FontFamily.Default);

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

        var max = NiceCeiling((double)points.Max(p => Math.Max(Math.Max(p.Income, p.Spending), Math.Abs(p.Net))));
        var zeroY = Top + h / 2;
        var scale = h / 2 / max;
        var slot = w / points.Count;

        if (_hover >= 0 && _hover < points.Count)
            ctx.FillRectangle(HoverBrush, new Rect(Left + slot * _hover, Top, slot, h));

        // Grid + y labels at ±max, ±max/2, 0
        foreach (var v in new[] { max, max / 2, 0, -max / 2, -max })
        {
            var y = zeroY - v * scale;
            ctx.DrawLine(v == 0 ? ZeroPen : GridPen, new Point(Left, y), new Point(Left + w, y));
            var label = Text(Compact(v), 11);
            ctx.DrawText(label, new Point(Left - 8 - label.Width, y - label.Height / 2));
        }

        var barW = Math.Min(24, slot * 0.3);
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            var cx = Left + slot * i + slot / 2;

            var incomeH = (double)p.Income * scale;
            if (incomeH > 0.5) ctx.DrawGeometry(IncomeBrush, null, Bar(cx - 1 - barW, zeroY, barW, incomeH, up: true));

            var spendH = (double)p.Spending * scale;
            if (spendH > 0.5) ctx.DrawGeometry(SpendingBrush, null, Bar(cx + 1, zeroY, barW, spendH, up: false));

            var netY = zeroY - (double)p.Net * scale;
            ctx.DrawEllipse(NetBrush, RingPen, new Point(cx, netY), 4.5, 4.5);

            var month = Text(p.Label, 11);
            ctx.DrawText(month, new Point(cx - month.Width / 2, Top + h + 6));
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

    private static FormattedText Text(string s, double size) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface, size, TextBrush);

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
