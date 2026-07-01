namespace PowerPlanSwitcher.WatchdogService;

using System.ComponentModel;
using System.Runtime.InteropServices;

internal static class RemoteSessionMonitor
{
    public static RemoteSessionSnapshot GetSnapshot()
    {
        if (!WTSEnumerateSessions(
                IntPtr.Zero,
                0,
                1,
                out var sessionBuffer,
                out var sessionCount))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        try
        {
            var activeRemoteSessions = 0;
            var disconnectedRemoteSessions = 0;
            var remoteSessions = new List<string>();
            var sessionInfoSize = Marshal.SizeOf<WtsSessionInfo>();

            for (var index = 0; index < sessionCount; index++)
            {
                var sessionInfoPointer = IntPtr.Add(
                    sessionBuffer,
                    index * sessionInfoSize);
                var sessionInfo =
                    Marshal.PtrToStructure<WtsSessionInfo>(sessionInfoPointer);
                var stationName = sessionInfo.WinStationName ?? string.Empty;

                if (!IsRemoteDesktopSession(stationName)
                    || sessionInfo.State == WtsConnectState.WTSListen)
                {
                    continue;
                }

                if (sessionInfo.State == WtsConnectState.WTSActive)
                {
                    activeRemoteSessions++;
                }
                else if (sessionInfo.State == WtsConnectState.WTSDisconnected)
                {
                    disconnectedRemoteSessions++;
                }

                remoteSessions.Add(
                    $"{stationName}:{sessionInfo.State}:#{sessionInfo.SessionId}");
            }

            return new RemoteSessionSnapshot(
                activeRemoteSessions,
                disconnectedRemoteSessions,
                remoteSessions.Count == 0
                    ? "<none>"
                    : string.Join(", ", remoteSessions));
        }
        finally
        {
            WTSFreeMemory(sessionBuffer);
        }
    }

    private static bool IsRemoteDesktopSession(string stationName) =>
        stationName.StartsWith("RDP-", StringComparison.OrdinalIgnoreCase)
        || stationName.StartsWith("ICA-", StringComparison.OrdinalIgnoreCase);

    [DllImport(
        "wtsapi32.dll",
        EntryPoint = "WTSEnumerateSessionsW",
        SetLastError = true,
        CharSet = CharSet.Unicode)]
    private static extern bool WTSEnumerateSessions(
        IntPtr serverHandle,
        int reserved,
        int version,
        out IntPtr sessionInfo,
        out int count);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WtsSessionInfo
    {
        public int SessionId;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? WinStationName;

        public WtsConnectState State;
    }

    private enum WtsConnectState
    {
        WTSActive,
        WTSConnected,
        WTSConnectQuery,
        WTSShadow,
        WTSDisconnected,
        WTSIdle,
        WTSListen,
        WTSReset,
        WTSDown,
        WTSInit,
    }
}

internal sealed record RemoteSessionSnapshot(
    int ActiveRemoteSessions,
    int DisconnectedRemoteSessions,
    string Summary);
