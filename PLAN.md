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
| 12 | Paketleme ve uçtan uca arayüz kontrolü (12a paketleme, 12b otomatik uçtan uca, 12c ekran + README) | ✅ Onaylandı (12a `2a25d83`, 12b `d302682`, 12c `7495af3`) |
| 13 | (Opsiyonel, ayrı karar) Tarayıcı yakalama: uzantı + native messaging | ⏳ Karar bekliyor |

Durum değerleri: ⏳ Bekliyor · 🔨 Uygulamada · 🔍 İncelemede · ✅ Onaylandı (commit hash ile)

---

## Faz 1 — Ortam + iskelet + test sunucusu ✅
SDK ve çözüm iskeleti (Core, Cli, Tests), ortak MSBuild ayarları, Kestrel tabanlı MockDownloadServer ve senaryoları, smoke testleri.
Ayrıntı: PLAN-ARSIV.md.

## Faz 2 — Probe, yönlendirme, dosya adı, aralık doğrulama ✅
ConnectionFactory, HttpProbe, RedirectPolicy (G1), FilenameSanitizer, Range doğrulayıcı; SecurityTests ve RangeValidationTests.
Ayrıntı: PLAN-ARSIV.md.

## Faz 3 — Storage ✅
RandomAccessFileWriter, disk ön kontrolleri (boş alan, FAT32, sparse), `IDriveInfoProvider`; storage testleri.
Ayrıntı: PLAN-ARSIV.md.

## Faz 4 — Work-stealing motoru ✅
SegmentManager, SegmentWorker, SharedTokenBucket, SpeedTracker, DownloadEngine (resume hariç); WorkStealingTests.
Ayrıntı: PLAN-ARSIV.md.

## Faz 5 — Resume, If-Range, hash, Ctrl+C ✅
ResumeJournal (`.idm.meta`), If-Range (G3), HashVerifier (SHA-256/SHA-512), Ctrl+C temiz çıkış; ResumeAndJournalTests ve hash testleri.
Ayrıntı: PLAN-ARSIV.md.

## Faz 6 — CLI, benchmark, AOT ✅
System.CommandLine + Spectre.Console CLI (download, resume, probe, benchmark), Native AOT publish.
Ayrıntı: PLAN-ARSIV.md.

---

# Arayüz Fazları (7–13)

**Kararlar**
- Teknoloji: **WPF** (`net10.0-windows`, yalnız Windows), MVVM için `CommunityToolkit.Mvvm` (source generator). ✅ Kullanıcı onayladı (2026-12-04). Faz 7–8 arayüz teknolojisinden bağımsızdır; karar değişirse yalnız 9–12 yeniden yazılır.
- Katmanlar: indirme ve kuyruk mantığı **BoltFetch.Core**'da kalır (AOT/trim uyumlu, CLI de kullanabilir, mevcut `net10.0` test projesinde test edilir). `src/BoltFetch.Desktop` yalnız görünüm + ince ViewModel'ler; iş kuralı içermez. Ayrı `net10.0-windows` test projesi şimdilik yok.
- Kabul kuralı ayrımı: "trim/AOT analizörü uyarısı yok" kuralı **yalnız Core** için geçerli (WPF trim/AOT desteklemez). Desktop için: `-warnaserror` temiz, self-contained tek dosya publish.
- Arayüz kabulü: elle kontrol listesi + Opus'un ekran görüntüsüyle doğrulaması (UI birim testi yazılmaz).
- Duraklat = iptal + journal (motora ayrı "pause" ilkeli eklenmez). Devam = aynı istek + aynı hedef yol ile `ResumeMode.Auto`.

## Faz 7 — Motor: arayüz için denetim noktaları ✅ (`2a5c2f0`)
DownloadControl (canlı SetConnections/SetMaxSpeed), dış SharedTokenBucket, erken TargetSelected, ProbeAsync önizlemesi, proxy (System/None/Manual), AllStalled hatası.
Ayrıntı: PLAN-ARSIV.md.

## Faz 8 — Core kuyruk yöneticisi ✅ (`82f59e4`)
DownloadManager (durum makinesi, eşzamanlılık, host bütçesi, küresel hız sınırı), queue.json kalıcılığı (hassas veri DPAPI ile), silme seçenekleri.
Ayrıntı: PLAN-ARSIV.md.

## Faz 9 — WPF iskeleti ✅ (`12ea74f`)
Desktop projesi: ana pencere ve liste, URL ekle penceresi (ön izleme), tamamlanan öğe eylemleri, kapanışta temiz duraklatma.
Ayrıntı: PLAN-ARSIV.md.

## Faz 10 — Ayrıntı paneli, ayarlar, hata eşleme ✅ (`1452623`)
Ayrıntı paneli (segment haritası, canlı bağlantı ve hız sınırı), settings.json (proxy parolası DPAPI ile), ErrorCatalog Türkçe mesajları.
Ayrıntı: PLAN-ARSIV.md.

## Faz 11 — Windows entegrasyonu (11a + 11b) ✅ (11a `feb17f1`, 11b `ce91e87`)
11a: tek örnek (named pipe, `--add`, `--start`). 11b: tepsi (Shell_NotifyIcon), tamamlanma balonu, pano izleme (varsayılan kapalı), sürükle-bırak, Windows ile başlat (HKCU Run), `--minimized`.
Ayrıntı: PLAN-ARSIV.md.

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
Desktop single-file publish profili (win-x64, self-contained, trim yok), sürüm 1.0.0, uygulama simgesi, `build/publish.ps1` (CLI AOT + Desktop single-file). Desktop çıktısı `BoltFetch.exe`, 62 MB.
- **12b'ye:** `CommandLineRequest` kullanım mesajı ve `StartupRegistration` yorumunda eski `BoltFetch.Desktop.exe` adı → `BoltFetch.exe`.
- **12c'ye:** tepsi/pencere simgesinin ekranda ve yüksek DPI'de görünmesi.
Ayrıntı: PLAN-ARSIV.md.

### Faz 12b — Uçtan uca otomatik kontroller + küçük düzeltmeler ✅
- Yayınlanmış exe ile (Debug değil) yerel test sunucusuna karşı: ekle → indir → duraklat/devam → kapat-aç → devam → hash eşit; ayar kalıcılığı; `--add` ikinci örnek; `--minimized`.
- Gerçek sunucular (GitHub büyük dosya, Hetzner speed test, 429 dönen sunucu varsa) CLI + Desktop ile; sonuç PLAN.md'ye.
- Bulunan küçük hatalar bu adımda düzeltilir; büyükleri "Sonraya"ya yazılır.
- **Kabul:** her madde sonucuyla PLAN.md'de; testler yeşil, 0 uyarı. Test sonrası HKCU Run ve `%LOCALAPPDATA%\BoltFetch` eski haline döner.
- (12b sonuçları, 2026-12-05) Düzeltme: `CommandLineRequest` kullanım mesajı ve `StartupRegistration` yorumunda exe adı → `BoltFetch.exe`. publish.ps1 0 uyarı (CLI AOT 8,83 MB, Desktop 62,16 MB); build 0 uyarı; 526/526 test.
  - Yayınlanmış `BoltFetch.exe` + yerel Range sunucusu (UI Automation, fare/klavye yok): ekle→indir ✅ hash eşit · duraklat→devam ✅ · indirme sürerken kapat (onay)→aç→%15'ten devam ✅ hash eşit · ayar kalıcılığı (UA, eşzamanlı, SHA-256) ✅ · `--add` ikinci örnek çıkış 0 (`--start`'sız dolu "URL ekle" açar; `--start` doğrudan başlatır; geçersiz URL çıkış 2 + hata kutusu) ✅ · `--minimized` görünür pencere yok, ikinci başlatma çıkış 0 ✅ (tepsi simgesinin görünmesi → 12c).
  - Gerçek sunucular (curl referansıyla hash): GitHub release 111 MB yönlendirmeli CLI ✅ 14 sn · proof.ovh.net 10 MB ✅ · Desktop `--add … --start` proof.ovh.net ✅ · Hetzner (ash, fsn1) 100 MB: `-c 1` ✅ 21 sn, `-c 4` ✅ 14 sn (Desktop varsayılanı 4), **`-c 8` (CLI varsayılanı) ❌** 6–23 sn içinde `RateLimited` (çıkış 3). Kısa paralel Range istekleri 206; sınır 5–6+ eşzamanlı uzun bağlantıda.
  - **Sonraya (Hetzner 429, kök neden doğrulanmadı):** `ConcurrencyController._soloStreak` tüm worker'larda ortak ve olay sayıyor → sınır 1'e inince 8 worker'ın birer 429'u sayacı hemen doldurur; havuzdaki boşta bağlantılar sunucuda sayılmaya devam ediyor olabilir. Öneri: solo vazgeçmeyi süreye bağla (≥60 sn), sınır düşünce boşta bağlantıları kapat, Retry-After yoksa solo backoff 15 sn'den başlasın; MockDownloadServer'a "N'den fazla eşzamanlı bağlantıya 429" modu + test. Ayrıca CLI hata mesajı zaten `-c 1` öneriyor.
  - Gözlemler: geçersiz URL'de ikinci örnek hata kutusunda bekler (betiği kilitleyebilir); indirme yokken pencere kapatılınca süreç tepside kalır (tasarım). Temizlik: Run değeri yok, `%LOCALAPPDATA%\BoltFetch` yok, test dosyaları silindi.

### Faz 12c — Ekran/elle kontroller + README ✅
- Ekranda: gerçek %150/%175 ölçek (sistem ayarı yalnız kullanıcı onayıyla ya da kullanıcı kendisi değiştirir), gerçek fareyle sürükle-bırak (`.url`, tarayıcı bağlantısı, metin), tepsi balonunun görünmesi ve Bildirim Merkezi'nden tıklama, menünün dışarı tıklayınca kapanması, Explorer yeniden başlatılınca simge, gerçek oturum açılışında Run.
- Ekranda doğrulanamayanlar için kullanıcıya kısa kontrol listesi (`docs/kontrol-listesi.md`).
- README'ye arayüz bölümü: kurulum (tek exe), ekran görüntüsü, ayarlar, dosya konumları (`%LOCALAPPDATA%\BoltFetch`), tepsi/pano/`--add`/`--minimized`, kaldırma (Run değeri + veri klasörü).
- **Kabul:** her madde sonucuyla (doğrulandı / kullanıcı listesine) PLAN.md'de; "Kaldığı yer": proje tamam, Faz 13 opsiyonel.
- (12c sonuçları, 2026-12-05; ikinci ekranda, computer use — Explorer yalnız "click" yetkisinde, bu yüzden sağ tık/sürükle yapılamadı)
  - ✅ Gerçek %125 ölçekli ikinci ekranda (N156HMA, 1920×1080 @125%) ana pencere ve ayrıntı paneli kırpılmadan, keskin; pencere simgesi görünüyor. Ekran görüntüsü `docs/ekran.png` (README'de).
  - ✅ `--add URL --start` çalışan örneğe iletildi (çıkış 0), indirme tamamlandı, gizli/küçültülmüş pencere öne geldi.
  - 🔎 Bulgu (düzeltildi, yalnız doküman): pencereyi **kapatmak uygulamadan çıkar** (indirme yoksa onaysız); tepsiye gizleme **küçültmeyle** olur. README ve 12b gözlemi "kapatınca tepside kalır" diyordu → README/kontrol listesi düzeltildi. Örnek çalışmıyorken `--add` yeni örneği başlatır ve o süreç uygulamanın kendisi olur (çağıran betik dönmez — tasarım).
  - → Kullanıcı listesine (`docs/kontrol-listesi.md`): %150/%175 ölçek (sistem ayarı değiştirilmedi), tepsi simgesi (Win11 taşma alanında; UIA ile bulunamadı), gerçek fareyle sürükle-bırak, tepsi balonu + Bildirim Merkezi, tepsi menüsünün dışarı tıklayınca kapanması, Explorer yeniden başlatma, Run ile oturum açılışı, pano izleme, kaldırma sonrası temizlik.
  - README: "Masaüstü uygulaması (Windows)" bölümü (kurulum, ekran görüntüsü, kullanım, komut satırı, ayarlar, dosya konumları, kaldırma) + Sınırlamalar. Temizlik: Run değeri yok, `%LOCALAPPDATA%\BoltFetch` yok, test indirmeleri silindi.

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
- **Kaldığı yer (2026-12-05):** Faz 1–12 tamam ✅ (12a `2a25d83`, 12b `d302682`, 12c `7495af3`). Faz 13 opsiyonel, karar kullanıcıda. Açık: aria2c benchmark + elle kontrol listesi (`docs/kontrol-listesi.md`); Sonraya: Hetzner'de CLI varsayılanı `-c 8` ile 429 (Faz 12b notu). Push yapılmadı.
