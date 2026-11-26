using System.Collections.Concurrent;
using Ledger.Core.Abstractions;
using Ledger.Core.Domain;

namespace Ledger.Tests.Unit;

internal sealed class FixedClock(DateTime utcNow) : IClock
{
    public DateTime UtcNow { get; set; } = utcNow;
}

internal sealed class InMemoryAdjustmentRepository : IAdjustmentRepository
{
    private readonly ConcurrentDictionary<string, Adjustment> _byExternalId = new(StringComparer.OrdinalIgnoreCase);
    private long _nextId;

    public IReadOnlyCollection<Adjustment> All => _byExternalId.Values.ToList();

    public Task<Adjustment?> TryInsertAsync(NewAdjustment a, CancellationToken ct = default)
    {
        var row = new Adjustment(Interlocked.Increment(ref _nextId), a.ExternalAdjustmentId, a.CustomerId,
            a.Amount, a.Reason, a.Notes, a.OccurredAtUtc, DateTime.UtcNow);
        return Task.FromResult(_byExternalId.TryAdd(a.ExternalAdjustmentId, row) ? row : null);
    }

    public Task<Adjustment?> GetByExternalIdAsync(string externalAdjustmentId, CancellationToken ct = default)
        => Task.FromResult(_byExternalId.GetValueOrDefault(externalAdjustmentId));

    public Task<IReadOnlyList<Adjustment>> GetByCustomerAsync(string customerId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<Adjustment>>(
            _byExternalId.Values.Where(a => a.CustomerId.Equals(customerId, StringComparison.OrdinalIgnoreCase)).ToList());

    public async Task<IReadOnlyList<Adjustment>> GetRecentByCustomerAsync(string customerId, int take, CancellationToken ct = default)
        => (await GetByCustomerAsync(customerId, ct))
            .OrderByDescending(a => a.OccurredAtUtc).ThenByDescending(a => a.Id).Take(take).ToList();
}

internal static class TestData
{
    public static readonly DateTime Now = new(2026, 11, 12, 10, 30, 5, DateTimeKind.Utc);

    private static long _id;

    public static Adjustment Entry(decimal amount, DateTime occurredAtUtc, string customerId = "C00123") =>
        new(Interlocked.Increment(ref _id), $"adj-{Guid.NewGuid():N}", customerId, amount, "Test", null,
            occurredAtUtc, occurredAtUtc);

    public static NewAdjustment New(string externalId = "adj-2026-0001", string customerId = "C00123",
        decimal amount = 50.00m, string reason = "Return", DateTime? occurredAtUtc = null) =>
        new(externalId, customerId, amount, reason, null, occurredAtUtc ?? Now.AddMinutes(-5));
}
