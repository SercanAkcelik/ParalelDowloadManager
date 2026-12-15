# Faz 28.1 — Duraklat → Devam ölçümü

**İstek patlaması yeniden üretildi.** İlk çalıştırmada 8 olan bağlantı sınırı, 7 adet HTTP 429 sonrasında 1'e indi. Aynı kuyruk öğesi Duraklat → Devam ile yeniden 8 bağlantılık sınırla başladı. İlk 15 saniyede 9 istek gitti. Tek probe isteği 200, yaklaşık 51 ms içinde gönderilen 8 segment isteğinin tamamı 429 aldı.

## Düzenek

- Mevcut `MockDownloadServer`, HTTP/1.1 üzerinden Range destekli 16 MiB içerik sundu. `MinRequestInterval` 10 saniye, `Retry-After` 10 saniye ve aktarım hızı 256 KiB/sn idi. `RateLimitResponseDelay` 200 ms ayarlandı. Böylece ilk kabul edilen GET, 429 yanıtları işlenirken gövde aktarmaya başlayabildi.
- Tek `DownloadManager` ve onun oluşturduğu tek `DownloadEngine` kullanıldı. Test, trace'de 429 nedeniyle sınırın 1'e indiğini ve diske veri yazıldığını gördükten sonra `PauseAsync` çağırdı. İptal tamamlandığında 262.144 bayt kaydedilmişti. `Resume` aynı öğeye uygulandı ve `transfer_start` kaydı `resumed=true` gösterdi.
- Zamanlar `Resume` çağrısının hemen öncesinde yazılan trace işaretine göre hesaplandı. Yöntem, Range ve bileşen `request` olayından alındı. Durum kodu aynı çalıştırmadaki `attempt` ve `hop` alanlarıyla eşleşen `response` olayından geldi. Mock'un `Requests` ve `RateLimitedAt` kayıtları toplam 9 isteği ve 8 adet 429'u doğruladı.

## Devam'dan sonraki ilk 15 saniye

| Gönderim (ms) | Yöntem | Range | Bileşen | HTTP |
| ---: | --- | --- | --- | ---: |
| 26,523 | HEAD | — | probe | 200 |
| 50,398 | GET | `bytes=2375680-4194303` | segment | 429 |
| 50,474 | GET | `bytes=0-2097151` | segment | 429 |
| 50,571 | GET | `bytes=6291456-8388607` | segment | 429 |
| 50,614 | GET | `bytes=12582912-14680063` | segment | 429 |
| 50,622 | GET | `bytes=14680064-16777215` | segment | 429 |
| 50,652 | GET | `bytes=4194304-6291455` | segment | 429 |
| 50,662 | GET | `bytes=10485760-12582911` | segment | 429 |
| 51,022 | GET | `bytes=8388608-10485759` | segment | 429 |

Sekiz segment GET'i 0,624 ms'lik bir zaman diliminde gönderildi. Pencerenin kalanında yeni istek görülmedi. Devam'daki 429'lardan sonra trace, beş adet 10 saniyelik ve üç adet 15 saniyelik bekleme kaydetti. `RequestGate`, eşzamanlı 429'ların en geç kapanış zamanını tuttuğu için 15 saniyelik beklemeler de ilk gözlem penceresinin sonrasına taştı.

## Kaynak

- **`RequestGate` çalıştırma başına oluşturuluyor.** `DownloadEngine.DownloadCoreAsync`, probe'dan önce yeni bir `RequestGate` oluşturuyor ve bu kapıyı o çalıştırmanın probe'u ile segment oturumuna veriyor. Duraklat öncesindeki son 429 bekleme kaydı Devam'dan 853,451 ms önceydi. Bildirilen 10 saniyenin yaklaşık 9,15 saniyesi hâlâ dururken Devam'ın HEAD'i ve sekiz GET'i çıktı. [DownloadEngine.cs](../../src/BoltFetch.Core/Engine/DownloadEngine.cs#L108), [RequestGate.cs](../../src/BoltFetch.Core/Engine/RequestGate.cs#L85)
- **`ConcurrencyController` çalıştırma başına oluşturuluyor.** `DownloadManager` aynı motoru kullanıyor, ancak yeniden zamanlarken istenen bağlantı sayısı ile host bütçesinden yeniden 8 bağlantı veriyor. Motor bunu yeni `DownloadSession` içindeki yeni `ConcurrencyController` için başlangıç sınırı olarak kullanıyor. Trace'de `transfer_start.connections=8` ve ilk dalgada sekiz segment gönderimi görüldü. [DownloadManager.cs](../../src/BoltFetch.Core/Queue/DownloadManager.cs#L1122), [DownloadSession.cs](../../src/BoltFetch.Core/Engine/DownloadSession.cs#L47)
- **Probe bir HEAD attı.** HEAD 200 ile boyutu ve `Accept-Ranges: bytes` bilgisini verdiği için `HttpProbe` tek istekle tamamlandı. Segmentler sekiz 429'un tamamını üretti. Mock'un `MinRequestInterval` seçeneği GET'lere uygulanıyor. HEAD kısıtını ve gerçek sunucudaki TCP zaman aşımını bu ölçüm kapsamıyor. [HttpProbe.cs](../../src/BoltFetch.Core/Engine/HttpProbe.cs#L79), [MockDownloadServer.cs](../../tests/BoltFetch.Tests/TestServer/MockDownloadServer.cs#L409)

## Çalıştırma

Çözüm kökünde filtreli komut Windows SDK dizinine erişim hatası verdi. Test projesini doğrudan geri yükleme denemesi de kullanıcı NuGet yapılandırmasına erişemedi. Ölçüm, eşzamanlı diğer Faz 28 değişikliklerinden bağımsız olarak `c81acdb` kaynaklarının geçici kopyasında derlendi. Mevcut NuGet geri yükleme çıktıları geçici yollarla kullanıldı. `tests/BoltFetch.Tests` dizininde `dotnet test --filter Phase28Measure --no-restore --logger "console;verbosity=detailed"` çalıştı. Sonuç **1 geçti, 0 başarısız**. İki ölçümde de toplam 9 istek, 8 adet 429 ve 8 bağlantılık Devam sınırı gözlendi. Tabloda son çalıştırma yer alıyor.
