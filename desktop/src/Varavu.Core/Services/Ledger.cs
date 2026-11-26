using Varavu.Core.Data;
using Varavu.Core.Domain;

namespace Varavu.Core.Services;

/// <summary>Account balances computed from posted vouchers. Void vouchers never count.</summary>
public sealed class Ledger
{
    private readonly VaravuDatabase _db;
    private readonly ChartOfAccounts _accounts;

    public Ledger(VaravuDatabase db, ChartOfAccounts accounts)
    {
        _db = db;
        _accounts = accounts;
    }

    /// <summary>
    /// Every account's opening (the year's OPN voucher), movement in the year up to
    /// <paramref name="asOf"/>, and closing balance. Accounts with no activity are included with zeros.
    /// </summary>
    public IReadOnlyList<AccountBalance> Balances(long fiscalYearId, DateOnly? asOf = null)
    {
        var groups = _accounts.ListGroups().ToDictionary(g => g.Id, g => g.Nature);
        var sums = _db.Query(
            "SELECT l.account_id, " +
            "SUM(CASE WHEN v.type = 'OPN' THEN l.debit ELSE 0 END), " +
            "SUM(CASE WHEN v.type = 'OPN' THEN l.credit ELSE 0 END), " +
            "SUM(CASE WHEN v.type <> 'OPN' THEN l.debit ELSE 0 END), " +
            "SUM(CASE WHEN v.type <> 'OPN' THEN l.credit ELSE 0 END) " +
            "FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
            "WHERE v.status = 'posted' AND v.fy_id = $fy AND ($asOf IS NULL OR v.date <= $asOf) " +
            "GROUP BY l.account_id",
            r => (Id: r.GetInt64(0), Od: r.GetInt64(1), Oc: r.GetInt64(2), Pd: r.GetInt64(3), Pc: r.GetInt64(4)),
            null,
            ("$fy", fiscalYearId),
            ("$asOf", asOf is DateOnly d ? DateInput.ToStorage(d) : null)).ToDictionary(x => x.Id);

        return _accounts.ListAccounts()
            .Select(a =>
            {
                sums.TryGetValue(a.Id, out var s);
                return new AccountBalance(a, groups[a.GroupId], new Money(s.Od), new Money(s.Oc), new Money(s.Pd), new Money(s.Pc));
            })
            .ToList();
    }

    /// <summary>Debits minus credits that one posted voucher puts on one account (zero if void).</summary>
    public Money MovementIn(long voucherId, long accountId, DateOnly? asOf = null) =>
        new(Convert.ToInt64(
            _db.Scalar(
                "SELECT COALESCE(SUM(l.debit) - SUM(l.credit), 0) FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
                "WHERE v.id = $v AND v.status = 'posted' AND l.account_id = $a AND ($asOf IS NULL OR v.date <= $asOf)",
                null,
                ("$v", voucherId),
                ("$a", accountId),
                ("$asOf", asOf is DateOnly d ? DateInput.ToStorage(d) : null)),
            System.Globalization.CultureInfo.InvariantCulture));

    public AccountBalance Balance(long accountId, long fiscalYearId, DateOnly? asOf = null) =>
        Balances(fiscalYearId, asOf).Single(b => b.Account.Id == accountId);
}
