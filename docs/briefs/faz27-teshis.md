# Faz 27 — 1Gb.dat teşhisi (Codex, yalnız teşhis; src/ değiştirme)

## Kullanıcı gözlemi (rc4, Opera GX, PDM yayımlanmış sürüm)
`https://proof.ovh.net/files/1Gb.dat` PDM'e düştü. İndirme **tek bağlantıyla** sürdü (çoklu parça görünmedi).
Duraklat → Devam sonrası öğe "Başlatılıyor"da kaldı, ~30 sn sonra hata: `ProbeTimeout` "Sunucu 30 sn içinde yanıt vermedi (ilk probe)".

## Kanıt
- Ayarlar: `DefaultConnections 8`, `HostConnectionBudget 8`, `HttpVersion "Http2"` (varsayılan, `AppSettings.cs:68`).
- Kuyruk kaydı: `State Failed, ErrorCode ProbeTimeout, CanResume true, ValidatorKind StrongETag, PersistedBytes 65011712, Connections 8`.
  AddedAt 23:59:06, FinishedAt 23:59:49.
- Journal (`1Gb.dat.part.idm.meta`): TotalBytes 1073741824, güçlü ETag, **8 segment planlanmış** (128 MiB'lık), ama yalnız
  segment 0 ilerlemiş (PersistedOffset 65200128); segment 1–7'nin PersistedOffset'i = Start (sıfır bayt). CreatedAt 23:59:06, UpdatedAt 23:59:15.
- Sunucu şu an bu makineden de dışarıdan da erişilemiyor (TCP 443/80 zaman aşımı / ECONNREFUSED). Canlı ölçüm yapılamadı.
- `ConnectionFactory.cs`: `EnableMultipleHttp2Connections = true`, `ConnectTimeout = 30 sn`, `MaxConnectionsPerServer = ceiling`.
  HTTP/2'de tüm worker'lar tek TCP bağlantısında akış olarak çoğullanır; yeni TCP ancak akış sınırı dolunca açılır.

## Sorular (her biri için dosya:satır ve kanıtla cevap ver)
1. Range modunda 8 segment planlandığında kaç worker gerçekten GET Range gönderiyor? Başlangıç sayısını belirleyen
   `RunAsync` / `ConcurrencyController` / `ConcurrencyGate` / host bütçesi (`DownloadManager.Run.cs`) zinciri nedir?
   Masaüstünde (DownloadManager üzerinden) başlangıç bağlantısı 1'den mi başlayıp artıyor (yavaş başlangıç)? Kaç sn'de artar?
2. HTTP/2 tercihinde segmentler tek TCP bağlantısında mı gidiyor? Bunu yerel olarak ölç: `tests/BoltFetch.Tests/TestServer/MockDownloadServer.cs`
   (ya da Http2Tests'teki h2 kurulumu) ile büyük (ör. 200 MB, hız sınırlı) bir dosyayı 8 bağlantı + Http2 ve 8 bağlantı + Http11 ile indir;
   sunucu tarafında farklı TCP bağlantısı sayısını (RemotePort / ConnectionId) ve her segmentin aldığı baytı kaydet. Ölçüm kodunu
   `docs/bench/faz27/` altına geçici bir test ya da betik olarak koy (src/ ve mevcut testlere dokunma). Gerekirse `IDownloadTrace` kullan.
3. Segment 1–7'nin hiç bayt almaması hangi mekanizmayla açıklanır? Olasılıklar: (a) worker'lar hiç başlamadı (konkürans 1),
   (b) h2 akış/pencere adaletsizliği, (c) yeni TCP bağlantıları sunucu tarafından düşürüldü ve worker'lar ConnectTimeout (30 sn) bekledi,
   (d) başka. Hangisi kanıtla uyuşuyor?
4. Duraklat→Devam yolu: devamda probe neden tek seferlik 30 sn bekleyip kesin hata veriyor (`ProbeWithTimeoutAsync`, `ProbeTimeout`,
   ConnectTimeout 30 sn)? Journal'ı geçerli bir öğede (CanResume, güçlü ETag) probe bağlanamazsa ne olmalı? Mevcut yeniden deneme politikası
   (MaxRetries, MaxReProbes, DownloadManager'ın otomatik yeniden denemesi varsa) bu durumu kapsıyor mu? Failed öğede "Devam" komutu sunuluyor mu,
   ve basınca `.part` korunarak devam ediyor mu?
5. Önerin: (i) çoklu bağlantının gerçekten çoklu TCP olması için en küçük güvenli değişiklik (ör. Range modunda segment worker'ları için
   HTTP/1.1 ya da worker başına ayrı bağlantı; Http2 tercihi probe için kalabilir), artı/eksileri; (ii) devamda bağlanamayan probe için
   davranış (kısa bağlantı zaman aşımı + birkaç geri çekilmeli deneme + durum metni; sonunda `.part` korunan, anlaşılır mesajlı, Devam'ı
   sunan durum); (iii) sunucu Range desteklemiyorsa devamın baştan başlamayı anlaşılır mesajla sunması/başlatması — bugün nasıl?
   Journal biçimi değişmemeli: kullanıcının 1 GB `.part` + `.meta`'sı rc5'te devam edebilmeli.

## Kurallar
- `src/` ve `tests/` altında hiçbir dosyayı değiştirme. Commit atma. Yalnız `docs/bench/faz27/` ve `docs/briefs/faz27-teshis-sonuc.md` yaz.
- Sonucu `docs/briefs/faz27-teshis-sonuc.md` dosyasına Türkçe yaz: her soru için kısa cevap + dosya:satır + ölçüm sayıları; en sonda önerilen değişiklik listesi.
