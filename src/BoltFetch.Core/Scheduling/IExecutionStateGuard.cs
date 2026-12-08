namespace BoltFetch.Scheduling;

public interface IExecutionStateGuard : IDisposable
{
    void SetBusy(bool busy);
}
