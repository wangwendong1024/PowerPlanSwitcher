[assembly: Microsoft.VisualStudio.TestTools.UnitTesting.DoNotParallelize]

namespace PowerPlanSwitcher.WatchdogService.Tests;

using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Data.Sqlite;

[TestClass]
public sealed class IncidentSqliteStoreTests
{
    [TestMethod]
    public void ReopenAfterUncleanStopPreservesGapAndMarksPreviousRun()
    {
        var testDirectory = CreateTestDirectory();
        var databasePath = Path.Combine(testDirectory, "incidents.db");

        try
        {
            var options = CreateOptions();
            using (var firstStore = new IncidentSqliteStore(
                "run-one",
                options,
                databasePath))
            {
                firstStore.WriteBatch(
                    Array.Empty<IncidentEvent>(),
                    new[] { CreateSample(DateTimeOffset.UtcNow) });
            }

            using (var secondStore = new IncidentSqliteStore(
                "run-two",
                options,
                databasePath))
            {
                secondStore.WriteBatch(
                    Array.Empty<IncidentEvent>(),
                    new[] { CreateSample(DateTimeOffset.UtcNow.AddSeconds(1)) });
                secondStore.MarkCleanStop();
            }

            using var connection = OpenReadOnly(databasePath);
            Assert.AreEqual(
                1L,
                ExecuteInt64(
                    connection,
                    "SELECT unclean_reported FROM runs WHERE id='run-one';"));
            Assert.AreEqual(
                1L,
                ExecuteInt64(
                    connection,
                    "SELECT COUNT(*) FROM events WHERE run_id='run-two' AND name='previous_run_unclean';"));
            Assert.AreEqual(
                1L,
                ExecuteInt64(
                    connection,
                    "SELECT clean_stop FROM runs WHERE id='run-two';"));
            Assert.AreEqual(
                "ok",
                ExecuteString(connection, "PRAGMA quick_check;"));
        }
        finally
        {
            DeleteTestDirectory(testDirectory);
        }
    }

    [TestMethod]
    public void CleanStopIsNotReportedAsUncleanOnNextRun()
    {
        var testDirectory = CreateTestDirectory();
        var databasePath = Path.Combine(testDirectory, "incidents.db");

        try
        {
            var options = CreateOptions();
            using (var firstStore = new IncidentSqliteStore(
                "clean-run",
                options,
                databasePath))
            {
                firstStore.WriteBatch(
                    Array.Empty<IncidentEvent>(),
                    new[] { CreateSample(DateTimeOffset.UtcNow) });
                firstStore.MarkCleanStop();
            }

            using (var secondStore = new IncidentSqliteStore(
                "next-run",
                options,
                databasePath))
            {
                secondStore.MarkCleanStop();
            }

            using var connection = OpenReadOnly(databasePath);
            Assert.AreEqual(
                0L,
                ExecuteInt64(
                    connection,
                    "SELECT COUNT(*) FROM events WHERE run_id='next-run' AND name='previous_run_unclean';"));
        }
        finally
        {
            DeleteTestDirectory(testDirectory);
        }
    }

    [TestMethod]
    public void WriteBatchPersistsEverySampleInOneTransaction()
    {
        var testDirectory = CreateTestDirectory();
        var databasePath = Path.Combine(testDirectory, "incidents.db");

        try
        {
            var start = DateTimeOffset.UtcNow;
            var samples = Enumerable.Range(0, 300)
                .Select(index => CreateSample(start.AddSeconds(index)))
                .ToArray();

            using (var store = new IncidentSqliteStore(
                       "batch-run",
                       CreateOptions(),
                       databasePath))
            {
                store.WriteBatch(Array.Empty<IncidentEvent>(), samples);
                store.MarkCleanStop();
            }

            using var connection = OpenReadOnly(databasePath);
            Assert.AreEqual(
                samples.Length,
                ExecuteInt64(
                    connection,
                    "SELECT COUNT(*) FROM samples WHERE run_id='batch-run';"));
            Assert.AreEqual(
                samples[0].UtcMs,
                ExecuteInt64(
                    connection,
                    "SELECT MIN(utc_ms) FROM samples WHERE run_id='batch-run';"));
            Assert.AreEqual(
                samples[^1].UtcMs,
                ExecuteInt64(
                    connection,
                    "SELECT MAX(utc_ms) FROM samples WHERE run_id='batch-run';"));
        }
        finally
        {
            DeleteTestDirectory(testDirectory);
        }
    }

    [TestMethod]
    public void FailedBatchCanBeReplayedWithoutLosingSamples()
    {
        var testDirectory = CreateTestDirectory();
        var databasePath = Path.Combine(testDirectory, "incidents.db");

        try
        {
            var samples = new[]
            {
                CreateSample(DateTimeOffset.UtcNow),
                CreateSample(DateTimeOffset.UtcNow.AddSeconds(1)),
                CreateSample(DateTimeOffset.UtcNow.AddSeconds(2)),
            };

            using var store = new IncidentSqliteStore(
                "replay-run",
                CreateOptions(),
                databasePath);
            using var lockingConnection = OpenReadWrite(databasePath);
            using (var lockCommand = lockingConnection.CreateCommand())
            {
                lockCommand.CommandText = "BEGIN IMMEDIATE;";
                lockCommand.ExecuteNonQuery();
            }

            try
            {
                SqliteException? writeFailure = null;
                try
                {
                    store.WriteBatch(Array.Empty<IncidentEvent>(), samples);
                }
                catch (SqliteException ex)
                {
                    writeFailure = ex;
                }

                Assert.IsNotNull(writeFailure);
            }
            finally
            {
                using var rollbackCommand = lockingConnection.CreateCommand();
                rollbackCommand.CommandText = "ROLLBACK;";
                rollbackCommand.ExecuteNonQuery();
            }

            store.WriteBatch(Array.Empty<IncidentEvent>(), samples);
            store.MarkCleanStop();

            using var connection = OpenReadOnly(databasePath);
            Assert.AreEqual(
                samples.Length,
                ExecuteInt64(
                    connection,
                    "SELECT COUNT(*) FROM samples WHERE run_id='replay-run';"));
        }
        finally
        {
            DeleteTestDirectory(testDirectory);
        }
    }

    [TestMethod]
    public async Task ConfirmedEventSurvivesNormalEventQueuePressure()
    {
        var testDirectory = CreateTestDirectory();
        var databasePath = Path.Combine(testDirectory, "incidents.db");
        using var logger = new WatchdogLogger();
        using var recorder = new IncidentRecorder(
            CreateOptions(),
            logger,
            databasePath);
        using var recorderCancellation = new CancellationTokenSource();
        var recorderTask = recorder.RunAsync(recorderCancellation.Token);

        try
        {
            var initialResult = await recorder.RecordAndCommitAsync(
                "test",
                "initial_commit",
                1,
                null,
                TimeSpan.FromSeconds(10));
            Assert.AreEqual(IncidentCommitResult.Committed, initialResult);

            using var lockingConnection = OpenReadWrite(databasePath);
            using (var lockCommand = lockingConnection.CreateCommand())
            {
                lockCommand.CommandText = "BEGIN IMMEDIATE;";
                lockCommand.ExecuteNonQuery();
            }

            var commitTask = recorder.RecordAndCommitAsync(
                "watchdog",
                "confirmed_under_pressure",
                4,
                "must survive normal queue trimming",
                TimeSpan.FromSeconds(10));

            for (var index = 0; index < 5000; index++)
            {
                recorder.TryRecord(
                    "pressure",
                    $"normal_event_{index}",
                    1);
            }

            using (var rollbackCommand = lockingConnection.CreateCommand())
            {
                rollbackCommand.CommandText = "ROLLBACK;";
                rollbackCommand.ExecuteNonQuery();
            }

            Assert.AreEqual(
                IncidentCommitResult.Committed,
                await commitTask);

            using var connection = OpenReadOnly(databasePath);
            Assert.AreEqual(
                1L,
                ExecuteInt64(
                    connection,
                    "SELECT COUNT(*) FROM events WHERE name='confirmed_under_pressure';"));
        }
        finally
        {
            recorder.TryRecord(
                "lifecycle",
                "test_stop",
                1);
            recorder.RequestCleanStop();
            recorderCancellation.Cancel();
            await recorderTask;
            DeleteTestDirectory(testDirectory);
        }
    }

    [TestMethod]
    public void IncidentOptionsClampUnsafeValues()
    {
        var options = new WatchdogOptions
        {
            IncidentSampleIntervalSeconds = 0,
            IncidentRetentionDays = 0,
            IncidentMaxDatabaseMegabytes = 1,
            IncidentPingTimeoutMilliseconds = 1,
        };

        Assert.AreEqual(TimeSpan.FromSeconds(1), options.IncidentSampleInterval);
        Assert.AreEqual(1, options.ClampedIncidentRetentionDays);
        Assert.AreEqual(32, options.ClampedIncidentMaxDatabaseMegabytes);
        Assert.AreEqual(TimeSpan.FromMilliseconds(100), options.IncidentPingTimeout);
    }

    [TestMethod]
    public async Task SamplerPrefersPrivateLanGatewayOverBenchmarkVirtualRoute()
    {
        var hasPrivateGateway = NetworkInterface.GetAllNetworkInterfaces()
            .Where(networkInterface =>
                networkInterface.NetworkInterfaceType
                    is not NetworkInterfaceType.Loopback
                    and not NetworkInterfaceType.Tunnel)
            .SelectMany(networkInterface =>
                networkInterface.GetIPProperties().GatewayAddresses)
            .Any(gateway => IsPrivateIpv4Address(gateway.Address));
        if (!hasPrivateGateway)
        {
            Assert.Inconclusive(
                "This host has no private IPv4 gateway for route selection validation.");
        }

        var sampler = new IncidentSystemSampler(CreateOptions());
        var sample = await sampler.CaptureAsync(CancellationToken.None);

        Assert.IsNotNull(sample.DefaultGateway);
        Assert.IsTrue(IsPrivateIpv4Address(IPAddress.Parse(sample.DefaultGateway)));
        Assert.IsFalse(sample.DefaultGateway.StartsWith(
            "198.18.",
            StringComparison.Ordinal));
        Assert.IsFalse(sample.DefaultGateway.StartsWith(
            "198.19.",
            StringComparison.Ordinal));
    }

    private static WatchdogOptions CreateOptions() => new()
    {
        IncidentRetentionDays = 7,
        IncidentMaxDatabaseMegabytes = 32,
    };

    private static bool IsPrivateIpv4Address(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || bytes[0] == 192 && bytes[1] == 168
            || bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31;
    }

    private static IncidentSample CreateSample(DateTimeOffset timestamp) => new()
    {
        UtcMs = timestamp.ToUnixTimeMilliseconds(),
        MonotonicMs = Environment.TickCount64,
        DurationMs = 1,
        UptimeMs = Environment.TickCount64,
        ErrorMask = 0,
    };

    private static SqliteConnection OpenReadOnly(string databasePath)
    {
        IncidentSqliteNative.EnsureInitialized();
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    private static SqliteConnection OpenReadWrite(string databasePath)
    {
        IncidentSqliteNative.EnsureInitialized();
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    private static long ExecuteInt64(
        SqliteConnection connection,
        string commandText)
    {
        using var command = connection.CreateCommand();
        command.CommandText = commandText;
        return Convert.ToInt64(
            command.ExecuteScalar(),
            CultureInfo.InvariantCulture);
    }

    private static string ExecuteString(
        SqliteConnection connection,
        string commandText)
    {
        using var command = connection.CreateCommand();
        command.CommandText = commandText;
        return Convert.ToString(
            command.ExecuteScalar(),
            CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static string CreateTestDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "PowerPlanSwitcher.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTestDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}
