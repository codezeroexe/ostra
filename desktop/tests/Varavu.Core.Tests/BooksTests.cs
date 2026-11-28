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
                Assert.Equal(Varavu.Core.Data.Schema.Migrations.Length, again.Database.SchemaVersion);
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

    private static OpeningSummary EnterAndPost(Books books, params (string Code, decimal Rs, Side Side)[] rows)
    {
        foreach ((string code, decimal rs, Side side) in rows)
        {
            books.Openings.Set(books.Id(code), Fy, Rs(rs), side);
        }

        return books.Openings.Post(Fy);
    }

    [Fact]
    public void Set_only_saves_a_draft_and_Post_makes_one_OPN_voucher_balanced_to_capital()
    {
        using Books books = Create();
        books.Openings.Set(books.Id("1001"), Fy, Rs(5000), Side.Dr);
        books.Openings.Set(books.Id("1101"), Fy, Rs(200000), Side.Dr);
        OpeningSummary draft = books.Openings.Set(books.Id("2001"), Fy, Rs(150000), Side.Cr);

        Assert.Null(draft.Voucher);
        Assert.True(draft.HasUnpostedChanges);
        Assert.Empty(books.Vouchers.List(new VoucherFilter(IncludeVoid: true)));

        OpeningSummary s = books.Openings.Post(Fy);
        Assert.False(s.HasUnpostedChanges);
        Assert.Equal(Rs(205000), s.TotalDebit);
        Assert.Equal(Rs(150000), s.TotalCredit);
        Assert.Equal(Rs(55000), s.DifferenceToCapital);
        Assert.Equal(new DateOnly(2026, 4, 1), s.Voucher!.Date);
        Assert.Equal(s.Voucher.TotalDebit, s.Voucher.TotalCredit);
        Assert.Equal("OPN/2026-27/00001", s.Voucher.Number);

        long fy = s.Voucher.FiscalYearId;
        AccountBalance capital = books.Ledger.Balance(books.Accounts.Capital.Id, fy);
        Assert.Equal((Side.Cr, Rs(55000)), (capital.ClosingSide, capital.Closing));
        Assert.Equal(Rs(5000), books.Ledger.Balance(books.Id("1001"), fy).OpeningDebit);
    }

    [Fact]
    public void Eight_balances_leave_exactly_one_voucher_not_a_trail_of_void_ones()
    {
        using Books books = Create();
        EnterAndPost(
            books,
            ("1001", 5000, Side.Dr), ("1101", 100000, Side.Dr), ("1201", 50000, Side.Dr), ("1202", 20000, Side.Dr),
            ("1203", 10000, Side.Dr), ("1301", 3000, Side.Dr), ("2001", 100000, Side.Cr), ("2101", 4000, Side.Cr));
        Assert.Single(books.Vouchers.List(new VoucherFilter(IncludeVoid: true)));
    }

    [Fact]
    public void Posting_again_without_changes_does_nothing()
    {
        using Books books = Create();
        OpeningSummary first = EnterAndPost(books, ("1001", 5000, Side.Dr));
        OpeningSummary again = books.Openings.Post(Fy);
        Assert.Equal(first.Voucher!.Id, again.Voucher!.Id);
        Assert.Single(books.Vouchers.List(new VoucherFilter(IncludeVoid: true)));
    }

    [Fact]
    public void Changing_after_posting_voids_and_reposts_once()
    {
        using Books books = Create();
        OpeningSummary first = EnterAndPost(books, ("1001", 5000, Side.Dr));
        books.Openings.Set(books.Id("1001"), Fy, Rs(6000), Side.Dr);
        books.Openings.Set(books.Id("1101"), Fy, Rs(1000), Side.Dr);
        Assert.True(books.Openings.Summary(Fy).HasUnpostedChanges);
        OpeningSummary second = books.Openings.Post(Fy);

        Assert.Equal("OPN/2026-27/00002", second.Voucher!.Number);
        Assert.Equal(VoucherStatus.Void, books.Vouchers.Get(first.Voucher!.Id).Status);
        Assert.Equal(2, books.Vouchers.List(new VoucherFilter(IncludeVoid: true)).Count);
        Assert.Equal(Rs(6000), books.Ledger.Balance(books.Id("1001"), second.Voucher.FiscalYearId).Closing);
    }

    [Fact]
    public void Zero_removes_the_balance_and_Post_voids_the_voucher()
    {
        using Books books = Create();
        EnterAndPost(books, ("1001", 5000, Side.Dr));
        books.Openings.Set(books.Id("1001"), Fy, Money.Zero, Side.Dr);
        OpeningSummary s = books.Openings.Post(Fy);
        Assert.Empty(s.Balances);
        Assert.Null(s.Voucher);
    }

    [Fact]
    public void Opening_plus_period_gives_closing_balance()
    {
        using Books books = Create();
        EnterAndPost(books, ("1001", 5000, Side.Dr));
        Voucher v = books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "Veg", DraftLine.Dr(books.Id("5102"), Rs(450)), DraftLine.Cr(books.Id("1001"), Rs(450))));
        Assert.Equal(Rs(4550), books.Ledger.Balance(books.Id("1001"), v.FiscalYearId).Closing);
        Assert.Equal(Rs(5000), books.Ledger.Balance(books.Id("1001"), v.FiscalYearId, asOf: new DateOnly(2026, 11, 25)).Closing);
    }

    [Fact]
    public void Capital_opening_cannot_be_typed_in()
    {
        using Books books = Create();
        Assert.Throws<MasterDataException>(() => books.Openings.Set(books.Accounts.Capital.Id, Fy, Rs(1), Side.Cr));
    }

    [Fact]
    public void Opening_balance_changes_are_audited_once_per_real_change()
    {
        using Books books = Create();
        books.Openings.Set(books.Id("1001"), Fy, Rs(5000), Side.Dr);
        books.Openings.Set(books.Id("1001"), Fy, Rs(5000), Side.Dr);
        books.Openings.Set(books.Id("1001"), Fy, Rs(6000), Side.Dr);
        Assert.Equal(new[] { "create", "update" }, books.Audit.List("opening_balances").Select(e => e.Action));
    }

    // F1: a deactivated account that carries an opening balance must not freeze the opening.
    [Fact]
    public void Deactivated_account_with_an_opening_balance_does_not_block_later_opening_changes()
    {
        using Books books = Create();
        EnterAndPost(books, ("1001", 5000, Side.Dr), ("1202", 320000, Side.Dr));
        books.Accounts.SetActive(books.Id("1202"), false);

        books.Openings.Set(books.Id("1001"), Fy, Rs(6000), Side.Dr);
        OpeningSummary s = books.Openings.Post(Fy);
        Assert.Equal(Rs(326000), s.TotalDebit);
        Assert.Equal(Rs(320000), books.Ledger.Balance(books.Id("1202"), s.Voucher!.FiscalYearId).Closing);
    }

    // F16: income and expense start the year at zero.
    [Fact]
    public void Income_and_expense_openings_are_refused_in_a_full_year()
    {
        using Books books = Create();
        var ex = Assert.Throws<MasterDataException>(() => books.Openings.Set(books.Id("5102"), Fy, Rs(3000), Side.Dr));
        Assert.Contains("start the year at zero", ex.Message, StringComparison.Ordinal);
        Assert.Throws<MasterDataException>(() => books.Openings.Set(books.Id("4001"), Fy, Rs(1), Side.Cr));
    }

    // F3: balances "as on" a start date part-way through the year.
    [Fact]
    public void Books_can_begin_on_a_date_after_1_April()
    {
        using Books books = Create();
        books.Openings.SetBooksBegin(new DateOnly(2026, 11, 1));
        Assert.Equal(new DateOnly(2026, 11, 1), books.Openings.OpeningDate(Fy));
        Assert.True(books.Openings.AllowsIncomeAndExpense(Fy));

        // Year-to-date income and spending can be carried in, as well as balances.
        OpeningSummary s = EnterAndPost(books, ("1101", 100000, Side.Dr), ("5102", 12000, Side.Dr), ("4001", 40000, Side.Cr));
        Assert.Equal(new DateOnly(2026, 11, 1), s.Voucher!.Date);
        Assert.Contains("01/11/2026", s.Voucher.Narration, StringComparison.Ordinal);
        Assert.Equal(Rs(12000), books.Ledger.Balance(books.Id("5102"), s.Voucher.FiscalYearId).Closing);
    }

    [Fact]
    public void Nothing_can_be_dated_before_the_books_begin_date()
    {
        using Books books = Create();
        books.Openings.SetBooksBegin(new DateOnly(2026, 11, 1));
        var draft = VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 10, 31), "Early", DraftLine.Dr(books.Id("5102"), Rs(1)), DraftLine.Cr(books.Id("1001"), Rs(1)));
        Assert.Contains(books.Vouchers.Validate(draft), e => e.Field == "Date" && e.Message.Contains("books begin", StringComparison.Ordinal));
        Assert.Throws<VoucherValidationException>(() => books.Vouchers.Post(draft));
    }

    [Fact]
    public void Books_begin_cannot_move_past_existing_vouchers()
    {
        using Books books = Create();
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 6, 1), "June", DraftLine.Dr(books.Id("5102"), Rs(1)), DraftLine.Cr(books.Id("1001"), Rs(1))));
        Assert.Throws<MasterDataException>(() => books.Openings.SetBooksBegin(new DateOnly(2026, 11, 1)));
    }

    [Fact]
    public void Changing_the_begin_date_makes_the_posted_opening_stale()
    {
        using Books books = Create();
        EnterAndPost(books, ("1001", 5000, Side.Dr));
        books.Openings.SetBooksBegin(new DateOnly(2026, 11, 1));
        Assert.True(books.Openings.Summary(Fy).HasUnpostedChanges);
        OpeningSummary s = books.Openings.Post(Fy);
        Assert.Equal(new DateOnly(2026, 11, 1), s.Voucher!.Date);
    }
}

public class WarningTests
{
    private static readonly DateOnly Today = Nov26;

    /// <summary>Books with ₹1,00,000 in cash and bank, so ordinary payments do not trip the negative-cash check.</summary>
    private static Books Funded()
    {
        Books b = Create();
        b.Openings.Set(b.Id("1001"), new FiscalYear(2026), Rs(100000), Side.Dr);
        b.Openings.Set(b.Id("1101"), new FiscalYear(2026), Rs(100000), Side.Dr);
        b.Openings.Post(new FiscalYear(2026));
        return b;
    }

    private static VoucherDraft Draft(Books b, VoucherType type, string dr, string cr, DateOnly? date = null, decimal amount = 100) =>
        VoucherDraft.New(type, date ?? Today, "x", DraftLine.Dr(b.Id(dr), Rs(amount)), DraftLine.Cr(b.Id(cr), Rs(amount)));

    // F5
    [Fact]
    public void Dates_in_another_year_or_far_ahead_are_flagged()
    {
        using Books books = Funded();
        Assert.Empty(books.Warnings.For(Draft(books, VoucherType.PMT, "5102", "1001"), Today));
        Assert.Contains(books.Warnings.For(Draft(books, VoucherType.PMT, "5102", "1001", new DateOnly(2062, 11, 25)), Today), w => w.Contains("2062-63", StringComparison.Ordinal));
        Assert.Contains(books.Warnings.For(Draft(books, VoucherType.PMT, "5102", "1001", new DateOnly(2027, 1, 15)), Today), w => w.Contains("days in the future", StringComparison.Ordinal));
        Assert.Contains(books.Warnings.For(Draft(books, VoucherType.PMT, "5102", "1001", new DateOnly(2026, 3, 20)), Today), w => w.Contains("2025-26", StringComparison.Ordinal));
    }

    // F13
    [Fact]
    public void Voucher_types_get_a_gentle_prompt_when_they_do_not_fit()
    {
        using Books books = Funded();
        Assert.Contains(books.Warnings.For(Draft(books, VoucherType.PMT, "5102", "4001"), Today), w => w.StartsWith("A payment usually", StringComparison.Ordinal));
        Assert.Contains(books.Warnings.For(Draft(books, VoucherType.RCT, "5102", "4001"), Today), w => w.StartsWith("A receipt usually", StringComparison.Ordinal));
        Assert.Contains(books.Warnings.For(Draft(books, VoucherType.CTR, "5102", "5201"), Today), w => w.StartsWith("Contra is for", StringComparison.Ordinal));
        Assert.Empty(books.Warnings.For(Draft(books, VoucherType.CTR, "1101", "1001"), Today));
        Assert.Empty(books.Warnings.For(Draft(books, VoucherType.RCT, "1101", "4001"), Today));
        // Paying by credit card is a payment.
        Assert.Empty(books.Warnings.For(Draft(books, VoucherType.PMT, "5102", "2101"), Today));
    }

    // F14
    [Fact]
    public void Cash_going_into_credit_is_flagged_but_not_blocked()
    {
        using Books books = Create();
        books.Openings.Set(books.Id("1001"), new FiscalYear(2026), Rs(13000), Side.Dr);
        books.Openings.Post(new FiscalYear(2026));
        VoucherDraft big = Draft(books, VoucherType.PMT, "5102", "1001", amount: 50000);
        Assert.Contains(books.Warnings.For(big, Today), w => w.Contains("Cash in hand would go into credit", StringComparison.Ordinal));
        Assert.Empty(books.Warnings.For(Draft(books, VoucherType.PMT, "5102", "1001", amount: 500), Today));
        Voucher posted = books.Vouchers.Post(big);
        Assert.Equal(VoucherStatus.Posted, posted.Status);
    }

    [Fact]
    public void Editing_does_not_count_the_voucher_being_replaced_against_cash()
    {
        using Books books = Create();
        books.Openings.Set(books.Id("1001"), new FiscalYear(2026), Rs(1000), Side.Dr);
        books.Openings.Post(new FiscalYear(2026));
        Voucher v = books.Vouchers.Post(Draft(books, VoucherType.PMT, "5102", "1001", amount: 900));
        VoucherDraft corrected = Draft(books, VoucherType.PMT, "5102", "1001", amount: 950);
        Assert.Contains(books.Warnings.For(corrected, Today), w => w.Contains("credit", StringComparison.Ordinal));
        Assert.Empty(books.Warnings.For(corrected, Today, replacingId: v.Id));
    }
}

public class SearchAndMasterTests
{
    // F12
    [Fact]
    public void Search_finds_amount_account_name_and_short_numbers()
    {
        using Books books = Create();
        Voucher v = books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, string.Empty, DraftLine.Dr(books.Id("5102"), Rs(450)), DraftLine.Cr(books.Id("1001"), Rs(450))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, Nov26, "Pension", DraftLine.Dr(books.Id("1101"), Rs(42000)), DraftLine.Cr(books.Id("4002"), Rs(42000))));

        Assert.Equal(v.Id, books.Vouchers.List(new VoucherFilter(Text: "450")).Single().Id);
        Assert.Equal(v.Id, books.Vouchers.List(new VoucherFilter(Text: "₹450.00")).Single().Id);
        Assert.Equal(v.Id, books.Vouchers.List(new VoucherFilter(Text: "Groceries")).Single().Id);
        Assert.Equal(v.Id, books.Vouchers.List(new VoucherFilter(Text: "5102")).Single().Id);
        Assert.Equal(v.Id, books.Vouchers.FindByNumber("pmt/2026-27/1")!.Id);
        Assert.Equal(v.Id, books.Vouchers.FindByNumber("PMT/2026-27/00001")!.Id);
        Assert.Empty(books.Vouchers.List(new VoucherFilter(Text: "no such thing")));
    }

    // F15
    [Fact]
    public void Account_with_history_cannot_change_nature()
    {
        using Books books = Create();
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "x", DraftLine.Dr(books.Id("5102"), Rs(1)), DraftLine.Cr(books.Id("1001"), Rs(1))));
        Account a = books.Accounts.FindAccountByCode("5102")!;
        long assets = books.Accounts.ListGroups().Single(g => g.Name == "Investments").Id;
        var ex = Assert.Throws<MasterDataException>(() => books.Accounts.UpdateAccount(a.Id, a.Code, a.Name, assets, Side.Dr));
        Assert.Contains("past figures", ex.Message, StringComparison.Ordinal);
        // Within the same nature is fine.
        long utilities = books.Accounts.ListGroups().Single(g => g.Name == "Utilities").Id;
        Assert.Equal(utilities, books.Accounts.UpdateAccount(a.Id, a.Code, a.Name, utilities, Side.Dr).GroupId);
    }

    [Fact]
    public void Unused_account_can_change_nature()
    {
        using Books books = Create();
        Account a = books.Accounts.FindAccountByCode("5901")!;
        long assets = books.Accounts.ListGroups().Single(g => g.Name == "Investments").Id;
        Assert.Equal(assets, books.Accounts.UpdateAccount(a.Id, a.Code, a.Name, assets, Side.Dr).GroupId);
    }

    [Fact]
    public void Next_free_code_follows_the_group_and_nature_range()
    {
        using Books books = Create();
        long household = books.Accounts.ListGroups().Single(g => g.Name == "Household").Id;
        Assert.Equal("5103", books.Accounts.NextFreeCode(household));
        long expenses = books.Accounts.ListGroups().Single(g => g.Name == "Expenses").Id;
        Assert.Equal("5001", books.Accounts.NextFreeCode(expenses));
        Assert.True(ChartOfAccounts.CodeFitsNature("5102", GroupNature.Expense));
        Assert.False(ChartOfAccounts.CodeFitsNature("9999", GroupNature.Income));
    }

    [Fact]
    public void Cash_bank_and_card_groups_are_recognised_including_subgroups()
    {
        using Books books = Create();
        Assert.True(books.Accounts.IsCashOrBank(books.Accounts.FindAccountByCode("1101")!));
        Assert.False(books.Accounts.IsCashOrBank(books.Accounts.FindAccountByCode("1201")!));
        Assert.True(books.Accounts.IsCard(books.Accounts.FindAccountByCode("2101")!));
        long cashBank = books.Accounts.ListGroups().Single(g => g.Name == "Cash and bank").Id;
        AccountGroup sub = books.Accounts.CreateGroup("Bank accounts", GroupNature.Asset, cashBank);
        Account hdfc = books.Accounts.CreateAccount("1102", "HDFC", sub.Id);
        Assert.True(books.Accounts.IsCashOrBank(hdfc));
    }

    // F17
    [Fact]
    public void Group_can_be_renamed_but_keeps_its_nature()
    {
        using Books books = Create();
        AccountGroup g = books.Accounts.ListGroups().Single(g => g.Name == "Utilities");
        AccountGroup renamed = books.Accounts.RenameGroup(g.Id, "Bills");
        Assert.Equal(("Bills", GroupNature.Expense), (renamed.Name, renamed.Nature));
    }

    // F18
    [Fact]
    public void Amended_voucher_links_back_to_the_one_it_replaced()
    {
        using Books books = Create();
        Voucher v = books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "x", DraftLine.Dr(books.Id("5102"), Rs(1)), DraftLine.Cr(books.Id("1001"), Rs(1))));
        Voucher r = books.Vouchers.Amend(v.Id, books.Vouchers.ToDraft(v.Id), "same again");
        Assert.Equal(v.Id, books.Vouchers.FindReplaced(r.Id)!.Id);
        Assert.Null(books.Vouchers.FindReplaced(v.Id));
    }

    // F22
    [Fact]
    public void Backup_is_a_complete_openable_ledger()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"varavu-bk-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string copy = Path.Combine(dir, "backup.db");
        try
        {
            using (Books books = Create())
            {
                books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, Nov26, "keep me", DraftLine.Dr(books.Id("5102"), Rs(450)), DraftLine.Cr(books.Id("1001"), Rs(450))));
                books.Backup(copy);
            }

            using Books restored = Books.Open(copy);
            Voucher v = Assert.Single(restored.Vouchers.List(new VoucherFilter()));
            Assert.Equal("keep me", v.Narration);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(dir, recursive: true);
        }
    }
}
