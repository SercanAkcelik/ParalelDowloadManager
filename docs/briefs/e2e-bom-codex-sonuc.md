# UTF-8 BOM düzeltmesi

`settings.json`, `queue.json` ve devam ettirme metadatası okunurken baştaki UTF-8 BOM, JSON ayrıştırılmadan önce span dilimlenerek atlanıyor. Yazılan dosyalar BOM’suz kalıyor.

- Üç yeni regresyon testi düzeltmeden önce beklenen hatalarla başarısız oldu ve düzeltmeden sonra geçti.
- `dotnet build -c Release --no-restore -p:TargetPlatformDisplayName=Windows` 0 uyarı ve 0 hatayla tamamlandı. Windows SDK dizinine erişim engellendiği için görünen ad komut satırında verildi ve mevcut bağımlılıklar kullanıldı.
- `dotnet test` filtreli çalıştırmada ayar, kuyruk, kalıcılık ve devam ettirme kapsamındaki 143 testin tamamı geçti.
- Tam test paketinde 1119 test geçti ve 15 test başarısız oldu. `Http2Tests` ve `ProxyTests.Connect_tunnel_works_for_https_targets` yerel test sunucusunun PFX sertifikası yüklenirken `CryptographicException` verdi.
