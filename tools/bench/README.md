# Karşılaştırmalı hız testi (Faz 14b)

```powershell
# Tek komut: sunucuyu başlatır, ölçer, sonuç yazar, geri yükler, temizler.
powershell -NoProfile -ExecutionPolicy Bypass -File tools\bench\Run-Bench.ps1 `
    -Rounds 7 -Warmup 1 -Clients BoltFetchCli,BoltFetchDesktop,IDM,MdmCli,MdmApp `
    -Scenarios all -Configs default,equal8 -VerifyCleanup

# Yalnız özeti yeniden üret:
powershell -NoProfile -ExecutionPolicy Bypass -File tools\bench\Summarize-Bench.ps1 -RunDir docs\bench\results\<klasör>
```

Ölçülen PDM sürümleri `publish\cli` ve `publish\desktop` altından okunur; güncel kodla ölçmeden önce yeniden derle:

```powershell
dotnet publish src/BoltFetch.Cli -c Release -o publish\cli
dotnet publish src/BoltFetch.Desktop -c Release -p:PublishProfile=win-x64 -o publish\desktop
```

Çıktı (Git'e girmez) `docs\bench\results\[<Label>-]<zaman>\`: `runs.csv`, `summary.csv`, `summary.md`, `machine.json`, `bench.log`,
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

## Faz 15a2

### Turlar arasında durdurma

Koşu sürerken betiğin yazdığı sonuç klasöründe boş bir STOP dosyası oluşturun. Özel bir işaret kullanmak için önce koşuyu `-StopFile .\bench.stop` ile
başlatın ve ayrı bir PowerShell oturumunda şu komutu çalıştırın. Göreli `-StopFile` yolu, koşuyu başlattığınız dizine göre çözülür.

```powershell
New-Item -ItemType File -Path .\bench.stop
```

İşaret görüldüğünde bütün istemcilerin o turdaki işi tamamlanır. Betik CSV ve Markdown özetlerini yazar, ardından sunucuyu kapatır, ayarları geri
yükler ve geçici dosyaları temizler. Sonuç `machine.json` içinde `stopped`, `stopFile` ve `notes` alanlarına ve Markdown özetindeki notlara yazılır.
İşaret ilk turdan önce varsa CSV'ler yalnız sütun başlıklarını içerir. Aynı özel işaret yoluyla yeniden koşmadan önce işaret dosyasını kaldırın.

### İnternet ön kontrolü

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\bench\Run-Bench.ps1 -Clients BoltFetchCli -Scenarios tiny -Rounds 1 -Warmup 0 -Internet
```

Yerel koşulardan sonra, her internet hedefine ilk 1 MiB için bir Range GET gönderilir. Ön kontrolün süre sınırı 10 saniye, asgari hızı 256 KiB/sn'dir
(istek başlangıcından gövdenin sonuna kadar). HTTP 403/429, geçersiz Range yanıtı, düşük hız veya istek hatasında hedef atlanır. Nedenler
`machine.json` içindeki `internetSkipped` ve `notes` alanlarına ve Markdown özetindeki notlara yazılır. Tek GET, sekiz bağlantıdaki 429'u sınamaz.
Ön kontrol yalnız açıkça kısıtlı sunucuları elemek içindir.

### Taban sürümle eşleştirilmiş koşu

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\bench\Run-Bench.ps1 -Clients BoltFetchCli -BaselineCliPath publish\baseline-15a\boltfetch.exe -Scenarios slow1of3,max2 -Configs default,equal8 -Rounds 5 -Warmup 1
```

Göreli taban exe yolu depo kökünden çözülür. Taban yolu verilince `BoltFetchCliBase` ve henüz seçilmediyse `BoltFetchCli` eklenir. İkisi de
uygunsa aynı senaryo ve turda art arda, aynı bağlantı ayarıyla çalışır. İlk turda güncel CLI önce çalışır, sonraki turda sıra tersine döner.
Isınma turları da sıraya dahildir. Taban sürüm özetlerde ayrı satır alır. Exe yaşı uyarısı güncel sürüm için geçerlidir.
Faz 15 karşılaştırmalarını trace kapalıyken yapın.

### Ek CLI argümanları ve trace

```powershell
# Mevcut Windows PowerShell oturumundan dogrudan bir dizi gecirin.
& .\tools\bench\Run-Bench.ps1 -Clients BoltFetchCli -Scenarios slow1of3,max2 -Configs default,equal8 -Rounds 1 -Warmup 0 -CliExtraArgs @(
    '--trace', '{outdir}\trace\{scenario}-{config}-{round}.jsonl'
)
```

`-CliExtraArgs` içindeki her öğe, yalnız güncel `BoltFetchCli` komutuna ayrı bir argüman olarak eklenir. `{outdir}` zaman damgalı koşu
klasörünün tam yoluna, `{scenario}`, `{config}` ve `{round}` ilgili koşu değerlerine dönüşür. Tur numarası 1'den başlar ve ısınmayı içerir.
`--trace` yolunun üst klasörü gerektiğinde oluşturulur. Trace üretimi için CLI sürümünün bu seçeneği desteklemesi gerekir. `pause` senaryosunda
indirme ve devam çağrıları aynı tur değerleriyle aynı argümanları alır.

## Faz 17d — Ekleme yollarının gecikmesi

Yayımlanmış masaüstü, NativeHost ve CLI exe'leriyle Windows PowerShell 5.1'de çalıştırın. Başlamadan önce BoltFetch
masaüstünü ve ölçülecekse MDM'i kapatın. Farklı bir MDM kurulumu için ölçüm komutuna `-MdmDir <klasör>` ekleyin.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\bench\Measure-AddPath.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\bench\Measure-AddPath.ps1 -DryRun
```

Her yol için varsayılan 20 tekrar ve 2 ısınma turu çalışır. Betik açık masaüstüne `--add URL --start` ve NativeHost
ile eklemeyi, kapalı masaüstüne `--add` ile eklemeyi, CLI'ı ve varsa MDM'in `/d` çağrısını karşılaştırır.
16 KiB'lık yerel hedefte ilk GET/HEAD, ekleyen sürecin çıkışı ve NativeHost'ta gönderimden yanıt çerçevesine
geçen süre kaydedilir. Soğuk tur, uygulama kapalıyken başlar ve normal işletim sistemi önbelleklerini kullanır.
Bu turdaki süreç çıkışı, betiğin uygulamayı kapatmasını da içerir. Pipe kullanmadan çıkan denemeler süreç ve
çalışma zamanı yükünü yaklaşık gösterir. Pipe'a bağlanma anı bu ölçümde doğrudan gözlenmez.

`docs\bench\results\addpath-<zaman>\runs.csv` zaman damgalarını ve hata durumlarını, `summary.md` medyan, p90,
min–maks ve geri yükleme kontrollerini içerir. Özet konsola da yazılır. `-DryRun` yerel HTTP üzerinden CLI'ı ve
NativeHost çerçeve okuma/yazmasını sınar. Masaüstü ve MDM profillerini açmadan çalışır.

Normal bitişte veya yakalanan hatada profiller geri yüklenir ve dosya hash'leri karşılaştırılır. Betik sert
sonlandırılırsa önce ölçüm uygulamalarını kapatın. Başlangıçta profil varsa özgün klasör, aynı dizindeki
`.addpath-<zaman>-<pid>` ekli adla saklanır. Ölçüm profilini kaldırdıktan sonra bu klasöre özgün adını verin.
Başlangıçta profil yoksa yalnız ölçümde oluşturulan profili kaldırın. Başlangıçtaki `Run\BoltFetch` değeri ve
kayıt türü, geçici `boltfetch-addpath-*` dizinindeki `desktop-run-before.clixml` dosyasında bulunur.
