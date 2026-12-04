# BoltFetch — Teknik Tasarım (Nihai Uygulama Planı)

> Kaynak: kullanıcının ikinci tur mimari incelemesi. Bu dosya **kurallar** belgesidir; faz takibi `PLAN.md` içindedir.
> Uygulayıcı her fazda ilgili bölümleri buradan okur. Kurallar burada değiştirilmez; değişiklik gerekiyorsa REVIEW.md'ye not düşülür.

## 0. Ortam ve Proje Kararları
- Hedef framework: `.NET 10 (LTS)` — `net10.0` (kurulum: `winget install Microsoft.DotNet.SDK.10`)
- Proje konumu: `C:\dev\BoltFetch` (OneDrive dışında). Test/benchmark geçici dosyaları `%TEMP%\BoltFetchBench` altında.
- Ad ve lisans: `BoltFetch`, MIT. Yayımlamadan önce GitHub/NuGet isim uygunluğu kontrol edilecek.

## 1. Proje Yapısı
```
C:\dev\BoltFetch\
├── BoltFetch.sln
├── LICENSE                                 # MIT
├── README.md
├── src/
│   ├── BoltFetch.Core/                     # net10.0, Native AOT & trimming uyumlu
│   │   ├── Engine/
│   │   │   ├── DownloadEngine.cs           # Orkestrasyon, dosya kilidi, Ctrl+C güvenli kapatma
│   │   │   ├── HttpProbe.cs                # Manuel redirect (303->GET dahil), HEAD/Range(0-0)
│   │   │   ├── RedirectPolicy.cs           # Cross-host/downgrade -> tüm özel başlıkları temizle
│   │   │   ├── SegmentManager.cs           # Tek lock, [Start, End), ReceivedOffset & PersistedOffset
│   │   │   ├── SegmentWorker.cs            # 206/Content-Range doğrulama, 403/410 re-probe, watchdog
│   │   │   └── ConnectionFactory.cs        # SocketsHttpHandler (AllowAutoRedirect=false, H1/H2/H3 + Quic check)
│   │   ├── Storage/
│   │   │   ├── RandomAccessFileWriter.cs   # Boş alan + FAT32/exFAT kontrolü, NTFS sparse + ArrayPool
│   │   │   ├── FilenameSanitizer.cs        # RFC 5987 filename*, path traversal, reserved names, \?\
│   │   │   └── ResumeJournal.cs            # FileShare.None, write-before-journal, atomik File.Move
│   │   ├── Throttling/SharedTokenBucket.cs # Tüm worker'ların paylaştığı tek hız kovası
│   │   ├── Security/HashVerifier.cs        # SHA-256 (opsiyonel SHA-512)
│   │   ├── Telemetry/SpeedTracker.cs       # Kayan pencere hız, medyan worker hızı, ETA
│   │   ├── Telemetry/DownloadProgress.cs
│   │   └── Models/
│   │       ├── DownloadRequest.cs          # KeepHeadersOnRedirect dahil tüm seçenekler
│   │       ├── DownloadMetadata.cs         # System.Text.Json Source Generator
│   │       └── DownloadResult.cs
│   └── BoltFetch.Cli/                      # System.CommandLine 2.0 + Spectre.Console (yalnız çizim)
│       ├── app.manifest                    # longPathAware=true
│       ├── Program.cs                      # download, resume, probe, benchmark
│       ├── Commands/DownloadCommand.cs     # --header, --cookie, --sha256, --http, --max-speed
│       ├── Commands/ProbeCommand.cs
│       ├── Commands/BenchmarkCommand.cs    # aria2c -x N -s N & curl karşılaştırması
│       └── UI/ConsoleProgressRenderer.cs
└── tests/BoltFetch.Tests/                  # xUnit + yerel Kestrel test sunucusu
    ├── TestServer/MockDownloadServer.cs    # 200-ignore, değişen boyut, 403/410 süreli URL, yavaş/kopan soket
    ├── RangeValidationTests.cs
    ├── WorkStealingTests.cs
    ├── ResumeAndJournalTests.cs
    ├── SecurityTests.cs
    └── StorageAndHashTests.cs
```

## 2. Kritik Doğruluk ve Eşzamanlılık Kuralları

### K1. Çift ofset (`ReceivedOffset` vs `PersistedOffset`)
- `ReceivedOffset`: ağdan okunup bellekteki yazma tamponuna alınmış son byte +1 (yarı-açık). Work-stealing `mid` hesabı **yalnızca** bundan yapılır.
- `PersistedOffset`: `RandomAccess.WriteAsync` ile diske gerçekten yazılmış son byte +1. `ResumeJournal` **yalnızca** bunu kaydeder.

### K2. `SegmentManager` senkronizasyonu
- Bölme sırasında `ReceivedOffset`, `End` ve durum (`Active`/`Completed`) birlikte okunur/güncellenir → açık `lock` (veya segment başı `Lock`) altında.
- Kurban worker her okuma döngüsünde güncel `End`'i okur; aşan baytları keser, tamponu diske yazar, `PersistedOffset`'i ilerletir, bağlantıyı kapatır.

### K3. Yarı-açık `[Start, End)`
- Bölme koşulu: `End - ReceivedOffset >= 1 MB` **ve** `> k * (Connect + TLS RTT)` bağlantı maliyeti.
- `mid = ReceivedOffset + (End - ReceivedOffset) / 2`. Kurban `[Start, mid)`, çalan `[mid, End)`.

### K4. Katı `206` ve `Content-Range` kontrolü (tek byte yazılmadan önce)
1. Durum kodu `206` olmalı (`200` → worker durur, akışı kapatır).
2. `Content-Encoding` boş veya `identity`.
3. `Content-Range` başlangıç/bitiş istenen aralıkla uyumlu, toplam boyut probe edilen boyutla birebir aynı.
- Toplam değişirse: indirme derhal durur, `.idm.meta` geçersiz sayılır.

### K5. Disk alanı, sparse, FAT32/exFAT, disk-full
- Sparse (`FSCTL_SET_SPARSE`) yalnızca NTFS'te yüksek ofsete ilk yazmada VDL sıfır-doldurma takılmasını önlemek içindir.
- Başlamadan: `AvailableFreeSpace >= TotalBytes`; `DriveFormat` tespiti; FAT32'de `> 4 GiB` net hatayla reddedilir; FAT32/exFAT/desteklemeyen sürücüde sparse atlanır.
- Yazarken `IOException` (disk doldu): bekleyen güvenli yazımlar tamamlanır, journal yalnız `PersistedOffset` ile korunur, temiz hata koduyla durulur; sonra `resume` edilebilir.

### K6. Watchdog ve `--max-speed`
- `--max-speed` aktifken medyan-hız yavaşlık kuralı kapalı; watchdog yalnızca mutlak sıfır-ilerleme / soket durmasını izler.
- İlk bayttan önce stall, başka worker'lar ilerlerken, eşzamanlılık sinyali sayılır.

## 3. Güvenlik, Dayanıklılık, Protokol

### G1. Redirect başlık temizliği ve 303
- `AllowAutoRedirect = false`.
- Farklı host, farklı port veya HTTPS→HTTP: kullanıcının `-H/--header`, `-b/--cookie` başlıklarının tümü (`Authorization`, `Cookie`, `X-Api-Key` vb.) düşürülür. Opt-in: `--keep-headers-on-redirect`.
- `303` → her zaman `GET`.
- User-Agent hassas başlık sayılmaz, yönlendirmede korunur.

### G2. Süresi dolan imzalı CDN URL'leri
- Segment `403`/`410` alırsa: orijinal URL yeniden probe edilir, taze URL alınır, `TotalBytes` ve doğrulayıcı tutarlılığı kontrol edilip kalınan ofsetlerden devam edilir.

### G3. RFC 9110 `If-Range`
- Güçlü ETag varsa kullanılır. Zayıf ETag (`W/"..."`) asla kullanılmaz.
- ETag yok/zayıfsa `Last-Modified` yalnızca `Date - Last-Modified >= 60s` ise güçlü sayılır. Aksi halde otomatik resume yok; kullanıcı uyarılır (`--force-resume`).

### G4. Eşzamanlı kilit ve uzun yollar
- `.part` writer tarafından `FileShare.None` ile tutulur; eşzamanlı başlatma kilidi ayrı `{final}.part.lock` dosyasıdır (`FileShare.None` + `DeleteOnClose`). `.idm.meta` atomik değiştirme (tmp + `File.Move`) ile yazıldığı için açık tutulmaz.
- `app.manifest` içinde `longPathAware=true` + `\?\` normalleştirme yardımcısı.

## 4. Araçlar, CLI ve Benchmark
- CLI ayrıştırma: `System.CommandLine` 2.0 (Spectre.Console.Cli değil). `Spectre.Console` yalnız tablo/progress çizimi.
- JSON: `System.Text.Json` Source Generator (`[JsonSerializable]`).
- `--http 3`: başlamadan `QuicConnection.IsSupported` kontrolü; yoksa anlaşılır hata.
- `benchmark`: `aria2c -x N -s N` eşit N, `curl` tek bağlantı baseline; 1 ısınma turu, karıştırılmış araç sırası, `%TEMP%\BoltFetchBench`, tur sonu boyut/SHA-256 kontrolü ve temizlik.
