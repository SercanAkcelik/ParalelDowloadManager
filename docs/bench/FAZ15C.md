# Faz 15c — HTTP yanıtından önce kapanan bağlantılar (`max2`)

Codex yazdı (2 tur), Opus inceledi ve ölçtü. Brief: `docs/briefs/15c.md`; Codex çıktıları `docs/briefs/15c-codex-sonuc*.md`; revize notu `REVIEW-ARSIV.md`.

## Değişiklik
- Aynı uçta 2 sn içinde **tekrarlanan** başlık öncesi kapanış (ret/reset/EOF), kapanan deneme başladıktan sonra başka worker diske yazmışsa **sessiz eşzamanlılık sinyali** sayılır. Tekil reset sınırı düşürmez.
- Bu sinyalde sınır yarıya bölünmez; o anda **gövdesi akan başarılı bağlantı sayısına** (gözlenen sunucu kapasitesi) iner ve cooldown'a takılmaz. 429 ve watchdog sinyalleri eski yarıya düşürme + cooldown davranışında kalır. Geri artış mevcut `TryRecover` ile tek tek yoklar.
- Bekleyen worker yuvasını bırakır. Düşürme eldeki yuvaları ve havuzdaki TCP bağlantılarını kapatmaz (bilinçli; kodda yorumlu).
- Trace: `concurrency` olayında `reason: capacity`, `observed`; `close`/`retry_wait`'te `before_response_headers`.
- Testler: 2 ve 5 izinli mock sunucuda sınır doğrudan 2/5'e iner, dosya bayt bayt doğru; tekil reset düşürmez; 429 `Retry-After` testleri aynen geçer. 680/680.

## Ölçüm (eşleştirilmiş, 1 ısınma + 5 tur; `results/m15c-r1-*`; taban `publish/baseline-15c` = 15b)
| senaryo | konfig | taban medyan (ms) | 15c medyan (ms) | 15c IQR | istek (taban → 15c) |
|---|---|---|---|---|---|
| max2 | default | 862,3 | **405,1** | 353,6–554,3 | 27 → 27 |
| max2 | equal8 | 853,3 | **542,9** | 357,5–573,5 | 27 → 27 |
| max5reject | default | 245,3 | 325,5 | 262,9–353,8 | 21 → 22 |
| max5reject | equal8 | 305,8 | 260,7 | 257,6–261,1 | 22 → 21 |
| drop2m | default | 372,2 | 278,3 | | 26 → 25 |
| drop2m | equal8 | 369,4 | 353,1 | | 26 → 25 |
| gofile5 | default / equal8 | 9274,6 / 9258,2 | 9248,5 / 9269,3 | | 24 |
| slow1of3 | default / equal8 | 871,1 / 870,2 | 882,9 / 882,1 | | 27 → 23 |
| tiny | default / equal8 | 86,4 / 133,6 | 87,9 / 91,5 | | 2 |

- `max2` ~2,1× (default) ve ~1,6× (equal8) hızlandı. Turlar iki kipli (~0,35 sn ya da ~0,55 sn).
- **Kabul kısmen:** süre hedefi (≤ 0,4 sn) default'ta sınırda, equal8'de tutmadı; **istek hedefi (≤ 12) tutmadı** (27). Kalan maliyet: başlangıçta planlanan 8 parça + uç bölmeleri her biri ayrı Range isteği. Sınır düştükten sonra başlanmamış parçaları birleştirmek journal/yeniden deneme tutarlılığını riske attığı için yapılmadı (Codex gerekçesi, Opus kabul etti). Sonraya: ilk parça sayısını ilk yanıtlardan sonra belirlemek ya da başlanmamış parçaları güvenli birleştirmek.
- `max5reject/default` +80 ms ama aynı koşuda equal8 −45 ms ve taban kendi içinde 245 ↔ 306 ms oynuyor: gürültü sayıldı (trace'te sınır doğrudan 5'e iniyor, 4'e değil). `drop2m` ilk ölçümdeki aşım trace ile gürültü çıktı (eşzamanlılık olayı yok).

## Hetzner `-c 8` el denemesi (2026-12-07)
Hem 15c hem taban (`baseline-15c`) bu sırada 429 ile başarısız: taban 206×2 / 429×17, 15c 206×3 / 429×24. Sunucu şu an bu IP'yi kısıtlıyor (aynı gün çok sayıda deneme); **15c kaynaklı gerileme değil**, ama sorun açık kalıyor (Faz 12b notu). 429 yolu bu fazda değişmedi.
