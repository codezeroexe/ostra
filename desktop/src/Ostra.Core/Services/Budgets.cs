using Ostra.Core.Data;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

/// <summary>A budget figure: for one account or one category (group), for a whole year or one month of it.</summary>
public sealed record BudgetEntry(long Id, FiscalYear Year, long? AccountId, long? GroupId, int? Month, Money Amount);

public enum BudgetState
{
    Ok,
    Near,
    Over,
}

/// <summary>Budget against actual for one account or category over a period (requirements §9).</summary>
public sealed record BudgetLine(string Name, string Kind, long? AccountId, long? GroupId, Money Budget, Money Actual)
{
    public Money Available => Budget - Actual;

    /// <summary>Actual as a percentage of budget, rounded down. 0 when there is no budget.</summary>
    public int Percent => Budget.Paise <= 0 ? 0 : (int)Math.Min(999, Actual.Paise * 100 / Budget.Paise);

    public BudgetState State => Actual > Budget ? BudgetState.Over : Percent >= Budgets.NearPercent ? BudgetState.Near : BudgetState.Ok;
}

/// <summary>
/// Budgets by account or category, yearly or monthly, compared with posted transactions (requirements §9).
/// Actuals are net of refunds and reversals: an expense account's actual is its debits less its credits in the period.
/// </summary>
public sealed class Budgets
{
    /// <summary>From this share of the budget a line is shown as near the limit.</summary>
    public const int NearPercent = 90;

    private readonly OstraDatabase _db;
    private readonly ChartOfAccounts _accounts;
    private readonly AuditLog _audit;

    public Budgets(OstraDatabase db, ChartOfAccounts accounts, AuditLog audit)
    {
        _db = db;
        _accounts = accounts;
        _audit = audit;
    }

    public IReadOnlyList<BudgetEntry> List(FiscalYear fy) =>
        _db.Query(
            "SELECT id, account_id, group_id, month, amount FROM budgets WHERE fy_label = $fy ORDER BY COALESCE(month, 0)",
            r => new BudgetEntry(r.GetInt64(0), fy, r.IsDBNull(1) ? null : r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt64(2), r.IsDBNull(3) ? null : r.GetInt32(3), new Money(r.GetInt64(4))),
            null,
            ("$fy", fy.Label));

    /// <summary>
    /// Copies last year's budgets into <paramref name="fy"/>. A budget already set there is left alone,
    /// and one for an account or category that no longer takes budgets is skipped. Returns how many were copied.
    /// </summary>
    public int CopyFromLastYear(FiscalYear fy)
    {
        var have = List(fy).Select(b => (b.AccountId, b.GroupId, b.Month)).ToHashSet();
        var active = _accounts.ListAccounts(includeInactive: false).Select(a => (long?)a.Id).ToHashSet();
        int copied = 0;
        foreach (BudgetEntry b in List(new FiscalYear(fy.StartYear - 1)))
        {
            if (!have.Contains((b.AccountId, b.GroupId, b.Month)) && (b.AccountId is null || active.Contains(b.AccountId)))
            {
                Set(fy, b.AccountId, b.GroupId, b.Month, b.Amount);
                copied++;
            }
        }

        return copied;
    }

    /// <summary>
    /// Sets (or revises) a budget. Give exactly one of <paramref name="accountId"/> and <paramref name="groupId"/>.
    /// <paramref name="month"/> is the calendar month (4 = April); null is the whole year. Zero removes it.
    /// </summary>
    public void Set(FiscalYear fy, long? accountId, long? groupId, int? month, Money amount)
    {
        if ((accountId is null) == (groupId is null))
        {
            throw new MasterDataException("Choose an account or a category for the budget.");
        }

        if (amount.IsNegative)
        {
            throw new MasterDataException("A budget cannot be negative.");
        }

        if (month is < 1 or > 12)
        {
            throw new MasterDataException("Month must be 1 to 12.");
        }

        _db.InTransaction(tx =>
        {
            _db.Execute(
                "DELETE FROM budgets WHERE fy_label = $fy AND COALESCE(account_id, 0) = $a AND COALESCE(group_id, 0) = $g AND COALESCE(month, 0) = $m",
                tx, ("$fy", fy.Label), ("$a", accountId ?? 0), ("$g", groupId ?? 0), ("$m", month ?? 0));
            if (!amount.IsZero)
            {
                string now = _db.Now();
                _db.Execute(
                    "INSERT INTO budgets (fy_label, account_id, group_id, month, amount, created_at, updated_at) VALUES ($fy, $a, $g, $m, $amt, $now, $now)",
                    tx, ("$fy", fy.Label), ("$a", accountId), ("$g", groupId), ("$m", month), ("$amt", amount.Paise), ("$now", now));
            }

            _audit.Write(tx, "budgets", accountId ?? groupId ?? 0, "set", null, new { fy = fy.Label, accountId, groupId, month, amount = amount.Paise });
        });
    }

    /// <summary>
    /// Budget against actual for a year, or for one month of it. For a month, a monthly budget is used if set,
    /// otherwise a twelfth of the yearly one. For the year, the yearly budget is used if set, otherwise the months added up.
    /// </summary>
    public IReadOnlyList<BudgetLine> Utilisation(FiscalYear fy, int? month = null)
    {
        DateOnly from = fy.Start;
        DateOnly to = fy.End;
        if (month is int m)
        {
            int year = m >= 4 ? fy.StartYear : fy.StartYear + 1;
            from = new DateOnly(year, m, 1);
            to = from.AddMonths(1).AddDays(-1);
        }

        var entries = List(fy);
        var accounts = _accounts.ListAccounts().ToDictionary(a => a.Id);
        var groups = _accounts.ListGroups().ToDictionary(g => g.Id);
        var net = _db.Query(
            "SELECT l.account_id, SUM(l.debit) - SUM(l.credit) FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
            "WHERE v.status = 'posted' AND v.type NOT IN ('OPN', 'CLS') AND v.date >= $from AND v.date <= $to GROUP BY l.account_id",
            r => (Id: r.GetInt64(0), Net: r.GetInt64(1)),
            null,
            ("$from", DateInput.ToStorage(from)),
            ("$to", DateInput.ToStorage(to))).ToDictionary(x => x.Id, x => x.Net);

        Money ActualFor(Account a)
        {
            net.TryGetValue(a.Id, out long n);
            return new Money(a.NormalSide == Side.Dr ? n : -n);
        }

        var lines = new List<BudgetLine>();
        foreach (var key in entries.Select(e => (e.AccountId, e.GroupId)).Distinct())
        {
            var mine = entries.Where(e => e.AccountId == key.AccountId && e.GroupId == key.GroupId).ToList();
            Money budget;
            if (month is int mm)
            {
                BudgetEntry? monthly = mine.FirstOrDefault(e => e.Month == mm);
                BudgetEntry? yearly = mine.FirstOrDefault(e => e.Month is null);
                if (monthly is not null)
                {
                    budget = monthly.Amount;
                }
                else if (yearly is not null)
                {
                    budget = new Money(yearly.Amount.Paise / 12);
                }
                else
                {
                    continue;
                }
            }
            else
            {
                BudgetEntry? yearly = mine.FirstOrDefault(e => e.Month is null);
                budget = yearly?.Amount ?? mine.Where(e => e.Month is not null).Aggregate(Money.Zero, (s, e) => s + e.Amount);
            }

            if (key.AccountId is long accountId && accounts.TryGetValue(accountId, out Account? account))
            {
                lines.Add(new BudgetLine($"{account.Code} {account.Name}", "Account", accountId, null, budget, ActualFor(account)));
            }
            else if (key.GroupId is long groupId && groups.TryGetValue(groupId, out AccountGroup? group))
            {
                Money actual = accounts.Values.Where(a => _accounts.IsWithin(a.GroupId, groupId)).Aggregate(Money.Zero, (s, a) => s + ActualFor(a));
                lines.Add(new BudgetLine(group.Name, "Category", null, groupId, budget, actual));
            }
        }

        return lines.OrderByDescending(l => l.State).ThenByDescending(l => l.Percent).ThenBy(l => l.Name, StringComparer.Ordinal).ToList();
    }
}
