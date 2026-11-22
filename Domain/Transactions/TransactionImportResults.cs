namespace SmartBudget.Domain.Transactions
{
    public sealed record TransactionImportResult(
        int Parsed,
        int Inserted,
        int SkippedAsDuplicate);
}
