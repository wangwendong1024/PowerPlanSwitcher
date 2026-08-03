# PowerPlanSwitcher Windows 7/10/11 构建与安装说明

## 结论

~~本仓库已调整为支持 `Windows 7 / Windows 10 / Windows 11` 的电源策略切换，并提供一键生成安装程序的脚本：~~

当前 x64 兼容目标为 `Windows 7 SP1 / Windows 10 / Windows 11`。除电源策略切换外，安装包还注册以 `LocalSystem` 运行的
`PowerPlanSwitcherWatchdog` 服务；该服务每秒把本机故障证据写入 SQLite：

```text
C:\ProgramData\PowerPlanSwitcher\IncidentRecorder\incidents.db
```

- 运行时目标框架：`net6.0-windows7.0`
- ~~发布方式：`win-x64` 自包含单文件（不依赖用户机器预装 .NET）~~
- 当前发布方式：`win-x64` 自包含单文件，不要求预装 .NET 运行时，但 Windows 7 仍必须满足下述系统前置依赖
- 安装器：WiX 生成 `MSI`，再由 `iExpress` 封装为一键安装 `EXE`
- SQLite provider：`Microsoft.Data.Sqlite.Core 6.0.36` 与显式固定的 `SQLitePCLRaw.bundle_e_sqlite3 2.1.12`
- SQLite native engine：`SQLite 3.53.3`，以 x64 `e_sqlite3.dll` 随安装包部署

## 支持边界与风险

.NET 6 已于 `2024-11-12` 结束官方支持。继续使用
`net6.0-windows7.0` 是为了保留 Windows 7 兼容构建，并不代表 .NET 6
或 Windows 7 重新获得安全支持。该组合应视为受控的旧系统兼容方案：

- 限制在确实不能升级操作系统的受控主机。
- 保持 Windows 7、驱动、根证书和系统补丁处于该环境可获得的最终状态。
- 在 Windows 7、Windows 10、Windows 11 真机上分别完成安装、服务和 SQLite 写入验收。
- 制定迁移到仍受支持的 Windows 与 .NET 版本的计划。

## ~~环境要求（Windows）~~

## 环境要求（构建机）

- ~~Windows 10/11 开发机（用于构建）~~
- Windows 10/11 x64 开发机
- ~~.NET SDK 6.0+~~
- 按仓库 `global.json` 使用 .NET SDK `9.0.308`；该 SDK 发布的目标运行时仍是 .NET 6.0
- 可访问 NuGet 官方源：`https://api.nuget.org/v3/index.json`
- WiX Toolset 6（通过项目 NuGet 包自动还原）
- Windows SDK 中的 `iExpress.exe`

## Windows 7 SP1 目标机前置依赖

Windows 7 仅支持 x64 SP1 目标。安装前必须确认：

1. 操作系统为 Windows 7 Service Pack 1 x64，而不是 Windows 7 RTM。
2. 已安装 Microsoft Visual C++ 2015-2019 Redistributable x64。
3. 已安装 Microsoft KB3063858 x64。
4. 已安装该主机可获得的最终 SHA-2、根证书和系统更新。

MSI 会拒绝 Windows 7 RTM，但当前 iExpress/MSI 不负责下载安装 Visual C++
运行库或 KB3063858。离线部署时必须提前准备并单独验证这些前置包。

## 一键构建安装 EXE

在仓库根目录执行：

```powershell
.\Build-Installer.ps1 -Configuration Release
```

构建产物目录：

- `artifacts/installer/PowerPlanSwitcher-Setup.exe`（推荐分发）
- `artifacts/installer/PowerPlanSwitcher.msi`
- `artifacts/publish/e_sqlite3.dll`（必须存在并进入 MSI）

SQLite 使用本机 DLL。自包含单文件并不会默认把该 DLL 永久嵌入 EXE；
`e_sqlite3.dll` 应安装在两个 EXE 的同一程序目录。不要为了追求单一物理文件启用
`IncludeNativeLibrariesForSelfExtract`，否则 `LocalSystem` 服务会依赖系统临时目录中的
`.net` 解压缓存，增加权限、杀毒软件和启动恢复风险。

## 安装器系统兼容策略

~~安装器中增加了系统版本校验：~~

- ~~允许：`Windows 7` 及以上~~
- ~~拒绝：低于 Windows 7 的系统~~

~~对应 WiX 条件：~~

~~`<Launch Condition="VersionNT &gt;= 601"`~~
~~`        Message="PowerPlanSwitcher requires Windows 7 or newer." />`~~

当前安装器要求 Windows 7 SP1 或更高版本。WiX 启动条件为：

```xml
<Launch Condition="VersionNT &gt; 601 OR (VersionNT = 601 AND ServicePackLevel &gt;= 1)"
        Message="PowerPlanSwitcher requires Windows 7 SP1 or newer." />
```

该条件只验证操作系统版本和 Windows 7 Service Pack，不验证前述 Visual C++
运行库、KB3063858，也不消除 .NET 6 与 Windows 7 已结束支持的风险。

安装器将 `PowerPlanSwitcherWatchdog` 注册为自动启动的 `LocalSystem` 服务。
服务描述同时声明自动重启监控与每秒 SQLite 故障记录能力。

## 故障记录数据与卸载策略

默认配置为：

- `IncidentRecorderEnabled=true`
- `IncidentSampleIntervalSeconds=1`
- `IncidentRetentionDays=7`
- `IncidentMaxDatabaseMegabytes=256`
- `IncidentPingTimeoutMilliseconds=750`
- SQLite `journal_mode=WAL`
- SQLite `synchronous=FULL`

数据库中的 `runs` 记录服务/采集运行边界，`samples` 保存每秒快照，
`events` 保存状态切换、失败、恢复和异常中断标记。新一次服务启动若发现上一行
`clean_stop=0` 且 `ended_utc_ms IS NULL`，会写入 `previous_run_unclean`
事件并设置 `unclean_reported=1`，从而在时间线中标记证据停止区间。

SQLite 短暂锁定时，服务用有界的 300 条样本积压队列保留已采集数据并在恢复后
批量提交；若长期不可写导致队列溢出，会写入带准确数量的 `samples_dropped`
事件。正常停止必须先结束监控 worker，再排空记录队列；未能完整落盘时不得把
本次 run 标记为正常停止。自动重启前会限时等待
`automatic_restart_requested` 事件提交，但记录器故障不会取消原有重启规则。

UI 提供“查看故障时间线…”和“导出诊断包…”。HTML 报告展示事件及最近
20 分钟样本。ZIP 必须通过 SQLite 在线备份生成一致性快照，并固定包含
`incidents.db` 与 `report.html`；HTML 和 ZIP 都必须先完成同目录临时文件再替换
目标，不能只复制 WAL 活动期间的主数据库文件。UI 对大数据库导出最多等待
5 分钟。

修改服务开关或重启 `LocalSystem` 服务属于管理员操作。需要从设置页保存这些
机器级配置时，应以管理员身份启动托盘程序；不要为了省略 UAC 而把
`watchdogsettings.json` 的写权限开放给所有普通用户。

数据库、WAL、HTML 报告、ZIP 诊断包和服务日志都属于运行时证据，位于
`C:\ProgramData\PowerPlanSwitcher`。它们不属于 MSI 文件组件，升级不得覆盖，
卸载时也必须保留，待人工归档后再删除。

本机数据库只能记录本机仍能观察到的状态，不能替代另一台电脑对该主机执行的
外部 ping 与 TCP 3389/RDP 探针。需要证明“局域网其他设备也无法访问”时，必须
同时保留第二台电脑上的独立探测日志。本地管理员仍可修改或删除数据库，因此
它是诊断证据，不是防篡改审计日志。

## 功能验证建议

~~安装后在目标系统验证以下能力：~~

安装后在每个目标系统验证：

1. 托盘菜单可读取并切换系统电源计划。
2. 规则触发（进程、接电源、空闲、启动）可正常切换电源计划。
3. 开机自启快捷方式可正常生效。
4. `PowerPlanSwitcherWatchdog` 以 `LocalSystem` 自动启动。
5. `incidents.db` 创建成功，`runs`、`samples`、`events` 存在，并且 `samples` 每秒推进。
6. SQLite 实际为 WAL + FULL，默认 7 天和 256 MB 清理策略生效。
7. 强制结束服务后再次启动，上一 run 被识别为异常中断，数据库通过 `PRAGMA quick_check`。
8. UI 时间线显示最近 100 次 run、1000 条事件和 20 分钟原始样本；自动生成的 HTML 文件名符合
   `PowerPlanSwitcher-diagnostics-yyyyMMdd-HHmmss-fff.html`，另存 ZIP
   的默认文件名符合 `PowerPlanSwitcher-diagnostics-yyyyMMdd-HHmmss.zip`。
9. ZIP 使用在线备份，可在不停止采集时独立打开并读取一致数据。
10. 临时持有 SQLite 写锁后释放，积压样本会补写；若人为压满 300 条队列，
    `samples_dropped` 的数量与缺失样本一致。
11. 服务正常停止时 worker 先结束且队列排空；强杀或落盘失败不能误写
    `clean_stop=1`。自动重启 marker 的 flush 超时只记录错误，不阻断重启。
12. MSI 中及安装目录内存在 x64 `e_sqlite3.dll`，干净目标机没有
    `DllNotFoundException`。
13. 第二台电脑的 ping/TCP 3389 探针可以与本机 UTC 时间线对齐。

~~4. 卸载后程序目录和快捷方式可正确清理。~~

14. 当前验收要求是：卸载后程序目录、快捷方式和服务注册正确清理，但
    `C:\ProgramData\PowerPlanSwitcher` 中的数据库与诊断证据保持不变。

## 代码签名（可选）

```powershell
.\scripts\New-CodeSigningCertificate.ps1 `
  -PublisherName "你的法定姓名" `
  -Password "你的密码" `
  -ValidYears 40

.\Build-Installer.ps1 `
  -Configuration Release `
  -PublisherName "你的法定姓名" `
  -SignOutput `
  -SigningCertificatePassword "你的密码"
```

SQLite 与 provider 的版本、来源和许可声明见
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
