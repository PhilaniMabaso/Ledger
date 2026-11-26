using System.Globalization;
using Ledger.Api.Contracts;
using Ledger.Api.Validation;
using static Ledger.Tests.Unit.TestData;

namespace Ledger.Tests.Unit;

public class CreateAdjustmentValidatorTests
{
    private static CreateAdjustmentRequest Valid() =>
        new("adj-2026-0001", "C00123", 50.00m, "Return", "2026-11-12T10:30:00Z", "RMA-441");

    [Fact]
    public void Valid_request_maps_to_adjustment()
    {
        var result = CreateAdjustmentValidator.Validate(Valid(), Now);

        Assert.True(result.IsValid);
        var a = result.Adjustment!;
        Assert.Equal("adj-2026-0001", a.ExternalAdjustmentId);
        Assert.Equal(50.00m, a.Amount);
        Assert.Equal(new DateTime(2026, 11, 12, 10, 30, 0, DateTimeKind.Utc), a.OccurredAtUtc);
        Assert.Equal(DateTimeKind.Utc, a.OccurredAtUtc.Kind);
    }

    [Fact]
    public void Offset_timestamps_are_normalised_to_utc()
    {
        var result = CreateAdjustmentValidator.Validate(Valid() with { OccurredAt = "2026-11-12T12:30:00+02:00" }, Now);

        Assert.Equal(new DateTime(2026, 11, 12, 10, 30, 0, DateTimeKind.Utc), result.Adjustment!.OccurredAtUtc);
    }

    [Fact]
    public void Missing_fields_are_all_reported()
    {
        var result = CreateAdjustmentValidator.Validate(new CreateAdjustmentRequest(null, " ", null, null, null, null), Now);

        Assert.False(result.IsValid);
        Assert.Equivalent(
            new[] { "externalAdjustmentId", "customerId", "amount", "reason", "occurredAt" },
            result.Errors.Keys);
    }

    [Theory]
    [InlineData("10.001")]
    [InlineData("-0.005")]
    public void More_than_two_decimal_places_is_rejected(string amount)
    {
        var result = CreateAdjustmentValidator.Validate(Valid() with { Amount = decimal.Parse(amount, CultureInfo.InvariantCulture) }, Now);

        Assert.Contains("amount", result.Errors.Keys);
    }

    [Fact]
    public void Trailing_zero_scale_is_accepted()
    {
        Assert.True(CreateAdjustmentValidator.Validate(Valid() with { Amount = 50.000m }, Now).IsValid);
    }

    [Fact]
    public void Zero_amount_is_rejected()
    {
        Assert.Contains("amount", CreateAdjustmentValidator.Validate(Valid() with { Amount = 0m }, Now).Errors.Keys);
    }

    [Fact]
    public void Negative_amount_is_allowed()
    {
        Assert.True(CreateAdjustmentValidator.Validate(Valid() with { Amount = -75.25m }, Now).IsValid);
    }

    [Theory]
    [InlineData("2026-11-12T10:30:00")]
    [InlineData("12/11/2026 10:30")]
    [InlineData("not a date")]
    public void Timestamps_without_offset_or_not_iso_are_rejected(string occurredAt)
    {
        var result = CreateAdjustmentValidator.Validate(Valid() with { OccurredAt = occurredAt }, Now);

        Assert.Contains("occurredAt", result.Errors.Keys);
    }

    [Fact]
    public void Future_occurredAt_beyond_skew_is_rejected()
    {
        var future = Now.AddMinutes(10).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        Assert.Contains("occurredAt", CreateAdjustmentValidator.Validate(Valid() with { OccurredAt = future }, Now).Errors.Keys);
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("C 00123")]
    [InlineData("C00123?x")]
    public void CustomerId_with_url_unsafe_characters_is_rejected(string customerId)
    {
        Assert.Contains("customerId", CreateAdjustmentValidator.Validate(Valid() with { CustomerId = customerId }, Now).Errors.Keys);
    }

    [Fact]
    public void Inputs_are_trimmed_and_blank_notes_become_null()
    {
        var result = CreateAdjustmentValidator.Validate(
            Valid() with { ExternalAdjustmentId = "  adj-1 ", CustomerId = " C1 ", Notes = "   " }, Now);

        Assert.Equal("adj-1", result.Adjustment!.ExternalAdjustmentId);
        Assert.Equal("C1", result.Adjustment.CustomerId);
        Assert.Null(result.Adjustment.Notes);
    }
}
