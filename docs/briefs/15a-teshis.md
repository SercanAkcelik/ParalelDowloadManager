# Brief 15a-teşhis — ölçüm analizi ve FAZ15-TESHIS.md

Yapan: Codex (`workspace-write`). İnceleyen: Opus. Dayanak: PLAN.md "Faz 15" (ortak ölçüm protokolü + 15a), `docs/bench/DEGERLENDIRME.md`, `docs/bench/FAZ15-TASLAK.md`.

## Dokunulabilecek dosyalar
- Yalnız yeni dosya: `docs/bench/FAZ15-TESHIS.md`. Gerekirse yardımcı analiz betiği `tools/bench/Analyze-Trace.ps1` (PowerShell 5.1, UTF-8 BOM, ASCII yorum). Başka dosyaya dokunma, commit atma. Koşu yapma (Opus yaptı); yalnız sonuçları oku.

## Girdiler (Opus koşturdu, `docs/bench/results/` altında)
- `paired15a-*`: `BoltFetchCli` (15a, trace kapalı) ile `BoltFetchCliBase` (15a öncesi, `publish/baseline-15a`) eşleştirilmiş, dönüşümlü; tüm senaryolar, `default` + `equal8`, 1 ısınma + 5 tur.
- `diag15a-*`: yalnız 15a CLI, trace açık; `slow1of3`, `max2`; `default` + `equal8`; 3 tur. Trace: `trace/<senaryo>-<konfig>-<tur>.jsonl`.
- `diag15a-c2-*`: `max2`, `-c 2`, trace açık, 3 tur. Trace: `trace/max2-c2-<tur>.jsonl`.
- Trace şeması: `src/BoltFetch.Core/Telemetry/` ve kodda `Write(` çağrıları; commit `408dfa6` mesajı. Sunucu sayaçları `runs.csv`'de.

## Yanıtlanacaklar
1. **Gerileme (15a kabulü):** trace kapalı yeni CLI, tabana göre PLAN'daki toleransı (≥1 sn senaryolarda %5; <1 sn'de max(50 ms, %15)) aşıyor mu? Senaryo × konfig tablosu: taban medyanı, yeni medyan, fark, tolerans, sonuç. Turlar arası gürültü (IQR) belirtilsin; aşım varsa gürültü mü gerçek mi değerlendir.
2. **slow1of3:** son bölme kararı nerede durdu? Yavaş bağlantının segmenti, kalan baytı, eşik (`threshold`/`cost_bytes`), `split` `none` nedenleri (`below_threshold` vb.), watchdog kararları (`slow` işaretlendi mi, `min_workers_met`), boştaki worker'ların ne kadar beklediği. Zaman çizelgesi özeti: son hızlı worker ne zaman bitti, yavaş parça ne zaman bitti, aradaki süre. FAZ15-TASLAK'taki hipotez (1 MiB alt eşik + watchdog şartları) doğrulanıyor mu?
3. **max2:** trace'teki `request` sayısı sunucu sayacıyla eşleşiyor mu? İsteklerin kaçı probe/reprobe, kaçı ilk Range, kaçı aynı segmentin tekrarı (`range.try > 1`), kaçı bölme sonrası yeni Range? `before_response_headers` kapanışları kaç, retry beklemeleri (gecikme, neden) ne kadar süre yedi? `concurrency` olayları tetiklendi mi?
4. **max2 -c 2:** süre ve istek sayısı `default`/`equal8` ile kıyas; kazancın ne kadarı bağlantı sınırına uymaktan geliyor? 15c için çıkarım.
5. **Sonuç:** her hipotez için "doğrulandı / çürütüldü / belirsiz" ve 15b/15c için somut öneri (PLAN'daki adımlara göre). Veri yetmiyorsa bunu açıkça yaz.

## Biçim
Türkçe, kısa, tablolar. Her sayının kaynağı (dosya ve alan) belirtilsin. Son mesajında: ana bulgular 5–8 madde.
