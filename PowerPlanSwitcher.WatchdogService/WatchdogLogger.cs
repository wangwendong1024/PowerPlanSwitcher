namespace PowerPlanSwitcher.WatchdogService;

using System.Diagnostics;
using System.Text;

internal sealed class WatchdogLogger : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
    private readonly object syncRoot = new();

    public string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "PowerPlanSwitcher",
        "WatchdogService",
        "Logs");

    public void Information(string message) => Write("INFO", message);

    public void Warning(string message) => Write("WARN", message);

    public void Error(string message) => Write("ERROR", message);

    public void Error(Exception exception, string message) =>
        Write("ERROR", $"{message} Exception={exception}");

    public void Dispose()
    {
    }

    private void Write(string level, string message)
    {
        var line =
            $"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}";

        try
        {
            lock (syncRoot)
            {
                Directory.CreateDirectory(LogDirectory);
                var logPath = Path.Combine(
                    LogDirectory,
                    $"watchdog-{DateTimeOffset.Now:yyyyMMdd}.log");
                File.AppendAllText(logPath, line, Utf8NoBom);
            }
        }
        catch (Exception ex)
        {
            // Logging must not terminate the watchdog or incident recorder.
            Trace.WriteLine(
                $"PowerPlanSwitcher watchdog log write failed: {ex.Message}");
        }
    }
}
