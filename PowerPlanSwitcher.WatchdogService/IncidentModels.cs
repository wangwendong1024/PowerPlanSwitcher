namespace PowerPlanSwitcher.WatchdogService;

internal static class IncidentRecorderPaths
{
    public static string DirectoryPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "PowerPlanSwitcher",
        "IncidentRecorder");

    public static string DatabasePath { get; } = Path.Combine(
        DirectoryPath,
        "incidents.db");
}

internal interface IIncidentEventSink
{
    void TryRecord(
        string category,
        string name,
        int severity,
        string? detail = null);

    Task<IncidentCommitResult> RecordAndCommitAsync(
        string category,
        string name,
        int severity,
        string? detail,
        TimeSpan timeout);
}

internal enum IncidentCommitResult
{
    Committed,
    Disabled,
    NotAccepting,
    QueueFull,
    TimedOut,
    Failed,
}

internal sealed class NullIncidentEventSink : IIncidentEventSink
{
    public static NullIncidentEventSink Instance { get; } = new();

    private NullIncidentEventSink()
    {
    }

    public void TryRecord(
        string category,
        string name,
        int severity,
        string? detail = null)
    {
    }

    public Task<IncidentCommitResult> RecordAndCommitAsync(
        string category,
        string name,
        int severity,
        string? detail,
        TimeSpan timeout) =>
        Task.FromResult(IncidentCommitResult.Disabled);
}

internal sealed record IncidentEvent(
    long UtcMs,
    long MonotonicMs,
    string Category,
    string Name,
    int Severity,
    string Detail);

internal sealed record IncidentSample
{
    public long UtcMs { get; init; }

    public long MonotonicMs { get; init; }

    public int DurationMs { get; init; }

    public int? CpuHundredthsPercent { get; init; }

    public long? MemoryAvailableBytes { get; init; }

    public long? MemoryTotalBytes { get; init; }

    public long UptimeMs { get; init; }

    public int? AcLineStatus { get; init; }

    public int? BatteryPercent { get; init; }

    public string? NetworkInterfaceId { get; init; }

    public string? NetworkInterfaceName { get; init; }

    public int? NetworkInterfaceIndex { get; init; }

    public int? NetworkOperationalStatus { get; init; }

    public string? Ipv4Addresses { get; init; }

    public string? DefaultGateway { get; init; }

    public bool? GatewayPingSuccess { get; init; }

    public long? GatewayRoundtripMs { get; init; }

    public long? LinkSpeedBitsPerSecond { get; init; }

    public long? BytesReceived { get; init; }

    public long? BytesSent { get; init; }

    public long? ReceiveErrors { get; init; }

    public long? SendErrors { get; init; }

    public long? ReceiveDiscards { get; init; }

    public long? SendDiscards { get; init; }

    public int? TermServiceStatus { get; init; }

    public bool? RdpPortListening { get; init; }

    public int? ActiveRemoteSessions { get; init; }

    public int? DisconnectedRemoteSessions { get; init; }

    public int ErrorMask { get; init; }

    public string ErrorDetail { get; init; } = string.Empty;
}

internal static class IncidentText
{
    public static string Limit(string? value, int maximumLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maximumLength
            ? value
            : value[..maximumLength];
    }
}
