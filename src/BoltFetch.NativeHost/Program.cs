using System.Buffers.Binary;
using System.Runtime.Versioning;
using BoltFetch.Ipc;
using BoltFetch.NativeHost;
using BoltFetch.NativeMessaging;

[assembly: SupportedOSPlatform("windows")]

// Chrome/Edge host'u "BoltFetch.NativeHost.exe chrome-extension://<ID>/ --parent-window=N" ile başlatır.
// Firefox host'a manifest yolunu ve uzantı kimliğini verir.
// stdout'a YALNIZ yanıt çerçevesi yazılır (Console.Out/WriteLine kullanılmaz); log yoktur; cookie/referer hiçbir yere yazılmaz.
return await Run(args).ConfigureAwait(false);

static async Task<int> Run(string[] args)
{
    using var input = Console.OpenStandardInput();
    using var output = Console.OpenStandardOutput();
    if (!BrowserExtension.IsAllowedCaller(args))
    {
        var rejected = new NativeHostSession(new PipeHostBackend(AppContext.BaseDirectory));
        return await rejected.RunAsync(args, input, output).ConfigureAwait(false);
    }

    try
    {
        var body = await NativeMessageProtocol.ReadFrameAsync(input).ConfigureAwait(false);
        if (body is null)
        {
            return 0;
        }

        if (!NativeCaptureMetadata.TryParse(body, out var metadata, out var error))
        {
            throw new NativeMessageException(error);
        }

        // Mevcut oturum temel alanları, uygulamayı başlatmayı ve pipe yanıtını yönetir.
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        using var replay = new MemoryStream(frame, writable: false);
        var session = new NativeHostSession(new PipeHostBackend(AppContext.BaseDirectory, metadata));
        return await session.RunAsync(args, replay, output).ConfigureAwait(false);
    }
    catch (NativeMessageException ex)
    {
        try
        {
            await NativeMessageProtocol.WriteResponseAsync(output, ok: false, ex.Message).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // Tarayıcı yanıt borusunu kapattı.
        }

        return 1;
    }
    catch (IOException)
    {
        return 1;
    }
}
