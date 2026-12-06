# Faz 15b — Yavaş bağlantı kuyruğu: sonuç

**Değişiklik:** dinamik bölmede ikinci geçiş ("kuyruk kuralı"). 1 MiB eşiğinde kurban yoksa, boştaki worker belirgin yavaş bir segmenti 64 KiB'a kadar simetrik böler. Şartlar:
- `v ≤ 0,5 × F`;
- `ETA ≥ 2 × (bağlantı maliyeti + devralınacak/F)`;
- `ETA ≥ 250 ms`.

Hız tanımları:
- `v`: kurbanın ilk bayttan, ilk okuma hariç ölçülen hızı. En az 150 ms ölçüm ister.
- `F`: worker'ın son bitirdiği segmentin aynı tanımla ölçülen hızı (≥ 256 KiB, 5 sn taze; bilinmeyen ölçüm önceki değeri ezmez) ile aktif segmentlerin v'lerinin büyüğü.

Kısıtlar:
- İlk bölme ve `FromSnapshot` değişmedi.
- Hız sınırı etkinken kural kapalı.

Seçenekler `TailMinSplitBytes` (64 KiB) ve `TailSlowRatio` (0,5).

Taban: `publish/baseline-15b` (15a sürümü). Protokol: PLAN "Ortak ölçüm protokolü"; 1 ısınma + 5 tur, eşleştirilmiş, dönüşümlü.

## Hedef: `slow1of3` (son sürüm, `results/final15b-r5-*`)
| konfig | taban medyan (ms) | 15b medyan (ms) | 15b tur aralığı | istek |
|---|---:|---:|---|---|
| default | 8344 | **874** | 853–916 | 15 → 28 |
| equal8 | 8339 | **904** | 893–929 | 15 → 27 |

Fazladan indirme `slow1of3`'te +1–2 puan, kabul sınırı bu senaryo için konmamıştı. Trace'te kuyruk bölmeleri ~275 ms'de başlıyor, çünkü `v` için 150 ms ölçüm gerekiyor (`results/tr15b-r5-*`).

## Gerileme matrisi (`results/reg15b-*`, revize 3 sürümü)
Sütunlar: taban, 15b, fark, tolerans, istek ve fazladan indirme oranı. Süreler ms cinsinden.

| senaryo | konfig | taban | 15b | fark | tolerans | sonuç | istek | fazladan indirme |
|---|---|---:|---:|---:|---:|---|---|---|
| big1g | default | 2454.2 | 2831.1 | +15.4% | 122.7 | aştı (gürültü, aşağıda) | 14→14 | 1.0028→1.0052 |
| big1g | equal8 | 2779.6 | 1706.2 | -38.6% | 139.0 | OK | 14→15 | 1.0028→1.0028 |
| drop2m | default | 315.4 | 285.9 | -9.4% | 50.0 | OK | 25→27 | 1.0000→1.0088 |
| drop2m | equal8 | 356.3 | 259.6 | -27.1% | 53.4 | OK | 25→26 | 1.0000→1.0069 |
| fast32 | default | 6909.3 | 6885.6 | -0.3% | 345.5 | OK | 9→9 | 1.0000→1.0000 |
| fast32 | equal8 | 6905.1 | 6915.0 | +0.1% | 345.3 | OK | 9→9 | 1.0000→1.0000 |
| gofile5 | default | 9249.1 | 9260.1 | +0.1% | 462.5 | OK | 24→24 | 1.0000→1.0000 |
| gofile5 | equal8 | 9270.2 | 9332.4 | +0.7% | 463.5 | OK | 24→23 | 1.0000→1.0080 |
| lat150 | default | 3655.1 | 3672.7 | +0.5% | 182.8 | OK | 9→9 | 1.0000→1.0000 |
| lat150 | equal8 | 3669.2 | 3724.3 | +1.5% | 183.5 | OK | 9→9 | 1.0000→1.0000 |
| line100 | default | 8443.8 | 8447.2 | +0.0% | 422.2 | OK | 9→9 | 1.0000→1.0000 |
| line100 | equal8 | 8459.3 | 8462.2 | +0.0% | 423.0 | OK | 9→9 | 1.0000→1.0000 |
| max2 | default | 838.8 | 839.1 | +0.0% | 125.8 | OK | 27→27 | 1.0000→1.0000 |
| max2 | equal8 | 847.7 | 854.6 | +0.8% | 127.2 | OK | 27→27 | 1.0000→1.0000 |
| max5reject | default | 261.1 | 291.5 | +11.6% | 50.0 | OK | 22→22 | 1.0038→1.0019 |
| max5reject | equal8 | 309.3 | 273.8 | -11.5% | 50.0 | OK | 21→22 | 1.0000→1.0053 |
| norange | default | 26290.3 | 26266.2 | -0.1% | 1314.5 | OK | 3→3 | 1.0019→1.0006 |
| norange | equal8 | 26299.3 | 26284.5 | -0.1% | 1315.0 | OK | 3→3 | 1.0012→1.0006 |
| pause | default | 7718.7 | 7723.1 | +0.1% | 385.9 | OK | 18→18 | 1.1561→1.1561 |
| pause | equal8 | 7787.4 | 7021.8 | -9.8% | 389.4 | OK | 18→18 | 1.1652→1.0348 |
| perconn2m | default | 6618.7 | 6662.7 | +0.7% | 330.9 | OK | 9→9 | 1.0000→1.0000 |
| perconn2m | equal8 | 6645.6 | 6623.7 | -0.3% | 332.3 | OK | 9→9 | 1.0000→1.0000 |
| signed | default | 6647.7 | 6636.9 | -0.2% | 332.4 | OK | 10→10 | 1.0000→1.0000 |
| signed | equal8 | 6632.9 | 6672.5 | +0.6% | 331.6 | OK | 10→10 | 1.0000→1.0000 |
| tiny | default | 104.0 | 90.4 | -13.1% | 50.0 | OK | 2→2 | 1.0000→1.0000 |
| tiny | equal8 | 91.4 | 93.2 | +2.0% | 50.0 | OK | 2→2 | 1.0000→1.0000 |

- Fazladan indirme artışı en çok +0,9 puan (`drop2m`), sınır +2 puan. `pause` oranı (1,16) kesinti senaryosunun doğası; tabanda da aynı.
- **Matris revize 3 sürümüyle koşuldu.** Revize 4 ve 5 yalnız F'yi etkiler: 4 kuralı daraltır, 5 geçerli referansı korur. Son sürümde trace ile `lat150`, `signed`, `fast32`, `max2`, `max5reject`, `perconn2m` (default+equal8) ve `big1g`'de kuyruk bölmesi **0** (`results/tr15b-r5-*`, `results/trbig15b-*`).
- `drop2m`, `gofile5`, `tiny`, `norange`, `line100` ve `pause` son sürümle ayrıca koşulmadı.

## `big1g`
Tur değerleri iki sürümde de 1,0–8,2 sn arasında oynuyor ve yön tutarsız: r3 matrisi +%15/−%39, r5 koşusu +%110/−%19. Kuyruk kuralı `big1g`'de hiç tetiklenmiyor ve istek sayıları aynı.

Aynı exe'nin kendisiyle A/A karşılaştırması (`results/aa15b-*`) +%17/+%19 "aşım" verdi. **Karar:** disk gürültüsü, sürüm etkisi yok. 15a'daki kararla aynı (öneri 7, "belirsiz").

## Revize geçmişi (ayrıntı `REVIEW-ARSIV.md`)
1. İlk sürüm: 0,97 sn. F, `SpeedTracker`'dan geliyordu.
2. Revize 1 (Codex 1. inceleme): F ve v aynı tanıma getirildi. 150 ms asgari, hızlı parçalarda F'yi sıfırladı → 8,3 sn.
3. Revize 2: F için asgari 30 ms'ye indi. Loopback'te gövde süresi bundan da kısa olduğu için yine 8,3 sn.
4. Revize 3: F'nin süre asgarisi kalktı (1 ms taban, ≥64 KiB) → 0,86 sn.
5. Revize 4 (Codex 2. inceleme): patlamaya karşı F için ≥256 KiB. Küçük parça bitiren worker referansı 0'la ezdi → iki kipli 0,9/2,35 sn.
6. Revize 5: bilinmeyen ölçüm referansı ezmiyor → 0,87/0,90 sn.

Alınmayan Codex bulguları (gerekçe REVIEW-ARSIV):
- hız sınırı bayrağının kilit dışında okunması;
- public fabrika imzaları.
