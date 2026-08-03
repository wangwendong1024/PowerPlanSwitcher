# PowerPlanSwitcher Watchdog Service

~~PowerPlanSwitcher installs an automatic Windows service named
`PowerPlanSwitcherWatchdog`. The service runs as `LocalSystem`, so the watchdog
continues working before any user logs in and after the tray application exits.~~

PowerPlanSwitcher installs the automatic `PowerPlanSwitcherWatchdog` service
for both restart watchdogs and continuous incident recording. The service runs
as `LocalSystem`, so both functions continue before any user logs in and after
the tray application exits.

## Restart Rules

- Gateway watchdog: pings every 10 seconds. If the configured gateway remains
  unreachable for 5 continuous minutes, the service requests a forced Windows
  restart.
- Remote Desktop watchdog: after the service has observed at least one active
  RDP session, if there is no active RDP session for 5 continuous minutes, the
  service requests a forced Windows restart.
- The Remote Desktop watchdog intentionally does not reboot only because the
  machine booted with nobody connected. This avoids a boot loop.
- Incident recording is independent of both restart switches. Disabling an
  automatic restart rule does not disable collection of diagnostic evidence.

## Incident Recorder

The service records a local health sample every second in this SQLite database:

```text
C:\ProgramData\PowerPlanSwitcher\IncidentRecorder\incidents.db
```

The three primary tables have separate responsibilities:

- `runs`: one row per recorder/service lifetime, including its start/boot
  boundary, process/version identity and clean or abnormal end state. A row
  with `clean_stop=0` and `ended_utc_ms IS NULL` is an unfinished run; its last
  heartbeat is derived from the newest related `samples.utc_ms` value.
- `samples`: bounded one-second snapshots of the last-known system, network,
  gateway, RDP listener/service and session state.
- `events`: lifecycle, network/RDP/power state transitions, Windows service
  power notifications, failure/recovery and automatic-restart markers used by
  the human-readable timeline.

Each record uses UTC time, and run-relative monotonic timing is retained where
needed to avoid confusing a wall-clock adjustment with a diagnostic gap.

At startup, the recorder examines the preceding `runs` row. If that row has
`clean_stop=0` and `ended_utc_ms IS NULL`, the new run writes a
`previous_run_unclean` event and sets the preceding row's
`unclean_reported=1`. The last heartbeat/sample boundary is preserved. This
establishes that evidence collection stopped before the later boot; it does not
claim that the forced power cycle itself caused the original RDP or network
loss.

### Durability and Retention

SQLite is configured for:

```sql
PRAGMA journal_mode=WAL;
PRAGMA synchronous=FULL;
```

~~The service uses a single writer and commits the one-second diagnostic batch
as one transaction.~~

The service uses a single writer and a bounded 300-sample memory backlog. A
temporary SQLite busy/lock condition retains captured samples for a later batch
transaction instead of replacing them with only the newest sample. If a long
write outage exhausts that backlog, the oldest samples are dropped and a
`samples_dropped` event records the exact missing count. WAL keeps the tray UI
reader from blocking normal collection, while `FULL` favors evidence durability
over maximum write throughput.

Before an automatic watchdog restart invokes `shutdown.exe`, the
`automatic_restart_requested` event is flushed with a bounded wait. A flush
failure never disables the existing restart rule, but it is also written to the
service text log. During an orderly service stop, the watchdog worker stops
first; only then does the recorder drain its queues and mark the run clean. A
writer or worker stop failure leaves the run unfinished so the next start can
report an abnormal gap instead of a false clean stop.

Default retention is 7 days with a 256 MB database cap. The oldest completed
diagnostic data is pruned when either boundary is exceeded, while the current
run and newest incident window are retained. These defaults are controlled by:

- `IncidentRecorderEnabled=true`
- `IncidentSampleIntervalSeconds=1`
- `IncidentRetentionDays=7`
- `IncidentMaxDatabaseMegabytes=256`
- `IncidentPingTimeoutMilliseconds=750`

### Timeline and Diagnostic Bundle

The settings dialog uses the following labels:

- `Enable incident recorder (one-second sampling)` / `启用故障记录器（每秒采样）`
- `View incident timeline...` / `查看故障时间线…`
- `Export diagnostic bundle...` / `导出诊断包…`

The timeline shows `runs` and transition-oriented `events` first, with the
newest raw `samples` below them. The standalone HTML report includes up to 100
runs, the newest 1000 events and the most recent 20 minutes of samples. A report
or bundle can also be created non-interactively:

```powershell
PowerPlanSwitcher.WatchdogService.exe --diagnostics-report <htmlPath>
PowerPlanSwitcher.WatchdogService.exe --export-diagnostics <zipPath>
```

Default output names are:

```text
PowerPlanSwitcher-diagnostics-yyyyMMdd-HHmmss-fff.html
PowerPlanSwitcher-diagnostics-yyyyMMdd-HHmmss.zip
```

Export uses the SQLite online-backup API to create a transactionally consistent
database snapshot. The ZIP contains the fixed entries `incidents.db` and
`report.html`. Report and ZIP output are first completed in a sibling temporary
file and then promoted, so an interrupted export does not leave a half-written
target. The settings UI allows up to five minutes for a large 256 MB export.
Do not diagnose by copying only the live database; with WAL active, the newest
committed evidence can also reside in `incidents.db-wal`.

### Local-Evidence Boundary

This database records what the monitored computer could still observe. It
cannot prove that another LAN device could ping the computer or connect to TCP
3389 while the monitored OS, NIC or entire machine was frozen.

The database is local diagnostic evidence, not a tamper-evident audit log;
local administrators can still alter or remove it.

For end-to-end evidence, run an independent one-second ping and TCP 3389/RDP
probe on a second computer. Preserve its timestamps and logs with the local ZIP
so the two timelines can be correlated after recovery.

## Configuration

~~The tray app settings dialog includes independent checkboxes for gateway
watchdog and Remote Desktop watchdog. Saving the dialog writes the machine-level
service configuration below and attempts to restart `PowerPlanSwitcherWatchdog`
so the change takes effect.~~

The tray app settings dialog includes independent checkboxes for gateway
watchdog and Remote Desktop watchdog, plus the incident-recorder controls.
~~Saving the dialog writes the machine-level service configuration below and
attempts to restart `PowerPlanSwitcherWatchdog` so the change takes effect.~~

Changing these machine-level switches and restarting the LocalSystem service
requires an elevated administrator session. If the tray app is not elevated,
the dialog reports the access failure and leaves the existing service
configuration in place; do not grant all standard users write access to this
file because it controls automatic system restart behavior.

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
  "RestartDelaySeconds": 0,
  "IncidentRecorderEnabled": true,
  "IncidentSampleIntervalSeconds": 1,
  "IncidentRetentionDays": 7,
  "IncidentMaxDatabaseMegabytes": 256,
  "IncidentPingTimeoutMilliseconds": 750
}
```

Set `GatewayHost` to a fixed gateway IP such as `192.168.22.1`, or leave it
empty to auto-detect the active IPv4 default gateway. Auto-detection prefers
private LAN gateways such as `192.168.x.x`, `10.x.x.x`, and `172.16-31.x.x`
over tunnel gateways. Restart the service after editing this file.

~~`GatewayWatchdogEnabled` and `RemoteSessionWatchdogEnabled` are independent
switches. Set either value to `false` to disable only that watchdog and keep the
other one running.~~

`GatewayWatchdogEnabled`, `RemoteSessionWatchdogEnabled` and
`IncidentRecorderEnabled` are independent switches. Set either restart value to
`false` to disable only that restart rule and keep evidence collection running.

If the JSON cannot be read or parsed, both automatic-restart rules fail closed
to `false`, while incident recording remains enabled. The parse failure is also
written to the legacy service log so a malformed configuration cannot silently
turn a restart rule on.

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

~~Logs are written here:~~

Legacy text logs continue to be written here:

```text
C:\ProgramData\PowerPlanSwitcher\WatchdogService\Logs\watchdog-YYYYMMDD.log
```

After installation, verify that the service is running and that the SQLite
database, its WAL sidecars during activity, and advancing samples are present.
Use the UI or online-backup command for export rather than opening a writable
connection with an unrelated SQLite tool.

## Upgrade and Uninstall Evidence Policy

The MSI owns the application binaries and service registration. The database,
WAL files, exported reports/ZIP files and legacy logs are runtime evidence under
`C:\ProgramData\PowerPlanSwitcher`; they are intentionally not MSI components.

Uninstall removes the service and installed program files but preserves the
runtime database and diagnostic evidence. Archive or delete that directory only
after the evidence is no longer needed. A reinstall or upgrade must not replace
an existing incident database.

Windows 7 deployments require Windows 7 SP1 x64 and the legacy prerequisites in
[INSTALL_WINDOWS_7_10_11.md](INSTALL_WINDOWS_7_10_11.md). SQLite provider and
native-engine license details are in
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
