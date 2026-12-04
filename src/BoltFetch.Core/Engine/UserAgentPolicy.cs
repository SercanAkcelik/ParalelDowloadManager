using System.Reflection;
using BoltFetch.Models;

namespace BoltFetch.Engine;

/// <summary>Giden isteklerin User-Agent değeri. AOT uyumlu: yalnız assembly öznitelikleri okunur.</summary>
public static class UserAgentPolicy
{
    public const string HeaderName = "User-Agent";

    private static readonly Lazy<string> DefaultValue = new(BuildDefault);

    /// <summary>Varsayılan değer: <c>BoltFetch/{sürüm}</c>.</summary>
    public static string Default => DefaultValue.Value;

    /// <summary>
    /// Etkin User-Agent: önce <see cref="DownloadRequest.UserAgent"/>, sonra -H ile verilen User-Agent
    /// (ad büyük/küçük harf duyarsız), yoksa varsayılan.
    /// </summary>
    public static string Resolve(DownloadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.IsNullOrWhiteSpace(request.UserAgent))
        {
            return request.UserAgent;
        }

        foreach (var (name, value) in request.Headers)
        {
            if (IsUserAgent(name) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return Default;
    }

    public static bool IsUserAgent(string name) =>
        string.Equals(name?.Trim(), HeaderName, StringComparison.OrdinalIgnoreCase);

    private static string BuildDefault()
    {
        var assembly = typeof(UserAgentPolicy).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(version))
        {
            var plus = version.IndexOf('+', StringComparison.Ordinal);
            if (plus >= 0)
            {
                version = version[..plus];
            }
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            var v = assembly.GetName().Version;
            version = v is null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }

        return "BoltFetch/" + version;
    }
}
