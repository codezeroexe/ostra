using System.Text.Json;
using Microsoft.Data.Sqlite;
using Varavu.Core.Data;

namespace Varavu.Core.Services;

public sealed record AuditEntry(long Id, string Entity, long EntityId, string Action, string? BeforeJson, string? AfterJson, long? UserId, string At);

/// <summary>Every change to masters, vouchers and opening balances writes one row here, in the same transaction.</summary>
public sealed class AuditLog
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly VaravuDatabase _db;

    public AuditLog(VaravuDatabase db)
    {
        _db = db;
    }

    /// <summary>The signed-in user, once users exist. Phase 1 is single-user, so this stays null.</summary>
    public long? CurrentUserId { get; set; }

    internal void Write(SqliteTransaction tx, string entity, long entityId, string action, object? before, object? after)
    {
        _db.Execute(
            "INSERT INTO audit_log (entity, entity_id, action, before_json, after_json, user_id, at) VALUES ($e, $id, $a, $b, $af, $u, $at)",
            tx,
            ("$e", entity),
            ("$id", entityId),
            ("$a", action),
            ("$b", before is null ? null : JsonSerializer.Serialize(before, JsonOptions)),
            ("$af", after is null ? null : JsonSerializer.Serialize(after, JsonOptions)),
            ("$u", CurrentUserId),
            ("$at", _db.Now()));
    }

    public IReadOnlyList<AuditEntry> List(string? entity = null, long? entityId = null) =>
        _db.Query(
            "SELECT id, entity, entity_id, action, before_json, after_json, user_id, at FROM audit_log " +
            "WHERE ($e IS NULL OR entity = $e) AND ($id IS NULL OR entity_id = $id) ORDER BY id",
            r => new AuditEntry(
                r.GetInt64(0),
                r.GetString(1),
                r.GetInt64(2),
                r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5),
                r.IsDBNull(6) ? null : r.GetInt64(6),
                r.GetString(7)),
            null,
            ("$e", entity),
            ("$id", entityId));
}
