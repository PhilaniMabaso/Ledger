using System.Net;
using System.Net.Http.Json;
using Ledger.Api.Controllers;
using Ledger.Api.Data;
using Ledger.Core.Abstractions;

namespace Ledger.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class DuplicateSubmissionTests : IAsyncLifetime
{
    private const int ConcurrentRequests = 20;
    private SqlTestDatabase _db = null!;

    public async Task InitializeAsync() => _db = await SqlTestDatabase.CreateAsync();
    public async Task DisposeAsync() => await _db.DisposeAsync();

    private static async Task Concurrent_duplicates_persist_exactly_one(SqlTestDatabase db, IAdjustmentRepository repository)
    {
        await using var api = LedgerApi.With(repository);
        using var client = api.CreateClient();

        var sample = new
        {
            externalAdjustmentId = $"adj-2026-0042-{Guid.NewGuid():N}",
            customerId = "C00999",
            amount = 120.00m,
            reason = "Manual credit",
            occurredAt = "2026-11-11T14:05:00Z",
        };

        var responses = await LedgerApi.PostConcurrentlyAsync(client, sample, ConcurrentRequests);

        Assert.Equal(1, await db.CountAsync(sample.externalAdjustmentId));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r =>
        {
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Equal("true", r.Headers.GetValues(LedgerController.ReplayedHeader).Single());
        });

        var balance = await client.GetFromJsonAsync<BalanceDto>("/ledger/customers/C00999/balance");
        Assert.Equal(120.00m, balance!.Balance);
    }

    [Fact]
    public Task Concurrent_duplicate_submissions_persist_exactly_one_adjustment() =>
        Concurrent_duplicates_persist_exactly_one(_db, new SqlAdjustmentRepository(_db.ConnectionString));

    [BeforeFixDemoFact]
    public async Task BEFORE_FIX_Concurrent_duplicate_submissions_persist_exactly_one_adjustment()
    {
        await using var legacyDb = await SqlTestDatabase.CreateAsync(withUniqueIndex: false);
        var legacy = new LegacyCheckThenInsertRepository(legacyDb.ConnectionString, TimeSpan.FromMilliseconds(100));

        await Concurrent_duplicates_persist_exactly_one(legacyDb, legacy);
    }

    [Fact]
    public async Task Concurrent_different_adjustments_are_all_persisted()
    {
        await using var api = LedgerApi.With(new SqlAdjustmentRepository(_db.ConnectionString));
        using var client = api.CreateClient();
        var customerId = $"C-{Guid.NewGuid():N}"[..20];

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(1, ConcurrentRequests).Select(i => Task.Run(async () =>
        {
            await gate.Task;
            return await client.PostAsJsonAsync("/ledger/adjustments", new
            {
                externalAdjustmentId = $"{customerId}-{i}",
                customerId,
                amount = 10.25m,
                reason = "Bulk credit",
                occurredAt = "2026-11-11T14:05:00Z",
            });
        })).ToArray();
        gate.SetResult();
        var responses = await Task.WhenAll(requests);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var balance = await client.GetFromJsonAsync<BalanceDto>($"/ledger/customers/{customerId}/balance");
        Assert.Equal(ConcurrentRequests * 10.25m, balance!.Balance);
    }

    [Fact]
    public async Task Ops_log_reproduction_retry_two_seconds_later_is_not_recorded_twice()
    {
        await using var api = LedgerApi.With(new SqlAdjustmentRepository(_db.ConnectionString));
        using var client = api.CreateClient();
        var id = $"adj-2026-0042-{Guid.NewGuid():N}";

        var first = await client.PostAsJsonAsync("/ledger/adjustments", new
            { externalAdjustmentId = id, customerId = "C00999", amount = 120.00m, reason = "Manual credit", occurredAt = "2026-11-11T14:05:00Z" });
        var retry = await client.PostAsJsonAsync("/ledger/adjustments", new
            { externalAdjustmentId = id, customerId = "C00999", amount = 120.00m, reason = "Manual credit (retry)", occurredAt = "2026-11-11T14:05:02Z" });

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var replayed = await retry.Content.ReadFromJsonAsync<AdjustmentDto>();
        Assert.Equal("Manual credit", replayed!.Reason);
        Assert.Equal(1, await _db.CountAsync(id));
    }

    [Fact]
    public async Task Reusing_an_id_for_a_different_amount_is_rejected_with_409()
    {
        await using var api = LedgerApi.With(new SqlAdjustmentRepository(_db.ConnectionString));
        using var client = api.CreateClient();
        var id = $"adj-{Guid.NewGuid():N}";

        await client.PostAsJsonAsync("/ledger/adjustments", new
            { externalAdjustmentId = id, customerId = "C00999", amount = 120.00m, reason = "Manual credit", occurredAt = "2026-11-11T14:05:00Z" });
        var reuse = await client.PostAsJsonAsync("/ledger/adjustments", new
            { externalAdjustmentId = id, customerId = "C00999", amount = 999.00m, reason = "Other", occurredAt = "2026-11-11T14:05:00Z" });

        Assert.Equal(HttpStatusCode.Conflict, reuse.StatusCode);
        Assert.Equal(1, await _db.CountAsync(id));
    }

    private sealed record BalanceDto(string CustomerId, decimal Balance, DateTime AsOf);
    private sealed record AdjustmentDto(string ExternalAdjustmentId, string Reason, decimal Amount);
}
