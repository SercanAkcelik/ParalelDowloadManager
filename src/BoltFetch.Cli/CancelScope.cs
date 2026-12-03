namespace BoltFetch.Cli;

/// <summary>
/// Ctrl+C: ilk basış motoru iptal eder (tamponlar yazılır, journal kalır); ikinci basış süreci zorla sonlandırır.
/// System.CommandLine'ın kendi işlemi sonlandırma mantığı <c>ProcessTerminationTimeout = null</c> ile kapatılır.
/// </summary>
internal sealed class CancelScope : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly TextWriter _error;
    private int _presses;

    public CancelScope(TextWriter error, bool hookConsole = true)
    {
        _error = error;
        if (hookConsole)
        {
            Console.CancelKeyPress += OnCancelKeyPress;
            _hooked = true;
        }
    }

    private readonly bool _hooked;

    public CancellationToken Token => _cts.Token;

    public bool IsCancellationRequested => _cts.IsCancellationRequested;

    public void RequestCancel() => _cts.Cancel();

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        if (Interlocked.Increment(ref _presses) == 1)
        {
            e.Cancel = true;
            _error.WriteLine("Ctrl+C alındı; tamponlar yazılıyor, lütfen bekleyin (zorla çıkmak için tekrar basın)...");
            _cts.Cancel();
        }
        else
        {
            e.Cancel = false; // varsayılan davranış: süreç sonlanır
        }
    }

    public void Dispose()
    {
        if (_hooked)
        {
            Console.CancelKeyPress -= OnCancelKeyPress;
        }

        _cts.Dispose();
    }
}
