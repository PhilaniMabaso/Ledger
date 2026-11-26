using Ledger.Api.Data;
using Ledger.Core.Domain;
using Microsoft.Data.SqlClient;

namespace Ledger.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class DedupeMigrationTests : IAsyncLifetime
{
    private const string Script = "migrations/001_dedupe_and_enforce_unique_external_id.sql";
    private SqlTestDatabase _db = null!;

    public async Task InitializeAsync()
    {
        _db = await SqlTestDatabase.CreateAsync(withUniqueIndex: false);

        await _db.ExecuteAsync("""
            SET IDENTITY_INSERT dbo.Adjustments ON;
            INSERT dbo.Adjustments (Id, ExternalAdjustmentId, CustomerId, Amount, Reason, OccurredAtUtc, RecordedAtUtc) VALUES
              (1, 'adj-2026-0042', 'C00999', 120.00, 'Manual credit',         '2026-11-11T14:05:00', '2026-11-11T14:05:01'),
              (2, 'adj-2026-0042', 'C00999', 120.00, 'Manual credit (retry)', '2026-11-11T14:05:02', '2026-11-11T14:05:02'),
              (3, 'adj-2026-0042', 'C00999', 999.00, 'Something else',        '2026-11-11T15:00:00', '2026-11-11T15:00:00'),
              (4, 'adj-2026-0043', 'C00999', -20.00, 'Fee',                   '2026-11-11T16:00:00', '2026-11-11T16:00:00');
            SET IDENTITY_INSERT dbo.Adjustments OFF;
            """);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    private async Task RunScriptAsync(bool dryRun)
    {
        var sql = await File.ReadAllTextAsync(SqlTestDatabase.ScriptPath(Script));
        if (!dryRun)
            sql = sql.Replace("DECLARE @DryRun BIT = 1;", "DECLARE @DryRun BIT = 0;");
        await _db.ExecuteAsync(sql);
    }

    [Fact]
    public async Task Dry_run_changes_nothing()
    {
        await RunScriptAsync(dryRun: true);

        Assert.Equal(4, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.Adjustments"));
        Assert.False(await _db.HasUniqueIndexAsync());
    }

    [Fact]
    public async Task Apply_keeps_first_write_quarantines_the_rest_and_enforces_uniqueness()
    {
        await RunScriptAsync(dryRun: false);

        Assert.Equal(1, await _db.CountAsync("adj-2026-0042"));
        Assert.Equal(1, await _db.ScalarAsync<long>("SELECT Id FROM dbo.Adjustments WHERE ExternalAdjustmentId = 'adj-2026-0042'"));
        Assert.Equal(1, await _db.CountAsync("adj-2026-0043"));

        Assert.Equal("RETRY",    await _db.ScalarAsync<string>("SELECT Classification FROM dbo.AdjustmentDuplicatesQuarantine WHERE Id = 2"));
        Assert.Equal("CONFLICT", await _db.ScalarAsync<string>("SELECT Classification FROM dbo.AdjustmentDuplicatesQuarantine WHERE Id = 3"));
        Assert.Equal(2, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.AdjustmentDuplicatesQuarantine WHERE KeptAdjustmentId = 1"));

        Assert.True(await _db.HasUniqueIndexAsync());
        Assert.Equal(100.00m, await _db.ScalarAsync<decimal>("SELECT SUM(Amount) FROM dbo.Adjustments WHERE CustomerId = 'C00999'"));

        var repo = new SqlAdjustmentRepository(_db.ConnectionString);
        Assert.Null(await repo.TryInsertAsync(new NewAdjustment(
            "adj-2026-0042", "C00999", 120.00m, "again", null, new DateTime(2026, 11, 11, 14, 5, 0, DateTimeKind.Utc))));
    }

    [Fact]
    public async Task Apply_is_idempotent()
    {
        await RunScriptAsync(dryRun: false);
        await RunScriptAsync(dryRun: false);

        Assert.Equal(2, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.Adjustments"));
        Assert.Equal(2, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.AdjustmentDuplicatesQuarantine"));
    }

    [Fact]
    public async Task Without_cleanup_the_unique_index_cannot_be_created()
    {
        var ex = await Assert.ThrowsAsync<SqlException>(() => _db.ExecuteAsync(
            "CREATE UNIQUE INDEX UX_Adjustments_ExternalAdjustmentId ON dbo.Adjustments (ExternalAdjustmentId);"));
        Assert.Equal(1505, ex.Number);
    }
}
