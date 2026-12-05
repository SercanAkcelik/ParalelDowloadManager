using System.Runtime.Versioning;
using BoltFetch.NativeHost;
using BoltFetch.NativeMessaging;

[assembly: SupportedOSPlatform("windows")]

// Chrome/Edge host'u "BoltFetch.NativeHost.exe chrome-extension://<ID>/ --parent-window=N" ile başlatır.
// stdout'a YALNIZ yanıt çerçevesi yazılır (Console.Out/WriteLine kullanılmaz); log yoktur; cookie/referer hiçbir yere yazılmaz.
return await Run(args).ConfigureAwait(false);

static async Task<int> Run(string[] args)
{
    using var input = Console.OpenStandardInput();
    using var output = Console.OpenStandardOutput();
    var session = new NativeHostSession(new PipeHostBackend(AppContext.BaseDirectory));
    return await session.RunAsync(args, input, output).ConfigureAwait(false);
}
