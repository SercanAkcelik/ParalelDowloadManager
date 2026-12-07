# BoltFetch — Faz 14 test sonuçlarının değerlendirmesi

**Tarih:** 2026-12-06
**Kaynak:** [RAPOR.md](RAPOR.md). Bu belgedeki bütün sayılar oradan alındı.

**Nasıl okunur:** Değerler indirmenin baştan sona kaç saniye sürdüğünün medyanıdır, yani düşük olan daha iyidir. "Önde/geride" ancak iki koşul birlikte sağlanınca yazıldı: iki programın en iyi ve en kötü tur sonuçları birbirine karışmıyor ve aradaki fark en az %10. Bu koşulu sağlamayan farklar "eşit/belirsiz" sayıldı.

---

## 1. Tek cümlelik sonuç

BoltFetch **IDM'i ölçülebilir biçimde geçiyor**. **MDM ile çoğu durumda berabere**, ama iki senaryoda MDM'in açıkça gerisinde. Masaüstü uygulamasını ise yanlış bir varsayılan ayar (4 bağlantı) IDM'in de gerisine düşürüyor.

| Rakip | Önde | Eşit/belirsiz | Geride |
|---|---|---|---|
| **IDM** (varsayılan ayarlar) | 7 senaryo | 4 | 2 |
| **IDM** (herkes 8 bağlantı) | 9 senaryo | 3 | 1 |
| **MDM CLI** (`pause` hariç 13 senaryo) | 0 | 11 | 2 |

IDM satırları da 13 senaryoya göre; `pause` IDM ile koşulmadı. `pause` dahil edilince MDM CLI'ye karşı eşit/belirsiz sayısı 12 olur.

---

## 2. Üstün olduğumuz noktalar

| # | Nokta | Kanıt (BoltFetch CLI – IDM, sn) | Fark |
|---|---|---|---|
| 1 | **Küçük dosyada anında başlama.** IDM'in açılış gecikmesi 230–280 ms, BoltFetch'inki 45–75 ms. | `tiny`: 0,08 – 0,31 | **4–5×** |
| 2 | **Kesilen bağlantıdan toparlanma.** Sunucu her ikinci bağlantıyı yarıda kestiğinde. | `drop2m`: 0,30 – 0,54 (8 bağlantıda 0,39 – 1,42) | **1,8–3,6×** |
| 3 | **Bağlantı reddeden sunucu.** Sunucu en fazla 5 TCP bağlantısı kabul ettiğinde. | `max5reject`: 0,25 – 0,55 | **2,2×** |
| 4 | **Büyük dosya, sınırsız hız.** 8 bağlantıda. | `big1g`: 1,23 – 2,83 | **2,3×** |
| 5 | **Yüksek gecikmeli sunucu.** 150 ms gecikme. | `lat150`: 3,67 – 4,86 | **1,32×** |
| 6 | **Bağlantı başına hızı sınırlı sunucu.** | `perconn2m` 6,63 – 7,78; `fast32` 6,94 – 8,10 (8 bağlantıda 7,10 – 9,61) | **1,17–1,35×** |
| 7 | **Süreli (imzalı) bağlantı senaryosu.** Bu senaryo daha kısa sürede tamamlandı. Ancak BoltFetch ve IDM'in başarılı turlarında hiç 403 alınmadı, yani bağlantı yenileme hiç tetiklenmedi. Fark yenileme yeteneğinden değil, hızdan geliyor. | `signed`: 6,63 – 7,81 | **1,18×** |
| 8 | **Güvenilirlik.** BoltFetch'in bütün turları başarılı. Bütün dosyalar SHA-256 ile doğrulandı; bozuk inen dosya çıkmadı. | tüm turlar başarılı | — |
| 9 | **Kaldığı yerden devam.** İndirme %40'ta süreç öldürülerek kesildi, sonra devam ettirildi (`pause`). MDM CLI ile aynı seviyede. | `pause`: BoltFetch CLI 7,87 – MDM CLI 8,00 | eşit |

**En güvenilir karşılaştırma, herkesin 8 bağlantı kullandığı ölçümdür.** Orada fark bağlantı sayısından değil, doğrudan motordan gelir. Bu karşılaştırmada BoltFetch 13 senaryonun 9'unda IDM'in önünde.

**Bu üstünlük yalnızca açılış hızından gelmiyor.** Açılış gecikmesi çıkarılıp sadece indirme süresine bakıldığında da BoltFetch daha hızlı. Örneğin `perconn2m`'de 6,51'e karşı 7,48 sn, `lat150`'de 3,23'e karşı 4,35 sn, `fast32`'de 6,67'ye karşı 7,39 sn. Yani fark motorun kendisinden geliyor.

**MDM'e karşı:** Hiçbir senaryoda açık üstünlüğümüz yok. En yakın olduğumuz yer `lat150`: 3,66'ya karşı 4,00 sn. Bu fark %10 eşiğinin hemen altında kaldığı için kurala göre "belirsiz" sayıldı.

---

## 3. Eksik olduğumuz noktalar

Önem sırasıyla:

### 3.1 Yavaşlayan bağlantı — en büyük zayıflık
- **Senaryo:** 3 bağlantıdan biri 128 KB/s'e düşüyor (`slow1of3`).
- **Süre (sn):**
  - BoltFetch: 8,28
  - IDM: 3,63
  - MDM CLI: 0,26
  - MDM uygulaması: 0,22
- **Fark:** IDM'den 2,3 kat, MDM'den **18–32 kat** yavaş.
- **Güçlü kök neden adayı:** BoltFetch yavaş bağlantının kendi payını bitirmesini bekliyor.
  - Kodda bir parçanın bölünebilmesi için en az 1 MiB kalmış olması gerekiyor (`SegmentManager.DefaultMinSplitBytes`, [SegmentManager.cs:61](../../src/BoltFetch.Core/Engine/SegmentManager.cs:61)).
  - 128.000 bayt/sn hızla 1 MiB yaklaşık 8,19 sn sürer. Ölçülen aktarım süresi 8,20 sn, toplam süre 8,28 sn; ikisi de bununla örtüşüyor.
  - Bölmenin o turda tam olarak nerede durduğunu henüz görmedik. Bunu parça kaydı gösterecek; Faz 15'te ilk iş bu kayıt.
- **MDM ne yapıyor:** MDM %13–15 fazladan veri indiriyor. Bu, yavaş kalan parçayı ikinci bir bağlantıyla da çekip yarıştırdığını düşündürüyor (Range yarıştırma). Kodunu incelemedik, yani bu bir çıkarım.
- **Gerçek hayattaki karşılığı:** Yavaş bir ayna, CDN'deki tek bir yavaş sunucu ya da tıkanan bir TCP bağlantısı. Gerçek indirmelerde sık görülür.

### 3.2 En fazla 2 bağlantıya izin veren sunucu
- **Senaryo:** Sunucu en fazla 2 TCP bağlantısı kabul ediyor (`max2`).
- **Süre (sn):**
  - BoltFetch: 0,84
  - IDM: 0,54
  - MDM: 0,23–0,32
- **Fark:** MDM'den 1,8–2,6 kat yavaş. IDM'e karşı sonuç kararsız: varsayılan ayarlarla geride, herkes 8 bağlantıdayken önde.
- **Neden:** Sorun reddedilen bağlantıların sayısı değil, açılan istek sayısı.
  - BoltFetch tur başına 27 HTTP isteği açıyor ve 12 kez reddediliyor.
  - MDM yalnızca 8–11 istekle işi bitiriyor, üstelik 14 kez reddediliyor; yani bizden daha çok ret alıyor.
  - Fazla HTTP isteği güçlü bir teşhis ipucu. Gecikmenin hangi yeniden denemeden geldiğini istek zaman çizelgesi gösterecek; Faz 15'te ilk iş bu kayıt.
  - İlk raporda "56 ret" yazıyordu. Bu sayı yanlış değildi ama beş turun toplamıydı; tur medyanı 12. Raporda tur medyanı ile toplam karıştırılmıştı, düzeltildi.
- **Gerçek hayattaki karşılığı:** Bağlantı sayısını sınırlayan dosya barındırma siteleri. Hetzner'de `-c 8` ile aldığımız 429 hatasının aynı kökten gelip gelmediği **açık bir soru**; bu ölçüm onu kanıtlamıyor.

### 3.3 Masaüstü uygulamasının varsayılan 4 bağlantısı
- **Senaryolar:** Bağlantı başına hızı sınırlı sunucular (`perconn2m`, `signed`, `fast32`).
- **Süre (sn):**
  - Masaüstü, 4 bağlantıyla: 13,5–13,9
  - Masaüstü, 8 bağlantıyla: 7,3–7,7
  - IDM: 7,8–8,1
- **Sonuç:** Varsayılan 4 bağlantıyla masaüstü IDM'den 1,7 kat yavaş. 8 bağlantılı ölçümde IDM'den hızlı göründü. Ancak IDM başka bir koşuda ölçüldü; bu iddiayı aynı oturumdaki karşılaştırma doğrulamalı. Sorun motorda değil, ayarda görünüyor.
- **Dikkat:**
  - 4 ve 8 bağlantı ölçümleri farklı sistem yüklerinde alındı. 8 bağlantılı ölçüm bilgisayar daha yüklüyken yapıldı, yani 8 bağlantının aleyhine. Yine de karar vermeden önce iki ayar aynı oturumda sırayla ölçülmeli.
  - Varsayılan host bütçesi de 8. Tek indirme 8 bağlantıyı kullanırsa, aynı sunucudan sırada bekleyen diğer indirmeler bağlantı bulamaz.

### 3.4 Masaüstü uygulamasının açılış gecikmesi
- `tiny`'de masaüstü 0,38 sn, CLI 0,08 sn sürüyor.
- Farkın kaynağı `--add` yardımcı sürecinin başlaması ve isteğin açık uygulamaya aktarılması.
- Yalnızca küçük dosyalarda hissediliyor.

### 3.5 Belirsiz, kanıtı zayıf olanlar
- **`drop2m`:** MDM'e karşı medyan 0,28'e karşı 0,18 sn, ama turların en iyi ve en kötü sonuçları birbirine karışıyor.
- **`big1g`:** Varsayılan ayarlarla 1,55'e karşı 1,26 sn, ama tur sonuçları çok dağınık. Herkes 8 bağlantıdayken fark yok.

---

## 4. Eşit kaldığımız noktalar (programdan bağımsız sınırlar)

| Senaryo | Neden eşit |
|---|---|
| `line100` (100 Mbit hat) | Hız hattın kapasitesiyle sınırlı; programlar arasında fark kalmıyor. |
| `norange` (sunucu parçalı indirmeye izin vermiyor) | Tek bağlantı zorunlu, herkes 26,3 sn. |
| `gofile5` (en fazla 5 istek, sonra 429 hatası) | Sınırı sunucu koyuyor. Hepsi 8,8–9,3 sn. |
| Gerçek internet (GitHub, ~100 MB) | Sonuçlar 9,9–14,4 sn arasında ama turlar birbirine karışıyor, hiçbir fark anlamlı değil. Hat sınırı ve CDN dalgalanması programlar arasındaki farktan büyük. |

**Önemli:** Senin 100 Mbit'lik hattında, sınır koymayan sıradan bir sunucudan indirirken hiçbir program "açık ara" fark yaratamaz. Fark, sunucunun sorun çıkardığı durumlarda ortaya çıkıyor: yavaş bağlantı, reddedilen bağlantı, kesilen bağlantı ya da bağlantı başına hız sınırı.

---

## 5. Gelişim önerileri (Faz 15)

| Öncelik | Öneri | Kapatacağı açık | Hedef | Zorluk |
|---|---|---|---|---|
| **1** | **Yavaş bağlantıdan kurtulma, kademeli olarak.**<br>**a)** Önce her parçanın kalan baytını, bağlantı hızını ve bölme kararlarını kayda al.<br>**b)** İlk deneme: dosyanın sonuna gelindiğinde boşta bir bağlantı varsa ve yavaş parçanın kalan süresi belirgin şekilde uzunsa, son parçalar için 1 MiB'tan daha küçük bir bölme eşiği kullan.<br>**c)** Bu yetmezse yavaş parçanın kalan kısmını ikinci bir bağlantıyla yarıştır; ilk biten kazanır. Fazladan indirme en fazla %15 olsun.<br>İlgili kod: [SegmentManager.cs:172](../../src/BoltFetch.Core/Engine/SegmentManager.cs:172) | 3.1 | `slow1of3` ≤ 1 sn. Bu IDM'i 3,6 kat geçmek demek; MDM CLI'nin 0,26–0,47 sn'sine göre ölçülebilir bir fark yine kalır. SHA-256 tutmalı. Diğer senaryolarda fazladan indirme ≤ %2. | Orta–yüksek (motor) |
| **2** | **İki bağlantı sınırında fazla istek açmayı düzelt.**<br>**a)** Önce bağlantı kapanma, ilk yanıt, Range ve yeniden deneme zamanlarını kayda al.<br>**b)** 429 gelince sınırı düşürüp sonra kademeli artırma kodda zaten var ([ConcurrencyController.cs:43](../../src/BoltFetch.Core/Engine/ConcurrencyController.cs:43)). Yeni iş, ilk HTTP yanıtından önce kapanan bağlantıları (`max2`'deki gibi) hangi koşullarda bu mekanizmaya bağlayacağımızı belirlemek. Örneğin diğer bağlantılar ilerlerken üst üste erken kapanma olursa sunucunun kaldırdığı kadar bağlantı kullan, fazladan istek açma.<br>İlgili kod: [SegmentWorker.cs:189](../../src/BoltFetch.Core/Engine/SegmentWorker.cs:189) | 3.2. Hetzner'deki 429 ile bağı açık; düzeltmeden sonra ayrıca denenmeli. | `max2` ≤ 0,4 sn ve daha az HTTP isteği. `drop2m` ve `gofile5`'te gerileme olmasın. | Orta (motor) |
| **3** | **Masaüstü varsayılanını 4'ten 8 bağlantıya çıkar; önce ölçerek doğrula.** 4 ve 8 bağlantıyı aynı oturumda sırayla ölç. Tek indirmenin yanı sıra aynı sunucudan iki eşzamanlı indirmeyi ve 429 davranışını da ölç. Host bütçesi de 8 olduğu için bütçeyi buna göre gözden geçir. 2. öneriden sonra yapılmalı. | 3.3 | `perconn2m` ≈ 7,4 sn. IDM'den hızlı olduğu aynı oturumda doğrulanmalı. Aynı sunucudaki ikinci indirme aç kalmasın. | Düşük (ayar + ölçüm) |
| 4 | **Masaüstü açılış gecikmesi; iki giriş yolunu ayrı ayrı ölç.** `--add` yolunda süreç başlangıcını, pipe bağlantısını ve ilk HTTP isteğini ayrı ayrı zamanla. Tarayıcı yakalamayı da kendi giriş noktasından ölç. Böylece hangi kullanım akışında ne kadar kazanılacağı görünür. İlgili kod: [App.xaml.cs:199](../../src/BoltFetch.Desktop/App.xaml.cs:199), [PipeHostBackend.cs:15](../../src/BoltFetch.NativeHost/PipeHostBackend.cs:15) | 3.4 | `tiny` ≤ 0,2 sn | Düşük–orta |
| 5 | **Kesilen bağlantıda daha hızlı yeniden deneme.** 1. ve 2. öneriden sonra yeniden ölç; açık kalırsa ele al. | 3.5 (`drop2m`) | Belirsizliği gidermek | Düşük |
| 6 | **Ölçüm düzeneği.** Turlar arasında güvenli durdurma ve internet testinden önce kısa bir hız ön kontrolü ekle. Sunucu kısıtlıyorsa o testi atla. | Bu testte boşa giden ~1 saat | — | Düşük |
| 7 | **`big1g` araştırması.** Önce disk yazımını ve bağlantı sayısının etkisini profille. Kanıt güçlenmeden değişiklik yapma. | 3.5 (`big1g`) | — | Araştırma |

**Faz 15'in başarı ölçütü:** MDM CLI'ye karşı belirgin geride kaldığımız iki senaryoda (`slow1of3`, `max2`) farkı azaltmak ve IDM'e karşı mevcut kazanımları korumak. Örneğin `slow1of3`'te 8,3 sn'den 1 sn'ye inmek büyük bir iyileşme olur, ama MDM CLI'nin 0,26–0,47 sn'sine göre hâlâ ölçülebilir bir fark kalır. Her öneriden sonra aynı test düzeneğiyle yeniden ölçülmeli. Herkesin 8 bağlantı kullandığı ölçüm ana karşılaştırma olarak kalmalı; bağlantı sayısının etkisini en iyi o ayıklıyor.

---

## 6. Sınırlamalar
- **Yapay sunucu:** Testlerin çoğu aynı bilgisayardaki yapay bir sunucuyla yapıldı. Her senaryo tek bir sunucu davranışını ayrı ayrı ölçüyor. Gerçek sitelerde bu davranışlar bir arada görülür.
- **IDM deneme sürümü:** IDM deneme sürümüydü. Her indirmede çıkan deneme penceresi açılış gecikmesine en fazla 250 ms ekliyor; en çok `tiny`'yi etkiler. Kayıtlı IDM'de bu pencere yok.
- **Az sayıda tur:** Her ölçüm 5 turla yapıldı. Ölçüm sırasında bilgisayarda başka işler de çalışıyordu; aykırı turlar raporda ⚠ ile işaretli.
- **İnternet testi:** Hetzner bu IP'yi kısıtladığı için ölçülemedi. GitHub testinde programlar arasında anlamlı bir fark çıkmadı.

---

## 7. İkinci görüş (GPT raporu) — neler alındı, neler alınmadı

Aynı ham veriler üzerinden GPT'ye de bir rapor hazırlatıldı. GPT'nin iddiaları ham verilerle (`runs.csv`) ve kaynak kodla tek tek karşılaştırıldı.

**Alınanlar ve doğrulanma şekli:**
- **`max2` senaryosunda reddedilen bağlantı sayısı.** Bizim raporda BoltFetch'in 56 ret aldığı yazıyordu. Bu sayı beş turun toplamıydı (10+12+12+12+10) ve tur medyanıyla karıştırılmıştı. Tur medyanı BoltFetch'te 12, MDM'de 14. Darboğaz retler değil, fazladan açılan istekler: 27'ye karşı 8–11. RAPOR.md ve PLAN.md de bu yönde düzeltildi.
- **`slow1of3`'ün kök nedeni 1 MiB bölme eşiği.** Kodda doğrulandı ([SegmentManager.cs:61](../../src/BoltFetch.Core/Engine/SegmentManager.cs:61)). 1 MiB'ı 128 KB/s hızla indirmek yaklaşık 8 saniye sürer; ölçülen 8,28 sn ile örtüşüyor.
- **Kademeli çözüm.** Önce kayıt alınacak, sonra son parçalarda daha küçük bölme eşiği denenecek, yetmezse yarıştırmaya geçilecek. Yarıştırma fazladan trafik getirdiği için en ucuz çözümü önce denemek daha doğru.
- **Masaüstü 4→8 kararından önce ölçüm.** Aynı oturumda iki ayar sırayla ölçülecek, eşzamanlı iki indirme denenecek ve host bütçesi gözden geçirilecek. Ölçümlerin farklı sistem yüklerinde alındığı ve bütçenin 8 olduğu doğru.
- **İki giriş yolunu ayrı ölçmek.** `--add` ve tarayıcı yakalama ayrı ayrı ölçülecek.
- **Gerileme kabul ölçütleri.** `max2` düzeltmesinde `drop2m` ve `gofile5`'te gerileme olmaması kabul şartı oldu.
- **`pause` senaryosu.** Üstünlükler tablosuna "eşit" olarak eklendi.
- **En güvenilir karşılaştırma.** Herkesin 8 bağlantı kullandığı ölçümün en güvenilir karşılaştırma olduğu notu eklendi.

**Alınmayanlar ve nedenleri:**
- **Kod kalitesi övgüsü.** GPT paralel parça yönetimini, devam kaydını ve SHA doğrulamasını "sağlam temel" olarak değerlendirdi. Bu rapor yalnızca ölçülen sonuçları içeriyor; kod kalitesi bu testte ölçülmedi. Ölçülen kısmı zaten raporda var: bozuk inen dosya yok ve `pause` sonucu.
- **Yüzde ile ifade.** GPT farkları yüzde ile verdi, örneğin "%73 daha kısa süre". Bu belge kat oranı kullanıyor (3,6× gibi). Bilgi aynı; tek biçim kalsın diye değiştirilmedi.
- **Öncelik sırası.** GPT'nin önerdiği sıra (slow1of3 → max2 → masaüstü varsayılanı) bizim sıramızla zaten aynı. Ayrıca eklenecek bir şey yoktu.
- **GPT'nin raporunda olmayanlar silinmedi.** GPT `big1g` ve `max5reject` senaryolarındaki üstünlüğümüzden ve belirsiz kalan `big1g` geriliğinden söz etmedi. Bunlar ölçüm verisiyle desteklendiği için bu belgede kaldı.

**İkinci tur (GPT'nin rapor incelemesi) — alınanlar:**
- **"56 ret yanlış" düzeltmesinin kendisi düzeltildi.** 56 sayısı yanlış değildi; beş turun toplamıydı ve tur medyanıyla karıştırılmıştı. Ham veriyle doğrulandı.
- **429 sonrası bağlantı sınırını düşürme zaten var.** Kodda doğrulandı ([ConcurrencyController.cs:43](../../src/BoltFetch.Core/Engine/ConcurrencyController.cs:43)). Bu yüzden 2. önerideki "429 gelince sınırı düşür" maddesi çıkarıldı. Yerine yeni iş yazıldı: ilk yanıttan önce kapanan bağlantıları bu mekanizmaya bağlamak. Hetzner 429'unun aynı kökten gelip gelmediği açık soru olarak işaretlendi. PLAN.md'deki Faz 15 maddesi de buna göre düzeltildi.
- **`signed` senaryosu.** BoltFetch ve IDM'in başarılı turlarında 403 sayısı sıfır; ham veriyle doğrulandı. Avantaj "bağlantıyı yenileme" değil, "daha kısa sürede bitirme" olarak yeniden yazıldı. (Not: MDM CLI'nin turlarında 0–5 arası 403 var, yani o yenileme yolunu kullanmış.)
- **Skor tablosu.** MDM satırının MDM CLI'ye ait olduğu ve `pause` senaryosunun hariç tutulduğu belirtildi.
- **Kök neden dili.** `slow1of3` için "güçlü aday" denildi. Kesin cevabı parça kaydı verecek. MDM'in yarıştırma yaptığı da çıkarım olarak işaretlendi.
- **Masaüstü 8 bağlantı ve IDM.** Masaüstünün 8 bağlantıyla IDM'i geçtiği iddiası, aynı oturumdaki ölçümle doğrulanacak bir iddiaya çevrildi.
- **"Açık ara" yerine ölçülebilir başarı ölçütü.** 5. bölümün sonundaki hedef cümlesi buna göre değiştirildi.

**İkinci tur — alınmayan:** Yok. Bu turdaki bütün maddeler ham veriyle ya da kodla doğrulandı.


## Faz 15d karar tablosu (2026-12-07)
| seçenek | kanıt | karar |
|---|---|---|
| Masaüstü varsayılanı 4 kalsın | Faz 14: 6 senaryoda CLI'nin ~2 katı; IDM'in gerisinde | reddedildi |
| Varsayılan 8 (host bütçesi 8 iken) | Faz 15e: perconn2m/signed/fast32 ~7 sn, lat150 3,9 sn — IDM'in önünde; `max2` 0,51 → 0,80 geriledi | **kabul** (`a013d13`); eski varsayılan 4 bir kez 8'e taşınır |
| Aynı sunucuya ikinci indirme | 8 + bütçe 8 ile ikinci indirme hiç başlayamıyordu | **adil paylaşım** (`aeb4993`): budget/(n+1), fazla worker kalan aralığını geri verir; birim testleri (ikinci ≤ 1 sn başlar, 4+4, biri bitince 8, SHA, journal) |
| Bench ile iki-indirme ölçümü | düzenek tek indirme ölçüyor | yapılmadı; davranış birim testleriyle doğrulandı |
