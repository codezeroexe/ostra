using Microsoft.Data.Sqlite;
using Ostra.Core.Data;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

/// <summary>The opening position for a year: what has been entered, and the OPN voucher that is posted.</summary>
public sealed record OpeningSummary(
    FiscalYear Year,
    DateOnly OpeningDate,
    IReadOnlyList<OpeningBalance> Balances,
    Money TotalDebit,
    Money TotalCredit,
    Voucher? Voucher,
    bool HasUnpostedChanges,
    bool CarriedForward = false)
{
    /// <summary>Debits minus credits of what was entered. The OPN voucher posts this to Capital so it balances.</summary>
    public Money DifferenceToCapital => TotalDebit - TotalCredit;
}

/// <summary>
/// Opening balances (requirements §5). Balances are entered per account as a draft, then posted
/// together as one OPN voucher after a confirmation (§6.3). The voucher is dated the day the books
/// begin: 1 April, or a later "balances as on" date in the first year (§4.2).
/// Posting again after changes voids the previous OPN voucher and posts one new one.
/// </summary>
/// <remarks>
/// Entered balances rarely balance on their own. The difference goes to Capital (net worth):
/// assets minus liabilities is what the person owns. This is an assumption to confirm with the user.
/// </remarks>
public sealed class OpeningBalances
{
    private readonly OstraDatabase _db;
    private readonly ChartOfAccounts _accounts;
    private readonly FiscalYears _years;
    private readonly Vouchers _vouchers;
    private readonly AuditLog _audit;
    private readonly Settings _settings;

    public OpeningBalances(OstraDatabase db, ChartOfAccounts accounts, FiscalYears years, Vouchers vouchers, AuditLog audit, Settings settings)
    {
        _db = db;
        _accounts = accounts;
        _years = years;
        _vouchers = vouchers;
        _audit = audit;
        _settings = settings;
    }

    /// <summary>The date a year's opening balances are "as on": the books-begin date if it falls in the year, else 1 April.</summary>
    public DateOnly OpeningDate(FiscalYear fy) => OpeningDate(fy, null);

    internal DateOnly OpeningDate(FiscalYear fy, SqliteTransaction? tx) =>
        _settings.BooksBeginIn(tx) is DateOnly begin && fy.Contains(begin) ? begin : fy.Start;

    /// <summary>
    /// True when income and expense accounts may take an opening balance in this year: only when
    /// the books begin part-way through it, so the year-to-date figures can be brought in.
    /// </summary>
    public bool AllowsIncomeAndExpense(FiscalYear fy) => OpeningDate(fy) > fy.Start;

    /// <summary>
    /// Sets the day the books begin. Opening balances are as on this day and nothing in that year
    /// can be dated before it. Refused if entries already exist in that year before the new date.
    /// </summary>
    public void SetBooksBegin(DateOnly date)
    {
        long earlier = Convert.ToInt64(
            _db.Scalar(
                "SELECT COUNT(*) FROM vouchers WHERE status = 'posted' AND type <> 'OPN' AND date >= $start AND date < $d",
                null,
                ("$start", DateInput.ToStorage(FiscalYear.For(date).Start)),
                ("$d", DateInput.ToStorage(date))),
            System.Globalization.CultureInfo.InvariantCulture);
        if (earlier > 0)
        {
            throw new MasterDataException($"{earlier} {(earlier == 1 ? "entry is" : "entries are")} dated before {DateInput.ToDisplay(date)}. Void or move them first.");
        }

        DateOnly? before = _settings.BooksBegin;
        _db.InTransaction(tx =>
        {
            _settings.Set(Settings.BooksBeginKey, DateInput.ToStorage(date), tx);
            _audit.Write(tx, "settings", 0, "books_begin", before is DateOnly b ? DateInput.ToStorage(b) : null, DateInput.ToStorage(date));
        });
    }

    /// <summary>True when the previous year is closed: this year's opening is the carry-forward from that close.</summary>
    private bool IsCarriedForward(FiscalYear fy, SqliteTransaction? tx) => _years.Find(fy.Previous, tx) is { IsClosed: true };

    private void RefuseIfCarriedForward(FiscalYear fy, SqliteTransaction? tx)
    {
        if (IsCarriedForward(fy, tx))
        {
            throw new MasterDataException(
                $"Starting balances for {fy.Label} were carried forward when {fy.Previous.Label} was closed. Reopen {fy.Previous.Label} to change them.");
        }
    }

    public OpeningSummary Summary(FiscalYear fy)
    {
        FiscalYearRecord? rec = _years.Find(fy);
        return rec is null
            ? new OpeningSummary(fy, OpeningDate(fy), Array.Empty<OpeningBalance>(), Money.Zero, Money.Zero, null, false, IsCarriedForward(fy, null))
            : Summary(rec, null);
    }

    /// <summary>Saves one account's opening balance as a draft. A zero amount removes it. Nothing posts until <see cref="Post"/>.</summary>
    public OpeningSummary Set(long accountId, FiscalYear fy, Money amount, Side side)
    {
        if (amount.IsNegative)
        {
            throw new MasterDataException("Enter the opening balance as a positive amount and choose Debit or Credit.");
        }

        Account account = _accounts.GetAccount(accountId);
        if (account.Code == ChartOfAccounts.CapitalCode)
        {
            throw new MasterDataException("Capital's opening balance is worked out from the other balances.");
        }

        GroupNature nature = _accounts.NatureOf(account);
        if (!amount.IsZero && nature is GroupNature.Income or GroupNature.Expense && !AllowsIncomeAndExpense(fy))
        {
            throw new MasterDataException(
                $"{account.Name} is an {nature.ToDb()} account. Income and expense accounts start the year at zero; " +
                "they take an opening only when the books begin part-way through a year.");
        }

        return _db.InTransaction(tx =>
        {
            RefuseIfCarriedForward(fy, tx);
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
            if (before != after)
            {
                _audit.Write(tx, "opening_balances", accountId, amount.IsZero ? "delete" : before is null ? "create" : "update", Plain(before), Plain(after));
            }

            return Summary(rec, tx);
        });
    }

    /// <summary>
    /// Posts the entered balances as one OPN voucher, voiding the previous one if there was one.
    /// Does nothing if the posted voucher already matches what was entered.
    /// </summary>
    public OpeningSummary Post(FiscalYear fy) =>
        _db.InTransaction(tx =>
        {
            RefuseIfCarriedForward(fy, tx);
            FiscalYearRecord rec = _years.Ensure(fy, tx);
            if (rec.IsClosed)
            {
                throw new FiscalYearClosedException(fy);
            }

            OpeningSummary current = Summary(rec, tx);
            if (!current.HasUnpostedChanges)
            {
                return current;
            }

            if (current.Voucher is Voucher old)
            {
                _vouchers.Void(old.Id, "Starting balances changed", null, tx);
            }

            List<DraftLine> lines = ExpectedLines(current.Balances, tx);
            if (lines.Count > 0)
            {
                DateOnly date = OpeningDate(fy, tx);
                var draft = new VoucherDraft(Guid.NewGuid(), VoucherType.OPN, date, $"Starting balances as on {DateInput.ToDisplay(date)}", lines);
                _vouchers.Post(draft, tx, allowSystemTypes: true);

                // The first opening posted marks where the books begin, so nothing can be dated before it (N7).
                if (_settings.BooksBeginIn(tx) is null)
                {
                    _settings.Set(Settings.BooksBeginKey, DateInput.ToStorage(date), tx);
                    _audit.Write(tx, "settings", 0, "books_begin", null, DateInput.ToStorage(date));
                }
            }

            return Summary(rec, tx);
        });

    private List<DraftLine> ExpectedLines(IReadOnlyList<OpeningBalance> balances, SqliteTransaction? tx)
    {
        var lines = new List<DraftLine>();
        Money net = Money.Zero;
        foreach (OpeningBalance b in balances)
        {
            lines.Add(b.Side == Side.Dr ? DraftLine.Dr(b.AccountId, b.Amount) : DraftLine.Cr(b.AccountId, b.Amount));
            net += b.Side == Side.Dr ? b.Amount : -b.Amount;
        }

        if (lines.Count > 0 && !net.IsZero)
        {
            Account capital = _accounts.FindAccountByCode(ChartOfAccounts.CapitalCode, tx)
                ?? throw new MasterDataException("The Capital account (3001) is missing.");
            lines.Add(net.IsNegative ? DraftLine.Dr(capital.Id, net.Abs()) : DraftLine.Cr(capital.Id, net));
        }

        return lines;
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
        DateOnly date = OpeningDate(rec.Year, tx);

        static string Key(IEnumerable<(long Account, long Net)> rows) =>
            string.Join(";", rows.Where(r => r.Net != 0).OrderBy(r => r.Account).Select(r => $"{r.Account}:{r.Net}"));

        string expected = Key(ExpectedLines(balances, tx).Select(l => (l.AccountId, l.Debit.Paise - l.Credit.Paise)));
        string posted = voucher is null
            ? string.Empty
            : Key(voucher.Lines.GroupBy(l => l.AccountId).Select(g => (g.Key, g.Sum(l => l.Debit.Paise - l.Credit.Paise))));
        bool carried = IsCarriedForward(rec.Year, tx);
        bool unposted = !carried && (expected != posted || (voucher is not null && voucher.Date != date));

        return new OpeningSummary(rec.Year, date, balances, dr, cr, voucher, unposted, carried);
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
