using Microsoft.Data.Sqlite;
using Varavu.Core.Data;
using Varavu.Core.Domain;

namespace Varavu.Core.Services;

/// <summary>Key/value settings stored in the ledger file, so they travel with a backup.</summary>
public sealed class Settings
{
    public const string BooksBeginKey = "books_begin";
    public const string CashBankGroupKey = "cash_bank_group_id";
    public const string CardGroupKey = "card_group_id";

    private readonly VaravuDatabase _db;

    public Settings(VaravuDatabase db)
    {
        _db = db;
    }

    public string? Get(string key) => Get(key, null);

    internal string? Get(string key, SqliteTransaction? tx) => _db.Scalar("SELECT value FROM settings WHERE key = $k", tx, ("$k", key)) as string;

    public void Set(string key, string? value) => Set(key, value, null);

    internal void Set(string key, string? value, SqliteTransaction? tx)
    {
        if (value is null)
        {
            _db.Execute("DELETE FROM settings WHERE key = $k", tx, ("$k", key));
        }
        else
        {
            _db.Execute("INSERT INTO settings (key, value) VALUES ($k, $v) ON CONFLICT (key) DO UPDATE SET value = excluded.value", tx, ("$k", key), ("$v", value));
        }
    }

    /// <summary>
    /// The day the books start. Opening balances are "as on" this day, and nothing can be dated
    /// before it. Null means not set yet: the first financial year starts on 1 April.
    /// </summary>
    public DateOnly? BooksBegin => BooksBeginIn(null);

    internal DateOnly? BooksBeginIn(SqliteTransaction? tx) => Get(BooksBeginKey, tx) is string s ? DateInput.FromStorage(s) : null;

    public long? CashBankGroupId => long.TryParse(Get(CashBankGroupKey), out long id) ? id : null;

    public long? CardGroupId => long.TryParse(Get(CardGroupKey), out long id) ? id : null;
}
