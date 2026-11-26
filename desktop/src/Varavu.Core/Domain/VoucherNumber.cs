using System.Globalization;

namespace Varavu.Core.Domain;

/// <summary>Voucher references like PMT/2026-27/00042: type, fiscal year, serial restarting each year per type.</summary>
public static class VoucherNumber
{
    public static string Format(VoucherType type, FiscalYear fy, int serial) =>
        string.Create(CultureInfo.InvariantCulture, $"{type}/{fy.Label}/{serial:00000}");

    public static bool TryParse(string? text, out VoucherType type, out FiscalYear fy, out int serial)
    {
        type = default;
        fy = default;
        serial = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] parts = text.Trim().Split('/');
        return parts.Length == 3
            && Enum.TryParse(parts[0], ignoreCase: true, out type)
            && Enum.IsDefined(type)
            && FiscalYear.TryParseLabel(parts[1], out fy)
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out serial)
            && serial > 0;
    }
}
