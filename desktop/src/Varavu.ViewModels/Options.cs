using Varavu.Core.Domain;

namespace Varavu.ViewModels;

/// <summary>A labelled value for pickers.</summary>
public sealed record Option<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record AccountOption(long Id, string Code, string Name, bool IsActive)
{
    public string Label => $"{Code}  {Name}";

    public override string ToString() => Label;

    public static AccountOption From(Account a) => new(a.Id, a.Code, a.Name, a.IsActive);
}

public static class Options
{
    public static readonly IReadOnlyList<Option<VoucherType>> EntryTypes = new[]
    {
        new Option<VoucherType>(VoucherType.PMT, "Payment"),
        new Option<VoucherType>(VoucherType.RCT, "Receipt"),
        new Option<VoucherType>(VoucherType.JNL, "Journal"),
        new Option<VoucherType>(VoucherType.CTR, "Contra"),
    };

    public static readonly IReadOnlyList<Option<PaymentMode?>> PaymentModes = new[]
    {
        new Option<PaymentMode?>(null, "—"),
        new Option<PaymentMode?>(PaymentMode.Cash, "Cash"),
        new Option<PaymentMode?>(PaymentMode.Upi, "UPI"),
        new Option<PaymentMode?>(PaymentMode.Card, "Card"),
        new Option<PaymentMode?>(PaymentMode.Bank, "Bank"),
        new Option<PaymentMode?>(PaymentMode.Cheque, "Cheque"),
    };

    public static readonly IReadOnlyList<Option<Side>> Sides = new[]
    {
        new Option<Side>(Side.Dr, "Dr"),
        new Option<Side>(Side.Cr, "Cr"),
    };
}
