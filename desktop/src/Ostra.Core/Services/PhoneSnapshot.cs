using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ostra.Core.Data;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

/// <summary>What the phone gets back (docs/SPEC.md §6), built fresh for each request.</summary>
public sealed class PhoneSnapshot
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly OstraDatabase _db;
    private readonly ChartOfAccounts _accounts;
    private readonly FiscalYears _years;
    private readonly Ledger _ledger;
    private readonly Budgets _budgets;
    private readonly Trackers _trackers;
    private readonly PhoneInbox _inbox;

    public PhoneSnapshot(OstraDatabase db, ChartOfAccounts accounts, FiscalYears years, Ledger ledger, Budgets budgets, Trackers trackers, PhoneInbox inbox)
    {
        _db = db;
        _accounts = accounts;
        _years = years;
        _ledger = ledger;
        _budgets = budgets;
        _trackers = trackers;
        _inbox = inbox;
    }

    public string Build(string deviceId)
    {
        DateOnly today = _db.Clock.Today;
        FiscalYear fy = FiscalYear.For(today);
        long? yearId = _years.Find(fy)?.Id;
        var groups = _accounts.ListGroups().ToDictionary(g => g.Id);
        var active = _accounts.ListAccounts(includeInactive: false);
        var uses = _db.Query(
            "SELECT l.account_id, COUNT(*) FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id WHERE v.status = 'posted' GROUP BY l.account_id",
            r => (Id: r.GetInt64(0), Count: r.GetInt64(1))).ToDictionary(x => x.Id, x => x.Count);

        string Kind(Account a) =>
            !_accounts.IsCashOrBank(a) ? groups[a.GroupId].Nature.ToString().ToLowerInvariant()
            : a.Name.Contains("cash", StringComparison.OrdinalIgnoreCase) ? "cash"
            : "bank";

        var balances = yearId is long id ? _ledger.Balances(id, today).ToDictionary(b => b.Account.Id) : [];

        // Income and expense for the last six months, leaving out opening and year-end closing entries.
        var month = new DateOnly(today.Year, today.Month, 1);
        var periods = Enumerable.Range(-5, 6).Select(n => month.AddMonths(n).ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToList();
        var totals = _db.Query(
            "SELECT substr(v.date, 1, 7), l.account_id, SUM(l.debit) - SUM(l.credit) FROM voucher_lines l JOIN vouchers v ON v.id = l.voucher_id " +
            "WHERE v.status = 'posted' AND v.type NOT IN ('OPN', 'CLS') AND v.date >= $from AND v.date <= $to GROUP BY 1, l.account_id",
            r => (Period: r.GetString(0), Id: r.GetInt64(1), Net: r.GetInt64(2)),
            null,
            ("$from", DateInput.ToStorage(month.AddMonths(-5))),
            ("$to", DateInput.ToStorage(month.AddMonths(1).AddDays(-1))));
        var all = _accounts.ListAccounts().ToDictionary(a => a.Id);
        GroupNature NatureOf(long accountId) => groups[all[accountId].GroupId].Nature;
        long Sum(string period, GroupNature nature) => totals.Where(t => t.Period == period && NatureOf(t.Id) == nature).Sum(t => t.Net);
        var history = periods.Select(p => new { Period = p, IncomePaise = -Sum(p, GroupNature.Income), ExpensePaise = Sum(p, GroupNature.Expense) }).ToList();

        var snapshot = new
        {
            SchemaVersion = 1,
            GeneratedAt = _db.Now(),
            Fy = fy.Label,
            Accounts = active.Select(a => new
            {
                a.Code,
                a.Name,
                Group = groups[a.GroupId].Name,
                Nature = a.NormalSide.ToDb(),
                Kind = Kind(a),
                Uses = uses.GetValueOrDefault(a.Id),
            }),
            Balances = active.Where(_accounts.IsCashOrBank).Select(a => new
            {
                a.Code,
                a.Name,
                BalancePaise = balances.TryGetValue(a.Id, out AccountBalance? b) ? b.Closing.Paise : 0,
                Side = (b?.ClosingSide ?? Side.Dr).ToDb(),
            }),
            Month = history[^1],
            History = history,
            ExpenseByAccount = totals
                .Where(t => t.Period.CompareTo(periods[^2]) >= 0 && t.Net != 0 && NatureOf(t.Id) == GroupNature.Expense)
                .Select(t => new { t.Period, all[t.Id].Code, all[t.Id].Name, AmountPaise = t.Net }),
            Budgets = _budgets.Utilisation(fy, today.Month).Select(l => new
            {
                Name = l.AccountId is long accountId ? _accounts.FindAccount(accountId)?.Name ?? l.Name : l.Name,
                Period = "month",
                BudgetPaise = l.Budget.Paise,
                ActualPaise = l.Actual.Paise,
                State = l.State.ToString().ToLowerInvariant(),
            }),
            Reminders = _trackers.Due(today.AddDays(60)).Select(d => new
            {
                Id = $"{d.Kind}:{d.SourceId}:{DateInput.ToStorage(d.DueDate)}",
                d.Kind,
                d.Title,
                DueDate = DateInput.ToStorage(d.DueDate),
                AmountPaise = d.Amount?.Paise,
            }),
            InboxStatus = _inbox.FromDevice(deviceId).Select(i => new
            {
                i.Uuid,
                i.Status,
                Number = i.VoucherNumber,
                i.Reason,
            }),
        };
        return JsonSerializer.Serialize(snapshot, Json);
    }
}
