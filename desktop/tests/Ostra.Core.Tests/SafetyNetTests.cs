using Microsoft.Data.Sqlite;
using Ostra.Core.Data;
using Ostra.Core.Diagnostics;
using Ostra.Core.Domain;
using Ostra.Core.Services;
using static Ostra.Core.Tests.TestBooks;

namespace Ostra.Core.Tests;

/// <summary>Automatic backups, the copy kept before a schema upgrade, restore with a leftover journal, and the error log.</summary>
public class SafetyNetTests
{
    private static VoucherDraft Pay(Books b, decimal amount) =>
        VoucherDraft.New(VoucherType.PMT, Nov26, "x", DraftLine.Dr(b.Id("5102"), Rs(amount)), DraftLine.Cr(b.Id("1001"), Rs(amount), PaymentMode.Cash));

    private static string NewDir() => Path.Combine(Path.GetTempPath(), "ostra-test-" + Guid.NewGuid().ToString("N"));

    private static void Clean(string dir)
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Auto_backup_makes_one_copy_a_day_and_keeps_only_the_newest()
    {
        string dir = NewDir();
        try
        {
            var clock = new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc));
            string folder = Path.Combine(dir, "Backups");
            using (Books b = Books.Open(Path.Combine(dir, "live.db"), clock))
            {
                b.Vouchers.Post(Pay(b, 10));
                string? first = b.AutoBackup(folder, keep: 3);
                Assert.NotNull(first);
                Assert.EndsWith("ostra-auto-2026-11-26.db", first, StringComparison.Ordinal);
                Assert.Null(Books.CheckBackup(first!));

                // Same day: nothing new.
                Assert.Null(b.AutoBackup(folder, keep: 3));

                // A hand-made backup in the same folder is never pruned.
                b.Backup(Path.Combine(folder, "mine.db"));

                for (int day = 27; day <= 30; day++)
                {
                    clock.UtcNow = new DateTime(2026, 11, day, 10, 0, 0, DateTimeKind.Utc);
                    Assert.NotNull(b.AutoBackup(folder, keep: 3));
                }
            }

            string[] autos = Directory.GetFiles(folder, "ostra-auto-*.db").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "ostra-auto-2026-11-28.db", "ostra-auto-2026-11-29.db", "ostra-auto-2026-11-30.db" }, autos);
            Assert.True(File.Exists(Path.Combine(folder, "mine.db")));
            Assert.Empty(Directory.GetFiles(folder, "*.tmp"));

            using Books copy = Books.Open(Path.Combine(folder, "ostra-auto-2026-11-30.db"));
            Assert.Single(copy.Vouchers.List(new VoucherFilter()));
        }
        finally
        {
            Clean(dir);
        }
    }

    [Fact]
    public void Books_made_by_an_older_version_are_copied_before_the_upgrade()
    {
        string dir = NewDir();
        try
        {
            Directory.CreateDirectory(dir);
            string live = Path.Combine(dir, "live.db");
            using (var raw = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = live, Pooling = false }.ToString()))
            {
                raw.Open();
                using SqliteCommand cmd = raw.CreateCommand();
                cmd.CommandText = Schema.Migrations[0] + "; PRAGMA user_version = 1;";
                cmd.ExecuteNonQuery();
            }

            var clock = new FixedClock(new DateTime(2026, 12, 2, 9, 30, 0, DateTimeKind.Utc));
            using (Books b = Books.Open(live, clock))
            {
                Assert.Equal(Schema.Migrations.Length, b.Database.SchemaVersion);
            }

            string copy = Path.Combine(dir, "ostra-before-upgrade-v1-20261202-093000.db");
            Assert.True(File.Exists(copy));
            using var check = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            check.Open();
            using SqliteCommand version = check.CreateCommand();
            version.CommandText = "PRAGMA user_version;";
            Assert.Equal(1L, Convert.ToInt64(version.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            Clean(dir);
        }
    }

    [Fact]
    public void Up_to_date_and_new_books_get_no_upgrade_copy()
    {
        string dir = NewDir();
        try
        {
            string live = Path.Combine(dir, "live.db");
            Books.Open(live).Dispose();
            Books.Open(live).Dispose();
            Assert.Empty(Directory.GetFiles(dir, "ostra-before-upgrade-*"));
        }
        finally
        {
            Clean(dir);
        }
    }

    [Fact]
    public void Restore_keeps_entries_that_were_still_in_the_journal()
    {
        string dir = NewDir();
        try
        {
            string first = Path.Combine(dir, "first.db");
            string live = Path.Combine(dir, "live.db");
            string backup = Path.Combine(dir, "backup.db");
            using (Books b = Books.Open(first, new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc))))
            {
                b.Backup(backup);
                b.Vouchers.Post(Pay(b, 10));
                b.Vouchers.Post(Pay(b, 20));

                // Copy the file and its journal while the books are open: what a crash leaves behind.
                Assert.True(File.Exists(first + "-wal"));
                File.Copy(first, live);
                File.Copy(first + "-wal", live + "-wal");
            }

            string? safety = Books.Restore(backup, live, new DateTime(2026, 11, 26, 12, 0, 0));
            Assert.NotNull(safety);

            using Books before = Books.Open(safety!);
            Assert.Equal(2, before.Vouchers.List(new VoucherFilter()).Count);
            using Books restored = Books.Open(live);
            Assert.Empty(restored.Vouchers.List(new VoucherFilter()));
        }
        finally
        {
            Clean(dir);
        }
    }

    [Fact]
    public void Error_log_writes_one_file_a_day_and_keeps_thirty()
    {
        string dir = NewDir();
        try
        {
            DateTime now = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
            var log = new ErrorLog(dir, () => now);
            for (int i = 0; i < ErrorLog.KeepDays + 5; i++)
            {
                log.Write("Test", new InvalidOperationException("boom " + i));
                now = now.AddDays(1);
            }

            log.Write("Phone sync", "POST /v1/entries: disk full");
            string[] files = Directory.GetFiles(dir, "ostra-*.log");
            Assert.Equal(ErrorLog.KeepDays, files.Length);
            string today = File.ReadAllText(Path.Combine(dir, "ostra-" + now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".log"));
            Assert.Contains("[Phone sync] POST /v1/entries: disk full", today, StringComparison.Ordinal);
        }
        finally
        {
            Clean(dir);
        }
    }

    [Fact]
    public void Error_log_never_throws_when_it_cannot_write()
    {
        string file = Path.Combine(Path.GetTempPath(), "ostra-test-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, "not a folder");
        try
        {
            new ErrorLog(file).Write("Test", "nothing to see");
        }
        finally
        {
            File.Delete(file);
        }
    }
}
