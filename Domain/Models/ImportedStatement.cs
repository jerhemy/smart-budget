namespace SmartBudget.Domain.Models;

public record ImportedStatement(
    string ExternalAccountKey,
    string BankId,
    string AccountId,
    string AccountType,
    IReadOnlyList<ImportedTransaction> Transactions);


public record ImportedTransaction(DateOnly PostedDate, decimal Amount, string? FitId, string? Name, string? Memo, string? CheckNumber, string? Type);