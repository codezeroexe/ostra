using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace Ostra.Core.Services;

/// <summary>
/// Just enough multicast DNS to be found as <c>_ostra._tcp</c> (docs/SPEC.md §4), so a paired phone
/// still finds the computer after its address changes. Packets only; the app owns the socket.
/// </summary>
public sealed class Mdns(string serverId, int port)
{
    public const string Service = "_ostra._tcp.local";
    private const int Ptr = 12, Txt = 16, A = 1, Srv = 33, Any = 255;

    private readonly string _short = serverId.Length > 8 ? serverId[..8] : serverId;

    public string Instance => $"Ostra-{_short}.{Service}";

    public string Host => $"ostra-{_short}.local";

    /// <summary>True when <paramref name="packet"/> asks about this server. Anything malformed is ignored.</summary>
    public bool IsQuestionForUs(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 12 || (packet[2] & 0x80) != 0)
        {
            return false;
        }

        int questions = BinaryPrimitives.ReadUInt16BigEndian(packet[4..]);
        int at = 12;
        for (int i = 0; i < questions; i++)
        {
            if (ReadName(packet, ref at) is not string name || at + 4 > packet.Length)
            {
                return false;
            }

            int type = BinaryPrimitives.ReadUInt16BigEndian(packet[at..]);
            at += 4;
            if ((Is(name, Service) && type is Ptr or Any)
                || (Is(name, Instance) && type is Srv or Txt or Any)
                || (Is(name, Host) && type is A or Any))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Everything about the server in one answer. A <paramref name="ttl"/> of 0 says goodbye.</summary>
    public byte[] Announcement(IEnumerable<IPAddress> addresses, uint ttl = 120)
    {
        var records = new List<byte[]>
        {
            Record(Service, Ptr, 1, ttl, Name(Instance)),
            Record(Instance, Srv, 0x8001, ttl, [0, 0, 0, 0, (byte)(port >> 8), (byte)port, .. Name(Host)]),
            Record(Instance, Txt, 0x8001, ttl, Label("id=" + serverId)),
        };
        records.AddRange(addresses.Select(a => Record(Host, A, 0x8001, ttl, a.GetAddressBytes())));
        return [0, 0, 0x84, 0, 0, 0, (byte)(records.Count >> 8), (byte)records.Count, 0, 0, 0, 0, .. records.SelectMany(r => r)];
    }

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static byte[] Record(string name, int type, int cls, uint ttl, byte[] data) =>
    [
        .. Name(name),
        (byte)(type >> 8), (byte)type, (byte)(cls >> 8), (byte)cls,
        (byte)(ttl >> 24), (byte)(ttl >> 16), (byte)(ttl >> 8), (byte)ttl,
        (byte)(data.Length >> 8), (byte)data.Length,
        .. data,
    ];

    private static byte[] Label(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return [(byte)bytes.Length, .. bytes];
    }

    private static byte[] Name(string name) => [.. name.Split('.').SelectMany(Label), 0];

    private static string? ReadName(ReadOnlySpan<byte> packet, ref int at)
    {
        var labels = new List<string>();
        int position = at;
        bool jumped = false;
        for (int steps = 0; steps < 32; steps++)
        {
            if (position >= packet.Length)
            {
                return null;
            }

            int length = packet[position];
            if (length == 0)
            {
                at = jumped ? at : position + 1;
                return string.Join('.', labels);
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (position + 1 >= packet.Length)
                {
                    return null;
                }

                if (!jumped)
                {
                    at = position + 2;
                    jumped = true;
                }

                position = ((length & 0x3F) << 8) | packet[position + 1];
                continue;
            }

            if (position + 1 + length > packet.Length)
            {
                return null;
            }

            labels.Add(Encoding.UTF8.GetString(packet.Slice(position + 1, length)));
            position += 1 + length;
        }

        return null;
    }
}
