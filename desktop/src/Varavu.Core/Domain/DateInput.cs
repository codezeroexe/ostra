using System.Globalization;

namespace Varavu.Core.Domain;

/// <summary>
/// Reads and writes dates the way the requirements ask (§3.3): shown as dd/mm/yyyy,
/// typed as dd/mm/yyyy, dd/mm/yy, dd-mm-yyyy, dd.mm.yyyy or yyyy-mm-dd. Day always comes before month.
/// </summary>
public static class DateInput
{
    public const string DisplayFormat = "dd/MM/yyyy";

    public const string StorageFormat = "yyyy-MM-dd";

    private static readonly string[] Accepted =
    {
        "d/M/yyyy", "d-M-yyyy", "d.M.yyyy",
        "d/M/yy", "d-M-yy", "d.M.yy",
        "yyyy-MM-dd",
    };

    public static bool TryParse(string? text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        foreach (string format in Accepted)
        {
            if (DateOnly.TryParseExact(trimmed, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsed))
            {
                // A two-digit year always means 20yy: this is a ledger, not a birth register.
                if (format.EndsWith("yy", StringComparison.Ordinal) && !format.EndsWith("yyyy", StringComparison.Ordinal) && parsed.Year < 2000)
                {
                    parsed = parsed.AddYears(100);
                }

                date = parsed;
                return true;
            }
        }

        return false;
    }

    public static string ToDisplay(DateOnly date) => date.ToString(DisplayFormat, CultureInfo.InvariantCulture);

    public static string ToStorage(DateOnly date) => date.ToString(StorageFormat, CultureInfo.InvariantCulture);

    public static DateOnly FromStorage(string text) => DateOnly.ParseExact(text, StorageFormat, CultureInfo.InvariantCulture);
}
