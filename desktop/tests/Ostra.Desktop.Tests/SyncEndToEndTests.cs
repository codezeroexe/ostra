using System.Net.Http;
using System.Text;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Ostra.Core;
using Ostra.Core.Services;
using Xunit;

namespace Ostra.Desktop.Tests;

public class SyncEndToEndTests
{
    /// <summary>What a phone does, over real HTTPS, answered the way the running app answers it.</summary>
    [AvaloniaFact]
    public async Task A_phone_pairs_sends_many_entries_at_once_and_reads_them_back()
    {
        CancellationToken stop = TestContext.Current.CancellationToken;
        string folder = Directory.CreateTempSubdirectory("ostra-e2e").FullName;
        using Books books = Books.OpenInMemory();
        using SyncServer server = SyncServer.For(books, folder, preferredPort: 0);
        books.Phones.SetPassword("family-wifi");
        server.Start();

        using var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
        using var client = new HttpClient(handler) { BaseAddress = new Uri($"https://127.0.0.1:{server.Port}"), Timeout = TimeSpan.FromSeconds(20) };
        StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        string code = books.Phones.NewCode().Code;
        HttpResponseMessage paired = await client.PostAsync("/v1/pair",
            Json(new { pair_code = code, password = "family-wifi", device_id = "pixel", device_name = "Pixel" }), stop);
        string token = JsonDocument.Parse(await paired.Content.ReadAsStringAsync(stop)).RootElement.GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Add("Authorization", "Bearer " + token);

        HttpResponseMessage[] sent = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => client.PostAsync("/v1/entries", Json(new
        {
            schema_version = 1,
            uuid = Guid.NewGuid(),
            kind = "expense",
            payload = new { date = "2026-11-27", amount_paise = 100 + i, account_code = "5102", paid_from_code = "1001" },
        }), stop)));

        Assert.All(sent, r => Assert.True(r.IsSuccessStatusCode));
        Assert.Equal(20, books.Inbox.PendingCount);
        string snapshot = await client.GetStringAsync("/v1/snapshot", stop);
        Assert.Equal(20, JsonDocument.Parse(snapshot).RootElement.GetProperty("inbox_status").GetArrayLength());

        server.Dispose();
        Directory.Delete(folder, recursive: true);
    }
}
