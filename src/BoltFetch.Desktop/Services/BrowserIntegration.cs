using System.IO;
using BoltFetch.Integration;

namespace BoltFetch.Desktop.Services;

/// <summary>Ayarlar penceresi ve <c>--register-browser</c> için gerçek (HKCU + diskteki host) tarayıcı kaydı.</summary>
public sealed class BrowserIntegration(BrowserRegistration registration)
{
    public const string HostExeName = "BoltFetch.NativeHost.exe";

    public static BrowserIntegration CreateDefault()
    {
        var baseDirectory = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        return new BrowserIntegration(new BrowserRegistration(
            new RegistryBrowserStore(), BrowserRegistration.DefaultManifestDirectory(), Path.Combine(baseDirectory, HostExeName)));
    }

    public BrowserRegistrationState State => registration.GetState();

    /// <summary>Kaydeder/kaldırır; hata olursa kısa kullanıcı mesajı, başarıda null.</summary>
    public string? Run(bool register) => register ? registration.Register() : registration.Unregister();

    public string StatusText => State switch
    {
        BrowserRegistrationState.Registered => "Kayıtlı (Chrome, Edge ve Firefox)",
        BrowserRegistrationState.NeedsRepair => "Kısmen kayıtlı ya da eski yol — yeniden Kaydet",
        _ => "Kayıtlı değil",
    };
}
