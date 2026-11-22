using Microsoft.Data.Sqlite;
using SmartBudget.Domain.Abstractions.Infrastructure;
using System.Reflection;
using SmartBudget.Application;

namespace SmartBudget.Infrastructure.Persistence.Sqlite;

public sealed class SqliteDbInitializer(IConnectionFactory factory, AppSettings settings) : IDbInitializer
{
    public void Initialize()
    {
        try
        {
            EnsureDirectoryExists(settings.DataDirectory);

            if (!File.Exists(Path.Combine(settings.DataDirectory, "smartbudget.db")))
            {
                CreateDatabase();
            }

            // Later schema changes (new and existing databases).
            using var conn = factory.CreateOpenConnection();
            SqliteMigrations.Apply(conn);

        }
        catch (Exception ex)
        {
            Console.WriteLine($"SQLite error during database initialization: {ex.Message}");
            throw;
        }
    }

    private void CreateDatabase()
    {
        try
        {
            using var conn = factory.CreateOpenConnection();
            using var tx = conn.BeginTransaction();

            var schemaSql = LoadEmbeddedResourceText(
                assembly: typeof(SqliteDbInitializer).Assembly,
                resourceEndsWith: ".Persistence.Sqlite.schema.sql");

            if (string.IsNullOrWhiteSpace(schemaSql))
                throw new InvalidOperationException("Embedded schema.sql was empty or not found.");

            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = schemaSql;
            cmd.ExecuteNonQuery();

            tx.Commit();
        }
        catch (SqliteException ex)
        {
            Console.WriteLine($"SQLite error during database creation: {ex.Message}");
            throw;
        }
    }

    private static void EnsureDirectoryExists(string dbFilePath)
    {
        var dir = Path.GetDirectoryName(dbFilePath);
        if (string.IsNullOrWhiteSpace(dir))
            return;

        Directory.CreateDirectory(dir);
    }

    private static string LoadEmbeddedResourceText(Assembly assembly, string resourceEndsWith)
    {
        var name = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(resourceEndsWith, StringComparison.OrdinalIgnoreCase));

        if (name is null) return string.Empty;

        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null) return string.Empty;

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
