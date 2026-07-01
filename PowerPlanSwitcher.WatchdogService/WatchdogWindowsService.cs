namespace PowerPlanSwitcher.WatchdogService;

using System.ServiceProcess;

internal sealed class WatchdogWindowsService : ServiceBase
{
    private CancellationTokenSource? cancellationTokenSource;
    private WatchdogLogger? logger;
    private Task? workerTask;

    public WatchdogWindowsService()
    {
        ServiceName = WatchdogServiceConstants.ServiceName;
        CanStop = true;
        AutoLog = true;
    }

    protected override void OnStart(string[] args)
    {
        logger = new WatchdogLogger();
        var options = WatchdogOptions.LoadOrCreate(logger);
        var worker = new WatchdogWorker(options, logger);
        cancellationTokenSource = new CancellationTokenSource();
        workerTask = Task.Run(
            () => worker.RunAsync(cancellationTokenSource.Token),
            cancellationTokenSource.Token);
        logger.Information("Watchdog service started.");
    }

    protected override void OnStop()
    {
        cancellationTokenSource?.Cancel();

        try
        {
            workerTask?.Wait(TimeSpan.FromSeconds(15));
        }
        catch (AggregateException ex)
            when (ex.InnerExceptions.All(
                innerException => innerException is OperationCanceledException))
        {
        }
        finally
        {
            logger?.Information("Watchdog service stopped.");
            cancellationTokenSource?.Dispose();
            cancellationTokenSource = null;
            workerTask = null;
            logger?.Dispose();
            logger = null;
        }
    }
}
