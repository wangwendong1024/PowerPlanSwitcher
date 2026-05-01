# Windows 电源策略适配 Quickstart

## 目标

在不破坏主程序 Win7/10/11 兼容性的前提下，完成构建与安装包产出。

## 框架分层（必须）

- 应用层（运行时）：`net6.0-windows7.0`
- 测试层（仅测试项目）：`net8.0-windows`

## 1 分钟执行命令（PowerShell）

```powershell
rg "<TargetFramework>net6.0-windows7.0</TargetFramework>" -g "*.csproj"
rg "VersionNT\s*&gt;=\s*601|Windows 7 or newer" .\Setup -g "*.wxs"

dotnet build .\PowerPlanSwitcher\PowerPlanSwitcher.csproj -c Release
dotnet build .\RuleManagementTest\RuleManagementTest.csproj -c Release
dotnet build .\PowerPlanSwitcher.sln -c Release

powershell -ExecutionPolicy Bypass -File .\Build-Installer.ps1 -Configuration Release
```

## 通过标准

- 主程序与核心库构建成功
- 测试项目构建成功
- 安装器产物存在：
  - `artifacts/installer/PowerPlanSwitcher.msi`
  - `artifacts/installer/PowerPlanSwitcher-Setup.exe`

## 常见报错速修

- `Microsoft.NET.Test.Sdk doesn't support net6.0-windows7.0`
  - 将测试项目改为 `net8.0-windows`
- `project.assets.json ... doesn't have a target for .../win-x64`
  - 先执行 `dotnet restore <project> --runtime win-x64`
- `nint.Zero` / `IntPtr == 0` / `ThrowIfLessThanOrEqual` 报错
  - 改成 .NET 6 兼容写法：`IntPtr.Zero`、`if + throw`
- WiX 报 `project.assets.json file does not exist`
  - 先执行 `dotnet restore .\Setup\Setup.wixproj`
