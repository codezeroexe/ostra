using Microsoft.Data.Sqlite;
using Ostra.Core.Data;
using Ostra.Core.Domain;
using Ostra.Core.Services;
using static Ostra.Core.Tests.TestBooks;

namespace Ostra.Core.Tests;

/// <summary>1.0.1: entries in past years, deleting any category, and a GL template to add many accounts at once.</summary>
public class PastYearTests
{
    private static VoucherDraft Payment(Books b, DateOnly date) =>
        VoucherDraft.New(VoucherType.PMT, date, "Old bill", DraftLine.Dr(b.Id("5201"), Rs(1200)), DraftLine.Cr(b.Id("1001"), Rs(1200)));

    [Fact]
    public void Entries_can_be_made_in_any_earlier_fiscal_year()
    {
        using Books books = Create();

        // Today is in FY 2026-27. Two and four years back used to be refused as "more than a year away".
        foreach (DateOnly date in new[] { new DateOnly(2024, 6, 15), new DateOnly(2022, 4, 1), new DateOnly(2019, 3, 31) })
        {
            VoucherDraft draft = Payment(books, date);
            Assert.Empty(books.Vouchers.Validate(draft));
            Assert.Contains(books.Warnings.For(draft, Nov26), w => w.Contains(FiscalYear.For(date).Label, StringComparison.Ordinal));
            Voucher v = books.Vouchers.Post(draft);
            Assert.Equal(FiscalYear.For(date), books.Years.Get(v.FiscalYearId).Year);
            Assert.Equal(Rs(1200), books.Ledger.Balance(books.Id("5201"), v.FiscalYearId).Closing);
        }

        // Nothing leaked into the current year.
        FiscalYearRecord? now = books.Years.Find(FiscalYear.For(Nov26));
        Assert.True(now is null || books.Ledger.Balance(books.Id("5201"), now.Id).Closing == Money.Zero);
    }

    [Fact]
    public void Far_future_dates_are_still_refused()
    {
        using Books books = Create();
        Assert.Contains(books.Vouchers.Validate(Payment(books, new DateOnly(2029, 11, 25))), e => e.Field == "Date" && e.Message.Contains("Check the year", StringComparison.Ordinal));
        Assert.Empty(books.Vouchers.Validate(Payment(books, new DateOnly(2027, 6, 1))));
    }

    [Fact]
    public void A_mid_year_start_date_only_blocks_its_own_year()
    {
        using Books books = Create();
        books.Openings.SetBooksBegin(new DateOnly(2026, 11, 1));

        // Before the start date in the same year: covered by the starting balances, still refused.
        Assert.Contains(books.Vouchers.Validate(Payment(books, new DateOnly(2026, 10, 31))), e => e.Field == "Date");

        // Earlier years are separate books and can be entered.
        books.Vouchers.Post(Payment(books, new DateOnly(2025, 12, 1)));

        // And they do not stop the start date from being moved within its own year.
        books.Openings.SetBooksBegin(new DateOnly(2026, 10, 1));
        Assert.Equal(new DateOnly(2026, 10, 1), books.Settings.BooksBegin);
    }
}

public class DeleteCategoryTests
{
    private static AccountGroup G(Books b, string name) => b.Accounts.ListGroups().Single(g => g.Name == name);

    [Fact]
    public void A_sub_category_with_entries_can_be_deleted_and_its_accounts_move_up()
    {
        using Books books = Create();
        AccountGroup pets = books.Accounts.CreateGroup("Pets", GroupNature.Expense, G(books, "Household").Id);
        Account food = books.Accounts.CreateAccount("5110", "Pet food", pets.Id);
        Voucher v = books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "Kibble", DraftLine.Dr(food.Id, Rs(900)), DraftLine.Cr(books.Id("1001"), Rs(900))));
        Money before = books.Ledger.Balance(food.Id, v.FiscalYearId).Closing;

        GroupDeletePlan plan = books.Accounts.DeleteGroup(pets.Id);

        Assert.Equal(1, plan.AccountsMoved);
        Assert.Equal("Household", plan.AccountsTarget!.Name);
        Assert.DoesNotContain(books.Accounts.ListGroups(), g => g.Name == "Pets");
        Assert.Equal(G(books, "Household").Id, books.Accounts.GetAccount(food.Id).GroupId);
        Assert.Equal(before, books.Ledger.Balance(food.Id, v.FiscalYearId).Closing);
        Assert.Equal(VoucherStatus.Posted, books.Vouchers.Get(v.Id).Status);
        Assert.Contains(books.Audit.List("account_groups"), e => e.Action == "delete" && e.EntityId == pets.Id);
        Assert.Equal(GroupNature.Expense, books.Accounts.NatureOf(books.Accounts.GetAccount(food.Id)));
    }

    [Fact]
    public void A_built_in_category_can_be_deleted()
    {
        using Books books = Create();
        AccountGroup investments = G(books, "Investments");
        int accounts = books.Accounts.ListAccounts().Count;

        GroupDeletePlan plan = books.Accounts.DeleteGroup(investments.Id);

        Assert.Equal(3, plan.AccountsMoved);
        Assert.Equal("Assets", plan.AccountsTarget!.Name);
        Assert.Equal(G(books, "Assets").Id, books.Accounts.FindAccountByCode("1203")!.GroupId);
        Assert.Equal(accounts, books.Accounts.ListAccounts().Count);
    }

    [Fact]
    public void Deleting_a_top_level_category_lifts_its_sub_categories()
    {
        using Books books = Create();
        AccountGroup income = G(books, "Income");
        books.Accounts.CreateAccount("4900", "Gifts received", income.Id);

        GroupDeletePlan plan = books.Accounts.DeleteGroup(income.Id);

        Assert.Equal(2, plan.GroupsMoved);
        Assert.Null(plan.NewParent);
        Assert.Null(G(books, "Salary and pension").ParentId);
        Assert.Null(G(books, "Other income").ParentId);

        // Its own account went to its first sub-category, which keeps its kind.
        Assert.Equal(G(books, "Salary and pension").Id, books.Accounts.FindAccountByCode("4900")!.GroupId);
        Assert.Equal(GroupNature.Income, G(books, "Salary and pension").Nature);
    }

    [Fact]
    public void Budgets_on_a_deleted_category_are_removed()
    {
        using Books books = Create();
        AccountGroup transport = G(books, "Transport");
        FiscalYear fy = FiscalYear.For(Nov26);
        books.Budgets.Set(fy, null, transport.Id, null, Rs(5000));

        GroupDeletePlan plan = books.Accounts.DeleteGroup(transport.Id);

        Assert.Equal(1, plan.BudgetsRemoved);
        Assert.DoesNotContain(books.Budgets.List(fy), b => b.GroupId == transport.Id);
    }

    [Fact]
    public void Cash_and_bank_can_be_deleted_and_payments_still_find_the_money_accounts()
    {
        using Books books = Create();
        AccountGroup cashBank = G(books, "Cash and bank");
        GroupDeletePlan plan = books.Accounts.PlanGroupDelete(cashBank.Id);
        Assert.True(plan.CanDelete);
        Assert.Contains("every account in Assets", plan.Warning!, StringComparison.Ordinal);

        books.Accounts.DeleteGroup(cashBank.Id);

        Assert.DoesNotContain(books.Accounts.ListGroups(), g => g.Name == "Cash and bank");
        Assert.Equal(G(books, "Assets").Id, books.Settings.CashBankGroupId);
        Account cash = books.Accounts.FindAccountByCode("1001")!;
        Assert.True(books.Accounts.IsCashOrBank(cash));
        Assert.False(books.Accounts.IsCashOrBank(books.Accounts.FindAccountByCode("5102")!));

        // A payment from cash still posts and still counts as money out.
        Voucher v = books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "Veg", DraftLine.Dr(books.Id("5102"), Rs(450)), DraftLine.Cr(cash.Id, Rs(450), PaymentMode.Cash)));
        AccountBalance balance = books.Ledger.Balance(cash.Id, v.FiscalYearId);
        Assert.Equal(Rs(450), balance.Closing);
        Assert.Equal(Side.Cr, balance.ClosingSide);
    }

    [Fact]
    public void Credit_cards_can_be_deleted_and_card_accounts_keep_working()
    {
        using Books books = Create();
        books.Accounts.DeleteGroup(G(books, "Credit cards").Id);
        Assert.Equal(G(books, "Liabilities").Id, books.Settings.CardGroupId);
        Assert.True(books.Accounts.IsCard(books.Accounts.FindAccountByCode("2101")!));
    }

    [Fact]
    public void If_the_role_group_is_gone_every_account_of_its_kind_counts()
    {
        using Books books = Create();
        books.Settings.Set(Settings.CashBankGroupKey, "99999");
        Assert.True(books.Accounts.IsCashOrBank(books.Accounts.FindAccountByCode("1201")!));
        Assert.False(books.Accounts.IsCashOrBank(books.Accounts.FindAccountByCode("2001")!));
    }

    [Fact]
    public void Capital_can_be_deleted_once_its_account_has_somewhere_to_go()
    {
        using Books books = Create();
        AccountGroup capital = G(books, "Capital");
        GroupDeletePlan refused = books.Accounts.PlanGroupDelete(capital.Id);
        Assert.False(refused.CanDelete);
        Assert.Contains("Add another category of kind capital first", refused.Reason!, StringComparison.Ordinal);
        Assert.Throws<MasterDataException>(() => books.Accounts.DeleteGroup(capital.Id));

        AccountGroup owners = books.Accounts.CreateGroup("Owner's funds", GroupNature.Equity);
        books.Accounts.DeleteGroup(capital.Id);
        Assert.Equal(owners.Id, books.Accounts.Capital.GroupId);
        Assert.Equal(GroupNature.Equity, books.Accounts.NatureOf(books.Accounts.Capital));
    }

    [Fact]
    public void A_category_inside_Cash_and_bank_can_go_and_its_accounts_stay_money_accounts()
    {
        using Books books = Create();
        AccountGroup wallets = books.Accounts.CreateGroup("Wallets", GroupNature.Asset, G(books, "Cash and bank").Id);
        books.Accounts.CreateAccount("1150", "Paytm", wallets.Id);
        books.Accounts.DeleteGroup(wallets.Id);
        Assert.True(books.Accounts.IsCashOrBank(books.Accounts.FindAccountByCode("1150")!));
    }

    [Fact]
    public void An_unused_account_with_a_budget_can_be_deleted()
    {
        using Books books = Create();
        books.Budgets.Set(FiscalYear.For(Nov26), books.Id("5301"), null, null, Rs(3000));
        books.Accounts.DeleteAccount(books.Id("5301"));
        Assert.Null(books.Accounts.FindAccountByCode("5301"));
    }
}

/// <summary>1.0.1 installs over 1.0.0 and must open the same books with nothing lost.</summary>
public class UpgradeFromReleasedVersionTests
{
    /// <summary>The schema version Ostra 1.0.0 (released 3 Dec 2026) writes: its five migrations.</summary>
    private const int ReleasedSchemaVersion = 5;

    [Fact]
    public void Books_made_by_1_0_0_open_in_this_version_with_every_row_intact()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ostra-upgrade-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "ostra.db");
        var clock = new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc));

        // 1. A file with exactly the 1.0.0 schema, built from its five migrations as 1.0.0 did.
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = string.Concat(Schema.Migrations.Take(ReleasedSchemaVersion)) + $"PRAGMA user_version = {ReleasedSchemaVersion};";
            command.ExecuteNonQuery();
        }

        // 2. A year of the kind of work a user has already put in: categories, accounts, starting balances, entries, a deleted entry, a budget.
        long voidedId;
        using (Books books = Books.Open(path, clock))
        {
            Assert.Equal(ReleasedSchemaVersion, books.Database.SchemaVersion);
            FiscalYear fy = FiscalYear.For(Nov26);
            AccountGroup pets = books.Accounts.CreateGroup("Pets", GroupNature.Expense, books.Accounts.ListGroups().Single(g => g.Name == "Household").Id);
            Account food = books.Accounts.CreateAccount("5110", "Pet food", pets.Id);
            books.Openings.Set(books.Id("1101"), fy, Rs(250000), Side.Dr);
            books.Openings.Post(fy);
            books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 5, 3), "Kibble", DraftLine.Dr(food.Id, Rs(900)), DraftLine.Cr(books.Id("1101"), Rs(900))));
            books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 6, 1), "Pension", DraftLine.Dr(books.Id("1101"), Rs(40000)), DraftLine.Cr(books.Id("4002"), Rs(40000))));
            voidedId = books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 6, 2), "Typo", DraftLine.Dr(books.Id("5201"), Rs(1)), DraftLine.Cr(books.Id("1101"), Rs(1)))).Id;
            books.Vouchers.Void(voidedId, "Duplicate");
            books.Budgets.Set(fy, null, pets.Id, null, Rs(2000));
        }

        SqliteConnection.ClearAllPools();
        Dictionary<string, string> before = Fingerprint(path);

        // 3. Open with this version, as the installed update will on first start.
        using (Books books = Books.Open(path, clock))
        {
            Assert.Equal(Schema.Migrations.Length, books.Database.SchemaVersion);
            FiscalYearRecord fy = books.Years.Find(FiscalYear.For(Nov26))!;
            Assert.Equal(Rs(250000 - 900 + 40000), books.Ledger.Balance(books.Id("1101"), fy.Id).Closing);
            Assert.Equal(Rs(900), books.Ledger.Balance(books.Id("5110"), fy.Id).Closing);
            Assert.Equal(VoucherStatus.Void, books.Vouchers.Get(voidedId).Status);
            Assert.Contains(books.Accounts.ListGroups(), g => g.Name == "Pets");
        }

        SqliteConnection.ClearAllPools();

        // 4. Every table the user's work lives in is row-for-row the same after the upgrade.
        Dictionary<string, string> after = Fingerprint(path);
        foreach ((string table, string rows) in before)
        {
            Assert.True(after.ContainsKey(table), $"{table} is missing after the upgrade.");
            Assert.True(rows == after[table], $"{table} changed when the books were opened by this version.");
        }

        // This hotfix adds no migration, so the file stays at the 1.0.0 version and 1.0.0 can still open it.
        Assert.Equal(ReleasedSchemaVersion, Schema.Migrations.Length);
    }

    /// <summary>Each user table's rows, in id order, as one string. The audit log is left out: opening the books may add to it.</summary>
    private static Dictionary<string, string> Fingerprint(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        connection.Open();
        var tables = new List<string>();
        using (SqliteCommand list = connection.CreateCommand())
        {
            list.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND name <> 'audit_log' ORDER BY name";
            using SqliteDataReader r = list.ExecuteReader();
            while (r.Read())
            {
                tables.Add(r.GetString(0));
            }
        }

        foreach (string table in tables)
        {
            using SqliteCommand select = connection.CreateCommand();
            select.CommandText = $"SELECT * FROM \"{table}\" ORDER BY rowid";
            using SqliteDataReader r = select.ExecuteReader();
            var sb = new System.Text.StringBuilder();
            while (r.Read())
            {
                for (int i = 0; i < r.FieldCount; i++)
                {
                    sb.Append(r.IsDBNull(i) ? "∅" : Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).Append('|');
                }

                sb.Append('\n');
            }

            result[table] = sb.ToString();
        }

        return result;
    }
}

public class GlTemplateTests
{
    private static MemoryStream Sheet(params string[][] rows)
    {
        using var book = new ClosedXML.Excel.XLWorkbook();
        var sheet = book.AddWorksheet("GL accounts");
        string[] headers = { "Code", "Account name", "Category", "Inside category" };
        for (int c = 0; c < headers.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = headers[c];
        }

        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < rows[r].Length; c++)
            {
                sheet.Cell(r + 2, c + 1).Value = rows[r][c];
            }
        }

        var stream = new MemoryStream();
        book.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void The_template_lists_common_accounts_and_reads_back_whole()
    {
        using Books books = Create();
        string path = Path.Combine(Path.GetTempPath(), "ostra-gl-" + Guid.NewGuid().ToString("N") + ".xlsx");
        books.AccountImport.WriteTemplate(path);
        int before = books.Accounts.ListAccounts().Count;

        AccountImportPreview preview;
        using (var file = File.OpenRead(path))
        {
            preview = books.AccountImport.Preview(file);
        }

        Assert.Equal(AccountImport.Suggestions.Count, preview.Ready);
        Assert.Equal(0, preview.Errors);
        Assert.Equal(AccountImport.Suggestions.Count, books.AccountImport.Post(preview));
        Assert.Equal(before + AccountImport.Suggestions.Count, books.Accounts.ListAccounts().Count);

        Account rent = books.Accounts.FindAccountByCode("5601")!;
        AccountGroup housing = books.Accounts.GetGroup(rent.GroupId);
        Assert.Equal("Housing", housing.Name);
        Assert.Equal(GroupNature.Expense, housing.Nature);
        Assert.Equal(Side.Dr, rent.NormalSide);
        Assert.Equal(Side.Cr, books.Accounts.FindAccountByCode("2002")!.NormalSide);

        // The same sheet again adds nothing, and a fresh template leaves out what is now in the books.
        using (var file = File.OpenRead(path))
        {
            AccountImportPreview again = books.AccountImport.Preview(file);
            Assert.Equal(0, again.Ready);
            Assert.Equal(AccountImport.Suggestions.Count, again.Skipped);
        }

        books.AccountImport.WriteTemplate(path);
        using (var file = File.OpenRead(path))
        {
            Assert.Empty(books.AccountImport.Preview(file).Rows);
        }

        File.Delete(path);
    }

    [Fact]
    public void Rows_are_checked_before_anything_is_added()
    {
        using Books books = Create();
        using MemoryStream sheet = Sheet(
            new[] { "", "Pet food", "Household", "" },
            new[] { "5102", "Something else", "Household", "" },
            new[] { "5102", "Groceries", "Household", "" },
            new[] { "", "Gym", "Fitness", "" },
            new[] { "", "Yoga", "Fitness", "Expenses" },
            new[] { "", "Swimming", "Fitness", "" },
            new[] { "6100", "Mystery", "Nowhere", "Also nowhere" },
            new[] { "", "", "Household", "" });

        AccountImportPreview preview = books.AccountImport.Preview(sheet);

        Assert.True(preview.Rows[0].IsReady);
        Assert.Equal("5103", preview.Rows[0].Code);
        Assert.Contains("already used by Groceries", preview.Rows[1].Result, StringComparison.Ordinal);
        Assert.True(preview.Rows[2].IsSkipped);
        Assert.False(preview.Rows[3].IsReady);
        Assert.True(preview.Rows[4].IsReady);
        Assert.True(preview.Rows[5].IsReady);
        Assert.False(preview.Rows[6].IsReady);
        Assert.False(preview.Rows[7].IsReady);
        Assert.Equal(3, preview.Ready);
        Assert.Equal(4, preview.Errors);

        int before = books.Accounts.ListAccounts().Count;
        Assert.Equal(3, books.AccountImport.Post(preview));
        Assert.Equal(before + 3, books.Accounts.ListAccounts().Count);
        AccountGroup fitness = books.Accounts.ListGroups().Single(g => g.Name == "Fitness");
        Assert.Equal(GroupNature.Expense, fitness.Nature);
        Assert.Equal(2, books.Accounts.ListAccounts().Count(a => a.GroupId == fitness.Id));
    }

    [Fact]
    public void A_sheet_without_the_headings_says_to_use_the_template()
    {
        using Books books = Create();
        using var book = new ClosedXML.Excel.XLWorkbook();
        book.AddWorksheet("Sheet1").Cell(1, 1).Value = "Name";
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        stream.Position = 0;
        var ex = Assert.Throws<MasterDataException>(() => books.AccountImport.Preview(stream));
        Assert.Contains("GL template", ex.Message, StringComparison.Ordinal);
    }
}
