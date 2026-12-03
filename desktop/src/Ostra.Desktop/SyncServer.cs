using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Avalonia.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ostra.Core;
using Ostra.Core.Services;
using Ostra.ViewModels;

namespace Ostra.Desktop;

/// <summary>
/// The HTTPS listener for phone sync (docs/SPEC.md §4). It only moves bytes: every request is answered by
/// <paramref name="handle"/>, which the app runs on the UI thread because the books have a single connection.
/// </summary>
/// <param name="handle">Method, path, bearer token and body to a response.</param>
/// <param name="folder">Where the certificate and its private key are kept.</param>
/// <param name="serverId">Names the books on the network (mDNS). Null does not announce, for tests.</param>
public sealed class SyncServer(Func<string, string, string?, string, Task<SyncResponse>> handle, string folder, int preferredPort = 47615, Func<string>? serverId = null)
    : IPhoneServer, IDisposable
{
    /// <summary>The app's listener: answers on the UI thread, because the books have a single database connection.</summary>
    public static SyncServer For(Books books, string folder, int preferredPort = 47615) =>
        new(
            (method, path, bearer, body) => Dispatcher.UIThread.InvokeAsync(
                () => SyncApi.Handle(books, Environment.MachineName, method, path, bearer, body)).GetTask(),
            folder,
            preferredPort,
            preferredPort == 0 ? null : () => books.Phones.ServerId);

    private WebApplication? _app;
    private string? _fingerprint;
    private MdnsAdvertiser? _mdns;

    public bool IsListening => _app is not null;

    public int Port { get; private set; }

    public string Fingerprint => _fingerprint ?? string.Empty;

    public IReadOnlyList<string> Hosts => Interfaces()
        .OrderByDescending(i => i.HasGateway)
        .Where(i => i.Address.AddressFamily == AddressFamily.InterNetwork && LanAddress.IsPrivate(i.Address) && !i.IsVirtual)
        .Select(i => i.Address.ToString())
        .Distinct()
        .ToList();

    public void Start()
    {
        if (_app is not null)
        {
            return;
        }

        X509Certificate2 certificate = LoadCertificate();
        _fingerprint = Convert.ToHexString(SHA256.HashData(certificate.RawData)).ToLowerInvariant();
        // Off the UI thread, so waiting here cannot deadlock.
        _app = Task.Run(async () =>
        {
            try
            {
                return await Listen(certificate, preferredPort);
            }
            catch (IOException)
            {
                return await Listen(certificate, 0);
            }
        }).GetAwaiter().GetResult();
        string address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        Port = int.Parse(address[(address.LastIndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        if (serverId is not null)
        {
            try
            {
                _mdns = new MdnsAdvertiser(new Mdns(serverId(), Port), () => Hosts.Select(IPAddress.Parse).ToList());
            }
            catch (SocketException)
            {
                // Not announced; the QR code's addresses still work.
            }
        }
    }

    public void Dispose()
    {
        _mdns?.Dispose();
        _mdns = null;
        if (_app is { } app)
        {
            _app = null;
            Task.Run(async () =>
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await app.StopAsync(limit.Token);
                await app.DisposeAsync();
            }).GetAwaiter().GetResult();
        }
    }

    private async Task<WebApplication> Listen(X509Certificate2 certificate, int port)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = folder });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = SyncApi.MaxBodyBytes;
            options.Limits.MaxConcurrentConnections = 20;
            options.ListenAnyIP(port, listen =>
            {
                // Callers outside the home network are dropped before TLS or any request is read.
                listen.Use(next => connection =>
                    connection.RemoteEndPoint is IPEndPoint remote && LanAddress.IsAllowed(remote.Address, Interfaces().Select(i => (i.Address, i.Prefix)))
                        ? next(connection)
                        : Task.CompletedTask);
                listen.UseHttps(certificate);
            });
        });
        WebApplication app = builder.Build();
        app.Run(Answer);
        try
        {
            await app.StartAsync();
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }

        return app;
    }

    private async Task Answer(HttpContext context)
    {
        SyncResponse response;
        try
        {
            string? body = await ReadBody(context.Request);
            if (body is null)
            {
                response = new SyncResponse(413, """{"reason":"Too large."}""");
            }
            else
            {
                string? header = context.Request.Headers.Authorization;
                string? bearer = header is not null && header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..].Trim() : null;
                response = await handle(context.Request.Method, context.Request.Path.Value ?? string.Empty, bearer, body);
            }
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException e)
        {
            response = new SyncResponse(e.StatusCode, """{"reason":"Bad request."}""");
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "sync");
            // The phone keeps the entry and tries again. Nothing about the books goes back to it.
            response = new SyncResponse(500, """{"reason":"The computer could not do that."}""");
        }

        context.Response.StatusCode = response.Status;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(response.Body);
    }

    private static async Task<string?> ReadBody(HttpRequest request)
    {
        if (request.ContentLength > SyncApi.MaxBodyBytes)
        {
            return null;
        }

        var buffer = new byte[SyncApi.MaxBodyBytes + 1];
        int length = 0;
        int read;
        while (length < buffer.Length && (read = await request.Body.ReadAsync(buffer.AsMemory(length))) > 0)
        {
            length += read;
        }

        return length > SyncApi.MaxBodyBytes ? null : Encoding.UTF8.GetString(buffer, 0, length);
    }

    // Made once. Paired phones remember its fingerprint, so it is never replaced while the file exists.
    private X509Certificate2 LoadCertificate()
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "sync-cert.pfx");
        if (!File.Exists(path))
        {
            using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=Ostra", key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
            using X509Certificate2 made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using var file = new FileStream(path, options);
            file.Write(made.Export(X509ContentType.Pfx));
        }

        if (OperatingSystem.IsWindows())
        {
            OwnerOnly(path);
        }

        return X509CertificateLoader.LoadPkcs12FromFile(path, null);
    }

    // The file holds the private key. A failure is logged; phone sync still starts.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void OwnerOnly(string path)
    {
        try
        {
            using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
            var security = new System.Security.AccessControl.FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                me.User!, System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(security);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SystemException)
        {
            CrashLog.Write(ex, "certificate");
        }
    }

    private static IEnumerable<(IPAddress Address, int Prefix, bool HasGateway, bool IsVirtual)> Interfaces() =>
        from n in NetworkInterface.GetAllNetworkInterfaces()
        where n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
        let properties = n.GetIPProperties()
        let gateway = properties.GatewayAddresses.Any()
        let virtualAdapter = new[] { "vEthernet", "Hyper-V", "WSL", "Docker", "VirtualBox", "VMware", "utun", "bridge" }
            .Any(v => n.Name.Contains(v, StringComparison.OrdinalIgnoreCase) || n.Description.Contains(v, StringComparison.OrdinalIgnoreCase))
        from a in properties.UnicastAddresses
        select (a.Address, a.PrefixLength, gateway, virtualAdapter);
}
