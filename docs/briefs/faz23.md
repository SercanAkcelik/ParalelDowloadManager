# Brief: Faz 23 — Koyu tema (dark mode)

Görünen ad PDM; kod adları BoltFetch. Tüm arayüz metinleri Türkçe.

## İstek
Masaüstü uygulamasına koyu tema. Ayarlar > Genel'de **Tema: Sistem / Açık / Koyu** (varsayılan **Sistem** — Windows
"uygulama modu" ayarını izler: `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`).
Seçim kaydedilince **yeniden başlatmadan** tüm açık pencerelere uygulanır; Sistem seçiliyken Windows teması değişirse
(`SystemEvents.UserPreferenceChanged` ya da `WM_SETTINGCHANGE` "ImmersiveColorSet") uygulama da değişir.

## Yapılacaklar
- `src/BoltFetch.Desktop/Themes/Theme.xaml`'daki renkler (TextPrimary/Secondary/Tertiary, Surface, SurfaceAlt, Divider,
  Hover, Selected, Accent*, Success, Warning(+Background), Danger(+Background) ve dosyada sabit yazılmış diğer renkler)
  ayrı renk sözlüklerine taşınır: `Themes/Colors.Light.xaml`, `Themes/Colors.Dark.xaml`; `Theme.xaml` stilleri kalır.
  Çalışırken değişebilmesi için renk fırçalarına yapılan başvurular **DynamicResource** olur (Theme.xaml stilleri ve tüm
  pencere XAML'leri: MainWindow, AddUrlWindow, CaptureConfirmWindow, SettingsWindow, ChangeUrlWindow, CompletionWindow,
  CredentialsWindow, PowerCountdownWindow, ToolInstallWindow). Renk dışı kaynaklar (stiller, dönüştürücüler) StaticResource kalabilir.
- Koyu palet Windows 11 koyu görünümüne yakın: zemin ~#202020, yüzey ~#2B2B2B, alternatif ~#252525, ayraç ~#3A3A3A,
  hover ~#333333, seçili ~#1F3A56, metin #F2F2F2 / #C5C5C5 / #9A9A9A, vurgu #4CC2FF (üzerindeki metin koyu #000000 ya da
  okunur kontrastta), başarı #6CCB5F, uyarı #FCE100 (+ arka plan #433519), tehlike #FF99A4 (+ arka plan #442726).
  Metin/zemin kontrastı en az 4.5:1.
- Kodda sabit renk kullanan yerleri bul ve temaya bağla: özellikle `Controls/SegmentBar.cs` (parça ayracı `Brushes.White`
  → zemin rengi kaynağı), `Controls/SegmentMapControl.cs`, code-behind'da `Brushes.*`/`Color.FromRgb`, XAML'de `#...` sabit renkler.
  `OnRender` çizen kontroller tema değişince yeniden çizilmeli.
- Pencere başlık çubuğu da koyu olsun: `DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE=20, ...)` her pencere için
  (açılışta ve tema değişince). Başarısız olursa sessizce geç.
- Kaydırma çubukları, ComboBox açılır listesi, ContextMenu/menü, ToolTip, DataGrid başlıkları, TextBox seçim ve odak
  çerçeveleri, devre dışı durumlar koyu temada okunur olmalı (varsayılan WPF şablonları açık kalıyorsa stil ekle).
- Tepsi menüsü (TrayIcon) native menüyse dokunma.
- `AppSettings`'e `Theme` (enum `AppTheme { System, Light, Dark }`, varsayılan System); ayar dosyası geriye uyumlu (alan yoksa System).
  Ayarlar penceresine seçici; uygulama mantığı küçük, test edilebilir bir servis (`ThemeService`: istenen tema + sistem
  teması → etkin tema; sözlük değiştirme).

## Dokunabileceğin dosyalar
`src/BoltFetch.Desktop/**` (XAML'ler, Themes/, Controls/, Services/, SettingsWindow/SettingsViewModel, App.xaml(.cs) yalnız tema
başlatma), `src/BoltFetch.Core/Settings/AppSettings.cs` (yalnız `Theme` alanı — paralel bir iş aynı dosyaya `AutoRegisterBrowser`
ekliyor, satırlarını küçük tut), yeni `tests/BoltFetch.Tests/Phase23Tests.cs`. `extension/` ve Core'un geri kalanına dokunma.

## Testler
- Etkin tema çözümü (System+sistem koyu → Koyu, Light/Dark sabit), ayarların geriye uyumluluğu (Theme alanı yok → System),
  iki renk sözlüğünün aynı anahtar kümesine sahip olması (bir anahtar eksikse test düşsün).
- WPF pencere testleri yazarsan: ayrı STA iş parçacığı, istisnalar yakalanıp teste aktarılır, `Application.Run` yok, uygulama
  exe'si başlatılmaz. **Arka plan iş parçacığından yakalanmamış istisna kaçmasın** — kullanıcının ekranına Windows hata
  penceresi düşüyor.
- Sonunda `dotnet build` (0 uyarı) + `dotnet test` özet satırları. Sertifika yükleme hataları sandbox kaynaklıysa not et.

## Teslim
Commit atma. Değişen dosyalar, koyu temada elle bakılması gereken ekranların listesi ve test özeti.
