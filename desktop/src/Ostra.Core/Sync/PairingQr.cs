using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ostra.Core.Sync;

/// <summary>
/// What the pairing QR code holds (SPEC §4), read by the phone's <c>PairingCode</c>:
/// <c>{"v":1,"server_id","name","hosts":[…],"port","cert_sha256","pair_code"}</c>.
/// </summary>
public sealed record PairingQr(
    [property: JsonPropertyName("v")] int Version,
    [property: JsonPropertyName("server_id")] string ServerId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("hosts")] IReadOnlyList<string> Hosts,
    [property: JsonPropertyName("port")] int Port,
    [property: JsonPropertyName("cert_sha256")] string CertSha256,
    [property: JsonPropertyName("pair_code")] string PairCode)
{
    public string ToJson() => JsonSerializer.Serialize(this);

    public static PairingQr? Parse(string json)
    {
        try
        {
            PairingQr? qr = JsonSerializer.Deserialize<PairingQr>(json);
            return qr is { Version: 1 } ? qr : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
