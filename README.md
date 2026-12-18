# PDM

PDM (eski adıyla BoltFetch)

PDM, çok bağlantılı (work-stealing segmentli), devam ettirilebilir ve güvenli bir komut satırı indirme yöneticisidir. .NET 10 ile yazılmıştır; çekirdek (`Pdm.Core`) Native AOT uyumludur ve CLI tek bir yerel `pdm.exe` olarak yayımlanabilir.

Mimari kurallar için `TASARIM.md`, faz takibi için `PLAN.md` dosyalarına bakın.

## Özellikler

- Paralel Range istekleriyle indirme; yavaşlayan bağlantının kuyruğunu boşta kalan bağlantı "çalar" (work-stealing).
- Devam ettirme: `.part` + `.idm.meta` journal'ı; journal'daki ofset hiçbir zaman diske yazılandan büyük değildir.
- `If-Range` ile uzak dosyanın değişmediğinin doğrulanması; güvenilir doğrulayıcı yoksa otomatik resume yapılmaz.
- SHA-256 / SHA-512 doğrulama (`--sha256`, `--hash`); uyuşmazlıkta dosya nihai ada taşınmaz.
- Toplam hız sınırı (`--max-speed`), HTTP/1.1, HTTP/2 ve (QUIC varsa) HTTP/3 seçimi.
- Süresi dolan imzalı URL'lerde (403/410) otomatik yeniden probe.
- Dosya adı temizleme (path traversal, Windows ayrılmış adları), FAT32 / boş alan ön kontrolleri.
- `probe` ile sunucu yeteneklerini inceleme, `benchmark` ile aria2c / curl karşılaştırması.
- Canlı Spectre ilerleme çubuğu; çıktı yönlendirilmişse ya da `--quiet` ile sade çıktı.
- Masaüstü uygulaması (WPF, yalnız Windows): kuyruk, tarayıcı yakalamasında onay penceresi, parça çubuğu, ayrıntı paneli, sürükle-bırak, pano izleme, tepsi, tamamlanma bildirimi ve açık/koyu tema. Ayrıntılar aşağıda.

## Derleme ve test

Gereksinim: .NET SDK 10.0.404 (`global.json` ile sabitlenmiştir).

```
dotnet build -warnaserror
dotnet test
```

### Native AOT yayını

```
dotnet publish src/Pdm.Cli -c Release -r win-x64
```

Çıktı: `src/Pdm.Cli/bin/Release/net10.0/win-x64/publish/pdm.exe`.
Native AOT için MSVC bağlayıcısı (Visual Studio "Desktop development with C++" iş yükü) gerekir. `vswhere.exe` PATH'te
değilse `C:\Program Files (x86)\Microsoft Visual Studio\Installer` dizinini PATH'e ekleyin.

## Masaüstü uygulaması (Windows)

Masaüstü uygulaması aynı indirme çekirdeğini WPF arayüzüyle sunar. `PDM.exe` ve tarayıcı entegrasyonu için yanındaki `PDM.NativeHost.exe` olarak yayımlanır; aynı anda yalnız bir uygulama örneği çalışır.

### Kurulum

`PDM.exe` self-contained'dir (.NET kurulumu gerekmez, yaklaşık 155 MB — hızlı açılış için ön derlenmiş (R2R) ve sıkıştırmasız); tarayıcı entegrasyonu için yanındaki küçük `PDM.NativeHost.exe` (Native AOT) ile birlikte aynı klasörde kalmalıdır. Üretmek için depo kökünde PowerShell ile `.\build\publish.ps1` çalıştırın.

Çıktılar `publish\` altına yazılır: masaüstü `publish\desktop\PDM.exe`, CLI (Native AOT) `publish\cli\pdm.exe`.

### Ekran görüntüsü

![PDM ana pencere](docs/ekran.png)

### Temel kullanım

- **Ekleme:** `+ Ekle` ile bir ya da birden çok URL girin; hedef klasörü, dosya adını ve isteğe bağlı SHA-256 özetini ön izlemeden sonra belirleyip "Hemen başlat" ya da "Kuyruğa ekle (duraklatılmış)" seçin.
- **Araç çubuğu:** `+ Ekle`, **Devam**, **Duraklat** ve **Kaldır** (seçilenleri listeden kaldırır, dosyalar silinmez). Sağda **İndirmeler / Geçmiş** geçişi, **Ayrıntılar**, Ayarlar (dişli) ve **Diğer** (⋯) menüsü bulunur.
- **Duraklat / devam:** Duraklatılan indirme `.part` ve journal sayesinde, PDM kapatılıp açılsa da kaldığı yerden devam eder.
- **Diğer menüsü (⋯):** Hepsini başlat, Hepsini duraklat, Kuyruk bitince (Hiçbiri / Çık / Uyku / Kapat), küresel hız sınırı, Zamanlayıcı ve Ayarlar.
- **Sağ tık menüsü:** Devam, Duraklat, Dosyayı aç, Klasörde göster, Ayrıntılar, Adresi değiştir, Kimlik bilgisi, Listeden kaldır ve Dosyayla birlikte sil.
- **Ayrıntı paneli:** **Ayrıntılar** düğmesiyle açılıp kapanır. Seçili indirmenin segment haritası, bağlantı sayısı ve hız sınırı, kaynak ve nihai URL, doğrulayıcı, sayaçlar ve hata açıklaması burada görünür.
- **Geçmiş:** Tamamlanan indirmeler PDM yeniden açıldığında **Geçmiş** görünümüne taşınır ve ana liste sade kalır. Geçmiş'te ada ya da klasöre göre arama yapılabilir; sağ tıkla dosya veya klasör açılır, kayıt geçmişten ya da dosyasıyla birlikte silinir.
- **Sürükle-bırak:** Explorer'dan bir `.url` dosyası, tarayıcıdan bir bağlantı ya da seçili metin ana pencereye bırakıldığında URL ekle penceresi dolu açılır.
- **Pano izleme:** Varsayılan kapalıdır; Ayarlar'dan açılır. Açıkken panoya kopyalanan indirme URL'si bildirim ya da öneri olarak sunulur.
- **Tepsi:** Pencereyi kapatmak (X / Alt+F4) ya da küçültmek uygulamayı tepsiye gönderir; indirmeler ve tarayıcı yakalamaları arka planda sürer, ilk seferde bir kez bilgi balonu çıkar. Simgeye tıklayınca (ya da sağ tık > "PDM'yi aç") pencere geri gelir. Uygulamadan çıkmak için tepsi simgesine sağ tık > **Çık**; indirme sürüyorsa onay sorulur ve indirmeler sonraki açılışta kaldığı yerden sürer. Ayarlar > Genel > "Kapat düğmesi PDM'yi tepsiye küçültsün" kapatılırsa X doğrudan çıkar. Windows yeni simgeleri gizli simgeler alanına koyar; görev çubuğunda kalıcı görünmesi için oradan sürükleyin.
- **Tamamlanma bildirimi:** İndirme bittiğinde tepsi balonuyla bildirilir.

### Komut satırı (masaüstü)

```
PDM.exe --minimized
PDM.exe --add URL
PDM.exe --add URL --start
```

- `--minimized`: uygulamayı tepside gizli başlatır.
- `--add URL`: URL'yi çalışan örneğe gönderir; orada bu URL ile dolu bir "URL ekle" penceresi açılır. Örnek çalışmıyorsa uygulama başlatılır.
- `--add URL --start`: URL'yi diyalog açmadan doğrudan kuyruğa ekleyip başlatır.
- İkinci `PDM.exe` çağrısı yeni bir örnek açmaz; istek çalışan örneğe iletilir.
- Geçersiz URL'de çıkış kodu 2 döner ve bir hata kutusu gösterilir.

### Ayarlar

Ayarlar penceresinden şunlar yönetilir:

- İndirme klasörü, eşzamanlı indirme sayısı, öğe başına bağlantı sayısı (varsayılan 8) ve host başına bağlantı bütçesi.
- Hız sınırı (öğe ve küresel).
- Proxy: sistem proxy'si, kapalı (`none`) ya da elle adres. Proxy parolası DPAPI ile şifrelenir; `settings.json` içinde düz metin yoktur.
- User-Agent (varsayılan `PDM/{sürüm}`) ve SHA-256 doğrulama.
- Pano izleme (varsayılan kapalı).
- Windows ile başlat.

### Dosya konumları

- `%LOCALAPPDATA%\PDM`: `queue.json` (kuyruk), `settings.json` (ayarlar) ve diğer uygulama verisi.
- Eski adla (BoltFetch) kullanıyorsanız: ilk açılışta `%LOCALAPPDATA%\BoltFetch` içeriği `%LOCALAPPDATA%\PDM` altına kopyalanır (eski klasöre dokunulmaz, silinmez), eski tarayıcı kaydı (`com.boltfetch.host`) yenisiyle değiştirilir ve eski "Windows ile başlat" değeri (`BoltFetch`) silinir. `PDM` klasörü zaten varsa kopyalama yapılmaz.
- İndirme hedefinin yanında geçici dosyalar: `.part` (veri), `.idm.meta` (devam journal'ı) ve `.lock` (indirme sürerken hedefi kilitler).

### Kaldırma

Uygulamayı kapatın, ardından:

1. Windows ile başlat ayarını kapatın, ya da Run değerini silin:

   ```
   Remove-ItemProperty -Path HKCU:\Software\Microsoft\Windows\CurrentVersion\Run -Name PDM -ErrorAction SilentlyContinue
   ```

2. Veri klasörünü silin (kuyruk ve ayarlar da gider):

   ```
   Remove-Item -Recurse -Force "$env:LOCALAPPDATA\PDM"
   ```

3. Tarayıcı entegrasyonunu kaydettiyseniz kaldırın (aşağıdaki "Tarayıcı entegrasyonu" > Kaldırma) ve Chrome/Edge'den uzantıyı silin.

4. `PDM.exe` ve `PDM.NativeHost.exe` dosyalarını silin.

## Tarayıcı entegrasyonu (Chrome/Edge)

`extension/` klasöründeki Manifest V3 uzantısı, tarayıcıdaki bağlantıları ve indirmeleri PDM'ye gönderir. Mağazada yayımlanmaz; paketlenmemiş uzantı olarak yüklenir.

### Kurulum

1. PDM'yi yayın klasöründen (`PDM.exe` ile `PDM.NativeHost.exe` yan yana) bir kez açın: tarayıcı kaydı açılışta kendiliğinden yapılır (yönetici gerekmez, yalnız HKCU). Elle yapmak için `PDM.exe --register-browser` ya da Ayarlar > Tarayıcı > Kaydet. Ayarlar'dan "Kaldır" derseniz otomatik kayıt da kapanır.
2. Chrome'da `chrome://extensions`, Edge'de `edge://extensions` (Chromium tabanlı Opera'da `opera://extensions`) sayfasını açın, Geliştirici modu'nu açın, "Paketlenmemiş öğe yükle" ile depodaki `extension` klasörünü seçin.
3. Uzantı kimliği `ifbafkhbhlfifffhpiihnnfaocgadlfc` olarak görünmelidir (sabittir; PDM yalnız bu kimliğe izin verir). Farklıysa uzantı PDM'ye bağlanamaz.

### Kullanım

- **Onay penceresi:** uzantıdan gelen her indirme PDM'de küçük bir pencereyle sorulur: dosya adı (düzenlenebilir), boyut, kayıt klasörü (Değiştir), video ise kalite; **İndir** (hemen başlar), **Sonra indir** (kuyruğa duraklatılmış eklenir), **İptal** (hiçbir şey eklenmez).
- **Aynı indirme / dosya zaten var:** onay penceresi çakışmayı da gösterir. Aynı adres aynı klasörde henüz bitmemişse: **Mevcut indirmeyi göster ve devam ettir** (varsayılan) ya da **Numaralandırılmış adla yeni indirme ekle**. Dosya zaten varsa (ya da aynı indirme önceden bitmişse): **Numaralandırılmış adla ekle** (`ad (1).ext`, varsayılan), **Üzerine yaz** ya da **Mevcut dosyayı göster**. "Seçimimi hatırla" işaretlenirse seçim sonraki pencerelerde önceden işaretli gelir; Ayarlar > Genel'deki "Aynı indirme listedeyse" ve "Dosya zaten varsa" ile değiştirilir.
- **Üzerine yaz güvenliği:** yalnız normal dosyalarda sunulur (HLS/DASH/YouTube'da yok). Yeni dosya önce numaralı adla iner; eski dosyaya ancak indirme tamamlanıp doğrulandıktan sonra dokunulur. Eski dosya açık/kilitliyse, onaydan sonra değiştiyse ya da başka bir indirme aynı dosyayı hedefliyorsa üzerine yazılmaz: yeni dosya numaralı adla kalır ve bir not gösterilir. Üzerine yazılan dosyanın eski satırında "Dosyayla birlikte sil" yeni dosyayı silmez.
- **Bağlam menüsü:** bağlantı, resim, video ya da ses üzerinde sağ tık > "PDM ile indir". PDM kapalıysa otomatik açılır. Yalnız http/https adresleri desteklenir (blob:, data:, file: yok sayılır ve simgede "!" rozeti çıkar).
- **Otomatik yakalama** varsayılan olarak açıktır ve kayıtlı tercihler korunur. Varsayılan dosya türleri `zip, rar, 7z, tar, gz, exe, msi, iso, dmg, pkg, deb, apk, mp4, mkv, avi, mov, mp3, flac, pdf, bin, dat, img, bz2, xz, tgz, zst, cab, msix, appx, jar, webm, wmv, flv, m4v, m4a, aac, wav, ogg, epub` uzantılarını kapsar. Boyut eşiğine uyan indirmeler Chromium'da kayıt penceresinden önce PDM'ye gönderilir. Firefox paketinde indirme önce duraklatılır. PDM isteği kabul ederse tarayıcı indirmesi iptal edilir, aksi halde tarayıcı devralır.
- **Hatalar:** uzantı simgesinde "!" rozeti çıkar; simgenin üzerine gelince ya da açılır pencerede hata metni görünür.

### Ayarlar (uzantı açılır penceresi)

- Otomatik yakalama (aç/kapa), yakalanacak uzantı listesi ve en küçük boyut (varsayılan 1 MB; boyutu bilinmeyen indirmelerde yalnız uzantıya bakılır).
- "Cookie'leri aktar": varsayılan kapalı.

### Güvenlik notları

- Cookie varsayılan olarak aktarılmaz. Açılırsa tarayıcı tüm sitelere erişim izni ister; yalnız indirilen adresin cookie'leri ve Referer gönderilir. Seçeneği kapatınca izin geri alınır.
- PDM kuyruğa kaydedilen cookie/başlıkları DPAPI ile şifreler; arayüzde ve günlüklerde gösterilmez. Çapraz köken yönlendirmede cookie düşer.
- Native host yalnız bu uzantı kimliğine açıktır; mesaj boyutu sınırlıdır ve doğrulanır. Cookie/URL değerleri tarayıcı konsoluna yazılmaz.

### Kaldırma

- `PDM.exe --unregister-browser` (ya da Ayarlar > Tarayıcı entegrasyonu > Kaldır) kaydı siler. Elle: `HKCU\Software\Google\Chrome\NativeMessagingHosts\com.pdm.host` ve `HKCU\Software\Microsoft\Edge\NativeMessagingHosts\com.pdm.host` anahtarlarını ve `%LOCALAPPDATA%\PDM\native-host\com.pdm.host.json` dosyasını silin.
- Uzantıyı `chrome://extensions` / `edge://extensions` sayfasından kaldırın.

## Kullanım

```
pdm download <url> [-o yol] [-c 8] [-H "Ad: Değer"]... [-b cookie] [--sha256 HEX | --hash [sha256:|sha512:]HEX]
                         [--http 1|2|3] [--user-agent DEĞER] [--max-speed 500K|10M|1.5MB] [--keep-headers-on-redirect]
                         [--proxy URL|none] [--force-resume] [--no-resume] [--overwrite] [--quiet] [--verbose]
pdm resume   <url> [-o yol] [ağ/aktarım seçenekleri]
pdm probe    <url> [-H ...] [-b ...] [--user-agent ...] [--http ...] [--keep-headers-on-redirect] [--proxy URL|none]
pdm benchmark <url> [-n 8] [--runs 3] [--tools pdm,aria2c,curl]
```

### download

```
pdm download https://example.com/big.iso -o D:\Indirilenler\ -c 16
pdm download https://example.com/a.zip --sha256 3f2a... --max-speed 5M
pdm download https://api.example.com/f -H "Authorization: Bearer TOKEN" -o f.bin
```

`-o` bir dizinse (sonu `\` ya da `/`, ya da var olan dizin) dosya adı sunucudan (temizlenerek) alınır. Hedef doluysa
`ad (1).uzantı` seçilir; `--overwrite` üzerine yazar. `--max-speed` birimleri 1024 tabanlıdır (K = 1024).
Ctrl+C ilk basışta tamponları yazıp journal'ı bırakarak duraklatır ve devam komutunu yazar; ikinci basış zorla çıkar.

### resume

```
pdm resume https://example.com/big.iso -o D:\Indirilenler\big.iso
```

Devam edilecek journal yoksa hata verir (çıkış kodu 7). Güvenilir doğrulayıcı yoksa `--force-resume` gerekir.

### probe

```
pdm probe https://example.com/big.iso
```

Nihai URL, boyut, Range desteği, ETag (güçlü/zayıf), Last-Modified, Date, `If-Range` için kullanılacak doğrulayıcı,
resume güvenliği, Content-Encoding, dosya adı, HTTP sürümü ve yönlendirmede başlıkların korunup korunmadığını tablo olarak yazar.

### benchmark

```
pdm benchmark https://example.com/100MB.bin -n 8 --runs 3
```

PDM (süreç içi), `aria2c -x N -s N -k1M` ve tek bağlantılı `curl` karşılaştırılır. Önce 1 ısınma turu yapılır
(ölçüme dahil değil), her turda araç sırası karıştırılır, çıktılar `%TEMP%\PdmBench\{guid}` altına yazılır; her tur
sonunda boyut + SHA-256 tüm araçlar arasında karşılaştırılır (uyuşmazlık tabloda belirtilir) ve dosyalar silinir.
PATH'te bulunmayan araç tabloda "bulunamadı" olarak görünür. Hız MiB/s (1 MiB = 1.048.576 bayt) cinsindendir.

## User-Agent ve hız sınırı

- Her istek (probe, Range GET, re-probe) varsayılan olarak `User-Agent: PDM/{sürüm}` gönderir; bazı sunucular (ör. Hetzner nginx)
  User-Agent'sız istekleri yanıtsız kapatır. `--user-agent DEĞER` (download/resume/probe/benchmark) ya da `-H "User-Agent: ..."` ile
  değiştirilebilir (tek başlık gider; ikisi birden verilirse `--user-agent` kazanır). User-Agent yönlendirmede (farklı host dahil) korunur.
- Sunucu `429`/`503` + `Retry-After` (saniye ya da HTTP-date, en çok 60 sn) döndürürse beklenir. `429` alınınca eşzamanlı bağlantı sınırı
  yarıya iner (en az 1), uzun süre 429 gelmezse yavaşça artar; özet satırında "Hız sınırı (429)" görünür. Tek bağlantıda da ilerleme
  olmazsa `RateLimited` (çıkış kodu 3) ile durur; journal korunur: daha sonra `pdm resume` ya da `-c 1` deneyin.
- `--proxy URL|none` (download/resume/probe): verilmezse sistem proxy'si kullanılır; `none` proxy'yi kapatır; `http://[kullanıcı:parola@]sunucu:port` elle proxy'dir. Proxy kimlik bilgisi journal'a, loga ya da hata mesajına yazılmaz.
- Tüm bağlantılar uzun süre bayt alamazsa (`AllStalled`, çıkış kodu 3) indirme durur ve journal korunur: daha sonra `pdm resume` ile devam edin.

## Güvenlik davranışları

- **Yönlendirmede başlık düşürme:** Farklı host, farklı port ya da https→http yönlendirmesinde `-H` başlıklarının
  tamamı (`Authorization`, `X-Api-Key` vb.) ve `-b` cookie'si düşürülür. `--keep-headers-on-redirect` bu davranışı bilinçli olarak
  kapatır (https→http düşürmede bile korur; kendi sorumluluğunuzdadır). `303` her zaman `GET` ile izlenir.
- **If-Range ve 60 sn kuralı:** Güçlü ETag varsa `If-Range` ile kullanılır; zayıf ETag (`W/"..."`) asla kullanılmaz.
  ETag yoksa `Last-Modified` yalnızca `Date - Last-Modified >= 60 sn` ise güçlü sayılır. Aksi halde otomatik resume reddedilir
  (çıkış kodu 7); `--force-resume` ile zorlanabilir ve uyarı yazılır.
- **Hash:** `--sha256`/`--hash` verilirse indirme bitince dosya doğrulanır; uyuşmazlıkta `.part` ve journal silinir, dosya
  nihai ada taşınmaz (çıkış kodu 6). `--sha256` ve `--hash` birlikte verilemez.
- **Dosya adı:** `Content-Disposition` ve URL'den gelen ad temizlenir (`..`, mutlak yol, `CON`/`NUL` vb., geçersiz karakterler).
- **İçerik kodlaması:** `Content-Encoding` `identity` değilse bayt aralıkları güvenilir olmadığından indirme reddedilir.

## Çıkış kodları

| Kod | Anlam | Karşılık gelen hatalar |
|-----|-------|------------------------|
| 0 | Başarı | |
| 1 | Beklenmeyen hata | `Unknown` ve sınıflandırılamayan istisnalar (`--verbose` ile ayrıntı) |
| 2 | Kullanım hatası | Geçersiz seçenek/URL/başlık, `InvalidHash`, `Http3NotSupported` |
| 3 | Ağ / HTTP | `HttpStatus`, `TooManyRedirects`, `InvalidRedirect`, `RangeNotHonored`, `ContentEncodingNotIdentity`, `RetriesExhausted`, `AllStalled`, `RateLimited`, `ProbeTimeout`, `HttpRequestException` |
| 4 | Uzak dosya değişti | `RemoteFileChanged` |
| 5 | Disk / dosya sistemi | `InsufficientDiskSpace`, `FileTooLargeForFileSystem`, `DiskFull`, `DiskWriteFailed`, `UnsafePath`, G/Ç ve erişim hataları |
| 6 | Hash uyuşmazlığı | `HashMismatch` |
| 7 | Resume mümkün değil / güvenli değil | `ResumeNotSafe`, `NothingToResume`, `CorruptJournal` |
| 8 | Hedef meşgul | `DownloadInProgress` (aynı hedefte başka süreç) |
| 9 | Harici araç bulunamadı | yt-dlp bulunamadı |
| 130 | İptal (Ctrl+C) | |

Hata mesajları tek satır Türkçe özet (+ gerekirse "İpucu") şeklindedir; yığın izi yalnızca `--verbose` ile yazılır.

## Sınırlamalar

- HTTP/2 ve HTTP/3 yolları yalnızca kodla doğrulanmıştır; test sunucusu HTTP/1.1 konuşur (gerçek bir sunucuda `probe`
  H2'yi gösterir, H3 bu makinede MsQuic yok diye denenememiştir). `--http 3` QUIC yoksa anlaşılır bir hata ile (kod 2) durur.
- Canlı ilerleme çubuğu yalnızca etkileşimli konsolda çizilir; yönlendirilmiş çıktıda sade satırlar yazılır.
- `Content-Encoding: gzip` gibi kodlanmış yanıtlar desteklenmez.
- Windows odaklıdır (sparse dosya, uzun yol desteği); Linux/macOS denenmemiştir.
- `benchmark` yalnızca PATH'te bulunan `aria2c` ve `curl` ile çalışır; hiçbir şey kurmaz.
- Masaüstü uygulaması yalnız Windows için.
- Hetzner gibi IP başına istek sınırı koyan sunucularda yüksek bağlantı sayısı 429'a takılabilir; CLI'de `-c 1`, masaüstünde ayarlardan düşük bağlantı sayısı önerilir. <!-- 12b: 429 -->
- Tarayıcı entegrasyonu Chromium tabanlı tarayıcılar içindir (Chrome, Edge; Opera aynı kaydı kullanır), yalnız Windows; mağaza sürümü yok, uzantı paketlenmemiş yüklenir. Firefox paketi (`extension/manifest.firefox.json`) var ama gerçek Firefox'ta doğrulanmadı; desteklenen tarayıcı olarak duyurulmaz.

## Lisans

MIT
