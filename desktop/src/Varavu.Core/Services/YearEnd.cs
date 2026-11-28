using Varavu.Core.Data;
using Varavu.Core.Domain;

namespace Varavu.Core.Services;

/// <summary>One account carried into the next year, or closed to Capital.</summary>
public sealed record YearEndLine(Account Account, Money Amount, Side Side);

/// <summary>What closing a year would do. Nothing is written until <see cref="YearEnd.Close"/>.</summary>
public sealed record YearEndPreview(
    FiscalYear Year,
    DateOnly ClosingDate,
    IReadOnlyList<YearEndLine> IncomeAndExpense,
    Money TotalIncome,
    Money TotalExpense,
    Money Surplus,
    Money CapitalBefore,
    Side CapitalBeforeSide,
    Money CapitalAfter,
    Side CapitalAfterSide,
    IReadOnlyList<YearEndLine> CarryForward,
    bool IsClosed,
    string? BlockedReason,
    Voucher? ClosingVoucher,
    Voucher? OpeningVoucher)
{
    public bool CanClose => BlockedReason is null && !IsClosed;

    public bool CanReopen => IsClosed && BlockedReason is null;

    /// <summary>Income minus expense. Negative is a deficit.</summary>
    public bool IsDeficit => Surplus.IsNegative;
}

/// <summary>
/// Year-end close (spec §8, option A). Preview first. Closing posts a CLS voucher dated 31 March that
/// zeroes income and expense against Capital, posts an OPN voucher dated 1 April of the next year
/// carrying forward every asset, liability and capital balance, and locks the year. Reopening voids
/// both and unlocks it. Everything happens in one transaction and is written to the audit log.
/// </summary>
public sealed class YearEnd
{
    private readonly VaravuDatabase _db;
    private readonly ChartOfAccounts _accounts;
    private readonly FiscalYears _years;
    private readonly Vouchers _vouchers;
    private readonly Ledger _ledger;
    private readonly AuditLog _audit;

    public YearEnd(VaravuDatabase db, ChartOfAccounts accounts, FiscalYears years, Vouchers vouchers, Ledger ledger, AuditLog audit)
    {
        _db = db;
        _accounts = accounts;
        _years = years;
        _vouchers = vouchers;
        _ledger = ledger;
        _audit = audit;
    }

    public YearEndPreview Preview(FiscalYear fy)
    {
        Plan plan = Build(fy);
        return plan.Preview;
    }

    /// <summary>Closes the year. Throws <see cref="MasterDataException"/> with the reason if it cannot be closed.</summary>
    public YearEndPreview Close(FiscalYear fy)
    {
        Plan plan = Build(fy);
        if (plan.Preview.IsClosed || plan.Preview.BlockedReason is not null)
        {
            throw new MasterDataException(plan.Preview.IsClosed ? $"{fy.Label} is already closed." : plan.Preview.BlockedReason!);
        }

        _db.InTransaction(tx =>
        {
            FiscalYearRecord rec = _years.Ensure(fy, tx);
            if (plan.Closing.Count > 0)
            {
                _vouchers.Post(new VoucherDraft(Guid.NewGuid(), VoucherType.CLS, fy.End, $"Close the year of {fy.Label}", plan.Closing), tx, allowSystemTypes: true);
            }

            if (plan.Opening.Count > 0)
            {
                _vouchers.Post(
                    new VoucherDraft(Guid.NewGuid(), VoucherType.OPN, fy.Next.Start, $"Brought forward from {fy.Label}", plan.Opening),
                    tx,
                    allowSystemTypes: true);
            }

            _db.Execute("UPDATE fiscal_years SET is_closed = 1, updated_at = $now WHERE id = $id", tx, ("$now", _db.Now()), ("$id", rec.Id));
            _audit.Write(tx, "fiscal_years", rec.Id, "close", new { rec.Label, IsClosed = false }, new { rec.Label, IsClosed = true });
        });
        return Preview(fy);
    }

    /// <summary>Voids the closing and carry-forward vouchers and unlocks the year. Needs a reason.</summary>
    public void Reopen(FiscalYear fy, string reason)
    {
        reason = reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
        {
            throw new MasterDataException("Give a reason for reopening the year.");
        }

        FiscalYearRecord rec = _years.Find(fy) ?? throw new MasterDataException($"{fy.Label} has no entries.");
        if (!rec.IsClosed)
        {
            throw new MasterDataException($"{fy.Label} is not closed.");
        }

        FiscalYearRecord? next = _years.Find(fy.Next);
        if (next is { IsClosed: true })
        {
            throw new MasterDataException($"{fy.Next.Label} is closed. Reopen it first.");
        }

        long? cls = PostedId(rec.Id, "CLS");
        long? opn = next is null ? null : PostedId(next.Id, "OPN");
        _db.InTransaction(tx =>
        {
            _db.Execute("UPDATE fiscal_years SET is_closed = 0, updated_at = $now WHERE id = $id", tx, ("$now", _db.Now()), ("$id", rec.Id));
            if (cls is long c)
            {
                _vouchers.Void(c, $"Year reopened: {reason}", null, tx);
            }

            if (opn is long o)
            {
                _vouchers.Void(o, $"Year {fy.Label} reopened: {reason}", null, tx);
            }

            _audit.Write(tx, "fiscal_years", rec.Id, "reopen", new { rec.Label, IsClosed = true }, new { rec.Label, IsClosed = false, Reason = reason });
        });
    }

    /// <summary>How many vouchers (other than the carried-forward opening) are posted in the year after <paramref name="fy"/>.</summary>
    public int NextYearVoucherCount(FiscalYear fy) =>
        _years.Find(fy.Next) is { } next
            ? Convert.ToInt32(
                _db.Scalar("SELECT COUNT(*) FROM vouchers WHERE fy_id = $fy AND status = 'posted' AND type <> 'OPN'", null, ("$fy", next.Id)),
                System.Globalization.CultureInfo.InvariantCulture)
            : 0;

    /// <summary>Years that were closed and then reopened and have not been closed again. The next year's opening balances are missing meanwhile.</summary>
    public IReadOnlyList<FiscalYear> ReopenedYears() =>
        _db.Query(
            "SELECT fy.label FROM fiscal_years fy WHERE fy.is_closed = 0 " +
            "AND EXISTS (SELECT 1 FROM vouchers v WHERE v.fy_id = fy.id AND v.type = 'CLS' AND v.status = 'void') " +
            "AND NOT EXISTS (SELECT 1 FROM vouchers v WHERE v.fy_id = fy.id AND v.type = 'CLS' AND v.status = 'posted') ORDER BY fy.start_date",
            r => FiscalYear.TryParseLabel(r.GetString(0), out FiscalYear y) ? y : default)
            .ToList();

    private long? PostedId(long fyId, string type) =>
        _db.Scalar("SELECT id FROM vouchers WHERE fy_id = $fy AND type = $t AND status = 'posted' ORDER BY id DESC LIMIT 1", null, ("$fy", fyId), ("$t", type)) is long id ? id : null;

    private sealed record Plan(YearEndPreview Preview, List<DraftLine> Closing, List<DraftLine> Opening);

    private Plan Build(FiscalYear fy)
    {
        FiscalYearRecord? rec = _years.Find(fy);
        var empty = new List<DraftLine>();
        Account capital = _accounts.Capital;
        if (rec is null)
        {
            return new Plan(Make(fy, Array.Empty<YearEndLine>(), Array.Empty<YearEndLine>(), Money.Zero, Money.Zero, Money.Zero, capital, false, "Nothing has been entered in this year.", null, null), empty, empty);
        }

        IReadOnlyList<AccountBalance> balances = _ledger.Balances(rec.Id, fy.End);
        var net = balances.ToDictionary(b => b.Account.Id, b => b.Net);

        var closing = new List<DraftLine>();
        var incomeExpense = new List<YearEndLine>();
        Money income = Money.Zero;
        Money expense = Money.Zero;
        Money closeNet = Money.Zero;
        foreach (AccountBalance b in balances.Where(b => b.Nature is GroupNature.Income or GroupNature.Expense && !b.Net.IsZero))
        {
            incomeExpense.Add(new YearEndLine(b.Account, b.Closing, b.ClosingSide));
            if (b.Nature == GroupNature.Income)
            {
                income += -b.Net;
            }
            else
            {
                expense += b.Net;
            }

            // Reverse the balance so the account ends at zero.
            closing.Add(b.Net.IsNegative ? DraftLine.Dr(b.Account.Id, b.Net.Abs()) : DraftLine.Cr(b.Account.Id, b.Net));
            closeNet += b.Net.IsNegative ? b.Net.Abs() : -b.Net;
            net[b.Account.Id] = Money.Zero;
        }

        Money surplus = income - expense;
        if (closing.Count > 0 && !closeNet.IsZero)
        {
            closing.Add(closeNet.IsNegative ? DraftLine.Dr(capital.Id, closeNet.Abs()) : DraftLine.Cr(capital.Id, closeNet));
            net[capital.Id] += closeNet.IsNegative ? closeNet.Abs() : -closeNet;
        }

        var carry = new List<YearEndLine>();
        var opening = new List<DraftLine>();
        foreach (AccountBalance b in balances.Where(b => b.Nature is GroupNature.Asset or GroupNature.Liability or GroupNature.Equity))
        {
            Money n = net[b.Account.Id];
            if (n.IsZero)
            {
                continue;
            }

            carry.Add(new YearEndLine(b.Account, n.Abs(), n.IsNegative ? Side.Cr : Side.Dr));
            opening.Add(n.IsNegative ? DraftLine.Cr(b.Account.Id, n.Abs()) : DraftLine.Dr(b.Account.Id, n));
        }

        string? blocked = BlockedReason(fy, rec);
        YearEndPreview preview = Make(fy, incomeExpense, carry, income, expense, surplus, capital, rec.IsClosed, blocked, PostedVoucher(rec.Id, "CLS"), PostedVoucher(_years.Find(fy.Next)?.Id, "OPN"), balances, net[capital.Id]);
        return new Plan(preview, closing, opening);
    }

    private Voucher? PostedVoucher(long? fyId, string type) =>
        fyId is long id && PostedId(id, type) is long v ? _vouchers.Get(v) : null;

    private string? BlockedReason(FiscalYear fy, FiscalYearRecord rec)
    {
        if (rec.IsClosed)
        {
            // A closed year can be reopened only while the year after it is open (N15).
            return _years.Find(fy.Next) is { IsClosed: true }
                ? $"{fy.Next.Label} is closed. Reopen {fy.Next.Label} first, then {fy.Label}."
                : null;
        }

        DateOnly today = _db.Clock.Today;
        if (today <= fy.End)
        {
            return $"{fy.Label} has not ended yet (it ends on {DateInput.ToDisplay(fy.End)}). Close it on or after {DateInput.ToDisplay(fy.Next.Start)}.";
        }

        FiscalYearRecord? previous = _years.Find(fy.Previous);
        if (previous is { IsClosed: false })
        {
            return $"Close {fy.Previous.Label} first.";
        }

        FiscalYearRecord? next = _years.Find(fy.Next);
        if (next is not null)
        {
            long typed = Convert.ToInt64(_db.Scalar("SELECT COUNT(*) FROM opening_balances WHERE fy_id = $fy", null, ("$fy", next.Id)), System.Globalization.CultureInfo.InvariantCulture);
            if (typed > 0 || PostedId(next.Id, "OPN") is not null)
            {
                return $"{fy.Next.Label} already has starting balances. Void them first so the carried-forward balances are the only ones.";
            }
        }

        return null;
    }

    private static YearEndPreview Make(
        FiscalYear fy,
        IReadOnlyList<YearEndLine> incomeExpense,
        IReadOnlyList<YearEndLine> carry,
        Money income,
        Money expense,
        Money surplus,
        Account capital,
        bool closed,
        string? blocked,
        Voucher? cls,
        Voucher? opn,
        IReadOnlyList<AccountBalance>? balances = null,
        Money? capitalAfterNet = null)
    {
        Money before = balances?.Single(b => b.Account.Id == capital.Id).Net ?? Money.Zero;
        Money after = capitalAfterNet ?? Money.Zero;
        return new YearEndPreview(
            fy,
            fy.End,
            incomeExpense,
            income,
            expense,
            surplus,
            before.Abs(),
            before.IsNegative ? Side.Cr : Side.Dr,
            after.Abs(),
            after.IsNegative ? Side.Cr : Side.Dr,
            carry,
            closed,
            blocked,
            cls,
            opn);
    }
}
