namespace SystemManagement;

public interface ISystemManager
{
    public bool IsFullscreenAppActive();

    public void RestartComputer(string reason);
}
