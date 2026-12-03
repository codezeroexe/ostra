using Microsoft.Data.Sqlite;
using Ostra.Core.Data;

namespace Ostra.Core.Tests;

public class RestoreOldBackupTests
{
    [Fact]
    public void A_version_1_backup_restores_and_is_brought_up_to_date()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ostra-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string old = Path.Combine(dir, "v1.db");
        string live = Path.Combine(dir, "live.db");
        using (var connection = new SqliteConnection($"Data Source={old};Pooling=False"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = Schema.Migrations[0] + "PRAGMA user_version = 1;";
            command.ExecuteNonQuery();
        }

        using (Books.Open(live))
        {
        }

        SqliteConnection.ClearAllPools();
        Assert.True(File.Exists(Books.Restore(old, live, new DateTime(2026, 11, 26, 10, 0, 0))));
        using Books books = Books.Open(live);
        Assert.Equal(Schema.Migrations.Length, books.Database.SchemaVersion);
    }
}
