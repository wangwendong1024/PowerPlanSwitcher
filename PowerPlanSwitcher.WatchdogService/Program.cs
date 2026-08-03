namespace PowerPlanSwitcher.WatchdogService;

using System.ServiceProcess;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (HasArgument(args, "--diagnostics-report"))
        {
            var outputPath = GetArgumentValue(args, "--diagnostics-report");
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                Console.Error.WriteLine(
                    "Usage: PowerPlanSwitcher.WatchdogService.exe --diagnostics-report <html>");
                return 2;
            }

            return IncidentDiagnosticsCli.WriteHtmlReport(outputPath);
        }

        if (HasArgument(args, "--export-diagnostics"))
        {
            var outputPath = GetArgumentValue(args, "--export-diagnostics");
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                Console.Error.WriteLine(
                    "Usage: PowerPlanSwitcher.WatchdogService.exe --export-diagnostics <zip>");
                return 2;
            }

            return IncidentDiagnosticsCli.ExportDiagnostics(outputPath);
        }

        if (HasArgument(args, "--once"))
        {
            using var logger = new WatchdogLogger();
            var options = WatchdogOptions.LoadOrCreate(logger);
            var worker = new WatchdogWorker(options, logger);
            await worker.RunSingleCheckAsync(CancellationToken.None)
                .ConfigureAwait(false);
            return 0;
        }

        if (HasArgument(args, "--console") || Environment.UserInteractive)
        {
            await RunConsoleAsync().ConfigureAwait(false);
            return 0;
        }

        ServiceBase.Run(new WatchdogWindowsService());
        return 0;
    }

    private static async Task RunConsoleAsync()
    {
        using var logger = new WatchdogLogger();
        var options = WatchdogOptions.LoadOrCreate(logger);
        using var workerCancellationTokenSource = new CancellationTokenSource();

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            workerCancellationTokenSource.Cancel();
        };

        logger.Information(
            "Watchdog console mode started. Press Ctrl+C to stop.");

        IncidentRecorder? incidentRecorder = null;
        CancellationTokenSource? incidentRecorderCancellationTokenSource = null;
        Task? incidentRecorderTask = null;
        IIncidentEventSink incidentEvents = NullIncidentEventSink.Instance;
        if (options.IncidentRecorderEnabled)
        {
            incidentRecorder = new IncidentRecorder(options, logger);
            incidentEvents = incidentRecorder;
            if (options.ConfigurationLoadFailed)
            {
                incidentRecorder.TryRecord(
                    "configuration",
                    "load_failed_restart_rules_disabled",
                    3,
                    $"ConfigPath={WatchdogOptions.ConfigPath}");
            }

            incidentRecorderCancellationTokenSource =
                new CancellationTokenSource();
            incidentRecorderTask = incidentRecorder.RunAsync(
                incidentRecorderCancellationTokenSource.Token);
        }

        var workerStoppedNormally = false;
        try
        {
            var worker = new WatchdogWorker(options, logger, incidentEvents);
            await worker.RunAsync(workerCancellationTokenSource.Token)
                .ConfigureAwait(false);
            workerStoppedNormally = true;
        }
        finally
        {
            if (workerStoppedNormally)
            {
                incidentRecorder?.TryRecord(
                    "lifecycle",
                    "console_stop",
                    1,
                    "Console watchdog worker stopped.");
                incidentRecorder?.RequestCleanStop();
            }

            incidentRecorderCancellationTokenSource?.Cancel();
            if (incidentRecorderTask is not null)
            {
                await incidentRecorderTask.ConfigureAwait(false);
            }

            incidentRecorder?.Dispose();
            incidentRecorderCancellationTokenSource?.Dispose();
        }
    }

    private static bool HasArgument(string[] args, string argument) =>
        args.Any(arg => string.Equals(
            arg,
            argument,
            StringComparison.OrdinalIgnoreCase));

    private static string? GetArgumentValue(
        IReadOnlyList<string> args,
        string argument)
    {
        for (var index = 0; index < args.Count - 1; index++)
        {
            if (string.Equals(
                    args[index],
                    argument,
                    StringComparison.OrdinalIgnoreCase))
            {
                return args[index + 1];
            }
        }

        return null;
    }
}
