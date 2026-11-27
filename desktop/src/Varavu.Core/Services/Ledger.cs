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

    /// <summary>
    /// Income and expense for each of the twelve months of a year, April first. The opening voucher
    /// and the year-end close voucher are left out, so a closed year still shows what happened in it.
    /// </summary>
    public IReadOnlyList<MonthlyResult> Monthly(FiscalYear fy)
    {
        var sums = _db.Query(
            "SELECT substr(v.date, 1, 7), g.nature, SUM(l.debit), SUM(l.credit) " +
            "FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
            "JOIN accounts a ON a.id = l.account_id JOIN account_groups g ON g.id = a.group_id " +
            "WHERE v.status = 'posted' AND v.type NOT IN ('OPN', 'CLS') AND g.nature IN ('income', 'expense') " +
            "AND v.date >= $from AND v.date <= $to " +
            "GROUP BY substr(v.date, 1, 7), g.nature",
            r => (Month: r.GetString(0), Nature: r.GetString(1), Dr: r.GetInt64(2), Cr: r.GetInt64(3)),
            null,
            ("$from", DateInput.ToStorage(fy.Start)),
            ("$to", DateInput.ToStorage(fy.End)));

        var result = new List<MonthlyResult>();
        for (int i = 0; i < 12; i++)
        {
            var month = fy.Start.AddMonths(i);
            string key = DateInput.ToStorage(month)[..7];
            long income = sums.Where(x => x.Month == key && x.Nature == "income").Sum(x => x.Cr - x.Dr);
            long expense = sums.Where(x => x.Month == key && x.Nature == "expense").Sum(x => x.Dr - x.Cr);
            result.Add(new MonthlyResult(month, new Money(income), new Money(expense)));
        }

        return result;
    }

    /// <summary>Expense accounts with what was spent in the year (the close voucher excluded), largest first.</summary>
    public IReadOnlyList<(Account Account, Money Spent)> ExpenseByAccount(FiscalYear fy)
    {
        var accounts = _accounts.ListAccounts().ToDictionary(a => a.Id);
        return _db.Query(
            "SELECT l.account_id, SUM(l.debit) - SUM(l.credit) " +
            "FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
            "JOIN accounts a ON a.id = l.account_id JOIN account_groups g ON g.id = a.group_id " +
            "WHERE v.status = 'posted' AND v.type NOT IN ('OPN', 'CLS') AND g.nature = 'expense' " +
            "AND v.date >= $from AND v.date <= $to " +
            "GROUP BY l.account_id HAVING SUM(l.debit) - SUM(l.credit) > 0 ORDER BY 2 DESC",
            r => (Account: accounts[r.GetInt64(0)], Spent: new Money(r.GetInt64(1))),
            null,
            ("$from", DateInput.ToStorage(fy.Start)),
            ("$to", DateInput.ToStorage(fy.End)));
    }
}

/// <summary>One calendar month of a year: first day of the month, with income and expense for it.</summary>
public sealed record MonthlyResult(DateOnly Month, Money Income, Money Expense);
