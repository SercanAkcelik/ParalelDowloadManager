using System.Text.Json;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Integration;
using BoltFetch.Queue;
using BoltFetch.Settings;

namespace BoltFetch.Tests;

public sealed class Phase22cTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("boltfetch-22c-");
    private readonly FakeRegistry _registry = new();

    private string HostPath => Path.Combine(_directory.FullName, BrowserIntegration.HostExeName);
    private string ManifestDirectory => Path.Combine(_directory.FullName, "manifests");
    private BrowserRegistration Registration => new(_registry, ManifestDirectory, HostPath);
    private SettingsStore SettingsStore => new(Path.Combine(_directory.FullName, "settings.json"), disableDefaultProtector: true);

    [Fact]
    public void PresentHostIsRegisteredAndValidRegistrationIsKept()
    {
        File.WriteAllText(HostPath, "");

        AutoRegister(enabled: true);
        Assert.Equal(BrowserRegistrationState.Registered, Registration.GetState());
        Assert.Equal(3, _registry.Writes);

        AutoRegister(enabled: true);
        Assert.Equal(3, _registry.Writes);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void MissingHostOrOptOutLeavesRegistrationUntouched(bool enabled, bool hostPresent)
    {
        if (hostPresent)
        {
            File.WriteAllText(HostPath, "");
        }

        AutoRegister(enabled);

        Assert.Equal(0, _registry.Reads);
        Assert.Equal(0, _registry.Writes);
        Assert.False(Directory.Exists(ManifestDirectory));
    }

    [Fact]
    public void PresentHostReplacesRegistrationForAnotherInstallation()
    {
        var otherHost = Path.Combine(_directory.FullName, "other.exe");
        File.WriteAllText(otherHost, "");
        Assert.Null(new BrowserRegistration(_registry, ManifestDirectory, otherHost).Register());
        File.WriteAllText(HostPath, "");

        AutoRegister(enabled: true);

        Assert.Equal(BrowserRegistrationState.Registered, Registration.GetState());
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Registration.ManifestPath));
        Assert.Equal(HostPath, manifest.RootElement.GetProperty("path").GetString());
    }

    [Fact]
    public void AutomaticRegistrationContainsUnexpectedRegistryErrors()
    {
        File.WriteAllText(HostPath, "");
        _registry.FailOnRead = true;

        AutoRegister(enabled: true);

        Assert.Equal(1, _registry.Reads);
        Assert.Equal(0, _registry.Writes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void SettingsWithoutBrowserPreferenceDefaultToEnabled(int version)
    {
        var store = SettingsStore;
        File.WriteAllText(store.Path, $$"""{"FormatVersion":{{version}}}""");

        Assert.True(store.Load().Settings.AutoRegisterBrowser);
    }

    [Fact]
    public void BrowserButtonsPersistPreferenceEvenWithoutSavingTheSettingsDialog()
    {
        var store = SettingsStore;
        var current = store.Load().Settings;
        File.WriteAllText(HostPath, "");
        Assert.Null(Registration.Register());
        var browser = new BrowserIntegration(Registration, saveAutoRegistration: store.SaveBrowserAutoRegistration);
        var vm = new SettingsViewModel(current, new TestDialogs(), browser);

        vm.UnregisterBrowserCommand.Execute(null);

        Assert.False(SettingsStore.Load().Settings.AutoRegisterBrowser);
        Assert.Equal(BrowserRegistrationState.NotRegistered, Registration.GetState());
        var unrelatedEdit = current.Clone();
        unrelatedEdit.MonitorClipboard = true;
        store.Save(unrelatedEdit);
        Assert.False(SettingsStore.Load().Settings.AutoRegisterBrowser);

        vm.RegisterBrowserCommand.Execute(null);

        var reloaded = SettingsStore.Load().Settings;
        Assert.True(reloaded.AutoRegisterBrowser);
        Assert.True(reloaded.MonitorClipboard);
        Assert.Equal(BrowserRegistrationState.Registered, Registration.GetState());
    }

    private void AutoRegister(bool enabled) =>
        new BrowserAutoRegistration(Registration, () => File.Exists(HostPath)).Run(enabled);

    public void Dispose() => _directory.Delete(recursive: true);

    private sealed class FakeRegistry : IBrowserRegistryStore
    {
        private readonly Dictionary<string, string> _values = new();
        public int Reads { get; private set; }
        public int Writes { get; private set; }
        public bool FailOnRead { get; set; }

        public string? GetDefaultValue(string subKeyPath)
        {
            Reads++;
            return FailOnRead ? throw new InvalidOperationException("Registry unavailable") : _values.GetValueOrDefault(subKeyPath);
        }

        public void SetDefaultValue(string subKeyPath, string value)
        {
            Writes++;
            _values[subKeyPath] = value;
        }

        public void DeleteSubKeyTree(string subKeyPath) => _values.Remove(subKeyPath);
    }

    private sealed class TestDialogs : IDialogService
    {
        public IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl = null) => throw new NotSupportedException();
        public AppSettings? ShowSettings(AppSettings current) => throw new NotSupportedException();
        public bool Confirm(string title, string message) => throw new NotSupportedException();
        public void ShowMessage(string title, string message) => throw new InvalidOperationException(message);
        public string? PickFolder(string? initial) => throw new NotSupportedException();
    }
}
