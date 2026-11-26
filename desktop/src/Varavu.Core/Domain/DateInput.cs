using System.Globalization;

namespace Varavu.Core.Domain;

/// <summary>
/// Reads and writes dates the way the requirements ask (§3.3): shown as dd/mm/yyyy,
/// typed as dd/mm/yyyy, dd/mm/yy, dd-mm-yyyy, dd.mm.yyyy, yyyy-mm-dd, or short forms "5" and "5/11".
/// Day always comes before month.
/// </summary>
public static class DateInput
{
    public const string DisplayFormat = "dd/MM/yyyy";

    public const string StorageFormat = "yyyy-MM-dd";

    /// <summary>Parses a full date. A two-digit year is read as the nearest such year to today.</summary>
    public static bool TryParse(string? text, out DateOnly date) =>
        TryParse(text, DateOnly.FromDateTime(DateTime.Today), out date);

    /// <summary>
    /// Parses a date relative to <paramref name="reference"/> (normally today):
    /// a bare day ("5") is that day of the reference month; day/month ("5/11") is that day in the
    /// reference's financial year; a two-digit year ("25/11/26") follows <see cref="NearestYear"/>,
    /// so "62" means 1962 in 2026, never 2062.
    /// </summary>
    public static bool TryParse(string? text, DateOnly reference, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        string[] parts = trimmed.Split('/', '-', '.');

        // ISO yyyy-mm-dd.
        if (parts.Length == 3 && parts[0].Length == 4)
        {
            return DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }

        if (parts.Length is < 1 or > 3 || parts.Any(p => p.Length is 0 or > 4 || !p.All(char.IsAsciiDigit)))
        {
            return false;
        }

        int day = int.Parse(parts[0], CultureInfo.InvariantCulture);
        int month = parts.Length >= 2 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : reference.Month;
        int year;
        if (parts.Length == 3)
        {
            year = int.Parse(parts[2], CultureInfo.InvariantCulture);
            if (parts[2].Length == 2)
            {
                year = NearestYear(year, reference.Year);
            }
            else if (parts[2].Length != 4)
            {
                return false;
            }
        }
        else if (parts.Length == 2)
        {
            // Day and month: the year that puts it in the reference's financial year.
            FiscalYear fy = FiscalYear.For(reference);
            year = month >= 4 ? fy.StartYear : fy.StartYear + 1;
        }
        else
        {
            year = reference.Year;
        }

        if (parts[0].Length > 2 || (parts.Length >= 2 && parts[1].Length > 2) || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        date = new DateOnly(year, month, day);
        return true;
    }

    /// <summary>
    /// Reads a two-digit year the way spreadsheets do: the year ending in those digits that lies
    /// within 20 years after, or 79 years before, <paramref name="referenceYear"/>. In 2026, 27 is
    /// 2027 but 62 is 1962, so a typo like 25/11/62 lands in an obviously wrong year (and is flagged)
    /// instead of quietly posting to 2062.
    /// </summary>
    public static int NearestYear(int twoDigits, int referenceYear)
    {
        int year = referenceYear - (referenceYear % 100) + twoDigits;
        if (year > referenceYear + 20)
        {
            year -= 100;
        }
        else if (year < referenceYear - 79)
        {
            year += 100;
        }

        return year;
    }

    public static string ToDisplay(DateOnly date) => date.ToString(DisplayFormat, CultureInfo.InvariantCulture);

    public static string ToStorage(DateOnly date) => date.ToString(StorageFormat, CultureInfo.InvariantCulture);

    public static DateOnly FromStorage(string text) => DateOnly.ParseExact(text, StorageFormat, CultureInfo.InvariantCulture);
}
