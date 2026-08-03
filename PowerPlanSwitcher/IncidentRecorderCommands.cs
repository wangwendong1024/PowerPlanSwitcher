namespace PowerPlanSwitcher;

using System.Diagnostics;

internal static class IncidentRecorderCommands
{
    private const string ServiceExecutableName =
        "PowerPlanSwitcher.WatchdogService.exe";
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(5);

    public static async Task<IncidentRecorderCommandResult> CreateReportAsync()
    {
        var reportDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PowerPlanSwitcher",
            "Diagnostics");
        var reportPath = Path.Combine(
            reportDirectory,
            $"PowerPlanSwitcher-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss-fff}.html");

        return await RunAsync("--diagnostics-report", reportPath)
            .ConfigureAwait(true);
    }

    public static Task<IncidentRecorderCommandResult> ExportDiagnosticsAsync(
        string outputPath) =>
        RunAsync("--export-diagnostics", outputPath);

    public static IncidentRecorderCommandResult OpenReport(string reportPath)
    {
        try
        {
            _ = Process.Start(new ProcessStartInfo
            {
                FileName = reportPath,
                UseShellExecute = true,
                Verb = "open",
            });
            return IncidentRecorderCommandResult.Succeeded(reportPath);
        }
        catch (Exception ex)
        {
            return IncidentRecorderCommandResult.Failed(
                UiText.IncidentReportOpenFailed(ex.Message));
        }
    }

    private static async Task<IncidentRecorderCommandResult> RunAsync(
        string command,
        string outputPath)
    {
        var serviceExecutablePath = Path.Combine(
            System.AppContext.BaseDirectory,
            ServiceExecutableName);
        if (!File.Exists(serviceExecutablePath))
        {
            return IncidentRecorderCommandResult.Failed(
                UiText.IncidentServiceExecutableMissing(serviceExecutablePath));
        }

        try
        {
            var outputDirectory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = serviceExecutablePath,
                    WorkingDirectory = System.AppContext.BaseDirectory,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                },
            };
            process.StartInfo.ArgumentList.Add(command);
            process.StartInfo.ArgumentList.Add(outputPath);

            if (!process.Start())
            {
                return IncidentRecorderCommandResult.Failed(
                    UiText.IncidentCommandStartFailed);
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            using var timeoutSource =
                new CancellationTokenSource(CommandTimeout);

            try
            {
                await process.WaitForExitAsync(timeoutSource.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryTerminate(process);
                return IncidentRecorderCommandResult.Failed(
                    UiText.IncidentCommandTimedOut);
            }

            var standardOutput = await outputTask.ConfigureAwait(false);
            var standardError = await errorTask.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                var detail = FirstUsefulMessage(standardError, standardOutput);
                return IncidentRecorderCommandResult.Failed(
                    UiText.IncidentCommandFailed(process.ExitCode, detail));
            }

            if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
            {
                return IncidentRecorderCommandResult.Failed(
                    UiText.IncidentOutputMissing(outputPath));
            }

            return IncidentRecorderCommandResult.Succeeded(outputPath);
        }
        catch (Exception ex)
        {
            return IncidentRecorderCommandResult.Failed(
                UiText.IncidentCommandException(ex.Message));
        }
    }

    private static string FirstUsefulMessage(string error, string output)
    {
        var message = string.IsNullOrWhiteSpace(error) ? output : error;
        message = message.Trim();
        if (message.Length == 0)
        {
            return UiText.IncidentNoCommandDetails;
        }

        return message.Length <= 1000 ? message : message[..1000];
    }

    private static void TryTerminate(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                _ = process.WaitForExit(5000);
            }
        }
        catch
        {
            // The process may have exited while the timeout was handled.
        }
    }
}

internal sealed record IncidentRecorderCommandResult(
    bool Success,
    string Message,
    string? OutputPath)
{
    public static IncidentRecorderCommandResult Succeeded(string outputPath) =>
        new(true, string.Empty, outputPath);

    public static IncidentRecorderCommandResult Failed(string message) =>
        new(false, message, null);
}
