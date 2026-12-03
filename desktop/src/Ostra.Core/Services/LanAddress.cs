using System.Net;
using System.Net.Sockets;

namespace Ostra.Core.Services;

/// <summary>Which callers the phone server will talk to (docs/SPEC.md §4): this computer and its own home network.</summary>
public static class LanAddress
{
    /// <param name="mine">This computer's addresses, each with its prefix length.</param>
    public static bool IsAllowed(IPAddress remote, IEnumerable<(IPAddress Address, int PrefixLength)> mine)
    {
        if (remote.IsIPv4MappedToIPv6)
        {
            remote = remote.MapToIPv4();
        }

        if (IPAddress.IsLoopback(remote) || remote.IsIPv6LinkLocal || (IsIPv4(remote, out byte[] b) && b[0] == 169 && b[1] == 254))
        {
            return true;
        }

        return IsPrivate(remote) && mine.Any(m => SameSubnet(remote, m.Address, m.PrefixLength));
    }

    public static bool IsPrivate(IPAddress address)
    {
        if (IsIPv4(address, out byte[] b))
        {
            return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168);
        }

        return (address.GetAddressBytes()[0] & 0xFE) == 0xFC;
    }

    private static bool IsIPv4(IPAddress address, out byte[] bytes)
    {
        bytes = address.GetAddressBytes();
        return address.AddressFamily == AddressFamily.InterNetwork;
    }

    private static bool SameSubnet(IPAddress a, IPAddress b, int prefix)
    {
        byte[] x = a.GetAddressBytes();
        byte[] y = b.GetAddressBytes();
        if (x.Length != y.Length || prefix <= 0 || prefix > x.Length * 8)
        {
            return false;
        }

        for (int i = 0; prefix > 0; i++, prefix -= 8)
        {
            int mask = prefix >= 8 ? 0xFF : (0xFF << (8 - prefix)) & 0xFF;
            if ((x[i] & mask) != (y[i] & mask))
            {
                return false;
            }
        }

        return true;
    }
}
