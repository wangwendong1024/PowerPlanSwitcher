# PowerPlanSwitcher Windows 7/10/11 构建与安装说明

## 结论

本仓库已调整为支持 `Windows 7 / Windows 10 / Windows 11` 的电源策略切换，并提供一键生成安装程序的脚本：

- 运行时目标框架：`net6.0-windows7.0`
- 发布方式：`win-x64` 自包含单文件（不依赖用户机器预装 .NET）
- 安装器：WiX 生成 `MSI`，再由 `iExpress` 封装为一键安装 `EXE`

## 环境要求（Windows）

- Windows 10/11 开发机（用于构建）
- .NET SDK 6.0+
- 可访问 NuGet 官方源：`https://api.nuget.org/v3/index.json`
- WiX Toolset 6（通过项目 NuGet 包自动还原）

## 一键构建安装 EXE

在仓库根目录执行：

```powershell
.\Build-Installer.ps1 -Configuration Release
```

构建产物目录：

- `artifacts/installer/PowerPlanSwitcher-Setup.exe`（推荐分发）
- `artifacts/installer/PowerPlanSwitcher.msi`

## 安装器系统兼容策略

安装器中增加了系统版本校验：

- 允许：`Windows 7` 及以上
- 拒绝：低于 Windows 7 的系统

对应 WiX 条件：

```xml
<Launch Condition="VersionNT &gt;= 601"
        Message="PowerPlanSwitcher requires Windows 7 or newer." />
```

## 功能验证建议

安装后在目标系统验证以下能力：

1. 托盘菜单可读取并切换系统电源计划。
2. 规则触发（进程、接电源、空闲、启动）可正常切换电源计划。
3. 开机自启快捷方式可正常生效。
4. 卸载后程序目录和快捷方式可正确清理。

.\scripts\New-CodeSigningCertificate.ps1 `
  -PublisherName "你的法定姓名" `
  -Password "你的密码" `
  -ValidYears 40


  .\Build-Installer.ps1 `
    -Configuration Release `
    -PublisherName "你的法定姓名" `
    -SignOutput `
    -SigningCertificatePassword "你的密码"
