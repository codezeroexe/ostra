using Varavu.Core.Data;
using Varavu.Core.Domain;

namespace Varavu.Core.Services;

/// <summary>One account's line in the trial balance. Opening and closing are signed: positive is debit.</summary>
public sealed record TrialBalanceRow(Account Account, GroupNature Nature, string GroupName, Money Opening, Money Debit, Money Credit)
{
    public Money Closing => Opening + Debit - Credit;
}

public sealed record TrialBalance(DateOnly From, DateOnly To, IReadOnlyList<TrialBalanceRow> Rows)
{
    public Money OpeningDebit => Sum(Rows.Where(r => !r.Opening.IsNegative).Select(r => r.Opening));

    public Money OpeningCredit => Sum(Rows.Where(r => r.Opening.IsNegative).Select(r => r.Opening.Abs()));

    public Money TotalDebit => Sum(Rows.Select(r => r.Debit));

    public Money TotalCredit => Sum(Rows.Select(r => r.Credit));

    public Money ClosingDebit => Sum(Rows.Where(r => !r.Closing.IsNegative).Select(r => r.Closing));

    public Money ClosingCredit => Sum(Rows.Where(r => r.Closing.IsNegative).Select(r => r.Closing.Abs()));

    /// <summary>True when closing debits equal closing credits, as they must in double entry.</summary>
    public bool Agrees => ClosingDebit == ClosingCredit;

    internal static Money Sum(IEnumerable<Money> values) => values.Aggregate(Money.Zero, (a, b) => a + b);
}

/// <summary>One entry in a ledger. <see cref="Running"/> is signed: positive is debit.</summary>
public sealed record LedgerEntry(
    long VoucherId,
    DateOnly Date,
    string Number,
    VoucherType Type,
    string Narration,
    Account Account,
    Money Debit,
    Money Credit,
    Money Running,
    PaymentMode? PaymentMode,
    string? Memo);

/// <summary>A general-ledger extract for one account over a period (requirements §8.2).</summary>
public sealed record LedgerExtract(Account Account, DateOnly From, DateOnly To, Money Opening, IReadOnlyList<LedgerEntry> Entries)
{
    public Money TotalDebit => TrialBalance.Sum(Entries.Select(e => e.Debit));

    public Money TotalCredit => TrialBalance.Sum(Entries.Select(e => e.Credit));

    public Money Closing => Opening + TotalDebit - TotalCredit;
}

/// <summary>One account's figure in a statement, with the same period a year earlier for comparison.</summary>
public sealed record StatementLine(Account Account, string GroupName, Money Amount, Money PreviousAmount);

/// <summary>Income and Expenditure Account for a period (requirements §8.1). Amounts are positive when normal.</summary>
public sealed record IncomeExpenditure(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<StatementLine> Income,
    IReadOnlyList<StatementLine> Expenditure)
{
    public Money TotalIncome => TrialBalance.Sum(Income.Select(l => l.Amount));

    public Money TotalExpenditure => TrialBalance.Sum(Expenditure.Select(l => l.Amount));

    /// <summary>Income less expenditure. Negative is a deficit.</summary>
    public Money Surplus => TotalIncome - TotalExpenditure;

    public Money PreviousTotalIncome => TrialBalance.Sum(Income.Select(l => l.PreviousAmount));

    public Money PreviousTotalExpenditure => TrialBalance.Sum(Expenditure.Select(l => l.PreviousAmount));

    public Money PreviousSurplus => PreviousTotalIncome - PreviousTotalExpenditure;
}

/// <summary>
/// Personal Assets and Liabilities Statement as at a date (requirements §8.1). Amounts are positive when normal.
/// <see cref="SurplusToDate"/> is the year's income less expenditure not yet closed into Capital.
/// </summary>
public sealed record AssetsLiabilities(
    DateOnly AsOf,
    IReadOnlyList<StatementLine> Assets,
    IReadOnlyList<StatementLine> Liabilities,
    IReadOnlyList<StatementLine> Capital,
    Money SurplusToDate)
{
    public Money TotalAssets => TrialBalance.Sum(Assets.Select(l => l.Amount));

    public Money TotalLiabilities => TrialBalance.Sum(Liabilities.Select(l => l.Amount));

    /// <summary>Capital accounts plus the surplus to date: what the user is worth.</summary>
    public Money NetWorth => TrialBalance.Sum(Capital.Select(l => l.Amount)) + SurplusToDate;

    /// <summary>True when assets equal liabilities plus net worth.</summary>
    public bool Agrees => TotalAssets == TotalLiabilities + NetWorth;
}

/// <summary>
/// Accounting reports (requirements §8). Everything is computed from posted vouchers; void vouchers never count.
/// A period always lies inside one financial year, because each year carries its own opening voucher.
/// </summary>
public sealed class Reports
{
    private readonly VaravuDatabase _db;
    private readonly ChartOfAccounts _accounts;
    private readonly FiscalYears _years;

    public Reports(VaravuDatabase db, ChartOfAccounts accounts, FiscalYears years)
    {
        _db = db;
        _accounts = accounts;
        _years = years;
    }

    /// <summary>Checks a period and returns its financial year. Throws with a message for the user if it is not valid.</summary>
    public static FiscalYear CheckPeriod(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            throw new MasterDataException("The 'to' date is before the 'from' date.");
        }

        FiscalYear fy = FiscalYear.For(from);
        if (!fy.Contains(to))
        {
            throw new MasterDataException($"Choose dates inside one financial year (FY {fy.Label} runs {DateInput.ToDisplay(fy.Start)} to {DateInput.ToDisplay(fy.End)}).");
        }

        return fy;
    }

    /// <summary>
    /// Consolidated Trial Balance: for every account, the opening at <paramref name="from"/>, the debits and credits
    /// in the period and the closing balance. The year-end close voucher is left out unless <paramref name="includeClosing"/>,
    /// so a closed year still shows its income and expense. Accounts with nothing in them are left out.
    /// </summary>
    public TrialBalance TrialBalance(DateOnly from, DateOnly to, bool includeClosing = false)
    {
        FiscalYear fy = CheckPeriod(from, to);
        var groups = _accounts.ListGroups().ToDictionary(g => g.Id);
        var rows = new List<TrialBalanceRow>();
        long? fyId = _years.Find(fy)?.Id;
        if (fyId is null)
        {
            return new TrialBalance(from, to, rows);
        }

        var sums = _db.Query(
            "SELECT l.account_id, " +
            "SUM(CASE WHEN v.type = 'OPN' OR v.date < $from THEN l.debit - l.credit ELSE 0 END), " +
            "SUM(CASE WHEN v.type <> 'OPN' AND v.date >= $from THEN l.debit ELSE 0 END), " +
            "SUM(CASE WHEN v.type <> 'OPN' AND v.date >= $from THEN l.credit ELSE 0 END) " +
            "FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
            "WHERE v.status = 'posted' AND v.fy_id = $fy AND v.date <= $to AND ($cls = 1 OR v.type <> 'CLS') " +
            "GROUP BY l.account_id",
            r => (Id: r.GetInt64(0), Open: r.GetInt64(1), Dr: r.GetInt64(2), Cr: r.GetInt64(3)),
            null,
            ("$fy", fyId),
            ("$from", DateInput.ToStorage(from)),
            ("$to", DateInput.ToStorage(to)),
            ("$cls", includeClosing ? 1 : 0)).ToDictionary(x => x.Id);

        foreach (Account a in _accounts.ListAccounts().OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            if (!sums.TryGetValue(a.Id, out var s) || (s.Open == 0 && s.Dr == 0 && s.Cr == 0))
            {
                continue;
            }

            AccountGroup g = groups[a.GroupId];
            rows.Add(new TrialBalanceRow(a, g.Nature, g.Name, new Money(s.Open), new Money(s.Dr), new Money(s.Cr)));
        }

        return new TrialBalance(from, to, rows);
    }

    /// <summary>
    /// General-ledger extract for one account (requirements §8.2): opening at <paramref name="from"/>, every posted entry
    /// in the period with its running balance, and the closing. <paramref name="text"/> filters by narration, voucher number or memo;
    /// the running balance still counts the entries it hides, so it always matches the books.
    /// </summary>
    public LedgerExtract Extract(long accountId, DateOnly from, DateOnly to, string? text = null)
    {
        FiscalYear fy = CheckPeriod(from, to);
        Account account = _accounts.GetAccount(accountId);
        long? fyId = _years.Find(fy)?.Id;
        if (fyId is null)
        {
            return new LedgerExtract(account, from, to, Money.Zero, Array.Empty<LedgerEntry>());
        }

        long opening = Convert.ToInt64(
            _db.Scalar(
                "SELECT COALESCE(SUM(l.debit - l.credit), 0) FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
                "WHERE v.status = 'posted' AND v.fy_id = $fy AND l.account_id = $a AND (v.type = 'OPN' OR v.date < $from) AND v.date <= $to",
                null,
                ("$fy", fyId),
                ("$a", accountId),
                ("$from", DateInput.ToStorage(from)),
                ("$to", DateInput.ToStorage(to))),
            System.Globalization.CultureInfo.InvariantCulture);

        var rows = _db.Query(
            "SELECT v.id, v.date, v.number, v.type, v.narration, l.debit, l.credit, l.payment_mode, l.memo, l.ref " +
            "FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
            "WHERE v.status = 'posted' AND v.fy_id = $fy AND l.account_id = $a AND v.type <> 'OPN' AND v.date >= $from AND v.date <= $to " +
            "ORDER BY v.date, v.id, l.line_no",
            r => (Id: r.GetInt64(0), Date: DateInput.FromStorage(r.GetString(1)), Number: r.GetString(2), Type: EnumText.Parse<VoucherType>(r.GetString(3)),
                  Narration: r.GetString(4), Dr: r.GetInt64(5), Cr: r.GetInt64(6),
                  Mode: r.IsDBNull(7) ? (PaymentMode?)null : EnumText.Parse<PaymentMode>(r.GetString(7)),
                  Memo: r.IsDBNull(8) ? null : r.GetString(8), Ref: r.IsDBNull(9) ? null : r.GetString(9)),
            null,
            ("$fy", fyId),
            ("$a", accountId),
            ("$from", DateInput.ToStorage(from)),
            ("$to", DateInput.ToStorage(to)));

        string? needle = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        var entries = new List<LedgerEntry>();
        long running = opening;
        foreach (var r in rows)
        {
            running += r.Dr - r.Cr;
            if (needle is not null && !Matches(needle, r.Narration, r.Number, r.Memo, r.Ref))
            {
                continue;
            }

            entries.Add(new LedgerEntry(r.Id, r.Date, r.Number, r.Type, r.Narration, account, new Money(r.Dr), new Money(r.Cr), new Money(running), r.Mode, r.Memo));
        }

        // With a filter, the closing still has to be the account's real closing, so carry the hidden entries in the opening.
        if (needle is not null)
        {
            long shown = entries.Sum(e => e.Debit.Paise - e.Credit.Paise);
            opening = running - shown;
        }

        return new LedgerExtract(account, from, to, new Money(opening), entries);
    }

    /// <summary>
    /// Ledger enquiry (requirements §8.3): every posted entry on any of <paramref name="accountIds"/> between two dates,
    /// which may span financial years. Opening vouchers are left out. The running balance is per account within its year.
    /// </summary>
    public IReadOnlyList<LedgerEntry> Enquiry(IReadOnlyCollection<long> accountIds, DateOnly from, DateOnly to, string? text = null)
    {
        if (to < from)
        {
            throw new MasterDataException("The 'to' date is before the 'from' date.");
        }

        var result = new List<LedgerEntry>();
        for (FiscalYear fy = FiscalYear.For(from); fy.Start <= to; fy = fy.Next)
        {
            DateOnly f = from > fy.Start ? from : fy.Start;
            DateOnly t = to < fy.End ? to : fy.End;
            foreach (long id in accountIds)
            {
                result.AddRange(Extract(id, f, t, text).Entries);
            }
        }

        return result.OrderBy(e => e.Date).ThenBy(e => e.VoucherId).ToList();
    }

    /// <summary>
    /// Income and Expenditure Account (requirements §8.1) for a period, with the same dates a year earlier beside it.
    /// Opening and year-end close vouchers are left out.
    /// </summary>
    public IncomeExpenditure IncomeAndExpenditure(DateOnly from, DateOnly to)
    {
        CheckPeriod(from, to);
        var now = Movements(from, to);
        var before = Movements(from.AddYears(-1), to.AddYears(-1));
        var groups = _accounts.ListGroups().ToDictionary(g => g.Id);
        var income = new List<StatementLine>();
        var expense = new List<StatementLine>();
        foreach (Account a in _accounts.ListAccounts().OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            AccountGroup g = groups[a.GroupId];
            if (g.Nature is not (GroupNature.Income or GroupNature.Expense))
            {
                continue;
            }

            now.TryGetValue(a.Id, out long n);
            before.TryGetValue(a.Id, out long b);
            if (n == 0 && b == 0)
            {
                continue;
            }

            // Movements are debit minus credit; income is normally a credit.
            if (g.Nature == GroupNature.Income)
            {
                income.Add(new StatementLine(a, g.Name, new Money(-n), new Money(-b)));
            }
            else
            {
                expense.Add(new StatementLine(a, g.Name, new Money(n), new Money(b)));
            }
        }

        return new IncomeExpenditure(from, to, income, expense);
    }

    /// <summary>Personal Assets and Liabilities Statement as at a date (requirements §8.1), with the same date a year earlier.</summary>
    public AssetsLiabilities AssetsAndLiabilities(DateOnly asOf)
    {
        var now = Positions(asOf);
        var before = Positions(asOf.AddYears(-1));
        var groups = _accounts.ListGroups().ToDictionary(g => g.Id);
        var assets = new List<StatementLine>();
        var liabilities = new List<StatementLine>();
        var capital = new List<StatementLine>();
        long surplus = 0;
        foreach (Account a in _accounts.ListAccounts().OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            AccountGroup g = groups[a.GroupId];
            now.TryGetValue(a.Id, out long n);
            before.TryGetValue(a.Id, out long b);
            if (g.Nature is GroupNature.Income or GroupNature.Expense)
            {
                surplus -= n;
                continue;
            }

            if (n == 0 && b == 0)
            {
                continue;
            }

            switch (g.Nature)
            {
                case GroupNature.Asset: assets.Add(new StatementLine(a, g.Name, new Money(n), new Money(b))); break;
                case GroupNature.Liability: liabilities.Add(new StatementLine(a, g.Name, new Money(-n), new Money(-b))); break;
                default: capital.Add(new StatementLine(a, g.Name, new Money(-n), new Money(-b))); break;
            }
        }

        return new AssetsLiabilities(asOf, assets, liabilities, capital, new Money(surplus));
    }

    /// <summary>Debit minus credit per account for posted vouchers between two dates, opening and close left out.</summary>
    private Dictionary<long, long> Movements(DateOnly from, DateOnly to) =>
        _db.Query(
            "SELECT l.account_id, SUM(l.debit) - SUM(l.credit) FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
            "WHERE v.status = 'posted' AND v.type NOT IN ('OPN', 'CLS') AND v.date >= $from AND v.date <= $to GROUP BY l.account_id",
            r => (Id: r.GetInt64(0), Net: r.GetInt64(1)),
            null,
            ("$from", DateInput.ToStorage(from)),
            ("$to", DateInput.ToStorage(to))).ToDictionary(x => x.Id, x => x.Net);

    /// <summary>Debit minus credit per account as at a date, within that date's financial year (opening included).</summary>
    private Dictionary<long, long> Positions(DateOnly asOf)
    {
        long? fyId = _years.Find(FiscalYear.For(asOf))?.Id;
        if (fyId is null)
        {
            return new Dictionary<long, long>();
        }

        return _db.Query(
            "SELECT l.account_id, SUM(l.debit) - SUM(l.credit) FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
            "WHERE v.status = 'posted' AND v.fy_id = $fy AND v.date <= $to GROUP BY l.account_id",
            r => (Id: r.GetInt64(0), Net: r.GetInt64(1)),
            null,
            ("$fy", fyId),
            ("$to", DateInput.ToStorage(asOf))).ToDictionary(x => x.Id, x => x.Net);
    }

    private static bool Matches(string needle, params string?[] fields) =>
        fields.Any(f => f is not null && f.Contains(needle, StringComparison.OrdinalIgnoreCase));
}
