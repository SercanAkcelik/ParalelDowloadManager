# Faz 28 — rc5 testinden çıkan iyileştirmeler

Bağlam: rc5 elle testinde (2026-12-14) proof.ovh.net/files/1Gb.dat indirilirken sunucu IP'yi düşürdü (TCP bağlantısı
zaman aşımı). PDM doğru davrandı (sonunda `AllStalled`, `.part` korundu, Devam %5'ten sürdü) ama:

- Son bayttan hataya kadar ~4 dk (17:25:48 → 17:29:54) satırda yalnız "İndiriliyor" yazdı; neyi beklediği görünmedi.
- Bu süre uzun: `ConnectionFactory.ConnectTimeout = 30 sn` × `MaxRetries 5` + backoff.
- Duraklat→Devam'dan ~1 dk sonra OVH IP'yi yine düşürdü. `RequestGate` ve `ConcurrencyController` her motor
  çalıştırmasında yeniden yaratılıyor (`DownloadEngine.cs:108`); devam, önceki 429/eşzamanlılık bilgisini unutup yeniden
  patlıyor olabilir.

OVH canlı ölçüm için KULLANILMAZ (her ölçüm IP'yi 10+ dk düşürüyor). Ölçüm ve testler `MockDownloadServer` ile.

## 28.1 — Ölçüm (önce bu; düzeltme veriye göre seçilir)
Mock sunucu: `MinRequestInterval = 10 sn` benzeri sınır (+ 429 Retry-After: 10), 8 bağlantı istenmiş, Range destekli.
Senaryo: indir → birkaç 429'dan sonra sınır 1'e insin → Duraklat → Devam.
Ölç ve `docs/briefs/faz28-olcum.md`'ye yaz: Devam'dan sonraki ilk ~15 sn'deki istekler (zaman, yöntem HEAD/GET, Range,
hangi bileşen: probe / segment), kaçı 429 aldı, devam kaç bağlantıyla başladı. Mevcut trace (`TraceTests` düzeneği)
kullanılabilir.

## 28.2 — Sunucu belleği (host başına, uygulama ömrü boyunca)
Ölçüm patlamayı doğrularsa: host (scheme+host+port) başına bellek içi "öğrenilmiş sınır" tutulur:
- son gözlenen eşzamanlılık sınırı (rate-limit sonrası düşülen değer) ve son Retry-After bitiş zamanı;
- aynı host'a yeni çalıştırma (devam veya yeni indirme) bu bilgiyle başlar: bağlantı sayısı öğrenilen sınırdan başlar
  (mevcut kurtarma mantığıyla zamanla artabilir), Retry-After süresi dolmadan ilk istek atılmaz;
- bilgi kalıcı değildir (diske yazılmaz), belli süre sonra (ör. 10 dk 429 görülmezse) unutulur;
- 429 hiç görülmeyen host'lar için davranış değişmez (Hetzner gibi normal sunucularda hız kaybı yok).
Yer: `DownloadManager` ya da motorun paylaşılan bir servisi; tasarımı uygulayıcı mevcut yapıya göre seçer, brief'e not eder.
Devam probe'u gereksiz istek atıyorsa (ör. HEAD + GET) ölçüme göre azaltılabilir; HEAD'in kaldırılması gerekmiyorsa dokunma.

## 28.3 — Bağlantı kurma süresi
`ConnectTimeout` 30 sn → 10 sn (seçenek olarak `DownloadEngineOptions.ConnectTimeout`, varsayılan 10 sn).
Sonuç: sunucu düştüğünde satır ~4 dk yerine ~1-1,5 dk içinde `AllStalled` hatasına düşmeli. Yavaş ama yanıt veren
sunucuları etkilememeli (yalnız TCP/TLS kurulumu; yanıt bekleme `StallTimeout` ile ayrı).

## 28.4 — Bekleme sırasında durum yazısı
- Motor, indirme sürerken (Downloading) bekleme durumunu bildirir: tüm bağlantılar veri alamıyor ve yeniden
  deneniyor → "Sunucuya ulaşılamıyor, yeniden deneniyor (n/5)"; 429 beklemesi → "Sunucu meşgul, N sn sonra yeniden
  denenecek". `ProbeStatus`'tan ayrı bir olay (ör. `DownloadControl.WaitStatus`) ya da onun genişletilmesi.
- `DownloadManager` bunu `StatusNote`'a yazar; `Formatting.cs` `Downloading` durumunda `StatusNote` varsa onu gösterir.
- Bayt gelmeye başlayınca, Duraklat, Tamamlandı, Hata durumlarında not temizlenir.
- Tek bağlantı bekliyor ama diğerleri iniyorsa not gösterilmez (yalnız "hepsi duruk" ya da 429 kapısı).

## Testler
- 28.1 ölçüm testi/düzeneği ve sonucu.
- 28.2: sınırlı mock'ta Duraklat→Devam sonrası ilk 10 sn'de 429 sayısı önceki davranışa göre azalır; devam öğrenilen
  sınırla başlar; 429'suz host'ta bağlantı sayısı değişmez; unutma süresi.
- 28.3: dinlemeyen/drop eden uç (ör. bağlanmayan port) ile `AllStalled` süresi ConnectTimeout'a göre kısalır.
- 28.4: `StallAnyRange` sırasında not görünür; bayt gelince ve Completed/Failed/Paused sonrası temizlenir; Formatting testi.
- Tüm .NET testleri geçmeli (bilinen dalgalı: `SegmentReturnTests.Silent_limit…`).

## Kapsam dışı
PLAN'daki diğer sonraki-faz maddeleri (re-probe bütçesi, yönlendirme bileti, kapının son probe denemesini yemesi,
HTTP/1.1 çoklu TCP) bu fazda yok.

## 28.5 — Onay penceresi tek olsun (kullanıcı isteği, 2026-12-14)
Sorun: tarayıcıdan bir indirme gelince `CaptureConfirmWindow` açılıyor (`WpfDialogService.cs:39`, `ShowDialog`). Kullanıcı
dokunmadan ikinci indirme gelince ikinci pencere birincinin üstüne açılıyor; pencereler birikiyor.
Karar (kullanıcı): yeni onay isteği geldiğinde, açık duran eski onay penceresi **İptal'e basılmış gibi** kapanır (o dosya
inmez, listeye eklenmez), yeni pencere açılır. Ekranda hep en çok bir onay penceresi olur.
- Eski pencerenin sonucu `false`/iptal olarak döner; eski isteğin uzantıya/native host'a yanıtı iptal ile aynı olmalı.
- Kullanıcı eski pencerede bir şey yazmış olsa da kapanır (karar böyle); not: pencere zaten odak dışıysa sorun değil.
- "Aynı indirme / dosya zaten var" (Faz 25) seçenek pencereleri de bu kurala tabi mi? Onay akışının parçasıysa evet.
- Test: art arda iki onay isteği → ilk sonuç iptal, ikinci pencere açık; tek pencere sayısı.

## 28.6 — Tamamlananlar "Geçmiş"e taşınsın (kullanıcı isteği, 2026-12-14)
Sorun: tamamlanan indirmeler ana listede birikiyor.
Karar (kullanıcı):
- O oturumda biten indirmeler ana listede kalır. PDM **yeniden açıldığında** önceki oturumlardan kalan tamamlananlar
  ana listeden çıkar ve **Geçmiş** görünümüne geçer.
- Üst çubukta "İndirmeler / Geçmiş" geçişi. Geçmiş'te: ad, boyut, bitiş tarihi, klasör; arama kutusu; çift tık/sağ tık ile
  Dosyayı aç, Klasörü aç, Geçmişten kaldır, Dosyayla birlikte sil. Geçmiş en yeni üstte.
- Veri: kuyruk öğesine kalıcı bir alan (ör. `Archived`/`ArchivedAt`) ya da ayrı `history.json`; mevcut queue.json ile
  geriye uyumlu (eski dosya sorunsuz yüklenir). Arşivleme başlangıçta bir kez yapılır.
- Yalnız `Completed` taşınır; Hata/Duraklatıldı/Kuyrukta ana listede kalır.
- Aynı indirme/dosya zaten var denetimi (Faz 25) Geçmiş'teki kayıtları da görmeye devam etmeli (davranış değişmesin).
- Test: yükleme sonrası eski Completed'lar arşivde, diğerleri listede; eski queue.json uyumu; geçmişten kaldır/sil;
  Faz 25 yinelenen denetimi arşivlenmiş kaydı görür.

## Uygulama notları (uygulayıcı)
- 28.2: `HostMemory` (Core/Engine), `DownloadEngine` örneğinin alanı (yönetici tek motor kullandığından kuyruktaki tüm çalıştırmalar paylaşır; diske yazılmaz). 429'da `SegmentWorker` etkin sınırı + kapanış süresini + Retry-After'ı yazar; geri kazanım sınırı artırınca güncellenir. Yeni çalıştırma `DownloadCoreAsync` başında `RequestGate`'i kalan süreyle kapatır (ilk istek = probe bekler) ve `ConcurrencyController.SeedLearned` ile worker'lar başlamadan sınırı düşürür (kullanıcı sınırı değişmez, geri kazanım işler). TTL: `DownloadEngineOptions.HostMemoryTtl` (10 dk, son 429'dan). 429 görülmeyen host'ta kayıt yok.
- 28.5: `SingleDialogSlot` + `WpfDialogService.ShowCaptureConfirm` (eski pencere `DialogResult=false`).
- 28.6: `DownloadItem.Archived` / `PersistedItem.Archived` (FormatVersion aynı); `Restore` içinde Completed => Archived. Arayüz: `MainViewModel.DownloadsView/HistoryView`, ana pencerede İndirmeler/Geçmiş RadioButton'ları.
