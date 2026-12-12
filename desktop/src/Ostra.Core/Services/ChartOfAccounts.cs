using Microsoft.Data.Sqlite;
using Ostra.Core.Data;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

public sealed class AccountInUseException : Exception
{
    public AccountInUseException(Account account, int lineCount)
        : base($"{account.Name} has {lineCount} transaction line(s) or an opening balance and cannot be deleted. Deactivate it instead to keep its history.")
    {
        Account = account;
        LineCount = lineCount;
    }

    public Account Account { get; }

    public int LineCount { get; }
}

public sealed class MasterDataException : Exception
{
    public MasterDataException(string message)
        : base(message)
    {
    }
}

/// <summary>What deleting a group does: where its accounts and sub-groups go, or why it cannot be deleted.</summary>
public sealed record GroupDeletePlan(
    AccountGroup Group, bool CanDelete, string? Reason, int AccountsMoved, int GroupsMoved, AccountGroup? AccountsTarget, AccountGroup? NewParent, int BudgetsRemoved,
    string? Warning = null, AccountGroup? TakesOver = null)
{
    public static GroupDeletePlan Refused(AccountGroup group, string reason) => new(group, false, reason, 0, 0, null, null, 0);
}

/// <summary>Account groups and GL accounts (requirements §4).</summary>
public sealed class ChartOfAccounts
{
    /// <summary>Code of the Capital account that opening differences and year-end results go to.</summary>
    public const string CapitalCode = "3001";

    private readonly OstraDatabase _db;
    private readonly AuditLog _audit;
    private readonly Settings _settings;

    public ChartOfAccounts(OstraDatabase db, AuditLog audit, Settings settings)
    {
        _db = db;
        _audit = audit;
        _settings = settings;
    }

    // ---- Groups -------------------------------------------------------------

    public IReadOnlyList<AccountGroup> ListGroups() =>
        _db.Query("SELECT id, name, parent_id, nature, sort_order FROM account_groups ORDER BY sort_order, name", ReadGroup);

    public AccountGroup GetGroup(long id) =>
        _db.Query("SELECT id, name, parent_id, nature, sort_order FROM account_groups WHERE id = $id", ReadGroup, null, ("$id", id)).SingleOrDefault()
        ?? throw new MasterDataException($"Group {id} does not exist.");

    /// <summary>Creates a group. A sub-group takes its parent's nature.</summary>
    public AccountGroup CreateGroup(string name, GroupNature nature, long? parentId = null, int sortOrder = 0)
    {
        name = RequireName(name);
        if (parentId is long pid)
        {
            nature = GetGroup(pid).Nature;
        }

        return _db.InTransaction(tx =>
        {
            string now = _db.Now();
            long id = _db.Insert(
                "INSERT INTO account_groups (name, parent_id, nature, sort_order, created_at, updated_at) VALUES ($n, $p, $na, $s, $now, $now)",
                tx,
                ("$n", name),
                ("$p", parentId),
                ("$na", nature.ToDb()),
                ("$s", sortOrder),
                ("$now", now));
            var group = new AccountGroup(id, name, parentId, nature, sortOrder);
            _audit.Write(tx, "account_groups", id, "create", null, group);
            return group;
        });
    }

    /// <summary>Renames a group. Its nature never changes, so reports stay consistent.</summary>
    public AccountGroup RenameGroup(long id, string name)
    {
        AccountGroup before = GetGroup(id);
        name = RequireName(name);
        return _db.InTransaction(tx =>
        {
            _db.Execute("UPDATE account_groups SET name = $n, updated_at = $now WHERE id = $id", tx, ("$n", name), ("$now", _db.Now()), ("$id", id));
            AccountGroup after = before with { Name = name };
            _audit.Write(tx, "account_groups", id, "update", before, after);
            return after;
        });
    }

    /// <summary>
    /// Says what deleting a group would do, or why it cannot be deleted, without changing anything.
    /// The answer is the same plan that <see cref="DeleteGroup"/> carries out.
    /// </summary>
    public GroupDeletePlan PlanGroupDelete(long id)
    {
        AccountGroup group = GetGroup(id);
        var groups = ListGroups();
        var kids = groups.Where(g => g.ParentId == id).OrderBy(g => g.SortOrder).ThenBy(g => g.Name).ToList();
        var accounts = ListAccounts().Where(a => a.GroupId == id).ToList();
        int budgets = Convert.ToInt32(
            _db.Scalar("SELECT COUNT(*) FROM budgets WHERE group_id = $id", null, ("$id", id)),
            System.Globalization.CultureInfo.InvariantCulture);

        bool isCashBank = id == _settings.CashBankGroupId;
        bool isCards = id == _settings.CardGroupId;
        Account? system = accounts.FirstOrDefault(a => a.IsSystem);

        // Where the accounts go: the parent; for a top-level group, its first sub-group, or another top-level group of the same kind.
        AccountGroup? target = group.ParentId is long pid
            ? groups.First(g => g.Id == pid)
            : kids.FirstOrDefault() ?? groups.Where(g => g.Id != id && g.ParentId is null && g.Nature == group.Nature).OrderBy(g => g.SortOrder).ThenBy(g => g.Name).FirstOrDefault();

        if (target is null && system is not null)
        {
            return GroupDeletePlan.Refused(group, $"{group.Name} holds the {system.Name} account ({system.Code}), which year-end and opening balances post to, and there is no other {NatureWord(group.Nature)} category to move it to. Add another category of kind {NatureWord(group.Nature)} first, then delete {group.Name}; the account moves there with its entries.");
        }

        if (target is null && accounts.Count > 0)
        {
            return GroupDeletePlan.Refused(group, $"{group.Name} has {accounts.Count} account(s) and there is no other {NatureWord(group.Nature)} category to move them to. Add one first, or move the accounts on the Accounts page.");
        }

        AccountGroup? newParent = group.ParentId is long p ? groups.First(g => g.Id == p) : null;

        // Payments find money accounts by the Cash and bank category, and card payments by Credit cards.
        // When either is deleted, Ostra looks in the category that takes over its accounts instead.
        AccountGroup? takesOver = target;
        string? warning = null;
        if (isCashBank || isCards)
        {
            string what = isCashBank ? "cash and bank accounts, which payments are made from" : "credit cards";
            warning = takesOver is null
                ? $"Ostra will treat every {NatureWord(group.Nature)} account as one of your {what}."
                : $"Ostra will treat every account in {takesOver.Name} as one of your {what}.";
        }

        return new GroupDeletePlan(group, true, null, accounts.Count, kids.Count, accounts.Count > 0 ? target : null, newParent, budgets, warning, isCashBank || isCards ? takesOver : null);
    }

    /// <summary>
    /// Deletes a group, built-in or added. Nothing in the books is lost: its accounts move up to the parent
    /// (for a top-level group, to its first sub-group or another top-level group of the same kind), its
    /// sub-groups move up a level, and entries stay as they are because they belong to accounts, not groups.
    /// Budgets set on the deleted group itself are removed. If it is the Cash and bank or Credit cards group,
    /// the group that takes over its accounts takes over that role. Refused only when accounts, such as the
    /// system Capital account, would have no group of the same kind to go to.
    /// </summary>
    public GroupDeletePlan DeleteGroup(long id)
    {
        GroupDeletePlan plan = PlanGroupDelete(id);
        if (!plan.CanDelete)
        {
            throw new MasterDataException(plan.Reason!);
        }

        AccountGroup group = plan.Group;
        bool isCashBank = id == _settings.CashBankGroupId;
        bool isCards = id == _settings.CardGroupId;
        _db.InTransaction(tx =>
        {
            string now = _db.Now();
            if (plan.AccountsTarget is AccountGroup target)
            {
                foreach (Account account in _db.Query(
                    "SELECT id, code, name, group_id, nature, is_active, is_system FROM accounts WHERE group_id = $id", ReadAccount, tx, ("$id", id)))
                {
                    _db.Execute("UPDATE accounts SET group_id = $g, updated_at = $now WHERE id = $a", tx, ("$g", target.Id), ("$now", now), ("$a", account.Id));
                    _audit.Write(tx, "accounts", account.Id, "update", account, account with { GroupId = target.Id });
                }
            }

            // Sub-groups move up to the deleted group's parent (or become top level). The first sub-group of a
            // top-level group may have just received its accounts; it moves up too and keeps them.
            foreach (AccountGroup kid in _db.Query(
                "SELECT id, name, parent_id, nature, sort_order FROM account_groups WHERE parent_id = $id", ReadGroup, tx, ("$id", id)))
            {
                _db.Execute("UPDATE account_groups SET parent_id = $p, updated_at = $now WHERE id = $k", tx, ("$p", group.ParentId), ("$now", now), ("$k", kid.Id));
                _audit.Write(tx, "account_groups", kid.Id, "update", kid, kid with { ParentId = group.ParentId });
            }

            if (isCashBank)
            {
                _settings.Set(Settings.CashBankGroupKey, plan.TakesOver?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), tx);
            }

            if (isCards)
            {
                _settings.Set(Settings.CardGroupKey, plan.TakesOver?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), tx);
            }

            _db.Execute("DELETE FROM budgets WHERE group_id = $id", tx, ("$id", id));
            _db.Execute("DELETE FROM account_groups WHERE id = $id", tx, ("$id", id));
            _audit.Write(tx, "account_groups", id, "delete", group, null);
        });

        return plan;
    }

    private static string NatureWord(GroupNature nature) => nature switch
    {
        GroupNature.Asset => "asset",
        GroupNature.Liability => "liability",
        GroupNature.Equity => "capital",
        GroupNature.Income => "income",
        _ => "expense",
    };

    /// <summary>True if the group is, or sits under, <paramref name="ancestorId"/>.</summary>
    public bool IsWithin(long groupId, long? ancestorId)
    {
        if (ancestorId is null)
        {
            return false;
        }

        var parents = ListGroups().ToDictionary(g => g.Id, g => g.ParentId);
        long? current = groupId;
        while (current is long c)
        {
            if (c == ancestorId)
            {
                return true;
            }

            current = parents.GetValueOrDefault(c);
        }

        return false;
    }

    /// <summary>Cash in hand and bank accounts: the group set up as "Cash and bank", and its sub-groups.</summary>
    public bool IsCashOrBank(Account account) => IsInRole(account, _settings.CashBankGroupId, GroupNature.Asset);

    /// <summary>Credit-card accounts, which a payment may also credit.</summary>
    public bool IsCard(Account account) => IsInRole(account, _settings.CardGroupId, GroupNature.Liability);

    /// <summary>
    /// True if the account sits in the group set for a role (Cash and bank, Credit cards). If that group
    /// no longer exists, every account of the role's kind counts, so payments keep working.
    /// </summary>
    private bool IsInRole(Account account, long? roleGroupId, GroupNature fallback)
    {
        var groups = ListGroups();
        if (roleGroupId is long id && groups.Any(g => g.Id == id))
        {
            return IsWithin(account.GroupId, id);
        }

        return groups.FirstOrDefault(g => g.Id == account.GroupId)?.Nature == fallback;
    }

    /// <summary>
    /// Suggests the next unused code for an account in this group: one more than the highest
    /// numeric code already in the group, or the first code of the nature's range (1001, 2001, …).
    /// </summary>
    public string NextFreeCode(long groupId)
    {
        AccountGroup group = GetGroup(groupId);
        var all = ListAccounts();
        var codes = all.Select(a => a.Code).ToHashSet(StringComparer.Ordinal);
        long rangeStart = NatureRangeStart(group.Nature);
        long rangeEnd = rangeStart + 998;

        // After the highest code this group already has inside its own range (a stray 9999 is ignored).
        long start = all
            .Where(a => a.GroupId == groupId && long.TryParse(a.Code, out _))
            .Select(a => long.Parse(a.Code, System.Globalization.CultureInfo.InvariantCulture))
            .Where(c => c >= rangeStart && c <= rangeEnd)
            .DefaultIfEmpty(rangeStart - 1)
            .Max() + 1;

        for (long candidate = start; candidate <= rangeEnd; candidate++)
        {
            if (!codes.Contains(candidate.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            {
                return candidate.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        // The tail of the range is full: the lowest free code anywhere in it.
        for (long candidate = rangeStart; candidate <= rangeEnd; candidate++)
        {
            if (!codes.Contains(candidate.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            {
                return candidate.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return (rangeEnd + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>First code of the 1xxx–5xxx range for a nature.</summary>
    public static long NatureRangeStart(GroupNature nature) => nature switch
    {
        GroupNature.Asset => 1001,
        GroupNature.Liability => 2001,
        GroupNature.Equity => 3001,
        GroupNature.Income => 4001,
        _ => 5001,
    };

    /// <summary>True if a numeric code sits in its nature's range (asset 1xxx, liability 2xxx, …).</summary>
    public static bool CodeFitsNature(string code, GroupNature nature) =>
        code.Length == 4 && code[0] == (char)('0' + (NatureRangeStart(nature) / 1000)) && code.All(char.IsAsciiDigit);

    // ---- Accounts -----------------------------------------------------------

    public IReadOnlyList<Account> ListAccounts(bool includeInactive = true) =>
        _db.Query(
            "SELECT id, code, name, group_id, nature, is_active, is_system FROM accounts WHERE ($all = 1 OR is_active = 1) ORDER BY code",
            ReadAccount,
            null,
            ("$all", includeInactive ? 1 : 0));

    public Account? FindAccount(long id) => FindAccount(id, null);

    internal Account? FindAccount(long id, SqliteTransaction? tx) =>
        _db.Query("SELECT id, code, name, group_id, nature, is_active, is_system FROM accounts WHERE id = $id", ReadAccount, tx, ("$id", id)).SingleOrDefault();

    public Account? FindAccountByCode(string code) => FindAccountByCode(code, null);

    internal Account? FindAccountByCode(string code, SqliteTransaction? tx) =>
        _db.Query("SELECT id, code, name, group_id, nature, is_active, is_system FROM accounts WHERE code = $c", ReadAccount, tx, ("$c", code.Trim())).SingleOrDefault();

    public Account GetAccount(long id) => FindAccount(id) ?? throw new MasterDataException($"Account {id} does not exist.");

    public Account Capital => FindAccountByCode(CapitalCode) ?? throw new MasterDataException("The Capital account (3001) is missing.");

    public GroupNature NatureOf(Account account) => GetGroup(account.GroupId).Nature;

    /// <summary>Creates a GL account. Its normal side defaults from the group's nature.</summary>
    public Account CreateAccount(string code, string name, long groupId, Side? normalSide = null)
    {
        code = RequireCode(code);
        name = RequireName(name);
        AccountGroup group = GetGroup(groupId);
        if (FindAccountByCode(code) is not null)
        {
            throw new MasterDataException($"Account code {code} is already used.");
        }

        Side side = normalSide ?? group.Nature.NormalSide();
        return _db.InTransaction(tx => InsertAccount(tx, code, name, groupId, side, isSystem: false));
    }

    /// <summary>Renames or regroups an account. History stays attached because lines reference the id, not the name.</summary>
    public Account UpdateAccount(long id, string code, string name, long groupId, Side normalSide)
    {
        Account before = GetAccount(id);
        code = RequireCode(code);
        name = RequireName(name);
        GetGroup(groupId);
        Account? clash = FindAccountByCode(code);
        if (clash is not null && clash.Id != id)
        {
            throw new MasterDataException($"Account code {code} is already used by {clash.Name}.");
        }

        if (before.IsSystem && code != before.Code)
        {
            throw new MasterDataException($"{before.Name} is a system account; its code cannot change.");
        }

        GroupNature oldNature = GetGroup(before.GroupId).Nature;
        GroupNature newNature = GetGroup(groupId).Nature;
        if (oldNature != newNature && UsageCount(id) > 0)
        {
            throw new MasterDataException(
                $"{before.Name} has entries as {oldNature.ToDb()}. Moving it to a {newNature.ToDb()} group would move its past figures in every report. " +
                "Create a new account in that group instead, and deactivate this one.");
        }

        return _db.InTransaction(tx =>
        {
            _db.Execute(
                "UPDATE accounts SET code = $c, name = $n, group_id = $g, nature = $s, updated_at = $now WHERE id = $id",
                tx,
                ("$c", code),
                ("$n", name),
                ("$g", groupId),
                ("$s", normalSide.ToDb()),
                ("$now", _db.Now()),
                ("$id", id));
            Account after = before with { Code = code, Name = name, GroupId = groupId, NormalSide = normalSide };
            _audit.Write(tx, "accounts", id, "update", before, after);
            return after;
        });
    }

    public Account SetActive(long id, bool active)
    {
        Account before = GetAccount(id);
        if (before.IsSystem && !active)
        {
            throw new MasterDataException($"{before.Name} is a system account and cannot be deactivated.");
        }

        return _db.InTransaction(tx =>
        {
            _db.Execute("UPDATE accounts SET is_active = $a, updated_at = $now WHERE id = $id", tx, ("$a", active ? 1 : 0), ("$now", _db.Now()), ("$id", id));
            Account after = before with { IsActive = active };
            _audit.Write(tx, "accounts", id, active ? "activate" : "deactivate", before, after);
            return after;
        });
    }

    /// <summary>How many voucher lines (any status) and opening balances use this account.</summary>
    public int UsageCount(long id) =>
        Convert.ToInt32(
            _db.Scalar(
                "SELECT (SELECT COUNT(*) FROM voucher_lines WHERE account_id = $id) + (SELECT COUNT(*) FROM opening_balances WHERE account_id = $id)",
                null,
                ("$id", id)),
            System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Deletes an unused account. Throws <see cref="AccountInUseException"/> if it has history.</summary>
    public void DeleteAccount(long id)
    {
        Account account = GetAccount(id);
        if (account.IsSystem)
        {
            throw new MasterDataException($"{account.Name} is a system account and cannot be deleted.");
        }

        int used = UsageCount(id);
        if (used > 0)
        {
            throw new AccountInUseException(account, used);
        }

        _db.InTransaction(tx =>
        {
            _db.Execute("DELETE FROM budgets WHERE account_id = $id", tx, ("$id", id));
            _db.Execute("DELETE FROM accounts WHERE id = $id", tx, ("$id", id));
            _audit.Write(tx, "accounts", id, "delete", account, null);
        });
    }

    // ---- Bulk add (GL template) ---------------------------------------------

    internal T InTransaction<T>(Func<SqliteTransaction, T> work) => _db.InTransaction(work);

    /// <summary>Creates a sub-group inside an existing group, inside a caller's transaction.</summary>
    internal AccountGroup CreateGroup(SqliteTransaction tx, string name, long parentId)
    {
        name = RequireName(name);
        GroupNature nature = _db.Query("SELECT id, name, parent_id, nature, sort_order FROM account_groups WHERE id = $id", ReadGroup, tx, ("$id", parentId))
            .SingleOrDefault()?.Nature ?? throw new MasterDataException($"Group {parentId} does not exist.");
        string now = _db.Now();
        long id = _db.Insert(
            "INSERT INTO account_groups (name, parent_id, nature, sort_order, created_at, updated_at) VALUES ($n, $p, $na, 0, $now, $now)",
            tx,
            ("$n", name),
            ("$p", parentId),
            ("$na", nature.ToDb()),
            ("$now", now));
        var group = new AccountGroup(id, name, parentId, nature, 0);
        _audit.Write(tx, "account_groups", id, "create", null, group);
        return group;
    }

    /// <summary>Creates an account inside a caller's transaction. Its normal side comes from the group's nature.</summary>
    internal Account CreateAccount(SqliteTransaction tx, string code, string name, long groupId)
    {
        code = RequireCode(code);
        name = RequireName(name);
        GroupNature nature = _db.Query("SELECT id, name, parent_id, nature, sort_order FROM account_groups WHERE id = $id", ReadGroup, tx, ("$id", groupId))
            .SingleOrDefault()?.Nature ?? throw new MasterDataException($"Group {groupId} does not exist.");
        if (FindAccountByCode(code, tx) is not null)
        {
            throw new MasterDataException($"Account code {code} is already used.");
        }

        return InsertAccount(tx, code, name, groupId, nature.NormalSide(), isSystem: false);
    }

    // ---- Default chart ------------------------------------------------------

    /// <summary>
    /// Fills an empty database with a starter chart for an Indian household.
    /// Codes: 1xxx assets, 2xxx liabilities, 3xxx capital, 4xxx income, 5xxx expenses.
    /// </summary>
    public void SeedDefaults()
    {
        if (Convert.ToInt64(_db.Scalar("SELECT COUNT(*) FROM account_groups"), System.Globalization.CultureInfo.InvariantCulture) > 0)
        {
            return;
        }

        _db.InTransaction(tx =>
        {
            int order = 0;
            long Group(string name, GroupNature nature, long? parent = null)
            {
                string now = _db.Now();
                long id = _db.Insert(
                    "INSERT INTO account_groups (name, parent_id, nature, sort_order, created_at, updated_at) VALUES ($n, $p, $na, $s, $now, $now)",
                    tx,
                    ("$n", name),
                    ("$p", parent),
                    ("$na", nature.ToDb()),
                    ("$s", order++),
                    ("$now", now));
                return id;
            }

            void Acc(string code, string name, long group, GroupNature nature, bool system = false) =>
                InsertAccount(tx, code, name, group, nature.NormalSide(), system, audit: false);

            long assets = Group("Assets", GroupNature.Asset);
            long cashBank = Group("Cash and bank", GroupNature.Asset, assets);
            long investments = Group("Investments", GroupNature.Asset, assets);
            long receivables = Group("Loans given and advances", GroupNature.Asset, assets);
            Acc("1001", "Cash in hand", cashBank, GroupNature.Asset);
            Acc("1101", "Savings bank account", cashBank, GroupNature.Asset);
            Acc("1201", "Fixed deposits", investments, GroupNature.Asset);
            Acc("1202", "Mutual funds", investments, GroupNature.Asset);
            Acc("1203", "PPF", investments, GroupNature.Asset);
            Acc("1301", "Loans given", receivables, GroupNature.Asset);

            long liabilities = Group("Liabilities", GroupNature.Liability);
            long loans = Group("Loans taken", GroupNature.Liability, liabilities);
            long cards = Group("Credit cards", GroupNature.Liability, liabilities);
            _settings.Set(Settings.CashBankGroupKey, cashBank.ToString(System.Globalization.CultureInfo.InvariantCulture), tx);
            _settings.Set(Settings.CardGroupKey, cards.ToString(System.Globalization.CultureInfo.InvariantCulture), tx);
            Acc("2001", "Home loan", loans, GroupNature.Liability);
            Acc("2101", "Credit card", cards, GroupNature.Liability);

            long equity = Group("Capital", GroupNature.Equity);
            Acc(CapitalCode, "Capital", equity, GroupNature.Equity, system: true);

            long income = Group("Income", GroupNature.Income);
            long salary = Group("Salary and pension", GroupNature.Income, income);
            long otherIncome = Group("Other income", GroupNature.Income, income);
            Acc("4001", "Salary", salary, GroupNature.Income);
            Acc("4002", "Pension", salary, GroupNature.Income);
            Acc("4101", "Interest received", otherIncome, GroupNature.Income);
            Acc("4102", "Dividends", otherIncome, GroupNature.Income);
            Acc("4199", "Other income", otherIncome, GroupNature.Income);

            long expenses = Group("Expenses", GroupNature.Expense);
            long household = Group("Household", GroupNature.Expense, expenses);
            long utilities = Group("Utilities", GroupNature.Expense, expenses);
            long transport = Group("Transport", GroupNature.Expense, expenses);
            long health = Group("Health", GroupNature.Expense, expenses);
            long finance = Group("Finance costs", GroupNature.Expense, expenses);
            long otherExp = Group("Other expenses", GroupNature.Expense, expenses);
            Acc("5101", "Household expenses", household, GroupNature.Expense);
            Acc("5102", "Groceries", household, GroupNature.Expense);
            Acc("5201", "Electricity", utilities, GroupNature.Expense);
            Acc("5202", "Water", utilities, GroupNature.Expense);
            Acc("5203", "Phone and internet", utilities, GroupNature.Expense);
            Acc("5301", "Fuel", transport, GroupNature.Expense);
            Acc("5401", "Medical", health, GroupNature.Expense);
            Acc("5402", "Insurance premium", health, GroupNature.Expense);
            Acc("5501", "Loan interest", finance, GroupNature.Expense);
            Acc("5502", "Bank charges", finance, GroupNature.Expense);
            Acc("5901", "Miscellaneous", otherExp, GroupNature.Expense);
        });
    }

    private Account InsertAccount(SqliteTransaction tx, string code, string name, long groupId, Side side, bool isSystem, bool audit = true)
    {
        string now = _db.Now();
        long id = _db.Insert(
            "INSERT INTO accounts (code, name, group_id, nature, is_active, is_system, created_at, updated_at) VALUES ($c, $n, $g, $s, 1, $sys, $now, $now)",
            tx,
            ("$c", code),
            ("$n", name),
            ("$g", groupId),
            ("$s", side.ToDb()),
            ("$sys", isSystem ? 1 : 0),
            ("$now", now));
        var account = new Account(id, code, name, groupId, side, true, isSystem);
        if (audit)
        {
            _audit.Write(tx, "accounts", id, "create", null, account);
        }

        return account;
    }

    private static string RequireName(string name)
    {
        name = name?.Trim() ?? string.Empty;
        return name.Length == 0 ? throw new MasterDataException("Enter a name.") : name;
    }

    private static string RequireCode(string code)
    {
        code = code?.Trim() ?? string.Empty;
        return code.Length == 0 ? throw new MasterDataException("Enter an account code.") : code;
    }

    private static AccountGroup ReadGroup(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetInt64(2), EnumText.Parse<GroupNature>(r.GetString(3)), r.GetInt32(4));

    private static Account ReadAccount(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), EnumText.Parse<Side>(r.GetString(4)), r.GetInt64(5) == 1, r.GetInt64(6) == 1);
}
