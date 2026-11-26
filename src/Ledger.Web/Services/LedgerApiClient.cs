using System.Net;
using Microsoft.AspNetCore.Mvc;

namespace Ledger.Web.Services;

public sealed record BalanceDto(string CustomerId, decimal Balance, DateTime AsOf);

public sealed record AdjustmentDto(
    string ExternalAdjustmentId, string CustomerId, decimal Amount, string Reason, string? Notes,
    DateTime OccurredAt, DateTime RecordedAt);

public sealed record LedgerLookup(BalanceDto? Balance, IReadOnlyList<AdjustmentDto> Recent, string? Error)
{
    public static LedgerLookup Failed(string error) => new(null, [], error);
}

public sealed class LedgerApiClient(HttpClient http, ILogger<LedgerApiClient> logger)
{
    public async Task<LedgerLookup> LookupAsync(string customerId, int recent, CancellationToken ct)
    {
        var id = Uri.EscapeDataString(customerId);
        try
        {
            var balanceTask = http.GetAsync($"ledger/customers/{id}/balance", ct);
            var recentTask = http.GetAsync($"ledger/customers/{id}/adjustments?take={recent}", ct);
            using var balanceResponse = await balanceTask;
            using var recentResponse = await recentTask;

            if (!balanceResponse.IsSuccessStatusCode)
                return LedgerLookup.Failed(await DescribeFailureAsync(balanceResponse, ct));

            var balance = await balanceResponse.Content.ReadFromJsonAsync<BalanceDto>(ct);
            var adjustments = recentResponse.IsSuccessStatusCode
                ? await recentResponse.Content.ReadFromJsonAsync<List<AdjustmentDto>>(ct) ?? []
                : [];

            return new LedgerLookup(balance, adjustments, null);
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "Ledger API unreachable at {BaseAddress}", http.BaseAddress);
            return LedgerLookup.Failed($"The Ledger API is not reachable at {http.BaseAddress}. Is it running?");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return LedgerLookup.Failed("The Ledger API did not respond in time. Please try again.");
        }
    }

    private static async Task<string> DescribeFailureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(ct);
            var messages = problem?.Errors.SelectMany(e => e.Value).ToArray();
            if (messages is { Length: > 0 }) return string.Join(" ", messages);
        }
        return $"The Ledger API returned an error ({(int)response.StatusCode} {response.ReasonPhrase}).";
    }
}
