using Avalonia.Headless.XUnit;
using Ostra.Desktop.Controls;

namespace Ostra.Desktop.Tests;

public class QrCodeTests
{
    [AvaloniaFact]
    public void The_pairing_code_fits_a_qr_with_its_quiet_zone()
    {
        string payload = "{\"v\":1,\"server_id\":\"" + new string('a', 32) + "\",\"name\":\"Ostra on HOME-PC\",\"hosts\":[\"192.168.1.20\",\"10.0.0.5\"]," +
            "\"port\":47823,\"cert_sha256\":\"" + new string('b', 64) + "\",\"pair_code\":\"ABCD-2345\"}";
        var modules = QrCodeView.Encode(payload);
        int side = modules.Count;
        Assert.Equal(0, (side - 8 - 17) % 4);
        Assert.InRange((side - 8 - 17) / 4, 1, 15);

        // Quiet zone: the four outer rings are light.
        for (int i = 0; i < side; i++)
        {
            for (int ring = 0; ring < 4; ring++)
            {
                Assert.False(modules[ring][i]);
                Assert.False(modules[side - 1 - ring][i]);
                Assert.False(modules[i][ring]);
                Assert.False(modules[i][side - 1 - ring]);
            }
        }

        // The top-left finder pattern starts right after the quiet zone.
        Assert.True(modules[4][4]);
    }

    [AvaloniaFact]
    public void Nothing_is_drawn_without_a_payload()
    {
        var view = new QrCodeView();
        Assert.Equal(0, view.Size);
        view.Payload = "hello";
        Assert.True(view.Size > 0);
        view.Payload = string.Empty;
        Assert.Equal(0, view.Size);
    }
}
