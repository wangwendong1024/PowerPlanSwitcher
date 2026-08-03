# PowerPlanSwitcher

[![Build status](https://ci.appveyor.com/api/projects/status/k4umrwnp4grsp164/branch/main?svg=true)](https://ci.appveyor.com/project/SebastianBecker2/powerplanswitcher/branch/main)

Configure visibility, icon and global hotkey for your Windows power plans in the settings dialog.

<img width="707" height="353" alt="image" src="https://github.com/user-attachments/assets/33c0498f-782a-468c-9fd5-cecdb458a9a7" />

Switch your power plan easily and quickly by clicking the tray-icon.

<img width="383" height="229" alt="image" src="https://github.com/user-attachments/assets/393e5673-2456-4cfd-98d5-8e77233deebd" />

Or let PowerPlanSwitcher automatically switch between power plans depending on what you do.

## ~~Watchdog service~~

## Watchdog service and incident recorder

The MSI installs `PowerPlanSwitcherWatchdog` as an automatic Windows service.

~~It runs before user logon and can restart Windows when the configured gateway stays unreachable or when a previously active Remote Desktop session remains disconnected for 5 minutes.~~

The service still provides those watchdog actions, runs as `LocalSystem` before
user logon, and independently records local diagnostic evidence every second.
The SQLite database is stored at:

```text
C:\ProgramData\PowerPlanSwitcher\IncidentRecorder\incidents.db
```

The database records service and boot boundaries in `runs`, one-second health
snapshots in `samples`, and state changes or significant failures in `events`.
An unfinished prior run is recognized after the next service start so that the
timeline can mark the interval that ended abnormally instead of treating the
later forced restart as the original cause.

The defaults retain the newest 7 days and cap the database at 256 MB. SQLite
uses WAL mode with `synchronous=FULL` for power-loss-oriented durability. The
recorder retains a bounded sample backlog across temporary database locks and
writes an explicit `samples_dropped` event if that backlog ever overflows. The
settings dialog exposes these commands:

- `Enable incident recorder (one-second sampling)`
- `View incident timeline...`
- `Export diagnostic bundle...`

The timeline reads a consistent view of recorded runs, events and samples. The
export command uses SQLite online backup and a sibling temporary output to
create a consistent diagnostic ZIP without exposing a half-written target; it
does not copy only a live `.db` file while WAL is active. Runtime evidence under
`C:\ProgramData\PowerPlanSwitcher` is intentionally retained when the MSI is
uninstalled.

Local recording cannot prove whether another LAN computer could ping this host
or open its RDP port while the host was frozen or disconnected. For that proof,
run an independent ping/TCP 3389 probe on a second computer and retain its log
beside the local diagnostic bundle.

~~See [WATCHDOG_SERVICE.md](WATCHDOG_SERVICE.md) for configuration, logs and verification commands.~~

See [WATCHDOG_SERVICE.md](WATCHDOG_SERVICE.md) for configuration, schema roles,
operations and diagnostic export details.

## Using rules to automatically switch power plans

Create a list of rules that determine which power plan should be active. Rules will be triggered by various events but only the first rule in the list with a trigger of 1 or higher, determines the power plan.

<img width="707" height="353" alt="image" src="https://github.com/user-attachments/assets/f432d005-7de7-4b2b-bdb0-502b5bb9c41a" />

Create rules that switch Windows power plans based on:

- ProcessRule: Processes being created or terminated

<img width="671" height="241" alt="image" src="https://github.com/user-attachments/assets/04d67658-fa1d-4d1d-8fd5-f6d180db1308" />

- PowerLineRule: Plugging or unplugging your laptop from power

<img width="671" height="186" alt="image" src="https://github.com/user-attachments/assets/b4966c3f-d179-4c8f-bef0-b64f4a39f7e2" />

- IdleRule: No user input happening for a configurable amount of time

<img width="671" height="249" alt="image" src="https://github.com/user-attachments/assets/326a2f9e-d63b-414c-824f-201489c86a67" />

- StartupRule: PowerPlanSwitcher being started

<img width="671" height="153" alt="image" src="https://github.com/user-attachments/assets/479e1770-6074-4b43-addd-c7fa49eb63b5" />

- ShutdownRule: Windows initiating a shutdown

<img width="671" height="153" alt="image" src="https://github.com/user-attachments/assets/a08f3430-6901-42ea-ba80-62ffef428bb9" />

Furher settings allow you to:

- Configure a global hotkey to cycle through your power plans.
- Set your prefered color theme.
- Specify the display of notifications when a power plan is switched by a rule or a hotkey press.
- Activate extended logging.

<img width="707" height="351" alt="image" src="https://github.com/user-attachments/assets/884ee63a-1c6e-402c-9a1a-e112f8785050" />

PowerPlanSwitcher is using the following tools, resources and libraries:

- ~~[.NET 8](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-8)~~
- [.NET 6.0.36](https://dotnet.microsoft.com/en-us/download/dotnet/6.0), retained for the Windows 7 compatibility build even though .NET 6 reached end of support on 2024-11-12
- [Microsoft.Data.Sqlite](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/)
- [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw)
- [Newtonsoft.Json](https://www.newtonsoft.com/json)
- The amazing [FatCow IconPack](https://www.fatcow.com/free-icons)
- [WindowsAPICodePack](https://github.com/contre/Windows-API-Code-Pack-1.1)
- [Vanara](https://github.com/dahall/Vanara)
- [Serilog](https://serilog.net/)
- [SevenZipSharp](https://github.com/squid-box/SevenZipSharp)
- [WiX Toolset 6](https://wixtoolset.org/)
- [HotkeyManager](https://github.com/SebastianBecker2/HotkeyManager)
- [DotNet.Glob](https://github.com/dazinator/DotNet.Glob)
- [AutoFac](https://autofac.org/)

Windows 7 installations require Windows 7 SP1 x64 and the prerequisites listed
in [INSTALL_WINDOWS_7_10_11.md](INSTALL_WINDOWS_7_10_11.md). Third-party SQLite
versions and license notices are recorded in
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
