using System.Globalization;
using System.Text.RegularExpressions;

namespace StudentFeeLedger.Api.Infrastructure;

/// <summary>Small, explicit input validation helpers. Messages are written for the person using the UI.</summary>
public static partial class Validate
{
    public const long MaxMoney = 10_000_000_000; // 1,000 crore taka - a sanity ceiling, far above any real fee

    public static string Text(string? value, string field, int min, int max)
    {
        var v = (value ?? string.Empty).Trim();
        if (v.Length < min)
            throw ApiException.BadRequest(min <= 1 ? $"{field} is required." : $"{field} must be at least {min} characters.");
        if (v.Length > max)
            throw ApiException.BadRequest($"{field} must be at most {max} characters.");
        return v;
    }

    public static string? OptionalText(string? value, string field, int max)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        if (v.Length > max) throw ApiException.BadRequest($"{field} must be at most {max} characters.");
        return v;
    }

    /// <summary>Whole taka only: rejects missing values, decimals, zero/negatives and absurd amounts.</summary>
    public static long WholeTaka(decimal? value, string field)
    {
        if (value is null) throw ApiException.BadRequest($"{field} is required.");
        if (value != decimal.Truncate(value.Value))
            throw ApiException.BadRequest($"{field} must be a whole number of taka (no paisa).");
        if (value <= 0) throw ApiException.BadRequest($"{field} must be greater than zero.");
        if (value > MaxMoney) throw ApiException.BadRequest($"{field} is too large.");
        return (long)value.Value;
    }

    /// <summary>Normalises Bangladeshi mobile numbers (01XXXXXXXXX, +8801..., 8801...) to 01XXXXXXXXX.</summary>
    public static string Mobile(string? value)
    {
        var digits = new string((value ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("880") && digits.Length == 13) digits = digits[2..];
        if (!MobileRegex().IsMatch(digits))
            throw ApiException.BadRequest("Enter a valid Bangladeshi mobile number (11 digits, e.g. 01712345678).");
        return digits;
    }

    /// <summary>Parses an ISO-8601 instant. An explicit offset (Z or +hh:mm) is mandatory: a bare local time is ambiguous.</summary>
    public static DateTime? Instant(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (!OffsetRegex().IsMatch(v))
            throw ApiException.BadRequest($"{field} must include a time zone offset, e.g. 2026-12-05T14:30:00+06:00.");
        if (!DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            throw ApiException.BadRequest($"{field} is not a valid date and time.");
        return parsed.UtcDateTime;
    }

    public static string? IdempotencyKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var k = key.Trim();
        if (k.Length > 100) throw ApiException.BadRequest("Idempotency-Key must be at most 100 characters.");
        return k;
    }

    [GeneratedRegex(@"^01[3-9][0-9]{8}$")]
    private static partial Regex MobileRegex();

    [GeneratedRegex(@"(Z|z|[+-]\d{2}:?\d{2})$")]
    private static partial Regex OffsetRegex();
}
