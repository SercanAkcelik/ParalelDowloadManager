using System.CommandLine;
using System.CommandLine.Parsing;
using BoltFetch.Cli.Parsing;
using BoltFetch.Models;
using BoltFetch.Security;

namespace BoltFetch.Cli.Commands;

/// <summary>download/resume/probe/benchmark için ortak ağ seçenekleri.</summary>
internal sealed class NetworkOptions
{
    public Option<string[]> Header { get; } = new("--header", "-H")
    {
        Description = "Ek istek başlığı, 'Ad: Değer' (birden çok kez verilebilir).",
        HelpName = "Ad: Değer",
    };

    public Option<string?> Cookie { get; } = new("--cookie", "-b")
    {
        Description = "Cookie başlığı değeri (ör. 'a=1; b=2').",
    };

    public Option<string?> UserAgent { get; } = new("--user-agent")
    {
        Description = "User-Agent değeri (varsayılan: BoltFetch/{sürüm}). -H 'User-Agent: ...' ile de verilebilir.",
        HelpName = "değer",
    };

    public Option<string> Http { get; } = new("--http")
    {
        Description = "HTTP sürümü: 1, 2 (varsayılan) veya 3.",
        DefaultValueFactory = _ => "2",
        HelpName = "1|2|3",
    };

    public Option<bool> KeepHeadersOnRedirect { get; } = new("--keep-headers-on-redirect")
    {
        Description = "Yönlendirmede -H/-b başlıklarını (host/port/https→http değişiminde bile) korur. Güvenlik riski taşır.",
    };

    public Option<string?> Proxy { get; } = new("--proxy")
    {
        Description = "Proxy: 'none' (proxy kullanma) ya da http(s)://[kullanıcı:parola@]sunucu:port. Verilmezse sistem proxy'si.",
        HelpName = "URL|none",
    };

    public NetworkOptions()
    {
        Proxy.Validators.Add(r =>
        {
            var v = r.GetValueOrDefault<string?>();
            if (v is not null && !TryParseProxy(v, out _, out var err))
            {
                r.AddError(err!);
            }
        });
        Header.Validators.Add(r =>
        {
            foreach (var h in r.GetValueOrDefault<string[]>() ?? [])
            {
                if (!HeaderParser.TryParse(h, out _, out var err))
                {
                    r.AddError(err);
                }
            }
        });
        Http.Validators.Add(r =>
        {
            var v = r.GetValueOrDefault<string>();
            if (v is not ("1" or "2" or "3"))
            {
                r.AddError($"--http değeri 1, 2 veya 3 olmalı (verilen: '{v}').");
            }
        });
    }

    public void AddTo(Command command)
    {
        command.Options.Add(Header);
        command.Options.Add(Cookie);
        command.Options.Add(UserAgent);
        command.Options.Add(Http);
        command.Options.Add(KeepHeadersOnRedirect);
        command.Options.Add(Proxy);
    }

    /// <summary>--proxy değeri: null → sistem; "none" → proxy yok; URL → elle (parola hata mesajına yazılmaz).</summary>
    internal static bool TryParseProxy(string value, out ProxySettings proxy, out string? error)
    {
        error = null;
        var text = value.Trim();
        if (text.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            proxy = ProxySettings.None;
            return true;
        }

        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            proxy = ProxySettings.Manual(uri);
            return true;
        }

        proxy = ProxySettings.System;
        error = "--proxy değeri 'none' ya da http:// / https:// ile başlayan bir URL olmalı (kullanıcı bilgisi yazdırılmaz).";
        return false;
    }

    public ProxySettings GetProxy(ParseResult pr) =>
        pr.GetValue(Proxy) is { } v && TryParseProxy(v, out var proxy, out _) ? proxy : ProxySettings.System;

    public IReadOnlyList<KeyValuePair<string, string>> GetHeaders(ParseResult pr)
    {
        var list = new List<KeyValuePair<string, string>>();
        foreach (var h in pr.GetValue(Header) ?? [])
        {
            if (HeaderParser.TryParse(h, out var kv, out _))
            {
                list.Add(kv);
            }
        }

        return list;
    }

    public HttpVersionPreference GetHttp(ParseResult pr) => pr.GetValue(Http) switch
    {
        "1" => HttpVersionPreference.Http11,
        "3" => HttpVersionPreference.Http3,
        _ => HttpVersionPreference.Http2,
    };
}

/// <summary>download/resume için aktarım seçenekleri.</summary>
internal sealed class TransferOptions
{
    public Option<string?> Output { get; } = new("--output", "-o")
    {
        Description = "Hedef dosya yolu ya da dizin.",
    };

    public Option<int> Connections { get; } = new("--connections", "-c")
    {
        Description = "Paralel bağlantı sayısı (1..32).",
        DefaultValueFactory = _ => 8,
    };

    public Option<string?> Sha256 { get; } = new("--sha256")
    {
        Description = "Beklenen SHA-256 (hex; 'sha256:'/'sha512:' önekli de olabilir). --hash ile birlikte verilemez.",
    };

    public Option<string?> Hash { get; } = new("--hash")
    {
        Description = "Beklenen özet: 'sha256:HEX', 'sha512:HEX' ya da yalın hex (64/128 hane).",
    };

    public Option<long?> MaxSpeed { get; } = new("--max-speed")
    {
        Description = "Toplam hız sınırı, bayt/sn; ör. 500K, 10M, 1.5MB (K = 1024).",
        HelpName = "BOYUT",
        CustomParser = r =>
        {
            var text = r.Tokens.Count > 0 ? r.Tokens[0].Value : null;
            if (SizeParser.TryParse(text, out var bytes))
            {
                return bytes;
            }

            r.AddError($"--max-speed değeri geçersiz: '{text}' (örnekler: 500K, 10M, 1.5MB).");
            return null;
        },
    };

    public Option<bool> ForceResume { get; } = new("--force-resume")
    {
        Description = "Güvenilir doğrulayıcı (güçlü ETag / yeterince eski Last-Modified) olmasa da devam eder.",
    };

    public Option<bool> NoResume { get; } = new("--no-resume")
    {
        Description = "Var olan .part/journal'ı siler, baştan başlar.",
    };

    public Option<bool> Overwrite { get; } = new("--overwrite")
    {
        Description = "Hedef dosya varsa üzerine yazar (aksi halde 'ad (1).uzantı' seçilir).",
    };

    public Option<string?> Trace { get; } = new("--trace")
    {
        Description = "Teşhis kaydı: olayları (bağlantı, başlık, bölme, retry, watchdog...) JSONL olarak dosyaya yazar. "
            + "URL sorgusu, başlık değerleri ve hata metinleri yazılmaz; hedef/.part/journal ile aynı yol reddedilir. Verilmezse kapalı (maliyetsiz).",
        HelpName = "dosya",
    };

    public Option<bool> Quiet { get; } = new("--quiet")
    {
        Description = "Canlı çizim yok; yalnızca hata ve sonuç yolu yazılır.",
    };

    public TransferOptions()
    {
        Connections.Validators.Add(r =>
        {
            var v = r.GetValueOrDefault<int>();
            if (v is < 1 or > 32)
            {
                r.AddError($"--connections 1 ile 32 arasında olmalı (verilen: {v}).");
            }
        });
    }

    public void AddTo(Command command, bool isResume)
    {
        command.Options.Add(Output);
        command.Options.Add(Connections);
        command.Options.Add(Sha256);
        command.Options.Add(Hash);
        command.Options.Add(MaxSpeed);
        command.Options.Add(ForceResume);
        if (!isResume)
        {
            command.Options.Add(NoResume);
            command.Options.Add(Overwrite);
        }

        command.Options.Add(Trace);
        command.Options.Add(Quiet);
        command.Validators.Add(r =>
        {
            if (r.GetValue(Sha256) is not null && r.GetValue(Hash) is not null)
            {
                r.AddError("--sha256 ve --hash birlikte verilemez; birini seçin.");
            }
        });
    }
}

internal static class RequestFactory
{
    /// <summary>--sha256/--hash değerini motorun <c>ExpectedHash</c> biçimine çevirir; hiçbiri yoksa null. Geçersizse <see cref="BoltFetchException"/> (InvalidHash).</summary>
    public static string? ResolveExpectedHash(string? sha256, string? hash)
    {
        if (sha256 is not null && hash is not null)
        {
            throw new BoltFetchException(BoltFetchErrorCode.InvalidHash, "--sha256 ve --hash birlikte verilemez.");
        }

        if (hash is not null)
        {
            var parsed = HashVerifier.Parse(hash.Trim());
            return parsed.AlgorithmName + ":" + parsed.Hex;
        }

        if (sha256 is not null)
        {
            var value = sha256.Trim();
            var expected = HashVerifier.Parse(value, HashKind.Sha256);
            return expected.AlgorithmName + ":" + expected.Hex;
        }

        return null;
    }

    public static DownloadRequest Build(
        ParseResult pr, NetworkOptions net, TransferOptions t, Uri uri, bool isResume)
    {
        var resumeMode = isResume
            ? ResumeMode.Required
            : pr.GetValue(t.NoResume) ? ResumeMode.Never : ResumeMode.Auto;

        return new DownloadRequest
        {
            Uri = uri,
            Headers = net.GetHeaders(pr),
            Cookie = pr.GetValue(net.Cookie),
            UserAgent = pr.GetValue(net.UserAgent),
            KeepHeadersOnRedirect = pr.GetValue(net.KeepHeadersOnRedirect),
            HttpVersion = net.GetHttp(pr),
            Proxy = net.GetProxy(pr),
            Connections = pr.GetValue(t.Connections),
            OutputPath = pr.GetValue(t.Output),
            MaxBytesPerSecond = pr.GetValue(t.MaxSpeed),
            ExpectedHash = ResolveExpectedHash(pr.GetValue(t.Sha256), pr.GetValue(t.Hash)),
            ForceResume = pr.GetValue(t.ForceResume),
            ResumeMode = resumeMode,
            OverwriteExisting = !isResume && pr.GetValue(t.Overwrite),
        };
    }

    public static Argument<string> UrlArgument() => CreateUrlArgument();

    private static Argument<string> CreateUrlArgument()
    {
        var arg = new Argument<string>("url") { Description = "İndirilecek http/https adresi." };
        arg.Validators.Add(r =>
        {
            var v = r.GetValueOrDefault<string>();
            if (!TryParseUri(v, out _))
            {
                r.AddError($"Geçersiz URL '{v}'; http:// veya https:// ile başlayan mutlak adres gerekli.");
            }
        });
        return arg;
    }

    public static bool TryParseUri(string? text, out Uri uri)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out var u) && u is not null && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
        {
            uri = u;
            return true;
        }

        uri = null!;
        return false;
    }
}
