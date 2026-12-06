15c’yi uyguladım. Aynı uçta iki saniye içinde tekrarlanan başlık öncesi kapanış, kapanan deneme başladıktan sonra başka bir worker diske bayt yazdıysa `silent_limit` sayılıyor. Böylece tekil reset sınırı düşürmüyor. Sinyal mevcut geçici düşürme ve kademeli geri artış yolunu kullanıyor, bekleyen worker yuvasını bırakıyor. `close` ve `retry_wait` olayları `before_response_headers: true` alanını taşıyor.

**Değişen dosyalar**  
Motor: `SegmentWorker.cs`, `DownloadSession.cs`, `HttpProbe.cs`, `ConcurrencyGate.cs`.  
Test: `TraceTests.cs`, `MockDownloadServer.cs`, `MockServerOptions.cs`.

**Doğrulama**  
Release derlemesi, mevcut bağımlılıklar ve Windows SDK görüntü adı parametresiyle 0 uyarı ve 0 hatayla tamamlandı. Beş hedefli test geçti. Tam pakette 678 testin 663’ü geçti. Kalan 15 HTTP/2 ve HTTPS testi, ortamda PFX sertifikası yüklenirken hata verdi.

Commit atılmadı. Benchmark çalıştırılmadığı için `max2` süre ve istek hedefleri ile performans regresyonları ölçülmedi.