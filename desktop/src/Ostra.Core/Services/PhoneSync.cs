using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ostra.Core.Data;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

public sealed record PairCode(string Code, DateTime ExpiresUtc);

/// <summary>The answer to a pairing request: HTTP status, and the new device token when it is 200.</summary>
public sealed record PairResult(int Status, string? Token);

public sealed record PhoneDevice(long Id, string DeviceId, string Name, DateTime? LastSeenUtc);

/// <summary>
/// Who may send entries (docs/SPEC.md §4): the sync password, one-time pairing codes and device tokens.
/// Only hashes are stored. A pairing code lives in memory, works once and expires after five minutes.
/// </summary>
public sealed class PhoneSync
{
    public static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(5);
    private const int WrongTries = 5;
    private const string PasswordKey = "sync_password_hash";
    private const string ServerKey = "server_id";

    private readonly OstraDatabase _db;
    private readonly Settings _settings;
    private readonly AuditLog _audit;
    private PairCode? _code;
    private int _wrong;

    public PhoneSync(OstraDatabase db, Settings settings, AuditLog audit)
    {
        _db = db;
        _settings = settings;
        _audit = audit;
    }

    /// <summary>Names this set of books to paired phones. Made the first time it is asked for.</summary>
    public string ServerId
    {
        get
        {
            if (_settings.Get(ServerKey) is not string id)
            {
                id = Guid.NewGuid().ToString();
                _settings.Set(ServerKey, id);
            }

            return id;
        }
    }

    public bool HasPassword => _settings.Get(PasswordKey) is not null;

    /// <summary>The unused, unexpired pairing code, if there is one.</summary>
    public PairCode? CurrentCode => _code is { } c && _db.Clock.UtcNow < c.ExpiresUtc ? c : null;

    public void SetPassword(string password)
    {
        password = password.Trim();
        if (password.Length < 6)
        {
            throw new MasterDataException("Use at least 6 characters for the sync password.");
        }

        bool had = HasPassword;
        _db.InTransaction(tx =>
        {
            _settings.Set(PasswordKey, SecretHash.Make(password), tx);
            _audit.Write(tx, "settings", 0, had ? "sync_password_change" : "sync_password_set", null, new { SyncPassword = "set" });
        });
        _code = null;
    }

    public PairCode NewCode()
    {
        if (!HasPassword)
        {
            throw new MasterDataException("Set a sync password first.");
        }

        _wrong = 0;
        return _code = new PairCode(RandomText(16), _db.Clock.UtcNow + CodeLife);
    }

    public PairResult Pair(string code, string password, string deviceId, string deviceName)
    {
        if (CurrentCode is not { } current || !Same(current.Code, code))
        {
            return new PairResult(410, null);
        }

        if (!SecretHash.Matches(_settings.Get(PasswordKey), password.Trim()))
        {
            if (++_wrong >= WrongTries)
            {
                _code = null;
                return new PairResult(410, null);
            }

            return new PairResult(403, null);
        }

        string token = RandomText(32);
        string name = Clip(deviceName, 60, "Phone");
        string id = Clip(deviceId, 100, "phone");
        string now = _db.Now();
        _db.InTransaction(tx =>
        {
            long row = Convert.ToInt64(
                _db.Scalar(
                    "INSERT INTO sync_devices (device_id, name, token_hash, last_seen, created_at, updated_at) VALUES ($d, $n, $t, $now, $now, $now) " +
                    "ON CONFLICT (device_id) DO UPDATE SET name = $n, token_hash = $t, last_seen = $now, revoked_at = NULL, updated_at = $now RETURNING id",
                    tx,
                    ("$d", id),
                    ("$n", name),
                    ("$t", TokenHash(token)),
                    ("$now", now)),
                CultureInfo.InvariantCulture);
            _audit.Write(tx, "sync_devices", row, "pair", null, new { Name = name });
        });
        _code = null;
        return new PairResult(200, token);
    }

    /// <summary>The device id a token belongs to, or null. Notes the time the phone was seen.</summary>
    public string? Authorize(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        return _db.Scalar(
            "UPDATE sync_devices SET last_seen = $now WHERE token_hash = $t AND revoked_at IS NULL RETURNING device_id",
            null,
            ("$now", _db.Now()),
            ("$t", TokenHash(token))) as string;
    }

    /// <summary>Paired phones that can still send, the most recently seen first.</summary>
    public IReadOnlyList<PhoneDevice> Devices() =>
        _db.Query(
            "SELECT id, device_id, name, last_seen FROM sync_devices WHERE revoked_at IS NULL ORDER BY last_seen DESC",
            r => new PhoneDevice(
                r.GetInt64(0),
                r.GetString(1),
                r.GetString(2),
                r.IsDBNull(3) ? null : DateTime.Parse(r.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)));

    public void Revoke(long id)
    {
        if (Devices().FirstOrDefault(d => d.Id == id) is not { } device)
        {
            return;
        }

        _db.InTransaction(tx =>
        {
            _db.Execute("UPDATE sync_devices SET revoked_at = $now, updated_at = $now WHERE id = $id", tx, ("$now", _db.Now()), ("$id", id));
            _audit.Write(tx, "sync_devices", id, "revoke", new { device.Name }, null);
        });
    }

    private static string Clip(string? text, int length, string fallback)
    {
        text = text?.Trim() ?? string.Empty;
        return text.Length == 0 ? fallback : text.Length <= length ? text : text[..length];
    }

    private static string RandomText(int bytes) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string TokenHash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
