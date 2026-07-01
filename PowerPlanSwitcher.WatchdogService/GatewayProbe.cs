namespace PowerPlanSwitcher.WatchdogService;

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

internal static class GatewayProbe
{
    public static async Task<GatewayPingResult> PingAsync(
        string configuredGatewayHost,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var target = ResolveGatewayTarget(configuredGatewayHost);
        if (string.IsNullOrWhiteSpace(target))
        {
            return GatewayPingResult.Failure(
                "<auto>",
                "No active IPv4 default gateway was found.");
        }

        using var ping = new Ping();
        using var _ = cancellationToken.Register(ping.SendAsyncCancel);

        try
        {
            var reply = await ping.SendPingAsync(
                target,
                (int)timeout.TotalMilliseconds).ConfigureAwait(false);

            return reply.Status == IPStatus.Success
                ? GatewayPingResult.SuccessResult(target)
                : GatewayPingResult.Failure(
                    target,
                    $"Ping status: {reply.Status}");
        }
        catch (PingException ex)
        {
            return GatewayPingResult.Failure(target, ex.Message);
        }
    }

    private static string? ResolveGatewayTarget(string configuredGatewayHost) =>
        string.IsNullOrWhiteSpace(configuredGatewayHost)
            ? ResolveDefaultGatewayHost()
            : configuredGatewayHost.Trim();

    private static string? ResolveDefaultGatewayHost()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(networkInterface =>
                networkInterface.OperationalStatus == OperationalStatus.Up
                && networkInterface.NetworkInterfaceType
                    is not NetworkInterfaceType.Loopback
                    and not NetworkInterfaceType.Tunnel)
            .SelectMany(networkInterface =>
                networkInterface.GetIPProperties().GatewayAddresses)
            .Select(gateway => gateway.Address)
            .Where(address =>
                address.AddressFamily == AddressFamily.InterNetwork
                && !IPAddress.Any.Equals(address)
                && !IPAddress.None.Equals(address))
            .OrderByDescending(IsPrivateIpv4Address)
            .ThenBy(IsBenchmarkIpv4Address)
            .Select(address => address.ToString())
            .FirstOrDefault();
    }

    private static bool IsPrivateIpv4Address(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || bytes[0] == 192 && bytes[1] == 168
            || bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31;
    }

    private static bool IsBenchmarkIpv4Address(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19);
    }
}

internal sealed record GatewayPingResult(
    string Target,
    bool Success,
    string FailureReason)
{
    public static GatewayPingResult SuccessResult(string target) =>
        new(target, true, string.Empty);

    public static GatewayPingResult Failure(
        string target,
        string failureReason) =>
        new(target, false, failureReason);
}
