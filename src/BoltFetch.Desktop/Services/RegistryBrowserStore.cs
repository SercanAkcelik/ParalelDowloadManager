using BoltFetch.Integration;
using Microsoft.Win32;

namespace BoltFetch.Desktop.Services;

/// <summary>HKCU üzerinde <see cref="IBrowserRegistryStore"/> (testler gerçek anahtara dokunmaz; sahte kullanır).</summary>
public sealed class RegistryBrowserStore : IBrowserRegistryStore
{
    public string? GetDefaultValue(string subKeyPath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
        return key?.GetValue(string.Empty) as string;
    }

    public void SetDefaultValue(string subKeyPath, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(subKeyPath, writable: true);
        key.SetValue(string.Empty, value, RegistryValueKind.String);
    }

    public void DeleteSubKeyTree(string subKeyPath) =>
        Registry.CurrentUser.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
}
