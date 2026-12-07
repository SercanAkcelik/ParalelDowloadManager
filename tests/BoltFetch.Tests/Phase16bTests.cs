using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Engine;
using BoltFetch.Queue;
using BoltFetch.Settings;

namespace BoltFetch.Tests;

public sealed class Phase16bTests
{
    [Theory]
    [InlineData("https://x.test/download/app.zip", "https://cdn.test/a1b2c3?X-Amz-Signature=example", "app.zip")]
    [InlineData("https://x.test/download", "https://cdn.test/files/file.zip", "file.zip")]
    [InlineData("https://x.test/get.zip", "https://cdn.test/other.zip", "get.zip")]
    public void Redirect_name_used_only_when_original_has_no_extension(string original, string final, string expected) =>
        Assert.Equal(expected, BoltFetch.Storage.FilenameSanitizer.Resolve(null, new Uri(final), new Uri(original)));

    [Theory]
    [InlineData("x.zip", "Compressed")]
    [InlineData("x.tar.gz", "Compressed")]
    [InlineData("x.PDF", "Documents")]
    [InlineData("x.flac", "Music")]
    [InlineData("x.msixbundle", "Programs")]
    [InlineData("x.mkv", "Video")]
    [InlineData("x", "General")]
    [InlineData("x.webp", "General")]
    public void Default_categories_match_final_extension(string fileName, string expected) =>
        Assert.Equal(expected, DownloadCategories.Match(fileName, DownloadCategories.Defaults));

    [Theory]
    [InlineData("..")]
    [InlineData("../escape")]
    [InlineData(@"nested\escape")]
    [InlineData("C:")]
    [InlineData("NUL.txt")]
    [InlineData("LPT²")]
    [InlineData("CONIN$")]
    [InlineData("bad|name")]
    [InlineData("trailing.")]
    [InlineData(" ")]
    public void Settings_reject_invalid_folder_names(string name)
    {
        Assert.False(DownloadCategories.IsValidName(name));
        var settings = new AppSettings { Categories = [new(name, ["zip"])] };
        Assert.Contains(settings.Validate(), error => error.Contains("kategori adı", StringComparison.Ordinal));
    }

    [Fact]
    public void Categories_round_trip_and_missing_v2_fields_use_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"boltfetch-settings-{Guid.NewGuid():N}.json");
        var store = new SettingsStore(path, disableDefaultProtector: true);
        try
        {
            File.WriteAllText(path, """{"FormatVersion":2,"ShowCompletionDialog":false}""");
            var legacy = store.Load();
            Assert.Null(legacy.Warning);
            Assert.True(legacy.Settings.CategorizeDownloads);
            Assert.False(legacy.Settings.ShowCompletionDialog);
            Assert.Equal(DownloadCategories.Defaults, legacy.Settings.Categories);

            var draft = new AppSettings
            {
                CategorizeDownloads = false,
                Categories = [new("Arşivler", ["CBZ"]), new("Diğer", [])],
            };
            store.Save(draft);
            var result = store.Load();
            Assert.Null(result.Warning);
            Assert.False(result.Settings.CategorizeDownloads);
            Assert.Contains("\"FormatVersion\": 2", File.ReadAllText(path));
            Assert.Collection(result.Settings.Categories,
                category =>
                {
                    Assert.Equal("Arşivler", category.Name);
                    Assert.Equal("CBZ", Assert.Single(category.Extensions));
                },
                category =>
                {
                    Assert.Equal("Diğer", category.Name);
                    Assert.Empty(category.Extensions);
                });
            Assert.Equal("Arşivler", DownloadCategories.Match("file.cbz", result.Settings.Categories));
            Assert.Equal("Diğer", DownloadCategories.Match("file.zip", result.Settings.Categories));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Add_shows_url_suggestion_and_only_applies_category_at_default_folder()
    {
        var root = Path.GetTempPath();
        using var vm = new AddUrlViewModel(new DownloadEngine(), new Dialogs(), new AppSettings { DefaultFolder = root },
            "https://example.invalid/clip.MP4");

        Assert.Equal($"→ {Path.Combine(root, "Video")}", vm.CategorySuggestion);
        vm.AddCommand.Execute(null);
        var request = Assert.Single(vm.Result);
        Assert.True(request.ApplyCategory);
        Assert.Null(request.FileName);
        Assert.True(request.WithSecrets([], "cookie").ApplyCategory);

        vm.TargetFolder = Path.Combine(root, "manual");
        Assert.Null(vm.CategorySuggestion);
        vm.AddCommand.Execute(null);
        Assert.False(Assert.Single(vm.Result).ApplyCategory);

        vm.TargetFolder = Path.TrimEndingDirectorySeparator(root);
        vm.FileName = "custom.pdf";
        Assert.Equal($"→ {Path.Combine(root, "Documents")}", vm.CategorySuggestion);
        vm.AddCommand.Execute(null);
        Assert.True(Assert.Single(vm.Result).ApplyCategory);
        Assert.Equal("custom.pdf", Assert.Single(vm.Result).FileName);
    }

    [Fact]
    public void Add_skips_categories_when_disabled()
    {
        using var vm = new AddUrlViewModel(new DownloadEngine(), new Dialogs(), new AppSettings { CategorizeDownloads = false },
            "https://example.invalid/clip.mp4");

        Assert.Null(vm.CategorySuggestion);
        vm.AddCommand.Execute(null);
        Assert.False(Assert.Single(vm.Result).ApplyCategory);
    }

    private sealed class Dialogs : IDialogService
    {
        public IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl) => throw new NotSupportedException();
        public AppSettings? ShowSettings(AppSettings current) => throw new NotSupportedException();
        public bool Confirm(string title, string message) => throw new NotSupportedException();
        public void ShowMessage(string title, string message) => throw new NotSupportedException();
        public string? PickFolder(string? initial) => throw new NotSupportedException();
    }
}
