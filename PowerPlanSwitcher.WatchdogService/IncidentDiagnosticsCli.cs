namespace PowerPlanSwitcher.WatchdogService;

using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;

internal static class IncidentDiagnosticsCli
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    public static int WriteHtmlReport(string outputPath)
    {
        try
        {
            var fullOutputPath = Path.GetFullPath(outputPath);
            EnsureOutputDoesNotReplaceDatabase(fullOutputPath);
            var temporaryDirectory = CreateTemporaryDirectory();
            var temporaryOutputPath = CreateTemporaryOutputPath(fullOutputPath);
            try
            {
                var snapshotPath = Path.Combine(
                    temporaryDirectory,
                    "incidents.db");
                CreateOnlineBackup(snapshotPath);
                GenerateHtmlReport(snapshotPath, temporaryOutputPath);
                PromoteTemporaryOutput(
                    temporaryOutputPath,
                    fullOutputPath);
            }
            finally
            {
                TryDeleteFile(temporaryOutputPath);
                TryDeleteDirectory(temporaryDirectory);
            }

            Console.WriteLine($"Diagnostic report written to {fullOutputPath}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to create diagnostic report: {ex.Message}");
            return 2;
        }
    }

    public static int ExportDiagnostics(string outputPath)
    {
        try
        {
            var fullOutputPath = Path.GetFullPath(outputPath);
            EnsureOutputDoesNotReplaceDatabase(fullOutputPath);
            var outputDirectory = Path.GetDirectoryName(fullOutputPath);
            if (!string.IsNullOrWhiteSpace(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            var temporaryDirectory = CreateTemporaryDirectory();
            var temporaryOutputPath = CreateTemporaryOutputPath(fullOutputPath);
            try
            {
                var snapshotPath = Path.Combine(
                    temporaryDirectory,
                    "incidents.db");
                var reportPath = Path.Combine(
                    temporaryDirectory,
                    "report.html");
                CreateOnlineBackup(snapshotPath);
                GenerateHtmlReport(snapshotPath, reportPath);

                using (var archive = ZipFile.Open(
                           temporaryOutputPath,
                           ZipArchiveMode.Create))
                {
                    archive.CreateEntryFromFile(
                        snapshotPath,
                        "incidents.db",
                        CompressionLevel.Optimal);
                    archive.CreateEntryFromFile(
                        reportPath,
                        "report.html",
                        CompressionLevel.Optimal);
                }

                PromoteTemporaryOutput(
                    temporaryOutputPath,
                    fullOutputPath);
            }
            finally
            {
                TryDeleteFile(temporaryOutputPath);
                TryDeleteDirectory(temporaryDirectory);
            }

            Console.WriteLine($"Diagnostic bundle written to {fullOutputPath}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to export diagnostics: {ex.Message}");
            return 2;
        }
    }

    private static void CreateOnlineBackup(string destinationPath)
    {
        if (!File.Exists(IncidentRecorderPaths.DatabasePath))
        {
            throw new FileNotFoundException(
                "Incident recorder database does not exist.",
                IncidentRecorderPaths.DatabasePath);
        }

        IncidentSqliteNative.EnsureInitialized();
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

        using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = IncidentRecorderPaths.DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString());
        using var destination = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destinationPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString());
        source.Open();
        destination.Open();
        source.BackupDatabase(destination);

        using var finalizeCommand = destination.CreateCommand();
        finalizeCommand.CommandText = """
            PRAGMA wal_checkpoint(TRUNCATE);
            PRAGMA journal_mode=DELETE;
            """;
        finalizeCommand.ExecuteNonQuery();
    }

    private static void EnsureOutputDoesNotReplaceDatabase(string outputPath)
    {
        var databasePath = Path.GetFullPath(IncidentRecorderPaths.DatabasePath);
        if (string.Equals(
                outputPath,
                databasePath,
                StringComparison.OrdinalIgnoreCase)
            || outputPath.StartsWith(
                databasePath + "-",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "The diagnostic output path cannot replace the live database or its sidecar files.");
        }
    }

    private static void GenerateHtmlReport(
        string databasePath,
        string outputPath)
    {
        IncidentSqliteNative.EnsureInitialized();
        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString());
        connection.Open();
        using (var checkCommand = connection.CreateCommand())
        {
            checkCommand.CommandText = "PRAGMA quick_check;";
            var checkResult = Convert.ToString(
                checkCommand.ExecuteScalar(),
                CultureInfo.InvariantCulture);
            if (!string.Equals(
                    checkResult,
                    "ok",
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"SQLite quick_check failed: {checkResult ?? "<no result>"}");
            }
        }

        var html = new StringBuilder(512 * 1024);
        AppendHeader(html);
        AppendRuns(connection, html);
        AppendEvents(connection, html);
        AppendSamples(connection, html);
        html.AppendLine("</main></body></html>");
        File.WriteAllText(outputPath, html.ToString(), Utf8NoBom);
    }

    private static void AppendHeader(StringBuilder html)
    {
        html.AppendLine("<!doctype html>");
        html.AppendLine("<html lang=\"zh-CN\"><head><meta charset=\"utf-8\">");
        html.AppendLine("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        html.AppendLine("<title>PowerPlanSwitcher 故障诊断报告</title>");
        html.AppendLine("""
            <style>
            :root{color-scheme:dark}body{margin:0;background:#0b1118;color:#dce8f5;font:14px/1.45 "Segoe UI","Microsoft YaHei",sans-serif}main{padding:20px}h1,h2{color:#76e6b2}section{margin:18px 0;padding:12px;border:1px solid #365268;background:#101a24;overflow:auto}table{width:100%;border-collapse:collapse;white-space:nowrap}th,td{padding:6px 8px;border-bottom:1px solid #2d4356;text-align:left}th{position:sticky;top:0;background:#172633;color:#9ecbff}.sev3,.sev4{color:#ff8797}.sev2{color:#ffd166}.ok{color:#75e6a4}.running{color:#9ecbff}.bad{color:#ff8797}code{color:#b7d9ff}
            </style></head><body><main>
            """);
        html.AppendLine("<h1>PowerPlanSwitcher 故障诊断报告</h1>");
        html.Append("<p>生成时间：")
            .Append(Html(DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture)))
            .AppendLine("</p>");
        html.Append("<p>数据库：<code>")
            .Append(Html(IncidentRecorderPaths.DatabasePath))
            .AppendLine("</code></p>");
    }

    private static void AppendRuns(
        SqliteConnection connection,
        StringBuilder html)
    {
        html.AppendLine("<section><h2>运行记录</h2><table><thead><tr><th>开始</th><th>结束</th><th>状态</th><th>版本</th><th>Run ID</th></tr></thead><tbody>");
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, started_utc_ms, ended_utc_ms, clean_stop, app_version,
                   unclean_reported
            FROM runs
            ORDER BY started_utc_ms DESC
            LIMIT 100;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var hasNoEndTime = reader.IsDBNull(2);
            var stoppedCleanly = reader.GetInt64(3) == 1;
            var wasReportedUnclean = reader.GetInt64(5) == 1;
            var isRunning = hasNoEndTime && !wasReportedUnclean;
            var (statusClass, statusText) = stoppedCleanly
                ? ("ok", "正常停止")
                : isRunning
                    ? ("running", "运行中")
                    : ("bad", "异常中断");

            html.Append("<tr><td>").Append(FormatUtcMs(reader.GetInt64(1)))
                .Append("</td><td>")
                .Append(hasNoEndTime ? "—" : FormatUtcMs(reader.GetInt64(2)))
                .Append("</td><td class=\"")
                .Append(statusClass).Append("\">").Append(statusText)
                .Append("</td><td>").Append(Html(reader.GetString(4)))
                .Append("</td><td><code>").Append(Html(reader.GetString(0)))
                .AppendLine("</code></td></tr>");
        }

        html.AppendLine("</tbody></table></section>");
    }

    private static void AppendEvents(
        SqliteConnection connection,
        StringBuilder html)
    {
        html.AppendLine("<section><h2>事件（最新 1000 条）</h2><table><thead><tr><th>时间</th><th>级别</th><th>类别</th><th>事件</th><th>详情</th></tr></thead><tbody>");
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT utc_ms, severity, category, name, detail
            FROM events
            ORDER BY utc_ms DESC, id DESC
            LIMIT 1000;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var severity = reader.GetInt32(1);
            html.Append("<tr><td>").Append(FormatUtcMs(reader.GetInt64(0)))
                .Append("</td><td class=\"sev").Append(severity).Append("\">")
                .Append(severity)
                .Append("</td><td>").Append(Html(reader.GetString(2)))
                .Append("</td><td>").Append(Html(reader.GetString(3)))
                .Append("</td><td>").Append(Html(reader.GetString(4)))
                .AppendLine("</td></tr>");
        }

        html.AppendLine("</tbody></table></section>");
    }

    private static void AppendSamples(
        SqliteConnection connection,
        StringBuilder html)
    {
        var cutoffUtcMs = DateTimeOffset.UtcNow
            .AddMinutes(-20)
            .ToUnixTimeMilliseconds();
        html.AppendLine("<section><h2>最近 20 分钟样本</h2><table><thead><tr><th>时间</th><th>CPU</th><th>内存可用/总量</th><th>网卡</th><th>IPv4</th><th>网关</th><th>Ping/RTT</th><th>链路</th><th>收/发字节</th><th>错误包</th><th>丢弃包</th><th>TermService</th><th>3389</th><th>RDP 活跃/断开</th><th>电源</th><th>错误掩码</th></tr></thead><tbody>");

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                utc_ms, cpu_hundredths_percent,
                memory_available_bytes, memory_total_bytes,
                nic_name, nic_status, ipv4_addresses, default_gateway,
                gateway_ping_ok, gateway_rtt_ms, link_speed_bps,
                bytes_received, bytes_sent, receive_errors, send_errors,
                receive_discards, send_discards, term_service_status,
                rdp_3389_listening,
                rdp_active_sessions, rdp_disconnected_sessions,
                ac_line_status, battery_percent, error_mask
            FROM samples
            WHERE utc_ms >= $cutoffUtcMs
            ORDER BY utc_ms DESC;
            """;
        command.Parameters.AddWithValue("$cutoffUtcMs", cutoffUtcMs);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            html.Append("<tr><td>").Append(FormatUtcMs(reader.GetInt64(0)))
                .Append("</td><td>").Append(FormatCpu(reader, 1))
                .Append("</td><td>").Append(FormatBytes(reader, 2))
                .Append(" / ").Append(FormatBytes(reader, 3))
                .Append("</td><td>").Append(Html(ReadString(reader, 4)))
                .Append(" (").Append(FormatNicStatus(reader, 5)).Append(')')
                .Append("</td><td>").Append(Html(ReadString(reader, 6)))
                .Append("</td><td>").Append(Html(ReadString(reader, 7)))
                .Append("</td><td>").Append(FormatBoolean(reader, 8))
                .Append(" / ").Append(ReadInt(reader, 9)).Append(" ms")
                .Append("</td><td>").Append(FormatRate(reader, 10))
                .Append("</td><td>").Append(FormatInteger(reader, 11))
                .Append(" / ").Append(FormatInteger(reader, 12))
                .Append("</td><td>").Append(FormatInteger(reader, 13))
                .Append(" / ").Append(FormatInteger(reader, 14))
                .Append("</td><td>").Append(FormatInteger(reader, 15))
                .Append(" / ").Append(FormatInteger(reader, 16))
                .Append("</td><td>").Append(FormatServiceStatus(reader, 17))
                .Append("</td><td>").Append(FormatBoolean(reader, 18))
                .Append("</td><td>").Append(ReadInt(reader, 19))
                .Append(" / ").Append(ReadInt(reader, 20))
                .Append("</td><td>AC=").Append(FormatAcStatus(reader, 21))
                .Append(" Battery=").Append(ReadInt(reader, 22))
                .Append("%</td><td>").Append(ReadInt(reader, 23))
                .AppendLine("</td></tr>");
        }

        html.AppendLine("</tbody></table></section>");
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"PowerPlanSwitcher-IncidentExport-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string CreateTemporaryOutputPath(string outputPath) =>
        outputPath + $".partial-{Guid.NewGuid():N}";

    private static void PromoteTemporaryOutput(
        string temporaryOutputPath,
        string outputPath)
    {
        if (File.Exists(outputPath))
        {
            File.Replace(
                temporaryOutputPath,
                outputPath,
                destinationBackupFileName: null,
                ignoreMetadataErrors: true);
            return;
        }

        File.Move(temporaryOutputPath, outputPath);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }

    private static string FormatUtcMs(long utcMs) =>
        Html(DateTimeOffset.FromUnixTimeMilliseconds(utcMs)
            .ToLocalTime()
            .ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture));

    private static string FormatCpu(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? "—"
            : (reader.GetInt32(ordinal) / 100d)
                .ToString("0.00", CultureInfo.InvariantCulture) + "%";

    private static string FormatBytes(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? "—"
            : FormatByteCount(reader.GetInt64(ordinal));

    private static string FormatByteCount(long value)
    {
        var units = new[] { "B", "KiB", "MiB", "GiB", "TiB" };
        var amount = (double)value;
        var unitIndex = 0;
        while (Math.Abs(amount) >= 1024d && unitIndex < units.Length - 1)
        {
            amount /= 1024d;
            unitIndex++;
        }

        return $"{amount.ToString("0.##", CultureInfo.InvariantCulture)} {units[unitIndex]}";
    }

    private static string FormatRate(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? "—"
            : $"{reader.GetInt64(ordinal) / 1_000_000d:0.##} Mb/s";

    private static string FormatBoolean(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return "—";
        }

        return reader.GetInt64(ordinal) == 1
            ? "<span class=\"ok\">是</span>"
            : "<span class=\"bad\">否</span>";
    }

    private static string FormatNicStatus(
        SqliteDataReader reader,
        int ordinal) =>
        reader.IsDBNull(ordinal)
            ? "未知"
            : reader.GetInt32(ordinal) switch
            {
                1 => "已连接",
                2 => "已断开",
                3 => "测试中",
                5 => "休眠",
                6 => "不存在",
                7 => "下层断开",
                _ => "未知",
            };

    private static string FormatServiceStatus(
        SqliteDataReader reader,
        int ordinal) =>
        reader.IsDBNull(ordinal)
            ? "未知"
            : reader.GetInt32(ordinal) switch
            {
                1 => "已停止",
                2 => "正在启动",
                3 => "正在停止",
                4 => "运行中",
                5 => "正在继续",
                6 => "正在暂停",
                7 => "已暂停",
                _ => "未知",
            };

    private static string FormatAcStatus(
        SqliteDataReader reader,
        int ordinal) =>
        reader.IsDBNull(ordinal)
            ? "未知"
            : reader.GetInt32(ordinal) switch
            {
                0 => "断开",
                1 => "接通",
                _ => "未知",
            };

    private static string ReadString(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? "—" : reader.GetString(ordinal);

    private static string ReadInt(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? "—"
            : reader.GetInt64(ordinal).ToString(CultureInfo.InvariantCulture);

    private static string FormatInteger(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? "—"
            : reader.GetInt64(ordinal).ToString("N0", CultureInfo.InvariantCulture);

    private static string Html(string? value) =>
        WebUtility.HtmlEncode(value ?? string.Empty);
}
