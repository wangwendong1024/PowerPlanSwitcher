namespace PowerPlanSwitcher.WatchdogService;

using System.ServiceProcess;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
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
        using var cancellationTokenSource = new CancellationTokenSource();

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellationTokenSource.Cancel();
        };

        logger.Information(
            "Watchdog console mode started. Press Ctrl+C to stop.");

        var worker = new WatchdogWorker(options, logger);
        await worker.RunAsync(cancellationTokenSource.Token)
            .ConfigureAwait(false);
    }

    private static bool HasArgument(string[] args, string argument) =>
        args.Any(arg => string.Equals(
            arg,
            argument,
            StringComparison.OrdinalIgnoreCase));
}
