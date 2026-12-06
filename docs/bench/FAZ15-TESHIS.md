# Faz 15a — Ölçüm teşhisi

15a’nın süre kabulü ölçümde kapanmadı. 28 karşılaştırmanın 25’i tolerans içinde, üçü tolerans üstünde. Bu üç hücrede beş eşleştirilmiş tur kalıcı bir sürüm etkisini ayırmaya yetmiyor. `slow1of3` izleri bölme eşiğini, `max2` izleri HTTP başlıklarından önceki kapanışların tetiklediği yeniden denemeleri gösteriyor.

[P — eşleştirilmiş koşu](results/paired15a-20261206-204304/runs.csv), [D — trace açık teşhis koşusu](results/diag15a-20261206-212607/runs.csv), [C — trace açık `-c 2` kontrolü](results/diag15a-c2-20261206-212723/runs.csv). Aşağıdaki iz adları ilgili klasördeki `trace/` dizinine göre verilmiştir.

## Trace kapalı gerileme matrisi

P/`runs.csv` içinde `scenario × config × client` bazında `warmup=false, ok=true` satırları kullanıldı. 56 ısınma ve 280 ölçüm satırının hepsi başarılı. `ok`, SHA-256 ve tamamlanma kontrollerini içeriyor. `pause` için süreç öldürülüp devam ettirildikten sonraki dosya da doğrulandı. Eşler `round` alanına göre kuruldu. Süreler `e2eMs` medyanı, fark yeni eksi taban. Tolerans taban medyanı ≥1.000 ms ise %5, altında ise 50 ms ile %15’in büyüğü. IQR, beş sıralı değerde dördüncü eksi ikinci değer. IQR üçlüsü taban / yeni / tur bazındaki eşli fark sırasıyla, tüm süreler ms. [PLAN](../../PLAN.md#faz-15--motor-yavaş-bağlantı-kuyruğu-ve-bağlantı-sınırı-planlandı) · [Ölçüm kodu](../../tools/bench/Run-Bench.ps1)

| Senaryo | Konfig | Taban | 15a | Fark | Fark % | Tolerans | IQR T/Y/Δ | Sonuç |
|---|---|---:|---:|---:|---:|---:|---|---|
| big1g | default | 2440,9 | 4253,7 | +1812,8 | +74,27 | 122,05 | 683,1 / 1810,6 / 1483,0 | Aştı |
| big1g | equal8 | 4830,1 | 6593,3 | +1763,2 | +36,50 | 241,51 | 2398,6 / 2233,7 / 3715,5 | Aştı |
| drop2m | default | 288,7 | 308,4 | +19,7 | +6,82 | 50,00 | 55,3 / 49,9 / 74,0 | Geçti |
| drop2m | equal8 | 368,8 | 678,8 | +310,0 | +84,06 | 55,32 | 91,3 / 166,9 / 496,9 | Aştı |
| fast32 | default | 6899,7 | 6837,3 | −62,4 | −0,90 | 344,99 | 21,8 / 12,3 / 92,2 | Geçti |
| fast32 | equal8 | 7421,1 | 6905,8 | −515,3 | −6,94 | 371,06 | 335,6 / 229,1 / 511,2 | Geçti |
| gofile5 | default | 9228,1 | 9258,3 | +30,2 | +0,33 | 461,41 | 25,2 / 16,0 / 52,0 | Geçti |
| gofile5 | equal8 | 9260,8 | 9268,7 | +7,9 | +0,09 | 463,04 | 45,7 / 63,5 / 131,6 | Geçti |
| lat150 | default | 3700,8 | 3727,3 | +26,5 | +0,72 | 185,04 | 69,0 / 86,2 / 182,3 | Geçti |
| lat150 | equal8 | 3720,6 | 3693,3 | −27,3 | −0,73 | 186,03 | 148,2 / 119,6 / 267,8 | Geçti |
| line100 | default | 8487,7 | 8568,3 | +80,6 | +0,95 | 424,39 | 53,7 / 116,4 / 66,8 | Geçti |
| line100 | equal8 | 8536,0 | 8579,4 | +43,4 | +0,51 | 426,80 | 108,1 / 72,1 / 116,9 | Geçti |
| max2 | default | 869,6 | 854,3 | −15,3 | −1,76 | 130,44 | 115,1 / 129,9 / 257,6 | Geçti |
| max2 | equal8 | 911,4 | 880,6 | −30,8 | −3,38 | 136,71 | 338,8 / 146,8 / 485,6 | Geçti |
| max5reject | default | 300,3 | 234,3 | −66,0 | −21,98 | 50,00 | 14,0 / 613,1 / 657,3 | Geçti |
| max5reject | equal8 | 518,5 | 531,0 | +12,5 | +2,41 | 77,78 | 55,0 / 223,4 / 285,1 | Geçti |
| norange | default | 26275,4 | 26273,2 | −2,2 | −0,01 | 1313,77 | 48,8 / 25,0 / 60,0 | Geçti |
| norange | equal8 | 26290,8 | 26268,5 | −22,3 | −0,08 | 1314,54 | 33,0 / 33,2 / 43,5 | Geçti |
| pause | default | 7746,5 | 7818,4 | +71,9 | +0,93 | 387,33 | 22,4 / 39,3 / 40,3 | Geçti |
| pause | equal8 | 7775,7 | 6944,8 | −830,9 | −10,69 | 388,79 | 845,9 / 928,5 / 803,4 | Geçti |
| perconn2m | default | 6708,2 | 6688,5 | −19,7 | −0,29 | 335,41 | 57,8 / 217,6 / 20,4 | Geçti |
| perconn2m | equal8 | 6667,4 | 6620,7 | −46,7 | −0,70 | 333,37 | 54,2 / 43,6 / 81,5 | Geçti |
| signed | default | 6633,7 | 6689,4 | +55,7 | +0,84 | 331,69 | 22,5 / 29,8 / 55,1 | Geçti |
| signed | equal8 | 6732,2 | 6694,6 | −37,6 | −0,56 | 336,61 | 42,4 / 67,8 / 53,3 | Geçti |
| slow1of3 | default | 8274,1 | 8309,6 | +35,5 | +0,43 | 413,71 | 92,1 / 22,1 / 95,5 | Geçti |
| slow1of3 | equal8 | 8286,0 | 8356,5 | +70,5 | +0,85 | 414,30 | 86,9 / 53,0 / 35,8 | Geçti |
| tiny | default | 68,0 | 60,9 | −7,1 | −10,44 | 50,00 | 6,1 / 12,3 / 10,4 | Geçti |
| tiny | equal8 | 91,0 | 89,2 | −1,8 | −1,98 | 50,00 | 77,2 / 41,9 / 33,5 | Geçti |

- **`big1g/default` — sürüm etkisi belirsiz.** 15a beş eşin dördünde daha yavaş. Eşli fark medyanı +393,5 ms, aralık −1016,5 ile +2112,8 ms. 15a medyanını oluşturan 5. turda ilk sunucu isteğine kadar 2111 ms geçmiş (taban 116 ms), gövde aktarımı ise 1721 ms (taban 1941 ms). Başlangıç dalgalanması medyan farkını büyütüyor. Kaynak P/`runs.csv` `round,e2eMs,startMs,transferMs`.
- **`big1g/equal8` — sıra etkisi güçlü, sürüm etkisi belirsiz.** Beş eşin tamamında ikinci koşan daha yavaş. 15a ikinci koştuğu üç turda kaybetti, ilk koştuğu iki turda kazandı. Gövde aktarım süresi de beş turun tamamında aynı yönde değişti. Kaynak P/`runs.csv` satır sırası ve `round,client,e2eMs,transferMs`.
- **`drop2m/equal8` — uçtan uca aşım var, sürüm etkisi belirsiz.** Beş eşin üçünde yavaşlama var, eşli fark aralığı −166,6 ile +587,4 ms. Buna karşılık gövde aktarımı 15a’da beş turun tamamında daha kısa ve her iki sürümde her turda dört kesinti var. Ölçülen farkın hangi kısmının son gövde baytından sonraki dosya tamamlama veya ölçüm gözleminden geldiği bu CSV ile ayrıştırılamıyor. Kaynak P/`runs.csv` `round,e2eMs,startMs,transferMs,aborted`.

## `slow1of3` — bölme 1 MiB eşiğinde durdu

Altı izin her birinde uzun süren 2–3 deneme var. Bunlar `close.dur_ms` ile ayrılıyor ve `close.persisted / dur_ms` yaklaşık 128.000 B/s’lik senaryo sınırıyla uyumlu. Son hızlı kapanıştan son yavaş kapanışa kadar 8,158–8,174 sn geçti. Tablodaki zamanlar iz başlangıcından itibaren `close.t`; hızlı ve yavaş sütunlarında kimlikler **worker/segment**. `split.decision` bölme sırasını, `split.t` olay zamanını verir. [Senaryo ayarı](../../tools/bench/scenarios.json) · [Bölme kodu](../../src/BoltFetch.Core/Engine/SegmentManager.cs)

| D/`trace/slow1of3-*.jsonl` | Yavaş worker/segment | Son başarılı bölme: karar / ms / kurban → yeni | İlk `below_threshold`: karar / ms / kurban / kalan B | Son hızlı: worker/segment @ ms | Son yavaş: worker/segment @ ms | Fark (ms) | `none`: eşik altı / aktif yok |
|---|---|---|---|---|---|---:|---:|
| default-1 | 6/2, 5/6 | 6 / 102,978 / 9 → 13 | 7 / 107,276 / 2 / 1046016 | 7/10 @ 108,838 | 5/6 @ 8279,875 | 8171,037 | 212 / 8 |
| default-2 | 0/1, 2/4, 7/0 | 6 / 49,140 / 4 → 13 | 7 / 49,452 / 4 / 1046016 | 4/10 @ 53,421 | 7/0 @ 8227,041 | 8173,620 | 176 / 8 |
| default-3 | 6/2, 3/4, 4/7 | 7 / 114,635 / 2 → 14 | 8 / 114,880 / 4 / 1046016 | 0/13 @ 122,256 | 4/7 @ 8280,684 | 8158,428 | 176 / 8 |
| equal8-1 | 0/1, 2/5 | 5 / 70,976 / 8 → 12 | 6 / 71,395 / 5 / 1045376 | 1/11 @ 77,676 | 2/5 @ 8240,951 | 8163,275 | 214 / 8 |
| equal8-2 | 5/5, 3/6, 7/0 | 6 / 90,593 / 6 → 13 | 7 / 92,502 / 0 / 1046656 | 2/13 @ 95,734 | 7/0 @ 8261,039 | 8165,305 | 183 / 8 |
| equal8-3 | 0/1, 3/5, 5/7 | 7 / 70,878 / 10 → 14 | 8 / 71,260 / 1 / 1046656 | 1/13 @ 74,348 | 5/7 @ 8236,160 | 8161,812 | 165 / 8 |

- **Bölme eşiği ve simetrik kuyruk — doğrulandı.** Yavaş segmentlerin son başarılı bölmelerinde `victim_remaining` 2.089.472–2.094.592 B idi. Yavaş bağlantıda bunun yarısı, 1.044.736–1.047.296 B kaldı. İlk engelde `threshold=1048576`, `cost_bytes=0`, `victim_slow=false`. Sonraki kararlarda `cost_bytes` en çok 964 B oldu ve eşik aynı kaldı. `below_threshold` en büyük *aktif* kalanı gösterir, dolayısıyla her kararda bir yavaş segmentin ayrı satırı bulunmaz. Son kararlar `no_active_segment` ile kapandı. Kaynak D/`trace/slow1of3-*.jsonl` `split.result,reason,victim,victim_remaining,threshold,cost_bytes,victim_slow,active_segments`.
- **Worker beklemesi.** 5–6 hızlı worker’ın son kapanışından son yavaş kapanışa kadar worker başına yaklaşık 8,16–8,18 sn yeni Range yok. Bu aralık, boşta kalmanın izden hesaplanan yaklaşık süresi. Kuyruk boyunca `split.active_segments` çoğunlukla 2 veya 3 ve `idle_workers` çoğunlukla sırasıyla 5 veya 4. Kod, alınabilir iş kalmadığında worker’ı yuvayı bırakıp bekletiyor. İzlerde `slot_wait` olayı yok. Kaynak D/`trace/slow1of3-*.jsonl` `close.t,worker,range,split.active_segments,idle_workers`. [Worker beklemesi](../../src/BoltFetch.Core/Engine/SegmentWorker.cs)
- **Watchdog işaretlemedi — doğrulandı.** Altı izde de `watchdog` olayı yok ve `transfer_end.slow_marks=0`. `transfer_start` ayarları `slow_min_workers=3`, `slow_duration_ms=5000`, `slow_ratio=0.1`. İki aktif segmentli kuyruklarda kodun asgari worker koşulu engel oluşturur. Üç aktif segmentli kuyruklarda kalan denemelerin tamamı yavaştı. Medyanın da yavaş olması iz ve kodla uyumlu. `min_workers_met`, hız örnekleri ve 5 sn koşulunun tek başına etkisi **belirsiz**. Trace yalnız watchdog durum değişikliklerini ve eylemlerini yazıyor. Kaynak D/`trace/slow1of3-*.jsonl` `transfer_start,watchdog,split.active_segments,transfer_end.slow_marks`. [Watchdog](../../src/BoltFetch.Core/Engine/WorkerWatchdog.cs) · [İz çağrıları](../../src/BoltFetch.Core/Engine/DownloadEngine.cs)

## `max2` — HTTP istekleri ve yeniden denemeler

Her satır ilgili `max2-<konfig>-<tur>.jsonl` izi ve aynı klasörün `runs.csv` turu. `request.phase` probe/reprobe ayrımını verir. Segment istekleri `attempt` ile `range` olayına bağlandı. `range.try>1` tekrar sayıldı. İlk denemeler, kimliği başarılı bir `split.segment` ile eşleşiyorsa yeni bölme Range’i, aksi halde ilk segment Range’i. Parantez içi sayı `response` alan deneme sayısı.

| İz | Trace `request` | Sunucu `requests` | Probe/reprobe | İlk Range | Bölme Range | Tekrar | Başlık öncesi `close` / sunucu `rejected` | 100/200/400/800 ms bekleme adedi | Toplam / örtüşmesiz bekleme (ms) |
|---|---:|---:|---|---|---|---|---|---|---:|
| D/default-1 | 39 | 27 | 1/0 | 8 (2) | 18 (18) | 12 (6) | 12/12 | 6/4/2/0 | 2200 / 704,3 |
| D/default-2 | 39 | 27 | 1/0 | 8 (2) | 18 (18) | 12 (6) | 12/12 | 6/4/2/0 | 2200 / 702,0 |
| D/default-3 | 43 | 27 | 1/0 | 8 (2) | 18 (17) | 16 (7) | 16/16 | 7/5/3/1 | 3700 / 1506,9 |
| D/equal8-1 | 39 | 27 | 1/0 | 8 (2) | 18 (18) | 12 (6) | 12/12 | 6/4/2/0 | 2200 / 702,0 |
| D/equal8-2 | 41 | 27 | 1/0 | 8 (2) | 18 (17) | 14 (7) | 14/14 | 7/5/2/0 | 2500 / 701,5 |
| D/equal8-3 | 39 | 27 | 1/0 | 8 (2) | 18 (18) | 12 (6) | 12/12 | 6/4/2/0 | 2200 / 701,0 |
| C/c2-1 | 6 | 5 | 1/0 | 2 (2) | 2 (1) | 1 (1) | 1/1 | 1/0/0/0 | 100 / 100,0 |
| C/c2-2 | 4 | 4 | 1/0 | 2 (2) | 1 (1) | 0 (0) | 0/0 | 0/0/0/0 | 0 / 0,0 |
| C/c2-3 | 3 | 3 | 1/0 | 2 (2) | 0 (0) | 0 (0) | 0/0 | 0/0/0/0 | 0 / 0,0 |

- **Sayaç farkı — doğrulandı.** D’de her turda 39–43 gönderimin 27’si HTTP yanıtı aldı (HEAD 200 ve 26 Range 206). Fark her turda `close.before_response_headers=true` sayısına ve sunucunun `rejected` sayacına eşit. Sunucu bağlantıyı HTTP işleyicisinden önce kesebiliyor, istemci `request` olayını gönderimden önce yazıyor. C’de de aynı eşitlik geçerli. Kaynak D/C izleri `request.method,phase,attempt`, `response.status`, `close.before_response_headers` ve CSV `requests,s200,s206,rejected`. [İstemci gönderimi](../../src/BoltFetch.Core/Engine/HttpProbe.cs) · [Sunucu sayacı](../../tools/bench/BenchServer/BenchHost.cs)
- **Ret → üstel retry; eşzamanlılık düşüşü yok — doğrulandı.** Başlık öncesi kapanışlar `HttpRequestException/ConnectionReset`. Beklemeler `reason=transient`, `retry_after=false`, `stall=false`. Tablo, `retry_wait.delay_ms` toplamı ile `[t, t+delay_ms]` aralıklarının birleşimini verir. Paralel beklemeler örtüştüğü ve diğer worker’lar ilerleyebildiği için birleşim doğrudan uçtan uca kayıp olarak yorumlanamaz. Aynı worker/segmentin bir sonraki `range.t` anına kadar ölçülen retry aralıklarının birleşimi D’de 705–1533 ms, C’de 0–110 ms; bu süre yeniden zamanlamayı da içerir. En uzun worker zincirinin planlanan beklemesi D’de çoğu turda 700 ms, default-3’te 1500 ms. D’de ilk `first_byte.t`, ilk erken kapanıştan altı turun altısında önce. D/C’de `concurrency` olayı ve `transfer_end.concurrency_reductions` sayısı sıfır. Kaynak D/C izleri `close.error,socket,t`, `retry_wait`, `range.t,worker,segment`, `first_byte.t`, `concurrency`, `transfer_end`.

## `max2 -c 2` — bağlantı sınırına uyumun ölçülen etkisi

Her satır üç başarılı turun medyanı; parantez min–maks. Kaynak D/C/`runs.csv` `e2eMs,transferMs,requests,rejected,maxOpenConn,ok` ve izlerde `transfer_start.connections,segments`. `transferMs` sunucuda ilk ve son gövde baytı arasındaki süre.

| Koşu | Worker / ilk segment | Uçtan uca ms | Gövde ms | HTTP isteği | TCP ret | Sunucu zirve bağlantı |
|---|---|---:|---:|---:|---:|---:|
| D/default | 8 / 8 | 900,4 (860,3–1789,1) | 741 | 27 (27–27) | 12 (12–16) | 2 |
| D/equal8 | 8 / 8 | 854,4 (843,2–933,0) | 717 | 27 (27–27) | 12 (12–14) | 2 |
| C/`-c 2` | 2 / 2 | 287,3 (209,0–401,6) | 72 | 4 (3–5) | 0 (0–1) | 2 |

**Sınırı baştan uygulamanın kazancı — doğrulandı.** `-c 2`, default’a göre 613,1 ms (%68,1), equal8’e göre 567,1 ms (%66,4) ve her ikisine göre 23 HTTP isteği (%85,2) kazandırdı. Medyan HTTP yanıtlarında düşüşün 17’si bölme sonrası ilk Range’den (18 → 1), 6’sı tekrar Range’inden (6 → 0). Limit altında bir turda bölmeyi izleyen tek erken kapanış hâlâ görülüyor. Kontrol, 15c’nin ≤400 ms ve ≤12 istek medyan hedeflerini karşılıyor. **Kazancın yalnız TCP reddini kaldırmaya düşen payı belirsiz.** `-c 2` ilk parça sayısını da düşürdü ve üçer turluk koşular ayrı bloklarda yapıldı. Dinamik düşüşün bu kazancı ne ölçüde yakalayacağı açık. Kaynak D/C/`runs.csv`, yukarıdaki istek dökümü ve C/`trace/max2-c2-1.jsonl` `split,close,retry_wait`. [15c kabulü](../../PLAN.md#15c--http-öncesi-kapanan-bağlantılar-max2)

## Uygulama sırası

- **15b.** Önce eşzamanlı bölme/yazma ile öldür-devam et sırasında journal bütünlüğünü test et. Ardından dinamik bölmede, boş worker ve belirgin tahmini bitiş kazancı varsa eşiği yaklaşık 64 KiB’a kadar indir. Her iki konfigürasyonda ≤1 sn hedefi kaçarsa son hızlı örneği zaman damgasıyla tutan kuyruk algılamasını ve yavaş tarafta yaklaşık 0,5 sn iş bırakan asimetrik bölmeyi ekle. Range yarıştırma için PLAN’daki ayrı kullanıcı kararı geçerli. Gerileme ve diğer senaryolardaki +2 yüzde puan fazla indirme sınırını izle. [15b planı](../../PLAN.md#15b--yavaş-bağlantı-kuyruğu-slow1of3)
- **15c.** Aynı uçta tekrarlanan başlık öncesi kapanışları, yakın zamanda doğrulanmış ilerlemeyle birleştirip geçici eşzamanlılık düşüşüne ve ardından tek yoklamaya bağla. İlk bayttan önce gelen ilk reddi de kapsayan test yaz. Düşürülen worker yuvayı bırakıp sıraya girmeli. Tekil reset, tüm bağlantıların kesilmesi ve 429 `Retry-After` davranışlarını test et. `max2` hedeflerini default/equal8 için ayrı kontrol et ve `drop2m`, `max5reject`, `gofile5` gerilemelerini izle. Hetzner 429’unun aynı kökten gelip gelmediği **belirsiz** ve ayrı ölçüm gerektiriyor. [15c planı](../../PLAN.md#15c--http-öncesi-kapanan-bağlantılar-max2)

## Ek: gerileme aşımlarının yeniden ölçümü (Opus)
İlk eşleştirilmiş koşuda aşan üç karşılaştırma 1 ısınma + 10 turla yeniden koşuldu (`results/recheck15a-*`), ardından düzeneğin gürültüsünü görmek için iki tarafta da **aynı taban exe** ile A/A koşusu yapıldı (`results/aa15a-*`).

| senaryo/konfig | taban medyan | 15a medyan | fark | MW p | A/A farkı (aynı exe) |
|---|---|---|---|---|---|
| drop2m/default | 368,8 | 361,6 | −2% | 0,91 | — |
| drop2m/equal8 | 345,6 | 346,6 | +0% | 0,91 | — |
| big1g/default | 2779,4 | 3452,6 | +24% | 0,14 | **+39%** (2563,6 → 3571,7; p 0,21) |
| big1g/equal8 | 2889,8 | 3972,4 | +37% | 0,014 | −8% (2869,2 → 2649,8; p 0,43) |

- `drop2m`: aşım tur gürültüsüydü; gerileme yok.
- `big1g`: aynı exe ile turlar 1,3–7,4 sn arasında oynuyor (1 GiB disk yazımı); A/A'da %39 fark çıktı. Düzenek bu senaryoda ±%40'ı ayırt edemiyor. `equal8`'deki p=0,014 tek başına kanıt sayılmadı; sıcak okuma döngüsüne yalnız tek bir yerel `bool` kontrolü eklendi.
- **Karar:** 15a kabul edildi; `big1g` "belirsiz" (PLAN öneri 7) olarak kalır ve 15b eşleştirilmiş koşularında izlenir. 15b'de de aynı yönde fark görülürse disk dışı (ör. sunucu tarafı `/dev/null` hedefi ya da profil) ölçümle ayrıştırılır.
