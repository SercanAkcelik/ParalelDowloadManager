using System.Globalization;

namespace BoltFetch.Cli.Parsing;

/// <summary>İnsan okunur boyut/süre/hız biçimleri (ikili birimler, kültürden bağımsız).</summary>
internal static class SizeFormatter
{
    private static readonly string[] Units = ["B", "KiB", "MiB", "GiB", "TiB"];

    public static string Bytes(long bytes)
    {
        double v = bytes;
        var u = 0;
        while (v >= 1024 && u < Units.Length - 1)
        {
            v /= 1024;
            u++;
        }

        return u == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes} B")
            : string.Create(CultureInfo.InvariantCulture, $"{v:0.##} {Units[u]}");
    }

    public static string Speed(double bytesPerSecond) => Bytes((long)bytesPerSecond) + "/s";

    public static string Duration(TimeSpan t) =>
        t.TotalSeconds < 60
            ? string.Create(CultureInfo.InvariantCulture, $"{t.TotalSeconds:0.00} sn")
            : t.TotalHours < 1
                ? string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalMinutes}:{t.Seconds:00}")
                : string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}");
}
