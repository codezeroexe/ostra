using System.Globalization;
using System.Text.Json;
using Ostra.Core.Data;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.Core.Sync;

/// <summary>
/// The read-only view the computer hands a phone (SPEC §6): accounts for its pickers, cash and bank balances,
/// this month's income and spend, budgets, everything due in the next 60 days (the phone's reminders) and what
/// became of the entries that phone sent. Field names are snake_case, as the phone's decoder expects.
/// </summary>
public sealed class PhoneSnapshot
{
    public const int SchemaVersion = 1;
    public const int DueDays = 60;
    public const int HistoryMonths = 6;
    public const int StatusDays = 120;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = false,
    };

    private readonly Books _books;

    public PhoneSnapshot(Books books)
    {
        _books = books;
    }

    public sealed record AccountRow(string Code, string Name, string Group, string Nature, string Kind, int Uses);

    public sealed record BalanceRow(string Code, string Name, long BalancePaise, string Side);

    public sealed record MonthRow(string Period, long IncomePaise, long ExpensePaise);

    public sealed record BudgetRow(string Name, string Period, long BudgetPaise, long ActualPaise, string State);

    public sealed record ReminderRow(string Id, string Kind, string Title, string DueDate, long? AmountPaise);

    public sealed record StatusRow(string Uuid, string Status, string? Number, string? Reason);

    public sealed record SpendRow(string Period, string Code, string Name, long AmountPaise);

    public sealed record Document(
        int SchemaVersion,
        string GeneratedAt,
        string Fy,
        IReadOnlyList<AccountRow> Accounts,
        IReadOnlyList<BalanceRow> Balances,
        MonthRow Month,
        IReadOnlyList<BudgetRow> Budgets,
        IReadOnlyList<ReminderRow> Reminders,
        IReadOnlyList<StatusRow> InboxStatus,
        IReadOnlyList<MonthRow> History,
        IReadOnlyList<SpendRow> ExpenseByAccount);

    /// <summary>The snapshot for one paired phone, as of now.</summary>
    public Document Build(string deviceId)
    {
        DateOnly today = _books.Clock.Today;
        FiscalYear fy = FiscalYear.For(today);
        var accounts = _books.Accounts.ListAccounts(includeInactive: false);
        var groups = _books.Accounts.ListGroups().ToDictionary(g => g.Id);
        var uses = Uses();

        string KindOf(Account a)
        {
            if (_books.Accounts.IsCashOrBank(a))
            {
                return a.Name.Contains("cash", StringComparison.OrdinalIgnoreCase) ? "cash" : "bank";
            }

            if (_books.Accounts.IsCard(a))
            {
                return "card";
            }

            return groups[a.GroupId].Nature switch
            {
                GroupNature.Expense => "expense",
                GroupNature.Income => "income",
                _ => "other",
            };
        }

        var accountRows = accounts
            .Select(a => new AccountRow(a.Code, a.Name, groups[a.GroupId].Name, a.NormalSide.ToDb(), KindOf(a), uses.TryGetValue(a.Id, out int n) ? n : 0))
            .Where(a => a.Kind != "other")
            .OrderBy(a => a.Code, StringComparer.Ordinal)
            .ToList();

        var moneyCodes = accountRows.Where(a => a.Kind is "cash" or "bank" or "card").Select(a => a.Code).ToHashSet(StringComparer.Ordinal);
        var balances = new List<BalanceRow>();
        if (_books.Years.Find(fy) is FiscalYearRecord year)
        {
            balances.AddRange(_books.Ledger.Balances(year.Id, today)
                .Where(b => moneyCodes.Contains(b.Account.Code))
                .OrderBy(b => b.Account.Code, StringComparer.Ordinal)
                .Select(b => new BalanceRow(b.Account.Code, b.Account.Name, b.Closing.Paise, b.ClosingSide.ToDb())));
        }
        else
        {
            balances.AddRange(accountRows.Where(a => moneyCodes.Contains(a.Code)).Select(a => new BalanceRow(a.Code, a.Name, 0, a.Nature)));
        }

        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var monthly = _books.Ledger.Monthly(fy).Concat(_books.Ledger.Monthly(fy.Previous)).ToDictionary(m => m.Month);
        var history = Enumerable.Range(0, HistoryMonths)
            .Select(i => thisMonth.AddMonths(i - HistoryMonths + 1))
            .Select(m => monthly.TryGetValue(m, out MonthlyResult? r) ? r : new MonthlyResult(m, Money.Zero, Money.Zero))
            .Select(r => new MonthRow(Period(r.Month), r.Income.Paise, r.Expense.Paise))
            .ToList();

        var budgets = _books.Budgets.Utilisation(fy, today.Month)
            .Select(b => new BudgetRow(StripCode(b.Name), "month", b.Budget.Paise, b.Actual.Paise, b.State.ToString().ToLowerInvariant()))
            .ToList();

        var reminders = _books.Trackers.Due(today.AddDays(DueDays))
            .Select(d => new ReminderRow(
                string.Create(CultureInfo.InvariantCulture, $"{d.Kind}:{d.SourceId}:{DateInput.ToStorage(d.DueDate)}"),
                d.Kind,
                d.Title,
                DateInput.ToStorage(d.DueDate),
                d.Amount?.Paise))
            .ToList();

        var status = _books.Inbox.ForDevice(deviceId, today.AddDays(-StatusDays))
            .Select(i => new StatusRow(i.Uuid.ToString(), i.Status.ToString().ToLowerInvariant(), i.VoucherNumber, i.Reason))
            .ToList();

        return new Document(
            SchemaVersion,
            _books.Database.Now(),
            fy.Label,
            accountRows,
            balances,
            history[^1],
            budgets,
            reminders,
            status,
            history,
            SpendByAccount(thisMonth.AddMonths(-1), thisMonth.AddMonths(1).AddDays(-1)));
    }

    public string ToJson(string deviceId) => JsonSerializer.Serialize(Build(deviceId), Json);

    private Dictionary<long, int> Uses() =>
        _books.Database.Query(
            "SELECT account_id, COUNT(*) FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id WHERE v.status = 'posted' AND v.type NOT IN ('OPN','CLS') GROUP BY account_id",
            r => (Id: r.GetInt64(0), Count: r.GetInt32(1))).ToDictionary(x => x.Id, x => x.Count);

    private List<SpendRow> SpendByAccount(DateOnly from, DateOnly to) =>
        _books.Database.Query(
            "SELECT substr(v.date, 1, 7), a.code, a.name, SUM(l.debit) - SUM(l.credit) " +
            "FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id JOIN accounts a ON a.id = l.account_id JOIN account_groups g ON g.id = a.group_id " +
            "WHERE v.status = 'posted' AND v.type NOT IN ('OPN','CLS') AND g.nature = 'expense' AND v.date >= $from AND v.date <= $to " +
            "GROUP BY substr(v.date, 1, 7), a.id HAVING SUM(l.debit) - SUM(l.credit) > 0 ORDER BY 1 DESC, 4 DESC",
            r => new SpendRow(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3)),
            null,
            ("$from", DateInput.ToStorage(from)),
            ("$to", DateInput.ToStorage(to)));

    private static string Period(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>Budget lines for an account are named "5102 Groceries"; the phone shows just the name.</summary>
    private static string StripCode(string name)
    {
        int space = name.IndexOf(' ', StringComparison.Ordinal);
        return space > 0 && name[..space].All(char.IsDigit) ? name[(space + 1)..] : name;
    }
}
