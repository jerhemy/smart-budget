using SmartBudget.Domain.Transactions;

namespace SmartBudget.Application.Models;

public sealed record CalendarDayData(
    DateOnly Date,
    long DepositsCents,
    long ChargesCents,
    long TotalCents,
    long EndingBalanceCents,
    IReadOnlyList<TransactionRow> Transactions
);