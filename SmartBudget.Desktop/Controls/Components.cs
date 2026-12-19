using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;

namespace SmartBudget.Desktop.Controls;

// The templated half of the component library. Each control's look lives in Styles/ControlThemes.axaml.

/// <summary>
/// The standard surface every widget sits on: optional title, subtitle and header actions, then content.
/// </summary>
public class Card : HeaderedContentControl
{
    public static readonly StyledProperty<string?> SubtitleProperty =
        AvaloniaProperty.Register<Card, string?>(nameof(Subtitle));

    /// <summary>Controls shown at the right of the header (links, toggles, buttons).</summary>
    public static readonly StyledProperty<object?> ActionsProperty =
        AvaloniaProperty.Register<Card, object?>(nameof(Actions));

    public string? Subtitle { get => GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public object? Actions { get => GetValue(ActionsProperty); set => SetValue(ActionsProperty, value); }
}

/// <summary>Page title block. Content is the page's primary actions, right-aligned.</summary>
public class PageHeader : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<PageHeader, string?>(nameof(Title));

    public static readonly StyledProperty<string?> SubtitleProperty =
        AvaloniaProperty.Register<PageHeader, string?>(nameof(Subtitle));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Subtitle { get => GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
}

/// <summary>
/// One headline number: label, value, an optional change pill, a caption and a trend line.
/// Content is free-form extra detail under the caption.
/// </summary>
[PseudoClasses(":positive", ":negative", ":delta-positive", ":delta-negative", ":delta-warning")]
public class StatTile : ContentControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<StatTile, string?>(nameof(Label));

    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<StatTile, string?>(nameof(Value));

    public static readonly StyledProperty<Tone> ValueToneProperty =
        AvaloniaProperty.Register<StatTile, Tone>(nameof(ValueTone));

    public static readonly StyledProperty<string?> DeltaProperty =
        AvaloniaProperty.Register<StatTile, string?>(nameof(Delta));

    public static readonly StyledProperty<Tone> DeltaToneProperty =
        AvaloniaProperty.Register<StatTile, Tone>(nameof(DeltaTone));

    public static readonly StyledProperty<string?> CaptionProperty =
        AvaloniaProperty.Register<StatTile, string?>(nameof(Caption));

    public static readonly StyledProperty<string?> IconKindProperty =
        AvaloniaProperty.Register<StatTile, string?>(nameof(IconKind));

    public static readonly StyledProperty<IReadOnlyList<double>?> TrendProperty =
        AvaloniaProperty.Register<StatTile, IReadOnlyList<double>?>(nameof(Trend));

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string? Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Tone ValueTone { get => GetValue(ValueToneProperty); set => SetValue(ValueToneProperty, value); }
    public string? Delta { get => GetValue(DeltaProperty); set => SetValue(DeltaProperty, value); }
    public Tone DeltaTone { get => GetValue(DeltaToneProperty); set => SetValue(DeltaToneProperty, value); }
    public string? Caption { get => GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public string? IconKind { get => GetValue(IconKindProperty); set => SetValue(IconKindProperty, value); }
    public IReadOnlyList<double>? Trend { get => GetValue(TrendProperty); set => SetValue(TrendProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueToneProperty)
        {
            PseudoClasses.Set(":positive", ValueTone == Tone.Positive);
            PseudoClasses.Set(":negative", ValueTone == Tone.Negative);
        }
        else if (change.Property == DeltaToneProperty)
        {
            PseudoClasses.Set(":delta-positive", DeltaTone == Tone.Positive);
            PseudoClasses.Set(":delta-negative", DeltaTone == Tone.Negative);
            PseudoClasses.Set(":delta-warning", DeltaTone == Tone.Warning);
        }
    }
}

/// <summary>Small pill label for a state or a tag.</summary>
[PseudoClasses(":accent", ":positive", ":negative", ":warning")]
public class Badge : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<Badge, string?>(nameof(Text));

    public static readonly StyledProperty<Tone> ToneProperty =
        AvaloniaProperty.Register<Badge, Tone>(nameof(Tone));

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Tone Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ToneProperty) return;
        PseudoClasses.Set(":accent", Tone == Tone.Accent);
        PseudoClasses.Set(":positive", Tone == Tone.Positive);
        PseudoClasses.Set(":negative", Tone == Tone.Negative);
        PseudoClasses.Set(":warning", Tone == Tone.Warning);
    }
}

/// <summary>Previous / title / next, for paging through months.</summary>
public class MonthStepper : TemplatedControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<MonthStepper, string?>(nameof(Title));

    public static readonly StyledProperty<ICommand?> PreviousCommandProperty =
        AvaloniaProperty.Register<MonthStepper, ICommand?>(nameof(PreviousCommand));

    public static readonly StyledProperty<ICommand?> NextCommandProperty =
        AvaloniaProperty.Register<MonthStepper, ICommand?>(nameof(NextCommand));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public ICommand? PreviousCommand { get => GetValue(PreviousCommandProperty); set => SetValue(PreviousCommandProperty, value); }
    public ICommand? NextCommand { get => GetValue(NextCommandProperty); set => SetValue(NextCommandProperty, value); }
}

/// <summary>What a list or widget shows when it has nothing: an icon, a line, and optionally an action as content.</summary>
public class EmptyState : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Title));

    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Message));

    public static readonly StyledProperty<string?> IconKindProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(IconKind));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Message { get => GetValue(MessageProperty); set => SetValue(MessageProperty, value); }
    public string? IconKind { get => GetValue(IconKindProperty); set => SetValue(IconKindProperty, value); }
}

/// <summary>
/// Responsive grid: as many equal-width columns as fit <see cref="MinColumnWidth"/>, rows balanced so the
/// last row is never a lone item. Children in a row share the row's height.
/// </summary>
public sealed class TileGrid : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<TileGrid, double>(nameof(MinColumnWidth), 220);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<TileGrid, double>(nameof(Spacing), 16);

    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<TileGrid, int>(nameof(MaxColumns));

    static TileGrid() => AffectsMeasure<TileGrid>(MinColumnWidthProperty, SpacingProperty, MaxColumnsProperty);

    public double MinColumnWidth { get => GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    /// <summary>Upper bound on columns; 0 means no limit.</summary>
    public int MaxColumns { get => GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    private List<Control> Visible() => Children.Where(c => c.IsVisible).ToList();

    private int ColumnsFor(double width, int count)
    {
        if (count == 0) return 1;
        var fit = double.IsInfinity(width)
            ? count
            : Math.Max(1, (int)Math.Floor((width + Spacing) / (MinColumnWidth + Spacing)));
        if (MaxColumns > 0) fit = Math.Min(fit, MaxColumns);
        fit = Math.Min(fit, count);
        var rows = (int)Math.Ceiling(count / (double)fit);
        return (int)Math.Ceiling(count / (double)rows);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var items = Visible();
        var columns = ColumnsFor(availableSize.Width, items.Count);
        var columnWidth = double.IsInfinity(availableSize.Width)
            ? MinColumnWidth
            : Math.Max(0, (availableSize.Width - Spacing * (columns - 1)) / columns);

        double height = 0, rowHeight = 0;
        for (var i = 0; i < items.Count; i++)
        {
            items[i].Measure(new Size(columnWidth, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, items[i].DesiredSize.Height);
            if (i % columns == columns - 1 || i == items.Count - 1)
            {
                height += rowHeight + (height > 0 ? Spacing : 0);
                rowHeight = 0;
            }
        }

        var width = double.IsInfinity(availableSize.Width)
            ? columns * columnWidth + Spacing * (columns - 1)
            : availableSize.Width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var items = Visible();
        var columns = ColumnsFor(finalSize.Width, items.Count);
        var columnWidth = Math.Max(0, (finalSize.Width - Spacing * (columns - 1)) / columns);

        double y = 0;
        for (var start = 0; start < items.Count; start += columns)
        {
            var row = items.Skip(start).Take(columns).ToList();
            var rowHeight = row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Count; i++)
                row[i].Arrange(new Rect(i * (columnWidth + Spacing), y, columnWidth, rowHeight));
            y += rowHeight + Spacing;
        }

        return finalSize;
    }
}
