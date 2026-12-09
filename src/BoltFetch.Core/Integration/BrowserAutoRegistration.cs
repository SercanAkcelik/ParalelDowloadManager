using System.Diagnostics;

namespace BoltFetch.Integration;

public sealed class BrowserAutoRegistration(BrowserRegistration registration, Func<bool> hostExists)
{
    public void Run(bool enabled)
    {
        if (!enabled)
        {
            return;
        }

        try
        {
            if (hostExists() && registration.GetState() != BrowserRegistrationState.Registered
                && registration.Register() is { } error)
            {
                Trace.TraceWarning("{0}", error);
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Otomatik tarayıcı kaydı yapılamadı: {0}", ex);
        }
    }
}
