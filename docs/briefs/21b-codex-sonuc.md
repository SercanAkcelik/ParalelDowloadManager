# Faz 21b — Core HLS ve CLI

`BoltFetch.Media.Hls`, DRM’siz HLS VOD için ana ve medya listelerini ayrıştırıyor ve varsayılan olarak en yüksek bant genişlikli varyantı seçiyor. `MaxHeight` verilirse sınırı aşmayan varyantlar arasından en yüksek olanı seçiyor. Eşit yükseklikte bant genişliği belirleyici. `ListVariantsAsync` yalnızca giriş listesini alıyor.

Her liste en fazla 8 MiB, her satır 65.536 karakter ve her medya listesi 100.000 segment olabilir. Aralık ve medya sıra numarası hesaplarında taşma kontrolü uygulanıyor.

`HlsDownloader`, segmentleri 1–16 işçiyle indiriyor. Geçici HTTP hatalarında ilk denemeden sonra üç kez daha deneyebiliyor ve 429 yanıtında `Retry-After` süresini dikkate alıyor. Paylaşılan hız kovası `MaxBytesPerSecond` sınırını segment ve init verisine uyguluyor. BYTERANGE için 206 yanıtındaki aralığı ve gövde uzunluğunu doğruluyor. AES-128 anahtarını URI başına bellekte paylaşıyor ve parça dosyalarına çözülmüş veriyi yazıyor. fMP4 çıktısının başına MAP verisini ekliyor.

Devam bilgisi `.hls.json` dosyasına atomik ve source-gen JSON ile yazılıyor. Tamamlanan parçalar aktarım sırasında periyodik, işçiler durduktan sonra son kez kaydediliyor. Yeniden çalıştırmada liste özeti eşleşen ve dosya uzunluğu doğrulanan parçalar tekrar istenmiyor. Özette sıralı URI, aralık, medya sıra numarası ve çözme parametreleri yer alıyor. Durum dosyası giriş ve seçilen varyant adresini saklıyor. Bu adreslerdeki sorgu dizeleri de saklanıyor. Özel başlıklar, cookie ve anahtar baytları durum dosyasında bulunmuyor.

`boltfetch hls <url> --list` varyantları gösteriyor. `boltfetch hls <url> -o video.ts -c 6 --max-height 720` seçilen varyantı indiriyor. `-o` verilmezse dosya adı liste adresinden türetiliyor ve medya listesine göre `.ts` veya `.mp4` ekleniyor. Doğrudan farklı kökene giden isteklere özel başlık ve cookie eklenmiyor. `--keep-headers-on-redirect` yalnızca yönlendirme sırasında geçerli.

Canlı akış, SAMPLE-AES ve kimlik biçimi dışındaki anahtarlar hata koduyla bildiriliyor. Haricî ses grubu `SeparateAudioRequiresMuxer`, segmentler arasında MAP değişimi `UnsupportedMapChange` döndürüyor. Son dosya, aynı hedef için mevcut kilit kullanılarak ve var olan dosyanın üzerine yazılmadan yayımlanıyor.

## Doğrulama

- Core ve CLI `--no-restore -warnaserror` ile derlendi. Windows x64 Native AOT yayımlaması da aynı uyarı ayarıyla tamamlandı. Native CLI, yerel HTTP sunucusundaki iki segmenti doğru baytlarla birleştirdi ve geçici dosyalarını temizledi.
- `Phase21bTests` son odaklı koşuda 42/42 geçti. Kestrel testleri uzunluk doğrulaması, 500/429 sonrası yeniden deneme, açık ve örtük AES IV’leri, şifreli init, iptal ve devam, liste değişiminde baştan başlama ve farklı kökende başlık davranışını kapsıyor.
- Çözüm derlemesinde WPF projesi, sandbox içindeki `%LOCALAPPDATA%\Microsoft SDKs` erişim engeli yüzünden MSBuild değerlendirmesinde durdu.
- Tam test koşusunda 924 testin 909’u geçti. Mevcut HTTP/2 ve HTTPS proxy testlerinden 15’i, Kestrel test sertifikası Windows’ta PKCS#12 olarak yüklenirken `CryptographicException` ile durdu.

### Yerel CLI performansı

Faz 18a Native AOT tabanıyla eşleştirilmiş koşuların medyan uçtan uca süreleri aşağıda. İlk koşuda senaryo başına üç, tekrarda yedi ölçüm alındı. Ölçülen tüm indirmeler başarıyla tamamlandı.

| Senaryo | 21b (ms) | 18a (ms) |
| --- | ---: | ---: |
| `perconn2m` | 6.640,4 | 6.657,7 |
| `tiny` | 87,1 | 135,2 |
| `slow1of3` | 401,7 | 229,0 |
| `max2` | 290,5 | 258,9 |
| `slow1of3` tekrarı | 230,1 | 267,0 |
| `max2` tekrarı | 243,5 | 279,5 |

İlk koşudaki `slow1of3` ve `max2` yavaşlaması tekrarda görülmedi. Özellikle `slow1of3` ölçümleri turlar arasında değişkenlik gösterdi. Ham sonuçlar `publish/phase21b-bench/results/` altında. Sandbox WMI erişimini engellediği için izole ölçüm kopyasında donanım bilgisi atlandı.
