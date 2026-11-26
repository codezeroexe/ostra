namespace Varavu.Core.Domain;

/// <summary>The accounting class of a group. Decides where it sits in reports and at year-end.</summary>
public enum GroupNature
{
    Asset,
    Liability,
    Equity,
    Income,
    Expense,
}

/// <summary>Debit or credit.</summary>
public enum Side
{
    Dr,
    Cr,
}

public enum VoucherType
{
    /// <summary>Payment: money going out.</summary>
    PMT,

    /// <summary>Receipt: money coming in.</summary>
    RCT,

    /// <summary>Journal: adjustments, non-cash entries.</summary>
    JNL,

    /// <summary>Contra: between cash and bank, or bank and bank.</summary>
    CTR,

    /// <summary>Opening balances for a fiscal year.</summary>
    OPN,

    /// <summary>Year-end closing entry.</summary>
    CLS,
}

public enum VoucherStatus
{
    /// <summary>Only exists inside the posting transaction, before the balance check passes.</summary>
    Draft,
    Posted,
    Void,
}

public enum VoucherSource
{
    Pc,
    Phone,
}

public enum PaymentMode
{
    Cash,
    Upi,
    Card,
    Bank,
    Cheque,
}

public static class EnumText
{
    public static string ToDb(this GroupNature v) => v.ToString().ToLowerInvariant();

    public static string ToDb(this VoucherStatus v) => v.ToString().ToLowerInvariant();

    public static string ToDb(this VoucherSource v) => v.ToString().ToLowerInvariant();

    public static string ToDb(this PaymentMode v) => v.ToString().ToLowerInvariant();

    public static string ToDb(this Side v) => v.ToString();

    public static string ToDb(this VoucherType v) => v.ToString();

    public static T Parse<T>(string text)
        where T : struct, Enum => Enum.Parse<T>(text, ignoreCase: true);

    /// <summary>The side on which an account of this nature normally carries its balance.</summary>
    public static Side NormalSide(this GroupNature nature) =>
        nature is GroupNature.Asset or GroupNature.Expense ? Side.Dr : Side.Cr;

    /// <summary>Balance-sheet natures carry forward into the next year; income and expense close to capital.</summary>
    public static bool CarriesForward(this GroupNature nature) =>
        nature is GroupNature.Asset or GroupNature.Liability or GroupNature.Equity;
}
