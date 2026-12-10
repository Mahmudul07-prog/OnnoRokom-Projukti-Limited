namespace StudentFeeLedger.Api.Domain;

/// <summary>
/// Pure fee / discount arithmetic. Everything is integer maths (whole taka, discount in basis points)
/// so rounding is exact and identical on every instance.
/// </summary>
public static class FeeMath
{
    public const long BasisPointsPerHundredPercent = 10_000; // 100.00 % == 10_000 bp

    /// <summary>Converts a percentage with at most 2 decimals (0..100) to basis points, or returns false.</summary>
    public static bool TryToBasisPoints(decimal percent, out long basisPoints)
    {
        basisPoints = 0;
        if (percent < 0m || percent > 100m) return false;
        var scaled = percent * 100m;
        if (scaled != decimal.Truncate(scaled)) return false; // more than 2 decimal places
        basisPoints = (long)scaled;
        return true;
    }

    /// <summary>total discount = totalFee x percent / 100, rounded to whole taka, exact .5 rounds UP (87.5 -> 88).</summary>
    public static long TotalDiscount(long totalFee, long basisPoints)
    {
        // round-half-up of n/d for non-negative integers == floor((2n + d) / 2d)
        var n = checked(totalFee * basisPoints);
        return (2 * n + BasisPointsPerHundredPercent) / (2 * BasisPointsPerHundredPercent);
    }

    /// <summary>
    /// Splits <paramref name="totalDiscount"/> across courses proportionally to their fee using the
    /// largest-remainder method, so the per-course discounts always add up exactly to the total.
    /// </summary>
    public static long[] AllocateDiscount(IReadOnlyList<long> fees, long basisPoints, long totalDiscount)
    {
        var result = new long[fees.Count];
        var remainders = new long[fees.Count];
        long assigned = 0;
        for (var i = 0; i < fees.Count; i++)
        {
            var exact = checked(fees[i] * basisPoints);
            result[i] = exact / BasisPointsPerHundredPercent;
            remainders[i] = exact % BasisPointsPerHundredPercent;
            assigned += result[i];
        }

        var leftover = totalDiscount - assigned;
        var order = Enumerable.Range(0, fees.Count)
            .OrderByDescending(i => remainders[i])
            .ThenBy(i => i)
            .ToArray();
        for (var k = 0; k < leftover && k < order.Length; k++)
            result[order[k]]++;

        return result;
    }
}
