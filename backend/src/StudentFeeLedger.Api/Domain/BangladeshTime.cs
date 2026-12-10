using System.Globalization;

namespace StudentFeeLedger.Api.Domain;

/// <summary>
/// "A day" in this system is always a Bangladesh day (Asia/Dhaka, UTC+6, no DST), regardless of the
/// server's time zone. A fixed offset is used on purpose: it does not depend on tzdata being present
/// in the container and Bangladesh has not observed DST since 2009.
/// </summary>
public static class BangladeshTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(6);
    public const string ZoneName = "Asia/Dhaka";

    public static DateOnly DateOf(DateTime utc)
    {
        var u = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return DateOnly.FromDateTime(u.Add(Offset));
    }

    public static DateOnly Today() => DateOf(DateTime.UtcNow);

    /// <summary>Half-open UTC interval [start, end) that covers the given Dhaka calendar day.</summary>
    public static (DateTime StartUtc, DateTime EndUtc) DayRangeUtc(DateOnly dhakaDate)
    {
        var startLocal = dhakaDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startUtc = DateTime.SpecifyKind(startLocal - Offset, DateTimeKind.Utc);
        return (startUtc, startUtc.AddDays(1));
    }

    public static bool TryParseDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
