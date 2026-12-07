using BoltFetch.Models;
using BoltFetch.Telemetry;

namespace BoltFetch.Engine;

public enum SegmentState
{
    Pending,
    Active,
    Completed,
    Failed,
}

/// <summary>
/// Yarı-açık [Start, End) indirme parçası. Alanlar yalnız <see cref="SegmentManager"/> kilidi altında değişir;
/// dışarıdan okuma anlıktır (64-bit okuma atomik) — tutarlı görüntü için <see cref="SegmentManager.GetSegments"/> kullanın.
/// </summary>
public sealed class Segment
{
    internal Segment(int id, long start, long end, long persisted, SegmentState state)
    {
        Id = id;
        Start = start;
        End = end;
        ReceivedOffset = persisted;
        PersistedOffset = persisted;
        State = state;
    }

    public int Id { get; }

    public long Start { get; }

    public long End { get; internal set; }

    /// <summary>Ağdan alınıp belleğe konmuş son bayt + 1 (K1). Bölme yalnız buradan hesaplanır.</summary>
    public long ReceivedOffset { get; internal set; }

    /// <summary>Diske yazılmış son bayt + 1 (K1). Journal yalnız bunu kaydeder.</summary>
    public long PersistedOffset { get; internal set; }

    public SegmentState State { get; internal set; }

    /// <summary>Yavaşlık kuralı tarafından işaretlendi: <see cref="SegmentManager.TryAcquire"/> bunu önce çalar.</summary>
    public bool IsSlow { get; internal set; }

    // Kuyruk bölmesi için hız tabanı: ilk bayt gelişi (zaman damgası + o andaki ofset). Bağlantı kurma süresi hıza girmesin diye
    // etkinleşmeden değil ilk bayttan ölçülür. Yeni deneme başında (RewindToPersisted/Reset) sıfırlanır. Yalnız manager kilidi altında.
    // Kapasite sinyaliyle havuza geri verilen parçanın ilerlemesiz hata sayaçları (17b): yeni sahibi sıfırdan başlamasın.
    // Yalnız parçanın o anki sahibi okur/yazar; el değiştirme manager kilidi (ReturnToPending/TryAcquire) üzerinden olur.
    internal int CarriedFailures;
    internal int CarriedReProbes;

    internal bool HasBase;
    internal long BaseTimestamp;
    internal long BaseOffset;

    // Devralma doğrulaması (17c rev1): tabandan sonraki ilerleme örneği sayısı ve son ilerlemenin zamanı (duraklamaya karşı).
    internal int ProgressSamples;
    internal long LastProgressTimestamp;
}

/// <summary>Tutarlı (kilit altında alınmış) segment görüntüsü.</summary>
public readonly record struct SegmentInfo(
    int Id, long Start, long End, long ReceivedOffset, long PersistedOffset, SegmentState State, bool IsSlow);

/// <summary>Bölme karar noktasının teşhis görüntüsü (yalnız trace açıkken üretilir; davranışı etkilemez).</summary>
/// <param name="Outcome">"split" ya da "none".</param>
/// <param name="Reason">none ise: not_splittable, no_active_segment, below_threshold.</param>
/// <param name="VictimId">Kurban segment (none ise en çok kalanı olan aktif segment; yoksa -1).</param>
/// <param name="VictimRemaining">Karar anında kurbanın kalan baytı (bölmeden önce).</param>
/// <param name="Threshold">Bölme eşiği (max(MinSplit, k x maliyet)).</param>
/// <param name="CostBytes">Tahmini bağlantı maliyeti (bayt).</param>
/// <param name="VictimSlow">Kurban yavaş işaretli mi.</param>
/// <param name="NewSegmentId">Yeni segment kimliği (split); aksi -1.</param>
/// <param name="NewStart">Yeni segmentin başı (split); aksi -1.</param>
/// <param name="NewEnd">Yeni segmentin sonu, dışlayıcı (split); aksi -1.</param>
/// <param name="ActiveSegments">Karar anında aktif segment sayısı.</param>
/// <param name="Decision">Manager kilidi altında artan karar sıra numarası (olaylar ters yazılsa bile sıra kurtarılır).</param>
/// <param name="VictimBps">Yalnız Reason="tail": kurbanın ölçülen hızı (bayt/sn); aksi 0.</param>
/// <param name="RefBps">Referans hızlı hız F (bayt/sn); kuyruk kuralı çalıştıysa (tail ve none) dolu, aksi 0.</param>
/// <param name="EtaMs">Yalnız Reason="tail": kurbanın tahmini bitişi (ms); aksi 0.</param>
internal readonly record struct SplitTraceInfo(
    string Outcome, string? Reason, int VictimId, long VictimRemaining, long Threshold, long CostBytes, bool VictimSlow,
    int NewSegmentId, long NewStart, long NewEnd, int ActiveSegments, long Decision,
    double VictimBps = 0, double RefBps = 0, double EtaMs = 0);

/// <summary>
/// Dinamik bölmede kuyruk kuralı girdisi (istekçi worker'dan). <paramref name="Enabled"/> false (hız sınırı etkin vb.) ya da
/// referans hız yoksa kural çalışmaz; kural ayrıca <see cref="SegmentManager.ConfigureTail"/> ile açılmış olmalıdır.
/// </summary>
/// <param name="ReferenceBytesPerSecond">İstekçi worker'ın son bitirdiği segmentteki ölçülen hızı (taze değilse 0).</param>
internal readonly record struct TailSplitContext(double ReferenceBytesPerSecond, bool Enabled);

/// <summary>Segment durum özeti (progress için).</summary>
public readonly record struct SegmentSummary(int Total, int Pending, int Active, int Completed, int Failed);

/// <summary>
/// K1/K2/K3: segmentleri tek kilit altında yönetir. Bölme, durum geçişi ve ofset ilerletme aynı kilittedir.
/// Segmentler her zaman Start'a göre sıralı, çakışmasız ve [0, Total) kümesini boşluksuz kaplar.
/// </summary>
public sealed class SegmentManager
{
    public const long DefaultMinSplitBytes = 1024 * 1024;

    /// <summary>Kurban hızı bundan kısa süredir ölçülüyorsa "bilinmiyor" sayılır (kuyruk kuralı uygulanmaz).</summary>
    internal static readonly TimeSpan TailMinMeasureTime = TimeSpan.FromMilliseconds(150);

    /// <summary>Biten segmentin hızı (F) için ölçüm süresi tabanı (elapsed en az bu kadar sayılır) ve asgari bayt (ilk okuma hariç): loopback'te hızlı segmentler <30 ms'de biter, yine de referans olabilmeli.</summary>
    internal static readonly TimeSpan TailRefMinMeasureTime = TimeSpan.FromMilliseconds(1);

    internal const long TailRefMinBytes = 256 * 1024;

    private static readonly TimeSpan TailMinEta = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Devralma (takeover) bölmesi: kurban hızı bu süredir ölçülüyorsa bilinir sayılır. Ratio çok düşük (<see cref="TakeoverSlowRatio"/>)
    /// olduğundan kısa pencere yanlış pozitif üretmez; ilk bölmeye kadar bekleme 150 ms yerine 50 ms olur.
    /// </summary>
    internal static readonly TimeSpan TakeoverMeasureTime = TimeSpan.FromMilliseconds(50);

    /// <summary>Devralma: kurban hızı / referans hız bu orana eşit ya da altındaysa (ETA'sı en az ~4x) bölme kurbanın ofsetine yakın yapılır.</summary>
    internal const double TakeoverSlowRatio = 0.25;

    /// <summary>Devralma payı (kurban ofsetinden sonra kurbanda kalan bayt): kurban hızı x 30 ms, [4, 128] KiB arası (uçuştaki bayt / okuma tamponu mertebesi).</summary>
    internal const long TakeoverMinPadBytes = 4 * 1024;

    /// <summary>Devralma kanıtı için kurbandan alınmış asgari bayt (tabandan itibaren).</summary>
    internal const long TakeoverMinEvidenceBytes = 4 * 1024;

    internal const long TakeoverMaxPadBytes = 128 * 1024;

    private const double TakeoverPadSeconds = 0.03;

    private readonly Lock _gate = new();
    private readonly List<Segment> _segments;
    private readonly bool _splittable;
    private readonly long _minSplitBytes;
    private readonly TimeProvider _time;
    private long _tailMinSplitBytes;
    private double _tailSlowRatio = 0.5;
    private TimeSpan _connectOverhead;
    private double _costFactor = 2;
    private long _connectionCostBytes;
    private int _nextId;
    private long _stealCount;
    private long _decisionSeq;

    private SegmentManager(List<Segment> segments, bool splittable, long minSplitBytes, TimeProvider? time)
    {
        _time = time ?? TimeProvider.System;
        _segments = segments;
        _splittable = splittable;
        _minSplitBytes = Math.Max(1, minSplitBytes);
        _nextId = segments.Count;
    }

    /// <summary>Toplam boyutu <paramref name="connections"/> eşit parçaya böler (her biri >= minSplit; küçük dosyada daha az).</summary>
    public static SegmentManager CreateInitial(long totalBytes, int connections, long minSplitBytes = DefaultMinSplitBytes, TimeProvider? time = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(totalBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(connections, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(minSplitBytes, 2);
        var min = minSplitBytes;
        var list = new List<Segment>();
        if (totalBytes > 0)
        {
            var count = (int)Math.Clamp(totalBytes / min, 1, connections);
            var size = totalBytes / count;
            var extra = totalBytes % count;
            long pos = 0;
            for (var i = 0; i < count; i++)
            {
                var len = size + (i < extra ? 1 : 0);
                list.Add(new Segment(i, pos, pos + len, pos, SegmentState.Pending));
                pos += len;
            }
        }

        return new SegmentManager(list, splittable: true, min, time);
    }

    /// <summary>Bölünmeyen tek segment: Range desteklenmiyor ya da toplam boyut bilinmiyor (sıralı mod).</summary>
    public static SegmentManager CreateSingle(long? totalBytes, TimeProvider? time = null)
    {
        var list = new List<Segment>();
        if (totalBytes is not 0)
        {
            list.Add(new Segment(0, 0, totalBytes ?? long.MaxValue, 0, SegmentState.Pending));
        }

        return new SegmentManager(list, splittable: false, DefaultMinSplitBytes, time);
    }

    /// <summary>Journal anlık görüntüsünden devam: ReceivedOffset = PersistedOffset başlar; tamamlananlar Completed olur.</summary>
    public static SegmentManager FromSnapshot(IReadOnlyList<SegmentRecord> records, long minSplitBytes = DefaultMinSplitBytes, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentOutOfRangeException.ThrowIfLessThan(minSplitBytes, 2);
        var list = new List<Segment>(records.Count);
        long expectedStart = 0;
        for (var i = 0; i < records.Count; i++)
        {
            var r = records[i];
            if (r.Start != expectedStart || r.End <= r.Start || r.PersistedOffset < r.Start || r.PersistedOffset > r.End)
            {
                throw new ArgumentException($"Geçersiz segment kaydı #{i}: [{r.Start}, {r.End}) persisted={r.PersistedOffset}.", nameof(records));
            }

            list.Add(new Segment(
                i, r.Start, r.End, r.PersistedOffset,
                r.PersistedOffset == r.End ? SegmentState.Completed : SegmentState.Pending));
            expectedStart = r.End;
        }

        return new SegmentManager(list, splittable: true, minSplitBytes, time);
    }

    /// <summary>Çalma bölme eşiğindeki bağlantı maliyeti çarpanı k (varsayılan 2).</summary>
    public double ConnectionCostFactor
    {
        get { lock (_gate) { return _costFactor; } }
        set { lock (_gate) { _costFactor = Math.Max(0, value); } }
    }

    /// <summary>Tahmini yeni bağlantı maliyeti, bayt cinsinden (RTT x medyan worker hızı). Dışarıdan güncellenir.</summary>
    public void UpdateConnectionCost(TimeSpan connectionOverhead, double medianBytesPerSecond)
    {
        var cost = connectionOverhead.TotalSeconds * Math.Max(0, medianBytesPerSecond);
        lock (_gate)
        {
            _connectionCostBytes = double.IsFinite(cost) ? (long)Math.Min(cost, long.MaxValue / 4) : 0;
            _connectOverhead = connectionOverhead < TimeSpan.Zero ? TimeSpan.Zero : connectionOverhead;
        }
    }

    /// <summary>
    /// Dinamik bölmede kuyruk eşiğini açar/ayarlar (varsayılan kapalı). <paramref name="tailMinSplitBytes"/> 0 = kapalı.
    /// <see cref="CreateInitial"/>/<see cref="FromSnapshot"/> parça sayısını etkilemez; yalnız <see cref="TryAcquire(out Segment?, out bool, out SplitTraceInfo?, bool, TailSplitContext)"/>.
    /// </summary>
    internal void ConfigureTail(long tailMinSplitBytes, double tailSlowRatio)
    {
        lock (_gate)
        {
            _tailMinSplitBytes = Math.Max(0, tailMinSplitBytes);
            _tailSlowRatio = tailSlowRatio;
        }
    }

    /// <summary>Bölme için gereken en az kalan bayt: max(MinSplit, k x maliyet).</summary>
    public long SplitThreshold
    {
        get { lock (_gate) { return ThresholdLocked(); } }
    }

    public long StealCount => Interlocked.Read(ref _stealCount);

    public bool IsSplittable => _splittable;

    /// <summary>Kısa yeniden bakış penceresi: aktif segmentin hız tabanından bu yana geçen süre bunu aşarsa karar yalnız yavaş değişir (izleyici turu yeter).</summary>
    internal static readonly TimeSpan TailRecheckWindow = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Boşta worker kısa aralıkla yeniden bakmalı mı: kural açık, referans hız var ve karar zamanla değişebilecek (hız penceresi henüz
    /// dolmamış ya da ilk baytı beklenen), yeterince büyük bir aktif segment var. Aksi halde olay + izleyici turu yeter.
    /// </summary>
    internal bool TailRecheckUseful(double workerReference)
    {
        lock (_gate)
        {
            if (!_splittable || _tailMinSplitBytes <= 0)
            {
                return false;
            }

            var now = _time.GetTimestamp();
            var reference = workerReference;
            foreach (var s in _segments)
            {
                if (s.State == SegmentState.Active)
                {
                    reference = Math.Max(reference, SegmentSpeedLocked(s, now));
                }
            }

            if (!(reference > 0))
            {
                return false;
            }

            foreach (var s in _segments)
            {
                if (s.State == SegmentState.Active && s.End - s.ReceivedOffset >= _tailMinSplitBytes
                    && (!s.HasBase || _time.GetElapsedTime(s.BaseTimestamp, now) < TailRecheckWindow))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Kuyruk/devralma kuralı açık mı (yapılandırılmış ve bölünebilir). Boştaki worker'lar açıkken hızı zamanla yeniden değerlendirir.</summary>
    internal bool TailRuleActive
    {
        get { lock (_gate) { return _splittable && _tailMinSplitBytes > 0; } }
    }

    private long ThresholdLocked() =>
        Math.Max(_minSplitBytes, (long)Math.Min(_costFactor * _connectionCostBytes, long.MaxValue / 4));

    /// <summary>
    /// Worker'a iş verir: önce Pending segment (Active olur); yoksa en çok kalan alana sahip Active segmenti böler.
    /// Yavaş işaretli segmentler (eşiği geçiyorsa) önceliklidir.
    /// </summary>
    public bool TryAcquire(out Segment? segment, out bool stolen) => TryAcquire(out segment, out stolen, out _, wantInfo: false);

    /// <summary>
    /// Kuyruk kuralı: mevcut (1 MiB) geçiş kurban bulamazsa, boştaki worker için "ötekilerden belirgin yavaş" bir segmenti
    /// <c>_tailMinSplitBytes</c> kadar küçük kalana dek bölmeyi dener. Kilit altında çağrılır; referans hız yoksa false.
    /// </summary>
    private bool TryPickTailVictimLocked(
        double workerReference, out int index, out double victimBps, out double referenceBps, out double etaMs,
        out bool takeover, out long splitPoint)
    {
        index = -1;
        takeover = false;
        splitPoint = 0;
        victimBps = referenceBps = etaMs = 0;
        var now = _time.GetTimestamp();
        var reference = workerReference;
        foreach (var s in _segments)
        {
            if (s.State == SegmentState.Active)
            {
                reference = Math.Max(reference, SegmentSpeedLocked(s, now));
            }
        }

        referenceBps = reference; // none kararlarında da teşhis için raporlanır
        if (!(reference > 0))
        {
            return false;
        }

        var threshold = Math.Max(_tailMinSplitBytes, (long)Math.Min(_costFactor * _connectionCostBytes, long.MaxValue / 4));
        var overhead = _connectOverhead.TotalSeconds;
        var bestEta = 0.0;
        for (var i = 0; i < _segments.Count; i++)
        {
            var s = _segments[i];
            if (s.State != SegmentState.Active)
            {
                continue;
            }

            var remaining = s.End - s.ReceivedOffset;
            var mid = s.ReceivedOffset + remaining / 2;
            if (remaining < threshold || mid <= s.Start || mid >= s.End)
            {
                continue;
            }

            // Devralma: kısa pencereyle ölçülen hız referansın <= 0.25'i ise kalanın neredeyse tamamı yeni worker'a verilir.
            var vFast = SegmentSpeedLocked(s, now, minMeasure: TakeoverMeasureTime);
            var takeLimit = Math.Min(TakeoverSlowRatio, _tailSlowRatio) * reference;
            if (vFast > 0 && vFast <= takeLimit && TakeoverEvidenceLocked(s, takeLimit))
            {
                var pad = Math.Clamp((long)(vFast * TakeoverPadSeconds), TakeoverMinPadBytes, TakeoverMaxPadBytes);
                var point = s.ReceivedOffset + pad;
                if (point > s.Start && point <= mid)
                {
                    var takeEta = remaining / vFast;
                    var takeCost = overhead + (s.End - point) / reference;
                    if (takeEta >= 2 * takeCost && takeEta >= TailMinEta.TotalSeconds)
                    {
                        if (index < 0 || takeEta > bestEta)
                        {
                            index = i;
                            bestEta = takeEta;
                            victimBps = vFast;
                            referenceBps = reference;
                            etaMs = takeEta * 1000;
                            takeover = true;
                            splitPoint = point;
                        }

                        continue;
                    }
                }
            }

            var v = SegmentSpeedLocked(s, now);
            if (!(v > 0) || v > _tailSlowRatio * reference)
            {
                continue; // hız bilinmiyor ya da yeterince yavaş değil
            }

            var eta = remaining / v;
            var cost = overhead + remaining / 2.0 / reference;
            if (eta < 2 * cost || eta < TailMinEta.TotalSeconds)
            {
                continue;
            }

            if (index < 0 || eta > bestEta)
            {
                index = i;
                bestEta = eta;
                victimBps = v;
                referenceBps = reference;
                etaMs = eta * 1000;
                takeover = false;
                splitPoint = 0;
            }
        }

        return index >= 0;
    }

    /// <summary>
    /// Devralma kanıtı: en az 2 ilerleme örneği, en az <see cref="TakeoverMinEvidenceBytes"/> bayt ve duraklamadan arınmış hız
    /// (tabandan SON ilerlemeye kadar) da sınırın altında olmalı; iki okuma arası geçici duraklama tek başına karar vermez.
    /// </summary>
    private bool TakeoverEvidenceLocked(Segment s, double limitBps)
    {
        var delta = s.ReceivedOffset - s.BaseOffset;
        if (s.ProgressSamples < 1 || delta < TakeoverMinEvidenceBytes || s.LastProgressTimestamp <= s.BaseTimestamp)
        {
            return false;
        }

        var activeSeconds = _time.GetElapsedTime(s.BaseTimestamp, s.LastProgressTimestamp).TotalSeconds;
        return activeSeconds > 0 && delta / activeSeconds <= limitBps;
    }

    /// <summary>
    /// Segmentin şu ana dek ölçülen hızı (kuyruk kuralı referansı F için; kurban hızı v ile AYNI tanım: ilk okuma hariç, ilk bayttan itibaren,
    /// ama F için süre asgarisi yok: elapsed en az 1 ms'ye tabanlanır, yalnız >= 256 KiB bayt şartı). Bilinmiyorsa 0.
    /// </summary>
    internal double MeasureSegmentSpeed(Segment segment)
    {
        lock (_gate) { return SegmentSpeedLocked(segment, _time.GetTimestamp(), TailRefMinMeasureTime, TailRefMinBytes); }
    }

    /// <summary>Segmentin ilk bayttan beri ölçülen hızı (bayt/sn); ölçüm süresi çok kısaysa ya da bayt yoksa 0 (= bilinmiyor).</summary>
    private double SegmentSpeedLocked(Segment s, long now, TimeSpan? minElapsed = null, long minBytes = 1, TimeSpan? minMeasure = null)
    {
        if (!s.HasBase)
        {
            return 0;
        }

        var elapsed = _time.GetElapsedTime(s.BaseTimestamp, now);
        var delta = s.ReceivedOffset - s.BaseOffset;
        if (minElapsed is { } floor)
        {
            // F: süre asgarisi yok, yalnız taban (sıfıra bölme / aşırı şişme olmasın).
            if (elapsed < floor)
            {
                elapsed = floor;
            }
        }
        else if (elapsed < (minMeasure ?? TailMinMeasureTime))
        {
            return 0;
        }

        return delta < minBytes || delta <= 0 ? 0 : delta / elapsed.TotalSeconds;
    }

    /// <summary>
    /// <see cref="TryAcquire(out Segment?, out bool)"/> + teşhis: Pending'den alındıysa <paramref name="info"/> null; bölme karar
    /// noktası çalıştıysa (Pending yok) sonucu (bölündü / neden bölünmedi) döner. <paramref name="wantInfo"/> false ise hiç üretilmez.
    /// </summary>
    internal bool TryAcquire(out Segment? segment, out bool stolen, out SplitTraceInfo? info, bool wantInfo, TailSplitContext tail = default)
    {
        info = null;
        lock (_gate)
        {
            foreach (var s in _segments)
            {
                if (s.State == SegmentState.Pending)
                {
                    s.State = SegmentState.Active;
                    segment = s;
                    stolen = false;
                    return true;
                }
            }

            segment = null;
            stolen = false;
            if (!_splittable)
            {
                if (wantInfo)
                {
                    info = new SplitTraceInfo("none", "not_splittable", -1, 0, 0, 0, false, -1, -1, -1, 0, ++_decisionSeq);
                }

                return false;
            }

            var threshold = ThresholdLocked();
            var victimIndex = -1;
            long best = 0;
            var bestSlow = false;
            var activeCount = 0;
            long maxRemaining = -1;
            var maxId = -1;
            var maxSlow = false;
            for (var i = 0; i < _segments.Count; i++)
            {
                var s = _segments[i];
                if (s.State != SegmentState.Active)
                {
                    continue;
                }

                var remaining = s.End - s.ReceivedOffset;
                if (wantInfo)
                {
                    activeCount++;
                    if (remaining > maxRemaining)
                    {
                        maxRemaining = remaining;
                        maxId = s.Id;
                        maxSlow = s.IsSlow;
                    }
                }

                var candidateMid = s.ReceivedOffset + remaining / 2;
                if (remaining < threshold || candidateMid <= s.Start || candidateMid >= s.End)
                {
                    continue; // bölme boş segment üretirdi
                }

                if (victimIndex < 0 || (s.IsSlow && !bestSlow) || (s.IsSlow == bestSlow && remaining > best))
                {
                    victimIndex = i;
                    best = remaining;
                    bestSlow = s.IsSlow;
                }
            }

            var isTail = false;
            var isTakeover = false;
            long takeoverPoint = 0;
            double tailVictimBps = 0, tailRefBps = 0, tailEtaMs = 0;
            if (victimIndex < 0 && tail.Enabled && _tailMinSplitBytes > 0
                && TryPickTailVictimLocked(
                    tail.ReferenceBytesPerSecond, out var tailIndex, out tailVictimBps, out tailRefBps, out tailEtaMs,
                    out isTakeover, out takeoverPoint))
            {
                isTail = true;
                victimIndex = tailIndex;
                best = _segments[tailIndex].End - _segments[tailIndex].ReceivedOffset;
                threshold = Math.Max(_tailMinSplitBytes, (long)Math.Min(_costFactor * _connectionCostBytes, long.MaxValue / 4));
            }

            if (victimIndex < 0)
            {
                if (wantInfo)
                {
                    info = new SplitTraceInfo(
                        "none", activeCount == 0 ? "no_active_segment" : "below_threshold", maxId, Math.Max(0, maxRemaining), threshold,
                        _connectionCostBytes, maxSlow, -1, -1, -1, activeCount, ++_decisionSeq, RefBps: tailRefBps);
                }

                return false;
            }

            var victim = _segments[victimIndex];
            var mid = isTakeover ? takeoverPoint : victim.ReceivedOffset + best / 2;
            var victimSlow = victim.IsSlow;
            var created = new Segment(_nextId++, mid, victim.End, mid, SegmentState.Active);
            if (wantInfo)
            {
                info = new SplitTraceInfo(
                    "split", isTakeover ? "takeover" : isTail ? "tail" : null, victim.Id, best, threshold, _connectionCostBytes, victimSlow, created.Id, mid, victim.End,
                    activeCount, ++_decisionSeq, tailVictimBps, tailRefBps, tailEtaMs);
            }

            victim.End = mid;
            _segments.Insert(victimIndex + 1, created);
            _stealCount++;
            segment = created;
            stolen = true;
            return true;
        }
    }

    /// <summary><see cref="TryAcquire"/> sarmalayıcısı: Pending varsa onu, yoksa çalınan segmenti verir.</summary>
    public bool TrySteal(out Segment? segment) => TryAcquire(out segment, out _);

    /// <summary>Güncel End (K2: worker her okuma döngüsünde okur).</summary>
    public long GetEnd(Segment segment)
    {
        lock (_gate) { return segment.End; }
    }

    /// <summary>Kalınan yer: (ReceivedOffset, End) birlikte.</summary>
    public (long Received, long End) GetRemaining(Segment segment)
    {
        lock (_gate) { return (segment.ReceivedOffset, segment.End); }
    }

    /// <summary>
    /// ReceivedOffset'i ilerletir; End'i aşan kısım kırpılır (K2). Kabul edilen yeni ofseti döndürür;
    /// <paramref name="end"/> aynı kilitte okunan güncel End'dir.
    /// </summary>
    public long ReportReceived(Segment segment, long newReceivedOffset, out long end)
    {
        lock (_gate)
        {
            if (newReceivedOffset < segment.ReceivedOffset)
            {
                throw new ArgumentOutOfRangeException(nameof(newReceivedOffset), "ReceivedOffset geri gidemez.");
            }

            end = segment.End;
            var accepted = Math.Min(newReceivedOffset, end);
            if (_tailMinSplitBytes > 0 && _splittable && !segment.HasBase && accepted > segment.ReceivedOffset)
            {
                segment.HasBase = true; // kuyruk bölmesi hız tabanı: ilk bayt (yalnız kural açık ve bölünebilirse, bir kez zaman okunur)
                segment.BaseTimestamp = _time.GetTimestamp();
                segment.BaseOffset = accepted;
                segment.LastProgressTimestamp = segment.BaseTimestamp;
            }
            else if (_tailMinSplitBytes > 0 && _splittable && segment.HasBase && accepted > segment.ReceivedOffset)
            {
                segment.ProgressSamples++;
                segment.LastProgressTimestamp = _time.GetTimestamp();
            }

            segment.ReceivedOffset = accepted;
            return accepted;
        }
    }

    public long ReportReceived(Segment segment, long newReceivedOffset) => ReportReceived(segment, newReceivedOffset, out _);

    /// <summary>PersistedOffset'i ilerletir (diske yazıldıktan SONRA çağrılır). ReceivedOffset'i aşamaz.</summary>
    public void ReportPersisted(Segment segment, long newPersistedOffset)
    {
        lock (_gate)
        {
            if (newPersistedOffset < segment.PersistedOffset || newPersistedOffset > segment.ReceivedOffset)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(newPersistedOffset),
                    $"PersistedOffset {newPersistedOffset} geçersiz (persisted={segment.PersistedOffset}, received={segment.ReceivedOffset}).");
            }

            segment.PersistedOffset = newPersistedOffset;
        }
    }

    /// <summary>Segment sonuna kadar alınıp diske yazılmışsa Completed yapar.</summary>
    public void Complete(Segment segment)
    {
        lock (_gate)
        {
            if (segment.PersistedOffset != segment.End)
            {
                throw new InvalidOperationException(
                    $"Segment {segment.Id} tamamlanamaz: persisted={segment.PersistedOffset}, end={segment.End}.");
            }

            segment.State = SegmentState.Completed;
        }
    }

    /// <summary>Toplam boyutu bilinmeyen tek segment akış sonunda: End = alınan bayt sayısı, Completed.</summary>
    public long CompleteUnknownLength(Segment segment)
    {
        lock (_gate)
        {
            if (segment.PersistedOffset != segment.ReceivedOffset)
            {
                throw new InvalidOperationException("Tamponda yazılmamış veri var.");
            }

            segment.End = segment.ReceivedOffset;
            segment.State = SegmentState.Completed;
            return segment.End;
        }
    }

    /// <summary>Yalnız sıralı (bölünmeyen) modda: başarısız denemeden sonra segmenti başa sarar.</summary>
    public void Reset(Segment segment)
    {
        lock (_gate)
        {
            if (_splittable)
            {
                throw new InvalidOperationException("Reset yalnız bölünmeyen modda kullanılabilir.");
            }

            segment.ReceivedOffset = segment.Start;
            segment.PersistedOffset = segment.Start;
            segment.HasBase = false; segment.ProgressSamples = 0;
        }
    }

    /// <summary>Yeni denemenin başında: alınıp yazılmamış (kaybolan) baytlar varsa ReceivedOffset'i PersistedOffset'e geri sarar.</summary>
    public void RewindToPersisted(Segment segment)
    {
        lock (_gate)
        {
            segment.ReceivedOffset = segment.PersistedOffset;
            segment.HasBase = false; segment.ProgressSamples = 0; // yeni bağlantı: hız ölçümü baştan
        }
    }

    public void Fail(Segment segment)
    {
        lock (_gate) { segment.State = SegmentState.Failed; }
    }

    /// <summary>Worker yanıtı kapattı ve tamponunu yazdı. Kalan aralığı aynı ofsetlerle yeniden alınabilir yap.</summary>
    public void ReturnToPending(Segment segment)
    {
        lock (_gate)
        {
            segment.State = segment.PersistedOffset == segment.End ? SegmentState.Completed : SegmentState.Pending;
            segment.IsSlow = false;
        }
    }

    /// <summary>Segmenti yavaş olarak işaretler (yalnız Active ve henüz işaretsizse).</summary>
    public bool MarkSlow(Segment segment)
    {
        lock (_gate)
        {
            if (segment.State != SegmentState.Active || segment.IsSlow)
            {
                return false;
            }

            segment.IsSlow = true;
            return true;
        }
    }

    public bool AllCompleted
    {
        get
        {
            lock (_gate)
            {
                foreach (var s in _segments)
                {
                    if (s.State != SegmentState.Completed)
                    {
                        return false;
                    }
                }

                return true;
            }
        }
    }

    /// <summary>Hâlâ Pending ya da Active (sahibi çalışan) segment var mı. Yoksa yeni iş çıkmaz; boşta bekleyen worker'lar çıkabilir.</summary>
    public bool HasOutstandingWork
    {
        get
        {
            lock (_gate)
            {
                foreach (var s in _segments)
                {
                    if (s.State is SegmentState.Pending or SegmentState.Active)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }

    /// <summary>Tüm segmentlerin tutarlı kopyası (Start sırasıyla).</summary>
    public IReadOnlyList<SegmentInfo> GetSegments()
    {
        lock (_gate)
        {
            var result = new SegmentInfo[_segments.Count];
            for (var i = 0; i < result.Length; i++)
            {
                var s = _segments[i];
                result[i] = new SegmentInfo(s.Id, s.Start, s.End, s.ReceivedOffset, s.PersistedOffset, s.State, s.IsSlow);
            }

            return result;
        }
    }

    /// <summary>Haritadaki en çok giriş sayısı; fazla segment varsa bitişik olanlar birleştirilir.</summary>
    public const int MaxMapEntries = 128;

    /// <summary>
    /// Arayüz için segment haritası (tek kilit altında): Start sırasıyla, [0, Total) aralığını boşluksuz kaplar.
    /// <see cref="MaxMapEntries"/>'ten çok segment varsa bitişik segmentler birleştirilir (Done toplanır; durum: herhangi biri
    /// Active → Active, değilse herhangi biri Failed → Failed, hepsi Completed → Completed, aksi halde Pending).
    /// Toplam boyut bilinmiyorsa (sıralı mod) boş döner.
    /// </summary>
    public IReadOnlyList<SegmentSnapshot> GetMap()
    {
        lock (_gate)
        {
            return BuildMapLocked();
        }
    }

    /// <summary><see cref="GetProgress"/> + <see cref="GetMap"/> tek kilit altında: haritadaki Done toplamı <c>Persisted</c> ile aynı ana aittir.</summary>
    public (long Received, long Persisted, SegmentSummary Summary, IReadOnlyList<SegmentSnapshot> Map) GetProgressWithMap()
    {
        lock (_gate)
        {
            var (received, persisted, summary) = GetProgress();
            return (received, persisted, summary, BuildMapLocked());
        }
    }

    private IReadOnlyList<SegmentSnapshot> BuildMapLocked()
    {
        {
            var n = _segments.Count;
            if (n == 0 || _segments[n - 1].End == long.MaxValue)
            {
                return [];
            }

            var count = Math.Min(n, MaxMapEntries);
            var result = new SegmentSnapshot[count];
            for (var i = 0; i < count; i++)
            {
                var from = (int)((long)i * n / count);
                var to = (int)((long)(i + 1) * n / count);
                var start = _segments[from].Start;
                long done = 0;
                var anyActive = false;
                var anyFailed = false;
                var allCompleted = true;
                for (var k = from; k < to; k++)
                {
                    var s = _segments[k];
                    done += s.State == SegmentState.Completed ? s.End - s.Start : s.PersistedOffset - s.Start;
                    anyActive |= s.State == SegmentState.Active;
                    anyFailed |= s.State == SegmentState.Failed;
                    allCompleted &= s.State == SegmentState.Completed;
                }

                var state = anyActive ? SegmentSnapshotState.Active
                    : anyFailed ? SegmentSnapshotState.Failed
                    : allCompleted ? SegmentSnapshotState.Completed
                    : SegmentSnapshotState.Pending;
                result[i] = new SegmentSnapshot(start, _segments[to - 1].End - start, done, state);
            }

            return result;
        }
    }

    /// <summary>Journal için: yalnız PersistedOffset (K1).</summary>
    public IReadOnlyList<SegmentRecord> Snapshot()
    {
        lock (_gate)
        {
            var result = new List<SegmentRecord>(_segments.Count);
            foreach (var s in _segments)
            {
                result.Add(new SegmentRecord { Start = s.Start, End = s.End, PersistedOffset = s.PersistedOffset });
            }

            return result;
        }
    }

    /// <summary>Toplam alınan / diske yazılan bayt ve segment özeti (tek kilit).</summary>
    public (long Received, long Persisted, SegmentSummary Summary) GetProgress()
    {
        lock (_gate)
        {
            long received = 0, persisted = 0;
            int pending = 0, active = 0, completed = 0, failed = 0;
            foreach (var s in _segments)
            {
                received += s.ReceivedOffset - s.Start;
                persisted += s.PersistedOffset - s.Start;
                switch (s.State)
                {
                    case SegmentState.Pending: pending++; break;
                    case SegmentState.Active: active++; break;
                    case SegmentState.Completed: completed++; break;
                    default: failed++; break;
                }
            }

            return (received, persisted, new SegmentSummary(_segments.Count, pending, active, completed, failed));
        }
    }
}
