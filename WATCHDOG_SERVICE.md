# PowerPlanSwitcher Watchdog Service

PowerPlanSwitcher installs an automatic Windows service named
`PowerPlanSwitcherWatchdog`. The service runs as `LocalSystem`, so the watchdog
continues working before any user logs in and after the tray application exits.

## Restart Rules

- Gateway watchdog: pings every 10 seconds. If the configured gateway remains
  unreachable for 5 continuous minutes, the service requests a forced Windows
  restart.
- Remote Desktop watchdog: after the service has observed at least one active
  RDP session, if there is no active RDP session for 5 continuous minutes, the
  service requests a forced Windows restart.
- The Remote Desktop watchdog intentionally does not reboot only because the
  machine booted with nobody connected. This avoids a boot loop.

## Configuration

The tray app settings dialog includes independent checkboxes for gateway
watchdog and Remote Desktop watchdog. Saving the dialog writes the machine-level
service configuration below and attempts to restart `PowerPlanSwitcherWatchdog`
so the change takes effect.

The service uses machine-level configuration:

```text
C:\ProgramData\PowerPlanSwitcher\watchdogsettings.json
```

Default configuration:

```json
{
  "GatewayWatchdogEnabled": true,
  "GatewayHost": "",
  "RemoteSessionWatchdogEnabled": true,
  "PingIntervalSeconds": 10,
  "FailureThresholdSeconds": 300,
  "RemoteDisconnectThresholdSeconds": 300,
  "PingTimeoutMilliseconds": 4000,
  "FailureLogIntervalSeconds": 60,
  "RestartDelaySeconds": 0
}
```

Set `GatewayHost` to a fixed gateway IP such as `192.168.22.1`, or leave it
empty to auto-detect the active IPv4 default gateway. Auto-detection prefers
private LAN gateways such as `192.168.x.x`, `10.x.x.x`, and `172.16-31.x.x`
over tunnel gateways. Restart the service after editing this file.

`GatewayWatchdogEnabled` and `RemoteSessionWatchdogEnabled` are independent
switches. Set either value to `false` to disable only that watchdog and keep the
other one running.

## Operations

```powershell
sc.exe query PowerPlanSwitcherWatchdog
sc.exe stop PowerPlanSwitcherWatchdog
sc.exe start PowerPlanSwitcherWatchdog
```

Run a one-time diagnostic check without installing or starting the service:

```powershell
PowerPlanSwitcher.WatchdogService.exe --once
```

Logs are written here:

```text
C:\ProgramData\PowerPlanSwitcher\WatchdogService\Logs\watchdog-YYYYMMDD.log
```
