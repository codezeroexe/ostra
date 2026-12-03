using System.Net;
using System.Net.Sockets;
using Ostra.Core.Services;

namespace Ostra.Desktop;

/// <summary>
/// Announces the sync server on the home network. Best effort: if another program will not share the
/// port, the phone still connects to the addresses it got from the QR code.
/// </summary>
public sealed class MdnsAdvertiser : IDisposable
{
    private static readonly IPEndPoint Group = new(IPAddress.Parse("224.0.0.251"), 5353);

    private readonly Mdns _mdns;
    private readonly Func<IReadOnlyList<IPAddress>> _addresses;
    private readonly UdpClient _udp = new(AddressFamily.InterNetwork);
    private readonly CancellationTokenSource _stop = new();

    public MdnsAdvertiser(Mdns mdns, Func<IReadOnlyList<IPAddress>> addresses)
    {
        _mdns = mdns;
        _addresses = addresses;
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, Group.Port));
        foreach (IPAddress address in addresses())
        {
            _udp.JoinMulticastGroup(Group.Address, address);
        }

        Send(120);
        _ = Task.Run(Listen);
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        _stop.Cancel();
        Send(0);
        _udp.Dispose();
    }

    private async Task Listen()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                UdpReceiveResult received = await _udp.ReceiveAsync(_stop.Token);
                if (LanAddress.IsPrivate(received.RemoteEndPoint.Address) && _mdns.IsQuestionForUs(received.Buffer))
                {
                    Send(120);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                // A network change; wait a moment and carry on.
                await Task.Delay(1000);
            }
        }
    }

    // Each network gets an answer naming this computer's address on that network.
    private void Send(uint ttl)
    {
        foreach (IPAddress address in _addresses())
        {
            try
            {
                _udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, address.GetAddressBytes());
                byte[] packet = _mdns.Announcement([address], ttl);
                _udp.Send(packet, packet.Length, Group);
            }
            catch (SocketException)
            {
                // That network is gone.
            }
        }
    }
}
