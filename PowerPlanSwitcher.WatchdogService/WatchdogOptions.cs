namespace PowerPlanSwitcher.WatchdogService;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed class WatchdogOptions
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
    private static readonly JsonSerializerOptions JsonSerializerOptions = new()
    {
        WriteIndented = true,
    };

    public bool GatewayWatchdogEnabled { get; set; } = true;

    public string GatewayHost { get; set; } = string.Empty;

    public bool RemoteSessionWatchdogEnabled { get; set; } = true;

    public int PingIntervalSeconds { get; set; } = 10;

    public int FailureThresholdSeconds { get; set; } = 300;

    public int RemoteDisconnectThresholdSeconds { get; set; } = 300;

    public int PingTimeoutMilliseconds { get; set; } = 4000;

    public int FailureLogIntervalSeconds { get; set; } = 60;

    public int RestartDelaySeconds { get; set; }

    public bool IncidentRecorderEnabled { get; set; } = true;

    public int IncidentSampleIntervalSeconds { get; set; } = 1;

    public int IncidentRetentionDays { get; set; } = 7;

    public int IncidentMaxDatabaseMegabytes { get; set; } = 256;

    public int IncidentPingTimeoutMilliseconds { get; set; } = 750;

    [JsonIgnore]
    public bool ConfigurationLoadFailed { get; private set; }

    public static string ConfigDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "PowerPlanSwitcher");

    public static string ConfigPath { get; } = Path.Combine(
        ConfigDirectory,
        "watchdogsettings.json");

    [JsonIgnore]
    public TimeSpan PingInterval =>
        TimeSpan.FromSeconds(Math.Clamp(PingIntervalSeconds, 1, 3600));

    [JsonIgnore]
    public TimeSpan FailureThreshold =>
        TimeSpan.FromSeconds(Math.Clamp(FailureThresholdSeconds, 10, 86400));

    [JsonIgnore]
    public TimeSpan RemoteDisconnectThreshold =>
        TimeSpan.FromSeconds(Math.Clamp(
            RemoteDisconnectThresholdSeconds,
            10,
            86400));

    [JsonIgnore]
    public TimeSpan PingTimeout =>
        TimeSpan.FromMilliseconds(Math.Clamp(
            PingTimeoutMilliseconds,
            500,
            60000));

    [JsonIgnore]
    public TimeSpan FailureLogInterval =>
        TimeSpan.FromSeconds(Math.Clamp(FailureLogIntervalSeconds, 10, 3600));

    [JsonIgnore]
    public TimeSpan RestartDelay =>
        TimeSpan.FromSeconds(Math.Clamp(RestartDelaySeconds, 0, 3600));

    [JsonIgnore]
    public TimeSpan IncidentSampleInterval =>
        TimeSpan.FromSeconds(Math.Clamp(IncidentSampleIntervalSeconds, 1, 60));

    [JsonIgnore]
    public TimeSpan IncidentPingTimeout =>
        TimeSpan.FromMilliseconds(Math.Clamp(
            IncidentPingTimeoutMilliseconds,
            100,
            5000));

    [JsonIgnore]
    public int ClampedIncidentRetentionDays =>
        Math.Clamp(IncidentRetentionDays, 1, 90);

    [JsonIgnore]
    public int ClampedIncidentMaxDatabaseMegabytes =>
        Math.Clamp(IncidentMaxDatabaseMegabytes, 32, 4096);

    public static WatchdogOptions LoadOrCreate(WatchdogLogger logger)
    {
        Directory.CreateDirectory(ConfigDirectory);

        if (!File.Exists(ConfigPath))
        {
            var defaultOptions = new WatchdogOptions();
            Write(defaultOptions);
            logger.Information(
                "Created default watchdog configuration. "
                + $"ConfigPath={ConfigPath}");
            return defaultOptions;
        }

        try
        {
            var json = File.ReadAllText(ConfigPath, Encoding.UTF8);
            var options = JsonSerializer.Deserialize<WatchdogOptions>(
                json,
                JsonSerializerOptions);

            if (options is null)
            {
                throw new InvalidOperationException(
                    "Configuration file is empty.");
            }

            options.GatewayHost = options.GatewayHost?.Trim() ?? string.Empty;
            logger.Information(
                "Loaded watchdog configuration. "
                + $"ConfigPath={ConfigPath} "
                + $"GatewayWatchdogEnabled={options.GatewayWatchdogEnabled} "
                + $"GatewayHost={(string.IsNullOrWhiteSpace(options.GatewayHost) ? "<auto>" : options.GatewayHost)} "
                + $"RemoteSessionWatchdogEnabled={options.RemoteSessionWatchdogEnabled} "
                + $"IncidentRecorderEnabled={options.IncidentRecorderEnabled} "
                + $"IncidentSampleIntervalSeconds={options.IncidentSampleInterval.TotalSeconds:0}");
            return options;
        }
        catch (Exception ex)
        {
            logger.Error(
                ex,
                "Failed to read watchdog configuration. Automatic restarts are disabled; incident recording remains enabled.");
            return CreateSafeFallback();
        }
    }

    private static WatchdogOptions CreateSafeFallback() => new()
    {
        GatewayWatchdogEnabled = false,
        RemoteSessionWatchdogEnabled = false,
        IncidentRecorderEnabled = true,
        ConfigurationLoadFailed = true,
    };

    private static void Write(WatchdogOptions options)
    {
        var json = JsonSerializer.Serialize(options, JsonSerializerOptions);
        File.WriteAllText(ConfigPath, json + Environment.NewLine, Utf8NoBom);
    }
}
