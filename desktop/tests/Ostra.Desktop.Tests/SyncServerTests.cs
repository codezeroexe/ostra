using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Ostra.Core.Services;
using Xunit;

namespace Ostra.Desktop.Tests;

public class SyncServerTests
{
    [Fact]
    public async Task Serves_https_with_the_advertised_certificate_and_limits_the_body()
    {
        CancellationToken stop = TestContext.Current.CancellationToken;
        string folder = Directory.CreateTempSubdirectory("ostra-sync").FullName;
        try
        {
            using var server = new SyncServer(
                (method, path, bearer, body) => Task.FromResult(new SyncResponse(200, $"{method} {path} {bearer} {body}")), folder, preferredPort: 0);
            server.Start();

            string? seen = null;
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
                {
                    seen = Convert.ToHexString(SHA256.HashData(certificate!.RawData)).ToLowerInvariant();
                    return true;
                },
            };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"https://127.0.0.1:{server.Port}") };
            client.DefaultRequestHeaders.Add("Authorization", "Bearer abc");

            HttpResponseMessage ok = await client.PostAsync("/v1/entries", new StringContent("{}", Encoding.UTF8, "application/json"), stop);
            Assert.Equal("POST /v1/entries abc {}", await ok.Content.ReadAsStringAsync(stop));
            Assert.Equal(server.Fingerprint, seen);

            HttpResponseMessage large = await client.PostAsync("/v1/entries", new StringContent(new string('x', SyncApi.MaxBodyBytes + 1)), stop);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);

            string pfx = Path.Combine(folder, "sync-cert.pfx");
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(pfx));
            }

            // The same certificate after a restart, so a paired phone still trusts the computer.
            string first = server.Fingerprint;
            server.Dispose();
            server.Start();
            Assert.Equal(first, server.Fingerprint);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
