# Faz 15 sonrası ayrıntılı analiz — kalan farklar ve kökleri

Tarih: 2026-12-07. Veri: `results/final15e-20261207-030046/runs.csv` (default konfig, 5 ölçüm turu, yalnız başarılı turlar, medyan). Önceki teşhis: `FAZ15-TESHIS.md`, `FAZ15B.md`, `FAZ15C.md`.

Bench üç süre yazar: **start** (süreç başlatma → ilk bayt), **transfer** (ilk bayt → son bayt), **e2e** (uçtan uca). Bu ayrım farkın *nerede* kaybedildiğini gösterir.

## 1. Özet tablo — farkın nerede kaybedildiği (ms, medyan)

| senaryo | istemci | e2e | start | transfer | istek | bağlantı | ret | kopma | 429 |
|---|---|---|---|---|---|---|---|---|---|
| max2 | BoltFetch CLI | 513 | 55 | 404 | 27 | 2 | 6 | 0 | 0 |
| max2 | BoltFetch Masaüstü | 804 | 327 | 410 | 27 | 2 | 7 | 0 | 0 |
| max2 | IDM | 513 | 210 | 184 | 9 | 9 | 8 | 0 | 0 |
| max2 | MDM CLI | 235 | 56 | 152 | 12 | 4 | 15 | 0 | 0 |
| max2 | MDM uyg. | 170 | 28 | 96 | 12 | 4 | 14 | 0 | 0 |
| max5reject | BoltFetch CLI | 388 | 61 | 210 | 22 | 5 | 3 | 0 | 0 |
| max5reject | BoltFetch Masaüstü | 570 | 344 | 114 | 21 | 5 | 3 | 0 | 0 |
| max5reject | MDM uyg. | 217 | 30 | 89 | 22 | 10 | 10 | 0 | 0 |
| slow1of3 | BoltFetch CLI | 873 | 46 | 761 | 27 | 8 | 0 | 0 | 0 |
| slow1of3 | BoltFetch Masaüstü | 1121 | 313 | 762 | 28 | 9 | 0 | 0 | 0 |
| slow1of3 | IDM | 3869 | 294 | 3511 | 23 | 23 | 0 | 0 | 0 |
| slow1of3 | MDM uyg. | 225 | 33 | 162 | 47 | 12 | 0 | 0 | 0 |
| drop2m | BoltFetch CLI | 309 | 78 | 149 | 25 | 8 | 0 | 4 | 0 |
| drop2m | BoltFetch Masaüstü | 525 | 320 | 141 | 27 | 9 | 0 | 4 | 0 |
| drop2m | MDM uyg. | 183 | 39 | 94 | 34 | 15 | 0 | 6 | 0 |
| gofile5 | BoltFetch CLI | 9257 | 50 | 9137 | 24 | 8 | 0 | 0 | 3 |
| gofile5 | BoltFetch Masaüstü | 9508 | 322 | 9133 | 24 | 8 | 0 | 0 | 3 |
| gofile5 | IDM | 9058 | 248 | 8690 | 292 | 292 | 0 | 0 | 276 |
| gofile5 | MDM uyg. | 8612 | 24 | 8571 | 19 | 9 | 0 | 0 | 1 |
| tiny | BoltFetch CLI | 74 | 54 | 0 | 2 | 1 | 0 | 0 | 0 |
| tiny | BoltFetch Masaüstü | 351 | 317 | 0 | 2 | 1 | 0 | 0 | 0 |
| tiny | MDM uyg. | 80 | 45 | 16 | 4 | 3 | 0 | 0 | 0 |
| perconn2m | BoltFetch CLI / Masaüstü | 6642 / 6898 | 48 / 329 | 6512 / 6515 | 9 | 8 | 0 | 0 | 0 |
| perconn2m | MDM uyg. | 6624 | 43 | 6552 | 9 | 8 | 0 | 0 | 0 |

## 2. Bulgular

### B1 — Masaüstü: her senaryoda sabit ~270 ms başlangıç kaybı (en büyük masaüstü kalemi)
- Masaüstü `start` her senaryoda 313–344 ms; CLI 46–78 ms. Transfer süreleri CLI ile **aynı** (max2 404/410, slow1of3 761/762, perconn2m 6512/6515). Yani masaüstü motoru CLI kadar hızlı; fark yalnız indirmenin başlatılmasında.
- Bench masaüstüne `BoltFetch.exe --add <url> --start` ile ikinci süreç başlatarak ekliyor (MDM uyg. de `/d <url>` ile aynı yöntem → karşılaştırma adil). MDM'in ikinci süreci 24–45 ms.
- Bu ölçüm, tek dosya sıkıştırması kapatılmadan (`463c545`, `--add` açılışı 295 → 158 ms) **önce** alındı. Beklenen yeni masaüstü `start` ≈ 180–190 ms; MDM'e göre hâlâ ~150 ms fark kalır (.NET çalışma zamanı + WPF derlemelerinin yüklenmesi).
- Masaüstü e2e farkının büyük kısmı buradan: max2 804 ↔ CLI 513, max5reject 570 ↔ 388, drop2m 525 ↔ 309, tiny 351 ↔ 74.
- Not: gerçek tarayıcı yolu `--add` değil, NativeHost (Native AOT) → pipe. Bu yolun gecikmesi hiç ölçülmedi.

### B2 — max2: transfer 4× yavaş; kök = fazla Range isteği + ret sonrası üstel bekleme
- Transfer: biz 404 ms, MDM uyg. 96, MDM CLI 152, IDM 184. İstek: biz 27, MDM 12, IDM 9.
- MDM **daha çok** ret yiyor (14–15, bizde 6–7) ama yine de hızlı → ret sayısı değil, **ret sonrası ne kadar beklendiği** ve **kaç ayrı istek atıldığı** belirleyici.
- 15a izleri: ret → `reason=transient` üstel retry; tek worker zincirinde planlanan bekleme çoğu turda 700 ms, bir turda 1500 ms. 15c sınırı gözlenen kapasiteye (2) indiriyor, ama başta planlanan 8 parça + bölmeler ayrı Range isteği olarak kalıyor (27 istek).
- `-c 2` kontrolü (15a): 27 → 4 istek, ~613 ms kazanç → baştan doğru sayıda bağlantı ve parça kazancı kanıtlı.

### B3 — slow1of3: transfer 761 ms ↔ MDM 142–162 ms; kök = yavaş bağlantıyı geç fark etme
- 15b kuyruk kuralı 8,3 sn → 0,87 sn yaptı. Kalan 0,6 sn: yavaş bağlantının (128 KB/s) son parçası bölünene ya da yarıştırılana kadar geçen süre.
- MDM daha çok istek atıyor (44–47; bizde 27) ve 12 bağlantı kullanıyor → yavaş parçayı erken bölüyor ya da ikinci bağlantıyla yarıştırıyor (15b adım 4, uygulanmadı).
- Watchdog parametreleri: `slow_duration_ms=5000`, `slow_min_workers=3` — kısa dosyada hiç devreye girmiyor (15a doğrulandı).

### B4 — gofile5: transfer 9137 ↔ MDM 8571 ms (%6,6); hipotez = 429 sonrası yarıya düşürme
- Teorik alt sınır: 5 bağlantı × 2,5 MB/s = 12,5 MB/s → 100 MiB ≈ 8,39 sn. MDM uyg. 8,57 (sınıra çok yakın), biz 9,14 → ~0,75 sn kayıp.
- Biz 8 bağlantıyla başlıyor, 3 adet 429 alıyoruz. 429 yolu hâlâ **yarıya düşür + cooldown** (15c yalnız başlık öncesi kapanışı kapasiteye indirdi). 8 → 4'e inip cooldown sonrası 5'e yavaş dönmek = bir süre 4 bağlantıyla (10 MB/s) indirmek. **Doğrulanmadı — trace ile kontrol edilmeli.**
- Gerçek hayatta en yaygın senaryo (dosya paylaşım siteleri) → öncelikli.

### B5 — drop2m: transfer 141–149 ↔ MDM 94 ms; küçük
- Kopmada yeniden bağlanma maliyeti. MDM daha çok bağlantı açıyor (15). Fark ~50 ms; öncelik düşük.

### B6 — Güçlü olduğumuz yerler
- perconn2m/signed/fast32/line100/norange: CLI ve MDM transferi eşit (fark < %1).
- big1g, lat150, tiny (CLI), pause: BoltFetch CLI birinci.
- tiny'de az bağlantı (1) ve fazla indirme yok (overfetch 1,0; MDM 2,0).
- MDM uyg. fast32'de 10,78 sn (bizden %52 yavaş) — MDM'in zayıf yeri.

## 3. Öneri: Faz 17 adayları (etki / risk sırasıyla)

| # | iş | hedef senaryo | beklenen kazanç | risk |
|---|---|---|---|---|
| 17a | 429'da da gözlenen kapasiteye in (yarıya bölme yerine o an başarılı akan bağlantı sayısı); önce trace ile B4'ü doğrula | gofile5 | ~0,5–0,7 sn (%6) | düşük (15c deseni hazır) |
| 17b | Ret sonrası beklemeyi kısalt: kapasite sinyali gelince bekleyen worker'lar üstel retry yerine yuvaya sıraya girsin; başlanmamış parçaları sınır düştüğünde güvenli birleştir (ya da ilk parça sayısını ilk yanıtlara göre belirle) | max2, max5reject | max2 ~400 → ~150–200 ms | orta (journal tutarlılığı) |
| 17c | Yavaş parçayı yarıştırma: kuyrukta boşta worker varken en yavaş parçanın kalanını ikinci bağlantıyla baştan/sondan indir, ilk biten kazanır | slow1of3, drop2m | ~761 → ~200–300 ms | orta (fazla indirme, iptal) |
| 17d | Masaüstü `--add` hızlı yolu: pipe'a WPF yüklenmeden gönderim (gerekirse küçük AOT başlatıcı); gerçek tarayıcı yolunu (NativeHost → pipe) ölç | tüm masaüstü senaryolar, tiny | ~150 ms her ekleme | düşük–orta |
| 17e | Yeniden ölçüm: `final` matrisi + masaüstü `start` doğrulaması | — | — | — |

Kabul ölçütü önerisi: her adım eşleştirilmiş 1+5 tur, tolerans kuralı (≥1 sn: %5; <1 sn: max(50 ms, %15)); gerileme matrisi (perconn2m, signed, fast32, big1g, lat150, tiny) tolerans içinde.

## 4. Trace doğrulaması (2026-12-07 11:37, güncel CLI, `results/20261207-113659/trace`)

Danışma: Codex görüşü `ANALIZ-codex-gorus.md`; Opus danışmanı. Çelişkide trace kazanır.

- **B4 doğrulandı ve sanılandan ciddi — kayıp dosya boyuyla büyüyor.** `gofile5`: 3 adet 429 ilk 25 ms'de (8 − 5 = 3, hepsi ilk patlamada) → sınır 8 → **4** (`concurrency dir=down limit=4`), indirmenin geri kalanında hiç 5'e çıkmıyor (geri artış için 30 sn sessizlik gerekiyor; tüm `slot_wait` olayları `limit=4`). Sunucunun gerçek kapasitesi 5. İlk açık 5 akış bitince indirme 4 akışla sürüyor. Büyük dosyada (1 GB) bu, indirmenin çoğunda **%20 hız kaybı** demek. Sabit maliyet değil.
- **B2 kökü bulundu — bekleyen worker parçayı rehin tutuyor.** `max2`: sınır doğru şekilde hemen 2'ye iniyor (15c çalışıyor). Ama ret alan 4 worker'ın bekleme süreleri üstel artıyor: 100 / 100 / 200 / 400 / **800 ms**. Bu sürede parçaları (seg 4–7) kimseye verilmiyor. 2 yuva **boşta** iken seg 6 428 ms'de, seg 7 **830 ms'de** başlıyor ve indirme 853 ms'de bitiyor. Yani transfer süresinin ~%85'i boş beklemede geçiyor. Kapasite sinyalinde parça havuza geri verilip worker yuva sırasına girerse beklenen süre ~120–150 ms.
- **B3 iki parçalı.** `slow1of3`: (1) hızlı işin tamamı 24 ms'de bitiyor, ilk kuyruk bölmesi **267 ms'de** (33 → 267 ms arası algılama boşluğu, hız örneği penceresi). (2) Bölme sonrası 283 ms'de her şey bitmiş ama 2 yavaş bağlantı kendi kalan ~100 KB'ını 128 KB/s ile **766 ms'ye kadar** indiriyor (64 KiB taban + yavaş tarafın kendi payı). Taban küçültmek çözmez. Kalan işi hızlı bağlantıya devretmek ya da yarıştırmak gerekir. MDM'in %10–20 fazla aktarımı da bunu gösteriyor.
- **B5:** kopmada 100 ms sabit retry beklemesi (Codex, 15c izi).

## 5. Uzlaştırılmış Faz 17 sırası

| sıra | adım | neden önce | risk |
|---|---|---|---|
| 1 | **17a** — 429'da sınırı yarıya değil, o an akan başarılı bağlantı sayısına indir (15c kapasite deseni). `Retry-After` korunur. | Trace ile kanıtlı, kayıp dosya boyuyla büyüyor, en yaygın gerçek senaryo (dosya paylaşım siteleri) | düşük |
| 2 | **17b** — Kapasite sinyalinde (sessiz sınır / 429) worker üstel bekleme yerine parçayı havuza geri verip yuva sırasına girer. Parça birleştirme yok. | Trace ile kanıtlı, max2 ~850 → ~150 ms beklenir; masaüstü max2 gerilemesini de kapatır (kabul: masaüstü max2 ≤ 0,51 sn) | düşük–orta |
| 3 | **17d** — Masaüstü: önce gerçek yolları ölç (`--add` güncel exe ile, NativeHost → pipe). Fark sürüyorsa WPF yüklenmeden pipe'a gönderen hızlı yol. | Kullanıcı önceliği masaüstü; ölçüm olmadan iş yapılmaz | düşük |
| 4 | **17c** — Yavaş kuyruk: boşta worker varken yavaş parçanın kalanını hızlı bağlantıya devret / yarıştır; kopmada ilk yeniden deneme beklemesiz. | slow1of3 ve drop2m; en riskli (çift yazma, journal) | orta |
| 5 | **17e** — Tam matris yeniden ölçüm (5 istemci) + RAPOR güncellemesi | — | — |
