using SmartBudget.Application.Dashboard;

namespace SmartBudget.Tests;

public class CreditUtilizationTests
{
    private static AccountOverview Card(long id, long owedCents, long? limitCents) =>
        new(id, $"Card {id}", -owedCents, 0, null, []) { IsCreditCard = true, CreditLimitCents = limitCents };

    [Fact]
    public void Each_level_shows_what_to_pay_and_what_is_left()
    {
        var card = CreditUtilization.Build([Card(1, 400_000, 500_000)]).Cards.Single();

        Assert.Equal(80m, card.Percent);
        Assert.Equal([75, 49, 29, 19, 9], card.Targets.Select(t => t.Percent));
        Assert.Equal([25_000L, 155_000L, 255_000L, 305_000L, 355_000L], card.Targets.Select(t => t.PaymentCents));
        Assert.Equal([375_000L, 245_000L, 145_000L, 95_000L, 45_000L], card.Targets.Select(t => t.BalanceAfterCents));
    }

    [Fact]
    public void A_level_already_reached_needs_no_payment()
    {
        var card = CreditUtilization.Build([Card(1, 100_000, 500_000)]).Cards.Single(); // 20% used

        Assert.Equal([true, true, true, false, false], card.Targets.Select(t => t.IsMet));
        Assert.Equal([0L, 0L, 0L, 5_000L, 55_000L], card.Targets.Select(t => t.PaymentCents));
    }

    [Fact]
    public void The_balance_left_never_rounds_above_the_level()
    {
        // 29% of $333.33 is $96.6657: the most that may be owed is $96.66.
        var target = CreditUtilization.Build([Card(1, 30_000, 33_333)]).Cards.Single().Targets[2];

        Assert.Equal(9_666, target.BalanceAfterCents);
        Assert.Equal(20_334, target.PaymentCents);
    }

    [Fact]
    public void Paying_every_card_down_costs_at_least_as_much_as_the_combined_level()
    {
        // One card nearly full, one nearly empty: 4,600 owed of 10,000 overall (46%).
        var summary = CreditUtilization.Build([Card(1, 450_000, 500_000), Card(2, 10_000, 500_000)]);

        Assert.Equal(460_000, summary.OwedCents);
        Assert.Equal(1_000_000, summary.LimitCents);
        Assert.Equal(46m, summary.Percent);

        // Combined is already under 75% and 49%, but the full card on its own is not.
        Assert.Equal([0L, 0L, 170_000L, 270_000L, 370_000L], summary.CombinedTargets.Select(t => t.PaymentCents));
        Assert.Equal([75_000L, 205_000L, 305_000L, 355_000L, 405_000L], summary.EachCardTargets.Select(t => t.PaymentCents));
        Assert.Equal(460_000 - 405_000, summary.EachCardTargets[^1].BalanceAfterCents);
    }

    [Fact]
    public void Cards_without_a_limit_bank_accounts_and_cards_in_credit_are_left_out_of_the_totals()
    {
        var summary = CreditUtilization.Build(
        [
            new AccountOverview(1, "Checking", 900_000, 0, null, []),
            Card(2, 200_000, null),          // no limit set
            Card(3, -5_000, 100_000),        // overpaid: the bank owes $50
            Card(4, 50_000, 100_000),
        ]);

        Assert.Equal([2L, 3L, 4L], summary.Cards.Select(c => c.AccountId));
        Assert.Empty(summary.Cards[0].Targets);
        Assert.Null(summary.Cards[0].Percent);
        Assert.Equal(0, summary.Cards[1].OwedCents);
        Assert.Equal(1, summary.CardsWithoutLimit);
        Assert.Equal(50_000, summary.OwedCents);
        Assert.Equal(200_000, summary.LimitCents);
    }

    [Fact]
    public void A_charge_card_is_listed_but_never_counted_or_asked_for_a_limit()
    {
        var charge = new AccountOverview(1, "Charge", -300_000, 0, null, [])
            { IsCreditCard = true, IsChargeCard = true, CreditLimitCents = 100_000 }; // a stale limit is ignored
        var summary = CreditUtilization.Build([charge, Card(2, 50_000, 100_000)]);

        Assert.True(summary.Cards[0].IsChargeCard);
        Assert.Equal(300_000, summary.Cards[0].OwedCents);
        Assert.Null(summary.Cards[0].Percent);
        Assert.Empty(summary.Cards[0].Targets);
        Assert.Equal(1, summary.ChargeCards);
        Assert.Equal(0, summary.CardsWithoutLimit);
        Assert.Equal(50_000, summary.OwedCents);
        Assert.Equal(100_000, summary.LimitCents);
    }

    [Fact]
    public void With_no_limits_set_there_is_nothing_to_total()
    {
        var summary = CreditUtilization.Build([Card(1, 200_000, null)]);

        Assert.Null(summary.Percent);
        Assert.Empty(summary.CombinedTargets);
        Assert.All(summary.EachCardTargets, t => Assert.Equal(0, t.PaymentCents));
    }
}
