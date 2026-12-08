# Faz 21d — Bölüm 1

- `YtDlpLocator` çalıştırılabilir dosyayı sırasıyla yapılandırılan yolda, BoltFetch araç dizininde ve `PATH` üzerinde arıyor. `GetVersionAsync` sürümü okuyor. `IsStale`, geçerli bir sürüm tarihi bugünden 60 günden fazla eskiyse işaret veriyor.
- `YtDlpInstaller`, kurulum ve güncellemede ağ erişiminden önce kullanıcı onayı alıyor. Onaydan sonra SHA-256 özeti doğrulanan dosya aynı dizindeki geçici konumdan atomik olarak taşınıyor. Özet uyuşmazlığında mevcut kurulum korunuyor.
- `YtDlpClient` en fazla 32 MiB JSON işliyor ve canlı yayın bilgisini reddediyor. Kalite seçenekleri yt-dlp’nin format sıralamasını kullanıyor ve ayrı ses ile görüntü birleştirme gerektiğinde ffmpeg gereksinimini gösteriyor. İndirme ilerlemeyi ve son dosya yolunu stdout üzerinden alıyor. İptal süreç ağacını sonlandırıyor. Aynı komut mevcut `.part` dosyalarıyla devam ediyor. Hata iletileri ham stderr veya URL içermiyor. Tarayıcı çerezleri okunmuyor.
- `boltfetch ytdlp` komutu `--list`, `-f`, `-o`, `--ytdlp` ve `--ffmpeg` seçeneklerini destekliyor. `-o` uzantısız yol alıyor ve varsayılan ad `video`.

## Doğrulama

- Core ve CLI derlemesi ile Windows x64 Native AOT yayını `--no-restore -warnaserror` ile tamamlandı. Native CLI’da yardım, geçersiz URL ve eksik araç iletisi kontrol edildi.
- 21d ve 21c testleri birlikte çalıştırıldı ve 55 test geçti. 21d senaryoları sahte süreç çalıştırıcı ve yerel HTTP kaynağı kullandı.
- 21b de dahil edildiğinde 96 test geçti, 1 test başarısız oldu. `Rejects_unsupported_or_incorrect_responses` testinin `audio` vakası `SeparateAudioRequiresMuxer` beklerken paralel HLS kodu birleştirme aşamasına ulaştı ve `ffmpeg başlatılamadı` döndürdü.
- Gerçek yt-dlp çalıştırılmadı, internetten dosya indirilmedi ve YouTube’a istek gönderilmedi. Gerçek yt-dlp ile süreç davranışı bu çalışmada doğrulanmadı.
