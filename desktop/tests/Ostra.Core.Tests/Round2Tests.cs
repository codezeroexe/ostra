using Ostra.Core.Data;
using Ostra.Core.Domain;
using Ostra.Core.Services;
using static Ostra.Core.Tests.TestBooks;

namespace Ostra.Core.Tests;

public class Round2Tests
{
    private static VoucherDraft Pay(Books b, string expense, decimal amount, DateOnly date, string from = "1001") =>
        VoucherDraft.New(VoucherType.PMT, date, "x", DraftLine.Dr(b.Id(expense), Rs(amount)), DraftLine.Cr(b.Id(from), Rs(amount), PaymentMode.Cash));

    [Fact]
    public void Cash_warning_uses_the_balance_on_the_voucher_date()
    {
        using Books b = Create();
        b.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 5, 10), "cash in",
            DraftLine.Dr(b.Id("1001"), Rs(1000)), DraftLine.Cr(b.Id("4002"), Rs(1000))));
        b.Vouchers.Post(Pay(b, "5102", 900, new DateOnly(2026, 11, 20)));

        // 500 on 10/05 is fine on that day even though the year as a whole is short.
        Assert.DoesNotContain(b.Warnings.For(Pay(b, "5102", 500, new DateOnly(2026, 5, 10)), Nov26), w => w.Contains("credit", StringComparison.Ordinal));
        // 1,500 on 10/05 really overdraws that day.
        Assert.Contains(b.Warnings.For(Pay(b, "5102", 1500, new DateOnly(2026, 5, 10)), Nov26), w => w.Contains("credit", StringComparison.Ordinal));
    }

    [Fact]
    public void Cash_warning_is_given_once_when_the_entry_tips_cash_into_credit()
    {
        using Books b = Create();
        b.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 11, 1), "cash in",
            DraftLine.Dr(b.Id("1001"), Rs(100)), DraftLine.Cr(b.Id("4002"), Rs(100))));
        Assert.Contains(b.Warnings.For(Pay(b, "5102", 500, Nov26), Nov26), w => w.Contains("credit", StringComparison.Ordinal));
        b.Vouchers.Post(Pay(b, "5102", 500, Nov26));
        Assert.DoesNotContain(b.Warnings.For(Pay(b, "5102", 50, Nov26), Nov26), w => w.Contains("credit", StringComparison.Ordinal));
    }

    [Fact]
    public void Next_free_code_ignores_a_stray_code_outside_the_range()
    {
        using Books b = Create();
        long salary = b.Accounts.FindAccountByCode("4001")!.GroupId;
        b.Accounts.CreateAccount("9999", "Stray", salary);
        Assert.Equal("4003", b.Accounts.NextFreeCode(salary));
    }

    [Fact]
    public void Dates_more_than_a_year_ahead_are_refused_but_past_years_are_allowed()
    {
        using Books b = Create();
        b.Vouchers.Post(Pay(b, "5102", 10, new DateOnly(1962, 11, 25)));
        Assert.Throws<VoucherValidationException>(() => b.Vouchers.Post(Pay(b, "5102", 10, new DateOnly(2028, 6, 1))));
        b.Vouchers.Post(Pay(b, "5102", 10, new DateOnly(2027, 2, 1)));
        b.Vouchers.Post(Pay(b, "5102", 10, new DateOnly(2025, 6, 1)));
    }

    [Fact]
    public void Automatic_backup_keeps_the_newest_dated_copies_and_deletes_nothing_else()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ostra-test-" + Guid.NewGuid().ToString("N"));
        var clock = new FixedClock(new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc));
        string copies = Path.Combine(dir, "backups");
        using Books b = Books.Open(Path.Combine(dir, "live.db"), clock);
        Directory.CreateDirectory(copies);
        string[] others = { "ostra-2026-01-01.db", "ostra-auto-mine.db", "ostra-before-restore.db" };
        foreach (string other in others)
        {
            File.WriteAllText(Path.Combine(copies, other), "x");
        }

        for (int i = 0; i < 4; i++)
        {
            b.AutoBackup(copies, keep: 3);
            clock.UtcNow = clock.UtcNow.AddDays(1);
        }

        clock.UtcNow = clock.UtcNow.AddDays(-1);
        string last = Path.Combine(copies, "ostra-auto-2026-11-04.db");
        DateTime before = File.GetLastWriteTimeUtc(last);
        b.AutoBackup(copies, onlyIfMissing: true, keep: 3);
        Assert.Equal(before, File.GetLastWriteTimeUtc(last));
        Assert.Null(Books.CheckBackup(last));
        Assert.Equal(
            others.Concat(new[] { "ostra-auto-2026-11-02.db", "ostra-auto-2026-11-03.db", "ostra-auto-2026-11-04.db" }).Order(StringComparer.Ordinal),
            Directory.GetFiles(copies).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Backup_never_replaces_a_file_silently_and_restore_brings_it_back()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ostra-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            string live = Path.Combine(dir, "live.db");
            string backup = Path.Combine(dir, "backups", "b.db");
            using (Books b = Books.Open(live, new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc))))
            {
                b.Vouchers.Post(Pay(b, "5102", 10, Nov26));
                Assert.EndsWith("ostra-2026-11-26.db", b.SuggestBackupPath(dir), StringComparison.Ordinal);
                b.Backup(backup);
                Assert.Throws<IOException>(() => b.Backup(backup));
                b.Backup(backup, overwrite: true);
                b.Vouchers.Post(Pay(b, "5102", 20, Nov26));
            }

            Assert.Null(Books.CheckBackup(backup));
            string? safety = Books.Restore(backup, live, new DateTime(2026, 11, 26, 12, 0, 0));
            Assert.NotNull(safety);
            Assert.True(File.Exists(safety));

            using Books restored = Books.Open(live);
            Assert.Single(restored.Vouchers.List(new VoucherFilter()));
            using Books before = Books.Open(safety!);
            Assert.Equal(2, before.Vouchers.List(new VoucherFilter()).Count);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Restore_refuses_files_that_are_not_ostra_backups()
    {
        string file = Path.Combine(Path.GetTempPath(), "ostra-bad-" + Guid.NewGuid().ToString("N") + ".db");
        File.WriteAllText(file, "not a database");
        try
        {
            Assert.NotNull(Books.CheckBackup(file));
            Assert.Throws<IOException>(() => Books.Restore(file, Path.Combine(Path.GetTempPath(), "x-live.db"), DateTime.Now));
            Assert.NotNull(Books.CheckBackup(file + ".missing"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Backup_and_restore_refuse_the_live_file()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ostra-live-" + Guid.NewGuid().ToString("N"));
        try
        {
            string live = Path.Combine(dir, "live.db");
            using Books b = Books.Open(live);
            IOException e1 = Assert.Throws<IOException>(() => b.Backup(live, overwrite: true));
            Assert.Contains("using now", e1.Message, StringComparison.Ordinal);
            IOException e2 = Assert.Throws<IOException>(() => Books.Restore(live, live, DateTime.Now));
            Assert.Contains("using now", e2.Message, StringComparison.Ordinal);
            Assert.Single(Directory.GetFiles(dir, "live.db*"), f => f.EndsWith("live.db", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void First_posted_opening_sets_where_the_books_begin()
    {
        using Books b = Create();
        Assert.Null(b.Settings.BooksBegin);
        b.Openings.Set(b.Id("1001"), new FiscalYear(2026), Rs(100), Side.Dr);
        b.Openings.Post(new FiscalYear(2026));
        Assert.Equal(new DateOnly(2026, 4, 1), b.Settings.BooksBegin);

        // The day before is in the previous fiscal year, which is kept as separate books and can be entered.
        Voucher earlier = b.Vouchers.Post(Pay(b, "5102", 10, new DateOnly(2026, 3, 31)));
        Assert.Equal(new FiscalYear(2025), b.Years.Get(earlier.FiscalYearId).Year);
    }

    [Fact]
    public void Books_kept_under_the_old_name_move_once_and_never_replace_new_ones()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ostra-legacy-" + Guid.NewGuid().ToString("N"));
        try
        {
            string legacy = Path.Combine(dir, "Varavu", "varavu.db");
            string current = Path.Combine(dir, "Ostra", "ostra.db");
            Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
            File.WriteAllText(legacy, "old books");
            File.WriteAllText(legacy + "-wal", "old wal");

            Books.MoveLegacyBooks(legacy, current);
            Assert.Equal("old books", File.ReadAllText(current));
            Assert.Equal("old wal", File.ReadAllText(current + "-wal"));
            Assert.False(File.Exists(legacy));

            File.WriteAllText(legacy, "older books");
            Books.MoveLegacyBooks(legacy, current);
            Assert.Equal("old books", File.ReadAllText(current));
            Assert.True(File.Exists(legacy));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
