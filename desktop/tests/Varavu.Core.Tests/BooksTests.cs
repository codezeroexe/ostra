using Microsoft.Data.Sqlite;
using Varavu.Core.Domain;
using Varavu.Core.Services;
using static Varavu.Core.Tests.TestBooks;

namespace Varavu.Core.Tests;

public class ChartOfAccountsTests
{
    [Fact]
    public void Seeds_a_household_chart_once()
    {
        using Books books = Create();
        int count = books.Accounts.ListAccounts().Count;
        Assert.True(count > 20);
        books.Accounts.SeedDefaults();
        Assert.Equal(count, books.Accounts.ListAccounts().Count);
        Assert.True(books.Accounts.Capital.IsSystem);
    }

    [Fact]
    public void Creates_account_with_normal_side_from_group()
    {
        using Books books = Create();
        AccountGroup household = books.Accounts.ListGroups().Single(g => g.Name == "Household");
        Account a = books.Accounts.CreateAccount("5103", "Milk", household.Id);
        Assert.Equal(Side.Dr, a.NormalSide);
        Assert.Throws<MasterDataException>(() => books.Accounts.CreateAccount("5103", "Again", household.Id));
    }

    [Fact]
    public void Sub_group_takes_parent_nature()
    {
        using Books books = Create();
        AccountGroup expenses = books.Accounts.ListGroups().Single(g => g.Name == "Expenses");
        AccountGroup g = books.Accounts.CreateGroup("Education", GroupNature.Asset, expenses.Id);
        Assert.Equal(GroupNature.Expense, g.Nature);
    }

    [Fact]
    public void Account_in_use_cannot_be_deleted_but_can_be_deactivated()
    {
        using Books books = Create();
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "Veg", DraftLine.Dr(books.Id("5102"), Rs(450)), DraftLine.Cr(books.Id("1001"), Rs(450))));

        var ex = Assert.Throws<AccountInUseException>(() => books.Accounts.DeleteAccount(books.Id("5102")));
        Assert.Equal(1, ex.LineCount);

        Account off = books.Accounts.SetActive(books.Id("5102"), false);
        Assert.False(off.IsActive);
        Assert.DoesNotContain(books.Accounts.ListAccounts(includeInactive: false), a => a.Code == "5102");
    }

    [Fact]
    public void Unused_account_can_be_deleted()
    {
        using Books books = Create();
        books.Accounts.DeleteAccount(books.Id("5901"));
        Assert.Null(books.Accounts.FindAccountByCode("5901"));
        Assert.Contains(books.Audit.List("accounts"), e => e.Action == "delete");
    }

    [Fact]
    public void Rename_keeps_history_attached()
    {
        using Books books = Create();
        long id = books.Id("5102");
        Voucher v = books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "Veg", DraftLine.Dr(id, Rs(450)), DraftLine.Cr(books.Id("1001"), Rs(450))));
        Account a = books.Accounts.GetAccount(id);
        books.Accounts.UpdateAccount(id, a.Code, "Vegetables and groceries", a.GroupId, a.NormalSide);
        Assert.Equal(id, books.Vouchers.Get(v.Id).Lines[0].AccountId);
        Assert.Equal("Vegetables and groceries", books.Accounts.GetAccount(id).Name);
    }

    [Fact]
    public void Capital_cannot_be_deleted_or_deactivated()
    {
        using Books books = Create();
        long cap = books.Accounts.Capital.Id;
        Assert.Throws<MasterDataException>(() => books.Accounts.DeleteAccount(cap));
        Assert.Throws<MasterDataException>(() => books.Accounts.SetActive(cap, false));
    }
}

public class VoucherTests
{
    private static VoucherDraft Groceries(Books b, decimal amount = 450, DateOnly? date = null) =>
        VoucherDraft.New(VoucherType.PMT, date ?? Nov26, "Vegetables", DraftLine.Dr(b.Id("5102"), Rs(amount)), DraftLine.Cr(b.Id("1001"), Rs(amount), PaymentMode.Cash));

    [Fact]
    public void Posting_assigns_serial_numbers_per_type_and_year()
    {
        using Books books = Create();
        Assert.Equal("PMT/2026-27/00001", books.Vouchers.Post(Groceries(books)).Number);
        Assert.Equal("PMT/2026-27/00002", books.Vouchers.Post(Groceries(books)).Number);
        Voucher rct = books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, Nov26, "Salary", DraftLine.Dr(books.Id("1101"), Rs(50000)), DraftLine.Cr(books.Id("4001"), Rs(50000))));
        Assert.Equal("RCT/2026-27/00001", rct.Number);
        Assert.Equal("PMT/2027-28/00001", books.Vouchers.Post(Groceries(books, date: new DateOnly(2027, 4, 2))).Number);
    }

    [Fact]
    public void Split_voucher_posts_and_updates_balances()
    {
        using Books books = Create();
        Voucher v = books.Vouchers.Post(VoucherDraft.New(
            VoucherType.PMT,
            Nov26,
            "Market and bills",
            DraftLine.Dr(books.Id("5102"), Rs(450)),
            DraftLine.Dr(books.Id("5201"), Rs(1200)),
            DraftLine.Dr(books.Id("5301"), Rs(350.50m)),
            DraftLine.Cr(books.Id("1001"), Rs(450)),
            DraftLine.Cr(books.Id("1101"), Rs(1550.50m), PaymentMode.Upi)));

        Assert.Equal(5, v.Lines.Count);
        long fy = v.FiscalYearId;
        Assert.Equal(Rs(450), books.Ledger.Balance(books.Id("5102"), fy).Closing);
        AccountBalance bank = books.Ledger.Balance(books.Id("1101"), fy);
        Assert.Equal(Side.Cr, bank.ClosingSide);
        Assert.Equal(Rs(1550.50m), bank.Closing);
        Assert.Equal(Money.Zero, books.Ledger.Balances(fy).Aggregate(Money.Zero, (s, b) => s + b.Net));
    }

    [Fact]
    public void Unbalanced_voucher_is_blocked_with_a_clear_message()
    {
        using Books books = Create();
        var draft = VoucherDraft.New(VoucherType.PMT, Nov26, "x", DraftLine.Dr(books.Id("5102"), Rs(450)), DraftLine.Cr(books.Id("1001"), Rs(400)));
        var ex = Assert.Throws<VoucherValidationException>(() => books.Vouchers.Post(draft));
        Assert.Contains("do not match", ex.Message, StringComparison.Ordinal);
        Assert.Empty(books.Vouchers.List(new VoucherFilter(IncludeVoid: true)));
        Assert.Null(books.Database.Scalar("SELECT last_serial FROM voucher_counters"));
    }

    [Fact]
    public void Posting_the_same_draft_twice_creates_one_voucher()
    {
        using Books books = Create();
        VoucherDraft draft = Groceries(books);
        Voucher a = books.Vouchers.Post(draft);
        Voucher b = books.Vouchers.Post(draft);
        Assert.Equal(a.Id, b.Id);
        Assert.Single(books.Vouchers.List(new VoucherFilter()));
    }

    [Fact]
    public void Opening_and_closing_types_cannot_be_entered_by_hand()
    {
        using Books books = Create();
        VoucherDraft draft = Groceries(books) with { Type = VoucherType.OPN };
        Assert.Contains(books.Vouchers.Validate(draft), e => e.Field == "Type");
    }

    [Fact]
    public void Void_keeps_number_and_removes_from_balances()
    {
        using Books books = Create();
        Voucher v = books.Vouchers.Post(Groceries(books));
        Voucher voided = books.Vouchers.Void(v.Id, "Entered twice");
        Assert.Equal(VoucherStatus.Void, voided.Status);
        Assert.Equal(v.Number, voided.Number);
        Assert.Equal(Money.Zero, books.Ledger.Balance(books.Id("5102"), v.FiscalYearId).Closing);
        Assert.Empty(books.Vouchers.List(new VoucherFilter()));
        Assert.Single(books.Vouchers.List(new VoucherFilter(IncludeVoid: true)));
        Assert.Equal("PMT/2026-27/00002", books.Vouchers.Post(Groceries(books)).Number);
        Assert.Throws<MasterDataException>(() => books.Vouchers.Void(v.Id, "again"));
        Assert.Throws<MasterDataException>(() => books.Vouchers.Void(books.Vouchers.Post(Groceries(books)).Id, " "));
    }

    [Fact]
    public void Amend_voids_original_and_posts_replacement()
    {
        using Books books = Create();
        Voucher v = books.Vouchers.Post(Groceries(books));
        VoucherDraft corrected = books.Vouchers.ToDraft(v.Id) with
        {
            Lines = new[] { DraftLine.Dr(books.Id("5102"), Rs(540)), DraftLine.Cr(books.Id("1001"), Rs(540)) },
        };
        Voucher replacement = books.Vouchers.Amend(v.Id, corrected, "Amount was 540");

        Voucher original = books.Vouchers.Get(v.Id);
        Assert.Equal(VoucherStatus.Void, original.Status);
        Assert.Equal(replacement.Id, original.ReplacedById);
        Assert.Equal("PMT/2026-27/00002", replacement.Number);
        Assert.Equal(Rs(540), books.Ledger.Balance(books.Id("5102"), v.FiscalYearId).Closing);
        Assert.Contains(books.Audit.List("vouchers", v.Id), e => e.Action == "amend");
    }

    [Fact]
    public void Failed_amend_leaves_original_posted()
    {
        using Books books = Create();
        Voucher v = books.Vouchers.Post(Groceries(books));
        var bad = VoucherDraft.New(VoucherType.PMT, Nov26, "x", DraftLine.Dr(books.Id("5102"), Rs(1)), DraftLine.Cr(books.Id("1001"), Rs(2)));
        Assert.Throws<VoucherValidationException>(() => books.Vouchers.Amend(v.Id, bad, "oops"));
        Assert.Equal(VoucherStatus.Posted, books.Vouchers.Get(v.Id).Status);
    }

    [Fact]
    public void Duplicate_gives_a_new_draft_and_a_new_number()
    {
        using Books books = Create();
        Voucher v = books.Vouchers.Post(Groceries(books));
        VoucherDraft copy = books.Vouchers.Duplicate(v.Id, new DateOnly(2026, 11, 27));
        Assert.NotEqual(v.Uuid, copy.Uuid);
        Voucher posted = books.Vouchers.Post(copy);
        Assert.Equal("PMT/2026-27/00002", posted.Number);
        Assert.Equal(v.Lines.Select(l => (l.AccountId, l.Debit, l.Credit)), posted.Lines.Select(l => (l.AccountId, l.Debit, l.Credit)));
    }

    [Fact]
    public void Find_by_number_and_filter()
    {
        using Books books = Create();
        Voucher v = books.Vouchers.Post(Groceries(books));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, Nov26, "Salary Nov", DraftLine.Dr(books.Id("1101"), Rs(1)), DraftLine.Cr(books.Id("4001"), Rs(1))));
        Assert.Equal(v.Id, books.Vouchers.FindByNumber("pmt/2026-27/00001")!.Id);
        Assert.Single(books.Vouchers.List(new VoucherFilter(Text: "salary")));
        Assert.Single(books.Vouchers.List(new VoucherFilter(AccountId: books.Id("5102"))));
        Assert.Single(books.Vouchers.List(new VoucherFilter(Type: VoucherType.RCT)));
    }

    [Fact]
    public void Closed_year_blocks_posting_and_voiding()
    {
        using Books books = Create();
        Voucher v = books.Vouchers.Post(Groceries(books));
        books.Database.Execute("UPDATE fiscal_years SET is_closed = 1");
        Assert.Throws<VoucherValidationException>(() => books.Vouchers.Post(Groceries(books)));
        Assert.Throws<FiscalYearClosedException>(() => books.Vouchers.Void(v.Id, "late"));
    }
}

public class DatabaseRuleTests
{
    [Fact]
    public void Trigger_blocks_posting_an_unbalanced_voucher_even_without_the_service()
    {
        using Books books = Create();
        books.Years.Ensure(new FiscalYear(2026));
        var db = books.Database;
        long id = db.Insert("INSERT INTO vouchers (uuid, fy_id, type, serial, number, date, status, created_at, updated_at) VALUES ('u', 1, 'JNL', 1, 'JNL/2026-27/00001', '2026-11-26', 'draft', 'now', 'now')");
        db.Execute($"INSERT INTO voucher_lines (voucher_id, line_no, account_id, debit, credit, created_at, updated_at) VALUES ({id}, 1, 1, 100, 0, 'n', 'n')");
        db.Execute($"INSERT INTO voucher_lines (voucher_id, line_no, account_id, debit, credit, created_at, updated_at) VALUES ({id}, 2, 2, 0, 90, 'n', 'n')");
        var ex = Assert.Throws<SqliteException>(() => db.Execute($"UPDATE vouchers SET status = 'posted' WHERE id = {id}"));
        Assert.Contains("not balanced", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Posted_voucher_lines_cannot_be_edited_or_deleted()
    {
        using Books books = Create();
        Voucher v = books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "x", DraftLine.Dr(books.Id("5102"), Rs(1)), DraftLine.Cr(books.Id("1001"), Rs(1))));
        Assert.Throws<SqliteException>(() => books.Database.Execute($"UPDATE voucher_lines SET debit = 999 WHERE voucher_id = {v.Id} AND line_no = 1"));
        Assert.Throws<SqliteException>(() => books.Database.Execute($"DELETE FROM voucher_lines WHERE voucher_id = {v.Id}"));
        Assert.Throws<SqliteException>(() => books.Database.Execute($"DELETE FROM vouchers WHERE id = {v.Id}"));
        Assert.Throws<SqliteException>(() => books.Database.Execute($"UPDATE vouchers SET narration = 'changed' WHERE id = {v.Id}"));
    }

    [Fact]
    public void Line_must_have_exactly_one_side()
    {
        using Books books = Create();
        books.Years.Ensure(new FiscalYear(2026));
        long id = books.Database.Insert("INSERT INTO vouchers (uuid, fy_id, type, serial, number, date, status, created_at, updated_at) VALUES ('u', 1, 'JNL', 1, 'n1', '2026-11-26', 'draft', 'n', 'n')");
        Assert.Throws<SqliteException>(() => books.Database.Execute($"INSERT INTO voucher_lines (voucher_id, line_no, account_id, debit, credit, created_at, updated_at) VALUES ({id}, 1, 1, 100, 100, 'n', 'n')"));
    }

    [Fact]
    public void Schema_survives_reopening_a_file()
    {
        string path = Path.Combine(Path.GetTempPath(), $"varavu-{Guid.NewGuid():N}.db");
        try
        {
            using (Books books = Books.Open(path))
            {
                books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "x", DraftLine.Dr(books.Id("5102"), Rs(1)), DraftLine.Cr(books.Id("1001"), Rs(1))));
            }

            using (Books again = Books.Open(path))
            {
                Assert.Equal(1, again.Database.SchemaVersion);
                Assert.Single(again.Vouchers.List(new VoucherFilter()));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (string f in new[] { path, path + "-wal", path + "-shm" })
            {
                File.Delete(f);
            }
        }
    }
}

public class OpeningBalanceTests
{
    private static readonly FiscalYear Fy = new(2026);

    [Fact]
    public void Opening_balances_post_one_OPN_voucher_balanced_to_capital()
    {
        using Books books = Create();
        books.Openings.Set(books.Id("1001"), Fy, Rs(5000), Side.Dr);
        books.Openings.Set(books.Id("1101"), Fy, Rs(200000), Side.Dr);
        OpeningSummary s = books.Openings.Set(books.Id("2001"), Fy, Rs(150000), Side.Cr);

        Assert.Equal(Rs(205000), s.TotalDebit);
        Assert.Equal(Rs(150000), s.TotalCredit);
        Assert.Equal(Rs(55000), s.DifferenceToCapital);
        Assert.NotNull(s.Voucher);
        Assert.Equal(new DateOnly(2026, 4, 1), s.Voucher!.Date);
        Assert.Equal(s.Voucher.TotalDebit, s.Voucher.TotalCredit);

        long fy = s.Voucher.FiscalYearId;
        AccountBalance capital = books.Ledger.Balance(books.Accounts.Capital.Id, fy);
        Assert.Equal((Side.Cr, Rs(55000)), (capital.ClosingSide, capital.Closing));
        AccountBalance cash = books.Ledger.Balance(books.Id("1001"), fy);
        Assert.Equal(Rs(5000), cash.OpeningDebit);
        Assert.Equal(Money.Zero, cash.PeriodDebit);
    }

    [Fact]
    public void Changing_an_opening_balance_voids_and_reposts_the_OPN_voucher()
    {
        using Books books = Create();
        OpeningSummary first = books.Openings.Set(books.Id("1001"), Fy, Rs(5000), Side.Dr);
        OpeningSummary second = books.Openings.Set(books.Id("1001"), Fy, Rs(6000), Side.Dr);

        Assert.Equal("OPN/2026-27/00001", first.Voucher!.Number);
        Assert.Equal("OPN/2026-27/00002", second.Voucher!.Number);
        Assert.Equal(VoucherStatus.Void, books.Vouchers.Get(first.Voucher.Id).Status);
        Assert.Single(second.Balances);
        Assert.Equal(Rs(6000), books.Ledger.Balance(books.Id("1001"), second.Voucher.FiscalYearId).Closing);
    }

    [Fact]
    public void Zero_removes_the_balance_and_the_voucher()
    {
        using Books books = Create();
        books.Openings.Set(books.Id("1001"), Fy, Rs(5000), Side.Dr);
        OpeningSummary s = books.Openings.Set(books.Id("1001"), Fy, Money.Zero, Side.Dr);
        Assert.Empty(s.Balances);
        Assert.Null(s.Voucher);
    }

    [Fact]
    public void Opening_plus_period_gives_closing_balance()
    {
        using Books books = Create();
        books.Openings.Set(books.Id("1001"), Fy, Rs(5000), Side.Dr);
        Voucher v = books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "Veg", DraftLine.Dr(books.Id("5102"), Rs(450)), DraftLine.Cr(books.Id("1001"), Rs(450))));
        AccountBalance cash = books.Ledger.Balance(books.Id("1001"), v.FiscalYearId);
        Assert.Equal(Rs(4550), cash.Closing);
        Assert.Equal(Rs(5000), books.Ledger.Balance(books.Id("1001"), v.FiscalYearId, asOf: new DateOnly(2026, 11, 25)).Closing);
    }

    [Fact]
    public void Capital_opening_cannot_be_typed_in()
    {
        using Books books = Create();
        Assert.Throws<MasterDataException>(() => books.Openings.Set(books.Accounts.Capital.Id, Fy, Rs(1), Side.Cr));
    }

    [Fact]
    public void Opening_balance_changes_are_audited()
    {
        using Books books = Create();
        books.Openings.Set(books.Id("1001"), Fy, Rs(5000), Side.Dr);
        books.Openings.Set(books.Id("1001"), Fy, Rs(6000), Side.Dr);
        Assert.Equal(new[] { "create", "update" }, books.Audit.List("opening_balances").Select(e => e.Action));
    }
}
