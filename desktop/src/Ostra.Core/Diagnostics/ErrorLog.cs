using System.Globalization;
using System.Text;

namespace Ostra.Core.Diagnostics;

/// <summary>
/// A plain-text log of things that went wrong, one file a day (ostra-yyyy-MM-dd.log) in a logs folder beside the
/// books, so a crash or a failed phone request leaves a trace that can be read later. It never holds amounts,
/// passwords or what a phone sent: only where the problem was and the error itself. Writing never throws.
/// </summary>
public sealed class ErrorLog
{
    /// <summary>How many daily files are kept; older ones are deleted when a new day's file starts.</summary>
    public const int KeepDays = 30;

    private readonly object _gate = new();
    private readonly Func<DateTime> _utcNow;

    public ErrorLog(string folder, Func<DateTime>? utcNow = null)
    {
        Folder = folder;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>The app's log, set once at startup. Null in tests and before startup.</summary>
    public static ErrorLog? Current { get; set; }

    public string Folder { get; }

    /// <summary>The logs folder for books kept at <paramref name="booksPath"/>.</summary>
    public static string FolderFor(string booksPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(booksPath)) ?? ".", "logs");

    public void Write(string where, Exception error) => Write(where, error.ToString());

    public void Write(string where, string message)
    {
        try
        {
            DateTime now = _utcNow();
            string path = Path.Combine(Folder, "ostra-" + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log");
            string line = string.Create(CultureInfo.InvariantCulture, $"{now:yyyy-MM-dd'T'HH:mm:ss'Z'} [{where}] {message}{Environment.NewLine}");
            lock (_gate)
            {
                bool newFile = !File.Exists(path);
                Directory.CreateDirectory(Folder);
                File.AppendAllText(path, line, Encoding.UTF8);
                if (newFile)
                {
                    Prune();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never be the thing that breaks the app.
        }
    }

    private void Prune()
    {
        foreach (string old in Directory.GetFiles(Folder, "ostra-????-??-??.log")
                     .OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal)
                     .Skip(KeepDays))
        {
            File.Delete(old);
        }
    }
}
