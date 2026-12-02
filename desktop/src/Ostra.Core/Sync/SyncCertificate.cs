using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Ostra.Core.Sync;

/// <summary>
/// The computer's own TLS certificate for phone sync. It is self-signed: the phone trusts it only because its
/// SHA-256 came in the QR code (certificate pinning), so no certificate authority is involved.
/// The private key lives in a file beside the books, never inside them, so a backup does not carry it.
/// </summary>
public static class SyncCertificate
{
    public const string FileName = "sync-identity.pfx";

    /// <summary>Loads the certificate kept in <paramref name="folder"/>, making one the first time.</summary>
    public static X509Certificate2 LoadOrCreate(string folder)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, FileName);
        if (File.Exists(path))
        {
            try
            {
                X509Certificate2 existing = Import(File.ReadAllBytes(path));
                if (existing.HasPrivateKey && existing.NotAfter > DateTime.Now.AddDays(30))
                {
                    return existing;
                }

                existing.Dispose();
            }
            catch (CryptographicException)
            {
                // A damaged file: make a new identity. Paired phones will need pairing again.
            }
        }

        byte[] pfx = CreatePfx();
        string temp = path + ".tmp";
        File.WriteAllBytes(temp, pfx);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(temp, path, overwrite: true);
        return Import(pfx);
    }

    /// <summary>A fresh self-signed certificate (ECDSA P-256, ten years), as PFX bytes.</summary>
    public static byte[] CreatePfx()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Ostra on this computer", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        using X509Certificate2 cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        return cert.Export(X509ContentType.Pfx);
    }

    /// <summary>The pin the phone checks: SHA-256 of the certificate's DER bytes, lower-case hex.</summary>
    public static string Sha256(X509Certificate2 cert) => Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();

    /// <summary>
    /// Re-imports the PFX so the key can serve TLS: Linux takes an ephemeral key; macOS and Windows need the
    /// platform's default key storage for SslStream to use it.
    /// </summary>
    private static X509Certificate2 Import(byte[] pfx) =>
        OperatingSystem.IsLinux()
            ? X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.EphemeralKeySet)
            : X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable);
}
