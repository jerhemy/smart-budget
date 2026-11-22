namespace SmartBudget.Domain.Accounts;

public sealed record Account {
    public long Id { get; init; }
    public required string Name { get; init; }
    public long OpeningBalanceCents { get; init; } = 0;
    public required string CurrencyCode { get; init; }
    public bool IsActive { get; init; }
    public DateTime CreatedUtc { get; init; }
}