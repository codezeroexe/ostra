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
        Import = new ExcelImport(db, Accounts, Vouchers);
        AccountImport = new AccountImport(Accounts);
        Pin = new PinLock(db, Settings, Audit);
        AuditTrail = new AuditTrail(Audit, Accounts);
        Phones = new PhoneSync(db, Settings, Audit);
        Inbox = new PhoneInbox(db, Accounts, Vouchers, Audit);
        Snapshot = new PhoneSnapshot(db, Accounts, Years, Ledger, Budgets, Trackers, Inbox);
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

    public ExcelImport Import { get; }

    /// <summary>The GL template: many accounts added at once from a sheet.</summary>
    public AccountImport AccountImport { get; }

    public PinLock Pin { get; }

    public AuditTrail AuditTrail { get; }

    public PhoneSync Phones { get; }

    public PhoneInbox Inbox { get; }

    public PhoneSnapshot Snapshot { get; }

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

    /// <summary>
    /// Writes today's automatic copy, <c>ostra-auto-yyyy-MM-dd.db</c>, into <paramref name="folder"/> and keeps the newest
    /// <paramref name="keep"/> files of that name. No other file is deleted. With <paramref name="onlyIfMissing"/> a copy
    /// already made today is left as it is.
    /// </summary>
    public void AutoBackup(string folder, bool onlyIfMissing = false, int keep = 14)
    {
        string day = Clock.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string path = Path.Combine(folder, $"ostra-auto-{day}.db");
        if (onlyIfMissing && File.Exists(path))
        {
            return;
        }

        // Written aside first, so a failed copy does not destroy the one already there.
        Backup(path + ".part", overwrite: true);
        File.Move(path + ".part", path, overwrite: true);

        foreach (string old in Directory.GetFiles(folder, "ostra-auto-*.db")
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"^ostra-auto-\d{4}-\d{2}-\d{2}\.db$"))
            .OrderByDescending(f => f, StringComparer.Ordinal)
            .Skip(keep))
        {
            File.Delete(old);
        }
    }

    private bool IsLiveFile(string fullPath) =>
        Database.Connection.DataSource is { Length: > 0 } live && live != ":memory:" && SamePath(Path.GetFullPath(live), fullPath);

    /// <summary>Compares two full paths the way the operating system does.</summary>
    public static bool SamePath(string a, string b) =>
        string.Equals(RealPath(a), RealPath(b), OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // SQLite reports the resolved path (on a Mac, /var is a link to /private/var), so links are followed before comparing.
    private static string RealPath(string path)
    {
        string full = Path.GetFullPath(path);
        string real = Path.GetPathRoot(full) ?? string.Empty;
        foreach (string part in full[real.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            real = Path.Combine(real, part);
            var info = new FileInfo(real);
            if (info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
            {
                real = RealPath(target.FullName);
            }
        }

        return real;
    }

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

    // Read through SQLite, so writes still only in a leftover -wal journal are in the copy. A file SQLite cannot
    // read is copied as it is, journal included: it may be the only copy of something.
    private static void CopyWithJournal(string live, string copy)
    {
        if (File.Exists(copy))
        {
            throw new IOException($"{copy} already exists.");
        }

        try
        {
            var cs = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = live, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite, Pooling = false };
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(cs.ToString());
            connection.Open();
            using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();
            command.CommandText = "VACUUM INTO $p";
            command.Parameters.AddWithValue("$p", copy);
            command.ExecuteNonQuery();
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            File.Delete(copy);
            File.Copy(live, copy);
            if (File.Exists(live + "-wal"))
            {
                File.Copy(live + "-wal", copy + "-wal");
            }
        }
    }

    public void Dispose() => Database.Dispose();
}
