using Ledger.Core.Domain;

namespace Ledger.Core;

public static class BalanceCalculator
{
    public static decimal Calculate(IEnumerable<Adjustment> entries, DateTime asOfUtc)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (asOfUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("asOfUtc must be a UTC DateTime.", nameof(asOfUtc));

        var balance = 0.00m;
        foreach (var entry in entries)
        {
            if (entry.OccurredAtUtc <= asOfUtc)
                balance += entry.Amount;
        }
        return balance;
    }
}
