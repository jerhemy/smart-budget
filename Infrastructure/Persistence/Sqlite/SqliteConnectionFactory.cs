using Microsoft.Data.Sqlite;
using System.Data;
using SmartBudget.Application;

namespace SmartBudget.Infrastructure.Persistence.Sqlite;

public sealed class SqliteConnectionFactory : IConnectionFactory
{
    private readonly string _connectionString;

    public SqliteConnectionFactory(AppSettings settings)
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(settings.DataDirectory, "smartbudget.db"),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        _connectionString = cs;
    }

    public IDbConnection CreateOpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();

        // Make sure FK constraints are actually enforced:
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA foreign_keys = ON; 
            PRAGMA journal_mode = WAL; 
            PRAGMA synchronous = NORMAL;
        """; 
            
        cmd.ExecuteNonQuery();

        return conn;
    }
}
