namespace PowerPlanSwitcher;

internal interface IGatewayWatchdogMonitor
{
    void StartMonitoring();

    void StopMonitoring();
}
