using System.Globalization;
using Ledger.Web.Services;

namespace Ledger.Web.Models;

public sealed class CustomerLedgerViewModel
{
    public string? CustomerId { get; init; }
    public BalanceDto? Balance { get; init; }
    public IReadOnlyList<AdjustmentDto> Recent { get; init; } = [];
    public string? Error { get; init; }

    public bool HasSearched => !string.IsNullOrWhiteSpace(CustomerId);

    public static string Money(decimal value) => value.ToString("#,##0.00", CultureInfo.InvariantCulture);
    public static string Utc(DateTime value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
}
