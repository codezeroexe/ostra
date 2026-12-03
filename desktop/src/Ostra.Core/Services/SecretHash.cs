using System.Security.Cryptography;

namespace Ostra.Core.Services;

/// <summary>Salted PBKDF2 hashes for the PIN and the sync password. The secret itself is never kept.</summary>
internal static class SecretHash
{
    private const int Iterations = 200_000;

    public static string Make(string secret)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(Hash(secret, salt, Iterations, 32))}";
    }

    public static bool Matches(string? stored, string secret)
    {
        string[]? parts = stored?.Split('$');
        if (parts is not { Length: 4 } || !int.TryParse(parts[1], out int iterations))
        {
            return false;
        }

        byte[] expected = Convert.FromBase64String(parts[3]);
        byte[] actual = Hash(secret, Convert.FromBase64String(parts[2]), iterations, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static byte[] Hash(string secret, byte[] salt, int iterations, int length) =>
        Rfc2898DeriveBytes.Pbkdf2(secret, salt, iterations, HashAlgorithmName.SHA256, length);
}
