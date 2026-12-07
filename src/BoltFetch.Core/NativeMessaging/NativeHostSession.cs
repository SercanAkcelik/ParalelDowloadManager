using BoltFetch.Ipc;

namespace BoltFetch.NativeMessaging;

/// <summary>Host'un dış dünyayla konuştuğu iki yer (testte sahte; üretimde pipe istemcisi + süreç başlatıcı).</summary>
public interface INativeHostBackend
{
    /// <summary>İsteği çalışan BoltFetch örneğine pipe ile gönderir.</summary>
    Task<PipeSendResult> SendAsync(CommandLineRequest request, TimeSpan connectTimeout, CancellationToken cancellationToken);

    /// <summary><c>BoltFetch.exe --minimized</c> başlatır (cookie/referer komut satırına yazılmaz). Başlatılamadıysa false.</summary>
    bool TryLaunchApp();

    /// <summary>Adlandırılmış pipe şu an var mı (hızlı, bağlanmadan denetim). Varsayılan: var kabul edilir (eski davranış).</summary>
    bool PipeExists() => true;
}

/// <summary>
/// Tek mesajlık host oturumu: ilk argümanın uzantı origin'i olduğunu doğrular, bir mesaj okur, ilk örneğe iletir, tek yanıt yazar.
/// Hata metinlerine alan değerleri (cookie/referer/URL) girmez; log yoktur.
/// </summary>
public sealed class NativeHostSession(INativeHostBackend backend)
{
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Uygulama kapalıyken başlatıldıktan sonra pipe'a bağlanmak için toplam bekleme.</summary>
    public TimeSpan LaunchRetryWindow { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan RetryInterval { get; init; } = TimeSpan.FromMilliseconds(20);

    /// <returns>Çıkış kodu: 0 = kabul edildi (ya da stdin temiz kapandı), 1 = hata yanıtı yazıldı.</returns>
    public async Task<int> RunAsync(string[] args, Stream input, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length == 0 || !string.Equals(args[0], BrowserExtension.Origin, StringComparison.Ordinal))
        {
            await TryRespondAsync(output, ok: false, "Bu uzantıya izin verilmiyor.", cancellationToken).ConfigureAwait(false);
            return 1;
        }

        NativeHostRequest request;
        try
        {
            var body = await NativeMessageProtocol.ReadFrameAsync(input, cancellationToken).ConfigureAwait(false);
            if (body is null)
            {
                return 0; // stdin EOF: tarayıcı kapattı, yanıt gerekmez
            }

            request = NativeMessageProtocol.ParseRequest(body);
        }
        catch (NativeMessageException ex)
        {
            await TryRespondAsync(output, ok: false, ex.Message, cancellationToken).ConfigureAwait(false);
            return 1;
        }
        catch (IOException)
        {
            return 1; // stdin/stdout kopmuş; yazacak yer de yok
        }

        bool ok;
        string? error;
        try
        {
            (ok, error) = await DeliverAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (IpcProtocolException)
        {
            // Geçerli native mesaj pipe'a JSON kaçışlarıyla yeniden yazılınca 64 KiB'ı aşabilir.
            (ok, error) = (false, "Mesaj çok büyük.");
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            (ok, error) = (false, "Beklenmeyen hata."); // her durumda tek hata yanıtı; ex.Message yazılmaz
        }

        await TryRespondAsync(output, ok, error, cancellationToken).ConfigureAwait(false);
        return ok ? 0 : 1;
    }

    private async Task<(bool Ok, string? Error)> DeliverAsync(NativeHostRequest request, CancellationToken cancellationToken)
    {
        var message = new CommandLineRequest(CommandKind.Add, request.Url, request.Start, Capture: request.Capture);
        // Pipe hiç yoksa uygulama kapalıdır: bağlantı zaman aşımını (500 ms) beklemeden doğrudan başlat.
        // Pipe var ama meşgulse eski yol (bağlantı zaman aşımı) korunur.
        if (backend.PipeExists())
        {
            var result = await backend.SendAsync(message, ConnectTimeout, cancellationToken).ConfigureAwait(false);
            switch (result)
            {
                case PipeSendResult.Accepted:
                    return (true, null);
                case PipeSendResult.Rejected:
                    return (false, "BoltFetch isteği reddetti.");
                case PipeSendResult.Error:
                    return (false, "BoltFetch'e ulaşılamadı.");
            }
        }

        // NotListening: uygulama kapalı → başlat, sonra sınırlı süre pipe'a yeniden bağlan.
        if (!backend.TryLaunchApp())
        {
            return (false, "BoltFetch başlatılamadı.");
        }

        var clock = System.Diagnostics.Stopwatch.StartNew(); // monotonik: duvar saati ayarından etkilenmez
        while (true)
        {
            // Pipe ortaya çıkana kadar kısa aralıkla yokla (bağlantıyı yalnız pipe varken dene).
            var remaining = LaunchRetryWindow - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return (false, "BoltFetch başlatıldı ama zamanında yanıt vermedi.");
            }

            if (backend.PipeExists())
            {
                // Bağlantı + yanıt kalan süreyle sınırlı (aşılırsa Error döner ve döngü süre dolumunu görür).
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attempt.CancelAfter(remaining);
                var result = await backend.SendAsync(message, remaining < ConnectTimeout ? remaining : ConnectTimeout, attempt.Token).ConfigureAwait(false);
                switch (result)
                {
                    case PipeSendResult.Accepted:
                        return (true, null);
                    case PipeSendResult.Rejected:
                        return (false, "BoltFetch isteği reddetti.");
                }

                remaining = LaunchRetryWindow - clock.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    return (false, "BoltFetch başlatıldı ama zamanında yanıt vermedi.");
                }
            }

            await Task.Delay(RetryInterval < remaining ? RetryInterval : remaining, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task TryRespondAsync(Stream output, bool ok, string? error, CancellationToken cancellationToken)
    {
        try
        {
            await NativeMessageProtocol.WriteResponseAsync(output, ok, error, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // tarayıcı boruyu kapatmış; yapılacak bir şey yok
        }
    }
}
