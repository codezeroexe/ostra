using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Ostra.Core.Data;
using Ostra.Core.Services;

namespace Ostra.Core.Sync;

public sealed record PairedDevice(long Id, string DeviceId, string Name, string PairedAt, string? LastSeenAt);

/// <summary>Why a phone could not pair, as the phone needs to tell its user.</summary>
public enum PairFailure
{
    /// <summary>The code from the QR is unknown, used or older than <see cref="PairingCodes.Lifetime"/> (HTTP 410).</summary>
    CodeGone,

    /// <summary>The Ostra password did not match (HTTP 403).</summary>
    WrongPassword,

    /// <summary>No sync password is set on this computer yet (HTTP 410: the phone should be shown a new code).</summary>
    NoPassword,
}

/// <summary>
/// Pairing a phone (SPEC §4): the computer shows a one-time code in a QR, the phone sends it back with the Ostra
/// password, and gets a token it sends with every later request. Only a SHA-256 of the token is kept here.
/// </summary>
public sealed class SyncPairing
{
    public const string ServerIdKey = "sync_server_id";
    public const string PasswordKey = "sync_password";
    public const string PortKey = "sync_port";
    public const string EnabledKey = "sync_enabled";
    public const int DefaultPort = 47823;
    public const int MinPasswordLength = 6;

    private const int Iterations = 210_000;

    private readonly OstraDatabase _db;
    private readonly Settings _settings;
    private readonly AuditLog _audit;

    public SyncPairing(OstraDatabase db, Settings settings, AuditLog audit)
    {
        _db = db;
        _settings = settings;
        _audit = audit;
    }

    /// <summary>This computer's id in the QR and in its Bonjour record. Made once, kept with the books.</summary>
    public string ServerId
    {
        get
        {
            if (_settings.Get(ServerIdKey) is { Length: > 0 } id)
            {
                return id;
            }

            string made = Guid.NewGuid().ToString("N");
            _settings.Set(ServerIdKey, made);
            return made;
        }
    }

    /// <summary>The port the phone connects to. Kept, so a phone paired once finds the computer again.</summary>
    public int Port
    {
        get => int.TryParse(_settings.Get(PortKey), NumberStyles.None, CultureInfo.InvariantCulture, out int p) && p is > 1024 and < 65536 ? p : DefaultPort;
        set => _settings.Set(PortKey, value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Whether phone sync should start when Ostra opens.</summary>
    public bool Enabled
    {
        get => _settings.Get(EnabledKey) == "1";
        set => _settings.Set(EnabledKey, value ? "1" : null);
    }

    public bool HasPassword => _settings.Get(PasswordKey) is { Length: > 0 };

    /// <summary>Sets the password a phone must give once, when it pairs. Phones already paired stay paired.</summary>
    public void SetPassword(string password)
    {
        if (password is null || password.Length < MinPasswordLength)
        {
            throw new MasterDataException($"Use at least {MinPasswordLength} characters.");
        }

        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
        string stored = string.Create(CultureInfo.InvariantCulture, $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
        _db.InTransaction(tx =>
        {
            _settings.Set(PasswordKey, stored, tx);
            _audit.Write(tx, "settings", 0, "sync_password", null, new { changed = true });
        });
    }

    public bool CheckPassword(string password)
    {
        string[] parts = (_settings.Get(PasswordKey) ?? string.Empty).Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int iterations))
        {
            return false;
        }

        byte[] salt = Convert.FromBase64String(parts[2]);
        byte[] expected = Convert.FromBase64String(parts[3]);
        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password ?? string.Empty), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>
    /// Pairs a phone. On success returns the token the phone keeps; a phone that pairs again gets a new token
    /// and its old one stops working.
    /// </summary>
    public string? Pair(PairingCodes codes, string code, string password, string deviceId, string deviceName, out PairFailure failure)
    {
        failure = default;
        if (!HasPassword)
        {
            failure = PairFailure.NoPassword;
            return null;
        }

        if (!codes.IsLive(code))
        {
            failure = PairFailure.CodeGone;
            return null;
        }

        if (!CheckPassword(password))
        {
            codes.CountWrongPassword(code);
            failure = PairFailure.WrongPassword;
            return null;
        }

        if (!codes.TryUse(code))
        {
            failure = PairFailure.CodeGone;
            return null;
        }

        deviceId = Clip(deviceId.Trim(), 80);
        deviceName = Clip(deviceName.Trim(), 80);
        if (deviceId.Length == 0)
        {
            deviceId = "phone-" + Guid.NewGuid().ToString("N")[..8];
        }

        string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        _db.InTransaction(tx =>
        {
            string now = _db.Now();
            long id = Convert.ToInt64(
                _db.Scalar(
                    "INSERT INTO sync_devices (device_id, name, token_hash, paired_at) VALUES ($d, $n, $h, $now) " +
                    "ON CONFLICT (device_id) DO UPDATE SET name = excluded.name, token_hash = excluded.token_hash, paired_at = excluded.paired_at RETURNING id",
                    tx,
                    ("$d", deviceId),
                    ("$n", deviceName.Length > 0 ? deviceName : deviceId),
                    ("$h", HashToken(token)),
                    ("$now", now)),
                CultureInfo.InvariantCulture);
            _audit.Write(tx, "sync_devices", id, "pair", null, new { device = deviceId, name = deviceName });
        });
        return token;
    }

    /// <summary>The paired phone a token belongs to, or null. Notes when it was last seen.</summary>
    public PairedDevice? Authenticate(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        PairedDevice? device = _db.Query(
            "SELECT id, device_id, name, paired_at, last_seen_at FROM sync_devices WHERE token_hash = $h",
            Map,
            null,
            ("$h", HashToken(token))).SingleOrDefault();
        if (device is not null)
        {
            _db.Execute("UPDATE sync_devices SET last_seen_at = $now WHERE id = $id", null, ("$now", _db.Now()), ("$id", device.Id));
        }

        return device;
    }

    public IReadOnlyList<PairedDevice> Devices() =>
        _db.Query("SELECT id, device_id, name, paired_at, last_seen_at FROM sync_devices ORDER BY paired_at", Map);

    /// <summary>Unpairs a phone. Its token stops working at once; what it already sent stays in the inbox.</summary>
    public void Remove(long id) =>
        _db.InTransaction(tx =>
        {
            PairedDevice? device = _db.Query("SELECT id, device_id, name, paired_at, last_seen_at FROM sync_devices WHERE id = $id", Map, tx, ("$id", id)).SingleOrDefault();
            if (device is null)
            {
                return;
            }

            _db.Execute("DELETE FROM sync_devices WHERE id = $id", tx, ("$id", id));
            _audit.Write(tx, "sync_devices", id, "unpair", new { device = device.DeviceId, name = device.Name }, null);
        });

    internal static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static PairedDevice Map(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4));

    private static string Clip(string text, int length) => text.Length <= length ? text : text[..length];
}

/// <summary>
/// One-time pairing codes, kept in memory only and shared by the screen that shows them and the server that
/// checks them. A code lives <see cref="Lifetime"/>, works once, and dies after <see cref="MaxWrongPasswords"/> wrong passwords.
/// </summary>
public sealed class PairingCodes
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    public const int MaxWrongPasswords = 5;

    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private readonly object _gate = new();
    private readonly Dictionary<string, (DateTime Expires, int Wrong)> _codes = new(StringComparer.Ordinal);
    private readonly Func<DateTime> _utcNow;

    public PairingCodes(Func<DateTime>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>A new code. Older codes stay valid until they expire, so a second phone can pair from the same screen.</summary>
    public string Create()
    {
        string code = string.Create(10, 0, (span, _) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            }
        });
        lock (_gate)
        {
            Prune();
            _codes[code] = (_utcNow() + Lifetime, 0);
        }

        return code;
    }

    public bool IsLive(string code)
    {
        lock (_gate)
        {
            Prune();
            return code is not null && _codes.ContainsKey(code);
        }
    }

    internal void CountWrongPassword(string code)
    {
        lock (_gate)
        {
            if (_codes.TryGetValue(code, out var entry))
            {
                if (entry.Wrong + 1 >= MaxWrongPasswords)
                {
                    _codes.Remove(code);
                }
                else
                {
                    _codes[code] = (entry.Expires, entry.Wrong + 1);
                }
            }
        }
    }

    internal bool TryUse(string code)
    {
        lock (_gate)
        {
            Prune();
            return _codes.Remove(code);
        }
    }

    /// <summary>Forgets every code, e.g. when the pairing screen closes.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _codes.Clear();
        }
    }

    private void Prune()
    {
        DateTime now = _utcNow();
        foreach (string stale in _codes.Where(c => c.Value.Expires <= now).Select(c => c.Key).ToList())
        {
            _codes.Remove(stale);
        }
    }
}
