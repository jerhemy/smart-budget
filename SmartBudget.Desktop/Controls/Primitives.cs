using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace SmartBudget.Desktop.Controls;

/// <summary>Semantic colour of a badge, a delta or a value. Always paired with words or an icon.</summary>
public enum Tone
{
    Neutral,
    Accent,
    Positive,
    Negative,
    Warning,
}

internal static class ThemeResources
{
    /// <summary>Looks up a design-token brush for the control's current theme (Light/Dark).</summary>
    public static IBrush Brush(this Control control, string key) =>
        control.TryFindResource(key, control.ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : Brushes.Gray;

    public static Typeface Typeface(this Control control, FontWeight weight = FontWeight.Normal) =>
        new(TextElement.GetFontFamily(control), FontStyle.Normal, weight);
}

/// <summary>Base for hand-drawn controls: repaints when the theme changes so token brushes stay current.</summary>
public abstract class DrawnControl : Control
{
    protected DrawnControl() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();
}

/// <summary>Legend key: a small rounded square (or dot) filled with a chart token.</summary>
public sealed class ChartSwatch : DrawnControl
{
    public static readonly StyledProperty<string> BrushKeyProperty =
        AvaloniaProperty.Register<ChartSwatch, string>(nameof(BrushKey), "Chart1Brush");

    public static readonly StyledProperty<bool> IsDotProperty =
        AvaloniaProperty.Register<ChartSwatch, bool>(nameof(IsDot));

    static ChartSwatch()
    {
        AffectsRender<ChartSwatch>(BrushKeyProperty, IsDotProperty);
        WidthProperty.OverrideDefaultValue<ChartSwatch>(10);
        HeightProperty.OverrideDefaultValue<ChartSwatch>(10);
        VerticalAlignmentProperty.OverrideDefaultValue<ChartSwatch>(Avalonia.Layout.VerticalAlignment.Center);
    }

    public string BrushKey { get => GetValue(BrushKeyProperty); set => SetValue(BrushKeyProperty, value); }
    public bool IsDot { get => GetValue(IsDotProperty); set => SetValue(IsDotProperty, value); }

    public override void Render(DrawingContext context)
    {
        var r = IsDot ? Bounds.Width / 2 : 3;
        context.DrawRectangle(this.Brush(BrushKey), null, new Rect(Bounds.Size), r, r);
    }
}
