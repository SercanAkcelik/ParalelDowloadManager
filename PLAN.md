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
| 7 | Motor: canlı denetim (bağlantı/hız), dış kova, erken hedef yolu, proxy, açıklar | ✅ Onaylandı (`2a5c2f0`) |
| 8 | Core kuyruk yöneticisi (`DownloadManager`), kalıcılık, host bütçesi | ✅ Onaylandı (`82f59e4`) |
| 9 | WPF iskeleti: ana pencere, liste, URL ekleme | ✅ Onaylandı (`12ea74f`) |
| 10 | Ayrıntı paneli, ayarlar, hata eşleme | ✅ Onaylandı (`1452623`) |
| 11 | Windows entegrasyonu: tek örnek, tepsi, pano, `--add` | ✅ Onaylandı (11a `feb17f1`, 11b `ce91e87`) |
| 12 | Paketleme ve uçtan uca arayüz kontrolü (12a paketleme, 12b otomatik uçtan uca, 12c ekran + README) | 🔨 12a ✅ (`2a25d83`), 12b/12c bekliyor |
| 13 | (Opsiyonel, ayrı karar) Tarayıcı yakalama: uzantı + native messaging | ⏳ Karar bekliyor |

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

# Arayüz Fazları (7–13)

**Kararlar**
- Teknoloji: **WPF** (`net10.0-windows`, yalnız Windows), MVVM için `CommunityToolkit.Mvvm` (source generator). ✅ Kullanıcı onayladı (2026-12-04). Faz 7–8 arayüz teknolojisinden bağımsızdır; karar değişirse yalnız 9–12 yeniden yazılır.
- Katmanlar: indirme ve kuyruk mantığı **BoltFetch.Core**'da kalır (AOT/trim uyumlu, CLI de kullanabilir, mevcut `net10.0` test projesinde test edilir). `src/BoltFetch.Desktop` yalnız görünüm + ince ViewModel'ler; iş kuralı içermez. Ayrı `net10.0-windows` test projesi şimdilik yok.
- Kabul kuralı ayrımı: "trim/AOT analizörü uyarısı yok" kuralı **yalnız Core** için geçerli (WPF trim/AOT desteklemez). Desktop için: `-warnaserror` temiz, self-contained tek dosya publish.
- Arayüz kabulü: elle kontrol listesi + Opus'un ekran görüntüsüyle doğrulaması (UI birim testi yazılmaz).
- Duraklat = iptal + journal (motora ayrı "pause" ilkeli eklenmez). Devam = aynı istek + aynı hedef yol ile `ResumeMode.Auto`.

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
**Yapılacaklar**
- `dotnet publish src/BoltFetch.Desktop -c Release -r win-x64 --self-contained -p:PublishSingleFile=true` (trim yok); uygulama simgesi, sürüm bilgisi.
- README'ye arayüz bölümü (ekran görüntüsü, ayarlar, dosya konumları).
- Uçtan uca liste: gerçek sunucular (GitHub büyük dosya, Hetzner 429), duraklat/devam, uygulama kapat-aç, ayar kalıcılığı, tepsi.
**Kabul**
- Temiz klondan build + test + iki publish (CLI AOT, Desktop single-file) uyarısız.
- Uçtan uca listedeki her madde sonucuyla PLAN.md'ye yazılır.

Faz 12 üç alt adıma bölündü. Her biri tek başına incelenip commit edilir ve güvenli bir durma noktasıdır.

### Faz 12a — Paketleme ✅ (`2a25d83`)
- Desktop için publish profili (`Properties/PublishProfiles/win-x64.pubxml`): Release, win-x64, self-contained, `PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`, trim yok, ReadyToRun isteğe bağlı (boyut/süre ölçülüp notlanır).
- Sürüm bilgisi: `Directory.Build.props`'ta tek `Version` (ör. `1.0.0`); exe dosya özelliklerinde Ürün/Şirket/Telif/Sürüm görünür. Uygulama simgesi (`.ico`, 16/32/48/256) hem exe'ye (`ApplicationIcon`) hem pencere/tepsiye bağlanır (tepsi şu an hangi simgeyi kullanıyorsa onunla tutarlı).
- `build/publish.ps1`: temiz `publish/` altına CLI (Native AOT) + Desktop (single-file) yayınlar, çıktı boyutlarını ve SHA-256'yı yazar. `-warnaserror` ile.
- (12a notu) Desktop çıktısı artık `BoltFetch.exe` (`AssemblyName`). R2R kapalı, `EnableCompressionInSingleFile` açık: 62 MB (düz 134 MB, R2R 151 MB; R2R sıcak açılışta kazanç yok). CLI AOT 8,8 MB. Temiz klasörde .NET'siz açıldı; exe özelliklerinde Ürün/Şirket/Telif/1.0.0 görünüyor. 526 test, 0 uyarı. **12b'ye:** `CommandLineRequest` kullanım mesajı ve `StartupRegistration` yorumunda eski `BoltFetch.Desktop.exe` adı → `BoltFetch.exe`. **12c'ye:** tepsi/pencere simgesinin ekranda ve yüksek DPI'de görünmesi.
- **Kabul:** `dotnet build -warnaserror` 0 uyarı, `dotnet test` yeşil; script iki publish'i 0 uyarıyla bitirir; tek `BoltFetch.exe` (yanında yalnız isteğe bağlı .pdb) başka klasöre kopyalanınca .NET kurulumu gerektirmeden açılır; dosya özelliklerinde sürüm görünür.

### Faz 12b — Uçtan uca otomatik kontroller + küçük düzeltmeler ⏳
- Yayınlanmış exe ile (Debug değil) yerel test sunucusuna karşı: ekle → indir → duraklat/devam → kapat-aç → devam → hash eşit; ayar kalıcılığı; `--add` ikinci örnek; `--minimized`.
- Gerçek sunucular (GitHub büyük dosya, Hetzner speed test, 429 dönen sunucu varsa) CLI + Desktop ile; sonuç PLAN.md'ye.
- Bulunan küçük hatalar bu adımda düzeltilir; büyükleri "Sonraya"ya yazılır.
- **Kabul:** her madde sonucuyla PLAN.md'de; testler yeşil, 0 uyarı. Test sonrası HKCU Run ve `%LOCALAPPDATA%\BoltFetch` eski haline döner.

### Faz 12c — Ekran/elle kontroller + README ⏳
- Ekranda: gerçek %150/%175 ölçek (sistem ayarı yalnız kullanıcı onayıyla ya da kullanıcı kendisi değiştirir), gerçek fareyle sürükle-bırak (`.url`, tarayıcı bağlantısı, metin), tepsi balonunun görünmesi ve Bildirim Merkezi'nden tıklama, menünün dışarı tıklayınca kapanması, Explorer yeniden başlatılınca simge, gerçek oturum açılışında Run.
- Ekranda doğrulanamayanlar için kullanıcıya kısa kontrol listesi (`docs/kontrol-listesi.md`).
- README'ye arayüz bölümü: kurulum (tek exe), ekran görüntüsü, ayarlar, dosya konumları (`%LOCALAPPDATA%\BoltFetch`), tepsi/pano/`--add`/`--minimized`, kaldırma (Run değeri + veri klasörü).
- **Kabul:** her madde sonucuyla (doğrulandı / kullanıcı listesine) PLAN.md'de; "Kaldığı yer": proje tamam, Faz 13 opsiyonel.

## Faz 13 — (Opsiyonel) Tarayıcı yakalama
- Chrome/Edge MV3 uzantısı + native messaging host (Faz 11'deki pipe'a iletir). Ayrı karar: kapsam, mağaza yayını, güvenlik (hangi sitelerin cookie'si aktarılır). Faz 12 sonrası ayrıca planlanır.

---

## Açık konular / notlar
- Spectre.Console'un trim/AOT uyarıları Faz 6'da kontrol edilecek; sorun çıkarsa yalnız CLI projesinde bastırma veya sade renderer'a düşüş.
- Yayımlamadan önce "BoltFetch" adının GitHub/NuGet uygunluğu kontrol edilecek.
- (Faz 1 notu) MockDownloadServer If-Range desteklemiyor; Faz 5'te eklenecek. `ExpectedSha256` yalnız başlangıç boyutuna aittir. Çözüm dosyası `BoltFetch.sln` (klasik format).
- (Faz 2 notu) HEAD isteği 303'te HEAD kalır, diğerleri GET. `KeepHeadersOnRedirect` downgrade dahil her durumda korur. Kısa/uzun 206 aralığı `RangeMismatch`. Gerçek H2/H3 yolu yalnız kodla doğrulandı (mock sunucu HTTP/1.1).
- (Faz 4 notu) 1 revize turu (REVIEW.md 9 madde, git geçmişinde). Faz 5 genişletme noktası `IDownloadStateSink`; `SegmentManager.FromSnapshot` hazır ama motora bağlı değil. Worker istekleri henüz If-Range taşımıyor. İlk probe'un zaman aşımı yok (yalnız re-probe'un var).
- (Faz 5 notu) Meta geçersizleştirme = silme. Bozuk meta: Auto baştan başlar, Required `CorruptJournal`. Hash uyuşmazlığında .part+meta silinir. If-Range gönderilmişken 200 → yalnız resume'da veya oturumda 206 görüldüyse `RemoteFileChanged`, aksi halde `RangeNotHonored`. Journal yalnız Range modunda. CLI'da Ctrl+C bağlaması ve resume bayrakları Faz 6'da.
- (Faz 6 notu) System.CommandLine 2.0.15 + Spectre.Console 0.57.2; AOT exe ~9,2 MB, uyarısız, bastırma yok. Git Bash'ten publish için `C:\Program Files (x86)\Microsoft Visual Studio\Installer` PATH'te olmalı (vswhere). Doğrulanamayan: canlı progress görünümü, gerçek aria2c, H2/H3 indirme, elle Ctrl+C.

- (Faz 7 notu) 1 revize turu (REVIEW.md). `DownloadControl` yalnız verildiğinde tavan (`MaxConnectionsCeiling`=32) uygulanır; worker'lar tembel başlatılır. `SetConnections` düşürmede 429 ile inmiş sınırı yükseltmez, artırmada açık istek sayılır. İstekteki `--max-speed` 1 sn patlamayla başlar; çalışırken sınırsız→sınırlı geçişte patlama yok. `AllStalled` = stall nedeniyle tükenen deneme + hiçbir worker'dan StallTimeout boyunca bayt yok (çıkış kodu 3). Faz 8 için: her indirmeye ayrı `DownloadControl`; `TargetSelected` indirme iş parçacığında eşzamanlı, işleyici hızlı olmalı. Doğrulanamayan: gerçek proxy, https/NTLM proxy, AOT exe ile `--proxy`. Depoda satır sonları karışık (birkaç dosya CRLF); dosyaların özgün biçimi korunur.
- (Faz 8 notu) 1 revize turu (REVIEW.md; `inceleyici` + Opus). `Start()` çağrılmadan hiçbir öğe başlamaz; `RemoveAsync` async. Aynı URL + aynı klasör (terminal olmayan öğe) → `Add` mevcut öğeyi döndürür (`Add(req, out alreadyExisted)`); aynı FinalPath'li öğeler birlikte başlamaz; dosya silme yalnız journal yoksa veya journal URL'si öğeninkiyse. URL içinde user:pass reddedilir (Authorization başlığı kullanılır). Resume edilemeyen öğe devamda `ResumeMode.Never`; bozuk journal devam öncesi silinir (aynı ad korunur). Pause niyetinde RemoteFileChanged/HashMismatch dışındaki hatalar Paused + ErrorMessage. **Bilinen istisnalar:** host bütçesi çalışırken düşürülürse uçuştaki bağlantılar kesilmez (geçici aşım); HTTP/2'de bütçe TCP bağlantısı değil akış sayısını sınırlar; bütçe yönlendirme öncesi host'a göre sayılır. İstek hız sınırı her devamda 1 sn patlamayla başlar. `ItemProgress` sıralı olay kuyruğunun dışında — UI aktif olmayan öğenin ilerlemesini yok saymalı. Doğrulanamayan: Windows dışı koruyucu yolu, gerçek süreç ölümünde journal'ın son anlık görüntüsüyle kuyruk devamı (motor testleri kapsıyor). Test sayısı 385; Queue testleri ~1,8 dk.
- (Faz 9 notu) 2 revize turu (REVIEW.md; `inceleyici` + Opus ekran kontrolü, yerel Range destekli hız kısıtlı test sunucusuyla). 397 test. Core eki: `AddDownloadRequest.FileName` (ayırıcı/`..`/boş/mevcut alt klasör adı reddedilir, sanitizer; queue.json'dan yüklenirken yeniden temizlenir). Kapanış yalnız `DisposeAsync`: aktifler Paused, Queued öğeler Queued kalır ve sonraki açılışta kendiliğinden başlar. Liste ilerlemesi canlıda `ReceivedBytes`. Ekranda doğrulanan: URL ekle → ön izleme (ad, boyut, "devam ettirilebilir", Range'siz sunucuda uyarı) → indirme → duraklat/devam → kapat ("çıkılsın mı?") → aç → Paused → Başlat → tamamlandı (SHA-256 eşleşti) → "Klasörde göster" doğru dosyayı seçiyor; 20 URL toplu ekleme sırası doğru; 3 eşzamanlı indirmede pencere sürüklenebiliyor; aktif indirme yokken kapanış temiz. **Doğrulanamayan:** gerçek %150/%175 sistem ölçeği (ayar değiştirilmedi; %100 ve ~%125 monitörlerde + pencere ~790 DIP'e küçültülerek DIP vekiliyle kontrol edildi, araç çubuğu sarıyor, sütunlar sığıyor) → Faz 12 uçtan uca listesine. **Faz 10/11/12'ye notlar:** varsayılan 8 bağlantı = host bütçesi 8 → aynı host'a aynı anda tek indirme (eşzamanlı 3'e rağmen), Faz 10 varsayılanları gözden geçirsin; `RemoveAsync(deleteFiles)` silme hatasını kullanıcıya bildirmiyor; aynı URL+klasör farklı adla eklenince yeni ad yok sayılır; Mark-of-the-Web yazılmıyor ve çift tık `.exe`'yi doğrudan açıyor (güvenlik, Faz 10/12); tek örnek yok → iki örnek aynı queue.json'u ezebilir (Faz 11).
- (Faz 10 notu) 3 revize turu (REVIEW.md; `inceleyici` + Opus ekran kontrolü, yerel Range destekli hız kısıtlı + 429 dönen test sunucusuyla). 438 test. Core: `DownloadProgress.SegmentMap` (≤128, `GetProgressWithMap` tek kilit) + `Retries/Stalls/RateLimits`; `DownloadItem.FinalUrl` (queue.json'a yazılmaz), `ValidatorKind`, `HttpStatus`; `RemoveWithResultAsync` (`FailedPaths` + `SkippedPaths`); Mark-of-the-Web `.part`'a taşımadan önce yazılır (ZoneId=3, sorgusuz HostUrl; CLI indirmelerinde de); `Settings/SettingsStore` (`%LOCALAPPDATA%\BoltFetch\settings.json`, proxy kullanıcı+parola tek DPAPI blob, `@` içeren ayrıştırılamayan adres atılır); `ErrorCatalog.Get(code, httpStatus)` (switch `_` dalsız, tanımsız değer → Unknown). Varsayılanlar: 4 bağlantı / host bütçesi 8 / eşzamanlı 3. Ekranda doğrulanan: ayarlar kapat/aç sonrası korunuyor, settings.json'da parola/kullanıcı düz metin yok; kaydırıcı 4→8 → İstenen/Verilen/Aktif 8, hız ~1→1,7 MB/s; 8→3 → İstenen/Verilen 3 (aktif, sürmekte olan parçalar bitince düşer — ipucu gösteriliyor), duraklat/devam sonrası Aktif 3; öğe hız sınırı 1 MB/s → 1,97→1,03 MB/s; küresel sınır → 1,96→1,02 MB/s; 429 öğesinde hata kutusu panel başında + "Daha az bağlantıyla devam et" → bağlantı 4→2 ve yeniden deneme; MOTW; dosya bayt bayt aynı. Doğrulama sırasında Faz 9'dan kalan hata bulundu/düzeltildi: başarılı ön izlemeden sonra "Ekle" atılmış CTS yüzünden çöküyordu. **Doğrulanamayan:** çalıştırılabilir dosya açma onayı ve kilitli dosya silme mesajı ekranda denenmedi (kod incelemesi + Core testi); gerçek %150/%175 ölçek (Faz 12). **Sonraya:** kimlik bilgisi (Authorization/cookie) giriş arayüzü yok (`ReenterCredentials` düğmesiz); mevcut öğenin klasör/URL'si değiştirilemiyor; segment haritası/sayaçlar kalıcı değil; iki örnek aynı queue.json'u eziyor (testte görüldü, Faz 11 tek örnek).

- (Faz 11a notu) 1 revize turu (REVIEW.md; `inceleyici` + Opus iki süreç denemesi). 482 test. Core `Ipc/`: `CommandLineRequest` + `UrlValidator` (tek yer), uzunluk önekli UTF-8 JSON (source-gen, 8 KiB, `<=0` red), `SingleInstancePipeServer/Client`. Sunucuda `CurrentUserOnly` + özel `PipeSecurity` birleşmiyor (`ArgumentException`) → sunucu yalnız `PipeSecurity` (kullanıcı allow, NETWORK deny, sahip = kullanıcı SID — elevated süreçte istemcinin sahip denetimi geçsin diye), istemci `CurrentUserOnly`. Dinleyen yeni örnek bağlantı işlenmeden kurulur (ad boşta kalmaz); beklenmeyen istisnada `RecoverAsync`. Çıkış kodları: 0 kabul, 2 argüman hatası, 3 red, 4 pipe'a ulaşılamadı (~3 sn), 5 pipe/mutex adı başkasında. Bekleyen istek sınırı 32. Modal diyalog `IsWindowEnabled(MainWindow)` ile algılanır, istekler sırayla. **Bilinen:** ilk örnek kapanırken gelen istek red (3) alır, yeniden deneme yok. **Doğrulanamayan:** öne alma/küçültülmüş pencereyi geri getirme ve `AllowSetForegroundWindow` etkisi gözle görülmedi (ekran görüntüsü alınamadı, doğrulama UI Automation metniyle); hata kutularından sonra çıkış kodu 2 gözlenmedi (kod incelemesi); mutex ACL yolu ve 32 sınırı çalıştırılmadı.

- (Faz 11b notu) 1 revize turu (REVIEW.md; `inceleyici` + Opus'un UIA/Win32 denemesi). 526 test (+44).
  - Kod konumu:
    - Core `Integration/`: `InternetShortcut`, `ClipboardUrlFilter`/`UrlTextExtractor`, `StartupRegistration` (`IRunValueStore` + `Apply` + `BuildCommand`).
    - `CommandLineRequest`: `--minimized`, yalnız tek başına geçerli.
    - `AppSettings.MonitorClipboard`/`StartWithWindows`: varsayılan false.
    - Desktop: `TrayIcon` (gizli üst düzey `HwndSource`; message-only pencere `TaskbarCreated` almaz), `ClipboardMonitor`, `DropData`, `RegistryRunValueStore`.
  - Davranış:
    - Küçült → `Hide`, ama yalnız simge eklendiyse. Geri getirme küçültme öncesi duruma döner.
    - Gizliyken çıkışta onay için pencere sonraki turda gösterilip yeniden kapatılır (Closing içinde `Show` yasak).
    - Balon eylemi zaman aşımı/gizlenmede silinir. Kendi pano yazımı `GetClipboardOwner` ile ayrılır.
  - Ekranda doğrulanan (Debug exe, UIA/Win32; computer-use uygulamayı tanımadı, izin kartı yanıtsız kaldı):
    - Simge taşma alanında; kapanış sonrası hayalet simge yok. Küçült → gizli + görev çubuğu düğmesi yok; geri getirme normal (revizeden önce ikonik kalıyordu).
    - Menü üç madde.
    - Tepsideyken tamamlanma balonu → tıkla → öğe seçili.
    - Gizliyken indirme sürerken tepsi Çıkış → pencere + onay → Paused, `.part`+journal korunur. Yeniden açılınca devam aynı adla tamamlanır, hash eşit. (Revizeden önce "Pencere kapatılırken Show…" hatasıyla kapanmıyordu.)
    - Pano kapalıyken bildirim yok; açıkken yalnız tek URL'de (düz metin, ftp, iki URL, cümle içi → yok). Balon tıkı → Ekle penceresi URL dolu.
    - `--minimized`: gizli başlangıç; ikinci örnek 0 döner.
    - Windows ile başlat: Run açılınca yazılıyor, kapatılınca siliniyor.
    - Balon tıkları ve menü tepsi geri çağrı mesajı gönderilerek sınandı.
    - Pakete etkisi yok (WinForms yok).
  - **Doğrulanamayan (Faz 12 uçtan uca listesine):**
    - Sürükle-bırak (`.url`, tarayıcı bağlantısı, metin) gerçek fareyle denenmedi; ayrıştırıcılar Core testli.
    - Balonun gözle görünmesi ve Bildirim Merkezi'nden tıklama.
    - Menünün dışarı tıklayınca kapanması.
    - Explorer yeniden başlatılınca simgenin geri gelmesi.
    - Gerçek oturum açılışında Run ile başlangıç.
  - **Sonraya:**
    - Run yazımı başarısızsa `StartWithWindows=true` ayarda kalır (mesaj gösterilir).
    - Pano balonunda tam URL görünür; imzalı URL Bildirim Merkezi geçmişinde kalabilir.
    - Geliştirme exe'si ayar açıkken çalışırsa Run o exe'ye eşitlenir.
    - Explorer, test edilen Debug exe için `HKCU\Control Panel\NotifyIconSettings` altında bir girdi oluşturdu (kabuk önbelleği; silinmedi).

## Son uçtan uca kontrol (2026-12-04) — ✅
Temiz klondan: build uyarısız, 253/253 test, AOT publish uyarısız (9,2 MB). AOT exe ile gerçek internette (proof.ovh.net 10 MB): `download --sha256` → 0; `--max-speed 1M` ile başlatıp süreç zorla öldürüldü → `.part` + `.idm.meta` kaldı → `resume` → "Resume edildi: evet", hash doğrulandı; yanlış hash → çıkış 6, dosyalar silindi. İki dosya curl referansıyla bayt bayt aynı.

## Gerçek sunucu denemeleri (2026-12-04)
- Bulunan 2 hata, düzeltildi (`2a696b1`): UA gönderilmiyordu (Hetzner nginx bağlantıyı kesiyordu) → varsayılan `BoltFetch/{sürüm}` + `--user-agent`; 429'da indirme tümden düşüyordu → Retry-After + uyarlamalı bağlantı sınırı + `RateLimited` hatası (journal korunur).
- GitHub (106 MB, yönlendirmeli, 8 bağlantı): 12,3 sn, curl ile bayt bayt aynı. Hetzner (100 MB, IP başına istek sınırı): 429'lara rağmen %82'ye kadar, sonra `resume -c 1` ile tamamlandı, sıfır blok yok.

## Kaldığı yer / sıradaki iş (2026-12-04)
- Motor + CLI tamam: Faz 1-6, iki inceleme turu (Faz 4; Faz 5 + 429/UA), HTTP/2 testleri, 304 test yeşil. GitHub: https://github.com/SercanAkcelik/dowloand (main).
- Gerçek sunucu bulguları: GitHub ✅; Hetzner 429 → uyarlamalı sınır + resume ile ✅; OVH ~37 MiB sonra IP'yi tamamen kesiyor (curl dahil) — istemci sorunu değil.
- Küçük açıklar: (1) herkes stall olduğunda hata mesajı "sunucu yanıt vermeyi kesti, sonra `resume`" gibi daha açık olsun; (2) aria2c ile benchmark yapılmadı; (3) bozuk journal'lı adaylar `ad (1)`'e geçildiği için diskte artık dosya kalabilir.
- Küçük açıklar (1) ve (3) Faz 7'ye alındı; (2) aria2c benchmark'ı açık kalıyor.
- **Sıradaki (güncelleme 2026-12-04):** "Arayüz Fazları" (7–13) eklendi. WPF onaylandı. Faz 7 (`2a5c2f0`), Faz 8 (`82f59e4`), Faz 9 (`12ea74f`) ve Faz 10 (`1452623`) onaylandı, 438 test. **Sıradaki iş: Faz 11** (tek örnek, tepsi, pano, `--add`) → `uygulayici`; Faz 9/10 notlarındaki Faz 11 maddelerine bak. Faz 11, 11a (tek örnek + `--add`, ✅)  ve 11b olarak bölündü.
- **Kaldığı yer (2026-12-04):** Faz 11a onaylandı ✅ (1 revize turu; 482 test; ayrıntı Faz 11a notu). **Sıradaki: Faz 11b** (tepsi, bildirim, pano izleme, sürükle-bırak, Windows ile başlat) → `uygulayici`; faz başında tepsi için WinForms `NotifyIcon` mı küçük bir kütüphane mi kararı verilir.
- **Kaldığı yer (2026-12-04):** Faz 11b onaylandı ✅ (`ce91e87`; 1 revize turu; 526 test; ayrıntı Faz 11b notu). Faz 11 tamam. **Sıradaki: Faz 12** (paketleme ve uçtan uca kontrol) → `uygulayici`. Faz 9/10/11a/11b notlarındaki "doğrulanamayan" maddeler (gerçek %150/%175 ölçek, sürükle-bırak, balonun görünmesi, Explorer yeniden başlatma, Run ile oturum açılışı) Faz 12 uçtan uca listesine eklenmeli. Push yapılmadı.
- **Kaldığı yer (2026-12-04):** Faz 12 alt adımlara bölündü (12a paketleme, 12b otomatik uçtan uca, 12c ekran + README). **Sıradaki: 12a** → `uygulayici`.
- **Kaldığı yer (2026-12-04):** Faz 12a onaylandı ✅ (`2a25d83`). 5 saatlik kullanım %90'a geldiği için durduruldu. **Kalan:** 12b (yayınlanmış exe ile otomatik uçtan uca + gerçek sunucular + küçük düzeltmeler, eski exe adı) → `uygulayici`; ardından 12c (ekran kontrolleri: %150/%175, gerçek fareyle sürükle-bırak, balon/Bildirim Merkezi, menü kapanması, Explorer yeniden başlatma, Run ile oturum açılışı, tepsi simgesi; kullanıcı kontrol listesi; README arayüz bölümü). Push yapılmadı.
