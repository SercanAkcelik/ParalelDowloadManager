namespace BoltFetch.BenchServer;

/// <summary>Bir TCP bağlantısının durumu (Kestrel ConnectionId'ye bağlı).</summary>
internal sealed class ConnState(string id, int index)
{
    private readonly Lock _gate = new();
    private readonly List<StatBlock> _runs = [];

    public string Id { get; } = id;
    /// <summary>Senaryo portunda açılış sırası (1'den).</summary>
    public int Index { get; } = index;
    public RateLimiter? Limiter { get; init; }
    public long DropAfter { get; init; }
    public long BytesSent;

    public void AddRun(StatBlock run)
    {
        lock (_gate)
        {
            _runs.Add(run);
        }
    }

    public StatBlock[] TakeRuns()
    {
        lock (_gate)
        {
            var copy = _runs.ToArray();
            _runs.Clear();
            return copy;
        }
    }
}

/// <summary>Run ya da senaryo başına sayaç bloğu.</summary>
internal sealed class StatBlock
{
    private readonly Lock _gate = new();
    private readonly HashSet<string> _connIds = [];

    private long _requests;
    private long _connections;
    private long _s200, _s206, _s302, _s403, _s429, _sOther;
    private long _rejected;
    private long _aborted;
    private long _bytesSent;
    private int _inflight, _maxInflight;
    private int _open, _maxOpen;
    private long _firstRequestMs, _firstBodyMs, _lastBodyMs;

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>İstek başladı; uçuştaki sayı (bu dahil) döner. Run için bağlantıyı da bağlar.</summary>
    public int RequestStart(ConnState? conn)
    {
        lock (_gate)
        {
            _requests++;
            if (_firstRequestMs == 0)
            {
                _firstRequestMs = NowMs();
            }

            _inflight++;
            _maxInflight = Math.Max(_maxInflight, _inflight);
            if (conn is not null && _connIds.Add(conn.Id))
            {
                _connections++;
                _open++;
                _maxOpen = Math.Max(_maxOpen, _open);
                conn.AddRun(this);
            }

            return _inflight;
        }
    }

    public void RequestEnd()
    {
        lock (_gate)
        {
            _inflight--;
        }
    }

    /// <summary>Senaryo bloğu için: kabul edilen TCP bağlantısı.</summary>
    public void ConnectionOpened()
    {
        lock (_gate)
        {
            _connections++;
            _open++;
            _maxOpen = Math.Max(_maxOpen, _open);
        }
    }

    public void ConnectionClosed()
    {
        lock (_gate)
        {
            _open--;
        }
    }

    public void Rejected() => Interlocked.Increment(ref _rejected);

    public void Aborted() => Interlocked.Increment(ref _aborted);

    public void Status(int code)
    {
        switch (code)
        {
            case 200: Interlocked.Increment(ref _s200); break;
            case 206: Interlocked.Increment(ref _s206); break;
            case 302: Interlocked.Increment(ref _s302); break;
            case 403: Interlocked.Increment(ref _s403); break;
            case 429: Interlocked.Increment(ref _s429); break;
            default: Interlocked.Increment(ref _sOther); break;
        }
    }

    public void BodyWritten(long bytes)
    {
        Interlocked.Add(ref _bytesSent, bytes);
        var now = NowMs();
        Interlocked.CompareExchange(ref _firstBodyMs, now, 0);
        Interlocked.Exchange(ref _lastBodyMs, now);
    }

    public void Reset()
    {
        lock (_gate)
        {
            _requests = 0;
            _connections = 0;
            _s200 = _s206 = _s302 = _s403 = _s429 = _sOther = 0;
            _rejected = 0;
            _aborted = 0;
            _bytesSent = 0;
            _maxInflight = _inflight;
            _maxOpen = _open;
            _firstRequestMs = _firstBodyMs = _lastBodyMs = 0;
            _connIds.Clear();
        }
    }

    public Dictionary<string, object?> Snapshot(Dictionary<string, object?> into)
    {
        lock (_gate)
        {
            into["requests"] = _requests;
            into["connections"] = _connections;
            into["status"] = new Dictionary<string, long>
            {
                ["200"] = Interlocked.Read(ref _s200),
                ["206"] = Interlocked.Read(ref _s206),
                ["302"] = Interlocked.Read(ref _s302),
                ["403"] = Interlocked.Read(ref _s403),
                ["429"] = Interlocked.Read(ref _s429),
                ["other"] = Interlocked.Read(ref _sOther),
            };
            into["rejectedConnections"] = Interlocked.Read(ref _rejected);
            into["abortedConnections"] = Interlocked.Read(ref _aborted);
            into["maxConcurrentRequests"] = _maxInflight;
            into["maxOpenConnections"] = _maxOpen;
            into["bytesSent"] = Interlocked.Read(ref _bytesSent);
            into["firstRequestMs"] = _firstRequestMs;
            into["firstBodyByteMs"] = Interlocked.Read(ref _firstBodyMs);
            into["lastBodyByteMs"] = Interlocked.Read(ref _lastBodyMs);
            return into;
        }
    }
}
