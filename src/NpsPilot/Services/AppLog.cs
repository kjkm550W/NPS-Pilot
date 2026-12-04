using System.Linq;
using System.Text;
using NpsPilot.Infrastructure;

namespace NpsPilot.Services;

public static class AppLog
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();
    private static DateTime _lastCleanup = DateTime.MinValue;

    public static void Write(string module, string message)
        => WriteLines(module, new[] { message });

    public static void WriteException(string module, Exception ex)
        => Write(module, ex.GetType().Name + ": " + ex.Message + Environment.NewLine + ex.StackTrace);

    public static void WriteLines(string module, IEnumerable<string> messages)
    {
        try
        {
            var lines = messages.Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => line.Length > 8000 ? line[..8000] + "…" : line)
                .ToArray();
            if (lines.Length == 0) return;

            var dir = AppPaths.EnsureLogDirectory();
            var file = Path.Combine(dir, "npspilot.log");
            var builder = new StringBuilder();
            foreach (var line in lines)
                builder.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                    .Append(" [").Append(module).Append("] ").Append(line).AppendLine();

            lock (Gate)
            {
                CleanupOldFiles(dir);
                if (File.Exists(file) &&
                    new FileInfo(file).Length + Encoding.UTF8.GetByteCount(builder.ToString()) > MaxBytes)
                {
                    var previous = Path.Combine(dir, "npspilot.previous.log");
                    try { File.Move(file, previous, true); } catch { }
                }

                File.AppendAllText(file, builder.ToString(), Encoding.UTF8);

                // A single very large batch must still respect the 2 MB limit.
                while (new FileInfo(file).Length > MaxBytes)
                {
                    var text = File.ReadAllText(file, Encoding.UTF8);
                    if (text.Length <= 16 * 1024) break;
                    text = text[^(text.Length / 2)..];
                    File.WriteAllText(file, text, Encoding.UTF8);
                }
            }
        }
        catch
        {
            // Logging must never interrupt the UI.
        }
    }

    private static void CleanupOldFiles(string dir)
    {
        if (DateTime.UtcNow - _lastCleanup < TimeSpan.FromHours(6)) return;
        _lastCleanup = DateTime.UtcNow;
        try
        {
            foreach (var path in Directory.EnumerateFiles(dir, "*.log"))
            {
                if (string.Equals(Path.GetFileName(path), "npspilot.log", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-7))
                    File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failures.
        }
    }
}
