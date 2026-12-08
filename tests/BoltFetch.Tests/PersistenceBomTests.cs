using System.Text;
using BoltFetch.Queue;
using BoltFetch.Settings;
using BoltFetch.Storage;

namespace BoltFetch.Tests;

public sealed class PersistenceBomTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "bom-tests", Guid.NewGuid().ToString("N"));

    public PersistenceBomTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void SettingsStore_loads_utf8_bom_without_warning_or_backup()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{"FormatVersion":2,"DefaultConnections":6}""", Encoding.UTF8);

        var result = new SettingsStore(path, disableDefaultProtector: true).Load();

        Assert.Equal(6, result.Settings.DefaultConnections);
        Assert.Null(result.Warning);
        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(_dir, "settings.json.bad-*"));
    }

    [Fact]
    public async Task Queue_loads_items_from_utf8_bom_file()
    {
        var path = Path.Combine(_dir, "queue.json");
        File.WriteAllText(path, """
            {
              "FormatVersion": 1,
              "Items": [
                {
                  "Id": "2f57c5e2-27dc-4236-aa3c-5d70f290e639",
                  "Url": "https://example.invalid/file",
                  "TargetFolder": ".",
                  "State": "Paused"
                }
              ]
            }
            """, Encoding.UTF8);

        await using var manager = new DownloadManager(new DownloadManagerOptions
        {
            QueueFilePath = path,
            DisableDefaultSecretProtector = true,
        });

        var item = Assert.Single(manager.Items);
        Assert.Equal(new Guid("2f57c5e2-27dc-4236-aa3c-5d70f290e639"), item.Id);
        Assert.Equal(DownloadState.Paused, item.State);
        Assert.Empty(Directory.GetFiles(_dir, "queue.json.bad-*"));
    }

    [Fact]
    public void ResumeJournal_loads_utf8_bom_metadata()
    {
        var finalPath = Path.Combine(_dir, "out.bin");
        File.WriteAllText(ResumeJournal.MetaPathFor(finalPath), """
            {
              "FormatVersion": 1,
              "TotalBytes": 1024,
              "Segments": [{ "Start": 0, "End": 1024, "PersistedOffset": 512 }]
            }
            """, Encoding.UTF8);

        var (status, metadata) = ResumeJournal.TryLoad(finalPath);

        Assert.Equal(JournalLoadStatus.Ok, status);
        Assert.NotNull(metadata);
        Assert.Equal(512L, Assert.Single(metadata.Segments).PersistedOffset);
    }
}
