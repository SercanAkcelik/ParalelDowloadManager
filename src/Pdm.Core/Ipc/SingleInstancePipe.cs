using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Pdm.Ipc;

/// <summary>Tek örnek pipe'ının adı ve ortak yardımcılar (Windows).</summary>
[SupportedOSPlatform("windows")]
public static class SingleInstancePipe
{
    /// <summary>Geçerli kullanıcı SID'i.</summary>
    public static string CurrentUserSid() =>
        GetUserSid().Value;

    internal static SecurityIdentifier GetUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User ?? throw new InvalidOperationException("Kullanıcı SID'i alınamadı.");
    }

    /// <summary><c>PDM.Desktop.{SID}.{SessionId}</c></summary>
    public static string DefaultPipeName()
    {
        using var process = Process.GetCurrentProcess();
        return $"PDM.Desktop.{CurrentUserSid()}.{process.SessionId}";
    }

    /// <summary>Geçerli kullanıcıya özel mutex adı (<c>Local\</c> oturum kapsamlıdır).</summary>
    public static string DefaultMutexName() => $@"Local\PDM.Desktop.{CurrentUserSid()}";

    /// <summary>Eski sürümün (BoltFetch) tek örnek mutex adı; yalnız eski sürüm çakışmasını denetlemek için.</summary>
    public static string LegacyMutexName() => $@"Local\{Pdm.Migration.LegacyNames.DataDirectory}.Desktop.{CurrentUserSid()}";
}

/// <summary>
/// Tek örnek pipe sunucusu. Yalnız geçerli kullanıcıya izin verir (NETWORK reddedilir), ilk örnek bayrağıyla çömelmeyi önler;
/// bağlantılar sırayla işlenir, bağlantı başına okuma zaman aşımı vardır, kötü mesajdan sonra dinlemeye devam eder.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SingleInstancePipeServer : IAsyncDisposable
{
    public static readonly TimeSpan DefaultReadTimeout = TimeSpan.FromSeconds(2);

    private readonly string _pipeName;
    private readonly Func<CommandLineRequest, bool> _handler;
    private readonly TimeSpan _readTimeout;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private NamedPipeServerStream? _current;
    private Task? _loop;

    /// <param name="handler">Doğrulanmış isteği alır; true = kabul. Hızlı dönmeli (UI iş parçacığına kuyruklayıp).</param>
    public SingleInstancePipeServer(string pipeName, Func<CommandLineRequest, bool> handler, TimeSpan? readTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentNullException.ThrowIfNull(handler);
        _pipeName = pipeName;
        _handler = handler;
        _readTimeout = readTimeout ?? DefaultReadTimeout;
    }

    /// <summary>İlk örneği oluşturur (ad başkasındaysa <see cref="IOException"/>/<see cref="UnauthorizedAccessException"/>) ve dinlemeye başlar.</summary>
    public void Start()
    {
        if (_loop is not null)
        {
            throw new InvalidOperationException("Sunucu zaten başlatıldı.");
        }

        var first = CreateInstance(first: true);
        lock (_gate)
        {
            _current = first;
        }

        _loop = Task.Run(() => RunAsync(first));
    }

    private NamedPipeServerStream CreateInstance(bool first)
    {
        var options = PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        return NamedPipeServerStreamAcl.Create(
            _pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, options, 0, 0, CreateSecurity());
    }

    internal static PipeSecurity CreateSecurity()
    {
        var security = new PipeSecurity();
        var user = SingleInstancePipe.GetUserSid();
        // CurrentUserOnly + PipeSecurity birlikte kullanılamaz (ArgumentException); sahip açıkça kullanıcı yapılır ki
        // istemcinin CurrentUserOnly sahip denetimi yükseltilmiş (admin) süreçte de geçsin.
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    /// <summary>Test için: dinleyen canlı örneğin DACL'i.</summary>
    internal PipeSecurity GetLiveSecurity()
    {
        lock (_gate)
        {
            return (_current ?? throw new InvalidOperationException("Sunucu çalışmıyor.")).GetAccessControl();
        }
    }

    private async Task RunAsync(NamedPipeServerStream pipe)
    {
        var token = _cts.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    try
                    {
                        await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                    }
                    catch (IOException)
                    {
                        // bağlanır bağlanmaz düşen istemci; aynı örnek yeniden bağlanabilir olmayabilir → yenisini kur
                        Swap(ref pipe, CreateInstance(first: false));
                        continue;
                    }

                    // Dinleyen yeni örnek önce kurulur: aradaki boşlukta ad çömelmeye açık kalmaz.
                    var next = CreateInstance(first: false);
                    var served = pipe;
                    lock (_gate)
                    {
                        _current = next;
                    }

                    // Atama ServeAsync'ten önce: kapanışta/hatada dinleyen örnek dış finally'de atılır.
                    pipe = next;
                    try
                    {
                        await ServeAsync(served, token).ConfigureAwait(false);
                    }
                    finally
                    {
                        await served.DisposeAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (!token.IsCancellationRequested && ex is not OutOfMemoryException)
                {
                    // Beklenmeyen hata sunucuyu öldürmemeli (aksi halde oturumun geri kalanında --add ulaşılamaz olur).
                    pipe = await RecoverAsync(pipe, token).ConfigureAwait(false);
                }
            }
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            // kapanış
        }
        finally
        {
            lock (_gate)
            {
                _current = null;
            }

            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Taze bir dinleyen örnek kurana dek (kısa beklemelerle) dener; eskisini atar.</summary>
    private async Task<NamedPipeServerStream> RecoverAsync(NamedPipeServerStream broken, CancellationToken token)
    {
        while (true)
        {
            try
            {
                var fresh = CreateInstance(first: false);
                Swap(ref broken, fresh);
                return fresh;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200), token).ConfigureAwait(false);
            }
        }
    }

    private void Swap(ref NamedPipeServerStream pipe, NamedPipeServerStream replacement)
    {
        var old = pipe;
        lock (_gate)
        {
            _current = replacement;
        }

        pipe = replacement;
        old.Dispose();
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        var accepted = false;
        var drain = true;
        using (var read = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            read.CancelAfter(_readTimeout);
            try
            {
                var request = await IpcProtocol.ReadMessageAsync(pipe, read.Token).ConfigureAwait(false);
                try
                {
                    accepted = _handler(request);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    accepted = false; // işleyici hatası = red; sunucu devam eder
                }
            }
            catch (IpcProtocolException)
            {
                drain = false; // gövdesi okunmamış olabilir; istemciyi bekleme
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                drain = false; // sessiz istemci: zaman aşımı → red
            }
            catch (IOException)
            {
                return; // istemci düştü
            }
        }

        using var write = CancellationTokenSource.CreateLinkedTokenSource(token);
        write.CancelAfter(_readTimeout);
        try
        {
            await pipe.WriteAsync(new[] { accepted ? IpcProtocol.Accepted : IpcProtocol.Rejected }, write.Token).ConfigureAwait(false);
            await pipe.FlushAsync(write.Token).ConfigureAwait(false);
            if (drain)
            {
                // İstemci yanıtı okuyup kapatana dek bekle (erken Dispose okunmamış yanıtı atabilir).
                await pipe.ReadAsync(new byte[1], write.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException || (ex is OperationCanceledException && !token.IsCancellationRequested))
        {
            // yanıt yazılamadı / istemci kapanmadı: sunucu devam eder
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // beklenen
            }
        }

        _cts.Dispose();
    }
}

public enum PipeSendResult
{
    /// <summary>Sunucu mesajı kabul etti.</summary>
    Accepted,

    /// <summary>Sunucu mesajı reddetti (geçersiz/işlenemedi).</summary>
    Rejected,

    /// <summary>Süre içinde dinleyen sunucu bulunamadı.</summary>
    NotListening,

    /// <summary>Bağlantı/G-Ç hatası ya da sunucu geçerli kullanıcıya ait değil.</summary>
    Error,
}

/// <summary>Tek örnek pipe istemcisi (<see cref="PipeOptions.CurrentUserOnly"/>: sunucu sahibi aynı kullanıcı olmalı).</summary>
[SupportedOSPlatform("windows")]
public static class SingleInstancePipeClient
{
    /// <summary>Adlandırılmış pipe var mı: bağlanmadan, bir sunucu örneğini tüketmeden (WaitNamedPipe; meşgul de "var" sayılır).</summary>
    public static bool PipeExists(string pipeName)
    {
        const int ErrorFileNotFound = 2;
        if (NativeMethods.WaitNamedPipe(@"\\.\pipe\" + pipeName, 1))
        {
            return true;
        }

        return Marshal.GetLastPInvokeError() != ErrorFileNotFound;
    }

    /// <param name="onConnected">Bağlanınca sunucu süreç kimliğiyle çağrılır (ör. AllowSetForegroundWindow).</param>
    public static async Task<PipeSendResult> SendAsync(
        string pipeName, CommandLineRequest request, TimeSpan connectTimeout, Action<int>? onConnected = null, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await client.ConnectAsync(connectTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return PipeSendResult.NotListening;
            }

            if (onConnected is not null && TryGetServerProcessId(client.SafePipeHandle, out var pid))
            {
                onConnected(pid);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await IpcProtocol.WriteMessageAsync(client, request, timeout.Token).ConfigureAwait(false);
            var reply = new byte[1];
            return await client.ReadAsync(reply, timeout.Token).ConfigureAwait(false) == 1 && reply[0] == IpcProtocol.Accepted
                ? PipeSendResult.Accepted
                : PipeSendResult.Rejected;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return PipeSendResult.Error;
        }
    }

    private static bool TryGetServerProcessId(SafePipeHandle handle, out int pid)
    {
        pid = 0;
        if (!NativeMethods.GetNamedPipeServerProcessId(handle, out var raw))
        {
            return false;
        }

        pid = (int)raw;
        return true;
    }
}

internal static partial class NativeMethods
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    [LibraryImport("kernel32.dll", EntryPoint = "WaitNamedPipeW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool WaitNamedPipe(string name, uint timeoutMilliseconds);
}
