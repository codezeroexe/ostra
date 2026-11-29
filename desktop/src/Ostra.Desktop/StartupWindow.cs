using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Ostra.Core;

namespace Ostra.Desktop;

/// <summary>Shown when the books cannot be opened: try again, or restore a backup. The unreadable file is kept, never deleted.</summary>
public sealed class StartupWindow : Window
{
    private readonly string _path;
    private readonly Func<string?> _open;
    private readonly TextBlock _problem;
    private Button _restore = null!;
    private string? _chosen;

    /// <param name="path">The books file.</param>
    /// <param name="open">Opens the books and shows the app; returns what went wrong, or null.</param>
    public StartupWindow(string path, Func<string?> open)
    {
        _path = path;
        _open = open;
        Title = "Ostra";
        Width = 560;
        Height = 340;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var retry = new Button { Content = "Try again", Height = 32, CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 0), VerticalContentAlignment = VerticalAlignment.Center };
        retry.Classes.Add("Primary");
        if (Application.Current!.TryFindResource("SolidButton", out object? theme) && theme is Avalonia.Styling.ControlTheme solid)
        {
            retry.Theme = solid;
        }

        retry.Click += (_, _) => TryOpen();
        var restore = _restore = new Button { Content = "Restore a backup", Height = 32, CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 0), VerticalContentAlignment = VerticalAlignment.Center };
        restore.Click += async (_, _) =>
        {
            if (_chosen is null)
            {
                await Choose();
            }
            else
            {
                Restore(_chosen);
            }
        };

        _problem = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, IsVisible = false };
        _problem.Classes.Add("error");
        var body = new TextBlock { Text = "The file may be damaged or in use by another copy of Ostra. Nothing has been changed.", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        body.Classes.Add("muted");

        Content = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(40),
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Your books could not be opened", FontSize = 20, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
                body,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Children = { retry, restore } },
                _problem,
            },
        };
    }

    private void TryOpen()
    {
        if (_open() is { } problem)
        {
            Say(problem);
        }
    }

    private void Say(string text)
    {
        _problem.Text = text;
        _problem.IsVisible = true;
    }

    private async System.Threading.Tasks.Task Choose()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a backup file",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Ostra backup") { Patterns = new[] { "*.db" } }, FilePickerFileTypes.All },
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not string source)
        {
            return;
        }

        if (Books.SamePath(Path.GetFullPath(source), Path.GetFullPath(_path)))
        {
            Say("That is the file that could not be opened. Choose a backup.");
            return;
        }

        if (Books.CheckBackup(source) is { } problem)
        {
            Say(problem + " Nothing was replaced.");
            return;
        }

        _chosen = source;
        _restore.Content = "Yes, restore this backup";
        Say($"Replace the books with {Path.GetFileName(source)}? The file that could not be opened is kept beside them. Close any other copy of Ostra first.");
    }

    private void Restore(string source)
    {
        _chosen = null;
        _restore.Content = "Restore a backup";
        try
        {
            DateTime now = DateTime.Now;
            // Restore removes the journal file; keep a copy of it, it may hold the latest entries.
            if (File.Exists(_path + "-wal"))
            {
                File.Copy(_path + "-wal", $"{_path}.kept-{now:yyyyMMdd-HHmmss}-wal");
            }

            Books.Restore(source, _path, now);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Say("The restore did not finish: " + ex.Message);
            return;
        }

        TryOpen();
    }
}
