using System.Security.Cryptography;
using Ostra.Core.Data;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

/// <summary>
/// The optional PIN for the one person using Ostra. It locks the screen only: the books file is not encrypted.
/// Stored as a salted PBKDF2 hash in settings, so it travels with a backup. The PIN itself is never kept.
/// </summary>
public sealed class PinLock
{
    private const string Key = "pin_hash";
    private const int Iterations = 200_000;

    private readonly OstraDatabase _db;
    private readonly Settings _settings;
    private readonly AuditLog _audit;

    public PinLock(OstraDatabase db, Settings settings, AuditLog audit)
    {
        _db = db;
        _settings = settings;
        _audit = audit;
    }

    public bool IsSet => _settings.Get(Key) is not null;

    public bool Verify(string pin)
    {
        string[]? parts = _settings.Get(Key)?.Split('$');
        if (parts is not { Length: 4 } || !int.TryParse(parts[1], out int iterations))
        {
            return false;
        }

        byte[] expected = Convert.FromBase64String(parts[3]);
        byte[] actual = Hash(pin.Trim(), Convert.FromBase64String(parts[2]), iterations, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Turns the lock on, or changes the PIN. <paramref name="current"/> is required when a PIN exists.</summary>
    public void Set(string current, string pin)
    {
        bool had = IsSet;
        RequireCurrent(current);
        pin = pin.Trim();
        if (pin.Length is < 4 or > 8 || !pin.All(char.IsAsciiDigit))
        {
            throw new MasterDataException("A PIN is 4 to 8 digits.");
        }

        byte[] salt = RandomNumberGenerator.GetBytes(16);
        string stored = $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(Hash(pin, salt, Iterations, 32))}";
        Store(stored, had ? "pin_change" : "pin_on", had ? "on" : "off", "on");
    }

    public void Remove(string current)
    {
        if (!IsSet)
        {
            return;
        }

        RequireCurrent(current);
        Store(null, "pin_off", "on", "off");
    }

    private void RequireCurrent(string current)
    {
        if (IsSet && !Verify(current))
        {
            throw new MasterDataException("The current PIN is not right.");
        }
    }

    // The audit row records only that the lock changed, never the hash or salt.
    private void Store(string? value, string action, string before, string after) =>
        _db.InTransaction(tx =>
        {
            _settings.Set(Key, value, tx);
            _audit.Write(tx, "settings", 0, action, new { PinLock = before }, new { PinLock = after });
        });

    private static byte[] Hash(string pin, byte[] salt, int iterations, int length) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, length);
}
