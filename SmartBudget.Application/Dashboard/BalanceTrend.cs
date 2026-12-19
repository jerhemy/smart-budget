namespace SmartBudget.Application.Dashboard;

/// <param name="BalanceCents">Balance at the end of <paramref name="Date"/>.</param>
/// <param name="IsProjected">Past the account's statements (or past today): includes forecast recurring items.</param>
public sealed record BalancePoint(DateOnly Date, long BalanceCents, bool IsProjected);

/// <summary>
/// One account's end-of-day balance from 12 months back to 12 months ahead. Days up to the last statement are
/// real; later days add the recurring bills and deposits forecast for the account.
/// </summary>
/// <param name="Points">One point per day, oldest first. Ends early when the forecast cannot reach a full year.</param>
/// <param name="RecurringCount">Recurring items the forecast is built from.</param>
public sealed record AccountBalanceTrend(
    long AccountId,
    string AccountName,
    DateOnly Today,
    IReadOnlyList<BalancePoint> Points,
    int RecurringCount)
{
    /// <summary>A credit card or line of credit: below $0 is the amount owed, not an overdraft.</summary>
    public bool IsCreditCard { get; init; }

    /// <summary>The card's credit limit, when set: the chart then shows available credit (limit plus balance).</summary>
    public long? CreditLimitCents { get; init; }

    /// <summary>The trailing year: every day up to and including today.</summary>
    public IReadOnlyList<BalancePoint> History => Points.Where(p => p.Date <= Today).ToArray();

    /// <summary>Today onwards.</summary>
    public IReadOnlyList<BalancePoint> Forecast => Points.Where(p => p.Date >= Today).ToArray();
}

public static class BalanceTrend
{
    public const int Months = 12;

    /// <summary>
    /// Running end-of-day balance for every day in [<paramref name="start"/>, <paramref name="endInclusive"/>].
    /// </summary>
    /// <param name="balanceBeforeStartCents">Balance at the end of the day before <paramref name="start"/>.</param>
    /// <param name="actualThrough">Last day that is fully backed by real transactions; later days are projected.</param>
    /// <param name="changes">Real and projected amounts by date; anything outside the range is ignored.</param>
    public static IReadOnlyList<BalancePoint> Build(
        long balanceBeforeStartCents,
        DateOnly start,
        DateOnly endInclusive,
        DateOnly actualThrough,
        IEnumerable<(DateOnly Date, long AmountCents)> changes)
    {
        if (endInclusive < start) return [];

        var days = endInclusive.DayNumber - start.DayNumber + 1;
        var perDay = new long[days];
        foreach (var (date, amount) in changes)
        {
            var i = date.DayNumber - start.DayNumber;
            if (i >= 0 && i < days) perDay[i] += amount;
        }

        var points = new BalancePoint[days];
        var balance = balanceBeforeStartCents;
        for (var i = 0; i < days; i++)
        {
            balance += perDay[i];
            var date = start.AddDays(i);
            points[i] = new BalancePoint(date, balance, date > actualThrough);
        }
        return points;
    }
}
