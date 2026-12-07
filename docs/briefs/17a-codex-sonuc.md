# Faz 17a revize 1

- **Değişen dosyalar** — `ConcurrencyController.cs`, `DownloadSession.cs`, `SegmentWorker.cs`, `TraceTests.cs`, `MockDownloadServer.cs` ve `MockServerOptions.cs`. Satır sonları korundu. Commit atılmadı.
- **Davranış** — 429 gözlemi, akan başarılı yanıtlarla başlık bekleyen diğer denemeleri topluyor. Akan yanıt yoksa gözleme dayalı düşüş o dalganın başlangıç sınırının yukarı yuvarlanmış yarısında duruyor. İzde `streaming`, `awaiting_headers` ve taban uygulandığında `floored: true` görülebiliyor.
- **Doğrulama** — Gecikmesiz mock 8→5’e, tüm ilk dalganın 429 aldığı mock 8→4’e indi. Gecikmeli 8→5 ve 8→2, 15c, `Retry-After` ve solo yeniden deneme testleri geçti. Yerel `gofile5` izinde üç 429 ilk 206’dan önce geldi ve sınır 8→7→5 oldu. 100 MiB dosyanın SHA-256 özeti eşleşti. Tek izli koşu 9,41 sn sürdü.
- **Sınırlamalar** — Test projesinin Release derlemesi 0 uyarı ve 0 hatayla tamamlandı. Tam pakette 726 test geçti, 15 HTTPS/HTTP2 testi sandbox’ta PFX yükleme hatası verdi. Çözüm derlemesi Windows SDK dizinine erişemedi. Bu iki işlem için yükseltilmiş çalıştırma istekleri onaylanamadı.
