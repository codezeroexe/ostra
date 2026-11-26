using Microsoft.Data.Sqlite;
using Varavu.Core.Data;
using Varavu.Core.Domain;

namespace Varavu.Core.Services;

/// <summary>The opening position for a year, and the OPN voucher that carries it into the ledger.</summary>
public sealed record OpeningSummary(
    FiscalYear Year,
    IReadOnlyList<OpeningBalance> Balances,
    Money TotalDebit,
    Money TotalCredit,
    Voucher? Voucher)
{
    /// <summary>Debits minus credits of what was entered. The OPN voucher posts this to Capital so it balances.</summary>
    public Money DifferenceToCapital => TotalDebit - TotalCredit;
}

/// <summary>
/// Opening balances (requirements §5). They are kept per account and year, and posted as one
/// OPN voucher dated 1 April so the ledger stays the single source of truth. Changing any opening
/// balance voids the year's OPN voucher and posts a fresh one, so every change is visible.
/// </summary>
/// <remarks>
/// Entered balances rarely balance on their own. The difference goes to Capital (net worth):
/// assets minus liabilities is what the person owns. This is an assumption to confirm with the user.
/// </remarks>
public sealed class OpeningBalances
{
    private readonly VaravuDatabase _db;
    private readonly ChartOfAccounts _accounts;
    private readonly FiscalYears _years;
    private readonly Vouchers _vouchers;
    private readonly AuditLog _audit;

    public OpeningBalances(VaravuDatabase db, ChartOfAccounts accounts, FiscalYears years, Vouchers vouchers, AuditLog audit)
    {
        _db = db;
        _accounts = accounts;
        _years = years;
        _vouchers = vouchers;
        _audit = audit;
    }

    public OpeningSummary Summary(FiscalYear fy)
    {
        FiscalYearRecord? rec = _years.Find(fy);
        if (rec is null)
        {
            return new OpeningSummary(fy, Array.Empty<OpeningBalance>(), Money.Zero, Money.Zero, null);
        }

        return Summary(rec, null);
    }

    /// <summary>Sets one account's opening balance for a year. A zero amount removes it.</summary>
    public OpeningSummary Set(long accountId, FiscalYear fy, Money amount, Side side)
    {
        if (amount.IsNegative)
        {
            throw new MasterDataException("Enter the opening balance as a positive amount and choose Dr or Cr.");
        }

        Account account = _accounts.GetAccount(accountId);
        if (account.IsSystem && account.Code == ChartOfAccounts.CapitalCode)
        {
            throw new MasterDataException("Capital's opening balance is worked out from the other balances.");
        }

        return _db.InTransaction(tx =>
        {
            FiscalYearRecord rec = _years.Ensure(fy, tx);
            if (rec.IsClosed)
            {
                throw new FiscalYearClosedException(fy);
            }

            OpeningBalance? before = Read(rec.Id, tx).SingleOrDefault(b => b.AccountId == accountId);
            string now = _db.Now();
            if (amount.IsZero)
            {
                _db.Execute("DELETE FROM opening_balances WHERE account_id = $a AND fy_id = $fy", tx, ("$a", accountId), ("$fy", rec.Id));
            }
            else
            {
                _db.Execute(
                    "INSERT INTO opening_balances (account_id, fy_id, amount, side, created_at, updated_at) VALUES ($a, $fy, $amt, $s, $now, $now) " +
                    "ON CONFLICT (account_id, fy_id) DO UPDATE SET amount = excluded.amount, side = excluded.side, updated_at = excluded.updated_at",
                    tx,
                    ("$a", accountId),
                    ("$fy", rec.Id),
                    ("$amt", amount.Paise),
                    ("$s", side.ToDb()),
                    ("$now", now));
            }

            OpeningBalance? after = amount.IsZero ? null : new OpeningBalance(accountId, rec.Id, amount, side);
            _audit.Write(tx, "opening_balances", accountId, amount.IsZero ? "delete" : before is null ? "create" : "update", Plain(before), Plain(after));

            RepostOpeningVoucher(rec, tx);
            return Summary(rec, tx);
        });
    }

    private void RepostOpeningVoucher(FiscalYearRecord rec, SqliteTransaction tx)
    {
        foreach (long oldId in _db.Query(
                     "SELECT id FROM vouchers WHERE fy_id = $fy AND type = 'OPN' AND status = 'posted'",
                     r => r.GetInt64(0),
                     tx,
                     ("$fy", rec.Id)))
        {
            _vouchers.Void(oldId, "Opening balances changed", null, tx);
        }

        IReadOnlyList<OpeningBalance> balances = Read(rec.Id, tx);
        var lines = new List<DraftLine>();
        Money net = Money.Zero;
        foreach (OpeningBalance b in balances)
        {
            lines.Add(b.Side == Side.Dr ? DraftLine.Dr(b.AccountId, b.Amount) : DraftLine.Cr(b.AccountId, b.Amount));
            net += b.Side == Side.Dr ? b.Amount : -b.Amount;
        }

        if (lines.Count == 0)
        {
            return;
        }

        Account capital = _accounts.FindAccountByCode(ChartOfAccounts.CapitalCode, tx)
            ?? throw new MasterDataException("The Capital account (3001) is missing.");
        if (!net.IsZero)
        {
            lines.Add(net.IsNegative ? DraftLine.Dr(capital.Id, net.Abs()) : DraftLine.Cr(capital.Id, net));
        }

        var draft = new VoucherDraft(Guid.NewGuid(), VoucherType.OPN, rec.Year.Start, $"Opening balances {rec.Label}", lines);
        _vouchers.Post(draft, tx, allowSystemTypes: true);
    }

    private OpeningSummary Summary(FiscalYearRecord rec, SqliteTransaction? tx)
    {
        IReadOnlyList<OpeningBalance> balances = Read(rec.Id, tx);
        Money dr = balances.Where(b => b.Side == Side.Dr).Aggregate(Money.Zero, (s, b) => s + b.Amount);
        Money cr = balances.Where(b => b.Side == Side.Cr).Aggregate(Money.Zero, (s, b) => s + b.Amount);
        long? voucherId = _db.Scalar(
            "SELECT id FROM vouchers WHERE fy_id = $fy AND type = 'OPN' AND status = 'posted' ORDER BY id DESC LIMIT 1",
            tx,
            ("$fy", rec.Id)) as long?;
        Voucher? voucher = voucherId is long id ? _vouchers.Get(id, tx) : null;
        return new OpeningSummary(rec.Year, balances, dr, cr, voucher);
    }

    private List<OpeningBalance> Read(long fyId, SqliteTransaction? tx) =>
        _db.Query(
            "SELECT ob.account_id, ob.fy_id, ob.amount, ob.side FROM opening_balances ob JOIN accounts a ON a.id = ob.account_id WHERE ob.fy_id = $fy ORDER BY a.code",
            r => new OpeningBalance(r.GetInt64(0), r.GetInt64(1), new Money(r.GetInt64(2)), EnumText.Parse<Side>(r.GetString(3))),
            tx,
            ("$fy", fyId));

    private static object? Plain(OpeningBalance? b) =>
        b is null ? null : new { b.AccountId, b.FiscalYearId, Amount = b.Amount.Paise, Side = b.Side.ToDb() };
}
