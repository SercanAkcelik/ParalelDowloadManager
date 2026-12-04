# REVIEW — Faz 5 + 429/UA (revize 1)

İnceleme: REVİZE. Kaynak: commit 5819bd7 ve 2a696b1 incelemesi. Her madde için mümkünse test ekle.

## Önemli
1. **DownloadEngine.cs ~469-470 (K1, elektrik kesintisinde sessiz sıfır):** Periyodik snapshot flush'tan SONRA alınıyor; flush sürerken ReportPersisted olan aralık fsync edilmeden journal'a girebilir. Düzeltme: `var snap = Manager.Snapshot(); await Writer.FlushAsync(); await sink.SnapshotAsync(snap, Periodic, ...)`. Aynı sırayı son snapshot (Completed/Cancelled/Failed) için de uygula.
2. **DownloadEngine.cs ~355-373:** Son `FlushAsync` başarısız olursa son snapshot yazılmasın; son periyodik meta korunsun.
3. **DownloadSession.cs ~47-68 / SegmentWorker.cs ~143-151 (RateLimited erken):** `_consecutiveRateLimits` sınır düşürülünce sıfırlanmıyor; tek bağlantı hiç denenmeden RateLimited atılıyor (Hetzner %82 durması). Düzeltme: `TryReduce()` true dönünce sayaç ve backoff üssü sıfırlansın veya yalnız `Limit==1` iken gelen 429'lar sayılsın. Test: 8 bağlantı, sunucu limit 1'e inene kadar 429 → limit 1'de en az MaxRateLimitRetries deneme yapılmış olmalı; kısa süreli 429 patlamasında indirme tamamlanmalı.

## Küçük
4. **ResumeValidator.cs ~19:** Date başlığı yoksa yerel saat kullanılıyor. RFC 9110 §8.8.2.2: Date yoksa Last-Modified güçlü sayılmaz → `ResumeValidatorKind.None`.
5. **SegmentWorker.cs ~156:** 429'da bekleme `max(RetryAfter ?? 0, backoff)` olsun (`Retry-After: 0` sıkı döngü yaratmasın; en az `RateLimitBaseDelay`).
6. **DownloadEngine.cs ~163-168, ~178, ~523-524:** OverwriteExisting yokken farklı URL'nin meta'sı veya Corrupt meta başka bir indirmenin .part'ını silmesin: lock altında URL uyuşmazsa SelectTarget'ı yeniden çalıştır (sonraki aday) ya da hata ver. Corrupt meta adayını "benim" sayma; atla (sonraki aday). Yanıltıcı yorumu düzelt. Kilitli adayı da atla (iki farklı URL aynı ad → `ad (1)`); lock dosyası silinme beklerken gelen `UnauthorizedAccessException` → DownloadInProgress.
7. **ResumeJournal.cs ~128-147:** `IsConsistent`: StrongETag + null/`W/` ETag ve LastModified + null değer → Corrupt. `IfRangeValue` `W/` ile başlayan değeri asla döndürmesin.

## Ek (yapılacak)
8. **UrlRefresher.cs ~90-97:** Baseline'da güçlü ETag varken re-probe ETag'siz/zayıf dönerse değişti say (RemoteFileChanged).
9. **SegmentWorker.cs ~48-51:** Düşük sınırda TryAcquire başarısız olan worker'lar kalıcı çıkıyor; sınır sonra artsa da kullanacak worker kalmıyor. Worker'lar iş kaldığı sürece (Pending/çalınabilir segment varken) gate'te beklesin ya da motor sınır artınca yeni worker başlatsın.
10. **DownloadEngine.cs ~215-219:** Auto modda sunucu Range desteğini kaybetmişse meta+.part silinip baştan başlansın (uyarı ile); Required'da hata kalsın.
11. **Sessiz eşzamanlılık sınırı (gerçek OVH bulgusu):** proof.ovh.net 100 MiB, 8 bağlantı, H2: 3 segment tamamlandı, diğer isteklere sunucu hiç bayt/yanıt göndermedi (429 yok), watchdog stall → 5 retry → indirme düştü; ardından IP kısıtlandı. Düzeltme: başka worker'lar aynı dönemde ilerleme kaydederken bir worker'ın denemesi **ilk bayttan önce** stall olursa bunu 429 gibi eşzamanlılık sinyali say: ConcurrencyGate sınırını düşür (aynı cooldown kuralıyla), bu tür stall'lar segmentin ilerlemesiz hata sayacını tüketmesin (madde 3'teki kurallarla aynı mantık). Tüm worker'lar stall oluyorsa (kimse ilerlemiyorsa) mevcut davranış kalsın. Test: mock'a "ilk N eşzamanlı istekten fazlasına yanıt başlığı gönderme (askıda tut)" seçeneği ekle (H1 ve H2'de), 8 bağlantıyla indirme tamamlanmalı, hash doğru, sınır düşmüş olmalı.
