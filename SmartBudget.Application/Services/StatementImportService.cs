using SmartBudget.Application.Abstractions;
using SmartBudget.Application.Parsers;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Domain.Transactions;
using SmartBudget.Infrastructure;

namespace SmartBudget.Application.Services;

public class StatementImportService(
    IAccountRepository accountRepository,
    ITransactionRepository transactionRepository) : IStatementImportService
{
    private static readonly Dictionary<string, Func<IStatementParser>> Parsers = new(StringComparer.OrdinalIgnoreCase)
    {
        [".qfx"] = () => new QfxParser(),
        [".ofx"] = () => new QfxParser(),
    };

    public async Task<InsertImportedResult> ImportStatementAsync(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        if (!Parsers.TryGetValue(ext, out var factory))
            throw new NotSupportedException($"Unsupported file type: {ext}");

        var parser = factory();
        var statements = await parser.ParseAsync(filePath);
        if (statements.Count == 0)
            throw new FormatException("No account statements were found in the file.");

        var totalInserted = 0;
        var totalSkipped = 0;

        foreach (var stmt in statements)
        {
            var account = await accountRepository.GetByExternalKeyAsync(stmt.ExternalAccountKey, CancellationToken.None);

            if (account is null)
            {
                var name = $"{stmt.AccountType} - {Mask(stmt.AccountId)}";
                account = await accountRepository.CreateForImportAsync(name, stmt.ExternalAccountKey, CancellationToken.None);
            }

            var result = await transactionRepository.InsertImportedAsync(
                account.Id,
                parser.FileType.ToString(),
                stmt.Transactions,
                CancellationToken.None);

            totalInserted += result.Inserted;
            totalSkipped += result.SkippedAsDuplicate;
        }

        return new InsertImportedResult(totalInserted, totalSkipped);
    }

    private static string Mask(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return input ?? string.Empty;

        const int keep = 4;
        if (input.Length <= keep)
            return input;

        return new string('*', input.Length - keep) + input[^keep..];
    }
}
