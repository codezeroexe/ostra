using System.Globalization;

namespace Ostra.ViewModels;

public static class DateMistakes
{
    /// <summary>What to say about a date that cannot be read.</summary>
    public static string For(string text)
    {
        string[] p = text.Trim().Split('/', '-', '.');
        if (p.Length >= 2 && int.TryParse(p[0], out int day) && int.TryParse(p[1], out int month) && month is >= 1 and <= 12
            && day is > 0 and <= 31 && day > DateTime.DaysInMonth(Year(p), month))
        {
            return $"There is no {day} {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month)}. Use dd/mm/yyyy.";
        }

        return "That is not a date. Use dd/mm/yyyy.";
    }

    // Without a four-digit year, assume a leap year so 29/02 is never called impossible.
    private static int Year(string[] p) => p.Length > 2 && p[2].Length == 4 && int.TryParse(p[2], out int y) && y > 0 ? y : 2024;
}
