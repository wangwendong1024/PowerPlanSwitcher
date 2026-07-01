namespace PowerPlanSwitcher;

using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using PowerPlanSwitcher.Properties;
using Serilog;
using SystemManagement;

internal sealed class GatewayWatchdogMonitor : IGatewayWatchdogMonitor, IDisposable
{
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FailureThreshold = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan FailureLogInterval = TimeSpan.FromMinutes(1);

    private readonly object syncRoot = new();
    private readonly ISystemManager systemManager;

    private CancellationTokenSource? cancellationTokenSource;
    private Task? monitorTask;
    private bool lifecycleStarted;
    private bool settingsEnabled;
    private bool restartRequested;
    private string configuredGatewayHost = string.Empty;
    private string? currentTarget;
    private DateTimeOffset? firstFailureUtc;
    private DateTimeOffset lastFailureLogUtc = DateTimeOffset.MinValue;

    public GatewayWatchdogMonitor(ISystemManager systemManager)
    {
        this.systemManager = systemManager;
        Settings.Default.PropertyChanged += Settings_PropertyChanged;
    }

    public void StartMonitoring()
    {
        lock (syncRoot)
        {
            lifecycleStarted = true;
            ApplySettingsLocked();
        }
    }

    public void StopMonitoring()
    {
        lock (syncRoot)
        {
            lifecycleStarted = false;
            StopWorkerLocked();
        }
    }

    private void Settings_PropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not nameof(Settings.Default.GatewayWatchdogEnabled)
            and not nameof(Settings.Default.GatewayWatchdogHost))
        {
            return;
        }

        lock (syncRoot)
        {
            ApplySettingsLocked();
        }
    }

    private void ApplySettingsLocked()
    {
        var newEnabled = Settings.Default.GatewayWatchdogEnabled;
        var newGatewayHost = NormalizeGatewayHost(
            Settings.Default.GatewayWatchdogHost);
        var changed = settingsEnabled != newEnabled
            || !string.Equals(
                configuredGatewayHost,
                newGatewayHost,
                StringComparison.OrdinalIgnoreCase);

        settingsEnabled = newEnabled;
        configuredGatewayHost = newGatewayHost;

        if (changed)
        {
            ResetFailureStateLocked();
            Log.ForContext("EventType", "GatewayWatchdog.ConfigurationChanged")
                .Information(
                    "Gateway watchdog configuration changed. Enabled={Enabled} GatewayHost={GatewayHost}",
                    settingsEnabled,
                    string.IsNullOrWhiteSpace(configuredGatewayHost)
                        ? "<auto>"
                        : configuredGatewayHost);
        }

        if (!lifecycleStarted || !settingsEnabled)
        {
            StopWorkerLocked();
            return;
        }

        StartWorkerLocked();
    }

    private void StartWorkerLocked()
    {
        if (monitorTask is not null)
        {
            return;
        }

        cancellationTokenSource = new CancellationTokenSource();
        monitorTask = Task.Run(
            () => MonitorLoopAsync(cancellationTokenSource.Token),
            cancellationTokenSource.Token);

        Log.ForContext("EventType", "GatewayWatchdog.Started")
            .Information(
                "Gateway watchdog started. PingIntervalSeconds={PingIntervalSeconds} FailureThresholdSeconds={FailureThresholdSeconds}",
                PingInterval.TotalSeconds,
                FailureThreshold.TotalSeconds);
    }

    private void StopWorkerLocked()
    {
        if (cancellationTokenSource is null && monitorTask is null)
        {
            return;
        }

        cancellationTokenSource?.Cancel();
        cancellationTokenSource = null;
        monitorTask = null;
        ResetFailureStateLocked();

        Log.ForContext("EventType", "GatewayWatchdog.Stopped")
            .Information("Gateway watchdog stopped.");
    }

    private void ResetFailureStateLocked()
    {
        firstFailureUtc = null;
        lastFailureLogUtc = DateTimeOffset.MinValue;
        currentTarget = null;
        restartRequested = false;
    }

    private async Task MonitorLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(PingInterval);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await CheckGatewayAsync(cancellationToken).ConfigureAwait(false);
                await timer.WaitForNextTickAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal path when monitoring is disabled or the app exits.
        }
    }

    private async Task CheckGatewayAsync(CancellationToken cancellationToken)
    {
        GatewayPingResult result;
        try
        {
            var target = ResolveGatewayTarget();
            result = string.IsNullOrWhiteSpace(target)
                ? GatewayPingResult.Failure(
                    "<auto>",
                    "No active IPv4 default gateway was found.")
                : await PingGatewayAsync(target, cancellationToken)
                    .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.ForContext("EventType", "GatewayWatchdog.Error")
                .Error(ex, "Gateway watchdog ping cycle failed.");
            result = GatewayPingResult.Failure("<unknown>", ex.Message);
        }

        if (HandlePingResult(result, out var restartReason))
        {
            RequestRestart(restartReason);
        }
    }

    private bool HandlePingResult(
        GatewayPingResult result,
        out string restartReason)
    {
        restartReason = string.Empty;

        lock (syncRoot)
        {
            if (!lifecycleStarted || !settingsEnabled || restartRequested)
            {
                return false;
            }

            if (!string.Equals(
                currentTarget,
                result.Target,
                StringComparison.OrdinalIgnoreCase))
            {
                currentTarget = result.Target;
                firstFailureUtc = null;
                lastFailureLogUtc = DateTimeOffset.MinValue;

                Log.ForContext("EventType", "GatewayWatchdog.TargetChanged")
                    .Information(
                        "Gateway watchdog target changed. Target={Target}",
                        currentTarget);
            }

            if (result.Success)
            {
                if (firstFailureUtc is not null)
                {
                    Log.ForContext("EventType", "GatewayWatchdog.Recovered")
                        .Information(
                            "Gateway ping recovered. Target={Target}",
                            result.Target);
                }

                firstFailureUtc = null;
                lastFailureLogUtc = DateTimeOffset.MinValue;
                return false;
            }

            var now = DateTimeOffset.UtcNow;
            firstFailureUtc ??= now;
            var failureDuration = now - firstFailureUtc.Value;

            if (now - lastFailureLogUtc >= FailureLogInterval)
            {
                lastFailureLogUtc = now;
                Log.ForContext("EventType", "GatewayWatchdog.PingFailed")
                    .Warning(
                        "Gateway ping failed. Target={Target} FailureDurationSeconds={FailureDurationSeconds} Reason={Reason}",
                        result.Target,
                        Math.Round(failureDuration.TotalSeconds),
                        result.FailureReason);
            }

            if (failureDuration < FailureThreshold)
            {
                return false;
            }

            restartRequested = true;
            restartReason =
                $"PowerPlanSwitcher gateway watchdog: {result.Target} unreachable for at least {FailureThreshold.TotalMinutes:0} minutes.";

            Log.ForContext("EventType", "GatewayWatchdog.RestartThresholdReached")
                .Error(
                    "Gateway watchdog restart threshold reached. Target={Target} FailureDurationSeconds={FailureDurationSeconds}",
                    result.Target,
                    Math.Round(failureDuration.TotalSeconds));

            return true;
        }
    }

    private void RequestRestart(string restartReason)
    {
        try
        {
            systemManager.RestartComputer(restartReason);
        }
        catch (Exception ex)
        {
            lock (syncRoot)
            {
                restartRequested = false;
            }

            Log.ForContext("EventType", "GatewayWatchdog.RestartFailed")
                .Error(ex, "Failed to request system restart.");
        }
    }

    private string? ResolveGatewayTarget()
    {
        string configuredHost;
        lock (syncRoot)
        {
            configuredHost = configuredGatewayHost;
        }

        return string.IsNullOrWhiteSpace(configuredHost)
            ? ResolveDefaultGatewayHost()
            : configuredHost;
    }

    private static async Task<GatewayPingResult> PingGatewayAsync(
        string target,
        CancellationToken cancellationToken)
    {
        using var ping = new Ping();
        using var _ = cancellationToken.Register(ping.SendAsyncCancel);

        try
        {
            var reply = await ping.SendPingAsync(
                target,
                (int)PingTimeout.TotalMilliseconds).ConfigureAwait(false);

            return reply.Status == IPStatus.Success
                ? GatewayPingResult.SuccessResult(target)
                : GatewayPingResult.Failure(
                    target,
                    $"Ping status: {reply.Status}");
        }
        catch (PingException ex)
        {
            return GatewayPingResult.Failure(target, ex.Message);
        }
    }

    private static string? ResolveDefaultGatewayHost()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(networkInterface =>
                networkInterface.OperationalStatus == OperationalStatus.Up
                && networkInterface.NetworkInterfaceType
                    is not NetworkInterfaceType.Loopback
                    and not NetworkInterfaceType.Tunnel)
            .SelectMany(networkInterface =>
                networkInterface.GetIPProperties().GatewayAddresses)
            .Select(gateway => gateway.Address)
            .Where(address =>
                address.AddressFamily
                    == System.Net.Sockets.AddressFamily.InterNetwork
                && !IPAddress.Any.Equals(address)
                && !IPAddress.None.Equals(address))
            .OrderByDescending(IsPrivateIpv4Address)
            .ThenBy(IsBenchmarkIpv4Address)
            .Select(address => address.ToString())
            .FirstOrDefault();
    }

    private static bool IsPrivateIpv4Address(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || bytes[0] == 192 && bytes[1] == 168
            || bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31;
    }

    private static bool IsBenchmarkIpv4Address(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19);
    }

    private static string NormalizeGatewayHost(string? gatewayHost) =>
        gatewayHost?.Trim() ?? string.Empty;

    public void Dispose()
    {
        Settings.Default.PropertyChanged -= Settings_PropertyChanged;
        StopMonitoring();
    }

    private sealed record GatewayPingResult(
        string Target,
        bool Success,
        string FailureReason)
    {
        public static GatewayPingResult SuccessResult(string target) =>
            new(target, true, string.Empty);

        public static GatewayPingResult Failure(
            string target,
            string failureReason) =>
            new(target, false, failureReason);
    }
}
