# Brief: Faz 25 — Aynı indirme bağlantısı / aynı dosya: kullanıcıya sor

Görünen ad PDM; kod adları BoltFetch. Metinler Türkçe (PDM'ye/PDM'nin). Bağlam: `PLAN.md` Faz 22 (onay penceresi
`CaptureConfirmWindow` + `CaptureConfirmViewModel`, `AddUrlViewModel`'i sarar).

## Bugün
- `DownloadManager.Add(request, out alreadyExisted)` (`Core/Queue/DownloadManager.cs` ~:336): aynı URL + aynı klasörde
  **bitmemiş** öğe varsa yeni öğe eklemez, onu döndürür; `MainViewModel` (~:502) "Zaten listede" mesajı gösterir.
- Bitmiş öğe ya da klasörde aynı adlı dosya varsa motor "ad (1).ext" seçer (`DownloadEngine.cs` ~:756, ~:897); asla ezmez.

## İstek (kullanıcı, IDM'deki "Aynı indirme bağlantısı" penceresi gibi)
Tarayıcıdan gelen indirmenin **onay penceresinde**, çakışma varsa uyarı ve seçenekler:

1. **Bitmemiş aynı indirme listede** (aynı URL + klasör; indiriliyor/duraklatılmış/hata/kuyrukta):
   uyarı "Bu indirme listede zaten var (durum: …)." Seçenekler:
   - **Mevcut indirmeyi göster ve devam ettir** (varsayılan; duraklatılmış/hatalıysa devam ettirir, satırı seçer, yeni öğe yok),
   - **Numaralandırılmış adla yeni indirme ekle** (yeni öğe; bugünkü tekrar engelini bu seçim için aşar).
2. **Bitmiş aynı indirme listede** ya da **hedef klasörde aynı adlı dosya var**:
   uyarı "Bu dosya zaten var: <ad>." Seçenekler:
   - **Numaralandırılmış adla ekle** (varsayılan; bugünkü davranış "ad (1).ext"),
   - **Üzerine yaz** (yalnız normal dosya indirmelerinde; HLS/DASH/YouTube'da gizli/pasif),
   - **Mevcut dosyayı göster** (Explorer'da seçer; indirme eklenmez — pencere kapanır, İptal gibi).
- Çakışma kontrolü: URL'ye göre (liste) ve hedef yol (klasör + dosya adı; kullanıcı adı ya da klasörü değiştirirse yeniden
  hesaplanır, probe adı gelince de). Çakışma yoksa pencere bugünkü gibi görünür (ek satır yok).
- **"Seçimimi hatırla ve bunu bir daha sorma"** onay kutusu (iki durum için ayrı ayrı hatırlanır). `AppSettings`:
  `DuplicateInListAction` (Ask | ShowExisting | AddNumbered, varsayılan Ask), `ExistingFileAction` (Ask | AddNumbered | Overwrite,
  varsayılan Ask). Hatırlanmış seçim varsa uyarı satırı yine görünür ama seçim önceden işaretli gelir (kullanıcı yine
  değiştirebilir); onay penceresi atlanmaz. Ayarlar > Genel'e iki açılır liste ("Aynı indirme listedeyse", "Dosya zaten varsa")
  ile bu tercihler değiştirilebilir/sıfırlanır. Ayar dosyası geriye uyumlu (alan yoksa Ask). `SettingsStore`'daki
  `LoadedAutoRegisterBrowser` özel birleştirmesine dokunma.

## "Üzerine yaz" — veri güvenliği (kritik)
- Var olan dosya **indirme başarıyla tamamlanana (ve hash isteniyorsa doğrulanana) kadar silinmez/değiştirilmez.**
  Önerilen: motor bugünkü gibi benzersiz bir adla ("ad (1).ext" vb.) indirir; tamamlanınca öğe `ReplaceTarget` (asıl hedef yol)
  taşıyorsa, asıl dosya başka bir aktif öğenin hedefi değilse `File.Move(tamamlanan, asılHedef, overwrite: true)` (aynı birim)
  ile değiştirilir ve öğenin `FinalPath`'i asıl hedefe güncellenir; kuyruk kaydı buna göre kalıcı olur. Değiştirme başarısızsa
  (dosya açık/kilitli, izin) numaralı dosya kalır, öğe Completed olur ve kullanıcıya açık mesaj (bildirim/ayrıntı) verilir.
- Değiştirme ile Completed arasında çökme: yeniden açılışta tekrar indirme olmamalı (Faz 21d'deki `PendingFinalPath` desenine bak).
- Mark-of-the-Web, kategori klasörü ve `ad (1)` kuralları bozulmasın. Üzerine yazılacak hedef reparse point / klasör ise reddet.
- Bu mantık Core'da test edilebilir olsun (geçici klasörle): tamamlanınca değiştirir; başarısız indirmede eski dosya aynen kalır;
  kilitli hedefte numaralı dosya kalır + mesaj; başka aktif öğenin hedefiyse değiştirmez.

## Kapsam
- Onay penceresi (tarayıcı yakalaması) zorunlu. Elle "Ekle" penceresi tek URL'de aynı uyarıyı gösterebiliyorsa göster (aynı
  `AddUrlViewModel` üzerinden kolaysa), çok URL'de bugünkü davranış kalsın. Pano/`--add --start` yolları değişmez.
- Dokunulabilecek dosyalar: `src/BoltFetch.Core/Queue/**`, `src/BoltFetch.Core/Settings/**`, gerekiyorsa `Core/Engine/DownloadEngine.cs`
  (yalnız tamamlanma/hedef ihtiyacı varsa; tercihen Queue katmanında çöz), `src/BoltFetch.Desktop/**` (CaptureConfirmWindow,
  AddUrl*, MainViewModel, SettingsWindow/SettingsViewModel), yeni `tests/BoltFetch.Tests/Phase25Tests.cs`.

## Testler / güvenlik
- VM testleri: çakışma yok → ek satır yok; listede bitmemiş → varsayılan "göster ve devam ettir", yeni öğe eklenmez; numaralı →
  yeni öğe; dosya var → numaralı varsayılan; üzerine yaz yalnız dosya türünde; hatırlanan seçim ön işaretli; ad/klasör değişince
  yeniden hesap. Core testleri yukarıda. Ayar geriye uyumluluğu.
- Testler gerçek kullanıcı klasörlerine/HKCU'ya yazmaz; WPF pencere ya da exe başlatmaz; arka plan iş parçacığından yakalanmamış
  istisna kaçmaz (kullanıcının ekranına Windows hata penceresi düşüyor).
- Sonunda `dotnet build` (0 uyarı) + `dotnet test`; özet satırları. Dalgalı bilinenler: `SegmentReturnTests`, `Http2Tests.SilentConcurrencyLimit…`
  (tek başına tekrar).

## Teslim
Commit atma. Değişen dosyalar, tasarım notu (üzerine yazma nasıl çalışıyor), test özeti, yapılmayanlar.
