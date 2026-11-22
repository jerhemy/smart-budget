using System;
using System.Collections.Generic;
using System.Text;

/*
namespace SmartBudget.Application.Services;

public class StatementParserFactory
{
    private readonly Dictionary<string, Func<IImportService>> _registry;


    public StatementParserFactory()
    {
        _registry = new Dictionary<string, Func<IImportService>>(StringComparer.OrdinalIgnoreCase)
        {
            [".csv"] = () => new CsvImportService(),
            [".xls"] = () => new ExcelImportService(),
            [".xlsx"] = () => new ExcelImportService(),
        };
    }

    public IImportService GetForFile(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        if (string.IsNullOrWhiteSpace(ext))
            throw new NotSupportedException("File has no extension.");

        if (_registry.TryGetValue(ext, out var creator))
            return creator();

        throw new NotSupportedException($"Unsupported file type: {ext}");
    }
}
*/

