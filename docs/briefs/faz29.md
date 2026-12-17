# Faz 29 — BoltFetch → PDM ad değişikliği (1.0 öncesi)

Kullanıcı kararı (2026-12-17): 1.0 doğrudan PDM adlarıyla çıkacak; kapsam "her şey" (görünen adlar + kod içi adlar).
Geçmiş belgeler (PLAN.md'nin eski faz bölümleri, docs/briefs/*, REVIEW-ARSIV.md, TEST-RC*.md) olduğu gibi kalır.
Yerelde duran ama Git dışı `tools/bench/*` (BenchServer hariç) ve `docs/bench/` dokunulmaz.

## 29.1 Kod içi adlar (mekanik)
- Projeler ve klasörler: `src/BoltFetch.{Core,Cli,Desktop,NativeHost}` → `src/Pdm.{Core,Cli,Desktop,NativeHost}`,
  `tests/BoltFetch.Tests` → `tests/Pdm.Tests`, `BoltFetch.sln` → `Pdm.sln`. `git mv` kullan (geçmiş korunsun).
- Namespace'ler `BoltFetch.*` → `Pdm.*`; tipler `BoltFetchException` → `PdmException`, `BoltFetchErrorCode` → `PdmErrorCode`,
  diğer `BoltFetch*` tip/üye adları da `Pdm*`.
- `tools/bench/BenchServer` csproj/namespace referansları; `Directory.Build.props`, PublishProfiles, InternalsVisibleTo,
  `global.json` vb. derleme dosyaları.
- Satır sonları: her dosya HEAD'deki satır sonunu korusun (çoğu LF; karışmasın).

## 29.2 Görünen adlar
- Masaüstü exe: `BoltFetch.exe` → `PDM.exe` (AssemblyName). CLI: `boltfetch.exe` → `pdm.exe` (komut adı, yardım metinleri,
  `BenchmarkRunner` içindeki "boltfetch" aracı adı → "pdm"). Native host exe: `BoltFetch.NativeHost.exe` → `PDM.NativeHost.exe`.
- User-Agent varsayılanı `BoltFetch/x` → `PDM/x`.
- Native messaging host adı `com.boltfetch.host` → `com.pdm.host` (BrowserExtension.HostName, uzantıdaki `settings.js`,
  manifest/host json dosyaları). Uzantı kimliği (allowed_origins) değişmez. Uzantı menü kimliği `boltfetch-download` → `pdm-download`.
- Tek kopya mutex/pipe adları `BoltFetch.Desktop.*` → `PDM.Desktop.*`.
- Başlangıçta çalıştır (Run) değeri `BoltFetch` → `PDM`.
- yt-dlp ara klasörü `.boltfetch-<id>` → `.pdm-<id>`.
- Pencere başlıkları, tepsi, bildirim, hata metinlerinde kalan "BoltFetch" yazıları → "PDM".
- README: "PDM (eski adıyla BoltFetch)" bir satır kalabilir; komutlar ve yollar yeni adlarla.

## 29.3 Geçiş (kritik — mevcut kullanıcı verisi kaybolmamalı)
Uygulama ilk açılışta (Desktop başlangıcı; CLI ve NativeHost da aynı yardımcıyı kullanabilir) bir kez:
1. **Veri klasörü:** `%LOCALAPPDATA%\PDM` yoksa ve `%LOCALAPPDATA%\BoltFetch` varsa → eski klasörün içeriğini yenisine
   **kopyala** (settings.json, theme.json, queue.json, tools\ffmpeg, tools\yt-dlp vb.), sonra eski klasöre dokunma
   (silme/yeniden adlandırma yok; kullanıcının ayrıca `BoltFetch.yedek-*` klasörü de var, ona hiç dokunma).
   Kopyalama yarıda kalırsa (hata) yeni klasör tutarsız kalmamalı: geçici klasöre kopyala → tamamlanınca `PDM`'e yeniden adlandır.
   `PDM` zaten varsa hiçbir şey yapma.
2. **Tarayıcı köprüsü:** yeni `com.pdm.host` kayıtları (Chrome/Edge/Firefox HKCU anahtarları + native-host json'ları
   `%LOCALAPPDATA%\PDM\native-host`) yazılır; eski `com.boltfetch.host` HKCU anahtarları silinir (eski json dosyaları eski klasörde kalabilir).
3. **Başlangıç kaydı:** Run altında `BoltFetch` değeri varsa → silinir, ayar açıksa `PDM` değeri yeni exe yoluyla yazılır.
4. **Kuyruktaki yarım indirmeler:** `.part` + `.part.idm.meta` adları değişmiyor (sorun yok). Yarım yt-dlp öğeleri için eski
   `.boltfetch-<id>` klasörü varsa onu kullan ya da `.pdm-<id>`'ye taşı (devam bozulmasın).
5. Kimlik bilgileri (DPAPI, kullanıcı kapsamı) olduğu gibi okunabilmeli; şifreleme "entropy"si ad içeriyorsa eski değerle
   okuyup yeniyle yazma yolunu düşün (varsa).
Geçiş idempotent olmalı ve testlenmeli (geçici LOCALAPPDATA kökü enjekte edilerek; gerçek kullanıcı klasörüne testte dokunma).

## Testler
- Tüm testler yeni adlarla geçer (`dotnet test` tam).
- Geçiş testleri: eski klasör → yeni (içerik birebir), yeni varsa dokunulmaz, yarıda kalan kopya, tekrar çalıştırmada değişiklik yok;
  köprü kayıt yollarının yeni adı; Run değeri taşıma (registry erişimi soyutlanmışsa sahte depo ile).
- Uzantı testleri: `node tools/extension/test-media.mjs`.
- `git grep -i boltfetch` sonucu yalnız: geçmiş belgeler, geçiş kodundaki eski ad sabitleri, README'deki "eski adıyla" satırı.

## Uygulama notları
- Geçiş kodu: `src/Pdm.Core/Migration/` (`LegacyNames`, `DataDirectoryMigration`), `BrowserRegistration.MigrateLegacyRegistration`, `StartupRegistration.Apply` (eski Run değerini siler), `DownloadManager.YouTubeStagingDirectory` (`.boltfetch-<id>` → `.pdm-<id>`).
- Veri klasörü geçişi `App.OnStartup` başında (kayıt komutundan ve tek-örnek denetiminden önce) çalışır. Başarısızsa `PDM` oluşturulmaz, hata kutusu + çıkış kodu 7; sonraki açılışta yeniden denenir. CLI/NativeHost çağırmaz.
- Bilinçli olarak DEĞİŞMEYENLER (uyumluluk): DPAPI entropy `BoltFetch.Queue.v1` (`ISecretProtector`), Firefox uzantı kimliği `boltfetch@boltfetch.app` (`BrowserExtension.FirefoxId`, `manifest.firefox.json`).
- Kalan `git grep -i boltfetch` (geçmiş belgeler dışı): README "eski adıyla" satırı ve geçiş notu, `docs/kontrol-listesi.md` geçiş maddesi (varsa), `LegacyNames`, geçiş kodu/test yorumları ve kullanıcıya gösterilen hata metni, yukarıdaki iki sabit.
