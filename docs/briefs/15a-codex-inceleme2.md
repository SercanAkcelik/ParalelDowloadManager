**REVISE**

1. **Eksik.** Seçilen hedef, `.part` ve journal için tam yol kontrolü çalışıyor. Kapanışta geç açma ve journal’ın geçici dosyası hâlâ açıkta.
2. **Düzeltildi.** `first_byte` bayt durumu güncellendikten sonra, başarı ve hata `close` olayları sınıflandırma ve `EndAttempt` sonrasında yazılıyor.
3. **Kısmen düzeltildi · Düşük.** Serbest hata metni trace’e girmiyor. İstenen sunucu yankısı senaryosu eksik. Mevcut test, elle oluşturulan istisnalarla `TraceError` çıktısını sınadı. `TraceTests.cs:133`
4. **Düzeltildi.** Probe, re-probe ve segment gönderimleri her yönlendirme adımında kaydediliyor. Başlık öncesi bağlantı kopması için sunucu testi eklenmiş.
5. **Kısmen düzeltildi · Orta.** `split.decision` kilit altında artıyor. `SetUserLimit`, limit geçişiyle iki ayrı okuma arasına girebilir. Watchdog da yeni deneme kimliği yayımlanmadan etkin denemeyi görebilir. `ConcurrencyController.cs:54`, `ConcurrencyController.cs:109`, `SegmentWorker.cs:409`, `DownloadEngine.cs:631`
6. **Kısmen düzeltildi · Düşük.** Başlangıç ve sonuç olayları probe, iptal ve sonlandırma hatalarını kapsıyor. Null istek ve kullanımda olan `DownloadControl` olaylar başlamadan reddediliyor. `DownloadEngine.cs:39`
7. **Düzeltildi.** Kuyruk sınırlı, kapanış çağrıları aynı görevi bekliyor ve yazım hatası veya olay kaybı `--quiet` altında da bildiriliyor.
8. **Kısmen düzeltildi · Düşük.** Zaman okumaları ve deneme sayaçları trace koşuluna bağlı. `HttpStatus` yazımı ve bölme kurbanının `IsSlow` okuması trace kapalıyken de yapılıyor. `SegmentWorker.cs:661`, `SegmentManager.cs:283`
9. **Düzeltildi.** Gerçek kuyruk girişleri için `acquired` veya `cancelled` sonucu kaydediliyor. Yuva bekleme ve bölme olaylarında `attempt=0`.

**Yeni bulgular**

- **Yüksek · Veri kaybı.** Hedef seçilmeden probe başarısız olursa kapanış yolu, `{"t":` ile başlayan herhangi bir mevcut dosyayı trace kabul edip üzerine yazabiliyor. `JsonlDownloadTrace.cs:158`, `JsonlDownloadTrace.cs:322`
- **Orta · Journal çakışması.** `--trace` yolu `<hedef>.part.idm.meta.tmp` olduğunda koruma bunu kabul ediyor. Açık trace dosyası journal’ın geçici dosyayı yazmasını engelleyebiliyor. `DownloadEngine.cs:112`, `ResumeJournal.cs:312`
- **Orta · Trace kapalıyken API uyumluluğu.** Genel `HttpProbe.ProbeAsync` metodunun iki parametreli imzası değişmiş. Üçüncü parametrenin opsiyonel olması, önceden derlenmiş çağrıları ve iki parametreli metot grubu dönüşümlerini korumuyor. `HttpProbe.cs:43`

Trace kapalıyken `EnterAsync` kuyruk ve iptal akışında, `HttpStatus` nedeniyle retry kararlarında, worker’ın stall sınıflandırmasında ve `DownloadEngine` sonuç, iptal ve hedef seçim akışında başka bir işlevsel değişiklik görmedim. Testleri çalıştırmadım ve dosyaları değiştirmedim.