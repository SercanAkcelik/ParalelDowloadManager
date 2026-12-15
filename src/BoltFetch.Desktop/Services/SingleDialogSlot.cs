namespace BoltFetch.Desktop.Services;

/// <summary>
/// Faz 28.5: aynı türden en çok bir pencere açık kalsın. Yeni pencere <see cref="Enter"/> edince açık duran eskinin
/// iptal eylemi (İptal'e basılmış gibi kapat) çağrılır. UI iş parçacığında kullanılır (modal pencereler iç içe döngüde art arda gelir).
/// </summary>
public sealed class SingleDialogSlot
{
    private Token? _current;

    /// <summary>Şu an açık (iptal edilmemiş, bırakılmamış) pencere var mı.</summary>
    public bool IsOpen => _current is not null;

    /// <summary>Açık pencereyi (varsa) iptal eder; yuva pencere kapanıp bırakılana dek dolu kalır. İptal edildiyse true.</summary>
    public bool CancelCurrent()
    {
        var cancel = _current?.Cancel;
        cancel?.Invoke();
        return cancel is not null;
    }

    /// <summary>Yeni pencereyi yerleştirir; öncekinin <paramref name="cancel"/> eylemini çağırır. Dönen nesne pencere kapanınca bırakılmalıdır.</summary>
    public IDisposable Enter(Action cancel)
    {
        var token = new Token(this);
        var previous = Interlocked.Exchange(ref _current, token);
        previous?.Cancel?.Invoke();
        token.Cancel = cancel;
        return token;
    }

    private sealed class Token(SingleDialogSlot owner) : IDisposable
    {
        public Action? Cancel { get; set; }

        public void Dispose()
        {
            Cancel = null;
            Interlocked.CompareExchange(ref owner._current, null, this); // yenisi araya girdiyse onu silme
        }
    }
}
