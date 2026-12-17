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
| 13 | Tarayıcı yakalama: uzantı + native messaging (13a host + protokol + kayıt, 13b uzantı + README) | ✅ Onaylandı (13a `d0bc5ac`, 13b bu commit) |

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
Kararlar (2026-12-05, Opus varsayılanları; kullanıcı değiştirebilir):
- **Hedef:** Chrome + Edge, Manifest V3. Mağaza yok; "paketlenmemiş uzantı yükle" ile kurulur (README). Uzantı ID'si sabit: `manifest.json` `key` (yalnız açık anahtar; özel anahtar saklanmaz/commit edilmez). Host yalnız bu ID'ye açık (`allowed_origins`).
- **Host biçimi: ayrı küçük konsol exe** `BoltFetch.NativeHost.exe` (Native AOT, Core'a başvurur), `publish\desktop`'ta `BoltFetch.exe`'nin yanında. Neden: manifest `path` argüman taşıyamaz (Chrome host'u `path chrome-extension://ID/ --parent-window=N` ile başlatır → `--native-host` bayrağı hiç gelmez); WinExe/WPF açılış maliyeti ve stdout kirlenmesi riski; küçük saldırı yüzeyi. README'deki "tek exe" → iki dosya.
- **Uygulama kapalıysa:** host `BoltFetch.exe --minimized`'ı başlatır (cookie/referer komut satırına **yazılmaz** — aynı kullanıcının süreçleri argv'yi okuyabilir), ~10 sn içinde pipe'a yeniden bağlanıp tam mesajı pipe'tan gönderir. Başlatma önce `CREATE_BREAKAWAY_FROM_JOB` ile denenir (tarayıcı host'u job nesnesinde çalıştırıyorsa çocuk süreç host'la ölmesin), reddedilirse normal başlatılır.
- **Kayıt:** HKCU, yönetici gerekmez; varsayılan kayıtlı değil. Ayarlar'da düğme + `BoltFetch.exe --register-browser` / `--unregister-browser`.
- **Kapsam (13b):** bağlam menüsü "BoltFetch ile indir" (bağlantı, resim, video, ses); otomatik yakalama varsayılan KAPALI (açılır pencerede aç/kapa, uzantı listesi, en küçük boyut varsayılan 1 MB). BoltFetch'e ulaşılamazsa tarayıcı indirmesi bozulmaz.
- **Güvenlik:** cookie varsayılan AKTARILMAZ; açılır pencerede "cookie'leri aktar" (varsayılan kapalı) → yalnız indirilen URL'nin cookie'leri (`cookies.getAll({url})`) + Referer. Yalnız http/https. Mesaj boyutu sınırlı + doğrulanır. Cookie/başlık loglanmaz, hata mesajlarına değer yazılmaz. Kuyrukta sırlar DPAPI ile (mevcut `ProtectedSecrets`). `KeepHeadersOnRedirect=false` (çapraz köken yönlendirmede cookie düşer).

### Faz 13a — Native host + pipe protokol eki + kayıt ✅
- **Core `NativeMessaging`:** çerçeve = 4 bayt little-endian uzunluk + UTF-8 JSON (ham `Console.OpenStandardInput/Output`; `Console.In/Out` yok). Gelen sınır 64 KiB; aşan/≤0 uzunlukta gövde okunmaz, hata yanıtı + çıkış. stdin EOF'ta temiz çıkış. İstek: `{ v:1, url, referer?, cookie?, fileName?, start }`. Yanıt her zaman `{ ok, error? }`; `ok:true` = öğe ilk örneğe kabul edildi (pipe `Accepted`).
- **Doğrulama (ortak, pipe + host):** URL mevcut `UrlValidator` (yalnız http/https) ve ≤ 8 KiB; referer mutlak http/https URL, ≤ 8 KiB; cookie ≤ 32 KiB, CR/LF ve diğer denetim karakterleri yok; fileName mevcut sanitizer kuralları. Hata mesajları alan **değerlerini içermez**.
- **Host süreci (`src/BoltFetch.NativeHost`):** ilk argüman tam olarak `chrome-extension://<ID>/` değilse red. Mesaj → `SingleInstancePipeClient` ile ilk örneğe; `NotListening` → `BoltFetch.exe --minimized` başlat (aynı klasör, `AppContext.BaseDirectory`), ~10 sn sınırlı yeniden deneme. Tek mesaj işle, yanıt yaz, çık. stdout'a yanıt dışında hiçbir şey yazılmaz; log yok.
- **Pipe protokolü:** `WireMessage`'a isteğe bağlı `referer`, `cookie`, `fileName`; `MaxMessageBytes` 8 KiB → 64 KiB; sürüm 1 kalır (alanlar isteğe bağlı). Komut satırı `--add` yolu cookie/referer **ayarlayamaz** (yalnız pipe).
- **Desktop:** `PendingAdd`/IPC ekleme yolu referer → `Headers`, cookie → `Cookie` (`AddDownloadRequest`, DPAPI ile kalıcı). `start=false` Ekle penceresinde kullanıcı URL'yi başka bir host'a değiştirirse cookie/referer düşer. Cookie arayüzde gösterilmez.
- **Kayıt (Core, `StartupRegistration` gibi test edilebilir kayıt soyutlamasıyla):** manifest `%LOCALAPPDATA%\BoltFetch\native-host\com.boltfetch.host.json` (`name`, mutlak `path`, `"type":"stdio"`, `allowed_origins: ["chrome-extension://<ID>/"]` — sondaki `/` şart). `HKCU\Software\Google\Chrome\NativeMessagingHosts\com.boltfetch.host` ve `HKCU\Software\Microsoft\Edge\NativeMessagingHosts\com.boltfetch.host` varsayılan değeri → manifest yolu. Kaldırma iki anahtarı + manifesti siler, idempotent. `--register-browser`/`--unregister-browser` mutex/pipe/queue.json'a dokunmadan iş yapıp çıkar (çıkış kodu 0/hata ≠0). Ayarlar'da "Tarayıcı entegrasyonu: Kaydet / Kaldır" + durum.
- **Sabit uzantı ID'si:** RSA anahtar çifti üret, açık anahtarın base64 DER'i Core sabiti (13b `manifest.json` `key`), özel anahtar atılır. ID = SHA-256(DER) ilk 32 hex, 0–f → a–p. Birim test: anahtardan hesaplanan ID == ID sabiti.
- **Paketleme:** `build/publish.ps1` host'u (AOT) `publish\desktop`'a da koyar.
- **Testler:** çerçeveleme (kısa/kesik/aşırı uzunluk/EOF), doğrulama (şema dışı, CRLF cookie, uzun alanlar, ftp/javascript URL), yanıt biçimi, pipe protokolünde yeni alanlar + sınır, `--add` ile cookie verilemediği, kayıt yolu (sahte kayıt deposuyla yazma/silme/idempotent, manifest içeriği), uzantı ID hesabı.
- **Kabul:** build `-warnaserror` 0 uyarı, tüm testler yeşil (≥526 + yeni), `publish.ps1` 0 uyarı. Otomatik uçtan uca: host'u Chrome gibi çağır (`BoltFetch.NativeHost.exe chrome-extension://<ID>/ --parent-window=0`, stdin'e çerçeveli mesaj, yanıtı oku) → (a) uygulama açık, `start=true`, yerel sunucu: öğe tamamlanır; (b) uygulama kapalı: host başlatır, öğe cookie+referer ile gelir; (c) aşırı uzunluk, ftp URL, CRLF cookie, yanlış origin: hata yanıtı, host çıkar, uygulama etkilenmez; `queue.json`'da test cookie değeri düz metin olarak yok. Test sonrası temizlik: NativeMessagingHosts anahtarları + manifest, Run değeri, `%LOCALAPPDATA%\BoltFetch`.
- (13a sonuçları, 2026-12-05; 1 revize turu) 613/613 test, build/publish 0 uyarı. Uzantı ID `ifbafkhbhlfifffhpiihnnfaocgadlfc` (`BrowserExtension.PublicKeyBase64`). Host `BoltFetch.NativeHost.exe` AOT 2,85 MB. Uçtan uca (yayınlanmış exe, gerçek HKCU): kayıt/kaldırma idempotent ✅ · (a) açık uygulama start=true ✅ · (b) kapalı uygulama → host `--minimized` başlattı, cookie+referer sunucuya ulaştı, host çıkınca uygulama yaşadı, queue.json'da düz metin cookie yok ✅ · (c) yanlış origin/ftp/CRLF/aşırı uzunluk/0/bozuk JSON/pipe'ta taşan cookie → `ok:false`, değersiz mesaj ✅. Revize: pipe taşmasında yanıtsız çökme, Ekle penceresinde köken karşılaştırması şema+host+port, cookie yalnız 0x20–0x7E, fileName `:<>|?*"` red, start=false'ta tarayıcı dosya adı korunur. Eklenen: `--register-browser --silent`. Doğrulanmadı (kontrol listesine): Ayarlar Kaydet/Kaldır düğmeleri, Ekle penceresinde köken değişince cookie düşmesi (birim testli). Bilinen: Ekle penceresinin probe'u cookie göndermez (oturum gerektiren URL'de ad/boyut gelmeyebilir).

### Faz 13b — Uzantı (MV3) + README ✅
- `extension/` klasörü: `manifest.json` (MV3, `key`, izinler: `contextMenus`, `downloads`, `nativeMessaging`, `storage`, `cookies` + `host_permissions` yalnız cookie seçeneği için — gerekirse `optional_host_permissions` ile çalışma anında istenir), servis çalışanı, açılır pencere.
- Bağlam menüsü (link/image/video/audio) → `sendNativeMessage`; hata olursa bildirim/rozet.
- Otomatik yakalama (açıksa): `downloads.onCreated` → yalnız http/https, uzantı listesi + boyut eşiği uyarsa tarayıcı indirmesini duraklat → host'a gönder → `ok:true` ise iptal + sil; değilse devam ettir (tarayıcı indirmesi bozulmaz).
- Cookie seçeneği açıksa yalnız o URL'nin cookie'leri + Referer; kapalıysa hiçbiri. Konsola cookie/başlık yazılmaz.
- README: kurulum (paketlenmemiş yükle, `--register-browser`), kaldırma, güvenlik notları; `docs/kontrol-listesi.md`'ye Faz 13 tarayıcı maddeleri (gerçek Chrome/Edge'de bağlam menüsü, otomatik yakalama, cookie'li indirme, tarayıcının başlattığı BoltFetch'in host çıkınca yaşaması).
- **Kabul:** uzantı JS'i için basit statik denetim (manifest geçerli JSON, `key`'den ID == Core sabiti testi); 13a testleri yeşil; diff incelemesi.
- (13b sonuçları, 2026-12-05) `extension/` (MV3, düz JS, `importScripts`; `host_permissions` yok, cookie için `optional_host_permissions` popup'ta kullanıcı tıklamasıyla istenir). Bağlam menüsü + otomatik yakalama (pause → host → ok: cancel+erase, değilse resume; pause edilemezse dokunulmaz). 618/618 test (5 statik uzantı testi + `node --check`), 0 uyarı. README tarayıcı bölümü, `docs/kontrol-listesi.md` Faz 13 maddeleri (9). Bilinen: native mesaj 20 sn zaman aşımında resume edilir — BoltFetch o arada kabul ettiyse indirme iki kez olabilir; `minimum_chrome_version` 110 tahmini. Gerçek tarayıcı denemesi kullanıcı listesinde.

## Faz 14 — Karşılaştırmalı hız testi (BoltFetch / IDM / MDM) ✅
Amaç: BoltFetch'in hangi koşulda geride kaldığını gerçek sayılarla görmek; Faz 15 iyileştirmesine veri. **Bu fazda motor değişmez**, yalnız ölçülür ve raporlanır. Yöntem MDM'in loopback testinden esinlendi (`docs/bench/run5/REPORT.md`); MDM kodu GPL — **kopyalanmaz**, düzenek sıfırdan yazılır.

Kararlar (2026-12-06, Opus):
- **Sunucu:** ayrı konsol projesi `tools/bench/BenchServer` (Kestrel, `net10.0`, sln'de; `-warnaserror` kapsamında). İçerik deterministik (mevcut `DeterministicContent` dosyası `Compile Include` ile bağlanır, kopyalanmaz); SHA-256 sunucu açılışında hesaplanıp `/_meta` ile verilir. Senaryolar `tools/bench/scenarios.json`'da. **Her senaryo kendi portunda** (taban port + sıra) → TCP düzeyi kurallar senaryoya özgü.
- **URL biçimi:** `/s/{senaryo}/{runId}/{dosyaAdı}`. Her tur ayrı `runId` → IDM'in yinelenen bağlantı uyarısı çıkmaz, sayaçlar tur başına ayrılır. İmzalı senaryoda giriş `/sign/{senaryo}/{runId}/{ad}` → 302 → `/s/...?...&exp=&sig=` (HMAC); süresi geçince 403.
- **Sayaçlar** (`GET /_stats?run=`): istek sayısı, farklı TCP bağlantısı (Kestrel ConnectionId), 200/206/429/403/kesilen yanıt sayısı, en yüksek eşzamanlı istek, gönderilen bayt (gönderilen/dosya = fazla indirme oranı), ilk isteğin ve ilk/son gövde baytının zaman damgası (Unix ms, UTC).
- **Kurallar bağlantıya (TCP, Kestrel ConnectionId, açılış sırası) bağlıdır, isteğe değil:** bağlantı başına hız, "her k. bağlantı yavaş", "her k. bağlantı N bayttan sonra kesilir". (Work-stealing çok istek açtığı için istek başı kural BoltFetch'i haksız cezalandırırdı.) Kesilen bağlantı TCP düzeyinde kapatılır.
- **En fazla N:** `429` varyantı = eşzamanlı uçuştaki HTTP isteği > N → 429 + Retry-After (gerçek sunucular gibi); `reject` varyantı = açık TCP bağlantısı > N → Kestrel bağlantı ara katmanında yeni bağlantı HTTP'ye ulaşmadan kapatılır (gerçek bağlantı reddi). **Gecikme** = her isteğin yanıt başlığından önce sabit bekleme (RTT yaklaşığı; tam RTT simülasyonu değil).
- **Masaüstü BoltFetch:** `--add URL --start`; klasör/bağlantı sayısı `settings.json`'dan. Düzenek `%LOCALAPPDATA%\BoltFetch`'i yedekler, test ayarını yazar, sonunda **birebir geri yükler**. BoltFetch masaüstü zaten çalışıyorsa düzenek masaüstü istemcisini atlar (kullanıcı oturumuna dokunulmaz).
- **IDM:** `IDMan.exe /d URL /p DIR /f NAME /n`. Bağlantı sayısı registry'de açık değerle yok (IDM varsayılanı 8) → (b) eşit konfigürasyon **8** seçildi, IDM ayarına dokunulmaz; gerçek eşzamanlılık sunucu sayacıyla doğrulanır. IDM kuyruğu `HKCU\Software\DownloadManager\<n>` alt anahtarları + `%APPDATA%\IDM\DwnlData`: test öncesi anlık görüntü, sonunda yalnız **yeni** girdiler silinir, değişen üst düzey değerler geri yazılır, IDM önceden çalışmıyorsa kapatılır. IDM'in tamamlanma diyaloğu çıkarsa betik pencereyi mesajla kapatır (fare/klavye yok).
- **MDM:** kurulumu kullanıcı yapar; yol `-MdmPath` ile. Yoksa atlanır.
- **Ölçüm:** uçtan uca = komut → hedef adda tam boyutlu dosya (10 ms yoklama). Ek: başlangıç gecikmesi = sunucudaki ilk istek − komut zamanı; aktarım = son bayt − ilk bayt (sunucu damgası, aynı saat). Sıra tur başına döndürülür, 1 ısınma turu atılır, ≥5–7 tur; medyan + IQR; SHA-256 tutmazsa tur **başarısız**. Konfigürasyonlar: (a) herkes varsayılanında (CLI 8, masaüstü 4, IDM 8), (b) herkes 8.
- **Gerçek internet** (100 Mbit hat): OVH 100 MB + bir GitHub release; hat sınırına dayanır, yalnız uçtan uca; ayrı tabloda, varsayılan kapalı (`-Internet`).

### Faz 14a — Bench sunucusu + senaryolar ✅
- Senaryo ayarları: boyut, Range desteği, bağlantı başına hız, toplam hız (paylaşılan kova), gecikme ms, en fazla N + aşımda `429` (istek) ya da `reject` (TCP), yavaş bağlantı (her k. bağlantı X B/s), kesme (her k. bağlantı N bayttan sonra kapanır), imzalı URL TTL.
- Senaryolar (14): `big1g` (1 GiB sınırsız) · `perconn2m` (100 MiB, bağlantı başı 2 MB/s) · `lat150` (100 MiB, 150 ms + bağlantı başı 4 MB/s) · `slow1of3` (32 MiB, 3 bağlantıdan biri 128 KB/s) · `max2` (50 MiB, en fazla 2 TCP, aşımda reject) · `drop2m` (50 MiB, her 2. bağlantı 2 MiB sonra kesilir) · `tiny` (256 KiB) · `gofile5` (100 MiB, en fazla 5 istek, aşımda 429, bağlantı başı 2,5 MB/s) · `fast32` (512 MiB, bağlantı başı 10 MB/s, en fazla 32 istek/429) · `norange` (100 MiB, Range yok, 4 MB/s) · `line100` (100 MiB, toplam 12,5 MB/s — kullanıcının hattı) · `signed` (100 MiB, bağlantı başı 2 MB/s, TTL 5 sn) · `max5reject` (100 MiB, en fazla 5 TCP, aşımda reject) · `pause` (100 MiB, bağlantı başı 2 MB/s; duraklat/devam senaryosu — yalnız BoltFetch CLI).
- İçerik hızı: `big1g`/`fast32`'de sunucu darboğaz olmamalı — deterministik içerik ≥ 2 GB/s üretilemiyorsa bellekte bir kez üretilip oradan sunulur.
- Kontrol uçları (ayrı yönetim portu): `/_meta` (senaryolar, port, boyut, sha256), `/_stats?run=`, `/_health`. Yalnız 127.0.0.1'e bağlanır. Başlangıç: `dotnet run -c Release --project tools/bench/BenchServer -- --port 18080`.
- **Testler** (`tests/BoltFetch.Tests/Bench/`): her senaryo kuralı için kısa birim/entegrasyon testi (Range 206 içeriği doğru, 429/abort sınırı, kesme baytı, yavaş istek seçimi, imza süresi dolunca 403, sayaçlar). Küçük boyutlarla, hızlı.
- **Kabul:** build `-warnaserror` 0 uyarı; 618 + yeni testler yeşil; sunucu elle başlatılıp `curl` ile her senaryo 1 kez çekilir, SHA-256 `/_meta` ile eşit (norange/drop hariç kurala uygun davranış).

- (14a sonuçları, 2026-12-06) `tools/bench/BenchServer` (Kestrel, tek host, senaryo i → port taban+i, yönetim taban−1), `tools/bench/scenarios.json` (14 senaryo; hızlar ondalık MB/s, boyutlar MiB). İçerik bir kez belleğe (DeterministicContent tek iş parçacığında 482 MB/s idi; 1 GiB dolum+SHA 1,3 sn), kopyasız sunum. Bağlantı sırası kabul edilen her TCP bağlantısında artar (reddedilenler dahil). Kesme: N baytta flush + 20 ms + RST. Reject: Kestrel bağlantı ara katmanında `Abort`. `maxConcurrentRequests` 429 alan istekleri de sayar (servis edilen eşzamanlılık için 200/206 + bağlantı sayısına bakılır). Hazır olunca stdout `READY`. 632/632 test (+15), 0 uyarı; 14 senaryo curl ile SHA-256 eşit, 429/reject/drop/signed davranışı doğrulandı. Test csproj'ta `CS0436` bastırıldı (DeterministicContent iki assembly'de).

### Faz 14b — İstemci sürücüleri + ölçüm ✅
- **Ayrıntılar 14b başında Opus'un IDM duman testine göre kesinleşir** (diyaloglar, DwnlData → /p kopyası, alt anahtarın ne zaman yazıldığı, IDM açıkken silinen alt anahtarın kapanışta geri yazılıp yazılmadığı → gerekirse temizlik IDM kapatıldıktan sonra).
- Adalet: IDM ilk turdan sonra bellekte kalır; masaüstü BoltFetch de ısınma turundan önce test ayarıyla **bir kez** başlatılır, turlar ikinci bir `--add URL --start` süreciyle (pipe devri) ölçülür; turlar arasında iki uygulama da açık kalır.
- Bitiş ölçütü: hedef adda tam boyut **ve** dosya `FileShare.None` ile açılabiliyor (önceden ayırma yapan istemciler için); hash süre durduktan sonra.
- `tools/bench/Run-Bench.ps1` (PowerShell 5.1 uyumlu): `-Rounds 7 -Warmup 1 -Clients BoltFetchCli,BoltFetchDesktop,IDM,MDM -Scenarios all -Configs default,equal8 -MdmPath ... -Internet -OutDir`. Sunucuyu kendisi başlatır/durdurur. Geçici klasör `%TEMP%\boltfetch-bench\<zaman>`; sonunda silinir (ham sonuçlar `docs/bench/results/*.csv|json`'a kopyalanır).
- İstemci sürücüleri (`tools/bench/clients/*.ps1` ya da tek modül): BoltFetch CLI (`publish\cli\boltfetch.exe download URL -o DIR -c N --quiet`), masaüstü (`publish\desktop\BoltFetch.exe --add URL --start`, ayar yedek/geri yükleme), IDM (yol registry `ExePath` → Program Files), MDM (aynı bayraklar). Her tur sonunda istemci durumu temizlenir; süre aşımı (senaryo başına) → tur başarısız.
- `pause` senaryosu: CLI başlat → %40'ta süreç sonlandır → `resume` → toplam süre + fazla indirilen bayt.
- Çıktı: tur başına satır (istemci, konfig, senaryo, tur, uçtan uca ms, başlangıç ms, aktarım ms, MB/s, sha ok, istek, TCP bağlantı, en yüksek eşzamanlılık, 429/403/abort, gönderilen/dosya); özet tablo (medyan, IQR, Mann-Whitney U ile BoltFetch CLI vs IDM p değeri — basit uygulama, kütüphane yok).
- Temizlik: IDM kuyruğu/registry (yukarıdaki karar), BoltFetch `%LOCALAPPDATA%` geri yükleme, geçici dosyalar. Betik iptalde de (`try/finally`) temizler.
- **Kabul:** `-Rounds 1 -Warmup 0 -Scenarios tiny,perconn2m` kuru deneme BoltFetch CLI + IDM ile hatasız; temizlik sonrası IDM alt anahtar listesi ve `%LOCALAPPDATA%\BoltFetch` test öncesiyle aynı; 618+ test yeşil.

- (14b sonuçları, 2026-12-06; 1 revize turu) `tools/bench/Run-Bench.ps1` + `Summarize-Bench.ps1` + `lib/` (Common, Clients, Stats, Verify) + README. İstemciler: BoltFetchCli, BoltFetchDesktop (tek açılış + `--add` pipe devri; `%LOCALAPPDATA%\BoltFetch` + Run değeri yedek/hash'li geri yükleme), IDM (`/onboot` sonra `/d … /n`; tamamlanma + deneme sürümü pencereleri WM_CLOSE, `nagClosed` sütunu; yeni alt anahtar/değer silme + `reg import` + appdata/DwnlData geri yükleme), MdmCli (`get -o -c`), MdmApp (`/d /p /f /n`, veri `%APPDATA%\misterdownloadmanager`; bağlantı sayısı ayarlanamadığı için yalnız default konfig). `-VerifyCleanup` 8 kategori önce/sonra (kuru denemelerde hepsi aynı); geri yükleme doğrulanamazsa yedekler silinmez, çıkış 4. Kuru deneme (n=1): perconn2m default CLI 6,7 sn · masaüstü(4) 13,9 · IDM 8,2–8,7 · MdmCli 6,7 · MdmApp 6,7. IDM perconn2m'de 9 bağlantı kullandı. İnternet: OVH bu makinede indirmeyi kesiyor → Hetzner + GitHub. **Olay:** geliştirme sırasında sert öldürülen bir koşuda IDM alt anahtarları silinip yeniden içe aktarıldı, çok satırlı `CstmHdrs` değerleri kayboldu → oturum başı yedekten geri kuruldu, registry diff 0; `%APPDATA%\IDM` üç .dat dosyası Opus'un yedeğinden geri yüklendi. Normal yol yalnız yeni alt anahtarları siler.

### Faz 14c — Çalıştırma + rapor ✅
- 3 turla kuru deneme → tam çalıştırma (5–7 tur; süre önceden kullanıcıya bildirilir). `docs/bench/RAPOR.md`: yöntem, makine (CPU/RAM/OS/.NET/IDM sürümü), senaryo tablosu, sonuç tabloları (a/b), sunucu sayaçları, gerçek internet (hat sınırı notu), sınırlamalar (loopback, gecikme yaklaşığı, abort ≠ TCP reddi, IDM deneme sürümü), BoltFetch'in geride kaldığı senaryolar için kök neden tahmini. Faz 15 önerileri PLAN.md'ye (uygulanmaz).


- (14c sonuçları, 2026-12-06) Rapor: `docs/bench/RAPOR.md`. Koşular: `full-20261206-115126` (5 istemci; IDM satırları geçersiz), `idm-20261206-165054` (CLI+IDM, a/b), `inet-20261206-173205` (internet). İlk koşuda IDM deneme penceresi ("X gününüz kaldı, kayıt?" Evet/Hayır, başlık `Internet Download Manager 6.43`) tanınmadığı için IDM hiç istek atmadı → betiğe `Close-IdmNag` (bekleme döngüsünde, `WM_COMMAND IDNO`) eklendi; Hetzner HEAD'e yanıt vermediği için `Get-HttpLength` ranged GET'e düşer + User-Agent. Motor kodu değişmedi. Tüm koşularda temizlik doğrulaması TUMU AYNI. Özet (aralıklar örtüşüyorsa ya da fark <%10 ise belirsiz sayıldı): CLI, IDM'e karşı `default`'ta 13 senaryonun 7'sinde, `equal8`'de 9'unda önde; `slow1of3`'te ~2× geride, `max2`'de kararsız (default'ta geride, equal8'de önde). MDM'e karşı çoğu senaryo eşit; `slow1of3` (18–32×) ve `max2` (1,8–2,6×) geride. Masaüstü (4 bağlantı) bağlantı başı sınırlı sunucuda 8 bağlantıya göre ~1,8× yavaş.

## Faz 15 önerileri (ölçüme dayalı; Faz 14'te uygulanmadı)
1. **Yavaş bağlantıdan kurtulma (en büyük gerilik).** `slow1of3`: CLI 8,3 sn, IDM 3,6, MDM 0,22 sn. Bir bağlantının hızı diğerlerinin medyanının ~%20'sinin altına düşer ve kalan parçası büyükse, o parçayı yeniden böl ve boştaki hızlı bağlantıya ver. Uçtaki son parçalarda yavaş parçayı ikinci bir bağlantıyla yarıştır, ilk biten kazanır. MDM'in fazla indirme oranı 1,13–1,15 bu stratejinin bedelini gösteriyor; tavan olarak ≤%15 konmalı. Kabul: `slow1of3` ≤ 1 sn, diğer senaryolarda fazla indirme ≤ 1,02.
2. **Masaüstü varsayılan bağlantı 4 → 8.** perconn2m/signed/fast32'de 4 bağlantı 13,5–13,9 sn, 8 bağlantı 7,3–7,7 sn sürüyor; IDM 7,8. Hetzner'deki 429 riski (Faz 12b) için 3. madde ile birlikte gelmeli.
3. **Sunucu sınırına uyum.** 429 sonrası düşür/kademeli artır zaten var (`ConcurrencyController`). Yeni iş: ilk HTTP yanıtından önce kapanan bağlantıları (TCP reddi) hangi koşulda bu mekanizmaya bağlayacağımız; reddedilen bağlantıyı aynı hızla yeniden açma. `max2`'de CLI 27 HTTP isteği (ret medyanı 12) ile 0,84 sn sürüyor; MDM 8–11 istek (ret 14) ile 0,23–0,32 sn. Darboğaz ret sayısı değil fazla istek; önce kapanma/ilk yanıt/Range/yeniden deneme zamanları loglanmalı. Hetzner'deki `-c 8` 429'unun aynı kökten gelip gelmediği açık; düzeltme sonrası ayrıca denenmeli. Kabul: `max2` ≤ 0,4 sn, `gofile5` 429 sayısı düşük kalır.
4. **(Düşük öncelik) Kesilen bağlantıda hızlı yeniden deneme.** `drop2m` default: CLI 0,28 (0,23–0,39), MDM CLI 0,18 (0,15–0,24); aralıklar örtüşüyor → belirsiz. Önce 1 ve 3'ün etkisi ölçülsün.
5. **Masaüstü başlangıç yükü.** `tiny`: masaüstü 0,38 sn, CLI 0,08 sn. Süreç başlatma + pipe devrinden ~0,3 sn geliyor. Tarayıcı yakalama yolu zaten açık uygulamaya pipe ile gelir; ölçüm `--add` yardımcı süreci için. Önce `--add` yolunda gereksiz başlatma işlerini profille.
6. **Ölçüm düzeneği:** bench'e tur arasında güvenli durdurma (durdurma dosyası) ve internet senaryosu için ön kontrol (kısa ranged GET hız testi; kısıtlıysa atla) ekle. Gerçek internet sonuçları tek ve kısıtlayan sunucuyla kıyas için kullanılmadı.
7. **(Belirsiz, araştırma) `big1g` loopback:** full koşusunda CLI 1,55 (1,46–5,71) vs masaüstü-4/MDM 1,22–1,26; equal8'de fark yok. Önce disk yazımı/bağlantı sayısı profillensin, kanıt güçlenmeden değişiklik yapılmasın.

---

## Faz 15 — Motor: yavaş bağlantı kuyruğu ve bağlantı sınırı ✅ (15c kısmen)
Dayanak: `docs/bench/DEGERLENDIRME.md`. Plan, Opus taslağı (`docs/bench/FAZ15-TASLAK.md`) ve Codex incelemesiyle birlikte hazırlandı.

**Başarı ölçütü:** MDM CLI'ye karşı belirgin geride kalınan `slow1of3` ve `max2`'de farkı azaltmak; IDM'e karşı kazanımları korumak.

**İş bölümü:** Ana oturum (Opus) planlar, inceler ve commit atar; yan Opus oturumu açılmaz. Codex commit atmaz. Brief'ler `docs/briefs/` altına yazılır.

| alt adım | uygulayıcı | inceleyen |
|---|---|---|
| 15a trace | Sonnet (`uygulayici`) | Codex (salt okuma) |
| 15a2 bench (15a ile paralel; yalnız `tools/bench/`) | Codex (`workspace-write`) | Opus |
| 15b yavaş kuyruk | Sonnet | Codex + Opus |
| 15c bağlantı sınırı | Codex | Opus (gerekirse Sonnet) |
| 15d/15e ölçüm + analiz | Codex | Opus |

**Ortak ölçüm protokolü (tüm alt adımlar):**
- Eski ve yeni CLI aynı oturumda, eşleştirilmiş ve dönüşümlü koşulur. Kayıt (trace) kapalıdır. 1 ısınma ve 5 tur yapılır; değer uçtan uca medyandır.
- `default` ve `equal8` ayrı raporlanır.
- Her turda SHA-256 doğrulaması ve başarı şartı aranır.
- Gerileme toleransı: 1 sn ve üstü senaryolarda %5; 1 sn altındakilerde en fazla 50 ms ya da %15, hangisi büyükse.
- HTTP istekleri ve TCP retleri ayrı sayılır.
- Fazladan indirme = `bytesSent / dosyaBoyutu − 1`, başlangıca göre yüzde puan olarak verilir.
- Gerileme matrisi: `perconn2m`, `lat150`, `signed`, `fast32`, `drop2m`, `max5reject`, `gofile5`, `tiny`, `big1g`, `norange`, `line100` ve `pause` (kesinti sonrası bütünlük dahil).

### 15a — Teşhis kaydı (davranış değişmez) ✅ onaylandı (`408dfa6`, teşhis: `docs/bench/FAZ15-TESHIS.md`)
- İsteğe bağlı JSONL olay kaydı: CLI `--trace dosya`, kapalıyken maliyetsiz.
  - Zaman damgası monoton; her olayda worker, segment ve deneme kimliği bulunur.
  - Olaylar: bağlantı açma, HTTP başlıkları, ilk gövde baytı, kapanma ve nedeni, Range, yuva bekleme, retry beklemesi, bölme kararı (kurban parça, kalan bayt, eşik, yavaş işareti), watchdog kararı ve hız.
  - İmzalı URL sorgusu ve kimlik bilgileri kayda **yazılmaz**.
- Önce sunucu sayaçları ve zaman çizelgesi kullanılır; eksik kalan noktalar trace ile kapatılır.
- `slow1of3`, `max2` ve kontrol olarak `max2 -c 2` kayıtla koşulur. Sonuç `docs/bench/FAZ15-TESHIS.md`'ye yazılır:
  - son bölme kararı nerede durdu;
  - 27 isteğin kaçı yeni Range, kaçı tekrar;
  - `-c 2` ile ne kadar kazanılıyor.
- **Kabul:** kayıt kapalıyken eşleştirilmiş koşuda gerileme yok; testler geçiyor; teşhis belgesi hipotezleri doğruluyor ya da çürütüyor.

### 15a2 — Bench düzeneği (ayrı commit) ✅ onaylandı (`375735f`)
- Turlar arasında güvenli durdurma (durdurma dosyası).
- İnternet ön kontrolü: kısa bir ranged GET.
  - Not: tek başarılı GET, sekiz bağlantıdaki 429'u sınamaz. Ön kontrol yalnızca açıkça kısıtlanmış sunucuyu atlamak içindir.

### 15b — Yavaş bağlantı kuyruğu (`slow1of3`) ✅ onaylandı (adım 1+2 yeterli; sonuç: `docs/bench/FAZ15B.md`)
Kademeli ilerlenir; bir adım hedefi tutturursa sonrakine geçilmez.
1. **Testler önce:** bölme sırasında eşzamanlı okuma/yazma, ve süreç öldürülüp devam ettirilirken journal tutarlılığı.
2. **Yalnız dinamik bölmede son parça eşiğini düşür:**
   - Boşta worker varsa ve kurban parçanın tahmini bitiş süresi "yeni istek gecikmesi + devralınacak bayt / hızlı hız" toplamından belirgin uzunsa ~64 KiB'a kadar böl.
   - `MinSplitBytes` ilk parça sayısını da belirlediği için ilk bölmeye ve `FromSnapshot`'a dokunulmaz.
   - Simetrik yarıya bölme korunur. Hız sınırlayıcı (`_maxSpeedActive`) istisnası korunur.
3. **Hâlâ hedef dışındaysa kuyruk algılama ve asimetrik bölme:**
   - Watchdog'a süre damgalı, ayrı bir "son hızlı örnek" eklenir; bitmiş worker'ın hız geçmişi silindiği için gerekli.
   - Kuyrukta `SlowRuleMinWorkers` şartı ve 5 sn'lik süre gevşetilir.
   - Yavaş kurban yalnız ~0,5 sn'de bitirebileceği kadarını tutar.
4. **Range yarıştırma ayrı bir karar noktasıdır;** uygulanmadan önce kullanıcıya sorulur.
   - Tek yazar kuralı kaybedenin tampon boşaltmasını da kapsar: worker iptal yolunda tamponu diske yazıyor.
   - Fazladan indirme en fazla 15 yüzde puan.
- **Kabul:**
  - `slow1of3` CLI medyanı ≤ 1 sn (default ve equal8).
  - Gerileme matrisinde tolerans aşılmıyor.
  - Fazladan indirme diğer senaryolarda en fazla +2 yüzde puan.
  - Birim testleri yazıldı.

### 15c — HTTP öncesi kapanan bağlantılar (`max2`) ✅ kısmen (süre ~2×; istek hedefi tutmadı; sonuç: `docs/bench/FAZ15C.md`)
- 15a'daki `-c 2` sonucuna göre: kazancın ne kadarı bağlantı sınırından geliyor?
- **Sinyal:** aynı uçta tekrarlanan, HTTP yanıtından önce kapanma, ama yalnızca yakın zamanda doğrulanmış ilerleme varken. İlk ret, diğer bağlantıların ilk baytından önce gelebilir.
- **Tepki:** kalıcı bir sınır değil, süreli düşüş ve tek yoklama.
  - Düşen worker üstel beklemede yuva tutmaz, sırada bekler.
  - Düşürme eldeki yuvaları ve havuzdaki TCP bağlantılarını kapatmıyor; bu bilinçli olarak ele alınır.
- **Regresyon testleri:** tekil reset, tüm bağlantıların kesilmesi, 429 `Retry-After`.
- **Kabul:**
  - `max2` CLI medyanı ≤ 0,4 sn ve istek medyanı ≤ 12 (default ve equal8 ayrı).
  - `drop2m`, `max5reject` ve `gofile5`'te gerileme yok.
  - Hetzner `-c 8` 429 sorunu ayrı bir el denemesiyle kontrol edilir.

### 15d — Masaüstü varsayılanı (motor adımlarından sonra) ✅ (A `a013d13`, B `aeb4993`, bench `a55fab4`; karar tablosu `DEGERLENDIRME.md`)
- 4 ve 8 bağlantı aynı oturumda dönüşümlü koşulur.
- İkinci indirme, birincisi başladıktan sonra aynı sunucuya eklenir. Raporlanır: ikincinin ilk bayta kadar bekleme süresi, iki işin toplam bitiş süresi ve 429 sayısı.
- 8'e geçmek ile host bütçesinde adil paylaşım iki **ayrı** değişiklik; ayrı commit'lerle yapılır.
- **Kabul:** karar tablosu `DEGERLENDIRME.md`'de; değişiklik yapıldıysa testleri yazıldı.

### 15e — Yeniden ölçüm ve rapor eki ✅ (`RAPOR.md` "Faz 15 sonrası" eki)
- Bütün matris (hedef senaryolar + gerileme matrisi) koşulur: BoltFetch CLI, masaüstü, MDM CLI ve IDM aynı koşuda.
- `RAPOR.md`'ye "Faz 15 sonrası" eki eklenir: önce/sonra tablosu.
- IDM ve MDM ayar koruma ve geri yükleme kuralları aynen geçerli.

**Kapsam dışı (sonraya):** `--add` açılış profili, `drop2m` ince ayarı, `big1g` araştırması, çoklu ayna.

## Faz 16 — Masaüstü: indirme bitti penceresi ve kategori klasörleri (planlandı; Faz 15'ten sonra)
Kullanıcı isteği (2026-12-07). IDM/MDM'deki iki davranış. Kod kopyalanmaz; davranış sıfırdan tasarlanır.

### 16a — "İndirme tamamlandı" penceresi ✅
- Bir indirme başarıyla bitince küçük, odak çalmayan bir pencere açılır: dosya adı, boyut, konum, süre ve ortalama hız.
  - Düğmeler: **Aç**, **Klasörü aç** (Explorer'da dosya seçili) ve **Kapat**.
  - "Bir daha gösterme" kutusu ayara bağlanır. Ayar: `ShowCompletionDialog`, varsayılan açık.
  - Mevcut tepsi balonu kalır; ikisi ayrı ayrı açılıp kapatılabilir.
- Aynı anda birden çok indirme biterse pencereler üst üste yığılmaz (tek pencere + sıra ya da kısa liste).
  - Tam ekran/oyun modunda (Windows "Rahatsız etmeyin") pencere açılmaz, balon yeterli.
- Hatalı biten indirme pencere açmaz; mevcut hata gösterimi devam eder.
- Pencere yalnız "Aç" düğmesiyle dosya çalıştırır. Kullanıcı açık tıklamadan hiçbir şey çalıştırılmaz.
- **Kabul:**
  - ViewModel ve ayar testleri yazılır.
  - Elle kontrol listesine madde eklenir.
  - Ekran görüntüsüyle %100 ve %150 ölçekte kontrol edilir.

### 16b — Kategoriye göre klasörleme ✅
- Varsayılan klasörün (ör. `İndirilenler`) altında kategori alt klasörleri: **Compressed, Documents, Music, Programs, Video, General** (diğer her şey).
  - Uzantı listeleri varsayılan olarak gelir. Örnekler:
    - Compressed: zip, rar, 7z, tar, gz
    - Programs: exe, msi, msix, apk
    - Video: mp4, mkv, avi, mov, webm
    - Music: mp3, flac, wav, m4a, ogg
    - Documents: pdf, doc(x), xls(x), ppt(x), txt, epub
- Ayar: "Kategorilere göre klasörle" (varsayılan açık); kategori adları ve uzantılar Ayarlar'da düzenlenebilir.
- Hedef klasör, dosya adı belirlenince (probe sonrası, `Content-Disposition` dahil) seçilir. Kullanıcı Ekle penceresinde klasörü elle değiştirdiyse kategori uygulanmaz.
- CLI'de varsayılan davranış değişmez (`-o` ne diyorsa o). İsteğe bağlı `--categorize` sonraya.
- Kategori klasörü gerekince oluşturulur. Yol güvenliği mevcut kurallarla aynıdır: hedef, kök klasörün dışına çıkmaz.
- **Kabul:**
  - Core'da kategori eşleme ve yol testleri yazılır.
  - Ayar kalıcılığı test edilir.
  - Masaüstünde Ekle penceresi önerilen klasörü gösterir.

## Faz 17 — Kalan motor farkları (analiz: `docs/bench/ANALIZ-FAZ15-SONRASI.md`) — ✅ Tamamlandı (2026-12-08)

Sıra trace + Codex + danışman görüşüyle uzlaştırıldı. Her adım eşleştirilmiş 1+5 tur; tolerans ≥1 sn %5, <1 sn max(50 ms, %15); gerileme matrisi perconn2m, signed, fast32, big1g, lat150, tiny, max5reject, drop2m.

### 17a — 429'da sınırı gözlenen kapasiteye indir — ✅ (kısmi kabul)
- Brief: `docs/briefs/17a.md` (Codex). **Kabul:** gofile5 CLI medyan ≤ 8,8 sn (şu an 9,26; MDM uyg. 8,61); trace'te sınır 5; 429 testleri geçer; gerileme matrisi tolerans içinde.
- **Sonuç:** Codex, 1 revize (gerçek gofile5'te 429'lar 206'dan önce geliyor → gözlem = akan + başlık bekleyen; onaylanmamış düşüşte taban = dalga başı sınırının yarısı, yani saf kotada eski yarılamadan agresif değil). Trace: 8 → 7 → 6 → 5, `floored: false`. 741/741 test. Eşleştirilmiş 1+5 (`results/17a-20261207-124400`): gofile5 9,28 → **8,95** (hedef 8,8 tutmadı), max5reject 0,34 → 0,26, drop2m 0,39 → 0,29, diğerleri aynı. max2 ilk koşuda 0,35 → 0,99 çıktı; 12 turluk tekrar (`max2check-*`) 0,52 ↔ 0,53, p 0,89 → üstel bekleme gürültüsü. **Kalan fark:** 429 alan worker'lar `Retry-After` sonrası yuva sırasında parçalarını 4–7 sn rehin tutuyor (17b sorunu, 429 yolunda) → gofile5 ≤ 8,8 kabulü 17b'ye taşındı.

### 17b — Kapasite sinyalinde bekleyen worker parçayı bıraksın
- Sessiz sınır / 429 kapasite sinyalinde worker üstel bekleme yerine parçayı havuza (`SegmentManager.ReturnToPending`) verip yuva sırasına girer; parça birleştirme yok. Brief: `docs/briefs/17b.md` (Sonnet yazar, Codex inceler). **Kabul:** max2 CLI medyan ≤ 0,25 sn, masaüstü max2 ≤ 0,51 sn, gofile5 CLI ≤ 8,8 sn.
- **Sonuç — ✅ (kısmi):** Sonnet, 1 revize (Codex inceleme: sayaçlar parçayla taşınır, `segment_return` önce yazılır, testler olay sırasına bağlı). 747/747 test. Eşleştirilmiş (`results/17b-r1-*`, baseline-16): max2 0,42 → **0,26** (aralık 0,25–0,26), masaüstü max2 **0,42**, max5reject 0,40 → 0,29, gofile5 9,28 → **8,93** (ilk koşu `17b-2*` 8,69); masaüstü gofile5 8,77; diğerleri tolerans içinde. gofile5 iki tepeli: 3–4 adet 429 olan turlar ~8,63, 5 adet 429 olanlar ~8,95 → ilk dalgadan sonra gelen 2 ek 429 (bağlantı kapanışı/yeniden istek yarışı) ~0,3 sn yiyor; 17c/17e'de bakılacak. Açık: sayaç taşıma için deterministik test yok (mock'ta "segmenti N kez düşür" seçeneği gerekir). Bench: masaüstü ayarında `CategorizeDownloads: false` (`1b735c9`).

### 17d — Masaüstü ekleme yolu
- Önce ölç: güncel `--add` ve NativeHost → pipe (uygulama açık/kapalı). Fark sürüyorsa WPF yüklenmeden pipe'a gönderen hızlı yol.
- **Ölçüm (2026-12-07, `tools/bench/Measure-AddPath.ps1`, Codex; `results/addpath-20261207-151302-*`, 20 tur medyan, komut → ilk HTTP isteği):** NativeHost → pipe (gerçek tarayıcı yolu, uygulama açık) **37 ms**; CLI 49; MDM `/d` 38; masaüstü `--add` uygulama açık **171 ms** (boş ikinci süreç ömrü 158 ms → fark neredeyse tamamen WPF exe'sinin süreç + çalışma zamanı açılışı; pipe + uygulamada işleme ~14 ms); masaüstü `--add` uygulama kapalı (soğuk) **757 ms**. Sonuç: tarayıcı yolu zaten en hızlı; `--add` farkı (~120 ms) yalnız betik/bench yolunda; gerçek kullanıcıda kalan büyük gecikme soğuk açılış. Soğuk NativeHost yolu (tarayıcıdan tık, uygulama kapalı) ölçülmedi.
- **17d2 — soğuk açılış ✅** (kullanıcı kararı; brief `docs/briefs/17d2.md`, Sonnet, 1 revize, inceleme Codex). Kökler: NativeHost uygulama kapalıyken önce 500 ms bağlantı zaman aşımını bekliyordu; istek pencere çizildikten sonra işleniyordu; JIT. Değişiklik: NativeHost pipe yoksa (`WaitNamedPipe` denetimi) hemen başlatır, 20 ms yoklama, monotonik 10 sn pencere; `App` `Start=true` isteklerini pencere gösterilmeden işler (`Show` Background önceliğe ertelendi, `Start=false` `Loaded` sonrası); `PublishReadyToRun=true` (exe ~155 MB). 754/754 test. Ölçüm (→ ilk GET, medyan; `addpath-20261207-162719`/`-163940`): **native-cold 1282 → 518/532 ms**, **desktop-cold 720 → 446/475 ms**, sıcak yollar aynı (native-warm 44, desktop-warm 159–173). Masaüstü bench (`17d2-desk-*`): tiny 0,20 sn (RAPOR'da 0,35), gofile5 8,72, perconn2m 6,76, max2 0,53 (aralık 0,34–1,15, gürültülü; 17b'de 0,42). **Kalan:** pipe → ilk GET ~285 ms; revize 1'deki `Show` ertelemesi bunu düşürmedi → büyük olasılıkla `new MainWindow` (XAML) + viewmodel kurulumu motordan önce; motoru pencere oluşturulmadan başlatmak ayrı adım (17d3 adayı). **Elle doğrulanacak:** normal açılış, `--minimized` tepsili/tepsisiz, uygulama kapalıyken tarayıcıdan "Ekle penceresi" (Start=false) isteği.

### 17c — Yavaş kuyruk devri ve kopmada hızlı yeniden deneme
- Boşta worker varken yavaş parçanın kalanını hızlı bağlantıya devret/yarıştır; kopmada ilk yeniden deneme beklemesiz. **Kabul:** slow1of3 CLI ≤ 0,4 sn, drop2m ≤ 0,25 sn, fazla aktarım ≤ 1,25.
- **Sonuç — ✅:** Sonnet, 2 revize (1: Codex — devralma kanıtı ≥ 2 örnek + duraklamasız hız, boşta 25 ms yoklama yalnız karar değişebilecekken, `drop_fast` seri başına bir kez ve stall/Retry-After hariç, deterministik testler; 2: Opus ölçümü — kanıt ve pay alt sınırı 16 → 4 KiB, pay = hız × 30 ms). Devralma eşiği kurban/ref ≤ 0,25, ölçüm penceresi 50 ms; yarıştırma gerekmedi. 767/767 test (rev1 sonrası tam koşuda 17a `Immediate_rate_limits_…` bir kez düştü, tek başına 5/5 geçti; yük altı dalgalanma). Eşleştirilmiş (baseline-16, 5 tur, `results/17c-key2-*`): slow1of3 0,92 → **0,25**, drop2m 0,36 → **0,22**, fazla aktarım 1,00. Gerileme (`results/17c-reg-*`): perconn2m/signed/fast32/lat150/tiny aynı, big1g 1,78 vs 1,70 (p=1,0, IQR 0,55; gürültü), max5reject 0,31, max2 0,30, gofile5 8,70; eşit hızlı senaryolarda `tail`/`takeover` = 0.

### 17e — Tam matris yeniden ölçüm + RAPOR güncellemesi — ✅
- `results/final17e-20261208-015815` (5 istemci, default, 1+5), RAPOR.md "Ek: Faz 17 sonrası". IDM her senaryoda geride. CLI 7 senaryoda birinci; slow1of3 0,22, max2 0,24, drop2m 0,17 ile MDM yakalandı. Hâlâ geride: max5reject (CLI 0,28 / masaüstü 0,37 vs MDM uyg. 0,19), tiny (0,09 vs 0,06), masaüstü kısa senaryolarda CLI'dan ~0,1 sn geride (`--add` devri). 17c fazla aktarım 1,00–1,03 (≤ 1,25 ✓). Temizlik: yalnız IDM'in kendi sayaç/liste dosyaları farklı (Faz 15 ekiyle aynı desen). Push yapılmadı.

## Faz 18–21 — Özellik açıkları (IDM'ye göre) — planlandı (2026-12-08)

**Kapsam ve son:** Planlı iş Faz 21'de biter. Aşağıdaki "İsteğe bağlı" maddeler faz değildir; kullanıcı isterse ayrıca açılır.

**İş bölümü (kullanıcı 2026-12-08: "yazılım tarafında Codex'e daha fazla rol"):** Varsayılan yazar **Codex**; brief `docs/briefs/<adım>.md`, Codex commit atmaz, Opus `git diff` inceler + commit atar. **Sonnet** yalnız motor/kuyruk durum makinesine ya da WPF görünüm modeline iç içe dokunan adımlarda yazar; o zaman Codex inceler. Codex yazdığında Opus inceler (gerekirse Sonnet ikinci göz). İki işçi aynı dosyaya aynı anda dokunmaz. Codex arka planda `< /dev/null` ile ya da görünür terminal sekmesinde çalışır.

Genel kabul (her adım): `dotnet build -warnaserror` temiz, tüm testler yeşil, Core'da trim/AOT uyarısı yok, gerileme bench'i (perconn2m, tiny, slow1of3, max2) tolerans içinde.

### Faz 18 — Linki değiştir + kimlik bilgisi ekranı
Not: süresi dolan imzalı URL'nin **otomatik** yenilenmesi zaten var (G2, `UrlRefresher`, `signed` senaryosu geçiyor). Eksik olan **elle** link değiştirme ve masaüstünde kimlik bilgisi girişi (Faz 10 "Sonraya" notları). Gizli veriler zaten `ProtectedSecrets` (DPAPI) ile saklanıyor.
- **18a — Öğenin linkini değiştir** ✅ (Core: Sonnet — kuyruk + journal URL eşleşmesi; WPF diyalog + uzantıdan "yeni link yakala": Codex). Paused/Failed öğede "Adresi değiştir": yeni URL probe edilir; boyut aynı ve (varsa) ETag/Last-Modified uyumluysa journal URL'si güncellenir ve kaldığı yerden devam; uyumsuzsa açık uyarı + "baştan indir" seçeneği. Uzantıda "bu indirmeyi güncelle" modu: sonraki yakalanan aynı adlı/boyutlu indirme seçili öğeye bağlanır. **Kabul:** devam testi (aynı dosya, farklı URL → kalan baytlardan devam, hash eşit), boyut/ETag uyumsuzluğu testi, journal'da eski URL kalmaz.
  - **Sonuç — ✅ (`2a40dd3`):** Core (Sonnet, 1 revize — Codex incelemesi: probe↔uygulama yarışı için `ChangingUrl` bayrağı, `ResumeJournal.Rewrite` tek okuma + atomik yazım, Restart'ta silme doğrulaması, yakalanan cookie'de `Source` köken denetimi): `DownloadManager.ChangeUrlAsync` + `ChangeUrlMode/Status/Result/Credentials`; journal'da Url/FinalUrl/ETag/LastModified/Date/ValidatorKind yeni probe'dan yazılır, `DownloadEngine` değişmedi. Uyum: boyut eşit + yeni URL CanResume + ortak doğrulayıcı eşit; ayna (ETag farklı) → kullanıcı onayıyla `ResumeIgnoringValidators`; boyut/Range uyumsuz → yalnız `Restart` (aynı FinalPath). Farklı kökende eski başlık/cookie taşınmaz. Arayüz + uzantı (Codex, Opus inceledi): `ChangeUrlWindow` (bağlam menüsü/ayrıntı), "Tarayıcıdan yakala" (2 dk, tek seferlik, ad ya da boyut eşleşmesi), uzantı popup'ında tek seferlik "sonraki indirmeyi güncellemek için gönder" (`refresh`/`size` alanları; eşleşen tek öğe yoksa yeni öğe eklenmez). 824/824 test (Phase18a 16 + UI/IPC 41). Gerileme (`results/18a-reg-*`, taban `publish/baseline-18a`): CLI perconn2m 6,65/6,68, tiny 0,09/0,11, slow1of3 0,20/0,20, max2 0,24/0,25 sn — fark yok. Elle kontrol: `docs/kontrol-listesi.md` Faz 18a. Not: NativeHost yeni alanları `Program.cs`'te ön-ayrıştırıp çerçeveyi `NativeHostSession`'a yeniden veriyor (oturum sınıfı dokunulmadı).
- **18b — Kimlik bilgisi ve başlık girişi** ✅ (Codex). Ekle penceresi + öğe düzenlemede kullanıcı adı/parola (Basic), Cookie ve ek başlık alanları; `ReenterCredentials` hatasına düğme. Saklama mevcut `ProtectedSecrets` yolundan. **Kabul:** queue.json'da düz metin yok (test), 401 → diyalog → devam testi, yönlendirmede başlık kuralları değişmez.
  - **Sonuç — ✅ (`54d3aee`):** Codex yazdı, Opus inceledi (revize yok). Core: `GetCredentials` (parola döndürmez) + `UpdateCredentials` (birleştirme; null = değişmez, kullanıcı adı tek başına değişirse Basic parola baytları korunur; proxy korunur; çalışan/ChangingUrl öğede false), `HeaderInput` (token adı, CR/LF/NUL, yönetilen adlar, tekrar, Authorization/Cookie ayrı alanda). Masaüstü: Ekle penceresinde katlanır kimlik bölümü (ön izleme de bu başlıklarla), `CredentialsWindow` (bağlam menüsü, ayrıntı, 401 hata düğmesi; kaydet → yeniden dene/devam). 873/873 test. Motor değişmedi; Codex'in CLI gerileme koşusu farksız. Elle kontrol: `docs/kontrol-listesi.md` Faz 18b.

### Faz 19 — Zamanlayıcı ve bitince eylem (Codex; Desktop tarafı gerekirse Sonnet) — ✅
- Kuyruk için başlama/durma saati + gün seçimi; "kuyruk bitince": hiçbir şey / uygulamadan çık / uyku / bilgisayarı kapat. İndirme sürerken uyku engelleme (`SetThreadExecutionState`; şu an yok).
- Güç eylemleri `IPowerActions` arkasında; testlerde sahte uygulama. **Gerçek kapatma/uyku testlerde ve geliştirmede asla tetiklenmez**; gerçek eylem öncesi iptal edilebilir 60 sn geri sayım penceresi.
- **Kabul:** saat/gün hesap testleri (gece yarısı geçişi, yaz saati), sahte güç eylemiyle uçtan uca test, geri sayım iptali testi.
- **Sonuç — ✅ (`e15b91e`):** Codex yazdı (Core + masaüstü, iki bölüm), Opus inceledi (1 revize: duraklatılan öğe varken "kuyruk bitti" sayılmaz — yoksa durdurma saatindeki `PauseAllAsync` "bitince kapat"ı tetiklerdi; Opus ayrıca `WindowsPowerActions` hatalarını yakalatıp `async void`'i kaldırdı). Gün maskesi başlama gününe; `Stop <= Start` gece yarısını geçer; DST boşluğu → ilk geçerli an, tekrar → ilk geçiş. `QueueScheduler` en geç 1 dk'da bir yeniden hesaplar, kaçırılan geçişlerde yalnız son durumu uygular; durdurma `PauseAllAsync(allowProgressLoss: true)`. Masaüstü: Ayarlar > Zamanlayıcı, ana pencerede "Kuyruk bitince" (Uyku/Kapat seçiliyse uyarı), 60 sn geri sayım (İptal/Esc/kapat; yeni aktif öğe de iptal eder), `SetThreadExecutionState` ile indirme sürerken uyku engeli. Gerçek güç eylemleri hiç çalıştırılmadı (sahte `IPowerActions`). 924/924 test. Elle kontrol: `docs/kontrol-listesi.md` Faz 19.

### Faz 20 — Firefox uzantısı (Codex) — ✅
- Mevcut MV3 uzantısının Firefox uyarlaması (`browser_specific_settings.gecko`; arka plan biçimi — service worker mı `background.scripts` mi — Firefox belgesinden doğrulanacak). `BrowserRegistration`'a `Software\Mozilla\NativeMessagingHosts\...` + `allowed_extensions` manifesti.
- **Kabul:** kayıt testleri, `about:debugging` ile geçici yüklemede tık → indirme. **Kullanıcı işi:** kalıcı kurulum için AMO imzası kullanıcının hesabıyla yapılır.
- **Sonuç — ✅ (`12afb33`):** Codex yazdı, Opus inceledi. MDN: Firefox MV3 `service_worker` desteklemez → ayrı `extension/manifest.firefox.json` (`background.scripts`, gecko id `boltfetch@boltfetch.app`, min 128, `data_collection_permissions: none`); `tools/extension/Package-Firefox.ps1` → `publish/extension-firefox/` + zip (settings.js, background.js başına eklenir). JS `browser || chrome`. NativeHost `BrowserExtension.IsAllowedCaller` (Chrome kökeni ya da Firefox `[manifest yolu, kimlik]`). Kayıt: Mozilla `NativeMessagingHosts` anahtarı + `allowed_extensions` manifesti. **Not:** eski Chrome/Edge kaydı artık `NeedsRepair` görünür → kullanıcı Ayarlar'da bir kez Kaydet'e basmalı (otomatik onarım yok). Firefox bu makinede yok → gerçek tarayıcı denemesi kontrol listesinde.

### Faz 21 — Video/akış yakalama (DRM'siz HLS/DASH) — ✅
- **Kapsam dışı:** DRM'li içerik (Widevine/PlayReady — Netflix, YouTube'daki kiralık/satın alınan filmler vb.).
- **YouTube (kullanıcı kararı 2026-12-08: olsun):** kendi çıkarıcımızı yazmıyoruz (YouTube imza/oynatıcı değişikliklerini sürekli takip etmek gerekir); **yt-dlp** isteğe bağlı dış bileşen olarak kullanılır — ilk kullanımda kullanıcı izniyle indirilir/güncellenir, BoltFetch yalnız format listesi + seçim + ilerleme arayüzü sağlar (21d). Not: YouTube kullanım şartları indirmeyi kısıtlar; kullanım sorumluluğu kullanıcıda.
- **Tasarım kararı (başlamadan):** medya URL'lerini görmek için `webRequest` + geniş site izni gerekir; bugünkü site başına izin modelini değiştirir.
- **21a** uzantıda `.m3u8`/`.mpd` algılama + popup'ta "videoyu indir" listesi (Codex). **21b** Core HLS indirici: playlist çözümleme, varyant seçimi, segmentlerin paralel indirilmesi, standart AES-128 çözme, birleştirme, devam (Codex yazar, Opus + Sonnet inceler). **21c** DASH + ayrı ses/görüntü birleştirme — ffmpeg gerekir; **indirmek kullanıcı iznine bağlı** (Codex).
- **21d** YouTube: uzantıda YouTube sayfasında "videoyu indir" düğmesi → masaüstü yt-dlp ile format listesini alır, seçilen kalite indirilir (ses+görüntü birleştirme ffmpeg ile, 21c'deki izinle). yt-dlp yoksa/eskiyse kullanıcıya sorup indirir/günceller (Codex).
- **21a — ✅ (`729ba80`)** (Codex, Opus inceledi): `optional_permissions: ["webRequest"]` + mevcut isteğe bağlı geniş site izni, popup'taki "Sayfadaki videoları algıla" tıkıyla istenir (zorunlu izin listesi değişmedi). `onResponseStarted` → `.m3u8`/`.mpd` ya da içerik türü; sekme başına ≤ 20 kayıt `storage.session`'da, gezinme/kapanışta silinir, rozet sayısı. Popup listesinden "BoltFetch ile indir" (referer = sekme, ad = sayfa başlığı); DASH düğmesi 21c'ye kadar pasif. Kapatınca izinler geri verilir (geniş site izni cookie aktarımıyla ortak → o da kapanır). `extension/media.js` + Node testleri.
- **21b — ✅ (`1419061` Core + CLI, `4ad49ca` kuyruk/masaüstü)**: Core/CLI Codex (Opus inceledi); kuyruk entegrasyonu Sonnet (Codex incelemesi REVISE 9 madde → 8 alındı, 1 revize). `boltfetch hls`; `MediaKind.Hls` öğesi normal öğe gibi duraklat/devam/sil/kapat-aç; `.hls.json` (OwnerId, URL yerine SHA-256 özeti, `Assembling` + beklenen boyut ile yarıda kalan birleştirme kurtarılır); silmede yalnız kendi parça adları; `Entry.Removing` ile silme↔devam yarışı kapatıldı (genel düzeltme); probe'a `ContentType` (motor davranışı aynı) + uzantıdan `media: "hls"` ipucu; HLS bağlantı payı çalışırken sabit (paralellik değişikliği duraklat/devamla uygulanır), hız sınırı canlı. Hata kodları `Media*`. 983/983 test. Gerileme (`results/21reg-*`, taban baseline-18a): perconn2m 6,63/6,64, tiny 0,10/0,10, slow1of3 0,21/0,22, max2 0,24/0,26 sn. Alınmayan: `OutputSelected` bildirim/kalıcılık sırası (motordaki `OnTargetSelected` ile aynı desen). Açık: `AddAndStart` yolu içerik türüne bakmaz (yalnız `.m3u8` + uzantı ipucu); WPF elle görülmedi.
- **21c Bölüm 1 — (`0f4f7e3`)** (Codex): DASH ayrıştırıcı/indirici, `FfmpegLocator/Muxer` (`ArgumentList`, iptalde süreç ağacı), `FfmpegInstaller` (yalnız onayla; BtbN `latest` zip + aynı sürümün `checksums.sha256` — bu yalnız bozulmaya karşı korur, kaynak ele geçirilmesine karşı değil), `boltfetch dash`. Gerçek ffmpeg indirilmedi/çalıştırılmadı.
- **21c — ✅ (`0f4f7e3` Core, `3cd8b3b` kuyruk/masaüstü)**: Bölüm 2 Sonnet (Codex incelemesi REVISE 6 madde, hepsi alındı). `MediaKind.Dash`; HLS ayrı ses artık ffmpeg ile birleşiyor (ffmpeg yoksa hiç segment istenmez → "ffmpeg'i kur" eylemi). Mux geçici çıktısı öğenin parça dizininde; DASH/HLS checkpoint'lerinde tek sahiplik kuralı (sahipsiz CLI checkpoint'i benimsenmez → `ad (1)`), sıfırlama kesintiye dayanıklı. ffmpeg yolu yalnız tam yol + elle seçilen exe için `-version` doğrulaması. Masaüstü: Ayarlar'da ffmpeg (Gözat / İndir ve kur — onay + ilerleme + iptal), DASH rozeti/kalite; uzantıda DASH düğmesi. 1054/1055 (`SegmentReturnTests.Silent_limit…` tam koşuda yük altında düştü, tek başına 3/3; motor değişmedi). Gerçek ffmpeg çalıştırılmadı (makinede PATH'te WinGet ffmpeg var; testler bulucuyu enjekte ediyor). Elle: kontrol listesi Faz 21c.
- **21d — ✅ (`ed67b82` Core + CLI, `4ae7461` kuyruk/masaüstü/uzantı)**: Bölüm 1 Codex (Opus inceledi; CLI `ytdlp` çökmesi — kullanıcı ekranına hata penceresi düştü — `YtDlpCliTests` ile kapatıldı), Bölüm 2 Sonnet (Codex REVISE 5 → 4 alındı; tamamlanmış öğede `FinalPath` güveni normal indirmeyle aynı modelde bırakıldı). yt-dlp yalnız kullanıcı onayıyla kurulur/güncellenir (GitHub sürümü + `SHA2-256SUMS`; `-U` yok; 60 günden eski → sorulur). Öğe başına hazırlık dizini `.boltfetch-<id>` (reparse point reddi), bitince hedefe `ad (1)` kuralıyla taşınır; `PendingFinalPath` ile taşıma↔Completed arası çökmede yeniden indirme yok; silmede açık yt-dlp ad deseni. Çerez/başlık yt-dlp'ye verilmez (oturum isteyen videolar desteklenmez — açık mesaj). Uzantı: `activeTab` + popup "Bu videoyu BoltFetch ile indir"; IPC `media: youtube` yalnız YouTube URL'siyle. 1130/1131 test (`SegmentReturnTests.Silent_limit…` tam koşuda yük altında dalgalı, tek başına geçiyor). Gerçek yt-dlp/ffmpeg/YouTube hiç çalıştırılmadı → kontrol listesi Faz 21c/21d.
- **Faz 18–21 kapandı (2026-12-08).** Elle doğrulanacaklar: `docs/kontrol-listesi.md` Faz 18a–21d (WPF pencereleri, Firefox geçici yükleme, gerçek uyku/kapatma, ffmpeg/yt-dlp onaylı kurulum ve gerçek medya). Bilinen: `SegmentReturnTests.Silent_limit…` test sayısı arttıkça tam koşuda daha sık düşüyor — sağlamlaştırılmalı (isteğe bağlı listeye). Push yapılmadı.
- **Uçtan uca kontrol (2026-12-08, yayınlanmış exe + yerel python test sunucusu + ffmpeg 9.0.2 ile üretilen HLS düz/AES-128/ayrı ses ve DASH; WPF UI Automation):** 18a adresi değiştir (404, ETag farkı, boyut farkı, Range yok, gecikmeli kontrol+İptal, uyumlu adres → duraklatılmış kal / Range ile devam, hash eşit) ✅ · 18b Basic ön izleme, `Range` başlık reddi, 401 → "Kimlik bilgisini gir" → devam, duraklatılmışta ipuçları/boş kutular, Cookie değişip kaldığı yerden devam, queue.json'da düz metin yok, yeniden açılışta kayıtlı kimlikle devam ✅ · 19 doğrulama hataları, zamanlayıcı 22:38 başlat / 22:40 durdur, uyku engeli (SystemExecutionState 1 → 0), Uyku/Kapat uyarıları, "Çık": duraklatmada geri sayım yok, bitişte tek geri sayım, İptal ve kapatma düğmesi, 60 sn sonra uygulama açık ✅ · 21b/21c CLI + masaüstü: ffprobe v+a 20 sn, AES çözülmüş, kesip devam (CLI taskkill, masaüstü kapat-aç) hash = kesintisiz, ffmpeg PATH'ten bulundu (onay yok), Dosyayla birlikte sil parça+checkpoint siler ✅ · 21d onay pencereleri → Hayır → tools değişmedi; gerçek YouTube (Me at the zoo) 4 kalite, En iyi → tek .webm av1+opus 19 sn, hazırlık klasörü temizlendi ✅ · NativeHost stdin (Chrome + Firefox argümanları) HLS/DASH/YouTube masaüstüne ulaştı, yanlış köken / YouTube olmayan URL reddedildi ✅. Düzeltme: UTF-8 BOM'lu settings.json/queue.json bozuk sayılıyordu. Atlanan/elle: Firefox (kurulu değil), gerçek Chrome uzantısı ve 18a tarayıcı yakalama/tek kullanımlık mod, gerçek uyku/kapatma, geri sayımda Esc ve tepside görünme, Uyku/Kapat yeniden açılış uyarısı, ffmpeg kurulumu (PATH'te zaten var), YouTube duraklat/devam (video çok kısa). Gözlem: DASH başlangıcında "~17 KB / < 1 sn" tahmini (kozmetik); yt-dlp kuruluyken "İndir ve kur…" düğmesi de görünüyor.
- **Kabul:** yerel test sunucusunda HLS (düz + AES-128) ve DASH örnekleri bayt/oynatma doğru; yarıda kesip devam. 21d: sahte yt-dlp ile süreç/ilerleme/hata testleri; gerçek YouTube elle kontrol listesinde.

### Faz 22 — Kutudan çıktığı gibi çalışsın + indirme onayı + ana ekranda parça çubuğu (2026-12-09) — ✅
- **Amaç (kullanıcı):** (1) uygulama + uzantı kurulunca ayar yapmadan indirme yakalansın; (2) yakalanan indirme direkt başlamasın, dosya adı/boyutu gösterilip kullanıcı karar versin; (3) ana ekranda teknik detay gizli kalsın ama parçalı indirme ve kaç bağlantıdan indiği bir çubukta görünsün.
- **Kararlar (kullanıcı 2026-12-09):** cookie aktarımı varsayılan **kapalı** kalır. Onay penceresinde: dosya adı (düzenlenebilir), boyut, kayıt klasörü + Değiştir, video ise kalite seçimi; düğmeler **İndir / Sonra indir / İptal**.
- **22a — Onay penceresi** (Sonnet; Codex inceler). Uzantıdan yakalanan her istek (`Capture != null`, `Refresh` değil) için ağır "URL ekle" yerine küçük bir onay penceresi. Probe sonucu (ad, boyut, devam edilebilir mi) mevcut `ProbeAsync`'ten; probe sürerken "Boyut alınıyor…", hata/zaman aşımında "Boyut bilinmiyor" ama İndir yine çalışır. Video (HLS/DASH/YouTube) için kalite listesi ve gerekirse ffmpeg/yt-dlp kurulum önerisi mevcut `AddUrlViewModel` mantığından. İndir → ekle + başlat; Sonra indir → ekle, duraklatılmış; İptal → hiçbir şey eklenmez. Birden çok yakalama sırayla tek tek sorulur (mevcut `_pending`/`Pump`). Pencere öne gelir (mevcut `BringToFront`/`AllowSetForegroundWindow`), Esc = İptal. Elle "Ekle", pano ve `--add` yolları değişmez; `--add URL --start` sormadan başlar (komut satırı). Uzantının `start` bayrağı yakalamalarda yok sayılır.
- **22b — Ana ekranda parça çubuğu** (Codex; Opus inceler). İlerleme sütunundaki düz çubuk yerine `SegmentMapControl`'ün ince (≈8 px) liste sürümü: parçalar ayrı renkte (aktif/bitti/bekliyor), altında "%41 · 8 bağlantı" (yalnız indirirken bağlantı sayısı; bitti/duraklatıldı/hata durumlarında bugünkü gibi yalnız yüzde). Segment verisi olmayan öğeler (HLS/DASH/YouTube, boyutu bilinmeyen) tek parça çubuk. Sütun genişliği gerekiyorsa 200 → 240. 250 ms tikinde 50 satırda akıcı kalmalı (çizim yalnız değişince).
- **22c — Varsayılanlar ve otomatik kayıt** (Codex; Opus inceler; 22a'dan sonra — `App.xaml.cs` ortak). Uzantı: `autoCapture` varsayılan **true**; popup'tan "Sormadan başlat" kaldırılır (karar masaüstündeki onay penceresinde); eski kayıtlı `autoStart` yok sayılır. Masaüstü: her açılışta tarayıcı kaydı sessizce kontrol edilir; kayıtlı değilse ya da başka exe'yi gösteriyorsa ve bu exe'nin yanında `BoltFetch.NativeHost.exe` varsa kendiliğinden kaydedilir (yoksa dokunulmaz — Debug derlemesi yayın kaydını ezmesin). Hata sessizce Trace'e; Ayarlar > Tarayıcı'daki düğmeler aynen kalır.
- **Kabul:** build uyarısız, testler yeşil (bilinen dalgalı `SegmentReturnTests` hariç); yeni davranışlar için testler (onay VM: probe başarılı/hata/iptal/sonra; kayıt: kayıtsız→kaydeder, NativeHost yok→dokunmaz, başka yol→günceller; uzantı varsayılanları Node testi). Yayın derlemesiyle elle: Opera/Chrome'da indirmeye bas → onay penceresi ad+boyutla → İndir/Sonra/İptal; ana ekranda parça çubuğu ve bağlantı sayısı.

- **Sonuç — ✅ (2026-12-09):** 22a `b77e04c` (Sonnet; Codex REVISE 1 → P0 stil hatası, tarayıcı kaynağı IPC işareti, adres değiştirme yolu, probe↔onay yarışı, çapraz köken Referer, HLS/DASH ffmpeg önerisi alındı), 22b `1b6feee` (Codex; Opus inceledi, yazı "41% · 8 bağlantı"), 22c `798700b` (Codex; Opus inceledi; ayar `AutoRegisterBrowser`). 1170/1170. Elle (kullanıcı): yayın derlemesiyle onay penceresi, parça çubuğu. Bilinen: uzantıda daha önce kaydedilmiş `autoCapture=false` korunur.
### Faz 23 — Koyu tema ✅ (2026-12-09)
- Codex yazdı, Opus inceledi. Ayarlar > Genel > Tema: Sistem/Açık/Koyu (varsayılan Sistem, Windows uygulama modunu izler). Renkler `Themes/Colors.Light|Dark.xaml`, DynamicResource; koyu başlık çubuğu (DWM). Tercih `%LOCALAPPDATA%\BoltFetch\theme.json`'da (settings.json dışında). 1178/1178. Elle bakılacak: tüm pencereler koyu, menüler/açılır listeler/ipuçları, Sistem modunda Windows teması değişimi. Uzantı popup'ı koyu değil (ayrı iş).

### İsteğe bağlı (faz değil)
- FTP desteği · site taraması (sayfadaki tüm dosyalar) · indirme sonrası virüs taraması (Defender) · kurulum boyutu (~155 MB; R2R + sıkıştırmasız).
- Kalan teknik notlar: 17d3 adayı (motoru pencere oluşturulmadan başlat, ~285 ms soğuk açılış), 17b sayaç taşıma için deterministik test, yük altı dalgalanan iki test (`TraceTests…observed_capacity(5)`, 17a `Immediate_rate_limits_…`), 11b "Sonraya" listesi.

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
- **Kaldığı yer (2026-12-05):** Faz 13 tamam ✅ (13a `d0bc5ac`, 13b). Proje tamam; açık: elle kontrol listesi (`docs/kontrol-listesi.md`, Faz 13 tarayıcı maddeleri dahil), aria2c benchmark, Hetzner 429 (Sonraya). Push yapılmadı.
- **Kaldığı yer (2026-12-06):** Faz 14a (`5f4e3c3`) ve 14b (`e3fee41`) tamam ✅. 5 saatlik kullanım %99 → durduruldu. **Sıradaki: 14c** — kullanıcıya süre bildirilip önce 3 turluk kuru deneme (`tools/bench/Run-Bench.ps1 -Rounds 3 -Warmup 1 -Scenarios all -Clients BoltFetchCli,BoltFetchDesktop,IDM,MdmCli,MdmApp -Configs default,equal8 -VerifyCleanup`), sonra 5–7 tur tam çalıştırma + `-Internet`; `docs/bench/RAPOR.md` ve Faz 15 önerileri (uygulanmaz). `docs/bench/results/dryrun-*` commit'e girmez. MDM 0.5.2 kurulu: `%USERPROFILE%\Downloads\MisterDownloadManager-0.5.2-x64\MisterDownloadManager-0.5.2-x64`. Push yapılmadı.
- **Kaldığı yer (2026-12-06):** Faz 14 tamam ✅ (14c: `docs/bench/RAPOR.md`; koşular `docs/bench/results/{full,idm,inet}-*`; betik düzeltmesi: IDM deneme penceresi + Hetzner HEAD). Ortam test öncesiyle aynı (IDM kayıt/CstmHdrs/dat, BoltFetch LOCALAPPDATA, Run, native messaging). **Sıradaki: Faz 15** — öneriler PLAN.md'de (öncelik 1 yavaş bağlantı, 2+3 masaüstü 8 bağlantı + AIMD). `probe-*`/`dryrun-*` commit'e girmedi. Push yapılmadı.
- **Kaldığı yer (2026-12-06):** Faz 15 planlandı (Opus taslağı + Codex incelemesi). **Sıradaki: 15a** (trace + teşhis, davranış değişmez) → `uygulayici`, paralelde 15a2 → Codex. İş bölümü tablosu Faz 15 başlığında. Push yapılmadı.
- **Kaldığı yer (2026-12-06):** Faz 15a ✅ + 15a2 ✅. Teşhis: slow1of3 kuyruğu 1 MiB bölme eşiği + watchdog `SlowRuleMinWorkers` (2 worker kalınca devre dışı) → 15b adım 2 doğru hedef; max2'de 39–43 gönderimin 12–16'sı başlık öncesi kapanıyor, eşzamanlılık hiç düşmüyor, `-c 2` %67 hızlı → 15c doğru hedef. `big1g` disk gürültüsü ±%40 (A/A), 15b'de izlenecek. Taban exe `publish/baseline-15a/` (15a öncesi). **Sıradaki: 15b** (Sonnet yazar, Codex + Opus inceler). Push yapılmadı.
- **Kaldığı yer (2026-12-07):** Faz 15b ✅ — yalnız adım 1 (testler) + adım 2 (dinamik bölmede kuyruk kuralı, 64 KiB) uygulandı; adım 3/4 gerekmedi. `slow1of3` CLI medyanı 8,34 → 0,87 sn (default), 8,34 → 0,90 sn (equal8); gerileme matrisi tolerans içinde (`big1g` A/A ile gürültü), fazladan indirme ≤ +0,9 puan; eşit hızlı senaryolarda trace `tail`=0. 676 test. 5 revize turu (Codex 2 inceleme). Ayrıntı `docs/bench/FAZ15B.md`, `REVIEW-ARSIV.md`. Taban exe `publish/baseline-15b/` (15a sürümü). **Sıradaki: 15c** (`max2`, Codex yazar, Opus inceler). Push yapılmadı.
- **Kaldığı yer (2026-12-07):** Faz 15 tamam ✅ (15c kısmen: `max2` ~2× ama istek hedefi tutmadı). 15e: masaüstü perconn2m/signed/fast32 13,5–13,9 → 6,9–7,1 sn, lat150 7,2 → 3,9, slow1of3 8,6 → 1,1 — IDM'in önünde; MDM slow1of3/max2/max5reject/drop2m'de hâlâ önde. Masaüstü max2 0,51 → 0,80 geriledi (8 bağlantı). **Sıradaki:** `--add` açılış denemesi (ReadyToRun / sıkıştırmasız tek dosya), sonra Faz 16a (Sonnet) ve 16b (Codex); brief'ler `docs/briefs/16a.md`, `16b.md`. Push yapılmadı.
- **Faz dışı (2026-12-07):** Masaüstü `--add` (ikinci örnek) açılışı: tek dosya sıkıştırması ~140 ms açılış maliyetiydi (medyan 295 → 158 ms; ReadyToRun ek kazanç ~7 ms, tek başına 414 ms — alınmadı). `win-x64.pubxml` `EnableCompressionInSingleFile=false`; exe 65 → ~140 MB (performans öncelikli karar). aria2c kurulu değil (izinsiz indirilmedi) → aria2c benchmark açık; elle kontrol listesi kullanıcıda; Hetzner `-c 8` 429 (IP sınırı, taban sürümde de var) Sonraya. Sıradaki: Faz 16a (Sonnet) → 16b (Codex). Push yapılmadı.
- **Kaldığı yer (2026-12-07):** Faz 16 tamam ✅ (16a `a37733f`, 16b). 16b: kategori klasörleri (Compressed/Documents/Music/Programs/Video/General), varsayılan açık; elle klasör seçilince, devam eden öğede ve CLI'da uygulanmaz. Dosya adı kuralı (herkes için): Content-Disposition > özgün URL adı; özgün ad uzantısızsa ve yönlendirme sonrası adın uzantısı varsa o. 732 test; `TraceTests.Repeated_pre_header_closes_reduce_eight_connections_to_observed_capacity(5)` tam koşu yükünde ara sıra kararsız (tek başına 5/5 geçer) — Sonraya. Elle kontrol: 16a penceresi ve 16b Ekle/Ayarlar görünümü (`docs/kontrol-listesi.md`). Push yapılmadı.
- **Kaldığı yer (2026-12-07 12:15):** Faz 16 tamam ✅. Faz 15 sonrası analiz + trace doğrulaması `docs/bench/ANALIZ-FAZ15-SONRASI.md` (Codex görüşü `ANALIZ-codex-gorus.md`). Faz 17 planlandı (sıra 17a → 17b → 17d → 17c → 17e). **17a Codex'te çalışıyor** (terminal, `docs/briefs/17a.md`; çıktı `docs/briefs/17a-codex-sonuc.md`). Codex bitince: `git diff` incele (17a dışı dosya varsa geri al — iki eski Codex çalışması kısa süre paralel çalıştı, sonra kapatıldı), tam `dotnet test`, `build\publish.ps1`, gofile5 eşleştirilmiş ölçüm (`-BaselineCliPath` için önce mevcut CLI'ı `publish/baseline-16` olarak kopyala) + gerileme matrisi, commit. Not: arka planda `codex exec` stdin bekler → `< /dev/null` ver ya da terminalde çalıştır. Push yapılmadı.
- **Kaldığı yer (2026-12-07 13:55):** Faz 17a ✅ (`282dd57`) ve 17b ✅ (kısmi; ayrıntı Faz 17 notları). 5 saatlik kullanım %96 → durduruldu. **Sıradaki: 17d** (masaüstü ekleme yolunu önce ölç: güncel `--add` ve NativeHost → pipe, uygulama açık/kapalı), sonra 17c, 17e. `publish/baseline-16` = 17a öncesi CLI. Push yapılmadı.
- **Kaldığı yer (2026-12-07 17:10):** Faz 17a ✅ `282dd57`, 17b ✅ `db94710`, 17d ölçüm `c09398b`/`bd8feca`, 17d2 ✅ `a7dd825`. **17c** (brief `docs/briefs/17c.md`) kullanıcı isteğiyle (token az) kod değişikliği başlamadan durduruldu; çalışma klasörü temiz (yarım değişiklik yok). Devam: brief Sonnet'e baştan verilir, sonra Codex incelemesi, tam test, eşleştirilmiş ölçüm. Push yapılmadı.
- **Faz dışı (2026-12-09):** Masaüstü arayüzü yeniden tasarlandı (sade ana ekran; Fluent `ThemeMode=Light` + `Themes/Theme.xaml`, vurgu #005FB8). Ana ekranda Ekle/Devam/Duraklat/Kaldır, 4 sütunlu liste, seçili hatalı öğe için hata bandı; Hepsini başlat/duraklat, Kuyruk bitince, küresel hız sınırı, Zamanlayıcı… `⋯ Diğer` menüsünde; dosya/adres/kimlik/sil işlemleri sağ tık menüsünde; teknik ayrıntılar varsayılan kapalı Ayrıntılar panelinde; Ayarlar sol gezinmeli (Genel/Bağlantı/Medya araçları/Zamanlayıcı/Tarayıcı); URL ekle'de dosya adı/SHA-256/kimlik `Gelişmiş seçenekler` altında. UIA: `QueueCompletionChoice` ComboBox kaldırıldı (menüye taşındı); eklenen adlar `MoreButton`, `ListHost`, Ayarlar'da `Sections`. Brief `docs/briefs/ui-redesign.md`, ekran görüntüleri `docs/screenshots/ui-redesign/`. 1135 test. Elle bakılacak: koyu tema yok (Light sabit), çalışan indirmede Hız/Kalan görünümü. Push yapılmadı.

## Faz 25 — aynı indirme / dosya zaten var ✅ (2026-12-10)
- Onay penceresinde çakışma uyarısı: listede bitmemiş aynı indirme (göster+devam / numaralı yeni), dosya zaten var (numaralı / üzerine yaz / göster); "Seçimimi hatırla"; Ayarlar > Genel'de iki tercih.
- Üzerine yazma: numaralı adla indirilir, doğrulanınca kalıcı hazır kaydı + damga ile asıl dosyanın yerine taşınır; şüphede eski dosyaya dokunulmaz (numaralı + not). Fiziksel dizin denetimi, onay damgası, tek sahiplik, kurtarma, FileReplaced (eski satır dosyayı silmez).
- Codex 3 tur inceledi (REVIEW.md Faz 25 REVISE 1–3). Alınmayanlar: milisaniyelik TOCTOU, ters başlatma Range ölçümü.
- Faz 25b ✅: aynı klasörde eşzamanlı ad seçiminde `.part.lock` paylaşım ihlali artık `DownloadInProgress` (sıradaki ada geçer); 20 tekrarlı test. README aynı indirme bölümü; Ayarlar açılır listeleri hizalandı. 1233/1233.
- Testler 1231/1231. Tam koşuda zaman zaman düşen SegmentReturnTests / Silent_concurrency_limit testleri rc1'de de düşüyor; tek başına 5/5 iki sürümde de geçti.

## Faz 26 — rc3 kullanıcı testi düzeltmeleri ✅ (2026-12-13)
- 26a (Codex): Chromium'da yakalama `onDeterminingFilename` içinde → "her dosyayı nereye kaydedeceğini sor" açıkken tarayıcının Farklı Kaydet penceresi açılmaz; Firefox `onCreated` yolu aynı. Varsayılan türlere `bin,dat,img,…` (20 tür) eklendi. 17/17 uzantı testi.
- 26b (Sonnet): Tamamlandı penceresi kenarlıksız, temalı başlık + E711 kapat; modal pencere tarafından devre dışı bırakılınca (WM_ENABLE) kendini yeniden etkinleştirir; Esc kapatır. 1239/1240 (.NET; düşen bilinen zamanlama testi).
- Elle doğrulanacak: kenarlıksız görünüm, modal açıkken Kapat, PDM kapalıyken yakalamada 10 sn sınırı (soğuk açılış).

## Faz 27 — rc4 kullanıcı testi düzeltmeleri ✅ (2026-12-14)
- 27a (Codex): Seçili metin koyu temada görünmüyordu (adorner seçim + opaklık 1 metni örtüyordu). `UseAdornerForTextboxSelectionRendering=false` (csproj), TextBox/PasswordBox seçim fırçaları. Onay penceresi ad kutusu ve ChangeUrl düzeldi.
- Teşhis (Codex + Opus ölçümü, `docs/briefs/faz27-olcum.md`, `faz27-teshis-sonuc.md`): proof.ovh.net Range'i destekliyor ama IP başına ~10 sn'de 1 istek, fazlasına 429 + `Retry-After: 10`; ısrarda IP'yi dakikalarca düşürüyor. Devamdaki `ProbeTimeout` bunun sonucu.
- 27b (Sonnet, 2 revize; Codex 2 inceleme): indirme içinde ortak Retry-After kapısı (`RequestGate`; 429 sonrası yeni istekler bekler, sonra tek tek; varsayılan açık), ilk probe 3 deneme + "Sunucu meşgul / bağlanılıyor (deneme n/3)" durum yazısı, HEAD başarılı + GET 429'da Range'siz sonuca düşmeme, tükenince `.part` korunur + anlaşılır mesaj (`ProbeTimeout` → ResumeLater), Range kaybında `RestartedFromScratch` + neden, `ResumeNotSafe` için "Baştan indir" (`RestartFromScratch`, yalnız bilinen hedefte), journal silmede önce `.meta` (katı). Journal biçimi değişmedi.
- Testler 1264/1264, uzantı 17/17. 4 eski zamanlama testi `RetryAfterGate=false` ile (kapının beklenen yavaşlaması).
- Sonraki faza: re-probe bütçesi + süresi dolan URL + 429; yönlendirme zincirinde tek bilet; kapı beklemesinin son probe denemesini yemesi; bağlantı kurma için deneme başına ayrı süre; Range gövdeleri için HTTP/1.1 çoklu TCP seçeneği (h2'de tüm segmentler tek TCP).
- rc5 testi (2026-12-14): B, C, F ve E 7-9 geçti (Hetzner IP başına 2 eşzamanlı bağlantı veriyor, fazlasına 429; PDM 2'de kaldı, 1 GB tam indi). İYİLEŞTİRME: proof.ovh.net 1Gb.dat %5'te sunucu IP'yi düşürünce (TCP zaman aşımı) satır ~4 dk (17:25:48→17:29:54) "İndiriliyor"da mesajsız bekledi, sonra doğru şekilde AllStalled + korunan .part + Devam ile düştü. Sonsuz döngü değil; ama bekleme süresince satırda "Sunucuya ulaşılamıyor, yeniden deneniyor (n/5)" gibi durum yazısı yok ve süre uzun. Devam %5'ten doğru sürdü; ardından Duraklat→Devam sonrası OVH IP'yi ~1 dk içinde yine düşürdü (18:37:52'den sonra bayt yok, curl de zaman aşımı): devam patlaması (probe + segment istekleri) OVH'nin engelini tetikliyor olabilir, host başına istek sıklığı ölçülmeli.

## Faz 28 — rc5 testi iyileştirmeleri ✅ (2026-12-15)
- 28.1 ölçüm (Codex, docs/briefs/faz28-olcum.md): Devam, öğrenilen 429 sınırını unutup 8 GET patlatıyordu (8×429).
- 28.2 HostMemory: host başına uygulama ömrü boyunca öğrenilmiş sınır + Retry-After (10 dk TTL, sürümlü); devam/yeni indirme öğrenilen sınırla ve kapı süresi dolunca başlar; sınır artınca worker da açılır.
- 28.3 ConnectTimeout 30→10 sn (DownloadEngineOptions); bağlantı kurulamayınca AllStalled ("Sunucu yanıt vermeyi kesti… korundu").
- 28.4 Downloading sırasında durum notu: "Sunucuya ulaşılamıyor, yeniden deneniyor (n/5)" / "Sunucu meşgul, N sn…"; hız kovası beklemesi duruk sayılmaz.
- 28.5 Tek onay penceresi: yeni yakalama açık onayı iptal eder (PendingRequestPump + SupersedingQueue).
- 28.6 Geçmiş: yeniden açılışta önceki Completed'lar Archived; İndirmeler/Geçmiş geçişi, arama, aç/klasör/kaldır/sil.
- Codex 4 tur inceleme (REVİZE 1-3 REVIEW-ARSIV'de). Testler 1305/1305. WPF görünümü (Geçmiş, tek onay) elle doğrulanmadı → rc6 testinde.
- 28b (rc6 elle testi, 2026-12-17): açılışta ilk satır kendiliğinden seçili görünüp komutlar devre dışı (IsSynchronizedWithCurrentItem=False); küresel hız sınırı KB birimi yüklenmiyordu (MB görünüp 1024 katı kaydediliyordu); Devam sonrası ConnectTimeout OCE'si sızıp öğe sessizce Paused oluyordu → probe'da geçici hata + ProbeTimeout, yönetici StopIntent.None OCE'yi Failed yapar (Codex teşhisi docs/briefs/faz28b-teshis.md). Testler 1308/1308.

## Faz 29 — BoltFetch → PDM ad değişikliği ✅ (2026-12-17)
- Projeler/namespace'ler Pdm.*, exe'ler PDM.exe / pdm.exe / PDM.NativeHost.exe, host com.pdm.host, veri %LOCALAPPDATA%\PDM.
- İlk açılışta tek seferlik geçiş: eski klasör kopyalanır (geçici klasör + kilit, atomik yeniden adlandırma; eski klasöre dokunulmaz),
  köprü ve Run kaydı yeni ada taşınır; eski BoltFetch açıksa geçiş yapılmaz. Firefox eklenti kimliği ve DPAPI entropy eski adla kalır.
- Codex inceleme 1 tur (REVİZE 1 REVIEW-ARSIV'de). Testler 1328/1328. Symlink testi bu makinede (yetki yok) koşmadı.
