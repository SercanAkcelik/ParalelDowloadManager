namespace BoltFetch.Ipc;

public enum CommandKind
{
    /// <summary>Yalnızca pencereyi öne getir (argümansız başlatma).</summary>
    Show,

    /// <summary>URL ekle (<c>--add URL [--start]</c>).</summary>
    Add,

    /// <summary>Ayrıştırma hatası; <see cref="CommandLineRequest.Error"/> dolu.</summary>
    Invalid,
}

/// <summary>
/// Komut satırından ya da pipe'tan gelen, doğrulanmış istek. Yalnız URL ve start taşır (klasör/ad yok).
/// <see cref="Minimized"/> yalnız komut satırından (<c>--minimized</c>) gelir; pipe'a yazılmaz.
/// <see cref="Capture"/> (referer/cookie/dosya adı) yalnız pipe'tan gelir; <see cref="Parse"/> onu asla doldurmaz.
/// </summary>
public sealed record CommandLineRequest(CommandKind Kind, Uri? Url = null, bool Start = false, string? Error = null, bool Minimized = false, CaptureOptions? Capture = null)
{
    public static CommandLineRequest Show { get; } = new(CommandKind.Show);

    /// <summary><c>--minimized</c>: ilk örnek pencereyi göstermeden tepside başlar; ikinci örnek hiçbir şey göndermeden çıkar.</summary>
    public static CommandLineRequest ShowMinimized { get; } = new(CommandKind.Show, Minimized: true);

    public static CommandLineRequest Invalid(string error) => new(CommandKind.Invalid, Error: error);

    /// <summary>argümansız → Show; <c>--minimized</c> (tek başına) → Show+Minimized; <c>--add URL [--start]</c> → Add; başka her şey → Invalid.</summary>
    public static CommandLineRequest Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length == 0)
        {
            return Show;
        }

        string? urlText = null;
        var add = false;
        var start = false;
        var minimized = false;
        foreach (var arg in args)
        {
            switch (arg)
            {
                case "--add":
                    if (add)
                    {
                        return Invalid("--add birden çok kez verildi.");
                    }

                    add = true;
                    break;
                case "--start":
                    start = true;
                    break;
                case "--minimized":
                    minimized = true;
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        return Invalid($"Bilinmeyen bayrak: {arg}");
                    }

                    if (urlText is not null)
                    {
                        return Invalid("Yalnız tek bir URL verilebilir.");
                    }

                    urlText = arg;
                    break;
            }
        }

        if (minimized)
        {
            return add || start || urlText is not null
                ? Invalid("--minimized yalnız tek başına kullanılabilir.")
                : ShowMinimized;
        }

        if (!add)
        {
            return Invalid("Beklenmeyen argüman. Kullanım: BoltFetch.exe [--minimized | --add URL [--start]]");
        }

        if (urlText is null)
        {
            return Invalid("--add için bir URL gerekli.");
        }

        if (!UrlValidator.TryValidate(urlText, out var uri, out var error))
        {
            return Invalid(error);
        }

        return new CommandLineRequest(CommandKind.Add, uri, start);
    }
}

/// <summary>URL doğrulaması için tek yer (komut satırı ve pipe ortak kullanır).</summary>
public static class UrlValidator
{
    public const int MaxUrlLength = 4096;

    public static bool TryValidate(string? text, out Uri uri, out string error)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "URL boş.";
            return false;
        }

        if (text.Length > MaxUrlLength)
        {
            error = $"URL {MaxUrlLength} karakterden uzun.";
            return false;
        }

        foreach (var c in text)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                error = "URL boşluk veya denetim karakteri içeriyor.";
                return false;
            }
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var parsed))
        {
            error = "URL geçerli bir mutlak adres değil.";
            return false;
        }

        if (parsed.Scheme is not ("http" or "https"))
        {
            error = "Yalnız http/https URL'leri desteklenir.";
            return false;
        }

        if (parsed.UserInfo.Length > 0)
        {
            error = "Kullanıcı bilgisi (user:parola@) içeren URL'ler desteklenmez.";
            return false;
        }

        if (parsed.AbsoluteUri.Length > MaxUrlLength)
        {
            error = $"URL {MaxUrlLength} karakterden uzun.";
            return false;
        }

        uri = parsed;
        error = string.Empty;
        return true;
    }
}
