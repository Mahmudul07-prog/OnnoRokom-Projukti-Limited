using StudentFeeLedger.Api.Domain;
using StudentFeeLedger.Api.Infrastructure;

namespace StudentFeeLedger.Tests;

public class FeeMathTests
{
    [Theory]
    [InlineData(175, 5000, 88)]      // 87.5 rounds UP to 88 (exact .5 goes up)
    [InlineData(100, 1500, 15)]      // 15%
    [InlineData(29501, 1500, 4425)]  // 4425.15 -> 4425
    [InlineData(10, 1250, 1)]        // 1.25 -> 1
    [InlineData(10, 1500, 2)]        // 1.5  -> 2
    [InlineData(1, 4999, 0)]         // 0.4999 -> 0
    [InlineData(1, 5000, 1)]         // 0.5 -> 1
    [InlineData(12345, 0, 0)]
    [InlineData(12345, 10000, 12345)]
    [InlineData(999, 3333, 333)]     // 33.33% of 999 = 332.9667 -> 333
    public void TotalDiscount_RoundsHalfUp(long fee, long bp, long expected) =>
        Assert.Equal(expected, FeeMath.TotalDiscount(fee, bp));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(15, 1500)]
    [InlineData(33.33, 3333)]
    [InlineData(100, 10000)]
    [InlineData(0.01, 1)]
    public void TryToBasisPoints_AcceptsUpToTwoDecimals(double percent, long expected)
    {
        Assert.True(FeeMath.TryToBasisPoints((decimal)percent, out var bp));
        Assert.Equal(expected, bp);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    [InlineData(150)]
    public void TryToBasisPoints_RejectsOutOfRange(double percent) =>
        Assert.False(FeeMath.TryToBasisPoints((decimal)percent, out _));

    [Fact]
    public void TryToBasisPoints_RejectsMoreThanTwoDecimals() =>
        Assert.False(FeeMath.TryToBasisPoints(10.001m, out _));

    [Theory]
    [InlineData(new long[] { 10000, 12500, 7001 }, 1500)]
    [InlineData(new long[] { 1, 1, 1 }, 5000)]
    [InlineData(new long[] { 3, 3, 3 }, 3333)]
    [InlineData(new long[] { 100 }, 2550)]
    [InlineData(new long[] { 7, 11, 13, 17, 19 }, 4950)]
    public void AllocateDiscount_AlwaysSumsToTotalAndNeverExceedsFee(long[] fees, long bp)
    {
        var total = FeeMath.TotalDiscount(fees.Sum(), bp);
        var parts = FeeMath.AllocateDiscount(fees, bp, total);
        Assert.Equal(total, parts.Sum());
        for (var i = 0; i < fees.Length; i++)
            Assert.InRange(parts[i], 0, fees[i]);
    }

    [Fact]
    public void AllocateDiscount_HoldsForManyRandomInputs()
    {
        var rnd = new Random(42);
        for (var run = 0; run < 5000; run++)
        {
            var fees = Enumerable.Range(0, rnd.Next(1, 8)).Select(_ => (long)rnd.Next(1, 200_000)).ToArray();
            var bp = rnd.Next(0, 10_001);
            var total = FeeMath.TotalDiscount(fees.Sum(), bp);
            var parts = FeeMath.AllocateDiscount(fees, bp, total);
            Assert.Equal(total, parts.Sum());
            for (var i = 0; i < fees.Length; i++) Assert.InRange(parts[i], 0, fees[i]);
        }
    }
}

public class ReceiptNumberTests
{
    [Fact]
    public void Format_IsTenDigitsWithBranchPrefix()
    {
        var r = ReceiptNumber.Format(100, 1);
        Assert.Equal("1000000001", r);
        Assert.Equal(10, r.Length);
        Assert.Equal("9999999999", ReceiptNumber.Format(999, 9_999_999));
        Assert.Equal((250, 42L), ReceiptNumber.Parse(ReceiptNumber.Format(250, 42)));
    }

    [Theory]
    [InlineData(99, 1)]
    [InlineData(1000, 1)]
    [InlineData(100, 0)]
    [InlineData(100, 10_000_000)]
    public void Format_RejectsOutOfRange(int code, long serial) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ReceiptNumber.Format(code, serial));
}

public class BangladeshTimeTests
{
    [Fact]
    public void DayRange_IsSixHoursBeforeUtcMidnight()
    {
        var (start, end) = BangladeshTime.DayRangeUtc(new DateOnly(2026, 12, 5));
        Assert.Equal(new DateTime(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc), end);
    }

    [Theory]
    [InlineData("2026-12-04T17:59:59Z", "2026-12-04")] // 23:59:59 in Dhaka
    [InlineData("2026-12-04T18:00:00Z", "2026-12-05")] // 00:00:00 in Dhaka
    [InlineData("2026-12-05T05:00:00Z", "2026-12-05")]
    public void DateOf_UsesDhakaDay(string utc, string expected) =>
        Assert.Equal(expected, BangladeshTime.DateOf(DateTime.Parse(utc, null, System.Globalization.DateTimeStyles.AdjustToUniversal)).ToString("yyyy-MM-dd"));

    [Theory]
    [InlineData("2026-12-05", true)]
    [InlineData("05-12-2026", false)]
    [InlineData("2026-13-01", false)]
    [InlineData("", false)]
    public void TryParseDate_IsStrict(string value, bool ok) => Assert.Equal(ok, BangladeshTime.TryParseDate(value, out _));
}

public class ValidateTests
{
    [Theory]
    [InlineData("01712345678", "01712345678")]
    [InlineData("+8801712345678", "01712345678")]
    [InlineData("8801712345678", "01712345678")]
    [InlineData("017-1234 5678", "01712345678")]
    public void Mobile_Normalises(string input, string expected) => Assert.Equal(expected, Validate.Mobile(input));

    [Theory]
    [InlineData("12345")]
    [InlineData("01012345678")]
    [InlineData("abc")]
    [InlineData("")]
    public void Mobile_RejectsInvalid(string input) => Assert.Throws<ApiException>(() => Validate.Mobile(input));

    [Theory]
    [InlineData(100.5)]
    [InlineData(0)]
    [InlineData(-5)]
    public void WholeTaka_RejectsInvalid(double v) => Assert.Throws<ApiException>(() => Validate.WholeTaka((decimal)v, "Amount"));

    [Fact]
    public void WholeTaka_AcceptsWholeNumbers() => Assert.Equal(2500, Validate.WholeTaka(2500m, "Amount"));

    [Fact]
    public void Instant_RequiresOffset()
    {
        Assert.Throws<ApiException>(() => Validate.Instant("2026-12-05T14:30:00", "receivedAt"));
        var dt = Validate.Instant("2026-12-05T14:30:00+06:00", "receivedAt");
        Assert.Equal(new DateTime(2026, 12, 5, 8, 30, 0, DateTimeKind.Utc), dt);
    }
}
