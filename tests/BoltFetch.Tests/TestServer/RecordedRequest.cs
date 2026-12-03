namespace BoltFetch.Tests.TestServer;

/// <summary>Sunucunun aldığı bir isteğin kaydı.</summary>
public sealed record RecordedRequest(
    string Method,
    string PathAndQuery,
    IReadOnlyDictionary<string, string[]> Headers)
{
    public bool HasHeader(string name) => Headers.ContainsKey(name);

    public string? GetHeader(string name) =>
        Headers.TryGetValue(name, out var values) ? string.Join(",", values) : null;
}
