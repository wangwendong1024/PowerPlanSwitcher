namespace PowerPlanSwitcher.WatchdogService;

using System.Diagnostics;

internal static class SystemRestart
{
    public static void RequestRestart(
        string reason,
        TimeSpan restartDelay,
        WatchdogLogger logger)
    {
        var delaySeconds = Math.Max(0, (int)restartDelay.TotalSeconds);
        var safeReason = reason.Length > 240
            ? reason[..240]
            : reason;
        var arguments = $"/r /f /t {delaySeconds} /c \"{safeReason.Replace("\"", "'")}\"";

        logger.Error(
            "Requesting Windows restart. "
            + $"DelaySeconds={delaySeconds} Reason={safeReason}");

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "shutdown.exe",
            Arguments = arguments,
            CreateNoWindow = true,
            UseShellExecute = false,
        });

        if (process is null)
        {
            throw new InvalidOperationException("Failed to start shutdown.exe.");
        }

        if (!process.WaitForExit((int)TimeSpan.FromSeconds(10).TotalMilliseconds))
        {
            return;
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"shutdown.exe exited with code {process.ExitCode}.");
        }
    }
}
