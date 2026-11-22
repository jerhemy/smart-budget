using SmartBudget.Domain.Models;

namespace SmartBudget.Application.Abstractions;

public enum ImportFileType { Qfx, Ofx }

public interface IStatementParser
{
    ImportFileType FileType { get; }

    Task<IReadOnlyList<ImportedStatement>> ParseAsync(string filePath);
}
