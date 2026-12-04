using BoltFetch.Integration;
using Microsoft.Win32;

namespace BoltFetch.Desktop.Services;

/// <summary><c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c> üzerinde <see cref="IRunValueStore"/> (testler gerçek anahtara dokunmaz; sahte kullanır).</summary>
public sealed class RegistryRunValueStore : IRunValueStore
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public string? Get(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(name) as string;
    }

    public void Set(string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public void Delete(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}
