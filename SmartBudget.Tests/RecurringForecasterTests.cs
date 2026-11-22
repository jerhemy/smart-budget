using SmartBudget.Application.Recurring;

namespace SmartBudget.Tests;

public class RecurringForecasterTests
{
    private static long _id;

    private static AutoPayTxn Txn(DateOnly date, string title, decimal amount) =>
        new(++_id, 1, date, title, (long)(amount * 100));

    private static IEnumerable<AutoPayTxn> MonthlyBill(int months = 8) =>
        Enumerable.Range(0, months).Select(i => Txn(new DateOnly(2025, 1 + i, 12), "NETFLIX AUTO PYMT", -15.49m));

    private static IEnumerable<AutoPayTxn> BiweeklyPaycheck(int count = 10) =>
        Enumerable.Range(0, count).Select(i => Txn(new DateOnly(2025, 1, 3).AddDays(14 * i), "ACME PAYROLL DIRECT DEPOSIT", 2000m));

    private static IEnumerable<AutoPayTxn> Groceries()
    {
        var rng = new Random(42);
        var d = new DateOnly(2025, 1, 2);
        for (var i = 0; i < 40; i++)
        {
            d = d.AddDays(rng.Next(3, 10));
            yield return Txn(d, "SAFEWAY STORE", -(20m + rng.Next(0, 15000) / 100m));
        }
    }

    [Fact]
    public void Detects_monthly_bill_with_typical_amount()
    {
        var series = RecurringForecaster.Detect(MonthlyBill().Concat(Groceries()).ToArray());

        var bill = Assert.Single(series);
        Assert.Equal(RecurringKind.Bill, bill.Kind);
        Assert.Equal(RecurringCadence.Monthly, bill.Cadence);
        Assert.Equal(-1549, bill.AmountCents);
        Assert.Equal(8, bill.Count);
    }

    [Fact]
    public void Detects_biweekly_paycheck_and_projects_every_14_days()
    {
        var history = BiweeklyPaycheck().ToArray();
        var pay = Assert.Single(RecurringForecaster.Detect(history));

        Assert.Equal(RecurringKind.Income, pay.Kind);
        Assert.Equal(RecurringCadence.Biweekly, pay.Cadence);
        Assert.Equal(200000, pay.AmountCents);

        var horizon = history[^1].Date;
        var next = RecurringForecaster.Project(pay, horizon, horizon.AddDays(43)).Select(p => p.Date).ToArray();
        Assert.Equal([horizon.AddDays(14), horizon.AddDays(28), horizon.AddDays(42)], next);
    }

    [Fact]
    public void Detects_semi_monthly_pay_on_two_days_of_the_month()
    {
        var dates = Enumerable.Range(0, 8).SelectMany(m => new[] { new DateOnly(2025, 1 + m, 1), new DateOnly(2025, 1 + m, 15) });
        var history = dates.Select(d => Txn(d, "CITY OF SPRINGFIELD PAYROLL", 1500m)).ToArray();

        var pay = Assert.Single(RecurringForecaster.Detect(history));
        Assert.Equal(RecurringCadence.SemiMonthly, pay.Cadence);
        Assert.Equal([1, 15], pay.DaysOfMonth);

        // Sep 1 2025 is a Monday, Sep 15 a Monday: paid on those days.
        var next = RecurringForecaster.Project(pay, history[^1].Date, new DateOnly(2025, 10, 1)).Select(p => p.Date);
        Assert.Equal([new DateOnly(2025, 9, 1), new DateOnly(2025, 9, 15)], next);
    }

    [Fact]
    public void Ignores_irregular_spending()
    {
        Assert.Empty(RecurringForecaster.Detect(Groceries().ToArray()));
    }

    [Fact]
    public void Monthly_projection_lands_near_the_usual_day_and_never_before_the_horizon()
    {
        var bill = Assert.Single(RecurringForecaster.Detect(MonthlyBill().ToArray()));
        var horizon = new DateOnly(2025, 9, 20); // statements run past the September payment

        var projected = RecurringForecaster.Project(bill, horizon, new DateOnly(2026, 1, 1)).ToArray();

        Assert.All(projected, p => Assert.True(p.Date > horizon));
        Assert.Equal([10, 11, 12], projected.Select(p => p.Date.Month));
        Assert.All(projected, p => Assert.InRange(p.Date.Day, 10, 15));
    }

    [Fact]
    public void Series_not_seen_recently_is_inactive()
    {
        var bill = Assert.Single(RecurringForecaster.Detect(MonthlyBill().ToArray()));

        Assert.True(RecurringForecaster.IsActive(bill, bill.LastSeen.AddDays(20)));
        Assert.False(RecurringForecaster.IsActive(bill, bill.LastSeen.AddMonths(3)));
    }
}
