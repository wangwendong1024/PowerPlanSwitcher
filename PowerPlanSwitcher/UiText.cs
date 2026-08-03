namespace PowerPlanSwitcher;

using System.Globalization;

internal static class UiText
{
    private static bool IsChinese =>
        CultureInfo.CurrentUICulture.Name.StartsWith(
            "zh",
            StringComparison.OrdinalIgnoreCase);

    public static string ActivePrefix =>
        IsChinese ? "(当前) " : "(Active) ";

    public static string OpenSettings =>
        IsChinese ? "打开设置..." : "Open settings...";

    public static string About =>
        IsChinese ? "关于..." : "About...";

    public static string Language =>
        IsChinese ? "语言" : "Language";

    public static string LanguageAuto =>
        IsChinese ? "跟随系统" : "Auto (System)";

    public static string LanguageChinese =>
        IsChinese ? "中文" : "Chinese";

    public static string LanguageEnglish =>
        IsChinese ? "英文" : "English";

    public static string CloseApp =>
        IsChinese ? "退出 PowerPlanSwitcher" : "Close PowerPlanSwitcher";

    public static string RestartPromptTitle =>
        IsChinese ? "切换语言" : "Switch language";

    public static string RestartPromptMessage =>
        IsChinese
            ? "语言设置已保存，是否现在重启应用以生效？"
            : "Language preference has been saved. Restart now to apply?";

    public static string Ok => IsChinese ? "确定" : "OK";
    public static string Cancel => IsChinese ? "取消" : "Cancel";
    public static string CreateRule => IsChinese ? "新建规则" : "Create new Rule";
    public static string EditRule => IsChinese ? "编辑所选规则" : "Edit selected Rule";
    public static string MoveRuleUp => IsChinese ? "规则上移\r\n(更高优先级)" : "Move Rule up\r\n(higher priority)";
    public static string MoveRuleDown => IsChinese ? "规则下移\r\n(更低优先级)" : "Move Rule down\r\n(lower priority)";
    public static string DeleteRule => IsChinese ? "删除所选规则" : "Delete selected Rule";
    public static string RulesOrderHint =>
        IsChinese ? "规则顺序很重要：从上到下依次判断，首个触发的规则会被应用。" : "Rule order matters: rules are evaluated top to bottom, and the first triggered rule is applied.";
    public static string RemoveIcon => IsChinese ? "移除图标" : "Remove Icon";
    public static string SetIcon => IsChinese ? "设置图标" : "Set Icon";
    public static string SetHotkey => IsChinese ? "设置热键" : "Set Hotkey";
    public static string RemoveHotkey => IsChinese ? "移除热键" : "Remove Hotkey";
    public static string TabPowerPlans => IsChinese ? "电源计划" : "Power Plans";
    public static string TabRules => IsChinese ? "规则" : "Rules";
    public static string TabOtherSettings => IsChinese ? "其他设置" : "Other Settings";
    public static string GroupCycleHotkey => IsChinese ? "循环切换电源计划热键" : "Hotkey to cycle through Power Plans";
    public static string CycleAllSchemes => IsChinese ? "在所有现有电源计划中循环" : "Cycle through all existing Power Plans";
    public static string CycleVisibleSchemes => IsChinese ? "仅在可见电源计划中循环" : "Cycle only through visible Power Plans";
    public static string GroupColorTheme => IsChinese ? "颜色主题" : "Color Theme";
    public static string GroupNotificationLocation => IsChinese ? "通知位置" : "Notification Location";
    public static string GroupLogging => IsChinese ? "日志" : "Logging";
    public static string GroupGatewayWatchdog => IsChinese ? "网关监控" : "Gateway Watchdog";
    public static string GroupWatchdogService =>
        IsChinese ? "系统服务监控" : "Watchdog Service";
    public static string GatewayWatchdogEnabled =>
        IsChinese
            ? "网关持续不可达时自动重启 Windows"
            : "Restart Windows if the gateway stays unreachable";
    public static string GatewayWatchdogHostLabel =>
        IsChinese ? "网关/IP（留空自动检测）：" : "Gateway/IP (empty = auto):";
    public static string GatewayWatchdogHint =>
        IsChinese
            ? "每 10 秒 ping 一次；连续 5 分钟失败后重启 Windows。"
            : "Pings every 10 seconds. Restarts Windows after 5 minutes of continuous failures.";
    public static string RemoteSessionWatchdogEnabled =>
        IsChinese
            ? "远程连接断开 5 分钟后自动重启 Windows"
            : "Restart Windows if Remote Desktop stays disconnected";
    public static string RemoteSessionWatchdogHint =>
        IsChinese
            ? "服务先观察到活动远程桌面会话后，若远程会话断开或消失持续 5 分钟则重启 Windows。"
            : "After the service observes an active Remote Desktop session, Windows restarts if the remote session is disconnected or gone for 5 minutes.";
    public static string IncidentRecorderEnabled =>
        IsChinese
            ? "启用故障记录器（每秒采样）"
            : "Enable incident recorder (one-second sampling)";
    public static string IncidentRecorderHint =>
        IsChinese
            ? "故障记录器独立于两个自动重启开关，每秒记录本机网络和远程桌面状态。"
            : "The incident recorder is independent of both automatic restart switches and records local network and Remote Desktop state every second.";
    public static string ViewIncidentTimeline =>
        IsChinese ? "查看故障时间线…" : "View incident timeline...";
    public static string ExportDiagnosticBundle =>
        IsChinese ? "导出诊断包…" : "Export diagnostic bundle...";
    public static string IncidentRecorderTitle =>
        IsChinese ? "故障记录器" : "Incident recorder";
    public static string IncidentExportDialogTitle =>
        IsChinese ? "导出 PowerPlanSwitcher 诊断包" : "Export PowerPlanSwitcher diagnostic bundle";
    public static string IncidentZipFilter =>
        IsChinese ? "ZIP 压缩包 (*.zip)|*.zip" : "ZIP archives (*.zip)|*.zip";
    public static string IncidentCommandStartFailed =>
        IsChinese ? "无法启动故障记录器命令。" : "The incident recorder command could not be started.";
    public static string IncidentCommandTimedOut =>
        IsChinese
            ? "故障记录器命令运行超过 5 分钟，已停止。请稍后重试并检查系统服务日志。"
            : "The incident recorder command exceeded 5 minutes and was stopped. Try again and check the service log.";
    public static string IncidentNoCommandDetails =>
        IsChinese ? "服务没有返回错误详情。" : "The service did not return error details.";
    public static string IncidentServiceExecutableMissing(string path) =>
        IsChinese
            ? $"未找到故障记录器服务程序：{path}{Environment.NewLine}请修复或重新安装 PowerPlanSwitcher。"
            : $"The incident recorder service executable was not found: {path}{Environment.NewLine}Repair or reinstall PowerPlanSwitcher.";
    public static string IncidentCommandFailed(int exitCode, string detail) =>
        IsChinese
            ? $"故障记录器命令执行失败（退出代码 {exitCode}）。{Environment.NewLine}{detail}"
            : $"The incident recorder command failed (exit code {exitCode}).{Environment.NewLine}{detail}";
    public static string IncidentCommandException(string detail) =>
        IsChinese
            ? $"无法完成故障记录器操作：{detail}"
            : $"The incident recorder operation could not be completed: {detail}";
    public static string IncidentOutputMissing(string path) =>
        IsChinese
            ? $"服务命令已结束，但没有生成有效文件：{path}"
            : $"The service command completed without creating a valid file: {path}";
    public static string IncidentReportOpenFailed(string detail) =>
        IsChinese
            ? $"故障报告已生成，但无法用默认浏览器打开：{detail}"
            : $"The incident report was generated but could not be opened in the default browser: {detail}";
    public static string IncidentExportSucceeded(string path) =>
        IsChinese
            ? $"诊断包已导出到：{path}"
            : $"The diagnostic bundle was exported to: {path}";
    public static string WatchdogServiceConfigurationTitle =>
        IsChinese ? "系统服务监控配置" : "Watchdog service configuration";
    public static string ExtendedLogging => IsChinese ? "扩展日志" : "Extended Logging";
    public static string OpenLogFolder => IsChinese ? "打开日志目录" : "Open log folder";
    public static string ExportLog => IsChinese ? "导出日志到压缩包" : "Export log to zip";
    public static string HeaderVisible => IsChinese ? "可见" : "Visible";
    public static string HeaderIcon => IsChinese ? "图标" : "Icon";
    public static string HeaderName => IsChinese ? "名称" : "Name";
    public static string HeaderHotkey => IsChinese ? "热键" : "Hotkey";
    public static string HeaderDescription => IsChinese ? "描述" : "Description";
    public static string HeaderPowerPlan => IsChinese ? "电源计划" : "Power Plan";
    public static string HeaderTriggered => IsChinese ? "触发次数" : "Triggered";
    public static string EmptyHotkey => "[ ---------- ]";
    public static string HintLogging =>
        IsChinese
            ? $"普通日志仅记录关键错误（例如崩溃异常）。{Environment.NewLine}扩展日志可能影响性能。{Environment.NewLine}扩展日志会包含运行进程的基础信息（进程 ID、可执行文件路径、启动/停止时间），可能属于敏感数据。"
            : $"Regular logging only captures critical errors, such as crash-related exceptions.{Environment.NewLine}Extended logging may have performance implication.{Environment.NewLine}Extended log files will include basic information about running processes (process ID, executable path and start/stop times) which may be considered sensitive data.";
    public static string HintRulesOrder =>
        IsChinese
            ? "规则从上到下依次评估。\n第一个当前被触发的规则会生效。\n可通过上移/下移调整优先级。"
            : "Rules are evaluated from top to bottom.\nThe first currently triggered rule is applied.\nMove Rule up/down to change priority.";
    public static string HotkeyInUseTitle => IsChinese ? "热键已占用" : "Hotkey already in use";
    public static string RebindFromPowerPlan(string planName, string targetName) =>
        IsChinese
            ? $"热键已分配给电源计划“{planName}”。{Environment.NewLine}是否改为绑定到“{targetName}”？"
            : $"Hotkey already assigned to Power Plan '{planName}'.{Environment.NewLine}Do you want to rebind to '{targetName}'?";
    public static string RebindFromCycle(string targetName) =>
        IsChinese
            ? $"热键已分配给“循环切换电源计划”。{Environment.NewLine}是否改为绑定到“{targetName}”？"
            : $"Hotkey already assigned to cycle through Power Plans.{Environment.NewLine}Do you want to rebind to '{targetName}'?";
    public static string RebindToCycle(string planName) =>
        IsChinese
            ? $"热键已分配给电源计划“{planName}”。{Environment.NewLine}是否改为绑定到“循环切换电源计划”？"
            : $"Hotkey already assigned to Power Plan '{planName}'.{Environment.NewLine}Do you want to rebind to cycle through Power Plans?";

    public static string AboutTitle(string appName) =>
        IsChinese ? $"关于 {appName}" : $"About {appName}";
    public static string VersionPrefix => IsChinese ? "版本" : "Version";
    public static string RuleDialogTitle => IsChinese ? "PowerPlanSwitcher - 规则" : "PowerPlanSwitcher - Rule";
    public static string RuleTypeLabel => IsChinese ? "选择规则类型：" : "Select Rule Type:";
    public static string PowerPlanLabel => IsChinese ? "电源计划：" : "Power Plan:";
    public static string RuleTypeProcess => IsChinese ? "进程规则" : "Process Rule";
    public static string RuleTypePowerLine => IsChinese ? "电源连接规则" : "Power Line Rule";
    public static string RuleTypeIdle => IsChinese ? "空闲规则" : "Idle Rule";
    public static string RuleTypeStartup => IsChinese ? "启动规则" : "Startup Rule";
    public static string RuleTypeShutdown => IsChinese ? "关机规则" : "Shutdown Rule";
    public static string SelectRuleTypeError => IsChinese ? "请选择规则类型！" : "Select a Rule Type!";
    public static string InvalidInputTitle => IsChinese ? "输入无效" : "Invalid input";
    public static string RuleHintProcess => IsChinese ? "进程规则：当指定进程存在/不存在时触发电源计划切换。" : "A process rule switches power plans based on the presence of a specified process running on the system.";
    public static string RuleHintPowerLine => IsChinese ? "电源连接规则：根据当前供电状态（接电源/电池）切换电源计划。" : "A power line rule switches power plans based on the current power line status (plugged in or on battery).";
    public static string RuleHintIdle => IsChinese ? "空闲规则：根据用户无输入时长切换电源计划。" : "An idle rule switches power plans based on the duration without user input.";
    public static string RuleHintStartup => IsChinese ? $"启动规则：系统启动时切换电源计划。{Environment.NewLine}该规则始终触发，建议放在规则列表最后。" : $"A startup rule switches power plans when the system starts up.{Environment.NewLine}This rule is always triggered and should be the last rule in the list.";
    public static string RuleHintShutdown => IsChinese ? "关机规则：系统关机时切换电源计划。" : "A shutdown rule switches power plans when the system is shutting down.";
    public static string RuleHintUnknown => IsChinese ? "请选择规则类型！" : "Select a Rule Type!";
    public static string HotkeyDialogTitle => IsChinese ? "PowerPlanSwitcher - 设置热键" : "PowerPlanSwitcher - Set Hotkey";
    public static string SelectedHotkey => IsChinese ? "已选热键：" : "Selected Hotkey:";
    public static string ToastTitle => IsChinese ? "PowerPlanSwitcher 已切换电源计划到：" : "PowerPlanSwitcher switched Power Plan to:";
    public static string SelectProcessTitle => IsChinese ? "PowerPlanSwitcher - 选择进程" : "PowerPlanSwitcher - Select Process";
    public static string HeaderStartTime => IsChinese ? "启动时间" : "Start Time";
    public static string HeaderPath => IsChinese ? "路径" : "Path";
    public static string IconSelectionTitle => IsChinese ? "PowerPlanSwitcher - 图标选择" : "PowerPlanSwitcher - Icon selection";
    public static string FilterLabel => IsChinese ? "筛选：" : "Filter:";
    public static string SelectFromFile => IsChinese ? "从文件选择..." : "Select from file...";
    public static string InvalidImageFileTitle => IsChinese ? "无效图片文件" : "Invalid image file";
    public static string InvalidImageFileMessage =>
        IsChinese
            ? "无法将所选文件加载为图标图片。请选择有效的 PNG、JPG、BMP、TIFF 或 GIF 图片。"
            : "The selected file could not be loaded as an icon image. Please choose a valid PNG, JPG, BMP, TIFF, or GIF image.";
    public static string SetPasswordTitle => IsChinese ? "设置密码" : "Set Password";
    public static string PasswordDialogHint =>
        IsChinese
            ? "若要对 ZIP 文件进行加密保护，请输入密码。\r\n留空则创建未加密压缩包。"
            : "To protect the ZIP file with encryption, enter a password.\r\nLeave the field empty to create an unencrypted archive.";
    public static string ClipboardErrorTitle => IsChinese ? "剪贴板错误" : "Clipboard Error";
    public static string ClipboardErrorMessage(string detail) =>
        IsChinese ? $"复制到剪贴板失败：{detail}" : $"Failed to copy to clipboard: {detail}";
    public static string ProcessComparisonLabel => IsChinese ? "比较方式：" : "Comparison:";
    public static string ProcessPatternLabel => IsChinese ? "匹配模式：" : "Pattern:";
    public static string SelectFile => IsChinese ? "选择文件..." : "Select File...";
    public static string SelectFolder => IsChinese ? "选择文件夹..." : "Select Folder...";
    public static string SelectFromActiveProcess => IsChinese ? "从活动进程选择..." : "Select from active Process...";
    public static string ComparisonExact => IsChinese ? "完全匹配" : "Exact";
    public static string ComparisonStartsWith => IsChinese ? "前缀匹配" : "StartsWith";
    public static string ComparisonEndsWith => IsChinese ? "后缀匹配" : "EndsWith";
    public static string ComparisonWildcard => IsChinese ? "通配符匹配" : "Wildcard";
    public static string ComparisonHintExact => IsChinese ? $"进程执行路径必须与模式完全一致。{Environment.NewLine}忽略大小写。" : $"The processes execution path has to match the pattern completely.{Environment.NewLine}Ignoring case.";
    public static string ComparisonHintStartsWith => IsChinese ? $"进程执行路径必须以给定模式开头。{Environment.NewLine}忽略大小写。" : $"The processes execution path has to start with the provided pattern.{Environment.NewLine}Ignoring case.";
    public static string ComparisonHintEndsWith => IsChinese ? $"进程执行路径必须以给定模式结尾。{Environment.NewLine}忽略大小写。" : $"The processes execution path has to end with the provided pattern.{Environment.NewLine}Ignoring case.";
    public static string ComparisonHintWildcard => IsChinese ? $"进程执行路径必须匹配通配符模式（glob 风格）。{Environment.NewLine}支持 *（单层目录内任意字符）、?（单字符）、**（跨多层目录）。{Environment.NewLine}C:\\Program Files\\*.exe -> 匹配 Program Files 根目录下 exe 文件{Environment.NewLine}C:\\Program Files\\**\\*.exe -> 匹配 Program Files 任意子目录下 exe 文件{Environment.NewLine}C:\\Program Files\\My?pp.exe -> 匹配 MyApp.exe、MySpp.exe{Environment.NewLine}忽略大小写。" : $"The process's execution path must match the provided wildcard pattern, using glob-style matching.{Environment.NewLine}Supports * (match within one folder), ? (single character), and ** (match across any number of folders).{Environment.NewLine}C:\\Program Files\\*.exe -> matches any exe files directly in C:\\Program Files\\{Environment.NewLine}C:\\Program Files\\**\\*.exe -> matches any exe files in any subfolder of C:\\Program Files\\{Environment.NewLine}C:\\Program Files\\My?pp.exe -> matches MyApp.exe and MySpp.exe in C:\\Program Files\\{Environment.NewLine}Ignoring case.";
    public static string PowerLineStatusLabel => IsChinese ? "电源连接状态：" : "Power Line Status:";
    public static string IdleThresholdLabel => IsChinese ? "空闲时间阈值：" : "Idle Time Threshold:";
    public static string CheckExecutionStateLabel => IsChinese ? "检查执行状态：" : "Check Execution State:";
    public static string CheckFullscreenAppsLabel => IsChinese ? "检查全屏应用：" : "Check Fullscreen Apps:";
    public static string Seconds => IsChinese ? "秒" : "Seconds";
    public static string Minutes => IsChinese ? "分钟" : "Minutes";
    public static string Hours => IsChinese ? "小时" : "Hours";
    public static string ExecutionStateHint => IsChinese ? $"当其他进程设置以下任一执行状态时，不触发空闲：{Environment.NewLine}- ES_AWAYMODE_REQUIRED 让系统保持运行以执行关键后台任务。{Environment.NewLine}- ES_DISPLAY_REQUIRED 重置显示器空闲计时器，保持屏幕点亮。{Environment.NewLine}- ES_SYSTEM_REQUIRED 重置系统空闲计时器，保持系统工作状态。" : $"Prevent idle when another process set any of these Execution States:{Environment.NewLine}- ES_AWAYMODE_REQUIRED Forces the system to continue running critical background processes.{Environment.NewLine}- ES_DISPLAY_REQUIRED Forces the display to be on by resetting the display idle timer.{Environment.NewLine}- ES_SYSTEM_REQUIRED Forces the system to be in the working state by resetting the system idle timer.";
    public static string FullscreenHint => IsChinese ? "当活动进程处于全屏模式时，不触发空闲规则。" : "Prevent idle when the active process is running in fullscreen mode.";
}
