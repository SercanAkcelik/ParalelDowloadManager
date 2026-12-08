# Faz 21c — Bölüm 1

`DashManifestParser` statik ve tek `Period` içeren MPD dosyalarında video ve ses temsillerini çözüyor. Katmanlı `BaseURL`, miras alınan `SegmentTemplate` ve `SegmentList`, açık uçlu `SegmentTimeline` tekrarları ve tek dosyalı `SegmentBase` destekleniyor. `SegmentBase` için dosyanın tamamı alınıyor. Ayrıştırıcı DTD’yi engelliyor ve MPD’yi 8 MiB, açılmış segment listesini toplam 100.000 giriş ile sınırlıyor. Canlı yayın, birden çok `Period` ve `ContentProtection` ayrı DASH hata kodları döndürüyor.

`DashDownloader` görüntüyü yükseklik ve eşit yükseklikte bant genişliğine, sesi bant genişliğine göre seçiyor. Segment aktarımı mevcut `HlsHttpSession` üzerinden paralellik, yeniden deneme, `Retry-After`, hız sınırı ve aynı köken kurallarını kullanıyor. MPD isteği `ConnectionFactory` ve `RedirectPolicy` kullanıyor. Göreli segment adresleri yönlendirme sonrasındaki MPD adresine göre çözülüyor.

İzler kendi init segmentleriyle başlayarak sıralı biçimde birleştiriliyor. Tek iz doğrudan hedefe taşınıyor. İki iz varsa ffmpeg ilk segment isteğinden önce aranıyor. Birleştirme sırasında `ProcessRunner` argümanları `ArgumentList` ile iletiyor ve iptalde süreç ağacını sonlandırıyor. Başarılı birleştirmede `.part.mp4` atomik olarak hedefe taşınıyor. Birleştirme hatası `DashErrorCode.MediaMuxFailed` olarak bildiriliyor ve hata metni ffmpeg stderr çıktısının son 20 satırını, URL’ler ve giriş/çıkış yolları maskelenmiş biçimde içeriyor.

Devam kaydı `.dash.json` dosyasına atomik olarak yazılıyor. Kayıt, isteğe bağlı `OwnerId`, SHA-256 özeti ve her izin tamamlanan segment indeksleriyle dosya boyutlarını içeriyor. İptalden sonra dosya boyutu doğrulanan segmentler tekrar istenmiyor. Kayıt başka bir sahibe veya farklı bir MPD/iz özetine aitse `ResumeConflict` dönüyor. İndirme yeni bir hedef yolu ile başlatılabiliyor.

`FfmpegInstaller` kullanıcı onayından sonra BtbN sürüm varlıklarını alacak şekilde yazıldı. ZIP’in SHA-256 özeti doğrulanıyor, arşivdeki tehlikeli dosya yolları reddediliyor ve yalnız `bin/ffmpeg.exe` kuruluyor. Testler yerel Kestrel ve sentetik arşiv kullanıyor. `boltfetch dash` komutu temsilleri listeliyor ve seçilen izleri indiriyor. DASH çıkış kodlarının CLI karşılıkları `ExitCodes.cs` dosyasına eklenen satırlarda tanımlı.

## Doğrulama

- Core ve CLI, `--no-restore -warnaserror` ile derlendi. Windows x64 Native AOT yayını aynı ayarlarla tamamlandı. İlk AOT denemesinde `vswhere.exe` bulunamadı. Visual Studio Installer dizini işlem `PATH`’ine eklenince yayın başarılı oldu.
- `Phase21cTests` ve `Phase21bTests` birlikte çalıştırıldı. 24 DASH ve 42 HLS testi geçti. Paylaşılan test çıktılarındaki dosya kilidi nedeniyle ayrı derleme çıktı dizinleri kullanıldı.
- Native CLI, yerel HTTP sunucusunda `dash --list` komutunu ve tek görüntü izini indirme akışını tamamladı. Son dosyanın baytları init ve iki segmentin beklenen birleşimiyle eşleşti. Geçici dosyalar temizlendi.
- İki izli birleştirme sahte süreç çalıştırıcıyla doğrulandı. Gerçek ffmpeg, GitHub indirmesi ve oynatıcı doğrulaması çalıştırılmadı.
