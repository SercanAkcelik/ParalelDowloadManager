using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using BoltFetch.Settings;
using Microsoft.Win32;

namespace BoltFetch.Desktop.Services;

internal sealed partial class ThemeService : IDisposable
{
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const int ImmersiveDarkModeAttribute = 20;
    private readonly Application _application;
    private readonly string _preferencePath;
    private ResourceDictionary _palette;
    private AppTheme _effectiveTheme = AppTheme.Light;
    private AppTheme _savedTheme;
    private bool _disposed;

    static ThemeService()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnWindowLoaded));
    }

    public ThemeService(Application application, string settingsPath)
    {
        _application = application;
        _preferencePath = Path.Combine(Path.GetDirectoryName(settingsPath) ?? string.Empty, "theme.json");
        _palette = application.Resources.MergedDictionaries.Single(
            dictionary => dictionary.Source?.OriginalString.EndsWith("/Colors.Light.xaml", StringComparison.Ordinal) == true);
        _savedTheme = ReadPreference();
        RequestedTheme = _savedTheme;
        Apply();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public AppTheme RequestedTheme { get; private set; }

    public void SaveAndApply(AppTheme requested)
    {
        RequestedTheme = requested;
        Apply();
        if (_savedTheme == requested)
        {
            return;
        }

        var directory = Path.GetDirectoryName(_preferencePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = _preferencePath + ".tmp";
        File.WriteAllText(temporaryPath, $$"""{"Theme":"{{requested}}"}""");
        File.Move(temporaryPath, _preferencePath, overwrite: true);
        _savedTheme = requested;
    }

    public void Dispose()
    {
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    private AppTheme ReadPreference()
    {
        try
        {
            using var stream = File.OpenRead(_preferencePath);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("Theme", out var value) &&
                value.ValueKind == JsonValueKind.String)
            {
                return value.GetString() switch
                {
                    nameof(AppTheme.Light) => AppTheme.Light,
                    nameof(AppTheme.Dark) => AppTheme.Dark,
                    _ => AppTheme.System,
                };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Eski kurulumlarda bu dosya yoktur.
        }

        return AppTheme.System;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        _application.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            if (!_disposed && RequestedTheme == AppTheme.System)
            {
                Apply();
            }
        });
    }

    private void Apply()
    {
        var effective = RequestedTheme.Resolve(RequestedTheme == AppTheme.System && SystemUsesDarkTheme());
        if (effective == _effectiveTheme)
        {
            return;
        }

        var palette = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/BoltFetch;component/Themes/Colors.{effective}.xaml"),
        };
        var dark = effective == AppTheme.Dark;
#pragma warning disable WPF0001 // Fluent tema API'si.
        _application.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        var dictionaries = _application.Resources.MergedDictionaries;
        dictionaries[dictionaries.IndexOf(_palette)] = palette;
        _palette = palette;
        _effectiveTheme = effective;

        foreach (Window window in _application.Windows)
        {
            ApplyTitleBar(window, dark);
        }
    }

    private static bool SystemUsesDarkTheme()
    {
        try
        {
            return Registry.GetValue(PersonalizeKey, "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    private static void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Window window && ReferenceEquals(e.OriginalSource, window))
        {
#pragma warning disable WPF0001
            ApplyTitleBar(window, Application.Current?.ThemeMode == ThemeMode.Dark);
#pragma warning restore WPF0001
        }
    }

    private static void ApplyTitleBar(Window window, bool dark)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var enabled = dark ? 1 : 0;
        try
        {
            _ = DwmSetWindowAttribute(handle, ImmersiveDarkModeAttribute, in enabled, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Desteklenmeyen Windows sürümlerinde varsayılan başlık çubuğu kalır.
        }
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, in int value, int size);
}
