namespace BoltFetch.Tests.TestServer;

/// <summary>Mock sunucunun davranışını seçen ayarlar. Senaryolar birbiriyle birleştirilebilir.</summary>
public sealed class MockServerOptions
{
    /// <summary>İçerik üretim seed'i.</summary>
    public int Seed { get; set; } = 42;

    public string? RequiredAuthorization { get; set; }

    /// <summary>İçeriğin bayt cinsinden boyutu.</summary>
    public long Size { get; set; } = 256 * 1024;

    /// <summary>Accept-Ranges: bytes başlığı gönderilsin mi (Range işlenmesini de açar).</summary>
    public bool AcceptRanges { get; set; } = true;

    /// <summary>true ise Range yok sayılır; Accept-Ranges ilan edilse bile 200 + tam içerik döner.</summary>
    public bool IgnoreRange { get; init; }

    /// <summary>ETag değeri (tırnaklı, ör. "\"v1\""). null ise ETag gönderilmez.</summary>
    public string? ETag { get; set; } = "\"mock-etag-v1\"";

    /// <summary>true ise ETag başına W/ eklenir (zayıf ETag).</summary>
    public bool WeakETag { get; init; }

    /// <summary>Last-Modified değeri. null ise gönderilmez.</summary>
    public DateTimeOffset? LastModified { get; set; } = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Doluysa Date başlığı = LastModified + bu değer olur (Date - Last-Modified farkı ayarlanır).
    /// null ise sunucunun gerçek saati kullanılır. LastModified null ise etkisizdir.
    /// </summary>
    public TimeSpan? DateMinusLastModified { get; init; }

    /// <summary>Doluysa bu sayıda içerik isteğinden sonra toplam boyut <see cref="ChangedSize"/> olur (gzip'te etkisiz).</summary>
    public int? SizeChangesAfterRequests { get; init; }

    /// <summary>Boyut değişimi sonrası toplam boyut.</summary>
    public long ChangedSize { get; init; } = 300 * 1024;

    /// <summary>Doluysa /file bu durum koduyla (301/302/303/307/308) yönlendirir; içerik /signed/{token} altında sunulur.</summary>
    public int? RedirectStatusCode { get; init; }

    /// <summary>İmzalı URL'nin son yol bileşeni (varsayılan: token).</summary>
    public string? RedirectFileName { get; init; }

    /// <summary>Toplam redirect cevabı sayısı (/file dahil). 1 = /file doğrudan imzalı URL'ye yönlendirir.</summary>
    public int RedirectHops { get; init; } = 1;

    /// <summary>true ise zincirin son halkası ikinci dinleyiciye (farklı port) işaret eder. Redirect gerektirir.</summary>
    public bool CrossHost { get; init; }

    /// <summary>Doluysa her token bu kadar içerik isteğinden sonra <see cref="ExpiredStatusCode"/> döner. Redirect gerektirir.</summary>
    public int? TokenValidRequests { get; init; }

    /// <summary>Süresi dolan token için dönen durum kodu (403 veya 410).</summary>
    public int ExpiredStatusCode { get; init; } = 403;

    /// <summary>Doluysa gövde bu hızla (bayt/sn) akıtılır.</summary>
    public int? BytesPerSecond { get; set; }

    /// <summary>
    /// true ise hızlı akıtmada (>= 1 MB/sn) parça boyutu 256 KiB'a kadar çıkar. Varsayılan 16 KiB parçalar Windows zamanlayıcı
    /// çözünürlüğü yüzünden yanıt başına ~1,5 MB/sn'de tavan yapar; yüksek hız gereken testler bunu açar (diğer testler etkilenmez).
    /// </summary>
    public bool LargeChunks { get; init; }

    /// <summary>
    /// Doluysa gövdesi akıtılan N'inci GET yanıtı (1'den başlar) <c>desen[(N-1) % desen.Count]</c> bayt/sn ile akıtılır
    /// (segmentlerin farklı zamanlarda bitmesi için). <see cref="BytesPerSecond"/>'ı ezer.
    /// </summary>
    public IReadOnlyList<int>? BytesPerSecondPattern { get; init; }

    /// <summary>Doluysa gövdenin bu kadar baytından sonra bağlantı abort edilir.</summary>
    public long? DropAfterBytes { get; init; }

    /// <summary>Abort en fazla kaç yanıtta uygulanır. null = her yanıtta.</summary>
    public int? MaxDrops { get; init; }

    /// <summary>true ise varlık gzip'lenmiş olarak Content-Encoding: gzip ile sunulur (Range gzip baytları üzerinde işler).</summary>
    public bool Gzip { get; init; }

    /// <summary>Doluysa Content-Disposition başlığı bu ham değerle gönderilir.</summary>
    public string? ContentDisposition { get; init; }

    /// <summary>Doluysa içerik uç noktası HEAD isteklerine bu durum kodunu (ör. 405/501) gövdesiz döndürür.</summary>
    public int? HeadStatusCode { get; init; }

    /// <summary>Doluysa Range başlangıcı bu kümede olan yanıtlar <see cref="SlowBytesPerSecond"/> hızıyla akıtılır (belirli worker'ı yavaşlatmak için).</summary>
    public IReadOnlySet<long>? SlowRangeStarts { get; init; }

    /// <summary><see cref="SlowRangeStarts"/> için hız (bayt/sn).</summary>
    public int SlowBytesPerSecond { get; init; } = 50 * 1024;

    /// <summary>Doluysa bu Range başlangıcına sahip ilk <see cref="StallCount"/> yanıt başlıkları gönderdikten sonra <see cref="StallFor"/> boyunca hiç bayt göndermez.</summary>
    public long? StallRangeStart { get; init; }

    public TimeSpan StallFor { get; init; } = TimeSpan.FromSeconds(30);

    public int StallCount { get; init; } = 1;

    /// <summary>true ise 200 yanıtlarında Content-Length gönderilmez (chunked; toplam boyut bilinmez).</summary>
    public bool OmitContentLength { get; init; }

    /// <summary>Doluysa Range'li (probe'un bytes=0-0'ı hariç) ilk N /file GET isteğinde bağlantı başlık göndermeden kapatılır.</summary>
    public int? AbortRangeRequestsBeforeHeaders { get; init; }

    /// <summary>İlk N Range isteğinin bağlantısını kapatmadan önce bekleme.</summary>
    public TimeSpan RangeAbortDelay { get; init; }

    /// <summary>Doluysa bu sayıdan fazla eşzamanlı içerik GET'i başlık göndermeden kapatılır.</summary>
    public int? AbortRequestsAboveConcurrency { get; init; }

    /// <summary>Fazla eşzamanlı isteklerin bağlantısını kapatmadan önce bekleme.</summary>
    public TimeSpan ConcurrentAbortDelay { get; init; }

    /// <summary>Doluysa /file'a gelen bu sayıdan sonraki istekler başlık göndermeden asılı kalır (re-probe zaman aşımı testi).</summary>
    public int? HangFileRequestsAfter { get; init; }

    /// <summary>true ise User-Agent başlığı olmayan isteklerde bağlantı yanıtsız kapatılır (Hetzner nginx davranışı).</summary>
    public bool RequireUserAgent { get; init; }

    /// <summary>Doluysa bu sayıdan fazla EŞZAMANLI içerik GET'i 429 alır (IP başına bağlantı sınırı simülasyonu).</summary>
    public int? MaxConcurrentRequests { get; init; }

    /// <summary>Doluysa ilk N içerik GET'inden sonra gelen istekler 429 alır (<see cref="TooManyRequestsCount"/> kadar).</summary>
    public int? TooManyRequestsAfter { get; init; }

    /// <summary><see cref="TooManyRequestsAfter"/> için toplam 429 sayısı; varsayılan sınırsız (kalıcı).</summary>
    public int TooManyRequestsCount { get; init; } = int.MaxValue;

    /// <summary>
    /// Doluysa kabul edilen iki içerik GET'i arasında en az bu süre olmalı; daha sıkısı 429 alır (proof.ovh.net'in "IP başına N sn'de 1 yeni istek"
    /// davranışı). 429 yanıtları kabul edilen isteğin zamanını ilerletmez.
    /// </summary>
    public TimeSpan? MinRequestInterval { get; init; }

    /// <summary>true ise Accept-Ranges başlığı gönderilmez ama Range işlenir (HEAD'den Range desteği anlaşılmaz; probe GET bytes=0-0'a düşer).</summary>
    public bool HideAcceptRangesHeader { get; init; }

    /// <summary>İlk bu kadar probe GET'i (Range: bytes=0-0) 429 alır; Retry-After <see cref="RetryAfter"/> ile verilir.</summary>
    public int ProbeGetRateLimitCount { get; set; }

    /// <summary>true ise <see cref="StallRangeStart"/> yerine gelen ilk <see cref="StallCount"/> Range'li gövde (başlıklar gider, bayt gelmez) durur.</summary>
    public bool StallAnyRange { get; init; }

    /// <summary>İlk bu kadar HEAD isteği 429 alır (probe hız sınırı simülasyonu); Retry-After <see cref="RetryAfter"/> ile verilir.</summary>
    public int HeadRateLimitCount { get; init; }

    /// <summary>429 yanıtına eklenecek Retry-After ham değeri (saniye ya da HTTP-date); null = yok.</summary>
    public string? RetryAfter { get; init; }

    /// <summary>429 başlıklarını göndermeden önce bekler, böylece kabul edilen yanıtlar akmaya başlayabilir.</summary>
    public TimeSpan RateLimitResponseDelay { get; init; }

    /// <summary>İçerik GET başlıklarını bu görev tamamlanana kadar bekletir. Sonda ve 429 yanıtları etkilenmez.</summary>
    public Task? ContentGetHeadersGate { get; init; }

    /// <summary>
    /// Doluysa aynı anda bu sayıdan fazla İÇERİK GET'i SUNULMAZ: fazlası yanıt başlığı bile gönderilmeden (429 yok) istemci vazgeçene
    /// kadar askıda tutulur — sessiz eşzamanlılık sınırı (gerçek dünya: proof.ovh.net). Yalnız fiilen sunulanlar sayılır.
    /// </summary>
    public int? HoldRequestsAboveConcurrency { get; init; }

    /// <summary>true ise If-Range hiçbir zaman eşleşmez: Range'li istek tam 200 yanıt alır (doğrulayıcı probe'dan sonra değişti simülasyonu).</summary>
    public bool IfRangeAlwaysMismatch { get; set; }

    /// <summary>true ise sunucu TLS (çalışma zamanında üretilen self-signed sertifika) + ALPN ile HTTP/1.1 ve HTTP/2 sunar; adresler https olur.</summary>
    public bool Http2 { get; init; }

    /// <summary>Doluysa Kestrel'in bağlantı başına eşzamanlı HTTP/2 stream sınırı (SETTINGS_MAX_CONCURRENT_STREAMS). Yalnız <see cref="Http2"/> ile.</summary>
    public int? MaxConcurrentStreams { get; init; }
}
