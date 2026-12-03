using Microsoft.Data.Sqlite;
using Ostra.Core.Data;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

public enum Frequency
{
    Weekly,
    Monthly,
    Quarterly,
    HalfYearly,
    Yearly,
}

public static class FrequencyText
{
    public static string ToDb(this Frequency f) => f.ToString().ToLowerInvariant();

    public static Frequency Parse(string text) => Enum.Parse<Frequency>(text, ignoreCase: true);

    /// <summary>The due date after <paramref name="date"/>. Month ends stay sensible: 31 Jan monthly is 28 or 29 Feb.</summary>
    public static DateOnly Next(this Frequency f, DateOnly date, int anchorDay) => f switch
    {
        Frequency.Weekly => date.AddDays(7),
        Frequency.Monthly => Months(date, 1, anchorDay),
        Frequency.Quarterly => Months(date, 3, anchorDay),
        Frequency.HalfYearly => Months(date, 6, anchorDay),
        _ => Months(date, 12, anchorDay),
    };

    public static string Label(this Frequency f) => f switch
    {
        Frequency.HalfYearly => "Half-yearly",
        _ => f.ToString(),
    };

    private static DateOnly Months(DateOnly date, int months, int anchorDay)
    {
        DateOnly first = new DateOnly(date.Year, date.Month, 1).AddMonths(months);
        return new DateOnly(first.Year, first.Month, Math.Min(anchorDay, DateTime.DaysInMonth(first.Year, first.Month)));
    }
}

public sealed record Reminder(long Id, string Title, DateOnly DueDate, Money? Amount, string Category, string Notes, bool IsDone);

public sealed record Loan(
    long Id,
    string Name,
    string Lender,
    Money Principal,
    Money Emi,
    int? AnnualRateBasisPoints,
    Frequency Frequency,
    DateOnly Start,
    DateOnly End,
    DateOnly? NextDue,
    long? AccountId,
    string Notes,
    int InstalmentsPaid,
    int InstalmentsTotal,
    Money AmountPaid)
{
    public int InstalmentsLeft => Math.Max(0, InstalmentsTotal - InstalmentsPaid);

    public Money AmountLeft => new(Emi.Paise * InstalmentsLeft);

    public string RateText => AnnualRateBasisPoints is int bp ? (bp / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "%" : string.Empty;
}

public sealed record TrackedPayment(long Id, DateOnly DueDate, DateOnly PaidDate, Money Amount);

public sealed record RecurringItem(
    long Id,
    string Name,
    bool IsReceipt,
    Money Amount,
    Frequency Frequency,
    DateOnly Start,
    DateOnly? End,
    DateOnly? NextDue,
    long? AccountId,
    string Notes);

public sealed record CreditCard(long Id, string Name, int StatementDay, int DueDay, Money? Limit, long? AccountId, string Notes);

public sealed record CardStatement(long Id, long CardId, string CardName, DateOnly StatementDate, DateOnly DueDate, Money TotalDue, Money MinDue, Money Paid)
{
    public Money Outstanding => TotalDue > Paid ? TotalDue - Paid : Money.Zero;

    public string Status => Paid >= TotalDue ? "Paid" : Paid.IsZero ? "Unpaid" : Paid >= MinDue ? "Minimum paid" : "Part paid";
}

/// <summary>Something due, from any tracker or a reminder, for the dashboard.</summary>
public sealed record DueItem(string Kind, string Title, DateOnly DueDate, Money? Amount, long SourceId)
{
    public bool IsOverdue(DateOnly today) => DueDate < today;
}

/// <summary>
/// EMI, recurring and credit-card trackers (requirements §10) and reminders (§11). These sit beside the ledger:
/// nothing here posts a voucher. <see cref="DraftFor(Loan, long, DateOnly)"/> and friends build a draft the user can review and post.
/// </summary>
public sealed class Trackers
{
    private readonly OstraDatabase _db;
    private readonly AuditLog _audit;

    public Trackers(OstraDatabase db, AuditLog audit)
    {
        _db = db;
        _audit = audit;
    }

    // ---- Reminders --------------------------------------------------------

    public IReadOnlyList<Reminder> ListReminders(bool includeDone = true) =>
        _db.Query(
            "SELECT id, title, due_date, amount, category, notes, is_done FROM reminders WHERE ($all = 1 OR is_done = 0) ORDER BY is_done, due_date, id",
            r => new Reminder(r.GetInt64(0), r.GetString(1), DateInput.FromStorage(r.GetString(2)), r.IsDBNull(3) ? null : new Money(r.GetInt64(3)), r.GetString(4), r.GetString(5), r.GetInt64(6) == 1),
            null,
            ("$all", includeDone ? 1 : 0));

    public Reminder SaveReminder(long? id, string title, DateOnly due, Money? amount, string category, string notes)
    {
        title = Require(title, "Enter what the reminder is for.");
        if (amount is Money m && m.IsNegative)
        {
            throw new MasterDataException("The amount cannot be negative.");
        }

        string now = _db.Now();
        return _db.InTransaction(tx =>
        {
            long rid = id ?? 0;
            if (id is null)
            {
                rid = _db.Insert(
                    "INSERT INTO reminders (title, due_date, amount, category, notes, created_at, updated_at) VALUES ($t, $d, $a, $c, $n, $now, $now)",
                    tx, ("$t", title), ("$d", DateInput.ToStorage(due)), ("$a", amount?.Paise), ("$c", category.Trim()), ("$n", notes.Trim()), ("$now", now));
            }
            else
            {
                _db.Execute(
                    "UPDATE reminders SET title = $t, due_date = $d, amount = $a, category = $c, notes = $n, updated_at = $now WHERE id = $id",
                    tx, ("$t", title), ("$d", DateInput.ToStorage(due)), ("$a", amount?.Paise), ("$c", category.Trim()), ("$n", notes.Trim()), ("$now", now), ("$id", id));
            }

            var saved = new Reminder(rid, title, due, amount, category.Trim(), notes.Trim(), false);
            _audit.Write(tx, "reminders", rid, id is null ? "create" : "update", null, saved);
            return saved;
        });
    }

    public void SetReminderDone(long id, bool done) =>
        _db.InTransaction(tx =>
        {
            _db.Execute("UPDATE reminders SET is_done = $d, done_at = $at, updated_at = $at WHERE id = $id", tx, ("$d", done ? 1 : 0), ("$at", _db.Now()), ("$id", id));
            _audit.Write(tx, "reminders", id, done ? "complete" : "reopen", null, null);
        });

    public void DeleteReminder(long id) =>
        _db.InTransaction(tx =>
        {
            _db.Execute("DELETE FROM reminders WHERE id = $id", tx, ("$id", id));
            _audit.Write(tx, "reminders", id, "delete", null, null);
        });

    // ---- Loans and EMIs ---------------------------------------------------

    public IReadOnlyList<Loan> ListLoans()
    {
        var paid = _db.Query(
            "SELECT loan_id, COUNT(*), SUM(amount) FROM loan_payments GROUP BY loan_id",
            r => (Id: r.GetInt64(0), Count: r.GetInt32(1), Sum: r.GetInt64(2))).ToDictionary(x => x.Id);
        return _db.Query(
            "SELECT id, name, lender, principal, emi, annual_rate_bp, frequency, start_date, end_date, next_due, account_id, notes FROM loans ORDER BY name",
            r =>
            {
                long id = r.GetInt64(0);
                paid.TryGetValue(id, out var p);
                var freq = FrequencyText.Parse(r.GetString(6));
                DateOnly start = DateInput.FromStorage(r.GetString(7));
                DateOnly end = DateInput.FromStorage(r.GetString(8));
                return new Loan(id, r.GetString(1), r.GetString(2), new Money(r.GetInt64(3)), new Money(r.GetInt64(4)), r.IsDBNull(5) ? null : r.GetInt32(5), freq, start, end,
                    r.IsDBNull(9) ? null : DateInput.FromStorage(r.GetString(9)), r.IsDBNull(10) ? null : r.GetInt64(10), r.GetString(11),
                    p.Count, CountDates(freq, start, end), new Money(p.Sum));
            });
    }

    /// <summary>How many due dates fall from <paramref name="start"/> to <paramref name="end"/>, both included.</summary>
    public static int CountDates(Frequency f, DateOnly start, DateOnly end)
    {
        int n = 0;
        for (DateOnly d = start; d <= end && n < 2000; d = f.Next(d, start.Day))
        {
            n++;
        }

        return n;
    }

    public Loan SaveLoan(long? id, string name, string lender, Money principal, Money emi, int? rateBp, Frequency frequency, DateOnly start, DateOnly end, long? accountId, string notes)
    {
        name = Require(name, "Enter a name for the loan.");
        if (emi.Paise <= 0)
        {
            throw new MasterDataException("Enter the instalment (EMI) amount.");
        }

        if (principal.IsNegative)
        {
            throw new MasterDataException("The principal cannot be negative.");
        }

        if (end < start)
        {
            throw new MasterDataException("The last instalment is before the first.");
        }

        string now = _db.Now();
        long loanId = _db.InTransaction(tx =>
        {
            if (id is null)
            {
                long newId = _db.Insert(
                    "INSERT INTO loans (name, lender, principal, emi, annual_rate_bp, frequency, start_date, end_date, next_due, account_id, notes, created_at, updated_at) " +
                    "VALUES ($n, $l, $p, $e, $r, $f, $s, $end, $s, $a, $notes, $now, $now)",
                    tx, ("$n", name), ("$l", lender.Trim()), ("$p", principal.Paise), ("$e", emi.Paise), ("$r", rateBp), ("$f", frequency.ToDb()),
                    ("$s", DateInput.ToStorage(start)), ("$end", DateInput.ToStorage(end)), ("$a", accountId), ("$notes", notes.Trim()), ("$now", now));
                _audit.Write(tx, "loans", newId, "create", null, new { name, emi = emi.Paise });
                return newId;
            }

            _db.Execute(
                "UPDATE loans SET name = $n, lender = $l, principal = $p, emi = $e, annual_rate_bp = $r, frequency = $f, start_date = $s, end_date = $end, account_id = $a, notes = $notes, updated_at = $now WHERE id = $id",
                tx, ("$n", name), ("$l", lender.Trim()), ("$p", principal.Paise), ("$e", emi.Paise), ("$r", rateBp), ("$f", frequency.ToDb()),
                ("$s", DateInput.ToStorage(start)), ("$end", DateInput.ToStorage(end)), ("$a", accountId), ("$notes", notes.Trim()), ("$now", now), ("$id", id));
            RecomputeLoanDue(id.Value, tx);
            _audit.Write(tx, "loans", id.Value, "update", null, new { name, emi = emi.Paise });
            return id.Value;
        });
        return ListLoans().Single(l => l.Id == loanId);
    }

    public IReadOnlyList<TrackedPayment> LoanPayments(long loanId) =>
        _db.Query(
            "SELECT id, due_date, paid_date, amount FROM loan_payments WHERE loan_id = $id ORDER BY due_date",
            r => new TrackedPayment(r.GetInt64(0), DateInput.FromStorage(r.GetString(1)), DateInput.FromStorage(r.GetString(2)), new Money(r.GetInt64(3))),
            null,
            ("$id", loanId));

    /// <summary>Marks the next due instalment paid and moves the due date on. Does not touch the ledger.</summary>
    public Loan RecordLoanPayment(long loanId, DateOnly paidOn, Money? amount = null)
    {
        Loan loan = ListLoans().SingleOrDefault(l => l.Id == loanId) ?? throw new MasterDataException("That loan no longer exists.");
        if (loan.NextDue is not DateOnly due)
        {
            throw new MasterDataException($"Every instalment of {loan.Name} is already recorded as paid.");
        }

        _db.InTransaction(tx =>
        {
            _db.Execute(
                "INSERT INTO loan_payments (loan_id, due_date, paid_date, amount, created_at) VALUES ($l, $d, $p, $a, $now)",
                tx, ("$l", loanId), ("$d", DateInput.ToStorage(due)), ("$p", DateInput.ToStorage(paidOn)), ("$a", (amount ?? loan.Emi).Paise), ("$now", _db.Now()));
            RecomputeLoanDue(loanId, tx);
            _audit.Write(tx, "loans", loanId, "payment", null, new { due = DateInput.ToStorage(due), amount = (amount ?? loan.Emi).Paise });
        });
        return ListLoans().Single(l => l.Id == loanId);
    }

    /// <summary>Removes the latest recorded instalment, for a payment recorded by mistake.</summary>
    public void UndoLastLoanPayment(long loanId) =>
        _db.InTransaction(tx =>
        {
            _db.Execute("DELETE FROM loan_payments WHERE id = (SELECT id FROM loan_payments WHERE loan_id = $l ORDER BY due_date DESC LIMIT 1)", tx, ("$l", loanId));
            RecomputeLoanDue(loanId, tx);
            _audit.Write(tx, "loans", loanId, "undo-payment", null, null);
        });

    public void DeleteLoan(long id) =>
        _db.InTransaction(tx =>
        {
            _db.Execute("DELETE FROM loan_payments WHERE loan_id = $id", tx, ("$id", id));
            _db.Execute("DELETE FROM loans WHERE id = $id", tx, ("$id", id));
            _audit.Write(tx, "loans", id, "delete", null, null);
        });

    private void RecomputeLoanDue(long loanId, SqliteTransaction tx)
    {
        var row = _db.Query("SELECT frequency, start_date, end_date FROM loans WHERE id = $id", r => (F: FrequencyText.Parse(r.GetString(0)), S: DateInput.FromStorage(r.GetString(1)), E: DateInput.FromStorage(r.GetString(2))), tx, ("$id", loanId)).Single();
        var paid = _db.Query("SELECT due_date FROM loan_payments WHERE loan_id = $id", r => r.GetString(0), tx, ("$id", loanId)).ToHashSet();
        DateOnly? next = null;
        for (DateOnly d = row.S; d <= row.E; d = row.F.Next(d, row.S.Day))
        {
            if (!paid.Contains(DateInput.ToStorage(d)))
            {
                next = d;
                break;
            }
        }

        _db.Execute("UPDATE loans SET next_due = $d WHERE id = $id", tx, ("$d", next is DateOnly n ? DateInput.ToStorage(n) : null), ("$id", loanId));
    }

    // ---- Recurring payments and receipts ----------------------------------

    public IReadOnlyList<RecurringItem> ListRecurring() =>
        _db.Query(
            "SELECT id, name, direction, amount, frequency, start_date, end_date, next_due, account_id, notes FROM recurring_items ORDER BY COALESCE(next_due, '9999'), name",
            r => new RecurringItem(r.GetInt64(0), r.GetString(1), r.GetString(2) == "receipt", new Money(r.GetInt64(3)), FrequencyText.Parse(r.GetString(4)),
                DateInput.FromStorage(r.GetString(5)), r.IsDBNull(6) ? null : DateInput.FromStorage(r.GetString(6)),
                r.IsDBNull(7) ? null : DateInput.FromStorage(r.GetString(7)), r.IsDBNull(8) ? null : r.GetInt64(8), r.GetString(9)));

    public RecurringItem SaveRecurring(long? id, string name, bool isReceipt, Money amount, Frequency frequency, DateOnly start, DateOnly? end, long? accountId, string notes)
    {
        name = Require(name, "Enter what this payment or receipt is.");
        if (amount.Paise <= 0)
        {
            throw new MasterDataException("Enter the expected amount.");
        }

        if (end is DateOnly e && e < start)
        {
            throw new MasterDataException("The end date is before the start date.");
        }

        string now = _db.Now();
        long itemId = _db.InTransaction(tx =>
        {
            long rid;
            if (id is null)
            {
                rid = _db.Insert(
                    "INSERT INTO recurring_items (name, direction, amount, frequency, start_date, end_date, next_due, account_id, notes, created_at, updated_at) " +
                    "VALUES ($n, $d, $a, $f, $s, $e, $s, $acc, $notes, $now, $now)",
                    tx, ("$n", name), ("$d", isReceipt ? "receipt" : "payment"), ("$a", amount.Paise), ("$f", frequency.ToDb()), ("$s", DateInput.ToStorage(start)),
                    ("$e", end is DateOnly x ? DateInput.ToStorage(x) : null), ("$acc", accountId), ("$notes", notes.Trim()), ("$now", now));
            }
            else
            {
                rid = id.Value;
                _db.Execute(
                    "UPDATE recurring_items SET name = $n, direction = $d, amount = $a, frequency = $f, start_date = $s, end_date = $e, account_id = $acc, notes = $notes, updated_at = $now WHERE id = $id",
                    tx, ("$n", name), ("$d", isReceipt ? "receipt" : "payment"), ("$a", amount.Paise), ("$f", frequency.ToDb()), ("$s", DateInput.ToStorage(start)),
                    ("$e", end is DateOnly x ? DateInput.ToStorage(x) : null), ("$acc", accountId), ("$notes", notes.Trim()), ("$now", now), ("$id", rid));
            }

            RecomputeRecurringDue(rid, tx);
            _audit.Write(tx, "recurring_items", rid, id is null ? "create" : "update", null, new { name, amount = amount.Paise });
            return rid;
        });
        return ListRecurring().Single(r => r.Id == itemId);
    }

    public IReadOnlyList<TrackedPayment> RecurringPayments(long itemId) =>
        _db.Query(
            "SELECT id, due_date, paid_date, amount FROM recurring_payments WHERE item_id = $id ORDER BY due_date",
            r => new TrackedPayment(r.GetInt64(0), DateInput.FromStorage(r.GetString(1)), DateInput.FromStorage(r.GetString(2)), new Money(r.GetInt64(3))),
            null,
            ("$id", itemId));

    /// <summary>Marks the next occurrence done (paid or received) and moves the due date on. Does not touch the ledger.</summary>
    public RecurringItem RecordRecurring(long itemId, DateOnly on, Money? amount = null)
    {
        RecurringItem item = ListRecurring().SingleOrDefault(i => i.Id == itemId) ?? throw new MasterDataException("That item no longer exists.");
        if (item.NextDue is not DateOnly due)
        {
            throw new MasterDataException($"{item.Name} has ended; nothing more is due.");
        }

        _db.InTransaction(tx =>
        {
            _db.Execute(
                "INSERT INTO recurring_payments (item_id, due_date, paid_date, amount, created_at) VALUES ($i, $d, $p, $a, $now)",
                tx, ("$i", itemId), ("$d", DateInput.ToStorage(due)), ("$p", DateInput.ToStorage(on)), ("$a", (amount ?? item.Amount).Paise), ("$now", _db.Now()));
            RecomputeRecurringDue(itemId, tx);
            _audit.Write(tx, "recurring_items", itemId, "payment", null, new { due = DateInput.ToStorage(due) });
        });
        return ListRecurring().Single(i => i.Id == itemId);
    }

    public void DeleteRecurring(long id) =>
        _db.InTransaction(tx =>
        {
            _db.Execute("DELETE FROM recurring_payments WHERE item_id = $id", tx, ("$id", id));
            _db.Execute("DELETE FROM recurring_items WHERE id = $id", tx, ("$id", id));
            _audit.Write(tx, "recurring_items", id, "delete", null, null);
        });

    private void RecomputeRecurringDue(long id, SqliteTransaction tx)
    {
        var row = _db.Query("SELECT frequency, start_date, end_date FROM recurring_items WHERE id = $id",
            r => (F: FrequencyText.Parse(r.GetString(0)), S: DateInput.FromStorage(r.GetString(1)), E: r.IsDBNull(2) ? (DateOnly?)null : DateInput.FromStorage(r.GetString(2))), tx, ("$id", id)).Single();
        var done = _db.Query("SELECT due_date FROM recurring_payments WHERE item_id = $id", r => r.GetString(0), tx, ("$id", id)).ToHashSet();
        DateOnly? next = null;
        int guard = 0;
        for (DateOnly d = row.S; (row.E is null || d <= row.E) && guard < 5000; d = row.F.Next(d, row.S.Day), guard++)
        {
            if (!done.Contains(DateInput.ToStorage(d)))
            {
                next = d;
                break;
            }
        }

        _db.Execute("UPDATE recurring_items SET next_due = $d WHERE id = $id", tx, ("$d", next is DateOnly n ? DateInput.ToStorage(n) : null), ("$id", id));
    }

    // ---- Credit cards -----------------------------------------------------

    public IReadOnlyList<CreditCard> ListCards() =>
        _db.Query(
            "SELECT id, name, statement_day, due_day, credit_limit, account_id, notes FROM credit_cards ORDER BY name",
            r => new CreditCard(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.IsDBNull(4) ? null : new Money(r.GetInt64(4)), r.IsDBNull(5) ? null : r.GetInt64(5), r.GetString(6)));

    public CreditCard SaveCard(long? id, string name, int statementDay, int dueDay, Money? limit, long? accountId, string notes)
    {
        name = Require(name, "Enter the card's name.");
        if (statementDay is < 1 or > 31 || dueDay is < 1 or > 31)
        {
            throw new MasterDataException("Statement and due days are days of the month, 1 to 31.");
        }

        string now = _db.Now();
        try
        {
            long cardId = _db.InTransaction(tx =>
            {
                long cid = id ?? _db.Insert(
                    "INSERT INTO credit_cards (name, statement_day, due_day, credit_limit, account_id, notes, created_at, updated_at) VALUES ($n, $s, $d, $l, $a, $notes, $now, $now)",
                    tx, ("$n", name), ("$s", statementDay), ("$d", dueDay), ("$l", limit?.Paise), ("$a", accountId), ("$notes", notes.Trim()), ("$now", now));
                if (id is not null)
                {
                    _db.Execute(
                        "UPDATE credit_cards SET name = $n, statement_day = $s, due_day = $d, credit_limit = $l, account_id = $a, notes = $notes, updated_at = $now WHERE id = $id",
                        tx, ("$n", name), ("$s", statementDay), ("$d", dueDay), ("$l", limit?.Paise), ("$a", accountId), ("$notes", notes.Trim()), ("$now", now), ("$id", cid));
                }

                _audit.Write(tx, "credit_cards", cid, id is null ? "create" : "update", null, new { name });
                return cid;
            });
            return ListCards().Single(c => c.Id == cardId);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new MasterDataException($"A card named {name} already exists.");
        }
    }

    public void DeleteCard(long id) =>
        _db.InTransaction(tx =>
        {
            _db.Execute("DELETE FROM card_statements WHERE card_id = $id", tx, ("$id", id));
            _db.Execute("DELETE FROM credit_cards WHERE id = $id", tx, ("$id", id));
            _audit.Write(tx, "credit_cards", id, "delete", null, null);
        });

    public IReadOnlyList<CardStatement> ListStatements(long? cardId = null) =>
        _db.Query(
            "SELECT s.id, s.card_id, c.name, s.statement_date, s.due_date, s.total_due, s.min_due, s.paid FROM card_statements s JOIN credit_cards c ON c.id = s.card_id " +
            "WHERE ($c IS NULL OR s.card_id = $c) ORDER BY s.statement_date DESC",
            r => new CardStatement(r.GetInt64(0), r.GetInt64(1), r.GetString(2), DateInput.FromStorage(r.GetString(3)), DateInput.FromStorage(r.GetString(4)),
                new Money(r.GetInt64(5)), new Money(r.GetInt64(6)), new Money(r.GetInt64(7))),
            null,
            ("$c", cardId));

    /// <summary>The due date for a statement on <paramref name="statementDate"/>: the card's due day after the statement date.</summary>
    public static DateOnly DueAfter(DateOnly statementDate, int dueDay)
    {
        DateOnly d = new(statementDate.Year, statementDate.Month, Math.Min(dueDay, DateTime.DaysInMonth(statementDate.Year, statementDate.Month)));
        if (d <= statementDate)
        {
            DateOnly next = new DateOnly(statementDate.Year, statementDate.Month, 1).AddMonths(1);
            d = new DateOnly(next.Year, next.Month, Math.Min(dueDay, DateTime.DaysInMonth(next.Year, next.Month)));
        }

        return d;
    }

    public CardStatement AddStatement(long cardId, DateOnly statementDate, DateOnly dueDate, Money total, Money minimum)
    {
        CheckStatement(statementDate, dueDate, total, minimum);
        try
        {
            long id = _db.InTransaction(tx =>
            {
                string now = _db.Now();
                long sid = _db.Insert(
                    "INSERT INTO card_statements (card_id, statement_date, due_date, total_due, min_due, paid, created_at, updated_at) VALUES ($c, $s, $d, $t, $m, 0, $now, $now)",
                    tx, ("$c", cardId), ("$s", DateInput.ToStorage(statementDate)), ("$d", DateInput.ToStorage(dueDate)), ("$t", total.Paise), ("$m", minimum.Paise), ("$now", now));
                _audit.Write(tx, "card_statements", sid, "create", null, new { cardId, total = total.Paise });
                return sid;
            });
            return ListStatements(cardId).Single(s => s.Id == id);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new MasterDataException("That card already has a statement on that date.");
        }
    }

    /// <summary>Corrects a statement. What has been paid against it is kept.</summary>
    public CardStatement UpdateStatement(long id, long cardId, DateOnly statementDate, DateOnly dueDate, Money total, Money minimum)
    {
        CheckStatement(statementDate, dueDate, total, minimum);
        try
        {
            _db.InTransaction(tx =>
            {
                _db.Execute(
                    "UPDATE card_statements SET card_id = $c, statement_date = $s, due_date = $d, total_due = $t, min_due = $m, updated_at = $now WHERE id = $id",
                    tx, ("$c", cardId), ("$s", DateInput.ToStorage(statementDate)), ("$d", DateInput.ToStorage(dueDate)), ("$t", total.Paise), ("$m", minimum.Paise), ("$now", _db.Now()), ("$id", id));
                _audit.Write(tx, "card_statements", id, "update", null, new { cardId, total = total.Paise });
            });
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new MasterDataException("That card already has a statement on that date.");
        }

        return ListStatements().Single(s => s.Id == id);
    }

    private static void CheckStatement(DateOnly statementDate, DateOnly dueDate, Money total, Money minimum)
    {
        if (total.IsNegative || minimum.IsNegative || minimum > total)
        {
            throw new MasterDataException("The minimum due must be between zero and the total due.");
        }

        if (dueDate < statementDate)
        {
            throw new MasterDataException("The due date is before the statement date.");
        }
    }

    /// <summary>Adds a payment against a statement. Does not touch the ledger.</summary>
    public CardStatement PayStatement(long statementId, Money amount)
    {
        if (amount.Paise <= 0)
        {
            throw new MasterDataException("Enter the amount paid.");
        }

        _db.InTransaction(tx =>
        {
            _db.Execute("UPDATE card_statements SET paid = paid + $a, updated_at = $now WHERE id = $id", tx, ("$a", amount.Paise), ("$now", _db.Now()), ("$id", statementId));
            _audit.Write(tx, "card_statements", statementId, "payment", null, new { amount = amount.Paise });
        });
        return ListStatements().Single(s => s.Id == statementId);
    }

    public void DeleteStatement(long id) =>
        _db.InTransaction(tx =>
        {
            _db.Execute("DELETE FROM card_statements WHERE id = $id", tx, ("$id", id));
            _audit.Write(tx, "card_statements", id, "delete", null, null);
        });

    // ---- Everything due ---------------------------------------------------

    /// <summary>Open reminders, EMIs, recurring items and unpaid card statements due on or before <paramref name="until"/>, earliest first.</summary>
    public IReadOnlyList<DueItem> Due(DateOnly until)
    {
        var items = new List<DueItem>();
        items.AddRange(ListReminders(includeDone: false).Where(r => r.DueDate <= until).Select(r => new DueItem("Reminder", r.Title, r.DueDate, r.Amount, r.Id)));
        items.AddRange(ListLoans().Where(l => l.NextDue is DateOnly d && d <= until).Select(l => new DueItem("EMI", l.Name, l.NextDue!.Value, l.Emi, l.Id)));
        items.AddRange(ListRecurring().Where(i => i.NextDue is DateOnly d && d <= until).Select(i => new DueItem(i.IsReceipt ? "Receipt" : "Payment", i.Name, i.NextDue!.Value, i.Amount, i.Id)));
        items.AddRange(ListStatements().Where(s => !s.Outstanding.IsZero && s.DueDate <= until).Select(s => new DueItem("Card", s.CardName + " bill", s.DueDate, s.Outstanding, s.Id)));
        return items.OrderBy(i => i.DueDate).ThenBy(i => i.Title, StringComparer.Ordinal).ToList();
    }

    // ---- Optional accounting entry ----------------------------------------

    /// <summary>A payment voucher for an EMI, for the user to review (and split into principal and interest) before posting. Nothing is posted here.</summary>
    public static VoucherDraft DraftFor(Loan loan, long fromAccountId, DateOnly date) =>
        VoucherDraft.New(VoucherType.PMT, date, $"EMI: {loan.Name}",
            DraftLine.Dr(loan.AccountId ?? throw new MasterDataException($"Choose the ledger account for {loan.Name} first (edit the loan)."), loan.Emi),
            DraftLine.Cr(fromAccountId, loan.Emi, PaymentMode.Bank));

    /// <summary>A payment or receipt voucher for a recurring item, for the user to review before posting.</summary>
    public static VoucherDraft DraftFor(RecurringItem item, long moneyAccountId, DateOnly date)
    {
        long other = item.AccountId ?? throw new MasterDataException($"Choose the ledger account for {item.Name} first (edit the item).");
        return item.IsReceipt
            ? VoucherDraft.New(VoucherType.RCT, date, item.Name, DraftLine.Dr(moneyAccountId, item.Amount, PaymentMode.Bank), DraftLine.Cr(other, item.Amount))
            : VoucherDraft.New(VoucherType.PMT, date, item.Name, DraftLine.Dr(other, item.Amount), DraftLine.Cr(moneyAccountId, item.Amount, PaymentMode.Bank));
    }

    public static VoucherDraft DraftFor(CardStatement s, long cardAccountId, long fromAccountId, DateOnly date, Money amount) =>
        VoucherDraft.New(VoucherType.PMT, date, $"{s.CardName} bill, statement {DateInput.ToDisplay(s.StatementDate)}",
            DraftLine.Dr(cardAccountId, amount), DraftLine.Cr(fromAccountId, amount, PaymentMode.Bank));

    private static string Require(string? text, string message)
    {
        text = text?.Trim() ?? string.Empty;
        return text.Length == 0 ? throw new MasterDataException(message) : text;
    }
}
