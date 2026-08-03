---
name: windows-power-strategy-win7-win10-win11
description: Bilingual skill (中文/English) to implement and verify Windows 7 SP1/10/11 power management compatibility, the SQLite incident recorder, installer constraints, and build checks.
---

# Windows 7/10/11 Power Strategy Skill (中文/English)

## Language Select / 语言选择

- `LANG=zh` -> 使用中文说明执行
- `LANG=en` -> Use English instructions
- 默认推荐：`LANG=zh`

---

## 中文版（LANG=zh）

### 目标

将项目调整为可在 `Windows 7 SP1 / Windows 10 / Windows 11` 上运行的电源管理策略应用，并可输出可安装程序；同时验证每秒 SQLite 故障记录器和代码适配结论。

### 触发场景

- 用户要求支持 Win7/Win10/Win11。
- 用户要求“电源管理策略适配”或“安装包可在旧系统运行”。
- 用户要求检查当前代码是否已适配多版本 Windows。

### 执行步骤

1. 确认框架与安装器约束
   - 核心项目：`net6.0-windows7.0`
   - 测试项目（如 `RuleManagementTest`）：`net8.0-windows`
   - ~~安装器最低版本条件：`VersionNT >= 601`~~
   - 当前安装器条件：`VersionNT > 601 OR (VersionNT = 601 AND ServicePackLevel >= 1)`
   - 发布目标保持 `win-x64`，建议 self-contained
   - SQLite 固定 `Microsoft.Data.Sqlite.Core 6.0.36` 与 `SQLitePCLRaw.bundle_e_sqlite3 2.1.12`
2. 校验 .NET 6 兼容 API
   - `nint.Zero` -> `IntPtr.Zero`
   - `ThrowIfLessThanOrEqual` -> `if + throw`
   - 句柄比较用 `DangerousGetHandle() != IntPtr.Zero`
   - `IntPtr` 不与 `0` 比较
3. 执行检查与构建

```powershell
rg "<TargetFramework>net6.0-windows7.0</TargetFramework>" -g "*.csproj"
rg "VersionNT\s*&gt;=\s*601|Windows 7 or newer" Setup -g "*.wxs"
dotnet build .\PowerPlanSwitcher\PowerPlanSwitcher.csproj -c Release
dotnet build .\RuleManagementTest\RuleManagementTest.csproj -c Release
dotnet test .\PowerPlanSwitcher.WatchdogService.Tests\PowerPlanSwitcher.WatchdogService.Tests.csproj -c Release -p:Platform=x64
dotnet build .\PowerPlanSwitcher.sln -c Release
powershell -ExecutionPolicy Bypass -File .\Build-Installer.ps1 -Configuration Release
dotnet list .\PowerPlanSwitcher.WatchdogService package --vulnerable --include-transitive --source https://api.nuget.org/v3/index.json
```

### 判定标准

- 通过：主程序、核心库、故障记录器批量补写/异常边界测试和安装器构建成功；自动重启 marker 在 `shutdown.exe` 前有界 flush；导出原子完成；生成安装包，且 `artifacts/publish/e_sqlite3.dll` 存在
- 部分通过：主程序链路可构建，但测试项目依赖包存在兼容冲突

### 常见问题速查

- `Microsoft.NET.Test.Sdk doesn't support net6.0-windows7.0` -> 测试项目改为 `net8.0-windows`
- `project.assets.json ... target for .../win-x64` -> 先 `dotnet restore <project> --runtime win-x64`
- WiX `project.assets.json file does not exist` -> 先 `dotnet restore .\Setup\Setup.wixproj`

---

## English Version (LANG=en)

### Goal

Make the project compatible with `Windows 7 / Windows 10 / Windows 11` power management behavior, produce installable artifacts, and run compatibility checks with clear pass/fail criteria.

### When to Use

- User asks for Win7/Win10/Win11 support.
- User asks for power policy compatibility or legacy Windows installer support.
- User asks to verify compatibility status in current codebase.

### Steps

1. Confirm framework and installer constraints
   - App/runtime projects: `net6.0-windows7.0`
   - Test projects (e.g. `RuleManagementTest`): `net8.0-windows`
   - ~~Installer minimum OS: `VersionNT >= 601`~~
   - Current condition: `VersionNT > 601 OR (VersionNT = 601 AND ServicePackLevel >= 1)`
   - Keep `win-x64` publishing target, prefer self-contained output
   - Pin `Microsoft.Data.Sqlite.Core 6.0.36` and `SQLitePCLRaw.bundle_e_sqlite3 2.1.12`
2. Fix .NET 6 API compatibility
   - Replace `nint.Zero` with `IntPtr.Zero`
   - Replace `ThrowIfLessThanOrEqual` with classic `if + throw`
   - Compare handles with `DangerousGetHandle() != IntPtr.Zero`
   - Avoid comparing `IntPtr` directly with `0`
3. Run checks and builds

```powershell
rg "<TargetFramework>net6.0-windows7.0</TargetFramework>" -g "*.csproj"
rg "VersionNT\s*&gt;=\s*601|Windows 7 or newer" Setup -g "*.wxs"
dotnet build .\PowerPlanSwitcher\PowerPlanSwitcher.csproj -c Release
dotnet build .\RuleManagementTest\RuleManagementTest.csproj -c Release
dotnet test .\PowerPlanSwitcher.WatchdogService.Tests\PowerPlanSwitcher.WatchdogService.Tests.csproj -c Release -p:Platform=x64
dotnet build .\PowerPlanSwitcher.sln -c Release
powershell -ExecutionPolicy Bypass -File .\Build-Installer.ps1 -Configuration Release
dotnet list .\PowerPlanSwitcher.WatchdogService package --vulnerable --include-transitive --source https://api.nuget.org/v3/index.json
```

### Success Criteria

- Pass: app/core/incident-recorder backlog and abnormal-boundary tests/installer succeed; the automatic-restart marker is flushed before `shutdown.exe`; export promotion is atomic; both installers are generated; and `artifacts/publish/e_sqlite3.dll` exists.
- Partial pass: app path builds, but test dependencies are incompatible.

### Quick Troubleshooting

- `Microsoft.NET.Test.Sdk doesn't support net6.0-windows7.0` -> move tests to `net8.0-windows`
- `project.assets.json ... target for .../win-x64` -> run `dotnet restore <project> --runtime win-x64` first
- WiX `project.assets.json file does not exist` -> run `dotnet restore .\Setup\Setup.wixproj`
