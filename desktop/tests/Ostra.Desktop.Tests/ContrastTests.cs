using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;

namespace Ostra.Desktop.Tests;

public class ContrastTests
{
    private static double Luminance(Color c)
    {
        static double Part(byte v) => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        return (0.2126 * Part(c.R)) + (0.7152 * Part(c.G)) + (0.0722 * Part(c.B));
    }

    [AvaloniaFact]
    public void Muted_text_meets_WCAG_AA_on_every_background_in_both_themes()
    {
        foreach (ThemeVariant theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            Color Of(string key)
            {
                Assert.True(Avalonia.Application.Current!.TryGetResource(key, theme, out object? brush), key);
                return ((ISolidColorBrush)brush!).Color;
            }

            foreach (string text in new[] { "VaMuted", "VaPlaceholder" })
            {
                foreach (string back in new[] { "VaWindow", "VaCard", "VaRaised", "VaHover", "VaSelected", "VaPopover" })
                {
                    double[] l = { Luminance(Of(text)), Luminance(Of(back)) };
                    double ratio = (l.Max() + 0.05) / (l.Min() + 0.05);
                    Assert.True(ratio >= 4.5, $"{theme} {text} on {back}: {ratio:0.00}");
                }
            }
        }
    }
}
