namespace Ostra.Desktop.Tests;

public class CrashLogTests
{
    [Fact]
    public void Writes_the_error_and_keeps_ten_days_of_its_own_files()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ostra-test-" + Guid.NewGuid().ToString("N"));
        string real = CrashLog.Folder;
        try
        {
            CrashLog.Folder = dir;
            Directory.CreateDirectory(dir);
            for (int i = 1; i <= 12; i++)
            {
                File.WriteAllText(Path.Combine(dir, $"ostra-2000-01-{i:00}.log"), "old");
            }

            File.WriteAllText(Path.Combine(dir, "ostra-notes.log"), "mine");
            CrashLog.Write(new InvalidOperationException("boom"), "test");

            string[] names = Directory.GetFiles(dir).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(11, names.Length);
            Assert.Contains("ostra-notes.log", names);
            Assert.DoesNotContain("ostra-2000-01-03.log", names);
            Assert.Contains("boom", File.ReadAllText(Path.Combine(dir, names[^2])), StringComparison.Ordinal);
        }
        finally
        {
            CrashLog.Folder = real;
        }
    }
}
