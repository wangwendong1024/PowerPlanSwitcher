namespace PowerPlanSwitcher.WatchdogService;

using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.ServiceProcess;

internal sealed class IncidentSystemSampler
{
    private const int CpuError = 1 << 0;
    private const int MemoryError = 1 << 1;
    private const int PowerError = 1 << 2;
    private const int NetworkError = 1 << 3;
    private const int GatewayPingError = 1 << 4;
    private const int TermServiceError = 1 << 5;
    private const int RdpListenerError = 1 << 6;
    private const int RemoteSessionError = 1 << 7;

    private static readonly uint RouteProbeAddress = BitConverter.ToUInt32(
        IPAddress.Parse("1.1.1.1").GetAddressBytes(),
        0);

    private readonly WatchdogOptions options;
    private string? preferredNetworkInterfaceId;
    private ulong? previousIdleTime;
    private ulong? previousKernelTime;
    private ulong? previousUserTime;

    public IncidentSystemSampler(WatchdogOptions options)
    {
        this.options = options;
    }

    public async Task<IncidentSample> CaptureAsync(
        CancellationToken cancellationToken)
    {
        var startedUtc = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var errorMask = 0;
        var errors = new List<string>();

        int? cpuHundredthsPercent = null;
        try
        {
            cpuHundredthsPercent = ReadCpuHundredthsPercent();
        }
        catch (Exception ex)
        {
            errorMask |= CpuError;
            errors.Add($"cpu:{ex.Message}");
        }

        long? memoryAvailableBytes = null;
        long? memoryTotalBytes = null;
        try
        {
            var memory = ReadMemoryStatus();
            memoryAvailableBytes = checked((long)memory.AvailablePhysicalBytes);
            memoryTotalBytes = checked((long)memory.TotalPhysicalBytes);
        }
        catch (Exception ex)
        {
            errorMask |= MemoryError;
            errors.Add($"memory:{ex.Message}");
        }

        int? acLineStatus = null;
        int? batteryPercent = null;
        try
        {
            var power = ReadPowerStatus();
            acLineStatus = power.AcLineStatus;
            batteryPercent = power.BatteryLifePercent == byte.MaxValue
                ? null
                : power.BatteryLifePercent;
        }
        catch (Exception ex)
        {
            errorMask |= PowerError;
            errors.Add($"power:{ex.Message}");
        }

        RouteSnapshot? route = null;
        try
        {
            route = ReadDefaultRoute();
        }
        catch (Exception ex)
        {
            errorMask |= NetworkError;
            errors.Add($"network:{ex.Message}");
        }

        bool? gatewayPingSuccess = null;
        long? gatewayRoundtripMs = null;
        if (!string.IsNullOrWhiteSpace(route?.Gateway))
        {
            try
            {
                var pingResult = await PingGatewayAsync(
                    route.Gateway,
                    cancellationToken).ConfigureAwait(false);
                gatewayPingSuccess = pingResult.Success;
                gatewayRoundtripMs = pingResult.RoundtripMs;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                errorMask |= GatewayPingError;
                gatewayPingSuccess = false;
                errors.Add($"gateway-ping:{ex.Message}");
            }
        }
        else
        {
            errorMask |= GatewayPingError;
            errors.Add("gateway-ping:no-default-gateway");
        }

        int? termServiceStatus = null;
        try
        {
            using var service = new ServiceController("TermService");
            termServiceStatus = (int)service.Status;
        }
        catch (Exception ex)
        {
            errorMask |= TermServiceError;
            errors.Add($"term-service:{ex.Message}");
        }

        bool? rdpPortListening = null;
        try
        {
            rdpPortListening = IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners()
                .Any(endpoint => endpoint.Port == 3389);
        }
        catch (Exception ex)
        {
            errorMask |= RdpListenerError;
            errors.Add($"rdp-listener:{ex.Message}");
        }

        int? activeRemoteSessions = null;
        int? disconnectedRemoteSessions = null;
        try
        {
            var sessions = RemoteSessionMonitor.GetSnapshot();
            activeRemoteSessions = sessions.ActiveRemoteSessions;
            disconnectedRemoteSessions = sessions.DisconnectedRemoteSessions;
        }
        catch (Exception ex)
        {
            errorMask |= RemoteSessionError;
            errors.Add($"rdp-sessions:{ex.Message}");
        }

        stopwatch.Stop();

        return new IncidentSample
        {
            UtcMs = startedUtc.ToUnixTimeMilliseconds(),
            MonotonicMs = Environment.TickCount64,
            DurationMs = (int)Math.Min(int.MaxValue, stopwatch.ElapsedMilliseconds),
            CpuHundredthsPercent = cpuHundredthsPercent,
            MemoryAvailableBytes = memoryAvailableBytes,
            MemoryTotalBytes = memoryTotalBytes,
            UptimeMs = Environment.TickCount64,
            AcLineStatus = acLineStatus,
            BatteryPercent = batteryPercent,
            NetworkInterfaceId = route?.NetworkInterface.Id,
            NetworkInterfaceName = route?.NetworkInterface.Name,
            NetworkInterfaceIndex = route?.InterfaceIndex,
            NetworkOperationalStatus = route is null
                ? null
                : (int)route.NetworkInterface.OperationalStatus,
            Ipv4Addresses = route?.Ipv4Addresses,
            DefaultGateway = route?.Gateway,
            GatewayPingSuccess = gatewayPingSuccess,
            GatewayRoundtripMs = gatewayRoundtripMs,
            LinkSpeedBitsPerSecond = route?.LinkSpeedBitsPerSecond > 0
                ? route.LinkSpeedBitsPerSecond
                : null,
            BytesReceived = route?.BytesReceived,
            BytesSent = route?.BytesSent,
            ReceiveErrors = route?.ReceiveErrors,
            SendErrors = route?.SendErrors,
            ReceiveDiscards = route?.ReceiveDiscards,
            SendDiscards = route?.SendDiscards,
            TermServiceStatus = termServiceStatus,
            RdpPortListening = rdpPortListening,
            ActiveRemoteSessions = activeRemoteSessions,
            DisconnectedRemoteSessions = disconnectedRemoteSessions,
            ErrorMask = errorMask,
            ErrorDetail = IncidentText.Limit(string.Join(" | ", errors), 1024),
        };
    }

    private int? ReadCpuHundredthsPercent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        var idleValue = idle.ToUInt64();
        var kernelValue = kernel.ToUInt64();
        var userValue = user.ToUInt64();

        if (previousIdleTime is null
            || previousKernelTime is null
            || previousUserTime is null)
        {
            previousIdleTime = idleValue;
            previousKernelTime = kernelValue;
            previousUserTime = userValue;
            return null;
        }

        var idleDelta = idleValue - previousIdleTime.Value;
        var kernelDelta = kernelValue - previousKernelTime.Value;
        var userDelta = userValue - previousUserTime.Value;
        previousIdleTime = idleValue;
        previousKernelTime = kernelValue;
        previousUserTime = userValue;

        var totalDelta = kernelDelta + userDelta;
        if (totalDelta == 0 || idleDelta > totalDelta)
        {
            return null;
        }

        var busyDelta = totalDelta - idleDelta;
        return (int)Math.Clamp(
            Math.Round(busyDelta * 10000d / totalDelta),
            0d,
            10000d);
    }

    private static MemoryStatus ReadMemoryStatus()
    {
        var status = new MemoryStatus
        {
            Length = (uint)Marshal.SizeOf<MemoryStatus>(),
        };

        if (!GlobalMemoryStatusEx(ref status))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        return status;
    }

    private static SystemPowerStatus ReadPowerStatus()
    {
        if (!GetSystemPowerStatus(out var status))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        return status;
    }

    private async Task<GatewayPingSnapshot> PingGatewayAsync(
        string gateway,
        CancellationToken cancellationToken)
    {
        using var ping = new Ping();
        using var registration = cancellationToken.Register(ping.SendAsyncCancel);
        var reply = await ping.SendPingAsync(
            gateway,
            (int)options.IncidentPingTimeout.TotalMilliseconds)
            .ConfigureAwait(false);

        return reply.Status == IPStatus.Success
            ? new GatewayPingSnapshot(true, reply.RoundtripTime)
            : new GatewayPingSnapshot(false, null);
    }

    private RouteSnapshot? ReadDefaultRoute()
    {
        var networkInterfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(candidate =>
                candidate.NetworkInterfaceType
                    is not NetworkInterfaceType.Loopback
                    and not NetworkInterfaceType.Tunnel)
            .ToArray();

        var preferredInterface = string.IsNullOrWhiteSpace(
            preferredNetworkInterfaceId)
            ? null
            : networkInterfaces.FirstOrDefault(candidate => string.Equals(
                candidate.Id,
                preferredNetworkInterfaceId,
                StringComparison.OrdinalIgnoreCase));

        var selectedInterface = networkInterfaces
            .Where(HasPrivateIpv4Gateway)
            .Where(HasPrivateIpv4Address)
            .OrderByDescending(IsPhysicalLanInterface)
            .ThenByDescending(candidate =>
                candidate.OperationalStatus == OperationalStatus.Up)
            .ThenByDescending(candidate => string.Equals(
                candidate.Id,
                preferredNetworkInterfaceId,
                StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(candidate => candidate.Speed)
            .FirstOrDefault();

        selectedInterface ??= preferredInterface;
        selectedInterface ??= networkInterfaces
            .Where(IsPhysicalLanInterface)
            .Where(HasAnyIpv4Gateway)
            .OrderByDescending(candidate =>
                candidate.OperationalStatus == OperationalStatus.Up)
            .ThenByDescending(candidate => candidate.Speed)
            .FirstOrDefault();

        int? interfaceIndex = null;
        string? gateway = null;

        if (selectedInterface is not null)
        {
            var selectedProperties = selectedInterface.GetIPProperties();
            interfaceIndex = selectedProperties.GetIPv4Properties()?.Index;
            gateway = selectedProperties.GatewayAddresses
                .Select(address => address.Address)
                .FirstOrDefault(address =>
                    address.AddressFamily == AddressFamily.InterNetwork
                    && IsPrivateIpv4Address(address))
                ?.ToString();
        }
        else if (GetBestRoute(RouteProbeAddress, 0, out var bestRoute) == 0)
        {
            interfaceIndex = unchecked((int)bestRoute.ForwardInterfaceIndex);
            if (bestRoute.ForwardNextHop != 0)
            {
                gateway = new IPAddress(bestRoute.ForwardNextHop).ToString();
            }

            selectedInterface = FindInterface(interfaceIndex.Value);
        }

        selectedInterface ??= networkInterfaces
            .Where(candidate =>
                candidate.OperationalStatus == OperationalStatus.Up
                && !HasBenchmarkIpv4Address(candidate))
            .FirstOrDefault(HasAnyIpv4Gateway);

        if (selectedInterface is null)
        {
            return null;
        }

        if (IsPhysicalLanInterface(selectedInterface)
            || HasPrivateIpv4Gateway(selectedInterface))
        {
            preferredNetworkInterfaceId = selectedInterface.Id;
        }

        var properties = selectedInterface.GetIPProperties();
        var ipv4Properties = properties.GetIPv4Properties();
        interfaceIndex ??= ipv4Properties?.Index;
        gateway ??= properties.GatewayAddresses
            .Select(address => address.Address)
            .FirstOrDefault(address =>
                address.AddressFamily == AddressFamily.InterNetwork
                && !IPAddress.Any.Equals(address)
                && !IPAddress.None.Equals(address))
            ?.ToString();

        var ipv4Addresses = string.Join(",",
            properties.UnicastAddresses
                .Select(address => address.Address)
                .Where(address =>
                    address.AddressFamily == AddressFamily.InterNetwork)
                .Select(address => address.ToString()));

        long? bytesReceived = null;
        long? bytesSent = null;
        long? receiveErrors = null;
        long? sendErrors = null;
        long? receiveDiscards = null;
        long? sendDiscards = null;
        try
        {
            var statistics = selectedInterface.GetIPv4Statistics();
            bytesReceived = statistics.BytesReceived;
            bytesSent = statistics.BytesSent;
            receiveErrors = statistics.IncomingPacketsWithErrors;
            sendErrors = statistics.OutgoingPacketsWithErrors;
            receiveDiscards = statistics.IncomingPacketsDiscarded;
            sendDiscards = statistics.OutgoingPacketsDiscarded;
        }
        catch (NetworkInformationException)
        {
        }

        return new RouteSnapshot(
            selectedInterface,
            interfaceIndex,
            ipv4Addresses,
            gateway,
            selectedInterface.Speed,
            bytesReceived,
            bytesSent,
            receiveErrors,
            sendErrors,
            receiveDiscards,
            sendDiscards);
    }

    private static bool IsPrivateIpv4Address(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4
            && (bytes[0] == 10
                || bytes[0] == 192 && bytes[1] == 168
                || bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31);
    }

    private static bool IsBenchmarkIpv4Address(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4
            && bytes[0] == 198
            && (bytes[1] == 18 || bytes[1] == 19);
    }

    private static bool IsPhysicalLanInterface(NetworkInterface networkInterface) =>
        networkInterface.NetworkInterfaceType is
            NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.FastEthernetFx
            or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.Wireless80211;

    private static bool HasBenchmarkIpv4Address(
        NetworkInterface networkInterface)
    {
        try
        {
            return networkInterface.GetIPProperties().UnicastAddresses.Any(
                address => address.Address.AddressFamily
                    == AddressFamily.InterNetwork
                    && IsBenchmarkIpv4Address(address.Address));
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    private static bool HasPrivateIpv4Gateway(
        NetworkInterface networkInterface)
    {
        try
        {
            return networkInterface.GetIPProperties().GatewayAddresses.Any(
                address => address.Address.AddressFamily
                    == AddressFamily.InterNetwork
                    && IsPrivateIpv4Address(address.Address));
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    private static bool HasPrivateIpv4Address(
        NetworkInterface networkInterface)
    {
        try
        {
            return networkInterface.GetIPProperties().UnicastAddresses.Any(
                address => address.Address.AddressFamily
                    == AddressFamily.InterNetwork
                    && IsPrivateIpv4Address(address.Address));
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    private static bool HasAnyIpv4Gateway(NetworkInterface networkInterface)
    {
        try
        {
            return networkInterface.GetIPProperties().GatewayAddresses.Any(
                address => address.Address.AddressFamily
                    == AddressFamily.InterNetwork
                    && !IPAddress.Any.Equals(address.Address)
                    && !IPAddress.None.Equals(address.Address));
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    private static NetworkInterface? FindInterface(int interfaceIndex)
    {
        foreach (var candidate in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (candidate.GetIPProperties().GetIPv4Properties()?.Index
                    == interfaceIndex)
                {
                    return candidate;
                }
            }
            catch (NetworkInformationException)
            {
            }
        }

        return null;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(
        out FileTime idleTime,
        out FileTime kernelTime,
        out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [DllImport("iphlpapi.dll")]
    private static extern uint GetBestRoute(
        uint destinationAddress,
        uint sourceAddress,
        out MibIpForwardRow bestRoute);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;

        public readonly ulong ToUInt64() => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysicalBytes;
        public ulong AvailablePhysicalBytes;
        public ulong TotalPageFileBytes;
        public ulong AvailablePageFileBytes;
        public ulong TotalVirtualBytes;
        public ulong AvailableVirtualBytes;
        public ulong AvailableExtendedVirtualBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibIpForwardRow
    {
        public uint ForwardDestination;
        public uint ForwardMask;
        public uint ForwardPolicy;
        public uint ForwardNextHop;
        public uint ForwardInterfaceIndex;
        public uint ForwardType;
        public uint ForwardProtocol;
        public uint ForwardAge;
        public uint ForwardNextHopAutonomousSystem;
        public uint ForwardMetric1;
        public uint ForwardMetric2;
        public uint ForwardMetric3;
        public uint ForwardMetric4;
        public uint ForwardMetric5;
    }

    private sealed record RouteSnapshot(
        NetworkInterface NetworkInterface,
        int? InterfaceIndex,
        string Ipv4Addresses,
        string? Gateway,
        long LinkSpeedBitsPerSecond,
        long? BytesReceived,
        long? BytesSent,
        long? ReceiveErrors,
        long? SendErrors,
        long? ReceiveDiscards,
        long? SendDiscards);

    private sealed record GatewayPingSnapshot(bool Success, long? RoundtripMs);
}
