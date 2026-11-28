using System.Text.Json;

namespace Ostra.Core.Services;

public sealed record SyncResponse(int Status, string Body);

/// <summary>The three calls of docs/SPEC.md §4, without any networking, so they can be tested directly.</summary>
public static class SyncApi
{
    public const int MaxBodyBytes = 64 * 1024;

    /// <param name="bearer">The token from the Authorization header, if any.</param>
    public static SyncResponse Handle(Books books, string computerName, string method, string path, string? bearer, string body)
    {
        if (method == "POST" && path == "/v1/pair")
        {
            return Pair(books, computerName, body);
        }

        bool entries = method == "POST" && path == "/v1/entries";
        if (!entries && !(method == "GET" && path == "/v1/snapshot"))
        {
            return Reply(404, new { reason = "No such call." });
        }

        if (books.Phones.Authorize(bearer) is not string deviceId)
        {
            return Reply(401, new { reason = "Pair this phone again." });
        }

        if (!entries)
        {
            return new SyncResponse(200, books.Snapshot.Build(deviceId));
        }

        ReceiveResult r = books.Inbox.Receive(deviceId, body);
        return r.Status is null ? Reply(r.Http, new { reason = r.Reason })
            : r.Reason is null ? Reply(r.Http, new { uuid = r.Uuid, status = r.Status })
            : Reply(r.Http, new { uuid = r.Uuid, status = r.Status, reason = r.Reason });
    }

    private static SyncResponse Pair(Books books, string computerName, string body)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return Reply(400, new { reason = "That is not JSON." });
        }

        using (doc)
        {
            string Field(string name) =>
                doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString()!
                    : string.Empty;

            PairResult result = books.Phones.Pair(Field("pair_code"), Field("password"), Field("device_id"), Field("device_name"));
            return result.Status switch
            {
                200 => Reply(200, new { token = result.Token, server_id = books.Phones.ServerId, name = computerName }),
                403 => Reply(403, new { reason = "Wrong password." }),
                _ => Reply(410, new { reason = "That code has been used or has expired. Show a new one on the computer." }),
            };
        }
    }

    private static SyncResponse Reply(int status, object body) => new(status, JsonSerializer.Serialize(body));
}
