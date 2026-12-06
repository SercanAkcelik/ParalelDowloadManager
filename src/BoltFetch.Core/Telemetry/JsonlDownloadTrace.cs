using System.Buffers;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace BoltFetch.Telemetry;

/// <summary>
/// <see cref="IDownloadTrace"/> için JSONL yazıcı: satır başına bir olay. Zaman (<c>t</c>) monotondur: nesne oluşturulduğu andan
/// itibaren ms (ondalıklı). Çok worker aynı anda yazar; zaman damgası + satır üretimi + kuyruğa alma tek kilit altındadır
/// (dosya sırası = zaman sırası), diske yazmayı tek bir arka plan görevi yapar (satırlar karışmaz).
/// <para>
/// Yol ile oluşturulursa dosya HEMEN açılmaz: motor hedefi belirleyip kilidi alınca (<see cref="ITraceTargetGuard"/>) yol hedef,
/// .part ve journal ile karşılaştırılır; çakışma varsa indirme başlamadan hata verilir, yoksa dosya açılır (önceki olaylar kuyruktadır).
/// Hedef hiç belirlenmediyse (ör. ilk probe hatası) dosya kapanışta <c>CreateNew</c> ile açılır; var olan dosya asla ezilmez (uyarı verilir).
/// </para>
/// Kuyruk sınırlıdır; dolarsa olay düşürülür ve sayılır. Disk hatası indirmeyi etkilemez: kayıt durur, <see cref="Warning"/> dolar.
/// </summary>
public sealed class JsonlDownloadTrace : IDownloadTrace, ITraceTargetGuard, IAsyncDisposable, IDisposable
{
    /// <summary>Kuyruktaki en çok satır sayısı.</summary>
    public const int QueueCapacity = 64 * 1024;

    private readonly Lock _gate = new();
    private readonly Lock _startGate = new();
    private readonly Lock _disposeGate = new();
    private readonly Channel<string> _channel = Channel.CreateBounded<string>(
        new BoundedChannelOptions(QueueCapacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly ArrayBufferWriter<byte> _buffer = new();
    private readonly Utf8JsonWriter _json;
    private readonly string? _path;
    private readonly long _start = Stopwatch.GetTimestamp();
    private StreamWriter? _writer;
    private Task? _pump;
    private Task? _disposeTask;
    private bool _started;
    private bool _closed;
    private long _seq;
    private long _dropped;
    private volatile bool _writeFailed;
    private volatile string? _failure;
    private volatile bool _failureReported;

    /// <summary>Dosya yolu (dosya hedef belirlenince ya da kapanışta açılır). Üst dizin yoksa oluşturulur.</summary>
    public JsonlDownloadTrace(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        _json = new Utf8JsonWriter(_buffer);
    }

    /// <summary>Verilen akışa hemen yazar (test/özel kullanım).</summary>
    public JsonlDownloadTrace(Stream stream, bool leaveOpen)
    {
        _json = new Utf8JsonWriter(_buffer);
        _started = true;
        BeginPump(stream, leaveOpen);
    }

    /// <summary>
    /// Kayıt eksik kaldıysa (disk hatası, düşürülen olay, açılamayan dosya) kısa açıklama; aksi halde null.
    /// İndirme sonucunu etkilemez; çağıran (CLI) kullanıcıya bildirir.
    /// </summary>
    public string? Warning
    {
        get
        {
            var dropped = Interlocked.Read(ref _dropped);
            if (_failureReported || (_failure is null && dropped == 0))
            {
                return null;
            }

            return $"teşhis kaydı eksik kaldı ({dropped} olay yazılamadı" + (_failure is null ? ")." : $"; {_failure}).");
        }
    }

    public void OnTargetSelected(string finalPath, string partPath, string journalPath)
    {
        if (_path is null)
        {
            return;
        }

        // Hedefle aynı ya da <hedef>.part / journal ile başlayan yol (ör. .part.idm.meta.tmp gibi geçici yan dosyalar) reddedilir.
        var conflict = string.Equals(Path.GetFullPath(finalPath), _path, StringComparison.OrdinalIgnoreCase);
        foreach (var prefix in new[] { partPath, journalPath })
        {
            conflict |= _path.StartsWith(Path.GetFullPath(prefix), StringComparison.OrdinalIgnoreCase);
        }

        {
            if (conflict)
            {
                _failureReported = true;
                lock (_startGate)
                {
                    _started = true; // çakışan yola kapanışta da ASLA dosya açılmaz
                }

                throw new BoltFetchException(
                    BoltFetchErrorCode.UnsafePath,
                    $"--trace dosyası indirme hedefiyle, .part ya da journal dosyasıyla aynı olamaz: '{_path}'.");
            }
        }

        StartFile(strict: true);
    }

    private void StartFile(bool strict)
    {
        lock (_startGate)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            try
            {
                BeginPump(OpenFile(_path!, createNew: !strict), leaveOpen: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                if (strict)
                {
                    _failureReported = true;
                    throw new BoltFetchException(BoltFetchErrorCode.DiskWriteFailed, $"--trace dosyası açılamadı: {ex.Message}", inner: ex);
                }

                _failure = ex.Message;
                _writeFailed = true;
            }
        }
    }

    private void BeginPump(Stream stream, bool leaveOpen)
    {
        _writer = new StreamWriter(stream, new UTF8Encoding(false), 16 * 1024, leaveOpen) { NewLine = "\n" };
        _pump = Task.Run(PumpAsync);
    }

    /// <summary>
    /// <paramref name="createNew"/> (hedef hiç seçilmedi): var olan dosya asla ezilmez. Hedef seçildiyse (koruma geçti) <c>Create</c>:
    /// aynı trace yoluyla yeniden koşmak serbesttir.
    /// </summary>
    private static FileStream OpenFile(string path, bool createNew)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
        }

        return new FileStream(path, createNew ? FileMode.CreateNew : FileMode.Create, FileAccess.Write, FileShare.Read);
    }

    public void Write(string ev, int worker, int segment, int attempt, params ReadOnlySpan<TraceField> fields)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            try
            {
                var ms = Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
                _buffer.ResetWrittenCount();
                _json.Reset(_buffer);
                _json.WriteStartObject();
                _json.WriteNumber("t", Math.Round(ms, 3));
                _json.WriteNumber("seq", ++_seq);
                _json.WriteString("ev", ev);
                _json.WriteNumber("worker", worker);
                _json.WriteNumber("segment", segment);
                _json.WriteNumber("attempt", attempt);
                foreach (var f in fields)
                {
                    WriteValue(f);
                }

                _json.WriteEndObject();
                _json.Flush();
                if (!_channel.Writer.TryWrite(Encoding.UTF8.GetString(_buffer.WrittenSpan)))
                {
                    Interlocked.Increment(ref _dropped); // kuyruk dolu: olay düşürülür (indirme beklemez)
                }
            }
            catch (Exception)
            {
                // Teşhis kaydı asla indirmeyi bozmamalı.
                Interlocked.Increment(ref _dropped);
            }
        }
    }

    private void WriteValue(TraceField f)
    {
        switch (f.Value)
        {
            case null:
                _json.WriteNull(f.Name);
                break;
            case string s:
                _json.WriteString(f.Name, s);
                break;
            case bool b:
                _json.WriteBoolean(f.Name, b);
                break;
            case int i:
                _json.WriteNumber(f.Name, i);
                break;
            case long l:
                _json.WriteNumber(f.Name, l);
                break;
            case double d:
                WriteDouble(f.Name, d);
                break;
            case float fl:
                WriteDouble(f.Name, fl);
                break;
            case Enum e:
                _json.WriteString(f.Name, e.ToString());
                break;
            default:
                _json.WriteString(f.Name, Convert.ToString(f.Value, System.Globalization.CultureInfo.InvariantCulture));
                break;
        }
    }

    private void WriteDouble(string name, double d)
    {
        if (double.IsFinite(d))
        {
            _json.WriteNumber(name, Math.Round(d, 3));
        }
        else
        {
            _json.WriteNull(name);
        }
    }

    private async Task PumpAsync()
    {
        var reader = _channel.Reader;
        var writer = _writer!;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (reader.TryRead(out var line))
            {
                if (_writeFailed)
                {
                    Interlocked.Increment(ref _dropped); // disk hatası: kuyruk boşaltılır ama satırlar yazılamaz
                    continue;
                }

                try
                {
                    await writer.WriteAsync(line).ConfigureAwait(false);
                    await writer.WriteAsync('\n').ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Fail(ex);
                    Interlocked.Increment(ref _dropped);
                }
            }

            if (!_writeFailed)
            {
                try
                {
                    await writer.FlushAsync().ConfigureAwait(false); // kuyruk boşaldı: çökmeye karşı diske it
                }
                catch (Exception ex)
                {
                    Fail(ex);
                }
            }
        }
    }

    private void Fail(Exception ex)
    {
        _failure ??= ex.Message;
        _writeFailed = true;
    }

    /// <summary>Kuyruğu boşaltır, dosyayı kapatır. Eşzamanlı/tekrarlı çağrılar aynı tamamlanma görevini bekler.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_disposeGate)
        {
            _disposeTask ??= DisposeCoreAsync();
            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync()
    {
        long events;
        lock (_gate)
        {
            _closed = true;
            events = _seq;
            _channel.Writer.TryComplete();
        }

        if (_path is not null && events > 0)
        {
            StartFileLate();
        }

        if (_pump is not null)
        {
            await _pump.ConfigureAwait(false);
        }
        else
        {
            // Dosya hiç açılmadı (olay yok ya da açılamadı): kuyruktakiler yazılamadı sayılır.
            while (_channel.Reader.TryRead(out _))
            {
                Interlocked.Increment(ref _dropped);
            }
        }

        if (_writer is not null)
        {
            try
            {
                await _writer.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        _json.Dispose();
    }

    private void StartFileLate()
    {
        try
        {
            StartFile(strict: false);
        }
        catch (BoltFetchException ex)
        {
            _failure ??= ex.Message;
        }
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
