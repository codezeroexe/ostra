using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Ostra.Core.Data;

/// <summary>
/// The ledger database: one SQLite file, one open connection for the life of the app
/// (a single person on a single PC). Foreign keys are on and the schema is migrated on open.
/// </summary>
public sealed class OstraDatabase : IDisposable
{
    private readonly SqliteConnection _connection;

    private OstraDatabase(SqliteConnection connection, IClock clock)
    {
        _connection = connection;
        Clock = clock;
    }

    public IClock Clock { get; }

    public SqliteConnection Connection => _connection;

    /// <summary>Opens (creating if needed) the database file and brings the schema up to date.</summary>
    public static OstraDatabase Open(string path, IClock? clock = null)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir is not null)
        {
            Directory.CreateDirectory(dir);
        }

        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false };
        return OpenConnection(cs.ToString(), clock, wal: true, upgradeCopyFolder: dir);
    }

    /// <summary>A private in-memory database, for tests.</summary>
    public static OstraDatabase OpenInMemory(IClock? clock = null) =>
        OpenConnection("Data Source=:memory:", clock, wal: false);

    private static OstraDatabase OpenConnection(string connectionString, IClock? clock, bool wal, string? upgradeCopyFolder = null)
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        var db = new OstraDatabase(connection, clock ?? SystemClock.Instance);
        try
        {
            db.Execute("PRAGMA foreign_keys = ON;");
            if (wal)
            {
                db.Execute("PRAGMA journal_mode = WAL;");
            }

            int version = db.SchemaVersion;
            if (upgradeCopyFolder is not null && version > 0 && version < Schema.Migrations.Length)
            {
                db.CopyBeforeUpgrade(upgradeCopyFolder, version);
            }

            db.Migrate();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Keeps a copy of books made by an older version before their schema is upgraded, as
    /// ostra-before-upgrade-v{version}-{yyyyMMdd-HHmmss}.db beside them, so a failed or unwanted upgrade can be undone.
    /// </summary>
    private void CopyBeforeUpgrade(string folder, int version)
    {
        string stamp = Clock.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string path = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"ostra-before-upgrade-v{version}-{stamp}.db"));
        if (!File.Exists(path))
        {
            Execute("VACUUM INTO $p", null, ("$p", path));
        }
    }

    public int SchemaVersion => Convert.ToInt32(Scalar("PRAGMA user_version;"), CultureInfo.InvariantCulture);

    private void Migrate()
    {
        int version = SchemaVersion;
        for (int i = version; i < Schema.Migrations.Length; i++)
        {
            using SqliteTransaction tx = _connection.BeginTransaction();
            Execute(Schema.Migrations[i], tx);
            Execute(string.Create(CultureInfo.InvariantCulture, $"PRAGMA user_version = {i + 1};"), tx);
            tx.Commit();
        }
    }

    /// <summary>Runs <paramref name="work"/> in one transaction; rolls back if it throws.</summary>
    public T InTransaction<T>(Func<SqliteTransaction, T> work)
    {
        using SqliteTransaction tx = _connection.BeginTransaction();
        T result = work(tx);
        tx.Commit();
        return result;
    }

    public void InTransaction(Action<SqliteTransaction> work) =>
        InTransaction(tx =>
        {
            work(tx);
            return 0;
        });

    public SqliteCommand Command(string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] parameters)
    {
        SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach ((string name, object? value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return cmd;
    }

    public int Execute(string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand cmd = Command(sql, tx, parameters);
        return cmd.ExecuteNonQuery();
    }

    public object? Scalar(string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand cmd = Command(sql, tx, parameters);
        object? value = cmd.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    public long Insert(string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand cmd = Command(sql + "; SELECT last_insert_rowid();", tx, parameters);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, SqliteTransaction? tx = null, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand cmd = Command(sql, tx, parameters);
        using SqliteDataReader reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
        {
            list.Add(map(reader));
        }

        return list;
    }

    public string Now() => Clock.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    public void Dispose() => _connection.Dispose();
}
