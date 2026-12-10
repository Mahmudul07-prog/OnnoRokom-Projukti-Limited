namespace StudentFeeLedger.Api.Domain;

/// <summary>
/// Receipt number layout (always exactly 10 digits):
/// <code>BBB SSSSSSS</code>
/// BBB = 3-digit branch code (100..999, so it never starts with 0), SSSSSSS = 7-digit per-branch serial starting at 0000001.
/// </summary>
public static class ReceiptNumber
{
    public const long MaxSerial = 9_999_999;

    public static string Format(int branchCode, long serial)
    {
        if (branchCode is < 100 or > 999) throw new ArgumentOutOfRangeException(nameof(branchCode));
        if (serial is < 1 or > MaxSerial) throw new ArgumentOutOfRangeException(nameof(serial));
        return $"{branchCode}{serial:D7}";
    }

    public static (int BranchCode, long Serial) Parse(string receipt)
    {
        if (receipt.Length != 10 || !receipt.All(char.IsAsciiDigit))
            throw new FormatException("A receipt number is exactly 10 digits.");
        return (int.Parse(receipt[..3]), long.Parse(receipt[3..]));
    }
}
