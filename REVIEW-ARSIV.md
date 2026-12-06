# REVIEW arşivi (kapatılmış bölümler)

# REVIEW — Faz 11b (revize 1) — ✅ Kapatıldı (`ce91e87`)

Kapanış: 1–12 uygulandı. Build `-warnaserror` 0 uyarı, 526/526 test. Ekranda yeniden doğrulandı:
- Tepsiden geri getirme artık ikonik kalmıyor; tekrar küçültünce yine gizleniyor.
- Gizliyken indirme sürerken tepsi Çıkış → pencere geliyor ve onay soruluyor → Paused, `.part` + journal korunuyor.
- Yeniden açılınca devam aynı adla tamamlanıyor, hash eşit.
- Süresi dolmuş balona tıklamak yalnız pencereyi getiriyor.
- Hayalet simge yok.

6 (menü dışına tıklama) ve sürükle-bırak gerçek fareyle denenemedi → PLAN.md Faz 11b notu.

İnceleme: REVİZE. Kaynak: çalışma ağacındaki Faz 11b (commit edilmedi), `inceleyici` raporu + Opus'un Debug exe ile UIA/Win32 denemesi.
Doğrulananlar: build `-warnaserror` 0 uyarı, 526/526 test, satır sonları korunmuş (LF). `NOTIFYICONDATAW` x64 düzeni doğru. Ekranda (UIA/Win32):
- Tepsi simgesi taşma alanında "BoltFetch" olarak görünüyor. Kapanıştan sonra hayalet simge yok.
- Küçültünce pencere gizleniyor ve görev çubuğu düğmesi kalkıyor.
- Menü: Göster / Hepsini duraklat (CanExecute'a göre) / Çıkış.
- Tepsideyken indirme tamamlanınca balon kuruluyor. Tıklayınca öğe seçiliyor. Dosya kaynakla bayt bayt aynı.
- Pano izleme:
  - Kapalıyken bildirim yok.
  - Açıkken düz metin, ftp, iki URL ve cümle içi URL için yok; kırpılmış tek URL için var.
  - Balon tıklayınca Ekle penceresi URL dolu açılıyor.
- `--minimized`:
  - Pencere açılmadan başlıyor ve kuyruk yükleniyor.
  - İkinci örnek `--minimized` ile 0 döndürüyor ve hiçbir şey göstermiyor.
  - Simge tıklayınca pencere geliyor.
- Windows ile başlat:
  - Açınca Run değeri `"…\BoltFetch.Desktop.exe" --minimized` oluyor.
  - Kapatınca siliniyor.

Kurallar aynı: commit yok, satır sonları korunur, `-warnaserror` 0 uyarı, tüm testler yeşil.

## Engelleyici
1. **Tepsiden geri getirme pencereyi küçültülmüş bırakıyor** (ekranda görüldü, iki kez).
   - Gözlem: simge/Göster/balon tıklandıktan sonra pencere `IsWindowVisible=true` ama `IsIconic=true`. Görev çubuğunda simge durumunda kalıyor, ekrana gelmiyor.
   - Neden: `App.BringToFront` gizli pencerede önce `WindowState = Normal` atıyor, sonra `Show()` çağırıyor. HWND gizliyken durum değişikliği uygulanmıyor.
   - Düzeltme: önce `Show()`, sonra `WindowState`'i geri yükle (gerekirse `ShowWindow(SW_RESTORE)`).
   - Ayrıca küçültmeden önceki durum (`Normal`/`Maximized`) saklanmalı ve geri getirmede o duruma dönülmeli (inceleyici 6).
   - Bu hatanın yan etkisi: pencere küçültülmüş-görünür kalınca sonraki küçültmede `StateChanged` gelmiyor ve pencere bir daha tepsiye gizlenmiyor.
2. **Gizliyken indirme sürerken tepsi "Çıkış" çöküyor** (ekranda doğrulandı).
   - Gözlem: "Pencere kapatılırken Visibility Visible olarak ayarlanamaz veya Show … çağırılamaz" kutusu çıkıyor, uygulama kapanmıyor.
   - Neden: `MainWindow.OnClosing` → `EnsureVisibleForDialog` → `Show()`, `Closing` olayının içinde çağrılıyor.
   - Düzeltme: `OnClosing`'de `e.Cancel = true` ve `_shuttingDown` denetiminden sonra, pencere görünmüyorsa ve indirme sürüyorsa `Dispatcher.BeginInvoke(() => { app.BringToFront(); Close(); })` + return. Böylece onay sonraki turda görünür pencereyle açılır.
   - Tepsi Çıkış işleyicisinde de `HasRunningDownloads` ise `Close()`'dan önce `BringToFront()` çağrılsın.
   - `await` sonrası iki `EnsureVisibleForDialog` çağrısı kalabilir.

## Önemli
3. **Simge eklenemezse uygulama kaybolur** (`TrayIcon.cs` AddIcon, `MainWindow` StateChanged, `App` `--minimized`).
   - `TrayIcon.IsAdded` dışarı açılsın. Yalnız `IsAdded` ise küçültmede `Hide()` yapılsın.
   - `--minimized` modunda simge yoksa pencere `Minimized` olarak gösterilsin (görev çubuğunda kalır).
   - `NIM_ADD` başarısızsa `NIM_MODIFY` denensin; başarılıysa `_added = true`. Bu, `TaskbarCreated` gelip simge zaten var olduğunda da geçerli.
   - İsteğe bağlı: oturum açılışında kabuk hazır değilse kısa zamanlayıcıyla birkaç yeniden deneme.
4. **Eski balon tıklaması yanlış eylemi çalıştırıyor** (`TrayIcon.cs`, tek `_balloonAction` yuvası).
   - `NIN_BALLOONTIMEOUT` (0x404) ve `NIN_BALLOONHIDE` (0x403) gelince `_balloonAction = null`.
   - Böylece Bildirim Merkezi'ndeki eski bir bildirim en son pano URL'sini açmaz. Eski bildirim tıklaması yalnız pencereyi göstersin.
5. **Kapanışta pano balonu** (`App.xaml.cs` `UrlCopied`): `viewModel.IsClosing` ise hiçbir şey yapılmasın, ya da `ShutdownAsync` başında izleme kapatılsın.
6. **Tepsi menüsü odak deseni** (`App.OpenTrayMenu`).
   - Menü UIA ile açıldı ve doğru konumda çıktı. Dışarı tıklayınca kapanması gerçek fareyle denenemedi.
   - Bilinen sağlam desen: önce `IsOpen = true`, ardından `PresentationSource.FromVisual(_trayMenu)` hwnd'sine `SetForegroundWindow`. Bu desene geçilsin.

## Küçük (hepsi yapılacak)
7. `CommandLineRequest` kullanım metni `--minimized`'ı da ansın.
8. `App.xaml.cs:129` yorumu gerçeğe uysun (açılıştaki Run eşitleme hatası sessizce yutuluyor).
9. `MainViewModel.CurrentSettings` kullanılmıyorsa kaldırılsın.
10. `ClipboardMonitor`: `GetText` sonrası uzunluk sınırı zaten var. Metin 8 KiB'tan uzunsa filtreye hiç verme (erken çık).
11. `DropData` `.url` okuma:
    - En çok 64 KiB + 1 bayt oku (TOCTOU yok).
    - UTF-8 değilse sistem ANSI kod sayfasına düş (`Encoding.Default` .NET'te UTF-8'dir. `CodePagesEncodingProvider` gerekiyorsa ASCII dışı URL'yi yok saymak da kabul edilir; yorumla belirt).
12. Tepsi ipucu ilk açılışta da sayıları göstersin (şu an yalnız `CountsText` değişince güncelleniyor; UIA'da ilk ipucu "BoltFetch").

## Sonraya (uygulayıcıda iş yok; Opus PLAN.md'ye not düşer)
- Run yazımı başarısız olursa `StartWithWindows=true` ayarda kalıyor (mesaj gösteriliyor).
- Pano balonunda tam URL görünüyor; imzalı URL'ler Bildirim Merkezi geçmişinde kalabilir.
- Geliştirme exe'si ayar açıkken çalıştırılırsa Run o exe'ye eşitlenir.

# REVIEW — Faz 11a (revize 1) — ✅ Kapatıldı

Kapanış: 1–7 uygulandı (sunucu döngüsü OCE dışı istisnada `RecoverAsync` ile yeni örnek kurar, handler hatası = red, `next` sızıntısı giderildi, Mutex `UnauthorizedAccessException` → `Shutdown(5)`, bekleyen istek sınırı 32, `LibraryImport` + `AllowUnsafeBlocks`). 8 PLAN.md Faz 11a notuna yazıldı. Build `-warnaserror` 0 hata, 482/482 test; iki süreç denemesi tekrarlandı (`--add` → 0, URL Ekle penceresinde; `ftp://` → uyarı, ilk pencerede bir şey yok; temiz kapanış).

İnceleme: REVİZE (küçük). Kaynak: çalışma ağacındaki Faz 11a (commit edilmedi), `inceleyici` raporu + Opus iki süreç denemesi. Güvenlik tasarımı ve kabul testleri yeterli bulundu (ACL, FirstPipeInstance, istemci CurrentUserOnly, 8 KiB/negatif uzunluk, zaman aşımı, URL doğrulama, ikinci örnek SettingsStore'dan önce çıkıyor).

1. `src/BoltFetch.Core/Ipc/SingleInstancePipe.cs` `RunAsync`: döngü yalnız OCE yakalıyor. `CreateInstance(first:false)` hatası, `_handler` istisnası veya `ServeAsync`'ten beklenmeyen istisna (ör. ObjectDisposedException) sunucu görevini bitirir → oturumun geri kalanında `--add` "ulaşılamadı". Düzeltme: `_handler` çağrısı try/catch (hata = red); döngüde OCE dışı istisnaları yut (gerekirse kısa bekle) ve yeni örnekle devam et. Testle sabitle (fırlatan handler sonrası geçerli mesaj kabul).
2. Aynı yer: `ServeAsync` kapanış token'ıyla OCE fırlatırsa `pipe = next` atanmadan çıkılıyor; `next` (dinleyen örnek) dispose edilmiyor, `served` iki kez kapatılıyor. Düzeltme: `next`'i finally'de de dispose et veya atamayı `ServeAsync`'ten önce yap.
3. `src/BoltFetch.Desktop/App.xaml.cs` `new Mutex(...)`/`WaitOne(0)`: aynı oturumda başka kullanıcı adı kısıtlayıcı ACL ile önceden oluşturursa `UnauthorizedAccessException` yakalanmıyor → OnStartup çöker. Düzeltme: yakala, MessageBox + `Shutdown(5)`; devralma yok.
4. `App.xaml.cs` `_pending`: sınırsız kuyruk (Faz 13 tarayıcı girişi buraya bağlanacak). Üst sınır 32; aşılınca `OnRemoteRequest` false (red).
5. (nit) `OnRemoteRequest` içinde `_viewModel.IsClosing` arka plan iş parçacığından kilitsiz okunuyor — yorumla belirt (asıl karar UI iş parçacığında `Enqueue`'da).
6. (nit) `SingleInstancePipe.cs` `CurrentUserSid()`/`CreateSecurity()`: `WindowsIdentity.GetCurrent()` için `using var`.
7. (nit) `src/BoltFetch.Desktop/Services/Win32.cs`: `AllowSetForegroundWindow` özeti → "Hedef sürece (ilk örneğe) öne alma hakkı tanır."; tutarlılık için `LibraryImport`.
8. (not) İlk örnek kapanırken gelen istek Rejected → ikinci süreç 3 ile çıkıyor (yeniden deneme yok). Kabul edilebilir; PLAN.md Faz 11a notuna yazılacak.

Opus iki süreç denemesi (düzeltmelerden önce, Debug exe, boş `%LOCALAPPDATA%\BoltFetch` ile; deneme sonrası oluşan queue.json silindi): ilk örnek açıkken `--add http://127.0.0.1:9/test-a.bin` → ikinci süreç 0 ile çıktı, ilk pencerede "URL ekle" URL dolu açıldı (UI Automation ile okundu). Ekle penceresi açıkken `--add … --start` → 0, pencere kapanınca öğe listede ve başlatıldı. `--add ftp://x/y` → "Yalnız http/https URL'leri desteklenir." kutusu, ilk pencerede bir şey yok. Fazla argüman → "Yalnız tek bir URL verilebilir." Hata kutularının çıkış kodu (2) gözle doğrulanmadı (kutu UIA ile kapatılamadı, süreç sonlandırıldı). İlk örnek pencere kapatılınca temiz çıktı. Ekran görüntüsü alınamadı (computer-use uygulamayı tanımadı); doğrulama UIA metniyle.

# REVIEW — Faz 10 (revize 1–3) — ✅ Kapatıldı (`1452623`)

İnceleme: REVİZE. Kaynak: çalışma ağacındaki Faz 10 (commit edilmedi), `inceleyici` raporu + Opus.
Doğrulananlar: build `-warnaserror` 0 uyarı, 432/432 test (35 yeni). `GetMap` kilit altında ve boşluksuz; MOTW yalnız tamamlanınca, journal silindikten sonra tek noktada; settings.json atomik, bozuk dosya yedekleniyor, proxy kimlik bilgisi DPAPI bloğunda (test dosyayı tarıyor); `FinalUrl` queue.json'a yazılmıyor; ErrorCatalog tüm enum değerlerini kapsıyor; debounce zamanlayıcıları atılıyor; yeni pencereler WorkArea'ya sığıyor; satır sonları korunmuş.
Aşağıdakiler düzeltilmeden onay yok. Core maddelerine test ekle. Kurallar aynı: commit yok, satır sonları korunur, `-warnaserror` 0 uyarı, tüm testler yeşil.

## Önemli
1. **HTTP durum kodu mesajı arayüze ulaşmıyor.** `ItemDetailsViewModel.cs:244` ve `MainViewModel.cs:549` `ErrorCatalog.Get(code)`'u durum kodsuz çağırıyor; `DownloadItem`'da durum alanı yok → 401/403/404 hep genel "Sunucu isteği başarısız" + "Yeniden dene". Düzeltme: `BoltFetchException.StatusCode` → `DownloadItem.HttpStatus` (`int?`; queue.json'a yazılabilir), `DownloadManager.Run.cs` hata yolunda doldurulsun, Retry/Resume'da temizlensin; iki çağrı `Get(code, status)` kullansın. Test: 404 dönen mock sunucu → öğe `HttpStatus == 404`, `Get` → `CheckUrl`.
2. **"Dosyayla birlikte sil" sessizce dosya bırakıyor.** `DownloadManager.Run.cs:303` (journal başka URL'ye ait → hiçbir şey silinmiyor, boş liste) ve `DownloadManager.cs:515/525` (`shared` → silme yok, `FailedPaths` boş). Düzeltme: bu durumlarda diskte var olan aday yollar `RemoveResult`'ta ayrı bir listede (`SkippedPaths` + kısa neden) dönsün; Desktop mesajı bunları da göstersin ("başka bir indirmeye ait olduğu için silinmedi"). Test (iki durum).

## Küçük (hepsi yapılacak)
3. **Tanımsız `ErrorCode` çöküşü.** `DownloadManager.Persistence.cs:249` doğrulamasız yüklüyor (`"ErrorCode": 99`); `ErrorCatalog` switch'i `_` dalsız → `SwitchExpressionException`, `NotifyCanExecuteChanged` içinde işlenmez. Düzeltme: yüklemede `Enum.IsDefined(ec) ? ec : Unknown`; `ErrorCatalog.Get` başında `!Enum.IsDefined(code)` → `Unknown` girdisi (derleme zamanı denetimi korunur). Test.
4. **Ayrıştırılamayan proxy adresi düz metin sır taşıyabilir.** `AppSettings.cs:93-107`: `user:pass@proxy:8080` (şemasız) `UserInfo` boş ayrışıyor; mod Sistem/Yok'a geçilince alan düz metin yazılıyor. Düzeltme: Normalize sonrası adreste `@` kalıyorsa ya da adres geçerli http/https mutlak URL değilse ve mod Elle değilse `ProxyAddress` = null (Elle modda kaydetme zaten engelleniyor; Core'da da `@` içeren adres hiçbir modda dosyaya yazılmasın). Test.
5. **Yeniden eklemede `Uri.ToString()`.** `MainViewModel.cs:574`, `ItemDetailsViewModel.cs:61/63`: kaçışlar çözülüyor (`%23`, `%2F`) → Add penceresine giden URL farklı olabilir. Yeniden ekleme/kopyalama için `AbsoluteUri`; salt gösterimde `ToString` kalabilir.
6. **Çalıştırılabilir uzantı listesi eksik** (`MainViewModel.cs:31`): `.iso .img .vhd .vhdx .chm .scf .ps1xml .psd1 .psm1 .ws .wsf .settingcontent-ms .library-ms .xll .appref-ms .cpl .jar .msp .pif` ekle.
7. **İlerleme raporu iki kilit** (`DownloadEngine.cs:637/654`): `GetProgress()` ve `GetMap()` tek kilitte birleşsin (ör. `GetProgress(includeMap)`), haritadaki Done toplamı ile `PersistedBytes` aynı ana ait olsun.
8. **MOTW penceresi** (`DownloadEngine.cs:152-154`): Zone.Identifier `.part`'a son taşımadan önce yazılsın (NTFS rename ile taşınır); hata yine yalnız uyarı. Mevcut test geçmeye devam etsin; resume'da `.part` üzerinde eski ADS varsa üzerine yazılması sorun değil.

## Sonraya (uygulayıcıda iş yok; Opus PLAN.md'ye not düşer)
- Kimlik bilgisi (Authorization/cookie) giriş arayüzü yok; `ReenterCredentials` eylemi düğmesiz.
- Mevcut öğenin klasör/URL'si değiştirilemiyor (ChooseOtherFolder/CheckUrl yeni öğe ekler).
- Segment haritası ve sayaçlar kalıcı değil (yalnız aktifken).
- Harita her 250 ms her indirmede ayrılıyor (≤128 giriş); gerekirse seçenekle kapatılabilir.

# Faz 10 — revize 2

Revize 1'in 8 maddesi doğrulandı (build 0 uyarı, 438/438 test). Ekranda doğrulanan: Ayarlar penceresi yerleşimi; kaydet → kapat/aç → değerler korunuyor (klasör, host bütçesi 20, proxy Elle + kullanıcı/parola geri yükleniyor); `settings.json`'da kullanıcı adı/parola düz metin yok (DPAPI blob); varsayılan klasör Add penceresine geliyor; ön izleme "big.bin — 300 MB, Devam ettirilebilir: evet".

## Önemli
9. **Başarılı ön izlemeden sonra "Ekle" çöküyor** — ekranda: "The CancellationTokenSource has been disposed", öğe eklenmiyor. `AddUrlViewModel.cs:243-247`: `finally` CTS'yi dispose ediyor ama `_probeCts` alanı hâlâ ona işaret ediyor; pencere kapanırken `Dispose()` (ve sonraki her URL değişikliğinde `RefreshPreviewAsync`) atılmış CTS'ye `Cancel()` çağırıyor. Düzeltme: `finally`'de `if (_probeCts == cts) { IsProbing = false; _probeCts = null; }` ve sonra `cts.Dispose()`. Ayrıca `Add` sonucu (`Result`) pencere kapanma yolundaki bir istisnadan etkilenmemeli: `Dispose` içindeki `Cancel` `ObjectDisposedException`'a karşı güvenli olsun (ör. try/catch ya da yukarıdaki düzeltmeyle garanti). Aynı deseni Desktop'taki diğer CTS/zamanlayıcı kullanımlarında (ItemDetailsViewModel debounce, MainViewModel) kontrol et.

# Faz 10 — revize 3

Madde 9 doğrulandı (Ekle çalışıyor). Ekranda doğrulanan (yerel Range'li sunucu, bağlantı başı 256 KB/s): kaydırıcı 4→8 → İstenen/Verilen/Aktif 8, 8 segment, hız ~1→1,7 MB/s; 8→3 → İstenen/Verilen 3; duraklat/devam sonrası Aktif 3, 768 KB/s; öğe hız sınırı 1 MB/s → 1,97→1,03 MB/s; küresel sınır (durum çubuğu) → 1,96→1,02 MB/s; segment haritası bekleyen/aktif renkleri; 429 öğesinde Türkçe mesaj + "Daha az bağlantıyla devam et" → bağlantı 4→2 ve yeniden deneme; Mark-of-the-Web (ZoneId=3, sorgusuz HostUrl); dosya kaynakla bayt bayt aynı.

## Küçük (yapılacak)
10. **Hata kutusu görünmüyor.** Ayrıntı paneli sabit ~200 DIP yükseklikte; pencere ekranı kaplasa bile hata kutusu ve eylem düğmesi en altta, epey kaydırmadan görünmüyor. Düzeltme: (a) hata kutusu (mesaj + eylem düğmesi) panelin EN ÜSTÜNE, ad satırının hemen altına; (b) liste ile panel arasına `GridSplitter` (panel yüksekliği kullanıcı tarafından ayarlanabilir; makul `MinHeight`, liste için de `MinHeight`), panel varsayılan yüksekliği pencere yüksekliğiyle orantılı ya da ~260 DIP; (c) ScrollViewer kaydırma adımı normal olsun (fare tekeri bir tıkta birkaç satır kaydırmalı; şu an çok yavaş — iç içe ScrollViewer/`CanContentScroll` kontrol et).
11. **Bağlantı düşürmenin gecikmesi açıklanmıyor.** 8→3'te "Aktif: 8" uzun süre kalıyor (Faz 7 kararı: sürmekte olan istekler kesilmez). Aktif > Verilen iken bağlantı satırına kısa ipucu: "Fazla bağlantılar sürmekte olan parçalar bitince kapanır."

## Faz 13a — revize 1 (2026-12-05) — kapatıldı
inceleyici REVİZE: (1) pipe'ta 64 KiB taşmasında host yanıtsız çöküyordu → IpcProtocolException + son çare catch, değersiz `ok:false`; (2) Ekle penceresinde yalnız host karşılaştırılıyordu → `CaptureOptions.IsSameOrigin` (şema+host+port); nit'ler: cookie 0x20–0x7E, fileName `:<>|?*"` red, start=false'ta tarayıcı dosya adı, host .pdb yayından silindi. Hepsi uygulandı, 613 test.

## Faz 15a — revize 1 (Codex incelemesi, Opus onayıyla)
Kaynak: `docs/briefs/15a-codex-inceleme.md` (ayrıntı ve dosya:satır orada). Kapsam ve dosya sınırları `docs/briefs/15a.md` ile aynı. Motor kararları (bölme, retry, watchdog, eşzamanlılık) değişmez.

1. **Kritik — trace yolu çakışması.** `--trace` yolu hedef dosya, `.part` ya da journal ile aynıysa (tam yol, büyük/küçük harf duyarsız) indirme başlamadan hata ver. Dosya `FileMode.Create` ile kalabilir (aynı trace yoluyla tekrar koşmak serbest), ama çakışma kontrolü motor hedefi belirlendikten sonra, trace dosyası açılmadan önce yapılmalı. Sunucudan belirlenen hedef için de geçerli; gerekirse trace dosyası hedef belirlenince açılır (tembel açma).
2. **Yüksek — trace açıkken zamanlama.** `first_byte` kaydını `Touch`/`MarkBytes` sonrasına al. Hata `close` kaydını `catch when` süzgecinden çıkar; mevcut sınıflandırma/`EndAttempt` sonrasında yaz. Başarı `close`'u da `EndAttempt` sonrası.
3. **Yüksek — gizlilik.** Serbest hata metni (`message`) kayda girmesin. Yerine: hata türü (exception tipi adı), HTTP durumu, `SocketError` kodu, `HttpRequestError` değeri, BoltFetch hata kodu. Test: sunucu ReasonPhrase/gövdede Authorization, Cookie, özel header değeri ve tek başına `?sig=...` yankıladığında bunlar kayıtta yok.
4. **Yüksek — istek sayımı.** `HttpProbe` içindeki her gönderim (ilk probe, re-probe) ve yönlendirme adımları da kayda girsin: `ev: "request"` gibi; alanlar: evre (`probe`/`reprobe`/`segment`), yöntem, aralık, yönlendirme adımı, attempt. Amaç: trace'teki istek sayısı sunucu sayacıyla (`max2`'de ~27) karşılaştırılabilsin. `pre_http` adını `before_response_headers` yap. Başlık öncesi kopma için test ekle (mock sunucu bağlantıyı başlık göndermeden kapatırsa).
5. **Orta — olay sırası.** `concurrency` olayındaki `limit`/`user_limit` değerlerini geçişle aynı kilit altında al (yazım kilit dışında kalsın). `split` kararına, manager kilidi altında artan bir `decision` sıra numarası ekle. Watchdog olayına değerlendirilen denemenin `attempt` ve segmentini eylemden **önce** yakala.
6. **Orta — başlangıç/son olayları.** `download_start`/`download_end` bütün `DownloadAsync`'i kapsasın (probe hatası, hedef hazırlığı, Ctrl+C, son journal/SHA/taşıma hatası dahil; nihai sonuç doğru olsun). Worker özeti ayrı bir `transfer_end` olayı olarak kalabilir.
7. **Orta — yazıcı sağlamlığı.** Eşzamanlı `DisposeAsync` çağrıları aynı tamamlanma görevini beklesin. Kuyruk sınırlı olsun (örn. 64K satır; dolarsa düşür ve say). Disk hatası veya düşürülen olay varsa CLI indirme sonucunu değiştirmeden tek satır uyarı versin (`--quiet`'te de stderr'e). Test: hatalı akış ve eşzamanlı kapanış.
8. **Düşük — kapalıyken iş.** `traceStart` zaman okuması ve yalnız trace'e ait alan yazımları (`_segTry`, `_gotHeaders` vb.) trace null değilken yapılsın; `TryAcquire` taramasındaki ek bilgi yalnız `wantInfo` iken toplansın.
9. **Düşük — `slot_wait`.** Bekleme iptalle bittiğinde de olay yaz (`result: acquired|cancelled`). Aktif deneme yokken `attempt` 0 olsun (önceki `_attemptId` değil).

Bitince: `dotnet build` (0 uyarı) + `dotnet test` özeti; dosyaların satır sonlarını HEAD'deki gibi koru (bazıları CRLF, bazıları LF — Edit aracının dosyayı toptan çevirmediğini `git diff --stat` ile kontrol et).

## Faz 15a — revize 2 (Codex ikinci tur: `docs/briefs/15a-codex-inceleme2.md`)
Uygulanacak:
1. **Hedef yan dosyaları:** çakışma koruması tam eşleşme yerine şunu reddetsin: trace yolu hedefle aynı **ya da** `<hedef>.part` ile başlıyor (büyük/küçük harf duyarsız, tam yol). Böylece journal'ın geçici dosyası (`.part.idm.meta.tmp` vb.) da kapsanır.
2. **Hedef seçilmeden kapanış:** `{"t":` önekine bakarak ezme kaldırılsın. Hedef hiç seçilmediyse dosya `FileMode.CreateNew` ile açılsın; dosya zaten varsa yazılmasın ve CLI uyarısı verilsin. Hedef seçildiyse (koruma geçtiyse) mevcut davranış (`Create`) kalır.
Testler: `.part.idm.meta.tmp` yolu reddediliyor; probe hatasında var olan dosya değişmiyor.

Bilerek alınmayanlar (gerekçe):
- Madde 3 uçtan uca ReasonPhrase testi: serbest metin kaynağı tamamen kaldırıldı; mock sunucu ReasonPhrase desteklemiyor. Birim testi yeterli.
- Madde 5 kalan yarışlar (`SetUserLimit` araya girmesi, watchdog'un yeni attempt'i görmeden okuması): yalnız trace açıkken, teşhis doğruluğunu etkilemeyecek kadar nadir; motor kararını değiştirmez.
- Madde 6 null istek / meşgul `DownloadControl`: argüman hataları, indirme sayılmaz.
- Madde 8 `HttpStatus` yazımı ve `IsSlow` okuması: tek alan erişimi; maliyet eşleştirilmiş koşuyla ölçülecek.
- `HttpProbe.ProbeAsync` imza uyumluluğu: Core yalnız bu çözümdeki projelerce kullanılıyor, hepsi birlikte derleniyor; dış ikili uyumluluk hedefi yok.
