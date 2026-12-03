namespace BoltFetch.Cli.Commands;

/// <summary>Komut gövdelerini ortak hata/Ctrl+C/çıkış kodu mantığıyla çalıştırır.</summary>
internal static class CommandSupport
{
    public static async Task<int> RunAsync(
        CliContext ctx, bool verbose, Func<CancelScope, Task<int>> body, Func<string?>? resumeHint = null)
    {
        using var cancel = new CancelScope(ctx.Error, ctx.HookConsole);
        try
        {
            return await body(cancel).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (ex is OperationCanceledException)
            {
                ctx.Error.WriteLine("Duraklatıldı." + (resumeHint?.Invoke() is { } h ? $" Devam etmek için: {h}" : string.Empty));
                return ExitCodes.Cancelled;
            }

            var (message, hint) = ExitCodes.Describe(ex);
            ctx.Error.WriteLine($"Hata: {message}");
            if (hint is not null)
            {
                ctx.Error.WriteLine($"İpucu: {hint}");
            }

            if (verbose)
            {
                ctx.Error.WriteLine(ex.ToString());
            }

            return ExitCodes.FromException(ex);
        }
    }
}
