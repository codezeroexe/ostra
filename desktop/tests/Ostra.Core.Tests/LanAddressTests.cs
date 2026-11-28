using System.Net;
using Ostra.Core.Services;
using Xunit;

namespace Ostra.Core.Tests;

public class LanAddressTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:192.168.1.40", true)]
    [InlineData("192.168.1.40", true)]
    [InlineData("169.254.3.4", true)]
    [InlineData("fe80::1", true)]
    [InlineData("192.168.2.40", false)]
    [InlineData("10.0.0.5", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("2001:4860:4860::8888", false)]
    public void Only_this_computer_and_its_home_network_get_in(string remote, bool allowed)
    {
        (IPAddress, int)[] mine = [(IPAddress.Parse("192.168.1.5"), 24)];

        Assert.Equal(allowed, LanAddress.IsAllowed(IPAddress.Parse(remote), mine));
    }
}
