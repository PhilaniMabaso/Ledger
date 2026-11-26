using System.Globalization;
using System.Text.RegularExpressions;
using Ledger.Api.Contracts;
using Ledger.Core.Domain;

namespace Ledger.Api.Validation;

public static partial class CreateAdjustmentValidator
{
    public const int ExternalIdMaxLength = 100;
    public const int CustomerIdMaxLength = 50;
    public const int ReasonMaxLength = 200;
    public const int NotesMaxLength = 1000;

    public static readonly TimeSpan MaxFutureSkew = TimeSpan.FromMinutes(5);

    public const decimal MaxAbsAmount = 99_999_999_999_999_999.99m;

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex Iso8601WithOffset();

    public sealed record Result(NewAdjustment? Adjustment, IDictionary<string, string[]> Errors)
    {
        public bool IsValid => Adjustment is not null;
    }

    public static Result Validate(CreateAdjustmentRequest request, DateTime utcNow)
    {
        var errors = new Dictionary<string, List<string>>();
        void Error(string field, string message)
        {
            if (!errors.TryGetValue(field, out var list)) errors[field] = list = [];
            list.Add(message);
        }

        var externalId = request.ExternalAdjustmentId?.Trim();
        if (string.IsNullOrEmpty(externalId))
            Error("externalAdjustmentId", "externalAdjustmentId is required.");
        else if (externalId.Length > ExternalIdMaxLength)
            Error("externalAdjustmentId", $"externalAdjustmentId must be at most {ExternalIdMaxLength} characters.");

        var customerId = request.CustomerId?.Trim();
        if (!IsValidCustomerId(customerId, out var customerError))
            Error("customerId", customerError!);

        var amount = request.Amount;
        if (amount is null)
            Error("amount", "amount is required.");
        else if (amount.Value != decimal.Round(amount.Value, 2))
            Error("amount", "amount must have at most 2 decimal places.");
        else if (amount.Value == 0m)
            Error("amount", "amount must not be zero.");
        else if (Math.Abs(amount.Value) > MaxAbsAmount)
            Error("amount", "amount is out of range.");

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
            Error("reason", "reason is required.");
        else if (reason.Length > ReasonMaxLength)
            Error("reason", $"reason must be at most {ReasonMaxLength} characters.");

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (notes is { Length: > NotesMaxLength })
            Error("notes", $"notes must be at most {NotesMaxLength} characters.");

        DateTime occurredAtUtc = default;
        if (string.IsNullOrWhiteSpace(request.OccurredAt))
            Error("occurredAt", "occurredAt is required.");
        else if (!TryParseIso8601Utc(request.OccurredAt, out occurredAtUtc))
            Error("occurredAt", "occurredAt must be an ISO 8601 timestamp with a UTC offset, e.g. 2026-11-12T10:30:00Z.");
        else if (occurredAtUtc > utcNow + MaxFutureSkew)
            Error("occurredAt", "occurredAt must not be in the future.");

        if (errors.Count > 0)
            return new Result(null, errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));

        return new Result(
            new NewAdjustment(externalId!, customerId!, amount!.Value, reason!, notes, occurredAtUtc),
            new Dictionary<string, string[]>());
    }

    public static bool IsValidCustomerId(string? customerId, out string? error)
    {
        error = string.IsNullOrEmpty(customerId) ? "customerId is required."
            : customerId.Length > CustomerIdMaxLength ? $"customerId must be at most {CustomerIdMaxLength} characters."
            : !CustomerIdCharacters().IsMatch(customerId) ? "customerId may only contain letters, digits, '.', '_' and '-'."
            : null;
        return error is null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex CustomerIdCharacters();

    public static bool TryParseIso8601Utc(string value, out DateTime utc)
    {
        utc = default;
        if (!Iso8601WithOffset().IsMatch(value)) return false;
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto)) return false;
        utc = dto.UtcDateTime;
        return true;
    }
}
