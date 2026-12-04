namespace BoltFetch.Tests.TestServer;

/// <summary>Sunucunun aldığı bir isteğin kaydı.</summary>
public sealed record RecordedRequest(
    string Method,
    string PathAndQuery,
    IReadOnlyDictionary<string, string[]> Headers)
{
    /// <summary>İsteğin protokolü (ör. "HTTP/1.1", "HTTP/2").</summary>
    public string Protocol { get; init; } = string.Empty;

    /// <summary>İsteğin geldiği sunucu bağlantısı kimliği (H2'de tek bağlantı üstünde çok stream).</summary>
    public string ConnectionId { get; init; } = string.Empty;

    public bool HasHeader(string name) => Headers.ContainsKey(name);

    public string? GetHeader(string name) =>
        Headers.TryGetValue(name, out var values) ? string.Join(",", values) : null;
}
