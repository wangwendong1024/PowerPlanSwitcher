namespace PowerPlanSwitcher.WatchdogService;

using System.Globalization;
using System.Reflection;
using Microsoft.Data.Sqlite;

internal static class IncidentSqliteNative
{
    private static readonly object SyncRoot = new();
    private static bool initialized;

    public static void EnsureInitialized()
    {
        if (Volatile.Read(ref initialized))
        {
            return;
        }

        lock (SyncRoot)
        {
            if (initialized)
            {
                return;
            }

            SQLitePCL.Batteries_V2.Init();
            Volatile.Write(ref initialized, true);
        }
    }
}

internal sealed class IncidentSqliteStore : IDisposable
{
    private const long MaintenanceIntervalMilliseconds = 60L * 60L * 1000L;
    private readonly SqliteConnection connection;
    private readonly string runId;
    private readonly int retentionDays;
    private readonly int maxDatabaseMegabytes;
    private long nextMaintenanceUtcMs;
    private bool cleanStopWritten;

    public IncidentSqliteStore(
        string runId,
        WatchdogOptions options,
        string? databasePath = null)
    {
        IncidentSqliteNative.EnsureInitialized();
        databasePath ??= IncidentRecorderPaths.DatabasePath;
        var databaseDirectory = Path.GetDirectoryName(databasePath)
            ?? throw new InvalidOperationException(
                "Incident database path has no parent directory.");
        Directory.CreateDirectory(databaseDirectory);

        this.runId = runId;
        retentionDays = options.ClampedIncidentRetentionDays;
        maxDatabaseMegabytes = options.ClampedIncidentMaxDatabaseMegabytes;
        connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString());
        connection.Open();

        ConfigureConnection();
        CreateSchema();
        ConfigureMaximumPageCount();
        RunRetentionMaintenance(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        InitializeRun();
    }

    public void WriteBatch(
        IReadOnlyList<IncidentEvent> events,
        IReadOnlyList<IncidentSample> samples)
    {
        if (events.Count == 0 && samples.Count == 0)
        {
            return;
        }

        using var transaction = connection.BeginTransaction();
        foreach (var incidentEvent in events)
        {
            InsertEvent(transaction, incidentEvent);
        }

        foreach (var sample in samples)
        {
            InsertSample(transaction, sample);
        }

        transaction.Commit();

        var nowUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (nowUtcMs >= nextMaintenanceUtcMs)
        {
            try
            {
                RunRetentionMaintenance(nowUtcMs);
            }
            catch
            {
                // Retention failure must not make a successfully committed
                // diagnostic batch look failed or affect the watchdog.
                nextMaintenanceUtcMs = nowUtcMs
                    + MaintenanceIntervalMilliseconds;
            }
        }
    }

    public void MarkCleanStop()
    {
        if (cleanStopWritten)
        {
            return;
        }

        var nowUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var transaction = connection.BeginTransaction();
        InsertEvent(
            transaction,
            new IncidentEvent(
                nowUtcMs,
                Environment.TickCount64,
                "lifecycle",
                "recorder_stopped",
                1,
                "Recorder stopped cleanly."));

        using var updateCommand = connection.CreateCommand();
        updateCommand.Transaction = transaction;
        updateCommand.CommandText = """
            UPDATE runs
            SET ended_utc_ms = $endedUtcMs,
                clean_stop = 1
            WHERE id = $runId;
            """;
        updateCommand.Parameters.AddWithValue("$endedUtcMs", nowUtcMs);
        updateCommand.Parameters.AddWithValue("$runId", runId);
        updateCommand.ExecuteNonQuery();
        transaction.Commit();
        cleanStopWritten = true;
    }

    public void Dispose()
    {
        connection.Dispose();
    }

    private void ConfigureConnection()
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=FULL;
            PRAGMA busy_timeout=5000;
            PRAGMA foreign_keys=ON;
            PRAGMA wal_autocheckpoint=256;
            PRAGMA temp_store=MEMORY;
            """;
        command.ExecuteNonQuery();
    }

    private void CreateSchema()
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS runs (
                id TEXT PRIMARY KEY,
                started_utc_ms INTEGER NOT NULL,
                ended_utc_ms INTEGER,
                boot_utc_ms INTEGER NOT NULL,
                process_id INTEGER NOT NULL,
                app_version TEXT NOT NULL,
                clean_stop INTEGER NOT NULL DEFAULT 0,
                unclean_reported INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS samples (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                run_id TEXT NOT NULL,
                utc_ms INTEGER NOT NULL,
                monotonic_ms INTEGER NOT NULL,
                duration_ms INTEGER NOT NULL,
                cpu_hundredths_percent INTEGER,
                memory_available_bytes INTEGER,
                memory_total_bytes INTEGER,
                uptime_ms INTEGER NOT NULL,
                ac_line_status INTEGER,
                battery_percent INTEGER,
                nic_id TEXT,
                nic_name TEXT,
                nic_index INTEGER,
                nic_status INTEGER,
                ipv4_addresses TEXT,
                default_gateway TEXT,
                gateway_ping_ok INTEGER,
                gateway_rtt_ms INTEGER,
                link_speed_bps INTEGER,
                bytes_received INTEGER,
                bytes_sent INTEGER,
                receive_errors INTEGER,
                send_errors INTEGER,
                receive_discards INTEGER,
                send_discards INTEGER,
                term_service_status INTEGER,
                rdp_3389_listening INTEGER,
                rdp_active_sessions INTEGER,
                rdp_disconnected_sessions INTEGER,
                error_mask INTEGER NOT NULL,
                FOREIGN KEY(run_id) REFERENCES runs(id)
            );

            CREATE TABLE IF NOT EXISTS events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                run_id TEXT NOT NULL,
                utc_ms INTEGER NOT NULL,
                monotonic_ms INTEGER NOT NULL,
                category TEXT NOT NULL,
                name TEXT NOT NULL,
                severity INTEGER NOT NULL,
                detail TEXT NOT NULL,
                FOREIGN KEY(run_id) REFERENCES runs(id)
            );

            CREATE INDEX IF NOT EXISTS ix_samples_utc_ms
                ON samples(utc_ms);
            CREATE INDEX IF NOT EXISTS ix_events_utc_ms
                ON events(utc_ms);
            CREATE INDEX IF NOT EXISTS ix_samples_run_id
                ON samples(run_id);
            PRAGMA user_version=1;
            """;
        command.ExecuteNonQuery();
    }

    private void ConfigureMaximumPageCount()
    {
        using var pageSizeCommand = connection.CreateCommand();
        pageSizeCommand.CommandText = "PRAGMA page_size;";
        var pageSize = Convert.ToInt64(
            pageSizeCommand.ExecuteScalar(),
            CultureInfo.InvariantCulture);
        var maximumBytes = (long)maxDatabaseMegabytes * 1024L * 1024L;
        var maximumPages = Math.Max(1024L, maximumBytes / pageSize);

        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA max_page_count={maximumPages};";
        command.ExecuteNonQuery();
    }

    private void InitializeRun()
    {
        var nowUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var bootUtcMs = nowUtcMs - Math.Max(0, Environment.TickCount64);
        var version = Assembly.GetExecutingAssembly()
            .GetName()
            .Version?
            .ToString() ?? "unknown";

        using var transaction = connection.BeginTransaction();
        var newRun = false;
        using (var insertRunCommand = connection.CreateCommand())
        {
            insertRunCommand.Transaction = transaction;
            insertRunCommand.CommandText = """
                INSERT OR IGNORE INTO runs (
                    id,
                    started_utc_ms,
                    boot_utc_ms,
                    process_id,
                    app_version,
                    clean_stop,
                    unclean_reported)
                VALUES (
                    $id,
                    $startedUtcMs,
                    $bootUtcMs,
                    $processId,
                    $appVersion,
                    0,
                    0);
                """;
            insertRunCommand.Parameters.AddWithValue("$id", runId);
            insertRunCommand.Parameters.AddWithValue("$startedUtcMs", nowUtcMs);
            insertRunCommand.Parameters.AddWithValue("$bootUtcMs", bootUtcMs);
            insertRunCommand.Parameters.AddWithValue("$processId", Environment.ProcessId);
            insertRunCommand.Parameters.AddWithValue("$appVersion", version);
            newRun = insertRunCommand.ExecuteNonQuery() > 0;
        }

        var uncleanRuns = new List<(string Id, long StartedUtcMs, long? LastSampleUtcMs)>();
        using (var selectCommand = connection.CreateCommand())
        {
            selectCommand.Transaction = transaction;
            selectCommand.CommandText = """
                SELECT
                    runs.id,
                    runs.started_utc_ms,
                    (SELECT MAX(samples.utc_ms)
                     FROM samples
                     WHERE samples.run_id = runs.id)
                FROM runs
                WHERE runs.id <> $runId
                  AND runs.clean_stop = 0
                  AND runs.ended_utc_ms IS NULL
                  AND runs.unclean_reported = 0;
                """;
            selectCommand.Parameters.AddWithValue("$runId", runId);
            using var reader = selectCommand.ExecuteReader();
            while (reader.Read())
            {
                uncleanRuns.Add((
                    reader.GetString(0),
                    reader.GetInt64(1),
                    reader.IsDBNull(2) ? null : reader.GetInt64(2)));
            }
        }

        foreach (var uncleanRun in uncleanRuns)
        {
            InsertEvent(
                transaction,
                new IncidentEvent(
                    nowUtcMs,
                    Environment.TickCount64,
                    "lifecycle",
                    "previous_run_unclean",
                    3,
                    $"PreviousRunId={uncleanRun.Id} "
                    + $"StartedUtcMs={uncleanRun.StartedUtcMs} "
                    + "LastSampleUtcMs="
                    + (uncleanRun.LastSampleUtcMs?.ToString(
                        CultureInfo.InvariantCulture) ?? "<none>")));

            using var updateCommand = connection.CreateCommand();
            updateCommand.Transaction = transaction;
            updateCommand.CommandText = """
                UPDATE runs
                SET unclean_reported = 1
                WHERE id = $id;
                """;
            updateCommand.Parameters.AddWithValue("$id", uncleanRun.Id);
            updateCommand.ExecuteNonQuery();
        }

        if (newRun)
        {
            InsertEvent(
                transaction,
                new IncidentEvent(
                    nowUtcMs,
                    Environment.TickCount64,
                    "lifecycle",
                    "recorder_started",
                    1,
                    $"ProcessId={Environment.ProcessId} Version={version}"));
        }

        transaction.Commit();
    }

    private void InsertEvent(
        SqliteTransaction transaction,
        IncidentEvent incidentEvent)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO events (
                run_id,
                utc_ms,
                monotonic_ms,
                category,
                name,
                severity,
                detail)
            VALUES (
                $runId,
                $utcMs,
                $monotonicMs,
                $category,
                $name,
                $severity,
                $detail);
            """;
        command.Parameters.AddWithValue("$runId", runId);
        command.Parameters.AddWithValue("$utcMs", incidentEvent.UtcMs);
        command.Parameters.AddWithValue("$monotonicMs", incidentEvent.MonotonicMs);
        command.Parameters.AddWithValue("$category", incidentEvent.Category);
        command.Parameters.AddWithValue("$name", incidentEvent.Name);
        command.Parameters.AddWithValue("$severity", incidentEvent.Severity);
        command.Parameters.AddWithValue("$detail", incidentEvent.Detail);
        command.ExecuteNonQuery();
    }

    private void InsertSample(
        SqliteTransaction transaction,
        IncidentSample sample)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO samples (
                run_id, utc_ms, monotonic_ms, duration_ms,
                cpu_hundredths_percent, memory_available_bytes,
                memory_total_bytes, uptime_ms, ac_line_status,
                battery_percent, nic_id, nic_name, nic_index, nic_status,
                ipv4_addresses, default_gateway, gateway_ping_ok,
                gateway_rtt_ms, link_speed_bps, bytes_received, bytes_sent,
                receive_errors, send_errors, receive_discards, send_discards,
                term_service_status, rdp_3389_listening,
                rdp_active_sessions, rdp_disconnected_sessions, error_mask)
            VALUES (
                $runId, $utcMs, $monotonicMs, $durationMs,
                $cpu, $memoryAvailable, $memoryTotal, $uptimeMs,
                $acLineStatus, $batteryPercent, $nicId, $nicName, $nicIndex,
                $nicStatus, $ipv4Addresses, $defaultGateway, $gatewayPingOk,
                $gatewayRttMs, $linkSpeed, $bytesReceived, $bytesSent,
                $receiveErrors, $sendErrors, $receiveDiscards, $sendDiscards,
                $termServiceStatus, $rdpListening, $rdpActive,
                $rdpDisconnected, $errorMask);
            """;

        AddParameter(command, "$runId", runId);
        AddParameter(command, "$utcMs", sample.UtcMs);
        AddParameter(command, "$monotonicMs", sample.MonotonicMs);
        AddParameter(command, "$durationMs", sample.DurationMs);
        AddParameter(command, "$cpu", sample.CpuHundredthsPercent);
        AddParameter(command, "$memoryAvailable", sample.MemoryAvailableBytes);
        AddParameter(command, "$memoryTotal", sample.MemoryTotalBytes);
        AddParameter(command, "$uptimeMs", sample.UptimeMs);
        AddParameter(command, "$acLineStatus", sample.AcLineStatus);
        AddParameter(command, "$batteryPercent", sample.BatteryPercent);
        AddParameter(command, "$nicId", sample.NetworkInterfaceId);
        AddParameter(command, "$nicName", sample.NetworkInterfaceName);
        AddParameter(command, "$nicIndex", sample.NetworkInterfaceIndex);
        AddParameter(command, "$nicStatus", sample.NetworkOperationalStatus);
        AddParameter(command, "$ipv4Addresses", sample.Ipv4Addresses);
        AddParameter(command, "$defaultGateway", sample.DefaultGateway);
        AddParameter(
            command,
            "$gatewayPingOk",
            sample.GatewayPingSuccess is null
                ? null
                : sample.GatewayPingSuccess.Value ? 1 : 0);
        AddParameter(command, "$gatewayRttMs", sample.GatewayRoundtripMs);
        AddParameter(command, "$linkSpeed", sample.LinkSpeedBitsPerSecond);
        AddParameter(command, "$bytesReceived", sample.BytesReceived);
        AddParameter(command, "$bytesSent", sample.BytesSent);
        AddParameter(command, "$receiveErrors", sample.ReceiveErrors);
        AddParameter(command, "$sendErrors", sample.SendErrors);
        AddParameter(command, "$receiveDiscards", sample.ReceiveDiscards);
        AddParameter(command, "$sendDiscards", sample.SendDiscards);
        AddParameter(command, "$termServiceStatus", sample.TermServiceStatus);
        AddParameter(
            command,
            "$rdpListening",
            sample.RdpPortListening is null
                ? null
                : sample.RdpPortListening.Value ? 1 : 0);
        AddParameter(command, "$rdpActive", sample.ActiveRemoteSessions);
        AddParameter(command, "$rdpDisconnected", sample.DisconnectedRemoteSessions);
        AddParameter(command, "$errorMask", sample.ErrorMask);
        command.ExecuteNonQuery();
    }

    private void RunRetentionMaintenance(long nowUtcMs)
    {
        var cutoffUtcMs = nowUtcMs
            - (long)retentionDays * 24L * 60L * 60L * 1000L;

        DeleteInChunks("samples", cutoffUtcMs, 20);
        DeleteInChunks("events", cutoffUtcMs, 20);
        DeleteExpiredRuns(cutoffUtcMs);
        RelieveSizePressure();

        using var checkpointCommand = connection.CreateCommand();
        checkpointCommand.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        checkpointCommand.ExecuteNonQuery();
        nextMaintenanceUtcMs = nowUtcMs + MaintenanceIntervalMilliseconds;
    }

    private void DeleteInChunks(
        string tableName,
        long cutoffUtcMs,
        int maximumChunks)
    {
        for (var index = 0; index < maximumChunks; index++)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"""
                DELETE FROM {tableName}
                WHERE id IN (
                    SELECT id
                    FROM {tableName}
                    WHERE utc_ms < $cutoffUtcMs
                    ORDER BY id
                    LIMIT 10000);
                """;
            command.Parameters.AddWithValue("$cutoffUtcMs", cutoffUtcMs);
            if (command.ExecuteNonQuery() < 10000)
            {
                break;
            }
        }
    }

    private void RelieveSizePressure()
    {
        var pageCount = ReadPragmaInt64("page_count");
        var maximumPageCount = ReadPragmaInt64("max_page_count");
        var freePageCount = ReadPragmaInt64("freelist_count");
        if (maximumPageCount <= 0
            || pageCount < maximumPageCount * 9L / 10L
            || freePageCount >= maximumPageCount / 10L)
        {
            return;
        }

        for (var index = 0; index < 20; index++)
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                DELETE FROM samples
                WHERE id IN (
                    SELECT id
                    FROM samples
                    ORDER BY id
                    LIMIT 10000);
                """;
            if (command.ExecuteNonQuery() == 0)
            {
                break;
            }

            freePageCount = ReadPragmaInt64("freelist_count");
            if (freePageCount >= maximumPageCount / 10L)
            {
                break;
            }
        }
    }

    private void DeleteExpiredRuns(long cutoffUtcMs)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM runs
            WHERE id <> $runId
              AND started_utc_ms < $cutoffUtcMs
              AND NOT EXISTS (
                  SELECT 1 FROM samples WHERE samples.run_id = runs.id)
              AND NOT EXISTS (
                  SELECT 1 FROM events WHERE events.run_id = runs.id);
            """;
        command.Parameters.AddWithValue("$runId", runId);
        command.Parameters.AddWithValue("$cutoffUtcMs", cutoffUtcMs);
        command.ExecuteNonQuery();
    }

    private long ReadPragmaInt64(string pragmaName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA {pragmaName};";
        return Convert.ToInt64(
            command.ExecuteScalar(),
            CultureInfo.InvariantCulture);
    }

    private static void AddParameter(
        SqliteCommand command,
        string name,
        object? value) =>
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
}
