using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace Ostra.Core.Sync;

/// <summary>The phone sync service as the screens see it, so they can be tested without a network.</summary>
public interface IPhoneSync
{
    bool IsRunning { get; }

    /// <summary>Why the last start failed, worded for the user; null when fine.</summary>
    string? Problem { get; }

    int Port { get; }

    /// <summary>SHA-256 of the certificate, for the QR code.</summary>
    string CertificatePin { get; }

    /// <summary>True when the phone can find the computer by name (Bonjour), not only by address.</summary>
    bool IsAdvertised { get; }

    PairingCodes Codes { get; }

    IReadOnlyList<string> Addresses();

    bool Start();

    void Stop();

    /// <summary>Raised on the server's thread when a phone sends a new entry.</summary>
    event Action<Guid>? EntryReceived;

    /// <summary>Raised on the server's thread when a phone pairs.</summary>
    event Action<string>? DevicePaired;
}

/// <summary>
/// Runs phone sync for the open books: the HTTPS server, the Bonjour record and the certificate.
/// The server uses its own connection to the books file, so it never shares the screens' connection
/// across threads; SQLite in WAL mode lets both read and write.
/// </summary>
public sealed class PhoneSync : IPhoneSync, IDisposable
{
    private readonly string _booksPath;
    private readonly string _identityFolder;
    private readonly SyncAdvertiser _advertiser = new();
    private Books? _serverBooks;
    private SyncServer? _server;
    private X509Certificate2? _certificate;

    public PhoneSync(string booksPath, string? identityFolder = null)
    {
        _booksPath = booksPath;
        _identityFolder = identityFolder ?? Path.GetDirectoryName(Path.GetFullPath(booksPath)) ?? ".";
    }

    public bool IsRunning => _server is not null;

    public string? Problem { get; private set; }

    public int Port { get; private set; }

    public bool IsAdvertised => _advertiser.IsAdvertising;

    public PairingCodes Codes { get; } = new();

    public string CertificatePin => SyncCertificate.Sha256(Certificate);

    private X509Certificate2 Certificate => _certificate ??= SyncCertificate.LoadOrCreate(_identityFolder);

    public event Action<Guid>? EntryReceived;

    public event Action<string>? DevicePaired;

    public IReadOnlyList<string> Addresses() => SyncServer.LocalAddresses();

    public bool Start()
    {
        if (IsRunning)
        {
            return true;
        }

        Problem = null;
        try
        {
            _serverBooks = Books.Open(_booksPath);
            Port = _serverBooks.Pairing.Port;
            var api = new SyncApi(_serverBooks, Codes);
            api.EntryReceived += uuid => EntryReceived?.Invoke(uuid);
            api.DevicePaired += name => DevicePaired?.Invoke(name);
            var server = new SyncServer(api, Certificate, Port);
            server.Error += message => Diagnostics.ErrorLog.Current?.Write("Phone sync", message);
            server.Start();
            _server = server;
            _advertiser.Start(_serverBooks.Pairing.ServerId, Port);
            return true;
        }
        catch (SocketException)
        {
            Problem = $"Another program is using port {Port}, so phones can't connect. Close it, or change the port, and try again.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Problem = "Phone sync could not start: " + ex.Message;
            Diagnostics.ErrorLog.Current?.Write("Phone sync start", ex);
        }

        _serverBooks?.Dispose();
        _serverBooks = null;
        return false;
    }

    public void Stop()
    {
        _advertiser.Stop();
        if (_server is not null)
        {
            _server.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _server = null;
        }

        _serverBooks?.Dispose();
        _serverBooks = null;
    }

    public void Dispose()
    {
        Stop();
        _advertiser.Dispose();
        _certificate?.Dispose();
    }
}
