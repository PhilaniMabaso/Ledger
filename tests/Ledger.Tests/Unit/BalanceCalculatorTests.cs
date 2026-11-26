using Ledger.Core;
using static Ledger.Tests.Unit.TestData;

namespace Ledger.Tests.Unit;

public class BalanceCalculatorTests
{
    [Fact]
    public void Empty_history_is_zero()
    {
        Assert.Equal(0.00m, BalanceCalculator.Calculate([], Now));
    }

    [Fact]
    public void Mix_of_positive_and_negative_adjustments_is_summed()
    {
        var entries = new[]
        {
            Entry(100.00m, Now.AddDays(-3)),
            Entry(-30.25m, Now.AddDays(-2)),
            Entry(250.00m, Now.AddDays(-1)),
            Entry(-44.25m, Now.AddHours(-1)),
        };

        Assert.Equal(275.50m, BalanceCalculator.Calculate(entries, Now));
    }

    [Fact]
    public void Out_of_order_occurredAt_values_give_the_same_balance()
    {
        var chronological = new[]
        {
            Entry(10.00m, Now.AddDays(-5)),
            Entry(-5.50m, Now.AddDays(-4)),
            Entry(20.10m, Now.AddDays(-3)),
            Entry(-0.60m, Now.AddDays(-2)),
        };
        var outOfOrder = new[] { chronological[2], chronological[0], chronological[3], chronological[1] };

        Assert.Equal(24.00m, BalanceCalculator.Calculate(chronological, Now));
        Assert.Equal(24.00m, BalanceCalculator.Calculate(outOfOrder, Now));
    }

    [Fact]
    public void Balance_can_go_negative()
    {
        var entries = new[] { Entry(20.00m, Now.AddDays(-1)), Entry(-50.00m, Now.AddHours(-1)) };

        Assert.Equal(-30.00m, BalanceCalculator.Calculate(entries, Now));
    }

    [Fact]
    public void Cents_are_not_lost_over_many_small_entries()
    {
        var entries = Enumerable.Range(0, 1000).Select(i => Entry(0.01m, Now.AddSeconds(-i - 1)));

        Assert.Equal(10.00m, BalanceCalculator.Calculate(entries, Now));
    }

    [Fact]
    public void Entries_after_asOf_are_excluded()
    {
        var entries = new[]
        {
            Entry(100.00m, Now.AddMinutes(-1)),
            Entry(100.00m, Now),
            Entry(999.99m, Now.AddSeconds(1)),
        };

        Assert.Equal(200.00m, BalanceCalculator.Calculate(entries, Now));
    }

    [Fact]
    public void Non_utc_asOf_is_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            BalanceCalculator.Calculate([], DateTime.SpecifyKind(Now, DateTimeKind.Unspecified)));
    }
}
