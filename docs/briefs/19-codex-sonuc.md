# Bölüm 1 — Core

- Zamanlayıcı, kuyruk bitiş eylemi ve uyku engelleme tercihi `settings.json` dosyasına kaydediliyor. Eski ayar dosyaları yeni alanların varsayılanlarıyla açılıyor.
- Takvim gün maskesini pencerenin başladığı güne uyguluyor. Eşit başlama ve durma saatleri bir sonraki güne kadar açık kalan pencere oluşturuyor. Yaz saati boşluğundaki saat ilk geçerli ana taşınıyor, tekrarlanan saatin ilk örneği kullanılıyor.
- Kuyruk izleyicisi `Queued`, `Starting`, `Downloading` ve `Pausing` durumlarını aktif sayıyor. En az bir indirme tamamlanan çevrimde aktif öğeler tükendiğinde bir kez bildirim gönderiyor. Duraklatılmış öğeler bildirimi engellemiyor. 60 saniyelik geri sayım iptal edilebiliyor ve yeniden başlatıldığında önceki eylemin yerini alıyor.
- Zamanlayıcı en geç bir dakika sonra saati tekrar kontrol ediyor. Saat ileri atladığında geçilen en son olayın geri çağrısını çalıştırıyor. Etkinleştirildiğinde açık bir pencere varsa kuyruğu başlatıyor.
- Core Release derlemesi 0 uyarı ve 0 hata verdi. Ayrı çıktı klasöründe yapılan son doğrulamada Faz 10, Faz 11b ve Faz 19 testlerinin 114’ü de geçti. Bunların 25’i Faz 19 testi. Güç eylemleri sahte `IPowerActions` ile sınandı.
- Ara regresyon koşusunda 174 testin 173’ü geçti. `QueueTests.Saturated_host_shares_live_connections_and_restores_capacity_after_completion` zaman aşımına uğradı ve tek başına yeniden çalıştırıldığında geçti. Bu ara koşuda eşzamanlı `Phase18bTests.cs` derleme hatası geçici MSBuild hedefiyle izole edildi. Son derleme bu geçici hedefe gerek kalmadan tamamlandı.

## Bölüm 2 — Masaüstü

- Opus incelemesindeki durum düzeltildi. Aktif bir öğe duraklatılırsa o çevrimde kuyruk bitiş bildirimi bastırılır. Regresyon testi bir indirmeyi tamamlıyor, diğerini `PauseAllAsync` ile duraklatıyor ve devamından sonra tek bildirim alındığını doğruluyor.
- Ayarlar → Zamanlayıcı sekmesi isteğe bağlı başlama ve durma saatlerini, haftanın günlerini, etkinlik durumunu ve indirme sırasında otomatik uykuyu engelleme tercihini kaydeder. Başlama geçişi `ResumeAll`, durma geçişi `PauseAllAsync` çağırır. Otomatik durdurmada sunucu devamı desteklemiyorsa kullanıcı arayüzünde belirtildiği gibi indirme bir sonraki başlangıçta baştan başlar.
- Ana penceredeki kalıcı “Kuyruk bitince” seçimi Hiçbiri, Çık, Uyku ve Kapat seçeneklerini sunar. Uyku ve Kapat için ana pencere uyarı gösterir. 60 saniyelik geri sayım İptal düğmesi, Esc veya pencerenin kapatma düğmesiyle durdurulabilir. Yeni bir etkin kuyruk öğesi de bekleyen eylemi iptal eder.
- `WindowsPowerActions` ve `WindowsExecutionStateGuard` masaüstü katmanındadır. Core ve görünüm modeli testleri sahte güç eylemleri ve sahte uyku engeli kullandı. Masaüstü uygulaması ve gerçek Windows güç çağrıları geliştirme sırasında çalıştırılmadı. Elle deneme adımları `docs/kontrol-listesi.md` dosyasının Faz 19 bölümünde.
- Masaüstü Release derlemesi 0 uyarı ve 0 hata verdi. Faz 19 kapsamındaki 34 testin tamamı geçti. Faz 10, Faz 11b, Faz 19 ve kuyruk regresyon koşusunda 183 testin tamamı geçti.
