using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Ostra.Core.Sync;

/// <summary>
/// A small HTTPS server on the home network for paired phones (SPEC §4). It speaks just enough HTTP/1.1 for
/// <see cref="SyncApi"/>: one request per connection, bodies by Content-Length only, nothing over 64 KB.
/// Requests are handled one at a time, so the API's database connection is never used from two threads.
/// </summary>
public sealed class SyncServer : IAsyncDisposable
{
    public const int MaxBodyBytes = 64 * 1024;
    public const int MaxHeadBytes = 16 * 1024;
    public const int MaxConnections = 16;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private readonly SyncApi _api;
    private readonly X509Certificate2 _certificate;
    private readonly IPAddress _bind;
    private readonly int _requestedPort;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private TcpListener? _listener;
    private Task? _loop;
    private int _open;

    public SyncServer(SyncApi api, X509Certificate2 certificate, int port, IPAddress? bind = null)
    {
        _api = api;
        _certificate = certificate;
        _requestedPort = port;
        _bind = bind ?? IPAddress.Any;
    }

    /// <summary>The port in use once started (useful when started on port 0 in tests).</summary>
    public int Port => _listener?.LocalEndpoint is IPEndPoint ep ? ep.Port : _requestedPort;

    /// <summary>Something went wrong with one request. The server keeps running.</summary>
    public event Action<string>? Error;

    /// <summary>Starts listening. Throws <see cref="SocketException"/> if the port is taken.</summary>
    public void Start()
    {
        _listener = new TcpListener(_bind, _requestedPort);
        _listener.Start();
        _loop = Task.Run(AcceptLoop);
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener?.Stop();
        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _stop.Dispose();
        _gate.Dispose();
    }

    /// <summary>The computer's addresses on the local network, for the QR code: private IPv4 first.</summary>
    public static IReadOnlyList<string> LocalAddresses()
    {
        var found = new List<IPAddress>();
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                found.AddRange(nic.GetIPProperties().UnicastAddresses
                    .Select(u => u.Address)
                    .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal)));
            }
        }
        catch (NetworkInformationException)
        {
        }

        return found.Distinct().OrderBy(a => IsPrivate(a) ? 0 : 1).Select(a => a.ToString()).ToList();
    }

    internal static bool IsPrivate(IPAddress a)
    {
        byte[] b = a.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168));
    }

    private async Task AcceptLoop()
    {
        CancellationToken ct = _stop.Token;
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            if (Interlocked.Increment(ref _open) > MaxConnections)
            {
                Interlocked.Decrement(ref _open);
                client.Dispose();
                continue;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await Serve(client, ct).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref _open);
                    client.Dispose();
                }
            });
        }
    }

    private async Task Serve(TcpClient client, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(RequestTimeout);
        CancellationToken ct = timeout.Token;
        try
        {
            await using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions
                {
                    ServerCertificate = _certificate,
                    ClientCertificateRequired = false,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                },
                ct).ConfigureAwait(false);

            (int Status, Request? Request) read = await ReadRequest(ssl, ct).ConfigureAwait(false);
            SyncResponse response;
            if (read.Request is not Request request)
            {
                response = SyncResponse.Of(read.Status, new { error = "bad request" });
            }
            else
            {
                await _gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    response = _api.Handle(request.Method, request.Path, request.Authorization, request.Body);
                }
                catch (Exception ex)
                {
                    Error?.Invoke($"{request.Method} {request.Path}: {ex.Message}");
                    response = SyncResponse.Of(500, new { error = "the computer could not handle that" });
                }
                finally
                {
                    _gate.Release();
                }
            }

            await Write(ssl, response, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or AuthenticationException or OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // A phone that went away, a probe without TLS, or a slow sender: nothing to answer.
        }
    }

    private sealed record Request(string Method, string Path, string? Authorization, string Body);

    private static async Task<(int, Request?)> ReadRequest(Stream stream, CancellationToken ct)
    {
        var head = new MemoryStream();
        byte[] buffer = new byte[4096];
        int headEnd = -1;
        while (headEnd < 0)
        {
            int n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (n == 0)
            {
                return (400, null);
            }

            head.Write(buffer, 0, n);
            headEnd = IndexOf(head.GetBuffer(), (int)head.Length, "\r\n\r\n"u8);
            if (headEnd < 0 && head.Length > MaxHeadBytes)
            {
                return (431, null);
            }
        }

        byte[] all = head.ToArray();
        string[] lines = Encoding.ASCII.GetString(all, 0, headEnd).Split("\r\n");
        string[] first = lines[0].Split(' ');
        if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            return (400, null);
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
        }

        if (headers.ContainsKey("Transfer-Encoding"))
        {
            return (411, null);
        }

        int length = 0;
        if (headers.TryGetValue("Content-Length", out string? lengthText)
            && (!int.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out length) || length > MaxBodyBytes))
        {
            return (413, null);
        }

        var body = new MemoryStream();
        int bodyStart = headEnd + 4;
        body.Write(all, bodyStart, Math.Min(all.Length - bodyStart, length));
        while (body.Length < length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length - body.Length)), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return (400, null);
            }

            body.Write(buffer, 0, n);
        }

        headers.TryGetValue("Authorization", out string? authorization);
        return (200, new Request(first[0], first[1], authorization, Encoding.UTF8.GetString(body.ToArray())));
    }

    private static async Task Write(Stream stream, SyncResponse response, CancellationToken ct)
    {
        byte[] body = Encoding.UTF8.GetBytes(response.Json);
        string head = string.Create(
            CultureInfo.InvariantCulture,
            $"HTTP/1.1 {response.Status} {Reason(response.Status)}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        410 => "Gone",
        411 => "Length Required",
        413 => "Payload Too Large",
        422 => "Unprocessable Entity",
        431 => "Request Header Fields Too Large",
        _ => "Internal Server Error",
    };

    private static int IndexOf(byte[] data, int length, ReadOnlySpan<byte> pattern) => data.AsSpan(0, length).IndexOf(pattern);
}

/// <summary>
/// Announces the server on the home network as <c>_ostra._tcp</c> with TXT <c>id=&lt;server id&gt;</c>, so a phone
/// finds the computer even after its address changes. Uses the system's <c>dns-sd</c> tool on macOS. Elsewhere it
/// does nothing and the phone falls back to the addresses in the QR code.
/// </summary>
public sealed class SyncAdvertiser : IDisposable
{
    private Process? _process;

    public bool IsAdvertising => _process is { HasExited: false };

    public bool Start(string serverId, int port)
    {
        Stop();
        if (!OperatingSystem.IsMacOS() || !File.Exists("/usr/bin/dns-sd"))
        {
            return false;
        }

        try
        {
            var info = new ProcessStartInfo("/usr/bin/dns-sd")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (string arg in new[] { "-R", "Ostra", "_ostra._tcp", "local", port.ToString(CultureInfo.InvariantCulture), "id=" + serverId })
            {
                info.ArgumentList.Add(arg);
            }

            _process = Process.Start(info);
            if (_process is not null)
            {
                _process.OutputDataReceived += (_, _) => { };
                _process.ErrorDataReceived += (_, _) => { };
                _process.BeginOutputReadLine();
                _process.BeginErrorReadLine();
            }

            return IsAdvertising;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    public void Stop()
    {
        if (_process is null)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                _process.Kill();
            }
        }
        catch (InvalidOperationException)
        {
        }

        _process.Dispose();
        _process = null;
    }

    public void Dispose() => Stop();
}
