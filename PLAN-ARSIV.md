# BoltFetch — Plan arşivi (onaylanmış fazların ayrıntıları)

PLAN.md'den taşındı (2026-12-05). Güncel durum için PLAN.md.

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

## Faz 7 — Motor: arayüz için denetim noktaları
**Yapılacaklar**
- `DownloadControl` (canlı denetim nesnesi; `DownloadAsync`'e isteğe bağlı parametre):
  - `SetConnections(n)`: handler `MaxConnectionsPerServer` ve `ConcurrencyGate.Max` oluşturulurken **tavan** (ör. 32 veya ayar) ile kurulur, başlangıç `Limit` = istenen değer. Bugün `TryIncrease` `Max`'a (= başlangıç değeri) takılıyor → tavan ile kullanıcı sınırı ayrılmalı. 429 denetleyicisinin geri artırması **kullanıcı değerini aşamaz**. Düşürme sürmekte olan istekleri kesmez; yeni yuva/steal sınırı aşamaz.
  - `SetMaxSpeed(bps | null)`: `SharedTokenBucket` oranı değiştirilebilir olmalı; sınırsız başlayan indirme sonradan sınırlanabilmeli (bugün `Create` sınırsızda null dönüyor → kova her zaman var, "sınırsız" bir durumu olsun).
- Dış kova: `DownloadEngineOptions`'a paylaşılan `SharedTokenBucket` verilebilsin → Faz 8'de **küresel hız sınırı** tüm indirmelerde tek kova. İndirme başı sınır + küresel sınır birlikte uygulanır (iki kova sırayla).
- Erken hedef yolu: `AcquireTarget`'ın kilit altında seçtiği `finalPath` indirme bitmeden bildirilir (`IProgress`'ten ayrı geri çağrı: `TargetSelected(finalPath, probeInfo)`). Probe bilgisi (ad, boyut, `SupportsRanges`, doğrulayıcı türü → **resume edilebilir mi**) de bu noktada verilir.
- Ayrı ön izleme: `DownloadEngine.ProbeAsync(request)` (CLI `probe` ile aynı yol) → ad, boyut, resume edilebilirlik; URL ekleme penceresi bunu kullanır.
- Proxy: `DownloadRequest.Proxy` = `System` (varsayılan, bugünkü davranış) | `None` | `Manual(uri, kimlik bilgisi?)`; `ConnectionFactory`'de uygulanır. Proxy kimlik bilgileri **asla** journal'a, loga veya hata mesajına yazılmaz. CLI'ya `--proxy URL|none`.
- Açıklar (Kaldığı yer, madde 1 ve 3): tüm worker'lar stall olduğunda açık hata (`AllStalled`: "sunucu yanıt vermeyi kesti; daha sonra devam edin"); bozuk journal'lı aday atlanıp `ad (1)`'e geçildiğinde diskte kalan artık dosyalar silinmez ama `DownloadResult.Warnings`'e yazılır — davranış testle sabitlenir.
**Kabul**
- İndirme sürerken bağlantı 2→8→3 değiştirilir: aktif bağlantı yeni sınırı aşmaz, 8'e çıkış paralelliği gerçekten artırır (mock sunucu eşzamanlı istek sayacı), SHA-256 doğru.
- Sınırsız başlayan indirmede `SetMaxSpeed(1 MB/s)` sonrası hız sınıra uyar (`FakeTimeProvider` veya toleranslı gerçek zaman); `null` ile tekrar serbest.
- İki eşzamanlı indirme tek dış kovayı paylaşınca toplam hız sınırı aşılmaz.
- 429 sonrası geri artırma kullanıcının `SetConnections` değerini aşmaz.
- `TargetSelected` ilk bayt yazılmadan önce gelir ve `DownloadResult.FilePath` ile aynıdır. **Duraklat→devam testi:** iptal edilen indirme, bildirilen `finalPath` `OutputPath` olarak verilip yeniden başlatılınca aynı `.part`'tan devam eder (`ad (1)`'e kaymaz), hash doğru.
- Range desteklemeyen veya doğrulayıcısı zayıf sunucuda `TargetSelected`/`ProbeAsync` "resume edilemez" der.
- Proxy: `None` modunda sistem proxy'si kullanılmıyor; `Manual` modunda istekler proxy'ye gidiyor (yerel basit HTTP/CONNECT proxy test sunucusu); kimlik bilgisi journal dosyasında geçmiyor.
- Hepsi stall → `AllStalled` kodu ve mesajı; journal korunur, `resume` ile tamamlanır.
- Mevcut 304 test yeşil, Core'da AOT/trim uyarısı yok.

## Faz 8 — Core kuyruk yöneticisi
**Yapılacaklar**
- `BoltFetch.Core/Queue/`: `DownloadManager`, `DownloadItem` (Id, Url, hedef klasör, seçilen `FinalPath`, boyut, durum, son hata kodu, eklenme/bitiş zamanı, indirme başı bağlantı/hız, beklenen hash, `CanResume`).
- Durum makinesi: `Queued → Starting → Downloading → (Pausing → Paused) | Completed | Failed | Cancelled`; `Paused/Failed → Queued` (devam/yeniden dene). **`Pausing`, `DownloadAsync` gerçekten dönene kadar sürer** (`.part.lock` bırakılmadan yeniden başlatılmaz).
- Zamanlayıcı: en çok N eşzamanlı indirme (ayar), FIFO + elle sıra değiştirme. **Host başına bağlantı bütçesi**: her indirme kendi handler'ını kurduğu için aynı host'a giden bağlantılar toplanır (3 × 8). Toplam bir sınırı aşmaz (varsayılan 8; Hetzner tipi IP sınırları); aşacaksa yeni indirme daha az bağlantıyla başlar veya bekler.
- Küresel hız sınırı: tek dış kova (Faz 7), çalışırken değiştirilebilir.
- Olaylar: `ItemChanged`, `ItemProgress` — iş parçacığından bağımsız; UI kendi Dispatcher'ına ve kısma hızına taşır.
- Kalıcılık: `%LOCALAPPDATA%\BoltFetch\queue.json` (Source Generator JSON, temp + `File.Move` atomik yazım, format sürümü). Açılışta `Downloading/Starting/Pausing` → `Paused`. Devam her zaman kayıtlı `FinalPath` ile.
- Hassas veri: başlık/cookie değerleri kuyruk dosyasına **düz metin yazılmaz** — DPAPI (`ProtectedData`, CurrentUser); çözülemezse öğe "kimlik bilgisi yeniden gerekli" durumuna düşer. Proxy kimlik bilgileri aynı kural. (Journal zaten başlık/cookie tutmuyor.)
- Silme: "listeden kaldır" (dosyaya dokunma) ve "dosyayla birlikte sil" (`.part` + `.idm.meta` + tamamlanmışsa dosya). `CanResume=false` öğede duraklatma isteği çağırana "ilerleme kaybolacak" bilgisi döner; sessizce baştan başlamaz.
**Kabul**
- Eşzamanlı sınır 2 ile 5 öğe: aynı anda en çok 2 indirme; biri bitince sıradaki başlar; hepsinin hash'i doğru.
- Hızlı duraklat/devam (ör. 20 tur, rastgele aralıklar): `DownloadInProgress` hatası yok, `ad (1)` dosyası oluşmuyor, sonuç hash doğru.
- Süreç "ölümü" simülasyonu: yönetici atılır, `queue.json`'dan yeni yönetici kurulur → öğeler `Paused`; devam edilince aynı `FinalPath` ile tamamlanır.
- Resume edilemeyen sunucuda duraklatma → çağıran uyarıyı alır; devam baştan başlar ve bu öğede görünür.
- `queue.json` içinde cookie/Authorization düz metni yok (test dosyayı tarar).
- Aynı host'a 3 indirme: toplam eşzamanlı bağlantı host bütçesini aşmıyor (mock sunucu sayacı).
- Bozuk/eski sürüm `queue.json` → yedeklenip boş kuyrukla açılır, çökme yok.

## Faz 9 — WPF iskeleti
**Yapılacaklar**
- `src/BoltFetch.Desktop` (`net10.0-windows`, `UseWPF`, `app.manifest`: longPathAware + PerMonitorV2 DPI), çözüme eklenir; `CommunityToolkit.Mvvm` `Directory.Packages.props`'a.
- Ana pencere: araç çubuğu (Ekle, Başlat, Duraklat, Hepsini başlat/duraklat, Kaldır, Ayarlar), indirme listesi (ad, boyut, ilerleme çubuğu, hız, kalan süre, durum, bağlantı), durum çubuğu (toplam hız, aktif/kuyrukta sayısı).
- "URL ekle" penceresi: URL (+ çok satırlı toplu ekleme), hedef klasör, ad (probe'dan, düzenlenebilir), `ProbeAsync` ön izlemesi (boyut, resume edilebilir mi — değilse görünür uyarı), "hemen başlat / kuyruğa ekle".
- İlerleme güncellemesi en çok ~4/sn, Dispatcher üzerinden toplu; liste sanallaştırması açık.
- Tamamlanan öğe: "Dosyayı aç", "Klasörde göster" (`explorer /select,`). Tamamlanmış dosyayı silmede onay penceresi.
- Kapanış: indirme sürüyorsa sor (duraklat ve çık / vazgeç); çıkışta tüm indirmeler temiz duraklatılır (`Pausing` bitene kadar beklenir), `queue.json` yazılır.
**Kabul**
- `dotnet build -warnaserror` temiz (Desktop dahil); mevcut testler yeşil.
- Elle kontrol listesi (Opus ekran görüntüsüyle doğrular): URL ekle → ön izleme doğru → indirme ilerliyor → duraklat/devam → uygulamayı kapat/aç → öğe Paused, devam edince tamamlanıyor → "Klasörde göster" doğru dosyayı seçiyor. %150/%175 ölçekte bozuk yerleşim yok.
- 20 eşzamanlı satırda arayüz takılmıyor (ilerleme akarken pencere sürüklenebiliyor).

## Faz 10 — Ayrıntı paneli, ayarlar, hata eşleme
**Yapılacaklar**
- Ayrıntı paneli (seçili öğe): segment haritası (segment başına ilerleme şeridi), canlı bağlantı kaydırıcısı (`SetConnections`), indirme başı hız sınırı (`SetMaxSpeed`), kaynak/nihai URL, doğrulayıcı, deneme/stall/429 sayaçları, beklenen hash alanı ve sonuç.
- Ayarlar penceresi → `%LOCALAPPDATA%\BoltFetch\settings.json`: varsayılan klasör, varsayılan bağlantı, eşzamanlı indirme, host bütçesi, küresel hız sınırı (+ hızlı aç/kapa), proxy (Sistem/Yok/Elle + kimlik bilgisi DPAPI), HTTP sürümü (H3 yoksa seçenek pasif), User-Agent, tamamlanınca hash hesapla.
- `BoltFetchErrorCode` → kullanıcı dostu Türkçe mesaj + önerilen eylem (ör. `RateLimited` → "Daha az bağlantıyla devam et"; `RemoteFileChanged` → "Baştan indir"). Eşleme Core'da saf bir tablo.
**Kabul**
- Tüm `BoltFetchErrorCode` değerlerinin mesajı var (Core testi, enum üzerinde döner).
- Kaydırıcıyla bağlantı değişince paneldeki aktif bağlantı sayısı izliyor; hız sınırı açılınca toplam hız düşüyor (elle + ekran görüntüsü).
- Ayarlar yeniden açılışta korunuyor; `settings.json`'da proxy parolası düz metin değil.

## Faz 11 — Windows entegrasyonu (11a + 11b)
Kullanım limiti nedeniyle ikiye bölündü (2026-12-04).

### Faz 11a — Tek örnek + `--add` ✅
**Yapılacaklar**
- **Core `BoltFetch.Core/Ipc/`** (saf, test edilebilir; JSON kullanılırsa source-gen context — Core AOT kuralı):
  - `CommandLineRequest.Parse(string[] args)`: argümansız → `Show`; `--add URL [--start]` → `Add(url, start)`; başka her şey → hata (bilinmeyen bayrak, eksik/çift URL).
  - URL doğrulama (tek yer, hem argümanda hem pipe'ta): mutlak URI, şema yalnız `http`/`https`, userinfo yok (Faz 8 kuralı), uzunluk ≤ 4096.
  - Mesaj: `{ v: 1, kind: "show" | "add", url?, start }` — **yalnız** url ve start (klasör/ad yok; bu pipe Faz 13 tarayıcı girişi olacak). Çerçeve: 4 bayt little-endian uzunluk + UTF-8 gövde, sert sınır 8 KiB; okuma `Stream` üzerinden (MemoryStream ile test edilebilir). Yanıt: 1 bayt (0 = kabul, 1 = red).
  - `SingleInstancePipeServer` / `Client` (`[SupportedOSPlatform("windows")]`): pipe adı kullanıcı SID'i + oturum kimliği içerir (`BoltFetch.Desktop.{SID}.{SessionId}`). Sunucu `NamedPipeServerStreamAcl.Create` + `PipeSecurity`: allow yalnız geçerli kullanıcı SID'i, `NETWORK` deny; `PipeOptions.FirstPipeInstance` (çömelme koruması); bağlantılar sırayla işlenir, bağlantı başı okuma zaman aşımı (~2 sn) — sessiz istemci sonraki `--add`'leri kilitlemez; geçersiz/büyük mesaj → red yanıtı, sunucu dinlemeye devam eder. İstemci `PipeOptions.CurrentUserOnly` (sunucu sahibi aynı kullanıcı mı doğrular). Sunucu tarafında `CurrentUserOnly` ile özel `PipeSecurity` birleşimi davranışı denenerek seçilir, varsayım yapılmaz.
- **Desktop `App.OnStartup`**: tek örnek denetimi **her şeyden önce** (`SettingsStore`/`DownloadManager` kurulmadan — ikinci örnek `queue.json`'a asla dokunmaz). Argüman ayrıştırma hatası → kısa MessageBox + `Shutdown(2)`. `Mutex` adı `Local\BoltFetch.Desktop.{SID}`, süreç ömrü boyunca statik alanda tutulur. Mutex alınamazsa: istemci `AllowSetForegroundWindow(GetNamedPipeServerProcessId)` çağırıp mesajı gönderir, `Shutdown(0)` (red → `Shutdown(3)`). Pipe henüz/artık dinlemiyorsa (ilk örnek açılıyor/kapanıyor) ~3 sn yeniden dener, sonra hata gösterip çıkar; **asla devralmaz**.
- İlk örnek: mesaj UI iş parçacığına taşınır; pencere küçültülmüşse geri getirilir, öne alınır. `add` + `start=false` → Ekle penceresi URL dolu açılır; `start=true` → varsayılan ayarlarla doğrudan Core ekleme yolundan (tekrar denetimi, mevcut doğrulama) kuyruğa eklenip başlatılır. Bir diyalog açıksa istekler sıraya alınır, sırayla gösterilir. İlk örneğin kendisi `--add` ile açıldıysa da aynı yol işler. Kapanışta (`DisposeAsync`) sunucu durdurulur.
**Kabul**
- İkinci örnek `--add URL` ile çağrılınca URL ilk pencerede (Ekle penceresinde) görünüyor, ikinci süreç 0 ile çıkıyor; `--start` ile öğe doğrudan kuyrukta. `--add ftp://…` ve bozuk URL → sıfır olmayan çıkış, ilk pencerede bir şey yok (gerçek iki süreçle, Opus elle/ekranla).
- Core birim testleri: argüman ayrıştırma; geçersiz JSON, kesik uzunluk öneki, 8 KiB üstü mesaj, bilinmeyen `v`/`kind`, http/https dışı şema, userinfo'lu URL reddediliyor. Windows'a özel pipe testleri: gidiş-dönüş; büyük mesaj/sessiz istemci sonrası sunucu geçerli mesajı hâlâ kabul ediyor; canlı sunucunun DACL'i okunuyor → allow girdisi yalnız geçerli kullanıcı SID'i (Everyone/Users/Network allow yok).
- `dotnet build -warnaserror` temiz, mevcut 438 test + yeniler yeşil, Core'da AOT/trim uyarısı yok.

### Faz 11b — Tepsi, bildirim, pano, sürükle-bırak, Windows ile başlat ✅
**Tepsi kararı (2026-12-04, Opus):** ne WinForms `NotifyIcon` ne NuGet kütüphanesi. Doğrudan `Shell_NotifyIcon` (`LibraryImport`, mevcut `Win32.cs` deseni) + gizli mesaj penceresi (`HwndSource`) + WPF `ContextMenu`; bildirim = `NIF_INFO` balonu (Windows 10/11'de bildirim olarak görünür). Ölçüm (Release, win-x64, self-contained tek dosya, trim yok): bugün 132,1 MB; `UseWindowsForms=true` ile 165,4 MB (+33 MB) ve `Application`/`Brush`/`Pen` belirsizlikleri için `<Using Remove>` gerekir. Kütüphane (ör. H.NotifyIcon) bağımlılık zinciri ve uyarı riski getirir; tepsi kodu ~250 satır, bağımlılıksız, paket boyutuna etkisi yok.
**Yapılacaklar**
- Sistem tepsisi simgesi (WinForms `NotifyIcon` mı küçük bir kütüphane mi — Opus faz başında seçer): küçült → tepsi, menü (Göster, Hepsini duraklat, Çıkış), tamamlanma/hata bildirimi.
- Pano izleme (varsayılan kapalı): http/https URL kopyalanınca "eklensin mi?" bildirimi.
- Sürükle-bırak: URL metni / `.url` kısayolu bırakılınca ekle penceresi açılır.
- "Windows ile başlat" (varsayılan kapalı, HKCU Run).
**Kabul**
- Pano izleme kapalıyken hiç bildirim yok; açıkken yalnız URL'de.
- Tepside iken indirme tamamlanınca bildirim; "Çıkış" temiz duraklatıp kaydediyor.

## Faz 12 — Paketleme ve uçtan uca kontrol

### Faz 12a — Paketleme ✅ (`2a25d83`)
- Desktop için publish profili (`Properties/PublishProfiles/win-x64.pubxml`): Release, win-x64, self-contained, `PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`, trim yok, ReadyToRun isteğe bağlı (boyut/süre ölçülüp notlanır).
- Sürüm bilgisi: `Directory.Build.props`'ta tek `Version` (ör. `1.0.0`); exe dosya özelliklerinde Ürün/Şirket/Telif/Sürüm görünür. Uygulama simgesi (`.ico`, 16/32/48/256) hem exe'ye (`ApplicationIcon`) hem pencere/tepsiye bağlanır (tepsi şu an hangi simgeyi kullanıyorsa onunla tutarlı).
- `build/publish.ps1`: temiz `publish/` altına CLI (Native AOT) + Desktop (single-file) yayınlar, çıktı boyutlarını ve SHA-256'yı yazar. `-warnaserror` ile.
- (12a notu) Desktop çıktısı artık `BoltFetch.exe` (`AssemblyName`). R2R kapalı, `EnableCompressionInSingleFile` açık: 62 MB (düz 134 MB, R2R 151 MB; R2R sıcak açılışta kazanç yok). CLI AOT 8,8 MB. Temiz klasörde .NET'siz açıldı; exe özelliklerinde Ürün/Şirket/Telif/1.0.0 görünüyor. 526 test, 0 uyarı. **12b'ye:** `CommandLineRequest` kullanım mesajı ve `StartupRegistration` yorumunda eski `BoltFetch.Desktop.exe` adı → `BoltFetch.exe`. **12c'ye:** tepsi/pencere simgesinin ekranda ve yüksek DPI'de görünmesi.
- **Kabul:** `dotnet build -warnaserror` 0 uyarı, `dotnet test` yeşil; script iki publish'i 0 uyarıyla bitirir; tek `BoltFetch.exe` (yanında yalnız isteğe bağlı .pdb) başka klasöre kopyalanınca .NET kurulumu gerektirmeden açılır; dosya özelliklerinde sürüm görünür.
