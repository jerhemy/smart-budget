using SmartBudget.Domain.Transactions;

namespace SmartBudget.Application.Abstractions;

public interface IStatementImportService
{
    Task<InsertImportedResult> ImportStatementAsync(string filePath);
}
