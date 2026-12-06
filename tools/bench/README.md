# Karşılaştırmalı hız testi (Faz 14b)

```powershell
# Tek komut: sunucuyu başlatır, ölçer, sonuç yazar, geri yükler, temizler.
powershell -NoProfile -ExecutionPolicy Bypass -File tools\bench\Run-Bench.ps1 `
    -Rounds 7 -Warmup 1 -Clients BoltFetchCli,BoltFetchDesktop,IDM,MdmCli,MdmApp `
    -Scenarios all -Configs default,equal8 -VerifyCleanup

# Yalnız özeti yeniden üret:
powershell -NoProfile -ExecutionPolicy Bypass -File tools\bench\Summarize-Bench.ps1 -RunDir docs\bench\results\<klasör>
```

Çıktı `docs\bench\results\[<Label>-]<zaman>\`: `runs.csv`, `summary.csv`, `summary.md`, `machine.json`, `bench.log`,
(`-VerifyCleanup` ile) `cleanup-verify.txt` (yalnız karar + satır özeti; ham registry/kuyruk içeriği yazılmaz).

- **İstemciler:** `BoltFetchCli`, `BoltFetchDesktop` (çalışıyorsa atlanır), `IDM`, `MdmCli`, `MdmApp` (`-MdmDir`).
- **Konfigler:** `default` (herkes kendi varsayılanı: CLI 8, masaüstü 4, IDM 8, MDM 8), `equal8` (herkes 8; IDM ayarına dokunulmaz,
  MdmApp bağlantı sayısı ayarlanamadığı için yalnız `default`). `-Internet` ayrıca `internet` tablosu ekler (Hetzner + GitHub release).
- **Zaman:** komut -> hedef dosya tam boyutta ve `FileShare.None` ile açılabilir (10 ms yoklama). Masaüstü için `--add URL --start`
  yardımcı sürecinin başlatılması da süreye dahildir (kullanıcının gördüğü süre). Hash süre durduktan sonra.
- **Geri yükleme (`try/finally`):** `%LOCALAPPDATA%\BoltFetch` (yedek -> sil -> geri kopya, hash doğrulaması), IDM registry/`%APPDATA%\IDM`/DwnlData,
  MDM `%APPDATA%\misterdownloadmanager`. Süreç sert öldürülürse (`taskkill`) `finally` çalışmaz; yedekler `%TEMP%\boltfetch-bench\<zaman>` altında kalır.
- **Bilinen sınır:** IDM kayıt defterindeki çok satırlı `REG_SZ` değerleri (`CstmHdrs`) `reg import` ile geri yazılamaz; betik yalnız
  **yeni** alt anahtarları siler, mevcut anahtarlara dokunmaz (böylece bu değerler korunur).
- **Sert öldürmede (`taskkill`) `finally` çalışmaz; yedekler `%TEMP%\boltfetch-bench\<zaman>` altında kalır.** Elle geri yükleme: önce BoltFetch/IDM/MDM
  süreçlerini kapatın, sonra
  `desktop-backup\*` -> `%LOCALAPPDATA%\BoltFetch` (klasörü silip kopyalayın);
  `idm-backup\appdata\*` -> `%APPDATA%\IDM` (DwnlData'ya dokunmayın; test sırasında eklenen yeni dosyalar/alt anahtarlar silinir) ve
  `idm-backup\before.reg` ile `reg import` (**mevcut IDM alt anahtarlarını silmeyin**, yalnız testte eklenenleri; `CstmHdrs` çok satırlı değerler import edilemez);
  `mdm-backup\*` -> `%APPDATA%\misterdownloadmanager` (yedek yoksa klasör testten öncesinde yoktu: silin).
  Geri yükleme doğrulaması başarısız olursa betik yedekleri **silmez**, yolu ERROR olarak yazar ve çıkış kodu ≠ 0 olur.
- **IDM deneme sürümü pencereleri** ("Internet Download Manager" / "... Kaydı") varsayılan olarak kapatılır ve tur geçerli sayılır
  (`runs.csv` `nagClosed` sütunu); `-IdmStrictNag` ile bu pencere turu başarısız sayar.
  - Deneme sürümünün "X gününüz kaldı ... kayıt?" Evet/Hayır diyaloğu `WM_COMMAND` IDNO ile "Hayır" olarak yanıtlanır (girdi simülasyonu yok) ve `nagClosed` sütununda sayılır.
