namespace BoltFetch.Cli.Parsing;

/// <summary>"Ad: Değer" biçimindeki -H değerlerini ayrıştırır.</summary>
internal static class HeaderParser
{
    public static bool TryParse(string? text, out KeyValuePair<string, string> header, out string error)
    {
        header = default;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Başlık boş; beklenen biçim 'Ad: Değer'.";
            return false;
        }

        var idx = text.IndexOf(':', StringComparison.Ordinal);
        if (idx <= 0)
        {
            error = $"Geçersiz başlık '{text}'; beklenen biçim 'Ad: Değer'.";
            return false;
        }

        var name = text[..idx].Trim();
        var value = text[(idx + 1)..].Trim();
        if (name.Length == 0 || name.Any(static c => c <= ' ' || c == 127 || c == ':' || c > 126))
        {
            error = $"Geçersiz başlık adı '{name}'; boşluk/denetim karakteri içeremez.";
            return false;
        }

        if (value.Any(static c => c is '\r' or '\n' or '\0'))
        {
            error = $"'{name}' başlığının değeri satır sonu içeremez.";
            return false;
        }

        header = new KeyValuePair<string, string>(name, value);
        return true;
    }
}
