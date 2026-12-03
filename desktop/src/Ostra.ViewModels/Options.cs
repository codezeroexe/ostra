using Ostra.Core.Domain;

namespace Ostra.ViewModels;

/// <summary>A labelled value for pickers.</summary>
public sealed record Option<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public static class Options
{
    public static readonly IReadOnlyList<Option<VoucherType>> EntryTypes = new[]
    {
        new Option<VoucherType>(VoucherType.PMT, "Money out"),
        new Option<VoucherType>(VoucherType.RCT, "Money in"),
        new Option<VoucherType>(VoucherType.JNL, "Adjustment"),
        new Option<VoucherType>(VoucherType.CTR, "Transfer"),
    };

    public static readonly IReadOnlyList<Option<PaymentMode?>> PaymentModes = new[]
    {
        new Option<PaymentMode?>(null, "—"),
        new Option<PaymentMode?>(PaymentMode.Cash, "Cash"),
        new Option<PaymentMode?>(PaymentMode.Upi, "UPI"),
        new Option<PaymentMode?>(PaymentMode.Card, "Card"),
        new Option<PaymentMode?>(PaymentMode.Bank, "NEFT/RTGS/IMPS"),
        new Option<PaymentMode?>(PaymentMode.Cheque, "Cheque"),
    };

    public static readonly IReadOnlyList<Option<Side>> Sides = new[]
    {
        new Option<Side>(Side.Dr, "Debit"),
        new Option<Side>(Side.Cr, "Credit"),
    };

    /// <summary>The same two sides in everyday words, for the starting balances.</summary>
    public static IReadOnlyList<Option<Side>> OpeningSides { get; } = new[]
    {
        new Option<Side>(Side.Dr, "You have"),
        new Option<Side>(Side.Cr, "You owe"),
    };
}
