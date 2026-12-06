15a2’yi `tools/bench` altında uyguladım. Commit oluşturmadım.

**Değişen dosyalar**

- [Run-Bench.ps1](/C:/dev/BoltFetch/tools/bench/Run-Bench.ps1) — Koşu klasöründeki `STOP` veya `-StopFile` işareti görüldüğünde tüm istemciler mevcut turu tamamlar. Betik sonuçları ve durdurma notunu yazar, ardından mevcut `finally` akışı sunucuyu kapatır, IDM/MDM ayarlarını geri yükler ve geçici dosyaları temizler. `-Internet` her hedef için 1 MiB’lik Range GET yapar. HTTP 403/429, geçersiz Range, 10 saniyelik zaman aşımı veya 256 KiB/sn altı hızda hedefi atlar ve nedeni `machine.json` ile özet notlarına yazar.
- [lib/Clients.ps1](/C:/dev/BoltFetch/tools/bench/lib/Clients.ps1) — `-BaselineCliPath`, aynı bağlantı ayarlarıyla çalışan `BoltFetchCliBase` istemcisini ekler. İki CLI aynı turda art arda çalışır ve sıra her turda tersine döner. Exe yaşı uyarısı taban sürüme uygulanmaz. `-CliExtraArgs` yalnız güncel CLI’ye iletilir, dört yer tutucu genişletilir ve gerektiğinde trace klasörü oluşturulur.
- [Summarize-Bench.ps1](/C:/dev/BoltFetch/tools/bench/Summarize-Bench.ps1) — Taban sürüm özetlerde ayrı satır alır. İlk turdan önce durdurulan koşularda CSV başlıkları yazılır.
- [README.md](/C:/dev/BoltFetch/tools/bench/README.md) — Dört özellik için kullanım ve komut örnekleri eklendi.

**Doğrulama**

- Windows PowerShell 5.1’de üç betik de sözdizimi ve UTF-8 BOM kontrolünden geçti. Eski bir koşunun CSV ve Markdown özetleri bayt düzeyinde aynı üretildi.
- `tiny` koşusunda `default` ve `equal8` için sekiz indirmenin tamamı SHA-256 doğrulamasından geçti ve sıra beklendiği gibi değişti. Tur içinde oluşturulan `STOP` işaretinde iki istemci de ilk turu tamamladı. Önceden var olan `-StopFile` işaretinde CSV’ler yalnız başlık içerdi.
- Yerel HTTP denemeleri geçerli 206, 403/429, geçersiz Range, eksik gövde, düşük hız ve zaman aşımını doğruladı. İki internet hedefi için atlama nedenlerinin kayda geçtiği de sınandı. Trace argümanları ve boşluk içeren dosya yolu argüman oluşturma düzeyinde doğrulandı.

**Bilinen sınırlamalar**

Korumalı ortam WMI ve NuGet yapılandırmasına erişimi engelledi, ortam dışı çalıştırma onayı da alınamadı. Yerel koşular hazır BenchServer ve temsili WMI verileriyle yapıldı. İlk `pause` denemesinde indirmeler süreç sonlandırılmadan tamamlandı. Testte yalnız başlatılan CLI süreçleri doğrudan sonlandırıldığında iki sürüm de devam edip SHA-256 doğrulamasından geçti. IDM/MDM ayarlarının geri yüklenmesi, canlı internet hedefleri ve gerçek trace üretimi uçtan uca doğrulanmadı. Tek GET, sekiz bağlantıdaki 429’u sınamaz. Kullanılan iki exe aynı SHA-256 özetine sahipti, dolayısıyla eşleştirilmiş koşu sürümler arası performans farkını ölçmedi.