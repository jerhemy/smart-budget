using Avalonia;
using Avalonia.Media;

namespace SmartBudget.Desktop.Controls;

public enum MeterTone
{
    Normal,
    Warning,
    Over,
}

/// <summary>
/// Spent-vs-budget meter: a rounded track, a fill capped at the track end, and an optional pace tick showing
/// how far through the month we are. The tone is always paired with a text label next to the meter.
/// </summary>
public sealed class BudgetMeter : DrawnControl
{
    public static readonly StyledProperty<double> FractionProperty =
        AvaloniaProperty.Register<BudgetMeter, double>(nameof(Fraction));

    /// <summary>0–1 position of the pace tick; negative hides it.</summary>
    public static readonly StyledProperty<double> PaceProperty =
        AvaloniaProperty.Register<BudgetMeter, double>(nameof(Pace), -1);

    public static readonly StyledProperty<MeterTone> ToneProperty =
        AvaloniaProperty.Register<BudgetMeter, MeterTone>(nameof(Tone));

    static BudgetMeter()
    {
        AffectsRender<BudgetMeter>(FractionProperty, PaceProperty, ToneProperty);
        HeightProperty.OverrideDefaultValue<BudgetMeter>(14);
    }

    public double Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public double Pace { get => GetValue(PaceProperty); set => SetValue(PaceProperty, value); }
    public MeterTone Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        if (w <= 0) return;

        const double barH = 8;
        var y = (Bounds.Height - barH) / 2;
        ctx.DrawRectangle(this.Brush("ChartTrackBrush"), null, new Rect(0, y, w, barH), 4, 4);

        var f = Math.Clamp(Fraction, 0, 1);
        if (f > 0)
        {
            var brush = this.Brush(Tone switch
            {
                MeterTone.Over => "StatusCriticalBrush",
                MeterTone.Warning => "StatusWarningBrush",
                _ => "AccentBrush",
            });
            ctx.DrawRectangle(brush, null, new Rect(0, y, Math.Max(barH, w * f), barH), 4, 4);
        }

        if (Pace is >= 0 and <= 1)
        {
            var x = Math.Round(w * Pace) + 0.5;
            var top = new Point(x, 0);
            var bottom = new Point(x, Bounds.Height);
            ctx.DrawLine(new Pen(this.Brush("SurfaceBrush"), 4), top, bottom);
            ctx.DrawLine(new Pen(this.Brush("ChartInkBrush"), 2), top, bottom);
        }
    }
}
