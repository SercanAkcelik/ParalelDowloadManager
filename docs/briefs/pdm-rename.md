# Brief: Görünen ad BoltFetch → PDM

Ürünün kullanıcıya görünen adı **PDM** (uzun hali: **Parallel Download Manager**) oluyor. Yeni simgeler
(`src/BoltFetch.Desktop/Assets/BoltFetch.ico`, `extension/icons/*.png`) zaten üretildi; onlara dokunma.

## Değişecekler (yalnız kullanıcının gördüğü metinler)
- `src/BoltFetch.Desktop/**`: pencere `Title="BoltFetch"` → `Title="PDM"`; MessageBox başlıkları `"BoltFetch"` → `"PDM"`,
  `"BoltFetch — beklenmeyen hata"` → `"PDM — beklenmeyen hata"`; tepsi ipucu `$"BoltFetch — ..."` → `$"PDM — ..."`;
  Türkçe mesaj/ToolTip/Text içindeki "BoltFetch", "BoltFetch'in", "BoltFetch'e" → "PDM", "PDM'nin", "PDM'ye"
  (Türkçe ek uyumu: PDM "pe-de-me" okunur → PDM'nin, PDM'ye, PDM'yi, PDM ile).
- `src/BoltFetch.Core/NativeMessaging/NativeHostSession.cs`: kullanıcıya dönen hata metinleri.
- `src/BoltFetch.Core/Queue/DownloadManager.Run.cs:638` gibi kullanıcıya gösterilen `reason` metinleri.
- `src/BoltFetch.Core/Integration/BrowserRegistration.cs`: native host manifest `description` → "PDM tarayıcı entegrasyonu".
- `src/BoltFetch.Desktop/ViewModels/QueueAutomationViewModel.cs`: "BoltFetch kapanacak." → "PDM kapanacak."
- `extension/manifest.json`, `extension/manifest.firefox.json`: `name` → "PDM", `action.default_title` → "PDM",
  `description` içindeki ad → PDM. **Dosya bozuk kodlamalı görünürse** (ÄŸ gibi) mevcut baytları koru, yalnız adı değiştir;
  UTF-8 olarak doğru okunuyorsa öyle kalsın. `key` alanına dokunma.
- `extension/popup.html`, `popup.js`, `background.js`, `media.js`: kullanıcıya görünen metinler (başlık, durum mesajları,
  bağlam menüsü başlıkları, bildirim metinleri).
- `.csproj` dosyalarında varsa `<Product>`, `<AssemblyTitle>`, `<Description>` → PDM. Yoksa Desktop csproj'a
  `<Product>PDM</Product>` ve `<AssemblyTitle>PDM — Parallel Download Manager</AssemblyTitle>` ekle.
- `README.md`: başlık ve ürün adından bahseden düzyazı → PDM (komut örnekleri, exe adları, yollar aynı kalır).
  Başa bir satır ekle: "PDM (eski adıyla BoltFetch)".

## DOKUNMA (uyumluluk / veri kaybı riski)
- Namespace, sınıf, proje, assembly, exe, klasör ve dosya adları (`BoltFetch.*`, `BoltFetch.exe`, `BoltFetch.ico`).
- `%LOCALAPPDATA%\BoltFetch\...` yolları, kayıt defteri değer adları (`StartupRegistration.ValueName`), pipe/HWND adları
  (`BoltFetchTray` vb.), native messaging host kimliği, uzantı `key`'i, IPC sabitleri.
- User-Agent (`BoltFetch/{sürüm}`), `BoltFetchErrorCode`, `BoltFetchException`, JSON context adları.
- CLI çıktıları ve yardım metinleri (`src/BoltFetch.Cli`) — bu adımda kapsam dışı.
- Kod yorumları ve `<summary>` belgeleri — değiştirme.
- `docs/` altındaki geçmiş kayıtlar (PLAN.md, REVIEW.md, bench sonuçları).

## Testler
Değiştirdiğin metni doğrulayan test varsa (`tests/BoltFetch.Tests`), beklenen metni de güncelle. Sonra:
`dotnet build` ve `dotnet test` çalıştır; yalnız özet satırlarını raporla.

## Teslim
Commit atma. Sonunda değiştirdiğin dosyaların listesini ve test özetini yaz.
