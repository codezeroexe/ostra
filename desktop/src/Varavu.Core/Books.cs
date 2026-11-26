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
        Accounts = new ChartOfAccounts(db, Audit);
        Years = new FiscalYears(db);
        Vouchers = new Vouchers(db, Accounts, Years, Audit);
        Openings = new OpeningBalances(db, Accounts, Years, Vouchers, Audit);
        Ledger = new Ledger(db, Accounts);
        Accounts.SeedDefaults();
    }

    public VaravuDatabase Database { get; }

    public AuditLog Audit { get; }

    public ChartOfAccounts Accounts { get; }

    public FiscalYears Years { get; }

    public Vouchers Vouchers { get; }

    public OpeningBalances Openings { get; }

    public Ledger Ledger { get; }

    public IClock Clock => Database.Clock;

    /// <summary>The default location: %LOCALAPPDATA%\Varavu\varavu.db on Windows.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Varavu", "varavu.db");

    public static Books Open(string path, IClock? clock = null) => new(VaravuDatabase.Open(path, clock));

    public static Books OpenInMemory(IClock? clock = null) => new(VaravuDatabase.OpenInMemory(clock));

    public void Dispose() => Database.Dispose();
}
