# REVIEW — Faz 9 (revize 1–2) — ✅ Kapatıldı (`12ea74f`)

İnceleme: REVİZE. Kaynak: çalışma ağacındaki Faz 9 (commit edilmedi), `inceleyici` raporu + Opus'un uygulamayı çalıştırıp ekran görüntüsüyle kontrolü (yerel Range destekli test sunucusu).
Doğrulananlar (çalışıyor): URL ekle → ön izleme (ad + boyut) doğru; Range'siz sunucuda turuncu "resume edilemez" uyarısı; indirme ilerliyor (hız, kalan, 8/8); duraklat/devam; kapat → "duraklatıp çık" sorusu → queue.json'da Paused + .part/journal; yeniden aç → Paused %68 → Başlat → tamamlandı, SHA-256 bayt bayt doğru; "Klasörde göster" doğru dosyayı seçiyor; toplu 20 URL eklendi. Core `FileName` eki ve testler doğru; satır sonları korunmuş.
Aşağıdakiler düzeltilmeden onay yok. Desktop için UI testi yazılmaz; Core maddelerine test ekle.

## Önemli
1. **Kapanış sırasında komutlar çalışıyor.** `MainWindow.xaml:158` `IsClosing` katmanı yalnız listeyi örtüyor; araç çubuğu ve bağlam menüsü tıklanabilir. Dispose başladıktan sonra `_manager.Add` → `ObjectDisposedException` (`MainViewModel.cs:208` yalnız `ArgumentException` yakalıyor) → çökme; "Hepsini başlat" duraklatma sırasında indirmeleri yeniden başlatır. Düzeltme: tüm `CanExecute`'lere `!IsClosing` ekle ve `IsClosing` değişince `RaiseCommandStates()`; ayrıca kök `DockPanel`'in `IsEnabled`'ını `!IsClosing`'e bağla.
2. **Genel istisna işleyicisi yok.** `App.xaml.cs`: `DispatcherUnhandledException` (mesaj göster + `Handled = true`) ve `TaskScheduler.UnobservedTaskException` (gözlendi işaretle) ekle. `AddUrl`'de `ObjectDisposedException`/`IOException` da yakalansın. Async komutlar ve `async void OnClosing` istisnası süreci öldürmemeli.
3. **Eski probe adı başka URL'ye uygulanıyor.** `AddUrlViewModel.cs:69-76, 153-158, 202-209`. Elle de görüldü: URL değişince "Dosya adı" eski `small.bin` olarak kaldı, ön izleme "URL girin" diyordu. A'nın adı B'ye açık `FileName` olarak gider. Düzeltme: kullanıcı adı elle düzenlemediyse URL değiştiği anda adı temizle (`_settingNameFromProbe` korumasıyla); `Add`'de `FileName` yalnız kullanıcı adı elle düzenlediyse ya da ad, şu anki URL'nin tamamlanmış probe'undan geldiyse gönderilsin (probe sonucu hangi URL'ye ait, sakla ve karşılaştır).
4. **Açılışta komut durumları yenilenmiyor.** Kuyrukta Paused öğe varken açılışta "Hepsini başlat" pasif görünüyor (ekran görüntüsüyle görüldü; satır seçilince düzeliyor). `Initialize()` sonunda `RaiseCommandStates()` çağır.
5. **Toplu eklemede satır sırası bozuk.** 20 URL eklenince `r19.bin` listede ikinci sırada (yalnız `last` satırı `AddRow` ile hemen ekleniyor, diğerleri `ItemChanged` ile geliyor). Düzeltme: eklenen tüm öğeler için (sırayla, `_byId`'de yoksa) satır ekle; ya da satır ekleme/sırayı yöneticinin `Items` sırasına göre yap. Liste yöneticinin sırasını yansıtmalı.
6. **%150/%175 yerleşim.** `MainWindow.xaml:4` varsayılan 1100×620, 1080p %175'te çalışma alanını (~1097×590 DIP) aşıyor → açılışta boyutu `SystemParameters.WorkArea`'ya sığdır (ör. min(1100, WorkArea.Width*0.9)). Boyut/Hız/Kalan/Durum/Bağlantı sütunları `Width="Auto"`: DataGrid Auto sütunları yalnız büyür ve her tikte yeniden yerleşim yapar → sabit DIP genişlik ver (içerik sığacak kadar; Ad `*`). URL ekle penceresi de küçük çalışma alanına sığmalı (`SizeToContent` + `MaxHeight` = WorkArea).

## Küçük (hepsi yapılacak)
7. **Kapanış kuyruk durumunu değiştiriyor** (`MainViewModel.cs:406`). Karar: kapanışta `PauseAllAsync` **çağrılmaz**; yalnız `DisposeAsync` (aktifleri temiz duraklatır, bekler, kuyruğu yazar). Queued öğeler Queued kalır ve sonraki açılışta kendiliğinden sürer; çalışanlar Paused açılır. Kapanış sorusundaki metin: "Devam ettirilebilen indirmeler sonraki açılışta kaldığı yerden sürer; devam desteklemeyenler baştan başlar." Soru yalnız aktif (Starting/Downloading/Pausing) öğe varken sorulsun.
8. **Kapanış zaman aşımı yok.** `ShutdownAsync`: `DisposeAsync` 15 sn'de bitmezse uyar ve yine kapat (kuyruk dosyası en son yazılanla kalır).
9. **Probe CTS erken atılıyor** (`AddUrlViewModel.cs:115-116`): eski CTS önce iptal, sonra sahibi olan görevin `finally`'sinde dispose edilsin.
10. **Göreli klasör kabul ediliyor** (`AddUrlViewModel.cs:196`): `Path.IsPathFullyQualified` iste; değilse "tam klasör yolu girin" uyarısı.
11. **Ad = mevcut alt klasör** (`DownloadManager.Run.cs:66-71`, Core): `FileName` hedef klasördeki mevcut bir alt klasörle aynıysa motor klasör dalına girip dosyayı alt klasöre sunucu adıyla koyar. Düzeltme: `Add`'de `Path.Combine(folder, name)` mevcut bir klasörse `ArgumentException` ("bu adda bir klasör var"). Test.
12. **Testler / okunabilirlik (Core):** bozuk `queue.json`'da `FileName` = `..\..\x`, `CON`, `a.` → geri yüklenen ad klasör dışına çıkmıyor, ayrılmış ad temizleniyor (test); `Add` ile `CON.txt` → `_CON.txt` (ya da sanitizer ne yapıyorsa o, testle sabitle). `DownloadManager.cs` ~233 `(char)92` → `'\\'`.
13. **UI iş parçacığında disk erişimi** (`MainViewModel.cs:336`): `CanOpen` her `ItemChanged`'de `File.Exists` çağırıyor. CanExecute'te yalnız durum + `FinalPath` kontrol et; `File.Exists` komut çalışırken kontrol edilsin (yoksa "dosya bulunamadı" mesajı).
14. **Ön izleme metni:** resume edilebilir sunucuda da açık bilgi göster ("Devam ettirilebilir: evet"); toplu eklemede "20 bağlantı eklenecek" → "20 URL eklenecek" ("bağlantı" sütunuyla karışıyor).
15. **"Dosyayı aç" / "Klasörde göster" araç çubuğunda yok** (yalnız bağlam menüsü). Araç çubuğuna ekle (tamamlanmış tek seçimde aktif).

## Sonraya (uygulayıcıda iş yok; Opus PLAN.md'ye not düşer)
- Varsayılan 8 bağlantı = host bütçesi 8 → aynı host'a aynı anda yalnız 1 indirme başlıyor (eşzamanlı 3 ayarına rağmen). Faz 10 ayarlarında varsayılanlar/açıklama gözden geçirilecek.
- `RemoveAsync(deleteFiles:true)` silme hatasını yutuyor; kullanıcıya bildirim Faz 10.
- Aynı URL+klasör farklı adla eklenince mevcut öğe döner, yeni ad yok sayılır (mevcut mesaj yeterli).
- Güvenlik (Faz 10/12): indirilen dosyalara Mark-of-the-Web (`Zone.Identifier`) yazılmıyor; çift tık `.exe`'yi doğrudan çalıştırıyor.

# Faz 9 — revize 2

Revize 1'in 15 maddesi doğrulandı (build 0 uyarı, 397/397 test; ekranda: toplu ekleme sırası, açılışta "Hepsini başlat", araç çubuğu "Dosyayı aç/Klasörde göster", kapanışta Queued korunuyor + aktif öğe Paused, ~790 DIP genişlikte araç çubuğu sarıyor, 3 eşzamanlı indirmede pencere sürüklenebiliyor). Kalanlar:

## Önemli
16. **Aktif indirme yokken kapatma çöküyor.** Ekranda görüldü: "Pencere kapatılırken Visibility Visible olarak ayarlanamaz veya Show, ShowDialog, Close … çağrılamaz" → pencere "duraklatılıyor" katmanında asılı kalıyor. Neden: aktif indirme yokken `DisposeAsync` eşzamanlı biter, `await` aynı çağrıda devam eder ve `MainWindow.xaml.cs:107` `Close()` hâlâ `OnClosing` içinde çağrılır. Düzeltme: `Close()`'u her zaman `Dispatcher.BeginInvoke(... Close)` ile ertele (ya da `ShutdownAsync` öncesi `await Dispatcher.Yield()`); hata yolunda da aynı. Aktif/kuyrukta indirme olmadan ve varken iki yol da çalışmalı.

## Küçük
17. **İlerleme çubuğu diske yazılan bayta bakıyor.** `DownloadItemViewModel.cs:50` canlı ilerlemede `PersistedBytes` kullanıyor; 8 MB dosyalarda çubuk "İndiriliyor 1,9 MB/sn, 4 sn" iken %0 kalıp sonda %100'e atlıyor. Canlı ilerlemede `ReceivedBytes` kullan (`Math.Min(total)` ile kırp); duraklatılmış/kalıcı değerde `PersistedBytes` kalsın.
18. **Varsayılan boyutta yatay kaydırma çubuğu.** Varsayılan genişlikte (dikey kaydırma çubuğu da varken) DataGrid altında yatay kaydırma çubuğu çıkıyor; sütun toplamı görünür alanı birkaç piksel aşıyor. Sütunlar sığsın (yıldızlı sütunlara `MinWidth`, toplam sabit genişliği küçült) ya da `HorizontalScrollBarVisibility="Disabled"` — pencere ~790 DIP'e küçültülünce de sütun başlıkları okunur kalmalı.
