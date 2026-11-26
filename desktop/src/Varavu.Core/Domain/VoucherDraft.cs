namespace Varavu.Core.Domain;

/// <summary>A voucher being entered, before it has a number.</summary>
/// <remarks>
/// <see cref="Uuid"/> is fixed when the draft is created. Posting the same draft twice
/// (a double click, a retry after a crash) returns the voucher already posted instead of a second one.
/// </remarks>
public sealed record VoucherDraft(
    Guid Uuid,
    VoucherType Type,
    DateOnly Date,
    string Narration,
    IReadOnlyList<DraftLine> Lines,
    VoucherSource Source = VoucherSource.Pc)
{
    public static VoucherDraft New(VoucherType type, DateOnly date, string narration, params DraftLine[] lines) =>
        new(Guid.NewGuid(), type, date, narration, lines);

    public Money TotalDebit => Lines.Aggregate(Money.Zero, (sum, l) => sum + l.Debit);

    public Money TotalCredit => Lines.Aggregate(Money.Zero, (sum, l) => sum + l.Credit);

    public Money Difference => TotalDebit - TotalCredit;

    public bool IsBalanced => Difference.IsZero && !TotalDebit.IsZero;
}

public sealed record DraftLine(
    long AccountId,
    Money Debit,
    Money Credit,
    PaymentMode? PaymentMode = null,
    string? Reference = null,
    string? Memo = null)
{
    public static DraftLine Dr(long accountId, Money amount, PaymentMode? mode = null) => new(accountId, amount, Money.Zero, mode);

    public static DraftLine Cr(long accountId, Money amount, PaymentMode? mode = null) => new(accountId, Money.Zero, amount, mode);
}

/// <summary>One reason a voucher cannot be posted. <see cref="LineIndex"/> is 0-based, null for the whole voucher.</summary>
public sealed record ValidationError(string Field, string Message, int? LineIndex = null)
{
    public override string ToString() => LineIndex is int i ? $"Line {i + 1}: {Message}" : Message;
}

public sealed class VoucherValidationException : Exception
{
    public VoucherValidationException(IReadOnlyList<ValidationError> errors)
        : base(string.Join(Environment.NewLine, errors))
    {
        Errors = errors;
    }

    public IReadOnlyList<ValidationError> Errors { get; }
}
