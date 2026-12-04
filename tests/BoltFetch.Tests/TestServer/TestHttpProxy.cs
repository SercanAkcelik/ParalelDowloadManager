using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace BoltFetch.Tests.TestServer;

/// <summary>
/// Testler için minimal yerel HTTP proxy (TcpListener): mutlak-biçimli GET isteklerini hedefe ve CONNECT tünellerini
/// bayt bayt aktarır. İsteğe bağlı Basic proxy kimlik doğrulaması (407) ister. Gerçek internete çıkmaz.
/// </summary>
public sealed class TestHttpProxy : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly string? _requiredBasic;
    private readonly ConcurrentQueue<string> _requestLines = new();
    private readonly ConcurrentQueue<string> _authHeaders = new();
    private readonly Task _acceptLoop;
    private int _authenticatedRequests;

    private TestHttpProxy(TcpListener listener, string? requiredBasic)
    {
        _listener = listener;
        _requiredBasic = requiredBasic;
        Address = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public Uri Address { get; }

    /// <summary>Kimlik doğrulamasını geçip aktarılan istek sayısı (CONNECT dahil).</summary>
    public int ForwardedRequests => Volatile.Read(ref _authenticatedRequests);

    /// <summary>Aktarılan isteklerin ilk satırları ("GET http://... HTTP/1.1", "CONNECT host:port HTTP/1.1").</summary>
    public IReadOnlyCollection<string> RequestLines => _requestLines.ToArray();

    /// <summary>Alınan Proxy-Authorization başlık değerleri.</summary>
    public IReadOnlyCollection<string> AuthorizationHeaders => _authHeaders.ToArray();

    /// <param name="requiredCredentials">"kullanıcı:parola" verilirse Basic kimlik doğrulaması zorunlu (407 + yeniden deneme).</param>
    public static TestHttpProxy Start(string? requiredCredentials = null)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var basic = requiredCredentials is null ? null : "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(requiredCredentials));
        return new TestHttpProxy(listener, basic);
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        _listener.Stop();
        try
        {
            await _acceptLoop;
        }
        catch (Exception)
        {
            // dinleyici kapandı
        }

        _cts.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            while (true)
            {
                var (head, extra) = await ReadHeadAsync(stream);
                if (head is null)
                {
                    return;
                }

                var text = Encoding.ASCII.GetString(head);
                var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                var first = lines[0];
                string? auth = null;
                foreach (var line in lines.Skip(1))
                {
                    if (line.StartsWith("Proxy-Authorization:", StringComparison.OrdinalIgnoreCase))
                    {
                        auth = line["Proxy-Authorization:".Length..].Trim();
                        _authHeaders.Enqueue(auth);
                    }
                }

                if (_requiredBasic is not null && !string.Equals(auth, _requiredBasic, StringComparison.Ordinal))
                {
                    var denied = "HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic realm=\"test\"\r\nContent-Length: 0\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(denied));
                    continue; // istemci kimlik bilgisiyle aynı bağlantıda yeniden dener
                }

                Interlocked.Increment(ref _authenticatedRequests);
                _requestLines.Enqueue(first);
                var parts = first.Split(' ');
                if (parts[0] == "CONNECT")
                {
                    var hostPort = parts[1].Split(':');
                    using var upstream = new TcpClient();
                    await upstream.ConnectAsync(hostPort[0], int.Parse(hostPort[1]));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n"));
                    await PipeAsync(stream, upstream.GetStream(), extra);
                }
                else
                {
                    var target = new Uri(parts[1]);
                    using var upstream = new TcpClient();
                    await upstream.ConnectAsync(target.Host, target.Port);
                    var up = upstream.GetStream();
                    await up.WriteAsync(head);
                    if (extra.Length > 0)
                    {
                        await up.WriteAsync(extra);
                    }

                    await PipeAsync(stream, up, []);
                }

                return;
            }
        }
        catch (Exception)
        {
            // bağlantı koptu; test proxy'si için yeterli
        }
    }

    private static async Task PipeAsync(NetworkStream client, NetworkStream upstream, byte[] pending)
    {
        if (pending.Length > 0)
        {
            await upstream.WriteAsync(pending);
        }

        var toUpstream = client.CopyToAsync(upstream);
        var toClient = upstream.CopyToAsync(client);
        await Task.WhenAny(toUpstream, toClient);
    }

    private static async Task<(byte[]? Head, byte[] Extra)> ReadHeadAsync(NetworkStream stream)
    {
        var buffer = new List<byte>(512);
        var one = new byte[1];
        while (true)
        {
            var n = await stream.ReadAsync(one);
            if (n == 0)
            {
                return (null, []);
            }

            buffer.Add(one[0]);
            var c = buffer.Count;
            if (c >= 4 && buffer[c - 4] == '\r' && buffer[c - 3] == '\n' && buffer[c - 2] == '\r' && buffer[c - 1] == '\n')
            {
                return ([.. buffer], []);
            }
        }
    }
}
