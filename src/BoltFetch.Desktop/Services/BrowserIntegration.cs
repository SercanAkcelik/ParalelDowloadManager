using System.Diagnostics;
using System.IO;
using BoltFetch.Integration;
using BoltFetch.Settings;

namespace BoltFetch.Desktop.Services;

/// <summary>Ayarlar penceresi ve <c>--register-browser</c> için gerçek (HKCU + diskteki host) tarayıcı kaydı.</summary>
public sealed class BrowserIntegration(
    BrowserRegistration registration, Func<bool>? hostExists = null, Action<bool>? saveAutoRegistration = null)
{
    public const string HostExeName = "BoltFetch.NativeHost.exe";

    private static readonly Lazy<BrowserIntegration> Default = new(Create);
    private readonly Lock _registrationLock = new();
    private bool _manualRegistrationRequested;

    public static BrowserIntegration CreateDefault() => Default.Value;

    private static BrowserIntegration Create()
    {
        var baseDirectory = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        var hostPath = Path.Combine(baseDirectory, HostExeName);
        return new BrowserIntegration(new BrowserRegistration(
            new RegistryBrowserStore(), BrowserRegistration.DefaultManifestDirectory(), hostPath),
            () => File.Exists(hostPath), enabled => new SettingsStore().SaveBrowserAutoRegistration(enabled));
    }

    public static void QueueAutoRegistration(bool enabled)
    {
        if (!enabled)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                CreateDefault().AutoRegister();
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("Otomatik tarayıcı kaydı yapılamadı: {0}", ex);
            }
        });
    }

    private void AutoRegister()
    {
        lock (_registrationLock)
        {
            if (hostExists is not null)
            {
                new BrowserAutoRegistration(registration, hostExists).Run(!_manualRegistrationRequested);
            }
        }
    }

    public BrowserRegistrationState State => registration.GetState();

    /// <summary>Kaydeder/kaldırır; hata olursa kısa kullanıcı mesajı, başarıda null.</summary>
    public string? Run(bool register) => register ? registration.Register() : registration.Unregister();

    public string? RunFromSettings(bool register)
    {
        lock (_registrationLock)
        {
            _manualRegistrationRequested = true;
            string? settingsError = null;
            try
            {
                saveAutoRegistration?.Invoke(register);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                settingsError = "Otomatik tarayıcı kaydı tercihi kaydedilemedi: " + ex.Message;
            }

            return Run(register) ?? settingsError;
        }
    }

    public string StatusText => State switch
    {
        BrowserRegistrationState.Registered => "Kayıtlı (Chrome, Edge ve Firefox)",
        BrowserRegistrationState.NeedsRepair => "Kısmen kayıtlı ya da eski yol — yeniden Kaydet",
        _ => "Kayıtlı değil",
    };
}
