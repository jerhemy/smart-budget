using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SmartBudget.Desktop.Controls;

/// <summary>Something that happens on a day: a bill (money out) or a deposit (money in).</summary>
public sealed record CalendarMark(DateOnly Date, string Label, bool IsIncome);

/// <summary>
/// Compact agenda calendar: <see cref="Weeks"/> rows starting from the week of <see cref="Start"/>.
/// Days with marks carry a dot per direction (in / out); hovering a day lists what is due.
/// </summary>
public sealed class MiniCalendar : DrawnControl
{
    public static readonly StyledProperty<IReadOnlyList<CalendarMark>?> MarksProperty =
        AvaloniaProperty.Register<MiniCalendar, IReadOnlyList<CalendarMark>?>(nameof(Marks));

    public static readonly StyledProperty<DateOnly> StartProperty =
        AvaloniaProperty.Register<MiniCalendar, DateOnly>(nameof(Start), DateOnly.FromDateTime(DateTime.Today));

    public static readonly StyledProperty<int> WeeksProperty =
        AvaloniaProperty.Register<MiniCalendar, int>(nameof(Weeks), 5);

    private const double HeaderHeight = 22, RowHeight = 34;
    private int _hover = -1;

    static MiniCalendar()
    {
        AffectsRender<MiniCalendar>(MarksProperty, StartProperty);
        AffectsMeasure<MiniCalendar>(WeeksProperty);
    }

    public IReadOnlyList<CalendarMark>? Marks { get => GetValue(MarksProperty); set => SetValue(MarksProperty, value); }
    public DateOnly Start { get => GetValue(StartProperty); set => SetValue(StartProperty, value); }
    public int Weeks { get => GetValue(WeeksProperty); set => SetValue(WeeksProperty, value); }

    private DateOnly FirstCell => Start.AddDays(-(int)Start.DayOfWeek);

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 280 : availableSize.Width, HeaderHeight + RowHeight * Weeks);

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var cellW = Bounds.Width / 7;
        if (cellW <= 0) return;

        var culture = CultureInfo.CurrentCulture;
        var muted = this.Brush("TextMutedBrush");
        var ink = this.Brush("TextBrush");
        var typeface = this.Typeface();
        var bold = this.Typeface(FontWeight.SemiBold);

        var names = culture.DateTimeFormat.AbbreviatedDayNames;
        for (var d = 0; d < 7; d++)
        {
            var text = new FormattedText(names[d][..Math.Min(2, names[d].Length)], culture, FlowDirection.LeftToRight,
                typeface, 10.5, muted);
            ctx.DrawText(text, new Point(cellW * d + (cellW - text.Width) / 2, 2));
        }

        var marks = (Marks ?? []).ToLookup(m => m.Date);
        var first = FirstCell;
        var end = Start.AddDays(Weeks * 7 - (int)Start.DayOfWeek - 1);

        for (var i = 0; i < Weeks * 7; i++)
        {
            var date = first.AddDays(i);
            var cell = new Rect(cellW * (i % 7), HeaderHeight + RowHeight * (i / 7), cellW, RowHeight);
            var center = new Point(cell.X + cell.Width / 2, cell.Y + 13);
            var isToday = date == Start;
            var isPast = date < Start || date > end;
            var dayMarks = marks[date].ToArray();

            if (i == _hover && dayMarks.Length > 0)
                ctx.DrawRectangle(this.Brush("SurfaceAltBrush"), null, cell.Deflate(1), 6, 6);

            if (isToday)
                ctx.DrawEllipse(this.Brush("AccentBrush"), null, center, 11, 11);

            // The 1st carries the month name so a window that spans two months stays readable.
            var label = date.Day == 1 && !isToday ? date.ToString("MMM", culture) : date.Day.ToString(culture);
            var number = new FormattedText(label, culture, FlowDirection.LeftToRight,
                isToday || dayMarks.Length > 0 ? bold : typeface, date.Day == 1 && !isToday ? 10 : 11.5,
                isToday ? this.Brush("OnAccentBrush") : isPast ? muted : ink);
            ctx.DrawText(number, new Point(center.X - number.Width / 2, center.Y - number.Height / 2));

            var hasOut = dayMarks.Any(m => !m.IsIncome);
            var hasIn = dayMarks.Any(m => m.IsIncome);
            var dots = (hasOut ? 1 : 0) + (hasIn ? 1 : 0);
            var x = center.X - (dots - 1) * 4;
            if (hasOut)
            {
                ctx.DrawEllipse(this.Brush("NegativeBrush"), null, new Point(x, cell.Y + 28), 2.5, 2.5);
                x += 8;
            }
            if (hasIn)
                ctx.DrawEllipse(this.Brush("PositiveBrush"), null, new Point(x, cell.Y + 28), 2.5, 2.5);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        var cellW = Bounds.Width / 7;
        var index = -1;
        if (cellW > 0 && p.Y >= HeaderHeight && p.X >= 0 && p.X < Bounds.Width)
        {
            var row = (int)((p.Y - HeaderHeight) / RowHeight);
            if (row < Weeks) index = row * 7 + Math.Min(6, (int)(p.X / cellW));
        }

        if (index == _hover) return;
        _hover = index;
        InvalidateVisual();

        ToolTip.SetIsOpen(this, false);
        if (index < 0) return;

        var date = FirstCell.AddDays(index);
        var due = (Marks ?? []).Where(m => m.Date == date).ToArray();
        if (due.Length == 0) return;

        ToolTip.SetTip(this, date.ToString("dddd, MMM d", CultureInfo.CurrentCulture) + "\n" +
                             string.Join("\n", due.Select(m => m.Label)));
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
