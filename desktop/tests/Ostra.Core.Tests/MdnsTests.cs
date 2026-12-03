using System.Net;
using System.Text;
using Ostra.Core.Services;
using Xunit;

namespace Ostra.Core.Tests;

public class MdnsTests
{
    private readonly Mdns _mdns = new("6f1c2a9e-3b7d-4e1a-9c55-0d2f8e7a1b34", 47615);

    private static byte[] Question(string name, int type) =>
    [
        0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0,
        .. name.Split('.').SelectMany(l => new[] { (byte)l.Length }.Concat(Encoding.UTF8.GetBytes(l))),
        0, 0, (byte)type, 0, 1,
    ];

    [Fact]
    public void Answers_only_questions_about_itself()
    {
        Assert.True(_mdns.IsQuestionForUs(Question("_ostra._tcp.local", 12)));
        Assert.True(_mdns.IsQuestionForUs(Question(_mdns.Instance, 33)));
        Assert.True(_mdns.IsQuestionForUs(Question(_mdns.Host, 1)));
        Assert.False(_mdns.IsQuestionForUs(Question("_printer._tcp.local", 12)));
        Assert.False(_mdns.IsQuestionForUs(_mdns.Announcement([IPAddress.Loopback])));
        Assert.False(_mdns.IsQuestionForUs([0, 0, 0, 0, 0, 9, 0, 0, 0, 0, 0, 0, 0xC0, 12]));
        Assert.False(_mdns.IsQuestionForUs([1, 2, 3]));
    }

    [Fact]
    public void The_announcement_carries_the_port_id_and_address()
    {
        byte[] packet = _mdns.Announcement([IPAddress.Parse("192.168.1.5")]);

        Assert.Equal(4, packet[7]);
        Assert.Contains("id=6f1c2a9e-3b7d-4e1a-9c55-0d2f8e7a1b34", Encoding.UTF8.GetString(packet));
        Assert.Equal(new byte[] { 192, 168, 1, 5 }, packet[^4..]);
    }
}
