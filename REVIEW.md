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
