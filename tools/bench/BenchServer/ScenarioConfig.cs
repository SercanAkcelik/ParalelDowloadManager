using System.Text.Json;

namespace BoltFetch.BenchServer;

/// <summary>Bir senaryonun kuralları. Hız alanları bayt/sn, 0 = sınırsız.</summary>
public sealed class ScenarioConfig
{
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public bool Range { get; set; } = true;
    public long PerConnBps { get; set; }
    public long TotalBps { get; set; }
    public int LatencyMs { get; set; }
    public int MaxConcurrent { get; set; }
    /// <summary>"429" ya da "reject".</summary>
    public string? MaxMode { get; set; }
    public int SlowEvery { get; set; }
    public long SlowBps { get; set; }
    public int DropEvery { get; set; }
    public long DropAfterBytes { get; set; }
    public double SignedTtlSeconds { get; set; }

    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static IReadOnlyList<ScenarioConfig> Load(string path)
    {
        using var stream = File.OpenRead(path);
        using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        var list = doc.RootElement.GetProperty("scenarios").Deserialize<List<ScenarioConfig>>(JsonOptions)
                   ?? throw new InvalidDataException("scenarios boş.");
        foreach (var s in list)
        {
            if (string.IsNullOrWhiteSpace(s.Name) || s.Size <= 0)
            {
                throw new InvalidDataException($"Geçersiz senaryo: '{s.Name}'.");
            }
        }

        return list;
    }
}
