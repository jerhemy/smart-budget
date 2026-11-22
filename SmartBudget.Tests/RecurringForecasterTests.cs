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

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(28)]
    public void Monthly_deposit_is_not_mistaken_for_semi_monthly(int day)
    {
        // Five months of a once-a-month deposit used to score as semi-monthly and be projected twice a month.
        var history = Enumerable.Range(0, 5)
            .Select(i => Txn(new DateOnly(2025, 1, day).AddMonths(i), "ACME PAYROLL DIRECT DEPOSIT", 2000m))
            .ToArray();

        var pay = Assert.Single(RecurringForecaster.Detect(history));
        Assert.Equal(RecurringCadence.Monthly, pay.Cadence);
        Assert.Equal(2000m, pay.MonthlyEquivalent);
        Assert.Equal(2, RecurringForecaster.Project(pay, history[^1].Date, history[^1].Date.AddDays(63)).Count());
    }

    [Fact]
    public void Two_fixed_payments_a_month_to_one_payee_are_two_series()
    {
        // Two loans with the same servicer, paid a day apart.
        var history = Enumerable.Range(0, 8).SelectMany(i => new[]
        {
            Txn(new DateOnly(2025, 1, 21).AddMonths(i), "EXAMPLE FINANCE PAYMENTS", -800m),
            Txn(new DateOnly(2025, 1, 22).AddMonths(i), "EXAMPLE FINANCE PAYMENTS", -200m),
        }).ToArray();

        var series = RecurringForecaster.Detect(history);

        Assert.Equal([-80000L, -20000L], series.Select(s => s.AmountCents).Order());
        Assert.All(series, s => Assert.Equal(8, s.Count));
        Assert.Equal(2, series.Select(s => s.Key).Distinct().Count());
        Assert.Equal(2, series.Select(s => s.Name).Distinct().Count());
    }

    [Fact]
    public void Fixed_and_variable_autopay_to_one_card_are_two_series()
    {
        var history = Enumerable.Range(0, 8).SelectMany(i => new[]
        {
            Txn(new DateOnly(2025, 1, 10).AddMonths(i), "EXAMPLE CARD AUTOPAY PAYMENT", -2000m),
            Txn(new DateOnly(2025, 1, 24).AddMonths(i), "EXAMPLE CARD AUTOPAY PAYMENT", -(400m + 150m * i)),
        }).ToArray();

        var series = RecurringForecaster.Detect(history).OrderBy(s => s.DaysOfMonth[0]).ToArray();

        Assert.Equal(2, series.Length);
        Assert.Equal(-200000, series[0].AmountCents);
        Assert.Equal(-130000, series[1].AmountCents); // median of the last three: 1,150 / 1,300 / 1,450
        Assert.InRange(series[1].DaysOfMonth[0], 22, 24);
    }

    [Fact]
    public void Fixed_payment_on_drifting_days_is_detected()
    {
        // Same amount every month, but processed anywhere from early to late in the month.
        // Gaps of 17–47 days, landing anywhere from the 1st to the 29th.
        string[] dates = ["01-06", "01-23", "02-20", "03-19", "05-05", "05-30", "07-02", "07-30", "09-03", "10-08", "11-05"];
        var history = dates.Select(d => Txn(DateOnly.Parse("2025-" + d), "EXAMPLE SOLAR ECHECKPAY", -300m)).ToArray();

        var bill = Assert.Single(RecurringForecaster.Detect(history));
        Assert.Equal(-30000, bill.AmountCents);
        Assert.Equal(history.Length, bill.Count);
    }

    [Fact]
    public void Renamed_payee_continues_the_same_series_and_keeps_its_key()
    {
        string[] names = ["BRIGHTSUN WEB PYMNT", "BRIGHTSUN 150 WEB PAYMNT", "BRIGHTSUN SERVICI BRIGHTSUN S"];
        var history = Enumerable.Range(0, 11)
            .Select(i => Txn(new DateOnly(2025, 1, 9).AddMonths(i), names[Math.Min(i / 4, 2)], -313.63m))
            .ToArray();

        var beforeRename = Assert.Single(RecurringForecaster.Detect(history[..8]));
        var after = Assert.Single(RecurringForecaster.Detect(history));

        Assert.Equal(11, after.Count);
        Assert.Equal(history[^1].Date, after.LastSeen);
        Assert.Equal("BRIGHTSUN SERVICI BRIGHTSUN S", after.Name);
        Assert.Equal(beforeRename.Key, after.Key); // an exclusion the user set before the rename still applies
        Assert.True(RecurringForecaster.IsActive(after, history[^1].Date));
    }

    [Fact]
    public void Different_payee_with_the_same_amount_and_day_is_not_linked()
    {
        // One loan is paid off and an unrelated one starts the next month for the same amount.
        var history = Enumerable.Range(0, 10)
            .Select(i => Txn(new DateOnly(2025, 1, 9).AddMonths(i), i < 5 ? "ACME LOAN PMT" : "ZENITH LENDING PMT", -250m))
            .ToArray();

        var series = RecurringForecaster.Detect(history);

        Assert.Equal(2, series.Count);
        Assert.All(series, s => Assert.Equal(5, s.Count));
    }

    [Fact]
    public void Card_purchases_are_not_bill_streams()
    {
        // A fixed-price card purchase on the same day each month is shopping as far as the stream detector goes;
        // only the regular monthly detector may claim it.
        var history = Enumerable.Range(0, 8)
            .Select(i => new AutoPayTxn(++_id, 1, new DateOnly(2025, 1, 3).AddMonths(i), "EXAMPLE CAFE", -500, "PURCHASE 01/02 SPRINGFIELD CARD 1234"))
            .ToArray();

        Assert.Empty(BillStreamDetector.Detect(history));
    }

    [Fact]
    public void Series_not_seen_recently_is_inactive()
    {
        var bill = Assert.Single(RecurringForecaster.Detect(MonthlyBill().ToArray()));

        Assert.True(RecurringForecaster.IsActive(bill, bill.LastSeen.AddDays(20)));
        Assert.False(RecurringForecaster.IsActive(bill, bill.LastSeen.AddMonths(3)));
    }
}
