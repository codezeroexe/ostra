using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.Core.Tests;

public class PinLockTests
{
    [Fact]
    public void Set_verify_change_and_remove()
    {
        using var t = TestBooks.Create();
        var pin = t.Pin;
        Assert.False(pin.IsSet);
        Assert.False(pin.Verify("1234"));

        pin.Set(string.Empty, " 1234 ");
        Assert.True(pin.IsSet);
        Assert.True(pin.Verify("1234"));
        Assert.False(pin.Verify("1235"));

        Assert.Throws<MasterDataException>(() => pin.Set("0000", "5678"));
        Assert.Throws<MasterDataException>(() => pin.Remove("0000"));
        pin.Set("1234", "567890");
        Assert.True(pin.Verify("567890"));

        pin.Remove("567890");
        Assert.False(pin.IsSet);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("123456789")]
    [InlineData("12a4")]
    public void A_pin_is_four_to_eight_digits(string bad)
    {
        using var t = TestBooks.Create();
        Assert.Throws<MasterDataException>(() => t.Pin.Set(string.Empty, bad));
    }

    [Fact]
    public void Stored_value_is_salted_and_never_reaches_the_audit_log()
    {
        using var t = TestBooks.Create();
        t.Pin.Set(string.Empty, "1234");
        string first = t.Settings.Get("pin_hash")!;
        t.Pin.Set("1234", "1234");
        string second = t.Settings.Get("pin_hash")!;
        Assert.NotEqual(first, second);

        var rows = t.Audit.List("settings").Where(r => r.Action.StartsWith("pin_", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "pin_on", "pin_change" }, rows.Select(r => r.Action));
        string audit = string.Concat(rows.Select(r => r.BeforeJson + r.AfterJson));
        foreach (string part in first.Split('$').Concat(second.Split('$')).Skip(1).Where(p => p.Length > 8))
        {
            Assert.DoesNotContain(part, audit);
        }
    }
}
