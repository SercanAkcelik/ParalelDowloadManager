namespace Pdm.Scheduling;

public interface IPowerActions
{
    void Sleep();

    void Shutdown();

    void RequestExitApp();
}
