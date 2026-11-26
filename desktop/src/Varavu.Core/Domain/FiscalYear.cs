using System.Globalization;

namespace Varavu.Core.Domain;

/// <summary>An Indian fiscal year, 1 April to 31 March. Labelled "2026-27".</summary>
public readonly record struct FiscalYear(int StartYear)
{
    public DateOnly Start => new(StartYear, 4, 1);

    public DateOnly End => new(StartYear + 1, 3, 31);

    public string Label => string.Create(CultureInfo.InvariantCulture, $"{StartYear}-{(StartYear + 1) % 100:00}");

    public FiscalYear Next => new(StartYear + 1);

    public FiscalYear Previous => new(StartYear - 1);

    public bool Contains(DateOnly date) => date >= Start && date <= End;

    public static FiscalYear For(DateOnly date) => new(date.Month >= 4 ? date.Year : date.Year - 1);

    public static bool TryParseLabel(string? label, out FiscalYear fy)
    {
        fy = default;
        if (label is null || label.Length != 7 || label[4] != '-')
        {
            return false;
        }

        if (!int.TryParse(label.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int start)
            || !int.TryParse(label.AsSpan(5, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int endTwo)
            || (start + 1) % 100 != endTwo)
        {
            return false;
        }

        fy = new FiscalYear(start);
        return true;
    }

    public override string ToString() => Label;
}
