namespace PowerPlanSwitcher;

using System.Diagnostics;
using System.Text;
using System.Text.Json;

internal sealed class WatchdogServiceConfiguration
{
    private const string ServiceName = "PowerPlanSwitcherWatchdog";
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
    private static readonly JsonSerializerOptions JsonSerializerOptions = new()
    {
        WriteIndented = true,
    };

    public bool GatewayWatchdogEnabled { get; set; } = true;

    public string GatewayHost { get; set; } = string.Empty;

    public bool RemoteSessionWatchdogEnabled { get; set; } = true;

    public bool IncidentRecorderEnabled { get; set; } = true;

    public int IncidentSampleIntervalSeconds { get; set; } = 1;

    public int IncidentRetentionDays { get; set; } = 7;

    public int IncidentMaxDatabaseMegabytes { get; set; } = 256;

    public int IncidentPingTimeoutMilliseconds { get; set; } = 750;

    public int PingIntervalSeconds { get; set; } = 10;

    public int FailureThresholdSeconds { get; set; } = 300;

    public int RemoteDisconnectThresholdSeconds { get; set; } = 300;

    public int PingTimeoutMilliseconds { get; set; } = 4000;

    public int FailureLogIntervalSeconds { get; set; } = 60;

    public int RestartDelaySeconds { get; set; }

    public static string ConfigDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "PowerPlanSwitcher");

    public static string ConfigPath { get; } = Path.Combine(
        ConfigDirectory,
        "watchdogsettings.json");

    public static WatchdogServiceConfiguration LoadOrDefault()
    {
        if (!File.Exists(ConfigPath))
        {
            return new WatchdogServiceConfiguration();
        }

        try
        {
            var json = File.ReadAllText(ConfigPath, Encoding.UTF8);
            var configuration =
                JsonSerializer.Deserialize<WatchdogServiceConfiguration>(
                    json,
                    JsonSerializerOptions);

            if (configuration is null)
            {
                return new WatchdogServiceConfiguration();
            }

            configuration.GatewayHost =
                configuration.GatewayHost?.Trim() ?? string.Empty;
            return configuration;
        }
        catch
        {
            return CreateSafeFallback();
        }
    }

    private static WatchdogServiceConfiguration CreateSafeFallback() => new()
    {
        GatewayWatchdogEnabled = false,
        RemoteSessionWatchdogEnabled = false,
        IncidentRecorderEnabled = true,
    };

    public ServiceConfigurationApplyResult SaveAndRestartService()
    {
        try
        {
            Directory.CreateDirectory(ConfigDirectory);
            GatewayHost = GatewayHost?.Trim() ?? string.Empty;
            var json = JsonSerializer.Serialize(this, JsonSerializerOptions);
            File.WriteAllText(ConfigPath, json + Environment.NewLine, Utf8NoBom);
        }
        catch (Exception ex)
        {
            return ServiceConfigurationApplyResult.Failed(
                $"Failed to save watchdog service configuration: {ex.Message}");
        }

        try
        {
            if (!IsServiceInstalled())
            {
                return ServiceConfigurationApplyResult.Succeeded(
                    "Service is not installed yet.");
            }

            StopServiceIfRunning();
            StartService();
            return ServiceConfigurationApplyResult.Succeeded(
                "Service configuration saved and service restarted.");
        }
        catch (Exception ex)
        {
            return ServiceConfigurationApplyResult.Failed(
                $"Configuration was saved, but service restart failed: {ex.Message}");
        }
    }

    private static bool IsServiceInstalled()
    {
        var result = RunSc("query", ServiceName);
        return result.ExitCode == 0;
    }

    private static void StopServiceIfRunning()
    {
        var stopResult = RunSc("stop", ServiceName);
        if (stopResult.ExitCode is not 0 and not 1062)
        {
            throw new InvalidOperationException(stopResult.Message);
        }

        WaitForServiceState("STOPPED", TimeSpan.FromSeconds(20));
    }

    private static void StartService()
    {
        var startResult = RunSc("start", ServiceName);
        if (startResult.ExitCode is not 0 and not 1056)
        {
            throw new InvalidOperationException(startResult.Message);
        }
    }

    private static void WaitForServiceState(string state, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var result = RunSc("query", ServiceName);
            if (result.Output.Contains(state, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            Thread.Sleep(500);
        }
    }

    private static ScResult RunSc(params string[] arguments)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = "sc.exe",
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };

        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        process.Start();
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        if (!process.WaitForExit((int)TimeSpan.FromSeconds(15).TotalMilliseconds))
        {
            try
            {
                process.Kill();
            }
            catch
            {
                // The process may have exited after the timeout check.
            }

            return new ScResult(
                -1,
                output,
                $"sc.exe timed out. Output={output.Trim()} Error={error.Trim()}");
        }

        return new ScResult(
            process.ExitCode,
            output,
            string.IsNullOrWhiteSpace(error)
                ? output.Trim()
                : error.Trim());
    }

    private sealed record ScResult(int ExitCode, string Output, string Message);
}

internal sealed record ServiceConfigurationApplyResult(
    bool Success,
    string Message)
{
    public static ServiceConfigurationApplyResult Succeeded(string message) =>
        new(true, message);

    public static ServiceConfigurationApplyResult Failed(string message) =>
        new(false, message);
}
