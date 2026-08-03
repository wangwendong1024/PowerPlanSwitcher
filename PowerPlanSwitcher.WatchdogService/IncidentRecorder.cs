namespace PowerPlanSwitcher.WatchdogService;

using System.Collections.Concurrent;

internal sealed class IncidentRecorder : IIncidentEventSink, IDisposable
{
    private const int MaximumQueuedEvents = 4096;
    private const int MaximumPendingEvents = 2048;
    private const int MaximumQueuedSamples = 300;
    private const int MaximumConfirmedEvents = 64;

    private readonly ConcurrentQueue<ConfirmedIncidentEvent> confirmedEventQueue = new();
    private readonly ConcurrentQueue<IncidentEvent> eventQueue = new();
    private readonly string? databasePath;
    private readonly WatchdogLogger logger;
    private readonly WatchdogOptions options;
    private readonly object queueGate = new();
    private readonly string runId = Guid.NewGuid().ToString("N");
    private readonly ConcurrentQueue<IncidentSample> sampleQueue = new();
    private readonly SemaphoreSlim writeSignal = new(0, 1);
    private readonly IncidentSystemSampler sampler;

    private IncidentSample? previousSample;
    private int acceptingEvents = 1;
    private int captureFaulted;
    private int captureCompleted;
    private int cleanStopRequested;
    private int confirmedEventCount;
    private long droppedEventCount;
    private long droppedSampleCount;
    private int eventCount;
    private int sampleCount;
    private int signalPending;
    private int writerCompleted;

    public IncidentRecorder(
        WatchdogOptions options,
        WatchdogLogger logger,
        string? databasePath = null)
    {
        this.options = options;
        this.logger = logger;
        this.databasePath = databasePath;
        sampler = new IncidentSystemSampler(options);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        SafeInformation(
            "Incident recorder started. "
            + $"DatabasePath={IncidentRecorderPaths.DatabasePath} "
            + $"SampleIntervalSeconds={options.IncidentSampleInterval.TotalSeconds:0} "
            + $"RetentionDays={options.ClampedIncidentRetentionDays} "
            + $"MaximumDatabaseMegabytes={options.ClampedIncidentMaxDatabaseMegabytes}");

        var writerTask = WriteLoopAsync(cancellationToken);
        try
        {
            await CaptureLoopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref captureFaulted, 1);
            _ = TryEnqueueEvent(
                "recorder",
                "capture_loop_failed",
                3,
                ex.ToString(),
                allowDuringCleanStop: true);
            SafeError(ex, "Incident recorder capture loop failed.");
        }
        finally
        {
            lock (queueGate)
            {
                Volatile.Write(ref acceptingEvents, 0);
                Volatile.Write(ref captureCompleted, 1);
            }

            SignalWriter();
            try
            {
                await writerTask.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                SafeError(ex, "Incident recorder writer loop failed.");
            }

            SafeInformation("Incident recorder stopped.");
        }
    }

    public void TryRecord(
        string category,
        string name,
        int severity,
        string? detail = null)
    {
        _ = TryEnqueueEvent(
            category,
            name,
            severity,
            detail,
            allowDuringCleanStop: false);
    }

    public async Task<IncidentCommitResult> RecordAndCommitAsync(
        string category,
        string name,
        int severity,
        string? detail,
        TimeSpan timeout)
    {
        var commitRequest = new ConfirmedIncidentEvent(
            new IncidentEvent(
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Environment.TickCount64,
                IncidentText.Limit(category, 64),
                IncidentText.Limit(name, 96),
                Math.Clamp(severity, 0, 4),
                IncidentText.Limit(detail, 4096)),
            new TaskCompletionSource<IncidentCommitResult>(
                TaskCreationOptions.RunContinuationsAsynchronously));

        lock (queueGate)
        {
            if (acceptingEvents == 0 || writerCompleted != 0)
            {
                return IncidentCommitResult.NotAccepting;
            }

            if (confirmedEventCount >= MaximumConfirmedEvents)
            {
                return IncidentCommitResult.QueueFull;
            }

            confirmedEventQueue.Enqueue(commitRequest);
            confirmedEventCount++;
        }

        SignalWriter();
        using var timeoutSource = new CancellationTokenSource(
            timeout <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(100) : timeout);
        try
        {
            return await commitRequest.Completion.Task
                .WaitAsync(timeoutSource.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (timeoutSource.IsCancellationRequested)
        {
            return IncidentCommitResult.TimedOut;
        }
        catch
        {
            return IncidentCommitResult.Failed;
        }
    }

    public void RequestCleanStop()
    {
        lock (queueGate)
        {
            Volatile.Write(ref cleanStopRequested, 1);
            Volatile.Write(ref acceptingEvents, 0);
        }
    }

    private bool TryEnqueueEvent(
        string category,
        string name,
        int severity,
        string? detail,
        bool allowDuringCleanStop)
    {
        try
        {
            lock (queueGate)
            {
                if ((!allowDuringCleanStop && acceptingEvents == 0)
                    || writerCompleted != 0)
                {
                    return false;
                }

                EnqueueEventLocked(category, name, severity, detail);
            }

            SignalWriter();
            return true;
        }
        catch
        {
            // Incident recording is deliberately best effort and must never
            // interfere with the watchdog or a requested restart.
            return false;
        }
    }

    public void Dispose()
    {
        writeSignal.Dispose();
    }

    private async Task CaptureLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(options.IncidentSampleInterval);
        await CaptureOnceAsync(cancellationToken).ConfigureAwait(false);

        while (await timer.WaitForNextTickAsync(cancellationToken)
                   .ConfigureAwait(false))
        {
            await CaptureOnceAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task CaptureOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var sample = await sampler.CaptureAsync(cancellationToken)
                .ConfigureAwait(false);
            lock (queueGate)
            {
                if (acceptingEvents == 0 || writerCompleted != 0)
                {
                    return;
                }

                RecordStateTransitionsLocked(previousSample, sample);
                previousSample = sample;
                sampleQueue.Enqueue(sample);
                sampleCount++;
                while (sampleCount > MaximumQueuedSamples
                       && sampleQueue.TryDequeue(out _))
                {
                    sampleCount--;
                    droppedSampleCount++;
                }
            }

            SignalWriter();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _ = TryEnqueueEvent(
                "recorder",
                "sample_failed",
                2,
                ex.Message,
                allowDuringCleanStop: false);
        }
    }

    private async Task WriteLoopAsync(CancellationToken cancellationToken)
    {
        IncidentSqliteStore? store = null;
        var pendingEvents = new List<IncidentEvent>();
        var pendingConfirmedEvents = new List<ConfirmedIncidentEvent>();
        var pendingSamples = new List<IncidentSample>();
        long pendingDroppedEvents = 0;
        long pendingDroppedSamples = 0;
        var lastStoreErrorLogUtc = DateTimeOffset.MinValue;
        var allWritesCommitted = false;

        try
        {
            while (true)
            {
                if (pendingEvents.Count == 0
                    && pendingConfirmedEvents.Count == 0
                    && pendingSamples.Count == 0
                    && pendingDroppedEvents == 0
                    && pendingDroppedSamples == 0
                    && !HasQueuedWork())
                {
                    if (Volatile.Read(ref captureCompleted) != 0)
                    {
                        allWritesCommitted = true;
                        break;
                    }

                    await writeSignal.WaitAsync(CancellationToken.None)
                        .ConfigureAwait(false);
                }

                Interlocked.Exchange(ref signalPending, 0);
                lock (queueGate)
                {
                    while (eventQueue.TryDequeue(out var incidentEvent))
                    {
                        eventCount--;
                        pendingEvents.Add(incidentEvent);
                    }

                    while (confirmedEventQueue.TryDequeue(
                               out var confirmedEvent))
                    {
                        pendingConfirmedEvents.Add(confirmedEvent);
                    }

                    while (sampleQueue.TryDequeue(out var sample))
                    {
                        sampleCount--;
                        pendingSamples.Add(sample);
                    }

                    pendingDroppedEvents += droppedEventCount;
                    droppedEventCount = 0;
                    pendingDroppedSamples += droppedSampleCount;
                    droppedSampleCount = 0;

                }

                if (pendingEvents.Count > MaximumPendingEvents)
                {
                    var eventsToDrop =
                        pendingEvents.Count - MaximumPendingEvents;
                    pendingEvents.RemoveRange(
                        0,
                        eventsToDrop);
                    pendingDroppedEvents += eventsToDrop;
                }

                if (pendingEvents.Count == 0
                    && pendingConfirmedEvents.Count == 0
                    && pendingSamples.Count == 0
                    && pendingDroppedEvents == 0
                    && pendingDroppedSamples == 0)
                {
                    continue;
                }

                try
                {
                    store ??= new IncidentSqliteStore(
                        runId,
                        options,
                        databasePath);
                    var eventsToWrite = BuildEventsToWrite(
                        pendingEvents,
                        pendingConfirmedEvents,
                        pendingDroppedEvents,
                        pendingDroppedSamples);
                    store.WriteBatch(eventsToWrite, pendingSamples);
                    pendingEvents.Clear();
                    pendingSamples.Clear();
                    pendingDroppedEvents = 0;
                    pendingDroppedSamples = 0;
                    CompleteConfirmedEvents(pendingConfirmedEvents);
                }
                catch (Exception ex)
                {
                    store?.Dispose();
                    store = null;
                    RequeueFailedSamples(pendingSamples);
                    pendingSamples.Clear();

                    if (DateTimeOffset.UtcNow - lastStoreErrorLogUtc
                        >= TimeSpan.FromMinutes(1))
                    {
                        lastStoreErrorLogUtc = DateTimeOffset.UtcNow;
                        SafeError(
                            ex,
                            "Incident recorder SQLite write failed; watchdog remains active.");
                    }

                    if (Volatile.Read(ref captureCompleted) != 0)
                    {
                        break;
                    }

                    try
                    {
                        _ = await writeSignal.WaitAsync(
                                TimeSpan.FromSeconds(15),
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
            }

            if (allWritesCommitted
                && store is not null
                && Volatile.Read(ref cleanStopRequested) != 0
                && Volatile.Read(ref captureFaulted) == 0)
            {
                store.MarkCleanStop();
            }
        }
        finally
        {
            FailConfirmedEvents(pendingConfirmedEvents);
            lock (queueGate)
            {
                Volatile.Write(ref writerCompleted, 1);
                while (confirmedEventQueue.TryDequeue(
                           out var confirmedEvent))
                {
                    confirmedEventCount--;
                    confirmedEvent.Completion.TrySetResult(
                        IncidentCommitResult.Failed);
                }

            }

            store?.Dispose();
        }
    }

    private static IReadOnlyList<IncidentEvent> BuildEventsToWrite(
        IReadOnlyList<IncidentEvent> events,
        IReadOnlyList<ConfirmedIncidentEvent> confirmedEvents,
        long droppedEvents,
        long droppedSamples)
    {
        if (confirmedEvents.Count == 0
            && droppedEvents == 0
            && droppedSamples == 0)
        {
            return events;
        }

        var eventsToWrite = new List<IncidentEvent>(
            events.Count + confirmedEvents.Count + 2);
        eventsToWrite.AddRange(events);
        eventsToWrite.AddRange(confirmedEvents.Select(item => item.Event));
        if (droppedEvents > 0)
        {
            eventsToWrite.Add(new IncidentEvent(
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Environment.TickCount64,
                "recorder",
                "events_dropped",
                3,
                $"Count={droppedEvents}; QueueCapacity={MaximumQueuedEvents}; Policy=drop_oldest"));
        }

        if (droppedSamples > 0)
        {
            eventsToWrite.Add(new IncidentEvent(
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Environment.TickCount64,
                "recorder",
                "samples_dropped",
                2,
                $"Count={droppedSamples}; QueueCapacity={MaximumQueuedSamples}; Policy=drop_oldest"));
        }

        return eventsToWrite;
    }

    private void CompleteConfirmedEvents(
        List<ConfirmedIncidentEvent> confirmedEvents)
    {
        var completedCount = confirmedEvents.Count;
        lock (queueGate)
        {
            confirmedEventCount -= completedCount;
        }

        foreach (var confirmedEvent in confirmedEvents)
        {
            confirmedEvent.Completion.TrySetResult(
                IncidentCommitResult.Committed);
        }

        confirmedEvents.Clear();
    }

    private void FailConfirmedEvents(
        List<ConfirmedIncidentEvent> confirmedEvents)
    {
        var failedCount = confirmedEvents.Count;
        lock (queueGate)
        {
            confirmedEventCount -= failedCount;
        }

        foreach (var confirmedEvent in confirmedEvents)
        {
            confirmedEvent.Completion.TrySetResult(
                IncidentCommitResult.Failed);
        }

        confirmedEvents.Clear();
    }

    private bool HasQueuedWork()
    {
        lock (queueGate)
        {
            return eventCount != 0
                || confirmedEventCount != 0
                || sampleCount != 0
                || droppedEventCount != 0
                || droppedSampleCount != 0;
        }
    }

    private void RequeueFailedSamples(IReadOnlyList<IncidentSample> samples)
    {
        if (samples.Count == 0)
        {
            return;
        }

        lock (queueGate)
        {
            var retainedSamples = new List<IncidentSample>(
                samples.Count + sampleCount);
            retainedSamples.AddRange(samples);
            while (sampleQueue.TryDequeue(out var sample))
            {
                retainedSamples.Add(sample);
            }

            var dropped = Math.Max(
                0,
                retainedSamples.Count - MaximumQueuedSamples);
            for (var index = dropped; index < retainedSamples.Count; index++)
            {
                sampleQueue.Enqueue(retainedSamples[index]);
            }

            sampleCount = retainedSamples.Count - dropped;
            droppedSampleCount += dropped;
        }
    }

    private void RecordStateTransitionsLocked(
        IncidentSample? previous,
        IncidentSample current)
    {
        if (previous is null)
        {
            EnqueueEventLocked(
                "state",
                "initial_snapshot",
                1,
                BuildStateDetail(current));
            return;
        }

        RecordChangeLocked(
            "network",
            "interface_changed",
            previous.NetworkInterfaceId,
            current.NetworkInterfaceId);
        RecordChangeLocked(
            "network",
            "interface_status_changed",
            previous.NetworkOperationalStatus,
            current.NetworkOperationalStatus);
        RecordChangeLocked(
            "network",
            "ipv4_changed",
            previous.Ipv4Addresses,
            current.Ipv4Addresses);
        RecordChangeLocked(
            "network",
            "default_gateway_changed",
            previous.DefaultGateway,
            current.DefaultGateway);
        RecordChangeLocked(
            "network",
            "link_speed_changed",
            previous.LinkSpeedBitsPerSecond,
            current.LinkSpeedBitsPerSecond);
        RecordChangeLocked(
            "gateway",
            "ping_state_changed",
            previous.GatewayPingSuccess,
            current.GatewayPingSuccess,
            current.GatewayPingSuccess == false ? 2 : 1);
        RecordChangeLocked(
            "rdp",
            "term_service_changed",
            previous.TermServiceStatus,
            current.TermServiceStatus,
            current.TermServiceStatus == (int)System.ServiceProcess.ServiceControllerStatus.Running
                ? 1
                : 2);
        RecordChangeLocked(
            "rdp",
            "listener_changed",
            previous.RdpPortListening,
            current.RdpPortListening,
            current.RdpPortListening == false ? 2 : 1);
        RecordChangeLocked(
            "rdp",
            "active_sessions_changed",
            previous.ActiveRemoteSessions,
            current.ActiveRemoteSessions);
        RecordChangeLocked(
            "rdp",
            "disconnected_sessions_changed",
            previous.DisconnectedRemoteSessions,
            current.DisconnectedRemoteSessions);
        RecordChangeLocked(
            "power",
            "ac_line_changed",
            previous.AcLineStatus,
            current.AcLineStatus,
            current.AcLineStatus == 0 ? 2 : 1);
        RecordChangeLocked(
            "recorder",
            "probe_error_mask_changed",
            previous.ErrorMask,
            current.ErrorMask,
            current.ErrorMask == 0 ? 1 : 2,
            current.ErrorDetail);
    }

    private void RecordChangeLocked<T>(
        string category,
        string name,
        T oldValue,
        T newValue,
        int severity = 1,
        string? extraDetail = null)
    {
        if (EqualityComparer<T>.Default.Equals(oldValue, newValue))
        {
            return;
        }

        var detail = $"Old={FormatValue(oldValue)} New={FormatValue(newValue)}";
        if (!string.IsNullOrWhiteSpace(extraDetail))
        {
            detail += $" Detail={extraDetail}";
        }

        EnqueueEventLocked(category, name, severity, detail);
    }

    private void EnqueueEventLocked(
        string category,
        string name,
        int severity,
        string? detail = null)
    {
        eventQueue.Enqueue(new IncidentEvent(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Environment.TickCount64,
            IncidentText.Limit(category, 64),
            IncidentText.Limit(name, 96),
            Math.Clamp(severity, 0, 4),
            IncidentText.Limit(detail, 4096)));

        eventCount++;
        while (eventCount > MaximumQueuedEvents
               && eventQueue.TryDequeue(out _))
        {
            eventCount--;
            droppedEventCount++;
        }
    }

    private static string BuildStateDetail(IncidentSample sample) =>
        $"Nic={sample.NetworkInterfaceName ?? "<none>"} "
        + $"NicStatus={FormatValue(sample.NetworkOperationalStatus)} "
        + $"IPv4={sample.Ipv4Addresses ?? "<none>"} "
        + $"Gateway={sample.DefaultGateway ?? "<none>"} "
        + $"GatewayPing={FormatValue(sample.GatewayPingSuccess)} "
        + $"TermService={FormatValue(sample.TermServiceStatus)} "
        + $"Rdp3389={FormatValue(sample.RdpPortListening)} "
        + $"RdpActive={FormatValue(sample.ActiveRemoteSessions)} "
        + $"Errors={sample.ErrorMask} "
        + $"ErrorDetail={FormatValue(sample.ErrorDetail)}";

    private static string FormatValue<T>(T value) =>
        value?.ToString() ?? "<null>";

    private void SignalWriter()
    {
        if (Interlocked.Exchange(ref signalPending, 1) != 0)
        {
            return;
        }

        try
        {
            writeSignal.Release();
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void SafeInformation(string message)
    {
        try
        {
            logger.Information(message);
        }
        catch
        {
        }
    }

    private void SafeError(Exception exception, string message)
    {
        try
        {
            logger.Error(exception, message);
        }
        catch
        {
        }
    }

    private sealed record ConfirmedIncidentEvent(
        IncidentEvent Event,
        TaskCompletionSource<IncidentCommitResult> Completion);
}
