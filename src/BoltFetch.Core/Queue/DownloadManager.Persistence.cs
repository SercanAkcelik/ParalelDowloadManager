using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoltFetch.Media;
using BoltFetch.Media.YtDlp;
using BoltFetch.Models;
using BoltFetch.Storage;

namespace BoltFetch.Queue;

public sealed partial class DownloadManager
{
    private readonly Lock _fileLock = new();
    private readonly Lock _writeGate = new();
    private bool _writeRequested;
    private bool _writeLoopRunning;
    private Task _writeLoop = Task.CompletedTask;
    private Exception? _lastPersistError;

    /// <summary>Son kuyruk dosyası yazım hatası (disk dolu, kilit vb.); başarılı yazımda temizlenir.</summary>
    public Exception? LastPersistError => Volatile.Read(ref _lastPersistError);

    /// <summary>Sırları günceller: başlık değerleri, cookie, proxy kimlik bilgisi ve URL kullanıcı bilgisi tek korunmuş blok olur.</summary>
    private void ApplySecrets(Entry e, SecretPayload secrets)
    {
        var empty = secrets.Headers.Count == 0 && string.IsNullOrEmpty(secrets.Cookie) && secrets.ProxyUser is null;
        e.ProtectedSecrets = null;
        e.SecretsNotSaved = false;
        if (empty)
        {
            e.Secrets = null;
            return;
        }

        e.Secrets = secrets;
        if (_protector is null)
        {
            e.SecretsNotSaved = true; // Windows dışı: sırlar kaydedilmez, yeniden başlatmada "kimlik bilgisi yeniden gerekli"
            return;
        }

        try
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(secrets, QueueJsonContext.Default.SecretPayload);
            try
            {
                e.ProtectedSecrets = Convert.ToBase64String(_protector.Protect(json));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(json); // düz metin tampon
            }
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            e.SecretsNotSaved = true;
        }
    }

    // ---- yazma ----

    /// <summary>Yazım isteği; art arda istekler tek yazımda birleşir, yazımlar sıraya girer.</summary>
    private void RequestWrite()
    {
        lock (_writeGate)
        {
            _writeRequested = true;
            if (_writeLoopRunning)
            {
                return;
            }

            _writeLoopRunning = true;
            _writeLoop = Task.Run(WriteLoop);
        }
    }

    private void WriteLoop()
    {
        while (true)
        {
            lock (_writeGate)
            {
                if (!_writeRequested)
                {
                    _writeLoopRunning = false;
                    return;
                }

                _writeRequested = false;
            }

            try
            {
                WriteQueueFile();
            }
            catch (Exception ex)
            {
                // Hangi hata olursa olsun döngü yaşamalı (bayrak sıfırlanmazsa yazım bir daha hiç başlamaz); sonraki durum değişimi yeniden dener.
                Volatile.Write(ref _lastPersistError, ex);
            }
        }
    }

    /// <summary>Anlık görüntü kilit altında alınır; serileştirme ve yazma kilit dışında: temp dosya + atomik <c>File.Move(overwrite)</c>.</summary>
    private void WriteQueueFile()
    {
        lock (_fileLock)
        {
            QueueFile snapshot;
            lock (_lock)
            {
                snapshot = BuildQueueFile();
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, QueueJsonContext.Default.QueueFile);
            var dir = Path.GetDirectoryName(_queuePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = _queuePath + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(bytes);
                fs.Flush(flushToDisk: true); // rename öncesi diske: elektrik kesintisinde 0 baytlık queue.json olmasın
            }

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(tmp, _queuePath, overwrite: true);
                    break;
                }
                catch (Exception ex) when (attempt < 8 && ex is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(10 * attempt); // antivirüs/okuyucu hedefi anlık tutuyor olabilir
                }
            }

            Volatile.Write(ref _lastPersistError, null);
        }
    }

    private QueueFile BuildQueueFile()
    {
        var file = new QueueFile();
        foreach (var e in _entries)
        {
            var i = e.Item;
            file.Items.Add(new PersistedItem
            {
                Id = i.Id,
                Url = i.Url.AbsoluteUri,
                TargetFolder = i.TargetFolder,
                ApplyCategory = i.ApplyCategory,
                FileName = i.FileName,
                FinalPath = i.FinalPath,
                TotalBytes = i.TotalBytes,
                State = i.State,
                ErrorCode = i.ErrorCode,
                HttpStatus = i.HttpStatus,
                ErrorMessage = i.ErrorMessage,
                AddedAt = i.AddedAt,
                FinishedAt = i.FinishedAt,
                Connections = i.Connections,
                MaxBytesPerSecond = i.MaxBytesPerSecond,
                ExpectedHash = i.ExpectedHash,
                CanResume = i.CanResume,
                Archived = i.Archived,
                ValidatorKind = i.ValidatorKind,
                PersistedBytes = i.PersistedBytes,
                RestartedFromScratch = i.RestartedFromScratch,
                Hash = i.Hash,
                UserAgent = e.UserAgent,
                HttpVersion = e.HttpVersion,
                KeepHeadersOnRedirect = e.KeepHeadersOnRedirect,
                ComputeHash = e.ComputeHash,
                ForceResume = e.ForceResume,
                Media = i.Media,
                MaxHeight = i.MaxHeight,
                FormatSelector = i.FormatSelector,
                PendingFinalPath = i.PendingFinalPath,
                ReplaceTarget = i.ReplaceTarget,
                ReplaceTargetSize = i.ReplaceTargetSize,
                ReplaceTargetWriteTicks = i.ReplaceTargetWriteTicks,
                ReplaceSourcePath = i.ReplaceSourcePath,
                FileReplaced = i.FileReplaced,
                ReplaceSourceSize = i.ReplaceSourceSize,
                ReplaceSourceTicks = i.ReplaceSourceTicks,
                AvoidSameUrlPartials = i.AvoidSameUrlPartials,
                ReplaceNote = i.ReplaceNote,
                ProxyMode = e.Proxy.Mode,
                ProxyAddress = e.Proxy.Address?.AbsoluteUri,
                ProtectedSecrets = e.ProtectedSecrets,
                SecretsNotSaved = e.SecretsNotSaved || i.CredentialsRequired && e.Secrets is null && e.ProtectedSecrets is null,
            });
        }

        return file;
    }

    // ---- yükleme ----

    private void LoadQueueFile()
    {
        if (!File.Exists(_queuePath))
        {
            return;
        }

        var bytes = File.ReadAllBytes(_queuePath); // G/Ç hatası (kilit vb.) bozuk sayılmaz: çağırana ulaşır, dosya ezilmez
        List<Entry>? loaded = null;
        try
        {
            ReadOnlySpan<byte> json = bytes;
            var bom = Encoding.UTF8.Preamble;
            var file = JsonSerializer.Deserialize(
                json.StartsWith(bom) ? json[bom.Length..] : json, QueueJsonContext.Default.QueueFile);
            if (file is { FormatVersion: QueueFile.CurrentFormatVersion, Items: not null })
            {
                loaded = [];
                foreach (var persisted in file.Items)
                {
                    loaded.Add(Restore(persisted));
                }
            }
        }
        catch (Exception ex) when (ex is not (IOException or UnauthorizedAccessException or OutOfMemoryException))
        {
            loaded = null;
        }

        if (loaded is null)
        {
            BackupBadQueueFile();
            return;
        }

        _entries.AddRange(loaded);
    }

    private Entry Restore(PersistedItem? p)
    {
        if (p is null || p.Id == Guid.Empty || string.IsNullOrWhiteSpace(p.TargetFolder) || p.Connections < 1 || !Enum.IsDefined(p.State))
        {
            throw new FormatException("Geçersiz kuyruk öğesi.");
        }

        var url = new Uri(p.Url, UriKind.Absolute);
        var folderFull = Path.GetFullPath(p.TargetFolder);
        var finalPath = p.FinalPath;
        if (finalPath is not null && !IsInsideFolder(finalPath, folderFull))
        {
            finalPath = null; // elle düzenlenmiş/bozuk kayıt: klasör dışını gösteren yol güvenilmez (silme dışarıya dokunmasın)
        }

        var replaceTarget = Enum.IsDefined(p.Media) && p.Media == MediaKind.File && IsValidReplaceTarget(p.ReplaceTarget, folderFull) ? p.ReplaceTarget : null;
        var entry = new Entry
        {
            Item = new DownloadItem
            {
                Id = p.Id,
                Url = url,
                TargetFolder = p.TargetFolder,
                ApplyCategory = p.ApplyCategory,
                FileName = string.IsNullOrWhiteSpace(p.FileName) ? null : FilenameSanitizer.Sanitize(p.FileName),
                FinalPath = finalPath,
                TotalBytes = p.TotalBytes,
                State = p.State,
                ErrorCode = p.ErrorCode is { } ec ? (Enum.IsDefined(ec) ? ec : BoltFetchErrorCode.Unknown) : null,
                HttpStatus = p.HttpStatus is >= 100 and <= 599 ? p.HttpStatus : null,
                ErrorMessage = p.ErrorMessage,
                AddedAt = p.AddedAt,
                FinishedAt = p.FinishedAt,
                Connections = p.Connections,
                MaxBytesPerSecond = p.MaxBytesPerSecond,
                ExpectedHash = p.ExpectedHash,
                CanResume = p.CanResume,
                // Açılışta bir kez: önceki oturumdan kalan tamamlananlar geçmişe geçer (eski dosyalarda alan yok → burada işaretlenir).
                Archived = p.State == DownloadState.Completed, // yalnız Completed: Archived:true taşıyan Paused/Failed ana listeye döner
                ValidatorKind = p.ValidatorKind is { } vk && Enum.IsDefined(vk) ? vk : null,
                PersistedBytes = p.PersistedBytes,
                RestartedFromScratch = p.RestartedFromScratch,
                Hash = p.Hash,
                Media = Enum.IsDefined(p.Media) ? p.Media : MediaKind.File,
                MaxHeight = p.MaxHeight is > 0 ? p.MaxHeight : null,
                ReplaceTarget = replaceTarget,
                ReplaceTargetSize = replaceTarget is null ? null : p.ReplaceTargetSize,
                ReplaceTargetWriteTicks = replaceTarget is null ? null : p.ReplaceTargetWriteTicks,
                ReplaceSourcePath = replaceTarget is not null && IsValidReplaceSource(p.ReplaceSourcePath, folderFull) ? p.ReplaceSourcePath : null,
                FileReplaced = p.FileReplaced,
                ReplaceSourceSize = p.ReplaceSourceSize,
                ReplaceSourceTicks = p.ReplaceSourceTicks,
                AvoidSameUrlPartials = p.AvoidSameUrlPartials,
                ReplaceNote = p.ReplaceNote,
                PendingFinalPath = p.Media == MediaKind.YouTube && Path.IsPathFullyQualified(p.PendingFinalPath ?? string.Empty) ? p.PendingFinalPath : null,
                FormatSelector = Enum.IsDefined(p.Media) && p.Media == MediaKind.YouTube
                    ? YtDlpClient.IsValidFormatSelector(p.FormatSelector) ? p.FormatSelector : YtDlpClient.BestFormatSelector
                    : null, // elle düzenlenmiş/bozuk dosya: güvenli varsayılan
            },
            UserAgent = p.UserAgent,
            HttpVersion = p.HttpVersion,
            KeepHeadersOnRedirect = p.KeepHeadersOnRedirect,
            ComputeHash = p.ComputeHash,
            ForceResume = p.ForceResume,
        };

        // Açılışta aktif görünen öğeler (süreç öldü ya da temiz kapanmadı) duraklatılmış sayılır.
        if (entry.Item.State is DownloadState.Starting or DownloadState.Downloading or DownloadState.Pausing)
        {
            entry.Item = entry.Item with { State = DownloadState.Paused };
        }

        var credentialsLost = p.SecretsNotSaved;
        if (p.ProtectedSecrets is { } blob)
        {
            try
            {
                if (_protector is null)
                {
                    throw new System.Security.Cryptography.CryptographicException("Sır koruyucu yok.");
                }

                var json = _protector.Unprotect(Convert.FromBase64String(blob));
                try
                {
                    entry.Secrets = JsonSerializer.Deserialize(json, QueueJsonContext.Default.SecretPayload)
                        ?? throw new JsonException("Boş sır bloğu.");
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(json);
                }

                entry.ProtectedSecrets = blob;
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException or JsonException)
            {
                credentialsLost = true; // çözülemedi: başka kullanıcı/makine ya da bozuk veri
            }
        }

        entry.Proxy = p.ProxyMode switch
        {
            ProxyMode.None => ProxySettings.None,
            ProxyMode.Manual when p.ProxyAddress is { } address => ProxySettings.Manual(
                new Uri(address, UriKind.Absolute), entry.Secrets?.ProxyUser, entry.Secrets?.ProxyPassword),
            _ => ProxySettings.System,
        };

        if (credentialsLost)
        {
            entry.SecretsNotSaved = true;
            entry.Item = entry.Item with { CredentialsRequired = true };
            if (entry.Item.State == DownloadState.Queued)
            {
                entry.Item = entry.Item with { State = DownloadState.Paused };
            }
        }

        return entry;
    }

    private static bool IsInsideFolder(string path, string folderFull)
    {
        var full = Path.GetFullPath(path);
        var prefix = folderFull.EndsWith(Path.DirectorySeparatorChar) ? folderFull : folderFull + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private void BackupBadQueueFile()
    {
        var stamp = _time.GetUtcNow().ToString("yyyyMMdd'T'HHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
        for (var n = 0; n < 100; n++)
        {
            var target = $"{_queuePath}.bad-{stamp}" + (n == 0 ? string.Empty : $"-{n}");
            if (File.Exists(target))
            {
                continue;
            }

            try
            {
                File.Move(_queuePath, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Yedeklenemiyorsa en azından açılış çökmesin; bir sonraki yazım dosyayı ezer.
            }

            return;
        }
    }
}
