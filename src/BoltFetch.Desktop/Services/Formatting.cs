using System.Globalization;
using BoltFetch.Models;
using BoltFetch.Queue;

namespace BoltFetch.Desktop.Services;

/// <summary>Bayt, hız, kalan süre ve durum metinlerinin (Türkçe) biçimlendirilmesi.</summary>
public static class Formatting
{
    private static readonly string[] ByteUnits = ["B", "KB", "MB", "GB", "TB"];

    public static string Bytes(long? bytes)
    {
        if (bytes is null)
        {
            return "—";
        }

        double value = bytes.Value;
        var unit = 0;
        while (value >= 1024 && unit < ByteUnits.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? string.Create(CultureInfo.CurrentCulture, $"{value:0} {ByteUnits[unit]}")
            : string.Create(CultureInfo.CurrentCulture, $"{value:0.##} {ByteUnits[unit]}");
    }

    public static string Speed(double bytesPerSecond) =>
        bytesPerSecond < 1 ? "—" : Bytes((long)bytesPerSecond) + "/sn";

    public static string Eta(TimeSpan? eta)
    {
        if (eta is not { } t || t < TimeSpan.Zero)
        {
            return "—";
        }

        if (t.TotalSeconds < 1)
        {
            return "< 1 sn";
        }

        if (t.TotalMinutes < 1)
        {
            return $"{t.Seconds} sn";
        }

        if (t.TotalHours < 1)
        {
            return $"{t.Minutes} dk {t.Seconds:00} sn";
        }

        if (t.TotalDays < 1)
        {
            return $"{(int)t.TotalHours} sa {t.Minutes:00} dk";
        }

        return $"{(int)t.TotalDays} g {t.Hours} sa";
    }

    public static string Validator(ResumeValidatorKind? kind) => kind switch
    {
        ResumeValidatorKind.StrongETag => "Güçlü ETag",
        ResumeValidatorKind.LastModified => "Last-Modified (yeterince eski)",
        ResumeValidatorKind.None => "Yok (devam güvenli değil)",
        _ => "Bilinmiyor",
    };

    public static string YesNo(bool? value) => value switch { true => "evet", false => "hayır", _ => "bilinmiyor" };

    public static string State(DownloadItem item) => item.State switch
    {
        DownloadState.Queued => "Sırada",
        DownloadState.Starting => item.StatusNote ?? "Başlıyor",
        DownloadState.Downloading => item.StatusNote ?? (item.RestartedFromScratch ? "İndiriliyor (baştan)" : "İndiriliyor"),
        DownloadState.Pausing => "Duraklatılıyor",
        DownloadState.Paused => item.CredentialsRequired ? "Duraklatıldı (kimlik bilgisi gerekli)" : "Duraklatıldı",
        DownloadState.Completed => "Tamamlandı",
        DownloadState.Failed => "Hata",
        DownloadState.Cancelled => "İptal edildi",
        _ => item.State.ToString(),
    };
}
