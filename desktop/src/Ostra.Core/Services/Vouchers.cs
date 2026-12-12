using System.Globalization;
using Microsoft.Data.Sqlite;
using Ostra.Core.Data;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

public sealed record VoucherFilter(
    long? FiscalYearId = null,
    VoucherType? Type = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Text = null,
    long? AccountId = null,
    bool IncludeVoid = false);

/// <summary>
/// Posting, voiding, amending and duplicating vouchers (requirements §6).
/// Posted vouchers are never edited in place: "edit" voids the original and posts a corrected
/// voucher in one transaction, and "delete" voids. Numbers are never reused.
/// </summary>
public sealed class Vouchers
{
    private const string SelectVoucher =
        "SELECT v.id, v.uuid, v.fy_id, v.type, v.serial, v.number, v.date, v.narration, v.status, v.source, v.void_reason, v.replaced_by_id, f.label, f.is_closed, v.created_at " +
        "FROM vouchers v JOIN fiscal_years f ON f.id = v.fy_id ";

    private readonly OstraDatabase _db;
    private readonly ChartOfAccounts _accounts;
    private readonly FiscalYears _years;
    private readonly AuditLog _audit;
    private readonly Settings _settings;

    public Vouchers(OstraDatabase db, ChartOfAccounts accounts, FiscalYears years, AuditLog audit, Settings settings)
    {
        _db = db;
        _accounts = accounts;
        _years = years;
        _audit = audit;
        _settings = settings;
    }

    /// <summary>Checks a draft without saving anything. Empty means it can be posted.</summary>
    public IReadOnlyList<ValidationError> Validate(VoucherDraft draft) => Validate(draft, null, allowSystemTypes: false);

    /// <summary>
    /// Validates and posts a draft, assigning the next number for its type and fiscal year.
    /// Posting the same draft (same uuid) again returns the voucher already posted.
    /// </summary>
    public Voucher Post(VoucherDraft draft) => _db.InTransaction(tx => Post(draft, tx, allowSystemTypes: false));

    /// <summary>Voids a posted voucher. It keeps its number and drops out of balances and reports.</summary>
    public Voucher Void(long id, string reason) => _db.InTransaction(tx => Void(id, reason, null, tx));

    /// <summary>
    /// The "edit" of requirements §6.2: posts <paramref name="corrected"/> and voids the original,
    /// pointing at its replacement, in one transaction.
    /// </summary>
    public Voucher Amend(long id, VoucherDraft corrected, string reason) =>
        _db.InTransaction(tx =>
        {
            Voucher original = Get(id, tx);
            if (original.Type is VoucherType.OPN or VoucherType.CLS)
            {
                throw new MasterDataException("Opening and closing entries are changed through their own screens.");
            }

            Voucher replacement = Post(corrected, tx, allowSystemTypes: false);
            Void(id, reason, replacement.Id, tx);
            _audit.Write(tx, "vouchers", id, "amend", new { original.Number }, new { replacement.Number });
            return replacement;
        });

    /// <summary>A new draft with the same type, narration and lines, a fresh uuid and the given date.</summary>
    public VoucherDraft Duplicate(long id, DateOnly date)
    {
        Voucher v = Get(id);
        return new VoucherDraft(
            Guid.NewGuid(),
            v.Type is VoucherType.OPN or VoucherType.CLS ? VoucherType.JNL : v.Type,
            date,
            v.Narration,
            v.Lines.Select(l => new DraftLine(l.AccountId, l.Debit, l.Credit, l.PaymentMode, l.Reference, l.Memo)).ToList());
    }

    /// <summary>A draft pre-filled from a voucher, for the edit screen. Keeps no uuid of the original.</summary>
    public VoucherDraft ToDraft(long id)
    {
        Voucher v = Get(id);
        return new VoucherDraft(
            Guid.NewGuid(),
            v.Type,
            v.Date,
            v.Narration,
            v.Lines.Select(l => new DraftLine(l.AccountId, l.Debit, l.Credit, l.PaymentMode, l.Reference, l.Memo)).ToList());
    }

    public Voucher Get(long id) => Get(id, null);

    /// <summary>Finds a voucher by number. "pmt/2026-27/42" finds PMT/2026-27/00042.</summary>
    public Voucher? FindByNumber(string number)
    {
        string normalized = VoucherNumber.TryParse(number, out VoucherType t, out FiscalYear fy, out int serial)
            ? VoucherNumber.Format(t, fy, serial)
            : number.Trim();
        long? id = _db.Scalar("SELECT id FROM vouchers WHERE number = $n COLLATE NOCASE", null, ("$n", normalized)) as long?;
        return id is long found ? Get(found) : null;
    }

    /// <summary>The voucher that this voucher's edit voided, if it was posted as a replacement.</summary>
    public Voucher? FindReplaced(long replacementId)
    {
        long? id = _db.Scalar("SELECT id FROM vouchers WHERE replaced_by_id = $r", null, ("$r", replacementId)) as long?;
        return id is long found ? Get(found) : null;
    }

    public Voucher? FindByUuid(Guid uuid) => FindByUuid(uuid, null);

    public IReadOnlyList<Voucher> List(VoucherFilter filter)
    {
        string sql = SelectVoucher +
            "WHERE v.status <> 'draft' " +
            "AND ($fy IS NULL OR v.fy_id = $fy) " +
            "AND ($type IS NULL OR v.type = $type) " +
            "AND ($from IS NULL OR v.date >= $from) " +
            "AND ($to IS NULL OR v.date <= $to) " +
            "AND ($void = 1 OR v.status = 'posted') " +
            "AND ($text IS NULL OR v.narration LIKE $text OR v.number LIKE $text " +
            "     OR EXISTS (SELECT 1 FROM voucher_lines l JOIN accounts a ON a.id = l.account_id WHERE l.voucher_id = v.id AND (a.name LIKE $text OR a.code = $raw)) " +
            "     OR ($amt IS NOT NULL AND (EXISTS (SELECT 1 FROM voucher_lines l WHERE l.voucher_id = v.id AND (l.debit = $amt OR l.credit = $amt)) " +
            "                               OR (SELECT SUM(debit) FROM voucher_lines l WHERE l.voucher_id = v.id) = $amt))) " +
            "AND ($acc IS NULL OR EXISTS (SELECT 1 FROM voucher_lines l WHERE l.voucher_id = v.id AND l.account_id = $acc)) " +
            "ORDER BY v.date, v.id";
        List<Voucher> heads = _db.Query(
            sql,
            r => ReadHead(r),
            null,
            ("$fy", filter.FiscalYearId),
            ("$type", filter.Type?.ToDb()),
            ("$from", filter.From is DateOnly f ? DateInput.ToStorage(f) : null),
            ("$to", filter.To is DateOnly t ? DateInput.ToStorage(t) : null),
            ("$void", filter.IncludeVoid ? 1 : 0),
            ("$text", string.IsNullOrWhiteSpace(filter.Text) ? null : "%" + filter.Text.Trim() + "%"),
            ("$raw", filter.Text?.Trim()),
            ("$amt", Money.TryParse(filter.Text, out Money amount) && !amount.IsZero ? amount.Paise : null),
            ("$acc", filter.AccountId));
        return heads.Select(h => h with { Lines = LoadLines(h.Id, null) }).ToList();
    }

    /// <summary>How many posted entries a year has, without loading them.</summary>
    public int Count(long fiscalYearId) => Convert.ToInt32(
        _db.Scalar("SELECT COUNT(*) FROM vouchers WHERE fy_id = $fy AND status = 'posted'", null, ("$fy", fiscalYearId)),
        System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A year's latest posted entries, newest first, leaving out opening and closing entries.</summary>
    public IReadOnlyList<Voucher> Latest(long fiscalYearId, int count) =>
        _db.Query(
                SelectVoucher + "WHERE v.fy_id = $fy AND v.status = 'posted' AND v.type NOT IN ($opn, $cls) ORDER BY v.date DESC, v.id DESC LIMIT $n",
                r => ReadHead(r),
                null,
                ("$fy", fiscalYearId),
                ("$opn", VoucherType.OPN.ToDb()),
                ("$cls", VoucherType.CLS.ToDb()),
                ("$n", count))
            .Select(h => h with { Lines = LoadLines(h.Id, null) })
            .ToList();

    // ---- Internals shared with OpeningBalances ------------------------------

    internal Voucher Post(VoucherDraft draft, SqliteTransaction tx, bool allowSystemTypes)
    {
        Voucher? existing = FindByUuid(draft.Uuid, tx);
        if (existing is not null)
        {
            return existing;
        }

        IReadOnlyList<ValidationError> errors = Validate(draft, tx, allowSystemTypes);
        if (errors.Count > 0)
        {
            throw new VoucherValidationException(errors);
        }

        FiscalYear fy = FiscalYear.For(draft.Date);
        FiscalYearRecord fyRec = _years.Ensure(fy, tx);
        if (fyRec.IsClosed)
        {
            throw new FiscalYearClosedException(fy);
        }

        int serial = Convert.ToInt32(
            _db.Scalar(
                "INSERT INTO voucher_counters (fy_id, type, last_serial) VALUES ($fy, $t, 1) " +
                "ON CONFLICT (fy_id, type) DO UPDATE SET last_serial = last_serial + 1 RETURNING last_serial",
                tx,
                ("$fy", fyRec.Id),
                ("$t", draft.Type.ToDb())),
            CultureInfo.InvariantCulture);
        string number = VoucherNumber.Format(draft.Type, fy, serial);
        string now = _db.Now();

        long id = _db.Insert(
            "INSERT INTO vouchers (uuid, fy_id, type, serial, number, date, narration, status, source, created_at, updated_at) " +
            "VALUES ($u, $fy, $t, $s, $n, $d, $na, 'draft', $src, $now, $now)",
            tx,
            ("$u", draft.Uuid.ToString()),
            ("$fy", fyRec.Id),
            ("$t", draft.Type.ToDb()),
            ("$s", serial),
            ("$n", number),
            ("$d", DateInput.ToStorage(draft.Date)),
            ("$na", draft.Narration.Trim()),
            ("$src", draft.Source.ToDb()),
            ("$now", now));

        for (int i = 0; i < draft.Lines.Count; i++)
        {
            DraftLine l = draft.Lines[i];
            _db.Execute(
                "INSERT INTO voucher_lines (voucher_id, line_no, account_id, debit, credit, payment_mode, ref, memo, created_at, updated_at) " +
                "VALUES ($v, $no, $a, $dr, $cr, $pm, $ref, $memo, $now, $now)",
                tx,
                ("$v", id),
                ("$no", i + 1),
                ("$a", l.AccountId),
                ("$dr", l.Debit.Paise),
                ("$cr", l.Credit.Paise),
                ("$pm", l.PaymentMode?.ToDb()),
                ("$ref", Blank(l.Reference)),
                ("$memo", Blank(l.Memo)),
                ("$now", now));
        }

        // The trigger re-checks the balance here; a bug above cannot post an unbalanced voucher.
        _db.Execute("UPDATE vouchers SET status = 'posted', updated_at = $now WHERE id = $id", tx, ("$now", now), ("$id", id));

        Voucher posted = Get(id, tx);
        _audit.Write(tx, "vouchers", id, "post", null, Snapshot(posted));
        return posted;
    }

    internal Voucher Void(long id, string reason, long? replacedById, SqliteTransaction tx)
    {
        reason = reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
        {
            throw new MasterDataException("Give a reason for voiding the entry.");
        }

        Voucher before = Get(id, tx);
        if (before.Status != VoucherStatus.Posted)
        {
            throw new MasterDataException($"{before.Number} is already void.");
        }

        FiscalYearRecord fy = _years.Get(before.FiscalYearId, tx);
        if (fy.IsClosed)
        {
            throw new FiscalYearClosedException(fy.Year);
        }

        _db.Execute(
            "UPDATE vouchers SET status = 'void', void_reason = $r, replaced_by_id = $rep, updated_at = $now WHERE id = $id",
            tx,
            ("$r", reason),
            ("$rep", replacedById),
            ("$now", _db.Now()),
            ("$id", id));
        Voucher after = Get(id, tx);
        _audit.Write(tx, "vouchers", id, "void", Snapshot(before), Snapshot(after));
        return after;
    }

    internal Voucher Get(long id, SqliteTransaction? tx)
    {
        Voucher head = _db.Query(SelectVoucher + "WHERE v.id = $id", r => ReadHead(r), tx, ("$id", id)).SingleOrDefault()
            ?? throw new MasterDataException($"Entry {id} does not exist.");
        return head with { Lines = LoadLines(id, tx) };
    }

    internal Voucher? FindByUuid(Guid uuid, SqliteTransaction? tx)
    {
        long? id = _db.Scalar("SELECT id FROM vouchers WHERE uuid = $u", tx, ("$u", uuid.ToString())) as long?;
        return id is long found ? Get(found, tx) : null;
    }

    private IReadOnlyList<ValidationError> Validate(VoucherDraft draft, SqliteTransaction? tx, bool allowSystemTypes)
    {
        var errors = new List<ValidationError>(VoucherValidator.Validate(draft, accountId => _accounts.FindAccount(accountId, tx), allowInactive: allowSystemTypes));

        // Past years are allowed: old records can be entered year by year (a warning says which year).
        // Far ahead is refused, because it is nearly always a mistyped year.
        int yearsAhead = FiscalYear.For(draft.Date).StartYear - FiscalYear.For(_db.Clock.Today).StartYear;
        if (yearsAhead > 1 && !allowSystemTypes)
        {
            errors.Insert(0, new ValidationError("Date", $"{DateInput.ToDisplay(draft.Date)} is more than a year ahead of today. Check the year."));
        }

        // Within the year the books begin in, days before the start date are covered by the starting
        // balances, so an entry there would count twice. Earlier years are separate books and are allowed.
        if (_settings.BooksBeginIn(tx) is DateOnly begin && draft.Date < begin && FiscalYear.For(draft.Date) == FiscalYear.For(begin))
        {
            errors.Insert(0, new ValidationError(
                "Date",
                $"The books begin on {DateInput.ToDisplay(begin)}. Days before that in FY {FiscalYear.For(begin).Label} are in the starting balances. Date it on or after {DateInput.ToDisplay(begin)}, or in an earlier year."));
        }
        if (!allowSystemTypes && draft.Type is VoucherType.OPN or VoucherType.CLS)
        {
            errors.Insert(0, new ValidationError("Type", "Opening and closing entries are created by the app, not entered by hand."));
        }

        FiscalYear fy = FiscalYear.For(draft.Date);
        bool closed = Convert.ToInt64(
            _db.Scalar("SELECT COUNT(*) FROM fiscal_years WHERE label = $l AND is_closed = 1", tx, ("$l", fy.Label)),
            CultureInfo.InvariantCulture) > 0;
        if (closed)
        {
            errors.Insert(0, new ValidationError("Date", $"Fiscal year {fy.Label} is closed. Choose a date in an open year."));
        }

        return errors;
    }

    private List<VoucherLine> LoadLines(long voucherId, SqliteTransaction? tx) =>
        _db.Query(
            "SELECT line_no, account_id, debit, credit, payment_mode, ref, memo FROM voucher_lines WHERE voucher_id = $v ORDER BY line_no",
            r => new VoucherLine(
                r.GetInt32(0),
                r.GetInt64(1),
                new Money(r.GetInt64(2)),
                new Money(r.GetInt64(3)),
                r.IsDBNull(4) ? null : EnumText.Parse<PaymentMode>(r.GetString(4)),
                r.IsDBNull(5) ? null : r.GetString(5),
                r.IsDBNull(6) ? null : r.GetString(6)),
            tx,
            ("$v", voucherId));

    private static Voucher ReadHead(SqliteDataReader r)
    {
        return new Voucher(
            r.GetInt64(0),
            Guid.Parse(r.GetString(1)),
            r.GetInt64(2),
            EnumText.Parse<VoucherType>(r.GetString(3)),
            r.GetInt32(4),
            r.GetString(5),
            DateInput.FromStorage(r.GetString(6)),
            r.GetString(7),
            EnumText.Parse<VoucherStatus>(r.GetString(8)),
            EnumText.Parse<VoucherSource>(r.GetString(9)),
            r.IsDBNull(10) ? null : r.GetString(10),
            r.IsDBNull(11) ? null : r.GetInt64(11),
            Array.Empty<VoucherLine>(),
            r.FieldCount > 14 && !r.IsDBNull(14)
                ? DateTime.Parse(r.GetString(14), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal)
                : default);
    }

    private static object Snapshot(Voucher v) => new
    {
        v.Number,
        Date = DateInput.ToStorage(v.Date),
        v.Narration,
        Status = v.Status.ToDb(),
        v.VoidReason,
        v.ReplacedById,
        Lines = v.Lines.Select(l => new { l.AccountId, Debit = l.Debit.Paise, Credit = l.Credit.Paise, PaymentMode = l.PaymentMode?.ToDb(), l.Reference, l.Memo }),
    };

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
