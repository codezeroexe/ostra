using Microsoft.Data.Sqlite;
using Ostra.Core.Data;

namespace Ostra.Core.Tests;

/// <summary>The copies kept before a restore and before a schema upgrade.</summary>
public sealed class SafetyCopyTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0);
    private readonly string _folder = Directory.CreateTempSubdirectory("ostra-safety").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Restore_safety_copy_keeps_what_was_only_in_the_journal()
    {
        string backup = Path.Combine(_folder, "backup.db");
        using (Books b = Books.Open(Path.Combine(_folder, "source.db")))
        {
            b.Backup(backup);
        }

        // Copied while still open: what a crash leaves behind, with the newest write only in -wal.
        string live = Path.Combine(_folder, "live.db");
        using (Books b = Books.Open(Path.Combine(_folder, "open.db")))
        {
            b.Database.Execute("CREATE TABLE marker (x); INSERT INTO marker VALUES (1);");
            File.Copy(Path.Combine(_folder, "open.db"), live);
            File.Copy(Path.Combine(_folder, "open.db-wal"), live + "-wal");
        }

        string safety = Books.Restore(backup, live, Now)!;

        Assert.Equal(1, Count(safety, "marker"));
    }

    [Fact]
    public void Restore_over_a_damaged_file_still_keeps_it()
    {
        string backup = Path.Combine(_folder, "backup.db");
        using (Books b = Books.Open(Path.Combine(_folder, "source.db")))
        {
            b.Backup(backup);
        }

        string live = Path.Combine(_folder, "live.db");
        File.WriteAllText(live, "not a database, but the only copy of something");

        string safety = Books.Restore(backup, live, Now)!;

        Assert.Equal("not a database, but the only copy of something", File.ReadAllText(safety));
        Assert.Null(Books.CheckBackup(live));
    }

    [Fact]
    public void Books_from_an_older_version_are_copied_before_the_upgrade()
    {
        string path = Path.Combine(_folder, "old.db");
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = Schema.Migrations[0] + "PRAGMA user_version = 1;";
            command.ExecuteNonQuery();
        }

        Books.Open(path).Dispose();
        Books.Open(path).Dispose();

        string copy = Assert.Single(Directory.GetFiles(_folder, "ostra-before-upgrade-v1-*.db"));
        using var old = new SqliteConnection($"Data Source={copy};Mode=ReadOnly;Pooling=False");
        old.Open();
        using SqliteCommand version = old.CreateCommand();
        version.CommandText = "PRAGMA user_version;";
        Assert.Equal(1L, version.ExecuteScalar());
    }

    [Fact]
    public void New_books_get_no_upgrade_copy()
    {
        Books.Open(Path.Combine(_folder, "new.db")).Dispose();

        Assert.Empty(Directory.GetFiles(_folder, "ostra-before-upgrade-*"));
    }

    private static long Count(string path, string table)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table}";
        return (long)command.ExecuteScalar()!;
    }
}
