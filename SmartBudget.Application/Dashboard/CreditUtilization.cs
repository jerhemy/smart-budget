namespace SmartBudget.Application.Dashboard;

/// <summary>One utilization level to aim for, and what it takes to get there.</summary>
/// <param name="Percent">The level, e.g. 29 for 29%.</param>
/// <param name="PaymentCents">What to pay to be at or under the level; zero when already there.</param>
/// <param name="BalanceAfterCents">What is still owed once that is paid.</param>
public sealed record UtilizationTarget(int Percent, long PaymentCents, long BalanceAfterCents)
{
    public bool IsMet => PaymentCents == 0;
}

/// <summary>A card's balance against its limit, with the payment needed for each target level.</summary>
public sealed record CardUtilization(
    long AccountId,
    string Name,
    long OwedCents,
    long? LimitCents,
    IReadOnlyList<UtilizationTarget> Targets)
{
    /// <summary>No preset limit: listed for the balance, never part of utilization.</summary>
    public bool IsChargeCard { get; init; }

    /// <summary>Share of the limit in use, in percent; null without a limit.</summary>
    public decimal? Percent => LimitCents is > 0 ? OwedCents * 100m / LimitCents.Value : null;
}

/// <summary>Every card, and the totals over the cards that have a limit.</summary>
/// <param name="EachCardTargets">Sum of the per-card payments: every card individually at or under the level.</param>
/// <param name="CombinedTargets">Total owed against total limit at or under the level, wherever the money is paid.</param>
public sealed record UtilizationSummary(
    IReadOnlyList<CardUtilization> Cards,
    long OwedCents,
    long LimitCents,
    IReadOnlyList<UtilizationTarget> EachCardTargets,
    IReadOnlyList<UtilizationTarget> CombinedTargets)
{
    public decimal? Percent => LimitCents > 0 ? OwedCents * 100m / LimitCents : null;
    public int CardsWithLimit => Cards.Count(c => c.LimitCents is not null);
    public int ChargeCards => Cards.Count(c => c.IsChargeCard);

    /// <summary>Credit cards still waiting for a limit. Charge cards have none to give.</summary>
    public int CardsWithoutLimit => Cards.Count - CardsWithLimit - ChargeCards;
}

/// <summary>How much to pay on credit cards to bring utilization (balance ÷ limit) down to set levels.</summary>
public static class CreditUtilization
{
    /// <summary>The levels shown, highest first.</summary>
    public static readonly IReadOnlyList<int> Levels = [75, 49, 29, 19, 9];

    /// <summary>The most that can be owed while staying at or under <paramref name="percent"/> of the limit.</summary>
    public static long BalanceAt(long limitCents, int percent) => limitCents * percent / 100;

    public static UtilizationSummary Build(IEnumerable<AccountOverview> accounts)
    {
        var cards = accounts.Where(a => a.IsCreditCard).Select(a =>
        {
            // A card in credit (the bank owes you) uses none of its limit.
            var owed = Math.Max(0, -a.BalanceCents);
            var limit = !a.IsChargeCard && a.CreditLimitCents is > 0 ? a.CreditLimitCents : null;
            return new CardUtilization(a.Id, a.Name, owed, limit,
                limit is { } l ? TargetsFor(owed, l) : []) { IsChargeCard = a.IsChargeCard };
        }).ToArray();

        var limited = cards.Where(c => c.LimitCents is not null).ToArray();
        var totalOwed = limited.Sum(c => c.OwedCents);
        var totalLimit = limited.Sum(c => c.LimitCents!.Value);

        var each = Levels.Select((level, i) =>
        {
            var pay = limited.Sum(c => c.Targets[i].PaymentCents);
            return new UtilizationTarget(level, pay, totalOwed - pay);
        }).ToArray();

        return new UtilizationSummary(cards, totalOwed, totalLimit, each,
            limited.Length == 0 ? [] : TargetsFor(totalOwed, totalLimit));
    }

    private static UtilizationTarget[] TargetsFor(long owedCents, long limitCents) =>
        Levels.Select(level =>
        {
            var pay = Math.Max(0, owedCents - BalanceAt(limitCents, level));
            return new UtilizationTarget(level, pay, owedCents - pay);
        }).ToArray();
}
