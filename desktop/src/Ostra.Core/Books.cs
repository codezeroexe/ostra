using Ostra.Core.Data;
using Ostra.Core.Services;

namespace Ostra.Core;

/// <summary>One open set of books: the database and the services over it. The app creates one at startup.</summary>
public sealed class Books : IDisposable
{
    private Books(OstraDatabase db)
    {
        Database = db;
        Audit = new AuditLog(db);
        Settings = new Settings(db);
        Accounts = new ChartOfAccounts(db, Audit, Settings);
        Years = new FiscalYears(db);
        Vouchers = new Vouchers(db, Accounts, Years, Audit, Settings);
        Openings = new OpeningBalances(db, Accounts, Years, Vouchers, Audit, Settings);
        Ledger = new Ledger(db, Accounts);
        Warnings = new VoucherWarnings(Accounts, Years, Ledger);
        YearEnd = new YearEnd(db, Accounts, Years, Vouchers, Ledger, Audit);
        Reports = new Reports(db, Accounts, Years);
        Trackers = new Trackers(db, Audit);
        Budgets = new Budgets(db, Accounts, Audit);
        Inbox = new Sync.SyncInbox(db, Accounts, Vouchers, Audit);
        Pairing = new Sync.SyncPairing(db, Settings, Audit);
        Accounts.SeedDefaults();
    }

    public OstraDatabase Database { get; }

    public AuditLog Audit { get; }

    public Settings Settings { get; }

    public ChartOfAccounts Accounts { get; }

    public FiscalYears Years { get; }

    public Vouchers Vouchers { get; }

    public OpeningBalances Openings { get; }

    public Ledger Ledger { get; }

    public VoucherWarnings Warnings { get; }

    public YearEnd YearEnd { get; }

    public Reports Reports { get; }

    public Trackers Trackers { get; }

    public Budgets Budgets { get; }

    /// <summary>Entries sent by paired phones, waiting to be reviewed and posted.</summary>
    public Sync.SyncInbox Inbox { get; }

    /// <summary>Paired phones and the sync password.</summary>
    public Sync.SyncPairing Pairing { get; }

    public IClock Clock => Database.Clock;

    /// <summary>The default location: %LOCALAPPDATA%\Ostra\ostra.db on Windows.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ostra", "ostra.db");

    /// <summary>Where the books were kept while the app was called Varavu: %LOCALAPPDATA%\Varavu\varavu.db.</summary>
    public static string LegacyPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Varavu", "varavu.db");

    /// <summary>
    /// Moves books kept under the app's earlier name to <paramref name="path"/>, with their SQLite -wal and -shm files.
    /// Does nothing if <paramref name="path"/> already exists or there are no earlier books. The old folder is left in place.
    /// </summary>
    public static void MoveLegacyBooks(string legacyPath, string path)
    {
        if (File.Exists(path) || !File.Exists(legacyPath))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        foreach (string suffix in new[] { "-wal", "-shm", "" })
        {
            if (File.Exists(legacyPath + suffix))
            {
                File.Move(legacyPath + suffix, path + suffix);
            }
        }
    }

    public static Books Open(string path, IClock? clock = null) => new(OstraDatabase.Open(path, clock));

    public static Books OpenInMemory(IClock? clock = null) => new(OstraDatabase.OpenInMemory(clock));

    /// <summary>A dated file name for a backup in <paramref name="folder"/>, e.g. ostra-2026-11-26.db, never one that exists.</summary>
    public string SuggestBackupPath(string folder)
    {
        string day = Clock.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string path = Path.Combine(folder, $"ostra-{day}.db");
        for (int n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(folder, $"ostra-{day}-{n}.db");
        }

        return path;
    }

    /// <summary>
    /// Writes a consistent copy of the whole ledger to <paramref name="path"/> (requirements §13).
    /// An existing file is replaced only when <paramref name="overwrite"/> is true; otherwise this throws.
    /// </summary>
    public void Backup(string path, bool overwrite = false)
    {
        string full = Path.GetFullPath(path);
        if (IsLiveFile(full))
        {
            throw new IOException("That is the file Ostra is using now. Choose a different place for the backup.");
        }

        string? dir = Path.GetDirectoryName(full);
        if (dir is not null)
        {
            Directory.CreateDirectory(dir);
        }

        if (File.Exists(full))
        {
            if (!overwrite)
            {
                throw new IOException($"{full} already exists.");
            }

            File.Delete(full);
        }

        Database.Execute("VACUUM INTO $p", null, ("$p", full));
    }

    private bool IsLiveFile(string fullPath) =>
        Database.Connection.DataSource is { Length: > 0 } live && live != ":memory:" && SamePath(Path.GetFullPath(live), fullPath);

    /// <summary>Compares two full paths the way the operating system does.</summary>
    public static bool SamePath(string a, string b) =>
        string.Equals(a, b, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>Checks that a file is an intact Ostra backup this version can open. Returns null if fine, else the reason.</summary>
    public static string? CheckBackup(string path)
    {
        if (!File.Exists(path))
        {
            return "That file does not exist.";
        }

        try
        {
            var cs = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false };
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(cs.ToString());
            connection.Open();
            using Microsoft.Data.Sqlite.SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check;";
            if (!string.Equals(cmd.ExecuteScalar()?.ToString(), "ok", StringComparison.Ordinal))
            {
                return "That file is damaged (it failed the integrity check).";
            }

            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('accounts', 'vouchers', 'voucher_lines', 'fiscal_years')";
            if (Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) != 4)
            {
                return "That file is not an Ostra backup.";
            }

            cmd.CommandText = "PRAGMA user_version;";
            int version = Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            return version > Data.Schema.Migrations.Length
                ? "That backup was made by a newer version of Ostra. Update Ostra first."
                : null;
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return "That file is not an Ostra backup.";
        }
    }

    /// <summary>
    /// Replaces the ledger file at <paramref name="livePath"/> with a backup. The current file is kept beside it as
    /// ostra-before-restore-yyyyMMdd-HHmmss.db. Close the open <see cref="Books"/> first. Returns the path of that safety copy.
    /// </summary>
    public static string? Restore(string backupPath, string livePath, DateTime now)
    {
        string live = Path.GetFullPath(livePath);
        if (SamePath(Path.GetFullPath(backupPath), live))
        {
            throw new IOException("That is the file Ostra is using now. Choose a backup.");
        }

        string? problem = CheckBackup(backupPath);
        if (problem is not null)
        {
            throw new IOException(problem);
        }

        string? safety = null;
        if (File.Exists(live))
        {
            string stamp = now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            safety = Path.Combine(Path.GetDirectoryName(live)!, $"ostra-before-restore-{stamp}.db");
            CopyWithJournal(live, safety);
        }

        foreach (string extra in new[] { live + "-wal", live + "-shm" })
        {
            if (File.Exists(extra))
            {
                File.Delete(extra);
            }
        }

        File.Copy(backupPath, live, overwrite: true);
        return safety;
    }

    /// <summary>The folder automatic backups go in: a Backups folder beside the books.</summary>
    public static string AutoBackupFolder(string booksPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(booksPath)) ?? ".", "Backups");

    /// <summary>
    /// Makes today's automatic backup in <paramref name="folder"/> (ostra-auto-yyyy-MM-dd.db) if there is none yet,
    /// and deletes all but the newest <paramref name="keep"/> automatic backups. Backups the person made by hand are
    /// never touched. Returns the new file, or null when today's already existed.
    /// </summary>
    public string? AutoBackup(string folder, int keep = 14)
    {
        if (keep < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(keep));
        }

        Directory.CreateDirectory(folder);
        string day = Clock.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string path = Path.Combine(folder, $"{AutoBackupPrefix}{day}.db");
        string? made = null;
        if (!File.Exists(path))
        {
            // Written under a temporary name first, so a crash never leaves a half-written file that looks like a backup.
            string temp = path + ".tmp";
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            Database.Execute("VACUUM INTO $p", null, ("$p", temp));
            File.Move(temp, path);
            made = path;
        }

        foreach (string old in Directory.GetFiles(folder, AutoBackupPrefix + "????-??-??.db")
                     .OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal)
                     .Skip(keep))
        {
            File.Delete(old);
        }

        return made;
    }

    private const string AutoBackupPrefix = "ostra-auto-";

    /// <summary>
    /// Copies a books file including anything still in its -wal journal (for example after a crash), by asking SQLite
    /// for a clean copy. If SQLite cannot open the file, the file and its journal are copied as they are.
    /// </summary>
    private static void CopyWithJournal(string source, string target)
    {
        try
        {
            var cs = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = source, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite, Pooling = false };
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(cs.ToString());
            connection.Open();
            using Microsoft.Data.Sqlite.SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "VACUUM INTO $p";
            cmd.Parameters.AddWithValue("$p", target);
            cmd.ExecuteNonQuery();
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            if (File.Exists(target))
            {
                File.Delete(target);
            }

            File.Copy(source, target, overwrite: false);
            if (File.Exists(source + "-wal"))
            {
                File.Copy(source + "-wal", target + "-wal", overwrite: false);
            }
        }
    }

    public void Dispose() => Database.Dispose();
}
