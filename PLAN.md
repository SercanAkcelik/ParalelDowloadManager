# BoltFetch — Uygulama Planı (fazlar)

Kurallar ve mimari: **TASARIM.md** (K1–K6, G1–G4 kodları oradaki bölümlere atıftır).
İş akışı: Opus planlar/inceler → her faz `uygulayici` ajanına verilir → `git diff` incelemesi → gerekirse REVIEW.md → onay + commit.
Her fazın genel kabul şartı: `dotnet build -warnaserror` temiz, `dotnet test` yeşil, Core projesinde trim/AOT analizörü uyarısı yok.

## Durum

| Faz | Konu | Durum |
|-----|------|-------|
| 1 | SDK, çözüm iskeleti, Kestrel test sunucusu | ✅ Onaylandı |
| 2 | Probe, RedirectPolicy, FilenameSanitizer, Range doğrulama | ✅ Onaylandı |
| 3 | Storage: RandomAccessFileWriter, boş alan/FAT32/sparse | ✅ Onaylandı |
| 4 | Work-stealing motoru: SegmentManager, SegmentWorker, TokenBucket, watchdog | ✅ Onaylandı |
| 5 | ResumeJournal, If-Range, SHA-256, Ctrl+C | ✅ Onaylandı |
| 6 | CLI (System.CommandLine + Spectre), benchmark, Native AOT publish | ✅ Onaylandı |

Durum değerleri: ⏳ Bekliyor · 🔨 Uygulamada · 🔍 İncelemede · ✅ Onaylandı (commit hash ile)

---

## Faz 1 — Ortam + iskelet + test sunucusu
**Yapılacaklar**
- `.NET 10 SDK` kurulumu (`winget install Microsoft.DotNet.SDK.10`), `global.json` ile `10.0.x` sabitleme.
- `git init`, `.gitignore` (dotnet), `LICENSE` (MIT), kısa `README.md`.
- `BoltFetch.sln` + `src/BoltFetch.Core` (classlib, `IsAotCompatible=true`, `Nullable=enable`, `TreatWarningsAsErrors=true`), `src/BoltFetch.Cli` (console, `PublishAot=true`, `app.manifest` longPathAware), `tests/BoltFetch.Tests` (xUnit, `Microsoft.AspNetCore.App` framework reference).
- `Directory.Build.props` ile ortak ayarlar; `Directory.Packages.props` ile merkezi paket sürümleri.
- `MockDownloadServer`: Kestrel, rastgele port (`127.0.0.1:0`), deterministik içerik (seed'li byte üretimi, böylece SHA-256 bilinir). Senaryolar config ile seçilebilir:
  - normal Range destekli (206, strong ETag, Last-Modified)
  - Range'i yok sayıp 200 dönen
  - indirme ortasında toplam boyutu değişen
  - X istekten sonra 403/410 veren "süreli URL" + redirect zinciri (301/302/303/307, cross-host için ikinci port)
  - yavaş / ortada soketi koparan
  - Content-Encoding: gzip dönen
**Kabul**
- `dotnet build` ve `dotnet test` geçer; sunucu her senaryo için en az bir smoke test ile ayağa kalkıp doğru yanıt verir.
- Testler birbirinden bağımsız (her test kendi sunucu örneği/portu).

## Faz 2 — Probe, yönlendirme, dosya adı, aralık doğrulama
**Yapılacaklar**
- `ConnectionFactory` (SocketsHttpHandler, `AllowAutoRedirect=false`, H1/H2/H3 seçimi, `QuicConnection.IsSupported` kontrolü).
- `HttpProbe`: HEAD, başarısızsa `Range: bytes=0-0` GET; TotalBytes, Accept-Ranges, ETag (güçlü/zayıf), Last-Modified, Date, Content-Disposition, nihai URL.
- `RedirectPolicy` (G1): manuel takip, maks. redirect sayısı, 303→GET, cross-host/port/downgrade'de özel başlıkların tamamı düşer, `KeepHeadersOnRedirect` opt-in.
- `FilenameSanitizer`: RFC 5987 `filename*` önceliği, path traversal (`..`, mutlak yol, `/` `\`), Windows reserved isimler (CON, NUL, COM1…), geçersiz karakterler, sondaki nokta/boşluk, `\\?\` uzun yol yardımcısı.
- Range yanıt doğrulayıcı (K4) — saf fonksiyon olarak, Faz 4'te worker kullanacak.
- `Models/` (DownloadRequest, DownloadMetadata + `JsonSerializerContext`, DownloadResult).
**Kabul**
- `SecurityTests`: cross-host/port/https→http'de Authorization/Cookie/X-Api-Key düşer; aynı host'ta kalır; opt-in ile kalır; 303 sonrası metod GET; filename* ve traversal vakaları.
- `RangeValidationTests`: 200-ignore reddi, gzip reddi, Content-Range uyumsuz başlangıç/bitiş reddi, total mismatch → "dosya değişti" hatası.

## Faz 3 — Storage
**Yapılacaklar**
- `RandomAccessFileWriter`: `SafeFileHandle` + `RandomAccess.WriteAsync`, `ArrayPool<byte>` tamponlar, `FileShare.None`.
- Ön kontroller (K5): boş alan, `DriveFormat` tespiti, FAT32 > 4 GiB reddi, NTFS'te `FSCTL_SET_SPARSE` (`LibraryImport` ile, AOT uyumlu), FAT32/exFAT'ta atla.
- Disk bilgisi bir arayüz arkasında (`IDriveInfoProvider`) → testte FAT32/az alan simüle edilebilsin.
- Disk-full `IOException` yolu: temiz durum + yazılan son ofseti raporlama.
**Kabul**
- `StorageAndHashTests` (storage kısmı): boş alan yetersiz → net hata; FAT32 + 5 GiB → net hata; exFAT'ta sparse çağrılmıyor; ofsetli yazım sonrası içerik doğru; simüle disk-full'de raporlanan ofset ≤ gerçekten yazılan.

## Faz 4 — Work-stealing motoru
**Yapılacaklar**
- `SegmentManager` (K1, K2, K3): lock altında bölme, `ReceivedOffset`/`PersistedOffset`, bölme eşiği (1 MB + RTT maliyeti).
- `SegmentWorker`: K4 doğrulaması, her döngüde güncel `End` okuma ve kesme, 403/410 → re-probe (G2), watchdog (K6).
- `SharedTokenBucket` (tek kova, tüm worker'lar).
- `SpeedTracker` / `DownloadProgress`.
- `DownloadEngine` (resume hariç): probe → ön kontroller → segmentler → bitince boyut kontrolü.
**Kabul**
- `WorkStealingTests`: bölmeler hiç çakışmıyor ve boşluk bırakmıyor (property tarzı, çok sayıda rastgele senaryo); yavaş worker'ın kuyruğu çalınıyor; kalan < eşik ise bölme yok; max-speed açıkken medyan kuralı devre dışı ama sıfır-ilerleme watchdog'u çalışıyor; indirilen dosyanın SHA-256'sı sunucu içeriğiyle aynı.
- 403/410 senaryosunda indirme tamamlanıyor; total değişen senaryoda bozuk dosya üretilmeden duruyor.

## Faz 5 — Resume, If-Range, hash, Ctrl+C
**Yapılacaklar**
- `ResumeJournal`: `.idm.meta` (Source Generator JSON), yalnız `PersistedOffset`, write-before-journal, atomik yazım (temp + `File.Move` overwrite), `FileShare.None` ile eşzamanlı başlatma kilidi.
- If-Range (G3): güçlü ETag; zayıf ETag asla; Last-Modified 60 sn kuralı; aksi halde `--force-resume` gerekir.
- `HashVerifier` (SHA-256, opsiyonel SHA-512); bitince `.part` → nihai ad atomik taşıma.
- Ctrl+C: `CancellationToken` ile tamponları diske yaz, journal'ı güncelle, temiz çıkış.
**Kabul**
- `ResumeAndJournalTests`: ortada iptal → resume → doğru hash; journal'daki ofset hiçbir zaman diske yazılandan büyük değil; ikinci süreç aynı dosyada açılamıyor; zayıf ETag ve <60 sn Last-Modified'da otomatik resume reddi.
- `StorageAndHashTests` (hash kısmı): yanlış `--sha256` → hata ve dosya nihai ada taşınmıyor.

## Faz 6 — CLI, benchmark, AOT
**Yapılacaklar**
- `System.CommandLine` 2.0: `download`, `resume`, `probe`, `benchmark`; seçenekler: `--header/-H`, `--cookie/-b`, `--sha256`, `--http 1|2|3`, `--max-speed`, `--connections`, `--keep-headers-on-redirect`, `--force-resume`, `--output/-o`.
- `ConsoleProgressRenderer` (Spectre.Console canlı progress + özet tablo); stdout yönlendirilmişse sade çıktı.
- `BenchmarkCommand` (TASARIM.md §4).
- `dotnet publish -c Release -r win-x64` Native AOT.
**Kabul**
- AOT publish uyarısız; yayınlanan exe ile gerçek bir dosyanın indirilmesi ve `probe` çıktısı doğru.
- `benchmark` aria2c/curl yoksa anlaşılır mesaj veriyor; varsa tablo üretiyor.
- README'de kullanım örnekleri.

---

## Açık konular / notlar
- Spectre.Console'un trim/AOT uyarıları Faz 6'da kontrol edilecek; sorun çıkarsa yalnız CLI projesinde bastırma veya sade renderer'a düşüş.
- Yayımlamadan önce "BoltFetch" adının GitHub/NuGet uygunluğu kontrol edilecek.
- (Faz 1 notu) MockDownloadServer If-Range desteklemiyor; Faz 5'te eklenecek. `ExpectedSha256` yalnız başlangıç boyutuna aittir. Çözüm dosyası `BoltFetch.sln` (klasik format).
- (Faz 2 notu) HEAD isteği 303'te HEAD kalır, diğerleri GET. `KeepHeadersOnRedirect` downgrade dahil her durumda korur. Kısa/uzun 206 aralığı `RangeMismatch`. Gerçek H2/H3 yolu yalnız kodla doğrulandı (mock sunucu HTTP/1.1).
- (Faz 4 notu) 1 revize turu (REVIEW.md 9 madde, git geçmişinde). Faz 5 genişletme noktası `IDownloadStateSink`; `SegmentManager.FromSnapshot` hazır ama motora bağlı değil. Worker istekleri henüz If-Range taşımıyor. İlk probe'un zaman aşımı yok (yalnız re-probe'un var).
- (Faz 5 notu) Meta geçersizleştirme = silme. Bozuk meta: Auto baştan başlar, Required `CorruptJournal`. Hash uyuşmazlığında .part+meta silinir. If-Range gönderilmişken 200 → yalnız resume'da veya oturumda 206 görüldüyse `RemoteFileChanged`, aksi halde `RangeNotHonored`. Journal yalnız Range modunda. CLI'da Ctrl+C bağlaması ve resume bayrakları Faz 6'da.
- (Faz 6 notu) System.CommandLine 2.0.15 + Spectre.Console 0.57.2; AOT exe ~9,2 MB, uyarısız, bastırma yok. Git Bash'ten publish için `C:\Program Files (x86)\Microsoft Visual Studio\Installer` PATH'te olmalı (vswhere). Doğrulanamayan: canlı progress görünümü, gerçek aria2c, H2/H3 indirme, elle Ctrl+C.

## Son uçtan uca kontrol (2026-12-04) — ✅
Temiz klondan: build uyarısız, 253/253 test, AOT publish uyarısız (9,2 MB). AOT exe ile gerçek internette (proof.ovh.net 10 MB): `download --sha256` → 0; `--max-speed 1M` ile başlatıp süreç zorla öldürüldü → `.part` + `.idm.meta` kaldı → `resume` → "Resume edildi: evet", hash doğrulandı; yanlış hash → çıkış 6, dosyalar silindi. İki dosya curl referansıyla bayt bayt aynı.

## Gerçek sunucu denemeleri (2026-12-04)
- Bulunan 2 hata, düzeltildi (`2a696b1`): UA gönderilmiyordu (Hetzner nginx bağlantıyı kesiyordu) → varsayılan `BoltFetch/{sürüm}` + `--user-agent`; 429'da indirme tümden düşüyordu → Retry-After + uyarlamalı bağlantı sınırı + `RateLimited` hatası (journal korunur).
- GitHub (106 MB, yönlendirmeli, 8 bağlantı): 12,3 sn, curl ile bayt bayt aynı. Hetzner (100 MB, IP başına istek sınırı): 429'lara rağmen %82'ye kadar, sonra `resume -c 1` ile tamamlandı, sıfır blok yok.

## Kaldığı yer / sıradaki iş (2026-12-04)
- Motor + CLI tamam: Faz 1-6, iki inceleme turu (Faz 4; Faz 5 + 429/UA), HTTP/2 testleri, 304 test yeşil. GitHub: https://github.com/SercanAkcelik/dowloand (main).
- Gerçek sunucu bulguları: GitHub ✅; Hetzner 429 → uyarlamalı sınır + resume ile ✅; OVH ~37 MiB sonra IP'yi tamamen kesiyor (curl dahil) — istemci sorunu değil.
- Küçük açıklar: (1) herkes stall olduğunda hata mesajı "sunucu yanıt vermeyi kesti, sonra `resume`" gibi daha açık olsun; (2) aria2c ile benchmark yapılmadı; (3) bozuk journal'lı adaylar `ad (1)`'e geçildiği için diskte artık dosya kalabilir.
- **Sıradaki:** masaüstü arayüzü. Teknoloji kararı bekliyor (öneri: WPF, yalnız Windows, BoltFetch.Core'u kullanır). Motorda arayüz için gerekenler: çoklu indirme kuyruğu, açık duraklat/devam API'si, çalışırken bağlantı sayısı değiştirme, proxy ayarının doğrulanması. Önce PLAN'a "Arayüz Fazları" eklenecek.
