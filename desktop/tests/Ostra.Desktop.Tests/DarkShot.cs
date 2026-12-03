using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Ostra.Desktop.Tests;

/// <summary>A dark copy of a screenshot taken in the light theme.</summary>
internal static class DarkShot
{
    public static void Save(Window window, string path)
    {
        var app = Avalonia.Application.Current!;
        var before = app.RequestedThemeVariant;
        if (before != ThemeVariant.Light || path.EndsWith("-dark-dark.png", StringComparison.Ordinal))
        {
            return;
        }

        app.RequestedThemeVariant = ThemeVariant.Dark;
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()!.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        app.RequestedThemeVariant = before;
        Dispatcher.UIThread.RunJobs();
    }
}
