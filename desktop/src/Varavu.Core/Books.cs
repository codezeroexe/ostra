using Varavu.Core.Data;
using Varavu.Core.Services;

namespace Varavu.Core;

/// <summary>One open set of books: the database and the services over it. The app creates one at startup.</summary>
public sealed class Books : IDisposable
{
    private Books(VaravuDatabase db)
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
        Accounts.SeedDefaults();
    }

    public VaravuDatabase Database { get; }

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

    public IClock Clock => Database.Clock;

    /// <summary>The default location: %LOCALAPPDATA%\Varavu\varavu.db on Windows.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Varavu", "varavu.db");

    public static Books Open(string path, IClock? clock = null) => new(VaravuDatabase.Open(path, clock));

    public static Books OpenInMemory(IClock? clock = null) => new(VaravuDatabase.OpenInMemory(clock));

    /// <summary>A dated file name for a backup in <paramref name="folder"/>, e.g. varavu-2026-11-26.db, never one that exists.</summary>
    public string SuggestBackupPath(string folder)
    {
        string day = Clock.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string path = Path.Combine(folder, $"varavu-{day}.db");
        for (int n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(folder, $"varavu-{day}-{n}.db");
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
            throw new IOException("That is the file Varavu is using now. Choose a different place for the backup.");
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

    /// <summary>Checks that a file is an intact Varavu backup this version can open. Returns null if fine, else the reason.</summary>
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
                return "That file is not a Varavu backup.";
            }

            cmd.CommandText = "PRAGMA user_version;";
            int version = Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            return version > Data.Schema.Migrations.Length
                ? "That backup was made by a newer version of Varavu. Update Varavu first."
                : null;
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return "That file is not a Varavu backup.";
        }
    }

    /// <summary>
    /// Replaces the ledger file at <paramref name="livePath"/> with a backup. The current file is kept beside it as
    /// varavu-before-restore-yyyyMMdd-HHmmss.db. Close the open <see cref="Books"/> first. Returns the path of that safety copy.
    /// </summary>
    public static string? Restore(string backupPath, string livePath, DateTime now)
    {
        string live = Path.GetFullPath(livePath);
        if (SamePath(Path.GetFullPath(backupPath), live))
        {
            throw new IOException("That is the file Varavu is using now. Choose a backup.");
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
            safety = Path.Combine(Path.GetDirectoryName(live)!, $"varavu-before-restore-{stamp}.db");
            File.Copy(live, safety, overwrite: false);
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

    public void Dispose() => Database.Dispose();
}
