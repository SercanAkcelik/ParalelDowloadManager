using BoltFetch.Desktop.ViewModels;
using BoltFetch.Settings;

namespace BoltFetch.Tests;

public sealed class Phase24Tests
{
    [Theory]
    [InlineData(CloseSource.Window, true, true, false, CloseAction.Hide, true)]
    [InlineData(CloseSource.Window, true, true, true, CloseAction.Hide, false)]
    [InlineData(CloseSource.Window, true, false, false, CloseAction.ConfirmExit, false)]
    [InlineData(CloseSource.Window, true, false, true, CloseAction.ConfirmExit, false)]
    [InlineData(CloseSource.Window, false, true, false, CloseAction.ConfirmExit, false)]
    [InlineData(CloseSource.Window, false, true, true, CloseAction.ConfirmExit, false)]
    [InlineData(CloseSource.Window, false, false, false, CloseAction.ConfirmExit, false)]
    [InlineData(CloseSource.Window, false, false, true, CloseAction.ConfirmExit, false)]
    public void WindowCloseHonorsTrayAvailabilityAndSettings(
        CloseSource source, bool closeToTray, bool trayAvailable, bool hintShown, CloseAction action, bool showHint)
    {
        Assert.Equal((action, showHint), CloseToTrayPolicy.Decide(source, closeToTray, trayAvailable, hintShown));
    }

    [Theory]
    [InlineData(CloseSource.TrayExit, CloseAction.ConfirmExit)]
    [InlineData(CloseSource.SessionEnding, CloseAction.Exit)]
    [InlineData(CloseSource.QueueExit, CloseAction.Exit)]
    public void ExplicitExitIgnoresTrayAvailabilityAndSettings(CloseSource source, CloseAction action)
    {
        bool[] states = [false, true];
        foreach (var closeToTray in states)
        foreach (var trayAvailable in states)
        foreach (var hintShown in states)
        {
            Assert.Equal((action, false), CloseToTrayPolicy.Decide(source, closeToTray, trayAvailable, hintShown));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OlderSettingsUseTrayDefaults(int version)
    {
        using var directory = new SettingsDirectory();
        File.WriteAllText(directory.Store.Path, $$"""{"FormatVersion":{{version}},"DefaultConnections":6}""");

        var result = directory.Store.Load();

        Assert.Null(result.Warning);
        Assert.Equal(6, result.Settings.DefaultConnections);
        Assert.True(result.Settings.CloseToTray);
        Assert.False(result.Settings.TrayHintShown);
    }

    [Fact]
    public void TraySettingsSurviveSaveAndBrowserPreferenceUpdates()
    {
        using var directory = new SettingsDirectory();
        var settings = directory.Store.Load().Settings;
        settings.CloseToTray = false;
        settings.TrayHintShown = true;
        directory.Store.Save(settings);
        directory.Store.SaveBrowserAutoRegistration(false);
        directory.Store.Save(settings);

        var result = directory.Store.Load();

        Assert.Null(result.Warning);
        Assert.False(result.Settings.CloseToTray);
        Assert.True(result.Settings.TrayHintShown);
        Assert.False(result.Settings.AutoRegisterBrowser);
    }

    private sealed class SettingsDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

        public SettingsStore Store => new(Path.Combine(_directory.FullName, "settings.json"), disableDefaultProtector: true);

        public void Dispose() => _directory.Delete(recursive: true);
    }
}
