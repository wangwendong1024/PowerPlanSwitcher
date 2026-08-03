namespace PowerPlanSwitcher.WatchdogService;

internal sealed class WatchdogWorker
{
    private readonly WatchdogLogger logger;
    private readonly WatchdogOptions options;
    private readonly IIncidentEventSink incidentEvents;

    private DateTimeOffset? gatewayFirstFailureUtc;
    private DateTimeOffset gatewayLastFailureLogUtc = DateTimeOffset.MinValue;
    private string? gatewayTarget;
    private DateTimeOffset? remoteDisconnectStartedUtc;
    private DateTimeOffset remoteLastDisconnectLogUtc = DateTimeOffset.MinValue;
    private bool remoteSessionSeenSinceStart;
    private bool restartRequested;

    public WatchdogWorker(
        WatchdogOptions options,
        WatchdogLogger logger,
        IIncidentEventSink? incidentEvents = null)
    {
        this.options = options;
        this.logger = logger;
        this.incidentEvents = incidentEvents ?? NullIncidentEventSink.Instance;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        logger.Information(
            "Watchdog worker started. "
            + $"PingIntervalSeconds={options.PingInterval.TotalSeconds:0} "
            + $"GatewayThresholdSeconds={options.FailureThreshold.TotalSeconds:0} "
            + $"RemoteDisconnectThresholdSeconds={options.RemoteDisconnectThreshold.TotalSeconds:0} "
            + $"ConfigPath={WatchdogOptions.ConfigPath}");

        try
        {
            await RunSingleCheckAsync(cancellationToken).ConfigureAwait(false);

            using var timer = new PeriodicTimer(options.PingInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken)
                       .ConfigureAwait(false))
            {
                await RunSingleCheckAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            logger.Information("Watchdog worker stopped.");
        }
    }

    public async Task RunSingleCheckAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        await CheckGatewayAsync(now, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        await CheckRemoteSessionsAsync(now).ConfigureAwait(false);
    }

    private async Task CheckGatewayAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!options.GatewayWatchdogEnabled || restartRequested)
        {
            return;
        }

        GatewayPingResult result;
        try
        {
            result = await GatewayProbe.PingAsync(
                options.GatewayHost,
                options.PingTimeout,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Gateway watchdog ping cycle failed.");
            result = GatewayPingResult.Failure("<unknown>", ex.Message);
        }

        if (!string.Equals(
                gatewayTarget,
                result.Target,
                StringComparison.OrdinalIgnoreCase))
        {
            gatewayTarget = result.Target;
            gatewayFirstFailureUtc = null;
            gatewayLastFailureLogUtc = DateTimeOffset.MinValue;
            logger.Information(
                $"Gateway watchdog target changed. Target={gatewayTarget}");
        }

        if (result.Success)
        {
            if (gatewayFirstFailureUtc is not null)
            {
                logger.Information(
                    $"Gateway ping recovered. Target={result.Target}");
            }

            gatewayFirstFailureUtc = null;
            gatewayLastFailureLogUtc = DateTimeOffset.MinValue;
            return;
        }

        gatewayFirstFailureUtc ??= now;
        var failureDuration = now - gatewayFirstFailureUtc.Value;

        if (now - gatewayLastFailureLogUtc >= options.FailureLogInterval)
        {
            gatewayLastFailureLogUtc = now;
            logger.Warning(
                "Gateway ping failed. "
                + $"Target={result.Target} "
                + $"FailureDurationSeconds={failureDuration.TotalSeconds:0} "
                + $"Reason={result.FailureReason}");
        }

        if (failureDuration < options.FailureThreshold)
        {
            return;
        }

        await RequestRestartAsync(
                "PowerPlanSwitcher watchdog: gateway "
                + $"{result.Target} unreachable for at least "
                + $"{options.FailureThreshold.TotalMinutes:0} minutes.")
            .ConfigureAwait(false);
    }

    private async Task CheckRemoteSessionsAsync(DateTimeOffset now)
    {
        if (!options.RemoteSessionWatchdogEnabled || restartRequested)
        {
            return;
        }

        RemoteSessionSnapshot snapshot;
        try
        {
            snapshot = RemoteSessionMonitor.GetSnapshot();
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Remote session watchdog check failed.");
            return;
        }

        if (snapshot.ActiveRemoteSessions > 0)
        {
            if (!remoteSessionSeenSinceStart)
            {
                logger.Information(
                    "Remote session watchdog observed active remote session. "
                    + $"Sessions={snapshot.Summary}");
            }

            if (remoteDisconnectStartedUtc is not null)
            {
                logger.Information(
                    "Remote session watchdog recovered. "
                    + $"Sessions={snapshot.Summary}");
            }

            remoteSessionSeenSinceStart = true;
            remoteDisconnectStartedUtc = null;
            remoteLastDisconnectLogUtc = DateTimeOffset.MinValue;
            return;
        }

        if (!remoteSessionSeenSinceStart)
        {
            return;
        }

        remoteDisconnectStartedUtc ??= now;
        var disconnectDuration = now - remoteDisconnectStartedUtc.Value;

        if (now - remoteLastDisconnectLogUtc >= options.FailureLogInterval)
        {
            remoteLastDisconnectLogUtc = now;
            logger.Warning(
                "Remote session is not active. "
                + $"DisconnectedDurationSeconds={disconnectDuration.TotalSeconds:0} "
                + $"DisconnectedRemoteSessions={snapshot.DisconnectedRemoteSessions} "
                + $"Sessions={snapshot.Summary}");
        }

        if (disconnectDuration < options.RemoteDisconnectThreshold)
        {
            return;
        }

        await RequestRestartAsync(
                "PowerPlanSwitcher watchdog: no active remote desktop session "
                + "for at least "
                + $"{options.RemoteDisconnectThreshold.TotalMinutes:0} minutes.")
            .ConfigureAwait(false);
    }

    private async Task RequestRestartAsync(string reason)
    {
        if (restartRequested)
        {
            return;
        }

        restartRequested = true;
        logger.Error(
            "Automatic restart threshold reached; persisting the incident marker before requesting Windows restart. "
            + $"Reason={reason}");

        IncidentCommitResult commitResult;
        try
        {
            commitResult = await incidentEvents.RecordAndCommitAsync(
                    "watchdog",
                    "automatic_restart_requested",
                    4,
                    reason,
                    TimeSpan.FromSeconds(6))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            commitResult = IncidentCommitResult.Failed;
            logger.Error(
                ex,
                "Unexpected failure while committing the automatic restart incident marker.");
        }

        if (commitResult is not IncidentCommitResult.Committed
            and not IncidentCommitResult.Disabled)
        {
            logger.Warning(
                "The automatic restart incident marker was not confirmed in SQLite before restart. "
                + $"CommitResult={commitResult}");
        }

        try
        {
            SystemRestart.RequestRestart(reason, options.RestartDelay, logger);
        }
        catch (Exception ex)
        {
            restartRequested = false;
            logger.Error(ex, "Failed to request system restart.");
        }
    }
}
