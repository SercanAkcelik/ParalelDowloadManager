namespace BoltFetch.Telemetry;

/// <summary>Bir teşhis olayının ek alanı (ad + değer). Değer: null, string, bool, sayı ya da enum (JSON'a yazılır).</summary>
public readonly record struct TraceField(string Name, object? Value)
{
    public static implicit operator TraceField((string Name, object? Value) pair) => new(pair.Name, pair.Value);
}

/// <summary>
/// İsteğe bağlı teşhis (trace) alıcısı. Motor yalnız <see cref="BoltFetch.Engine.DownloadEngineOptions.Trace"/> doluysa çağırır;
/// çağrı noktalarında önce null denetimi yapılır, yani kapalıyken alan/string/nesne üretilmez.
/// Uygulamalar eşzamanlı çağrılabilir olmalı ve asla indirmeyi bozmamalıdır (istisna fırlatmamalı).
/// </summary>
public interface IDownloadTrace
{
    /// <param name="ev">Olay türü (connect, headers, close, ...).</param>
    /// <param name="worker">Worker kimliği; yoksa -1.</param>
    /// <param name="segment">Segment kimliği; yoksa -1.</param>
    /// <param name="attempt">Artan HTTP istek kimliği (indirme genelinde benzersiz); yoksa 0.</param>
    /// <param name="fields">Olaya özgü ek alanlar.</param>
    void Write(string ev, int worker, int segment, int attempt, params ReadOnlySpan<TraceField> fields);
}

/// <summary>
/// Hedef yol belli olunca (dosya/.part/journal kilidi alındıktan sonra, hiçbir şeye dokunulmadan önce) motorun bildirdiği
/// kayıt alıcısı. Kayıt dosyası bu yollardan biriyle çakışıyorsa <see cref="BoltFetchException"/> fırlatarak indirmeyi başlamadan durdurur.
/// </summary>
public interface ITraceTargetGuard
{
    void OnTargetSelected(string finalPath, string partPath, string journalPath);
}
