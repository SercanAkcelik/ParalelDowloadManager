using System.Globalization;

namespace BoltFetch.Cli.Parsing;

/// <summary>"500K", "10M", "1.5MB", "2GiB" gibi boyutları bayta çevirir (K = 1024). Kültürden bağımsızdır.</summary>
internal static class SizeParser
{
    public static bool TryParse(string? text, out long bytes)
    {
        bytes = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim();
        var i = 0;
        while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.'))
        {
            i++;
        }

        if (i == 0 || !double.TryParse(s.AsSpan(0, i), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }

        var unit = s[i..].Trim();
        double multiplier;
        if (unit.Length == 0 || unit.Equals("B", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1;
        }
        else
        {
            var letter = char.ToUpperInvariant(unit[0]);
            var rest = unit[1..];
            if (!(rest.Length == 0
                || rest.Equals("B", StringComparison.OrdinalIgnoreCase)
                || rest.Equals("iB", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            multiplier = letter switch
            {
                'K' => 1024d,
                'M' => 1024d * 1024,
                'G' => 1024d * 1024 * 1024,
                'T' => 1024d * 1024 * 1024 * 1024,
                _ => 0,
            };
            if (multiplier == 0)
            {
                return false;
            }
        }

        var result = number * multiplier;
        if (double.IsNaN(result) || result < 1 || result >= long.MaxValue)
        {
            return false;
        }

        bytes = (long)result;
        return true;
    }
}
