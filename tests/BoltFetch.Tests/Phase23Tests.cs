using System.Xml.Linq;
using BoltFetch.Settings;

namespace BoltFetch.Tests;

public sealed class Phase23Tests
{
    [Theory]
    [InlineData("System", false, "Light")]
    [InlineData("System", true, "Dark")]
    [InlineData("Light", true, "Light")]
    [InlineData("Dark", false, "Dark")]
    public void ResolvesEffectiveTheme(string requested, bool systemIsDark, string expected)
    {
        Assert.Equal(Enum.Parse<AppTheme>(expected), Enum.Parse<AppTheme>(requested).Resolve(systemIsDark));
    }

    [Fact]
    public void SettingsWithoutThemeUseSystem()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            File.WriteAllText(path, """{"FormatVersion":2,"DefaultConnections":6}""");
            var result = new SettingsStore(path, disableDefaultProtector: true).Load();

            Assert.Null(result.Warning);
            Assert.Equal(6, result.Settings.DefaultConnections);
            Assert.Equal(AppTheme.System, result.Settings.Theme);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void PalettesDeclareTheSameResourceKeys()
    {
        var light = ReadPalette("Light");
        var dark = ReadPalette("Dark");

        Assert.NotEmpty(light);
        Assert.Equal(light.Keys.Order(StringComparer.Ordinal), dark.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void PaletteTextMeetsMinimumContrast(string theme)
    {
        var palette = ReadPalette(theme);
        foreach (var text in new[] { "TextPrimaryBrush", "TextSecondaryBrush", "TextTertiaryBrush" })
        {
            foreach (var surface in new[] { "WindowBrush", "SurfaceBrush", "SurfaceAltBrush", "HoverBrush", "SelectedBrush", "DividerBrush" })
            {
                AssertContrast(palette, text, surface);
            }
        }

        foreach (var accent in new[] { "AccentBrush", "AccentHoverBrush", "AccentPressedBrush" })
        {
            AssertContrast(palette, "OnAccentBrush", accent);
        }

        foreach (var surface in new[] { "WindowBrush", "SurfaceBrush", "SurfaceAltBrush" })
        {
            AssertContrast(palette, "WarningBrush", surface);
            AssertContrast(palette, "DangerBrush", surface);
        }

        AssertContrast(palette, "WarningBrush", "WarningBackgroundBrush");
        AssertContrast(palette, "DangerBrush", "DangerBackgroundBrush");
    }

    private static Dictionary<string, string> ReadPalette(string theme)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "BoltFetch.sln")))
        {
            directory = directory.Parent ?? throw new DirectoryNotFoundException("BoltFetch.sln");
        }

        var palette = XDocument.Load(Path.Combine(directory.FullName, "src", "BoltFetch.Desktop", "Themes", $"Colors.{theme}.xaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        return palette.Root!.Elements()
            .ToDictionary(element => element.Attribute(xaml + "Key")!.Value,
                element => element.Attribute("Color")?.Value ?? element.Value);
    }

    private static void AssertContrast(Dictionary<string, string> palette, string foreground, string background)
    {
        var first = Luminance(palette[foreground]);
        var second = Luminance(palette[background]);
        var ratio = (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
        Assert.True(ratio >= 4.5, $"{foreground} / {background}: {ratio:F2}");
    }

    private static double Luminance(string rgb)
    {
        static double Linearize(ReadOnlySpan<char> hex)
        {
            var channel = Convert.ToInt32(hex.ToString(), 16) / 255.0;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(rgb.AsSpan(1, 2))
            + 0.7152 * Linearize(rgb.AsSpan(3, 2))
            + 0.0722 * Linearize(rgb.AsSpan(5, 2));
    }
}
