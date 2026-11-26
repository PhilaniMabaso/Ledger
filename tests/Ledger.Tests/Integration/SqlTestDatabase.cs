using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Ledger.Tests.Integration;

public sealed partial class SqlTestDatabase : IAsyncDisposable
{
    private const string Server = @"(localdb)\MSSQLLocalDB";
    private static string ConnectionStringFor(string database) =>
        $"Server={Server};Database={database};Trusted_Connection=True;TrustServerCertificate=True";

    public string Name { get; }
    public string ConnectionString { get; }

    private SqlTestDatabase(string name)
    {
        Name = name;
        ConnectionString = ConnectionStringFor(name);
    }

    public static async Task<SqlTestDatabase> CreateAsync(bool withUniqueIndex = true)
    {
        var db = new SqlTestDatabase($"LedgerTests_{Guid.NewGuid():N}");

        var schema = (await File.ReadAllTextAsync(ScriptPath("schema.sql"))).Replace("LedgerDb", db.Name);
        await using (var master = new SqlConnection(ConnectionStringFor("master")))
        {
            await master.OpenAsync();
            foreach (var batch in GoSeparator().Split(schema).Where(b => !string.IsNullOrWhiteSpace(b)))
                await master.ExecuteAsync(batch);
        }

        if (!withUniqueIndex)
            await db.ExecuteAsync("DROP INDEX UX_Adjustments_ExternalAdjustmentId ON dbo.Adjustments;");

        return db;
    }

    public static string ScriptPath(string relative) => Path.Combine(AppContext.BaseDirectory, "db", relative);

    public async Task ExecuteAsync(string sql, object? param = null)
    {
        await using var c = new SqlConnection(ConnectionString);
        await c.ExecuteAsync(sql, param);
    }

    public async Task<T> ScalarAsync<T>(string sql, object? param = null)
    {
        await using var c = new SqlConnection(ConnectionString);
        return await c.ExecuteScalarAsync<T>(sql, param) ?? throw new InvalidOperationException("No result.");
    }

    public Task<int> CountAsync(string externalAdjustmentId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM dbo.Adjustments WHERE ExternalAdjustmentId = @externalAdjustmentId",
            new { externalAdjustmentId });

    public Task<bool> HasUniqueIndexAsync() =>
        ScalarAsync<bool>("SELECT CAST(COUNT(*) AS BIT) FROM sys.indexes WHERE name = 'UX_Adjustments_ExternalAdjustmentId'");

    public async ValueTask DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        await using var master = new SqlConnection(ConnectionStringFor("master"));
        await master.ExecuteAsync(
            $"IF DB_ID('{Name}') IS NOT NULL BEGIN ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]; END");
    }

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex GoSeparator();
}
