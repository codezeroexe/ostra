using System.Text.Json;

namespace Ostra.Core.Sync;

/// <summary>An HTTP answer: status code and a JSON body.</summary>
public sealed record SyncResponse(int Status, string Json)
{
    internal static SyncResponse Of(int status, object body) => new(status, JsonSerializer.Serialize(body));
}

/// <summary>
/// The three calls a phone makes (SPEC §4), apart from the transport so they can be tested on their own:
/// <list type="bullet">
/// <item><c>POST /v1/pair</c> with the QR's code and the password: 200 with a token, 403 wrong password, 410 code gone.</item>
/// <item><c>GET /v1/snapshot</c>: 200 with the snapshot, 401 when the token is not (or no longer) paired.</item>
/// <item><c>POST /v1/entries</c>: 200 <c>received</c> or <c>duplicate</c>, 422 with a reason, 401.</item>
/// </list>
/// Not thread-safe: the server sends one request at a time.
/// </summary>
public sealed class SyncApi
{
    private readonly Books _books;
    private readonly PairingCodes _codes;

    public SyncApi(Books books, PairingCodes codes)
    {
        _books = books;
        _codes = codes;
    }

    /// <summary>Raised after an entry is stored, with its uuid.</summary>
    public event Action<Guid>? EntryReceived;

    /// <summary>Raised after a phone pairs, with its name.</summary>
    public event Action<string>? DevicePaired;

    public SyncResponse Handle(string method, string path, string? authorization, string body)
    {
        string route = path.Split('?')[0].TrimEnd('/');
        return (method, route) switch
        {
            ("POST", "/v1/pair") => Pair(body),
            ("GET", "/v1/snapshot") => Authorised(authorization, device => new SyncResponse(200, new PhoneSnapshot(_books).ToJson(device.DeviceId))),
            ("POST", "/v1/entries") => Authorised(authorization, device => Entry(device, body)),
            (_, "/v1/pair" or "/v1/snapshot" or "/v1/entries") => SyncResponse.Of(405, new { error = "method not allowed" }),
            _ => SyncResponse.Of(404, new { error = "not found" }),
        };
    }

    private SyncResponse Pair(string body)
    {
        string code, password, deviceId, deviceName;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            code = Text(root, "pair_code");
            password = Text(root, "password");
            deviceId = Text(root, "device_id");
            deviceName = Text(root, "device_name");
        }
        catch (JsonException)
        {
            return SyncResponse.Of(400, new { error = "bad request" });
        }

        string? token = _books.Pairing.Pair(_codes, code, password, deviceId, deviceName, out PairFailure failure);
        if (token is null)
        {
            return failure == PairFailure.WrongPassword
                ? SyncResponse.Of(403, new { error = "wrong password" })
                : SyncResponse.Of(410, new { error = "code expired" });
        }

        DevicePaired?.Invoke(deviceName.Length > 0 ? deviceName : deviceId);
        return SyncResponse.Of(200, new { token, server_id = _books.Pairing.ServerId });
    }

    private SyncResponse Entry(PairedDevice device, string body)
    {
        if (!PhoneEntry.TryParse(body, out PhoneEntry? entry, out string reason))
        {
            return SyncResponse.Of(422, new { reason });
        }

        ReceiveResult result = _books.Inbox.Receive(entry!, device.DeviceId, body);
        if (result == ReceiveResult.Received)
        {
            EntryReceived?.Invoke(entry!.Uuid);
        }

        return SyncResponse.Of(200, new { status = result == ReceiveResult.Received ? "received" : "duplicate" });
    }

    private SyncResponse Authorised(string? authorization, Func<PairedDevice, SyncResponse> then)
    {
        const string prefix = "Bearer ";
        string? token = authorization is not null && authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? authorization[prefix.Length..].Trim() : null;
        PairedDevice? device = _books.Pairing.Authenticate(token);
        return device is null ? SyncResponse.Of(401, new { error = "not paired" }) : then(device);
    }

    private static string Text(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
}
