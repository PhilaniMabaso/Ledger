using Ledger.Core;
using Ledger.Core.Domain;
using static Ledger.Tests.Unit.TestData;

namespace Ledger.Tests.Unit;

public class LedgerServiceTests
{
    private readonly InMemoryAdjustmentRepository _repo = new();
    private readonly FixedClock _clock = new(Now);
    private LedgerService Service => new(_repo, _clock);

    [Fact]
    public async Task First_submission_is_created()
    {
        var outcome = await Service.RecordAsync(New());

        Assert.Equal(RecordStatus.Created, outcome.Status);
        Assert.Single(_repo.All);
    }

    [Fact]
    public async Task Retry_with_same_customer_and_amount_returns_original_without_new_row()
    {
        var first = await Service.RecordAsync(New(reason: "Manual credit"));
        var retry = await Service.RecordAsync(New(reason: "Manual credit (retry)", occurredAtUtc: Now.AddMinutes(-4)));

        Assert.Equal(RecordStatus.AlreadyRecorded, retry.Status);
        Assert.Equal(first.Adjustment, retry.Adjustment);
        Assert.Single(_repo.All);
    }

    [Theory]
    [InlineData("C00999", 50.00)]
    [InlineData("C00123", 51.00)]
    public async Task Same_id_with_different_customer_or_amount_is_a_conflict(string customerId, decimal amount)
    {
        await Service.RecordAsync(New());
        var second = await Service.RecordAsync(New(customerId: customerId, amount: amount));

        Assert.Equal(RecordStatus.Conflict, second.Status);
        Assert.Single(_repo.All);
    }

    [Fact]
    public async Task Different_ids_are_both_recorded()
    {
        await Service.RecordAsync(New(externalId: "adj-1"));
        await Service.RecordAsync(New(externalId: "adj-2"));

        Assert.Equal(2, _repo.All.Count);
    }

    [Fact]
    public async Task Balance_is_computed_from_stored_entries_as_of_the_clock()
    {
        await Service.RecordAsync(New(externalId: "a", amount: 300.00m));
        await Service.RecordAsync(New(externalId: "b", amount: -24.50m));
        await Service.RecordAsync(New(externalId: "other", customerId: "C00999", amount: 1000.00m));

        var balance = await Service.GetBalanceAsync("C00123");

        Assert.Equal(275.50m, balance.Balance);
        Assert.Equal(Now, balance.AsOfUtc);
    }

    [Fact]
    public async Task Unknown_customer_has_zero_balance()
    {
        var balance = await Service.GetBalanceAsync("NOBODY");

        Assert.Equal(0.00m, balance.Balance);
    }
}
