# Faz 27b — 429/Retry-After'a uyum ve dayanıklı devam (uygulayici / Sonnet)

Önce oku: `docs/briefs/faz27-olcum.md` (gerçek sunucu ölçümü) ve `docs/briefs/faz27-teshis-sonuc.md` (kod yolu, dosya:satır).

## Durum
`https://proof.ovh.net/files/1Gb.dat`: Range tam (206, güçlü ETag) ama IP başına ~10 sn'de 1 yeni istek; fazlası `429` + `Retry-After: 10`.
Israrlı isteklerde sunucu IP'yi ~10 dk tümden düşürüyor (TCP kabul etmiyor). Kullanıcıda: 8 worker başladı, yalnız biri veri aldı;
Duraklat→Devam'da ilk probe 30 sn bekleyip `ProbeTimeout` ile `Failed` oldu.

## Yapılacaklar
1. **İndirme içinde ortak Retry-After kapısı.** Bir worker 429 (+ varsa `Retry-After`, yoksa mevcut geri çekilme) alınca, aynı indirmedeki
   **yeni istekler** (diğer worker'ların ilk/yeniden denemeleri, URL yenileme re-probe'ları) o ana kadar bekler; akmakta olan gövdeler kesilmez.
   Süre dolunca yeni istekler **tek tek** ve aralarında en az son `Retry-After` kadar (yoksa `RateLimitBaseDelay`) aralıkla açılır; bir istek
   başarıyla gövde akıtmaya başlayınca bir sonrakine geçilir. Böylece bu sunucuda bağlantılar her ~10 sn'de bir eklenerek 8'e çıkabilir ve
   429 fırtınası olmaz. Mevcut `ConcurrencyController` 429 düşüşü / 30 sn geri kazanım mantığıyla çakışmasın; kapı onun üstüne yalnız
   "ne zaman yeni istek atılabilir" kuralı ekler. `RateLimited` hata eşiği (`MaxRateLimitRetries`, solo streak) kapı beklemesi yüzünden
   erken dolmasın. Kapı `DownloadSession` (ya da uygun gördüğün tek sahip) içinde olsun; `TimeProvider` ile test edilebilir olsun.
2. **Dayanıklı ilk probe (özellikle devamda).** `ProbeWithTimeoutAsync` / `HttpProbe`:
   - Probe yanıtı 429 ise `Retry-After`'a uy (üst sınır `MaxRetryAfter`) ve yeniden dene.
   - Bağlanamama / zaman aşımı / geçici ağ hatası / 503: en çok 3 deneme; deneme başına daha kısa süre (bağlantı kurma ~10 sn; toplam probe
     bütçesi deneme başına `ProbeTimeout`), aralarda 2 sn ve 5 sn (jitter serbest) geri çekilme, `Retry-After` daha uzunsa ona uy.
     Bağlantı kurma süresi probe'a özgü olabilir (ör. `ConnectCallback`/bağlı CTS ile); handler genel `ConnectTimeout` 30 sn kalabilir, karar senin, gerekçeni yaz.
   - Kullanıcı iptali/duraklatması beklemeyi hemen keser.
   - Denemeler sürerken arayüz "Başlatılıyor"da sessiz kalmasın: masaüstündeki durum metninde "Sunucuya bağlanılıyor (deneme 2/3)…" ya da
     "Sunucu meşgul, 10 sn sonra yeniden denenecek" benzeri bir bilgi görünsün. `DownloadControl` üzerinden bir olay/özellik ve
     `DownloadItemViewModel`/`Formatting` ile mevcut desene uygun şekilde bağla.
   - Tüm denemeler biterse: hata kodu mevcut (`ProbeTimeout` ya da 429 için `RateLimited`) kalabilir, ama öğe `.part`/`.meta` korunmuş ve
     **Devam** ile sürdürülebilir olmalı (bugün `Retry(id)` bunu yapıyor, bozma). Mesaj anlaşılır olsun; ör. "Sunucuya ulaşılamadı. İndirilen
     bölüm korundu; daha sonra Devam'a basarak sürdürebilirsiniz." `ErrorCatalog`'da `ProbeTimeout` için öneri `ResumeLater` olsun
     (ya da öğe devam edilebilirse öyle gösterilsin).
3. **Range desteği devamda kaybolursa görünür olsun.** Bugün `Auto` modda motor `.part`'ı silip sessizce baştan başlıyor; masaüstü
   `RestartedFromScratch`'ı yalnız önceden bilinen `CanResume=false` ile hesaplıyor. Motorun "baştan başladı" bilgisini (sonuç/uyarı ya da
   `TargetSelectedInfo`'daki resume bayrağı) yöneticiye taşı; öğe `RestartedFromScratch=true` olsun ve kullanıcı "Sunucu kaldığı yerden devamı
   desteklemiyor; baştan indiriliyor" bilgisini görsün (mevcut "İndiriliyor (baştan)" deseni). Ayrıca `ErrorCatalog`'da `ResumeNotSafe`
   önerisi `RestartFromScratch` olsun ve masaüstünde bu öneri için baştan başlatma eylemi zaten varsa ona bağlansın (yoksa mevcut
   RestartFromScratch akışını kullan).
4. **Uyumluluk:** journal biçimi (FormatVersion 1, segmentler, `If-Range`) değişmez. Kullanıcının rc4 `.part` + `.part.idm.meta`'sı rc5'te devam edebilmeli.
5. **Testler** (`tests/BoltFetch.Tests`, MockDownloadServer ile; mevcut desenleri izle):
   - Sunucu ilk istek dışındakilere 10 sn `Retry-After` ile 429 dönerken (kısa süreli `TimeProvider`/küçük değerlerle) indirme biter; kapı
     süresi içinde ek istek gönderilmez (sunucu kaydıyla doğrula); bağlantılar zamanla 1'den fazlaya çıkar.
   - Devam probe'u: ilk iki deneme bağlanamıyor/429, üçüncüsü başarılı → kaldığı yerden devam (Range başlangıcı journal ofseti).
   - Tüm denemeler başarısız → hata, `.part`/`.meta` aynen duruyor, sonra `Retry` ile devam ediyor.
   - Range kaybı → öğe `RestartedFromScratch=true`.
   - Mevcut tüm testler geçmeli (bilinen kararsız: `SegmentReturnTests.Silent_limit…`).

## Kurallar
- Dokunabileceğin alanlar: `src/BoltFetch.Core/**`, `src/BoltFetch.Desktop/ViewModels/**`, `src/BoltFetch.Desktop/Services/Formatting.cs`,
  gerekirse `src/BoltFetch.Desktop/MainWindow.xaml` (yalnız durum metni bağlama), `tests/**`. `Themes/` ve `*.csproj`'a dokunma (başka iş).
- HTTP/2 / bağlantı havuzu davranışını değiştirme (ayrı karar).
- Commit atma. Bitince kısa rapor: değişen dosyalar, tasarım kararları, test sonuç özeti (yalnız özet satırları).
- Kullanıcının çalışan PDM'ine ve `%LOCALAPPDATA%\BoltFetch`'e dokunma. `proof.ovh.net`'e istek atma (IP engeli riski); yerel mock kullan.
