namespace Varavu.Core.Domain;

public sealed record AccountGroup(long Id, string Name, long? ParentId, GroupNature Nature, int SortOrder);

/// <summary>A general-ledger account. <see cref="NormalSide"/> is the side its balance normally sits on.</summary>
public sealed record Account(
    long Id,
    string Code,
    string Name,
    long GroupId,
    Side NormalSide,
    bool IsActive,
    bool IsSystem);

public sealed record FiscalYearRecord(long Id, FiscalYear Year, bool IsClosed)
{
    public string Label => Year.Label;
}

public sealed record VoucherLine(
    int LineNo,
    long AccountId,
    Money Debit,
    Money Credit,
    PaymentMode? PaymentMode,
    string? Reference,
    string? Memo);

public sealed record Voucher(
    long Id,
    Guid Uuid,
    long FiscalYearId,
    VoucherType Type,
    int Serial,
    string Number,
    DateOnly Date,
    string Narration,
    VoucherStatus Status,
    VoucherSource Source,
    string? VoidReason,
    long? ReplacedById,
    IReadOnlyList<VoucherLine> Lines,
    DateTime CreatedUtc = default)
{
    /// <summary>When the entry was recorded, in Indian Standard Time (UTC+5:30), as shown to the user.</summary>
    public DateTime CreatedLocal => CreatedUtc.AddHours(5).AddMinutes(30);

    public Money TotalDebit => Lines.Aggregate(Money.Zero, (sum, l) => sum + l.Debit);

    public Money TotalCredit => Lines.Aggregate(Money.Zero, (sum, l) => sum + l.Credit);
}

public sealed record OpeningBalance(long AccountId, long FiscalYearId, Money Amount, Side Side);

/// <summary>An account's position for a fiscal year: opening, movement in the year, closing.</summary>
public sealed record AccountBalance(
    Account Account,
    GroupNature Nature,
    Money OpeningDebit,
    Money OpeningCredit,
    Money PeriodDebit,
    Money PeriodCredit)
{
    /// <summary>Signed closing balance: positive is debit, negative is credit.</summary>
    public Money Net => OpeningDebit - OpeningCredit + PeriodDebit - PeriodCredit;

    public Side ClosingSide => Net.IsNegative ? Side.Cr : Side.Dr;

    public Money Closing => Net.Abs();
}
