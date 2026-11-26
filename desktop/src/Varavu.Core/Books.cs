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

    public IClock Clock => Database.Clock;

    /// <summary>The default location: %LOCALAPPDATA%\Varavu\varavu.db on Windows.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Varavu", "varavu.db");

    public static Books Open(string path, IClock? clock = null) => new(VaravuDatabase.Open(path, clock));

    public static Books OpenInMemory(IClock? clock = null) => new(VaravuDatabase.OpenInMemory(clock));

    /// <summary>
    /// Writes a consistent copy of the whole ledger to <paramref name="path"/> (requirements §13).
    /// The copy is an ordinary Varavu file: open it with <c>--db</c> to restore or inspect it.
    /// </summary>
    public void Backup(string path)
    {
        string full = Path.GetFullPath(path);
        if (File.Exists(full))
        {
            File.Delete(full);
        }

        Database.Execute("VACUUM INTO $p", null, ("$p", full));
    }

    public void Dispose() => Database.Dispose();
}
