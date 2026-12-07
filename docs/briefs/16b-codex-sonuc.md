Faz 16b uygulandı. Satır sonları korundu ve commit atılmadı.

- **Değişen dosyalar** · Core’da kategori eşleme, ayarlar, motor ve kuyruk kalıcılığı. Masaüstünde Ekle ve Ayarlar pencereleri ile tarayıcıdan ekleme akışı. `git diff --stat` 19 dosya gösteriyor. Ayrıca `DownloadCategories.cs` ve `Phase16bTests.cs` eklendi.
- **Tasarım** · Kategorileme varsayılan olarak açık ve ayar biçimi sürüm 2’de kaldı. Ekle penceresi tahmini klasörü gösteriyor. Motor kesin hedefi probe sonrasında seçiyor, kayıtlı devam yolunu koruyor ve mevcut dosya adı çakışma kurallarını kullanıyor.
- **Testler** · Derleme 0 uyarı ve 0 hatayla tamamlandı. Faz 16b’ye ait 29 testin tamamı geçti. Tam koşuda 714 test geçti.
- **Bilinen sınırlamalar** · Tam koşudaki 15 HTTPS testi sandbox’ta PFX yüklenirken başarısız oldu. Sandbox dışında yeniden çalıştırma için onay alınamadı. WPF pencereleri elle doğrulanmadı.