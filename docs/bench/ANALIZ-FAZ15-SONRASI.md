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
