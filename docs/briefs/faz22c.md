# Brief: Faz 22c — Kutudan çıktığı gibi çalışsın (varsayılanlar + otomatik tarayıcı kaydı)

Bağlam: `PLAN.md` → "Faz 22" (22c). 22a (onay penceresi) ve 22b birleşti: uzantıdan gelen her yakalama artık masaüstünde
onay penceresiyle sorulur, `start` bayrağı yakalamalarda yok sayılır. Görünen ad PDM; kod adları BoltFetch.

## Uzantı (`extension/`)
- `settings.js` varsayılanları: `autoCapture: true` (şu an false). `extensions`, `minSizeMb: 1`, `sendCookies: false` aynen kalır.
- "Sormadan başlat" (`autoStart`) kaldırılır: popup'tan kutu ve açıklaması silinir, `background.js`'te `start` her zaman
  `false` gönderilir (masaüstü zaten soruyor). Kayıtlı eski `autoStart` değeri okunmaz/yok sayılır (temizlemek istersen
  `storage.local.remove("autoStart")` bir kez — zararsız).
- Popup'taki "Varsayılan kapalıdır…" açıklaması otomatik yakalama için "Varsayılan açıktır…" olarak güncellenir.
  Metinlerde ürün adı PDM, Türkçe ekler: PDM'ye, PDM'nin, PDM'de.
- `manifest.firefox.json` / Firefox yolu da aynı davranışı almalı (tek `settings.js` ise ek iş yok).
- Node testleri (`extension/` altındaki mevcut test düzeni) güncellenip çalıştırılır: varsayılan autoCapture true,
  gönderilen mesajda `start: false`.

## Masaüstü
- Açılışta (`App.xaml.cs` `OnStartup`, ana pencere gösterildikten sonra, UI'yi bloklamadan) tarayıcı kaydı sessizce
  kontrol edilir: `BrowserIntegration`/`BrowserRegistration.GetState()` kayıtlı ve doğru değilse **ve** bu exe'nin yanında
  `BoltFetch.NativeHost.exe` varsa `Register()` çağrılır. NativeHost yanında yoksa (Debug derlemesi) **hiçbir şeye
  dokunma** — yayın kaydını ezmesin. Hata olursa sessizce `Trace` + uygulama çalışmaya devam eder; kullanıcıya pencere yok.
- `--register-browser` / `--unregister-browser` yolları ve Ayarlar > Tarayıcı düğmeleri aynen kalır. Kullanıcı Ayarlar'dan
  "Kaldır" dediyse her açılışta yeniden kaydetmek onu yok sayar: bunu önlemek için `AppSettings`'e
  `AutoRegisterBrowser` (varsayılan true) ekle; Ayarlar'daki "Kaldır" bunu false yapar, "Kaydet" true yapar.
  Ayarlar dosyası geriye uyumlu olmalı (alan yoksa true).
- Mantığı test edilebilir küçük bir sınıfa koy (`BrowserAutoRegistration` gibi; `IBrowserRegistryStore` + dosya sistemi
  sahteleriyle test).

## Dokunabileceğin dosyalar
`extension/**`, `src/BoltFetch.Desktop/App.xaml.cs` (yalnız açılış çağrısı), `src/BoltFetch.Desktop/Services/BrowserIntegration.cs`,
`src/BoltFetch.Desktop/ViewModels/SettingsViewModel.cs`, `src/BoltFetch.Core/Integration/**`, `src/BoltFetch.Core/Settings/AppSettings.cs`
(+ SettingsStore gerekiyorsa), yeni `tests/BoltFetch.Tests/Phase22cTests.cs`, uzantı testleri.

## Testler ve güvenlik
- Kayıt: kayıtsız + NativeHost var → kaydeder; NativeHost yok → dokunmaz; başka yolu gösteriyor + NativeHost var → günceller;
  `AutoRegisterBrowser=false` → dokunmaz; Kaldır → false olur.
- **Testler gerçek HKCU'ya ve gerçek `%LOCALAPPDATA%` yoluna yazmasın** (sahte store + geçici klasör). Testler masaüstü exe'sini
  ya da NativeHost'u başlatmasın; arka plan iş parçacığından yakalanmamış istisna kaçmasın (kullanıcı ekranına Windows hata
  penceresi düşüyor).
- Sonunda `dotnet build` (0 uyarı) + `dotnet test` özet satırları. Sertifika yükleme hataları sandbox kaynaklıysa not et.

## Teslim
Commit atma. Değişen dosyalar + test özeti.
