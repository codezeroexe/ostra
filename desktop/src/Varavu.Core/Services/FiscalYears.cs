using Microsoft.Data.Sqlite;
using Varavu.Core.Data;
using Varavu.Core.Domain;

namespace Varavu.Core.Services;

public sealed class FiscalYearClosedException : Exception
{
    public FiscalYearClosedException(FiscalYear fy)
        : base($"Fiscal year {fy.Label} is closed. Nothing can be posted, changed or voided in it.")
    {
        Year = fy;
    }

    public FiscalYear Year { get; }
}

/// <summary>Fiscal-year rows. A year's row is created the first time anything is dated in it.</summary>
public sealed class FiscalYears
{
    private readonly VaravuDatabase _db;

    public FiscalYears(VaravuDatabase db)
    {
        _db = db;
    }

    public IReadOnlyList<FiscalYearRecord> List() =>
        _db.Query("SELECT id, label, is_closed FROM fiscal_years ORDER BY start_date", Read);

    public FiscalYearRecord? Find(FiscalYear fy) =>
        _db.Query("SELECT id, label, is_closed FROM fiscal_years WHERE label = $l", Read, null, ("$l", fy.Label)).SingleOrDefault();

    internal FiscalYearRecord? Find(FiscalYear fy, SqliteTransaction? tx) =>
        _db.Query("SELECT id, label, is_closed FROM fiscal_years WHERE label = $l", Read, tx, ("$l", fy.Label)).SingleOrDefault();

    public FiscalYearRecord Get(long id) => Get(id, null);

    internal FiscalYearRecord Get(long id, SqliteTransaction? tx) =>
        _db.Query("SELECT id, label, is_closed FROM fiscal_years WHERE id = $id", Read, tx, ("$id", id)).SingleOrDefault()
        ?? throw new MasterDataException($"Fiscal year {id} does not exist.");

    public FiscalYearRecord Ensure(FiscalYear fy) => _db.InTransaction(tx => Ensure(fy, tx));

    internal FiscalYearRecord Ensure(FiscalYear fy, SqliteTransaction tx)
    {
        FiscalYearRecord? existing = _db.Query("SELECT id, label, is_closed FROM fiscal_years WHERE label = $l", Read, tx, ("$l", fy.Label)).SingleOrDefault();
        if (existing is not null)
        {
            return existing;
        }

        string now = _db.Now();
        long id = _db.Insert(
            "INSERT INTO fiscal_years (label, start_date, end_date, is_closed, created_at, updated_at) VALUES ($l, $s, $e, 0, $now, $now)",
            tx,
            ("$l", fy.Label),
            ("$s", DateInput.ToStorage(fy.Start)),
            ("$e", DateInput.ToStorage(fy.End)),
            ("$now", now));
        return new FiscalYearRecord(id, fy, false);
    }

    private static FiscalYearRecord Read(SqliteDataReader r)
    {
        FiscalYear.TryParseLabel(r.GetString(1), out FiscalYear fy);
        return new FiscalYearRecord(r.GetInt64(0), fy, r.GetInt64(2) == 1);
    }
}
