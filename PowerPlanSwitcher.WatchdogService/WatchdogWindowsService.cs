namespace PowerPlanSwitcher.WatchdogService;

using System.Diagnostics;
using System.ServiceProcess;

internal sealed class WatchdogWindowsService : ServiceBase
{
    private IncidentRecorder? incidentRecorder;
    private CancellationTokenSource? incidentRecorderCancellationTokenSource;
    private Task? incidentRecorderTask;
    private WatchdogLogger? logger;
    private int stopStarted;
    private CancellationTokenSource? workerCancellationTokenSource;
    private Task? workerTask;

    public WatchdogWindowsService()
    {
        ServiceName = WatchdogServiceConstants.ServiceName;
        CanStop = true;
        CanShutdown = true;
        CanHandlePowerEvent = true;
        AutoLog = true;
    }

    protected override void OnStart(string[] args)
    {
        logger = new WatchdogLogger();
        var options = WatchdogOptions.LoadOrCreate(logger);
        var workerCancellationTokenSourceLocal =
            new CancellationTokenSource();
        workerCancellationTokenSource = workerCancellationTokenSourceLocal;
        stopStarted = 0;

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

            var recorderCancellationTokenSource =
                new CancellationTokenSource();
            incidentRecorderCancellationTokenSource =
                recorderCancellationTokenSource;
            var recorder = incidentRecorder;
            incidentRecorderTask = Task.Run(
                () => recorder.RunAsync(
                    recorderCancellationTokenSource.Token));
        }

        var worker = new WatchdogWorker(options, logger, incidentEvents);
        workerTask = Task.Run(
            () => worker.RunAsync(
                workerCancellationTokenSourceLocal.Token));
        logger.Information("Watchdog service started.");
    }

    protected override void OnStop() => StopComponents("service_stop");

    protected override void OnShutdown()
    {
        StopComponents("system_shutdown");
        base.OnShutdown();
    }

    protected override bool OnPowerEvent(PowerBroadcastStatus powerStatus)
    {
        if (Volatile.Read(ref stopStarted) == 0)
        {
            incidentRecorder?.TryRecord(
                "power",
                "windows_power_event",
                powerStatus == PowerBroadcastStatus.Suspend ? 2 : 1,
                powerStatus.ToString());
        }

        return base.OnPowerEvent(powerStatus);
    }

    private void StopComponents(string reason)
    {
        if (Interlocked.Exchange(ref stopStarted, 1) != 0)
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        var totalStopBudget = TimeSpan.FromSeconds(13);
        var workerStopBudget = TimeSpan.FromSeconds(6);

        incidentRecorder?.TryRecord(
            "lifecycle",
            reason,
            1,
            "Windows service stop control received.");
        workerCancellationTokenSource?.Cancel();

        var workerResult = WaitForComponent(
            workerTask,
            workerStopBudget,
            "watchdog worker");
        if (!workerResult.Successful)
        {
            incidentRecorder?.TryRecord(
                "lifecycle",
                "worker_stop_incomplete",
                3,
                $"Completed={workerResult.Completed}; Reason={reason}");
        }
        else
        {
            incidentRecorder?.RequestCleanStop();
        }

        incidentRecorderCancellationTokenSource?.Cancel();
        var remaining = totalStopBudget - stopwatch.Elapsed;
        if (remaining < TimeSpan.Zero)
        {
            remaining = TimeSpan.Zero;
        }

        var recorderResult = WaitForComponent(
            incidentRecorderTask,
            remaining,
            "incident recorder");

        if (!recorderResult.Completed)
        {
            logger?.Warning(
                "Timed out waiting for the incident recorder to flush. The run will remain unclean.");
        }

        logger?.Information("Watchdog service stopped.");

        if (workerResult.Completed && recorderResult.Completed)
        {
            incidentRecorder?.Dispose();
            incidentRecorder = null;
            incidentRecorderTask = null;
            incidentRecorderCancellationTokenSource?.Dispose();
            incidentRecorderCancellationTokenSource = null;
            workerTask = null;
            workerCancellationTokenSource?.Dispose();
            workerCancellationTokenSource = null;
            logger?.Dispose();
            logger = null;
        }
        else
        {
            logger?.Warning(
                "A watchdog component is still active; resources were intentionally not disposed to avoid a use-after-dispose race.");
        }
    }

    private ComponentStopResult WaitForComponent(
        Task? task,
        TimeSpan timeout,
        string componentName)
    {
        if (task is null)
        {
            return new ComponentStopResult(true, true);
        }

        try
        {
            if (!task.Wait(timeout))
            {
                logger?.Warning(
                    $"Timed out waiting for {componentName} to stop.");
                return new ComponentStopResult(false, false);
            }

            return new ComponentStopResult(true, true);
        }
        catch (AggregateException ex)
            when (ex.InnerExceptions.All(
                innerException => innerException
                    is OperationCanceledException or TaskCanceledException))
        {
            return new ComponentStopResult(true, true);
        }
        catch (AggregateException ex)
        {
            logger?.Error(ex.Flatten(), $"{componentName} stopped with an error.");
            return new ComponentStopResult(true, false);
        }
    }

    private readonly record struct ComponentStopResult(
        bool Completed,
        bool Successful);
}
