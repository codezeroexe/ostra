using System.Globalization;
using System.Text;

namespace Varavu.Core.Domain;

/// <summary>
/// An amount of Indian Rupees held as whole paise (₹125.50 = 12550).
/// Money is never stored or summed as floating point.
/// </summary>
public readonly record struct Money(long Paise) : IComparable<Money>
{
    public static readonly Money Zero = new(0);

    public static Money FromRupees(decimal rupees)
    {
        decimal paise = rupees * 100m;
        if (paise != decimal.Truncate(paise))
        {
            throw new ArgumentException("Amounts can have at most two decimal places.", nameof(rupees));
        }

        return new Money(checked((long)paise));
    }

    public decimal Rupees => Paise / 100m;

    public bool IsZero => Paise == 0;

    public bool IsNegative => Paise < 0;

    public Money Abs() => new(Math.Abs(Paise));

    public static Money operator +(Money a, Money b) => new(checked(a.Paise + b.Paise));

    public static Money operator -(Money a, Money b) => new(checked(a.Paise - b.Paise));

    public static Money operator -(Money a) => new(checked(-a.Paise));

    public static bool operator <(Money a, Money b) => a.Paise < b.Paise;

    public static bool operator >(Money a, Money b) => a.Paise > b.Paise;

    public static bool operator <=(Money a, Money b) => a.Paise <= b.Paise;

    public static bool operator >=(Money a, Money b) => a.Paise >= b.Paise;

    public int CompareTo(Money other) => Paise.CompareTo(other.Paise);

    /// <summary>
    /// Parses what a person types: "1250", "1,250.5", "₹ 1,25,000.00", "Rs. 40".
    /// Rejects more than two decimal places and anything that is not a number.
    /// </summary>
    public static bool TryParse(string? text, out Money money)
    {
        money = Zero;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string cleaned = text.Trim();
        foreach (string prefix in new[] { "₹", "Rs.", "Rs", "INR" })
        {
            if (cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[prefix.Length..].TrimStart();
                break;
            }
        }

        cleaned = cleaned.Replace(",", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(cleaned, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal rupees))
        {
            return false;
        }

        decimal paise = rupees * 100m;
        if (paise != decimal.Truncate(paise) || paise > long.MaxValue || paise < long.MinValue)
        {
            return false;
        }

        money = new Money((long)paise);
        return true;
    }

    /// <summary>Indian digit grouping without symbol: 1234567.5 → "12,34,567.50".</summary>
    public string ToIndianString()
    {
        long abs = Math.Abs(Paise);
        string rupees = GroupIndian(abs / 100);
        string text = string.Create(CultureInfo.InvariantCulture, $"{rupees}.{abs % 100:00}");
        return Paise < 0 ? "-" + text : text;
    }

    /// <summary>With the rupee symbol: "₹12,34,567.50".</summary>
    public string ToDisplayString() => Paise < 0 ? "-₹" + Abs().ToIndianString() : "₹" + ToIndianString();

    public override string ToString() => ToDisplayString();

    private static string GroupIndian(long rupees)
    {
        string digits = rupees.ToString(CultureInfo.InvariantCulture);
        if (digits.Length <= 3)
        {
            return digits;
        }

        string lastThree = digits[^3..];
        string rest = digits[..^3];
        var sb = new StringBuilder();
        int firstGroup = rest.Length % 2;
        if (firstGroup > 0)
        {
            sb.Append(rest[..firstGroup]);
        }

        for (int i = firstGroup; i < rest.Length; i += 2)
        {
            if (sb.Length > 0)
            {
                sb.Append(',');
            }

            sb.Append(rest, i, 2);
        }

        return sb.Append(',').Append(lastThree).ToString();
    }
}
