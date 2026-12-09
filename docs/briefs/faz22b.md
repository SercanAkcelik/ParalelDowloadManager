# Brief: Faz 22b — Ana ekranda parça çubuğu

Bağlam: `PLAN.md` → "Faz 22" (22b maddesi). Ürünün görünen adı PDM; kod/proje adları BoltFetch kalır.

## İstek
Ana ekran listesinin **İlerleme** sütunundaki düz ilerleme çubuğu yerine, indirmenin parçalara ayrıldığını gösteren ince
bir çubuk. Teknik ayrıntılar (segment tablosu, sayaçlar) ayrıntılar bölmesinde kalır; listede yalnız çubuk + kısa yazı.

## Yapılacaklar
- `src/BoltFetch.Desktop/Controls/SegmentMapControl.cs` zaten var (ayrıntılar bölmesinde kullanılıyor, `MainWindow.xaml` ~299).
  Listeye uygun ince (≈8 px yükseklik, köşeleri hafif yuvarlak) bir kullanım ekle: aynı kontrolü bir `Compact`/yükseklik
  özelliğiyle ya da küçük yeni bir kontrol (`SegmentBar`) olarak — hangisi daha temizse. Renkler: bitmiş kısım mevcut
  tamamlanma yeşili/ana renk, aktif parçanın inen kısmı aynı renk, bekleyen kısım açık gri, parça sınırları 1 px ince ayraç
  (parçalar ayırt edilsin). Hata durumunda mevcut hata rengi.
- Satır verisi: `DownloadItemViewModel.Progress.SegmentMap` (`SegmentSnapshot(Start, Length, Done, State)`), `TotalBytes`.
  Segment haritası yoksa (HLS/DASH/YouTube, boyut bilinmiyor, henüz başlamadı, tamamlandı ve harita boş) tek parça çubuk
  `Percent`'e göre — bugünkü görünüme eşdeğer.
- Çubuğun altındaki yazı: indirirken `"%41 · 8 bağlantı"` (aktif bağlantı = `Progress.ActiveConnections`; 1 ise "1 bağlantı");
  diğer durumlarda bugünkü gibi yalnız yüzde. Gerekirse `DownloadItemViewModel`'e `ProgressCaption` gibi bir özellik ekle ve
  `ApplyProgress`'te değişiklik bildirimi ver.
- Sütun genişliği gerekirse 200 → 240.
- Performans: `MainViewModel` 250 ms'de bir ilerleme uygular. Çizim yalnız veri değiştiğinde yeniden yapılsın
  (`AffectsRender` + gereksiz yeniden çizimden kaçın); 50 satırda akıcı kalmalı. Kontrol içinde zamanlayıcı yok.

## Dokunabileceğin dosyalar
- `src/BoltFetch.Desktop/Controls/` (mevcut kontrol / yeni kontrol)
- `src/BoltFetch.Desktop/MainWindow.xaml` (yalnız İlerleme sütunu şablonu ve gerekirse genişliği)
- `src/BoltFetch.Desktop/ViewModels/DownloadItemViewModel.cs`
- Yeni test dosyası `tests/BoltFetch.Tests/Phase22bTests.cs`
Başka dosyaya dokunma (özellikle `App.xaml.cs`, `MainViewModel.cs`, `AddUrl*` — paralel işte değişiyor).

## Testler
`ProgressCaption` (indirirken bağlantılı/diğer durumlarda yalnız yüzde, 1 bağlantı tekili) ve segment → çizim parçaları
hesabı (genişlik oranları, boş harita → tek parça) için birim test. WPF çizim hesabını saf bir yardımcı metoda ayırırsan test
edilebilir olur. Sonunda `dotnet build` (uyarısız) ve `dotnet test`; yalnız özet satırlarını raporla. Bilinen dalgalı
`SegmentReturnTests` / `Http2Tests.SilentConcurrencyLimit…` tam koşuda düşebilir — tek başına geçiyorsa not et.

## Teslim
Commit atma. Değiştirdiğin dosyaları ve test özetini yaz.
