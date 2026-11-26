using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Varavu.Core.Data;

/// <summary>
/// The ledger database: one SQLite file, one open connection for the life of the app
/// (a single person on a single PC). Foreign keys are on and the schema is migrated on open.
/// </summary>
public sealed class VaravuDatabase : IDisposable
{
    private readonly SqliteConnection _connection;

    private VaravuDatabase(SqliteConnection connection, IClock clock)
    {
        _connection = connection;
        Clock = clock;
    }

    public IClock Clock { get; }

    public SqliteConnection Connection => _connection;

    /// <summary>Opens (creating if needed) the database file and brings the schema up to date.</summary>
    public static VaravuDatabase Open(string path, IClock? clock = null)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir is not null)
        {
            Directory.CreateDirectory(dir);
        }

        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false };
        return OpenConnection(cs.ToString(), clock, wal: true);
    }

    /// <summary>A private in-memory database, for tests.</summary>
    public static VaravuDatabase OpenInMemory(IClock? clock = null) =>
        OpenConnection("Data Source=:memory:", clock, wal: false);

    private static VaravuDatabase OpenConnection(string connectionString, IClock? clock, bool wal)
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        var db = new VaravuDatabase(connection, clock ?? SystemClock.Instance);
        db.Execute("PRAGMA foreign_keys = ON;");
        if (wal)
        {
            db.Execute("PRAGMA journal_mode = WAL;");
        }

        db.Migrate();
        return db;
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
