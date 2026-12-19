using SmartBudget.Application.Dashboard;

namespace SmartBudget.Tests;

public class BalanceTrendTests
{
    [Fact]
    public void Builds_a_running_end_of_day_balance_and_marks_days_past_the_statements_as_projected()
    {
        var start = new DateOnly(2025, 6, 1);

        var points = BalanceTrend.Build(
            balanceBeforeStartCents: 10_000,
            start,
            endInclusive: new DateOnly(2025, 6, 5),
            actualThrough: new DateOnly(2025, 6, 3),
            changes:
            [
                (new DateOnly(2025, 5, 31), 99_999),  // before the range: already in the starting balance
                (new DateOnly(2025, 6, 2), -4_000),
                (new DateOnly(2025, 6, 2), 1_000),    // two on one day add up
                (new DateOnly(2025, 6, 4), -12_000),  // projected bill takes it below zero
                (new DateOnly(2025, 6, 6), 50_000),   // after the range
            ]);

        Assert.Equal(Enumerable.Range(0, 5).Select(start.AddDays), points.Select(p => p.Date));
        Assert.Equal([10_000L, 7_000L, 7_000L, -5_000L, -5_000L], points.Select(p => p.BalanceCents));
        Assert.Equal([false, false, false, true, true], points.Select(p => p.IsProjected));
    }

    [Fact]
    public void History_and_forecast_both_include_today()
    {
        var today = new DateOnly(2025, 6, 3);
        var trend = new AccountBalanceTrend(1, "Checking", today,
            BalanceTrend.Build(0, new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 5), today, []), 0);

        Assert.Equal([1, 2, 3], trend.History.Select(p => p.Date.Day));
        Assert.Equal([3, 4, 5], trend.Forecast.Select(p => p.Date.Day));
    }

    [Fact]
    public void An_empty_range_has_no_points()
    {
        Assert.Empty(BalanceTrend.Build(0, new DateOnly(2025, 6, 2), new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 1), []));
    }
}
