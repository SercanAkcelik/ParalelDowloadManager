using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class AddPathClock
{
    public static readonly long Origin = Stopwatch.GetTimestamp();
}

public sealed class AddPathServer : IDisposable
{
    public const int Size = 16384;
    private readonly byte[] body = new byte[Size];
    private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
    private readonly Thread worker;
    private readonly object gate = new object();
    private string path;
    private long firstTick;
    private string firstMethod;
    private volatile bool stopping;
    public int Port { get; private set; }

    public AddPathServer()
    {
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        worker = new Thread(Serve) { IsBackground = true, Name = "AddPath HTTP" };
        worker.Start();
    }

    public static double Milliseconds(long tick)
    {
        return (tick - AddPathClock.Origin) * 1000.0 / Stopwatch.Frequency;
    }

    public void Arm(string target)
    {
        lock (gate)
        {
            path = target;
            firstTick = 0;
            firstMethod = null;
        }
    }

    public long FirstTick { get { lock (gate) { return firstTick; } } }
    public string FirstMethod { get { lock (gate) { return firstMethod; } } }

    private void Serve()
    {
        while (!stopping)
        {
            try
            {
                using (TcpClient client = listener.AcceptTcpClient())
                {
                    client.ReceiveTimeout = 2000;
                    client.SendTimeout = 2000;
                    client.NoDelay = true;
                    ServeRequest(client.GetStream());
                }
            }
            catch (SocketException) { if (stopping) return; }
            catch (IOException) { } // An HTTP client can close without reading the body.
        }
    }

    private void ServeRequest(NetworkStream stream)
    {
        using (var reader = new StreamReader(stream, Encoding.ASCII))
        {
            string line = reader.ReadLine();
            if (line == null) return;
            string[] request = line.Split(' ');
            string range = null;
            int headerCount = 0;
            while (!String.IsNullOrEmpty(line = reader.ReadLine()))
            {
                if (++headerCount > 64 || line.Length > 8192) return;
                if (line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase))
                    range = line.Substring(13).Trim();
            }
            if (line == null || request.Length != 3) return;
            long arrival = Stopwatch.GetTimestamp();
            bool head = request[0] == "HEAD";
            bool known;
            lock (gate)
            {
                known = request[1] == path && (head || request[0] == "GET");
                if (known && firstTick == 0)
                {
                    firstMethod = request[0];
                    firstTick = arrival;
                }
            }

            int start = 0, end = Size - 1;
            string status = known ? "200 OK" : "404 Not Found";
            string extra = known ? "Accept-Ranges: bytes\r\n" : "";
            if (known && !head && range != null)
            {
                string[] bounds = range.Split('-');
                if (bounds.Length == 2 && Int32.TryParse(bounds[0], out start)
                    && start >= 0 && start < Size
                    && (bounds[1].Length == 0 || Int32.TryParse(bounds[1], out end))
                    && end >= start)
                {
                    end = Math.Min(end, Size - 1);
                    status = "206 Partial Content";
                    extra += String.Format(CultureInfo.InvariantCulture,
                        "Content-Range: bytes {0}-{1}/{2}\r\n", start, end, Size);
                }
                else
                {
                    status = "416 Range Not Satisfiable";
                    extra += "Content-Range: bytes */" + Size + "\r\n";
                    known = false;
                }
            }
            int length = known ? end - start + 1 : 0;
            byte[] headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + status
                + "\r\nContent-Type: application/octet-stream\r\nContent-Length: " + length
                + "\r\nConnection: close\r\nCache-Control: no-store\r\n" + extra + "\r\n");
            stream.Write(headers, 0, headers.Length);
            if (!head && length > 0) stream.Write(body, start, length);
        }
    }

    public void Dispose()
    {
        stopping = true;
        listener.Stop();
        worker.Join(2500);
    }
}

public sealed class AddPathProcess
{
    private long exitTick;
    private long replyTick;
    public Process Process { get; private set; }
    public long SpawnTick { get; private set; }
    public long StartedTick { get; private set; }
    public long SendTick { get; private set; }
    public long ExitTick { get { return Interlocked.Read(ref exitTick); } }
    public long ReplyTick { get { return Interlocked.Read(ref replyTick); } }
    public Task<string> Reply { get; private set; }
    public Task<string> ErrorText { get; private set; }

    public void Start(ProcessStartInfo info)
    {
        Process = new Process { StartInfo = info, EnableRaisingEvents = true };
        Process.Exited += delegate { Interlocked.Exchange(ref exitTick, Stopwatch.GetTimestamp()); };
        Encoding previousInput = null;
        bool swapped = false;
        if (info.RedirectStandardInput)
        {
            // .NET Framework writes a UTF-8 BOM into redirected stdin when Console.InputEncoding is UTF-8 with a preamble.
            try
            {
                previousInput = Console.InputEncoding;
                Console.InputEncoding = new UTF8Encoding(false);
                swapped = true;
            }
            catch (IOException) { }
        }
        try
        {
            SpawnTick = Stopwatch.GetTimestamp();
            Process.Start();
            StartedTick = Stopwatch.GetTimestamp();
        }
        finally
        {
            if (swapped)
            {
                try { Console.InputEncoding = previousInput; }
                catch (IOException) { }
            }
        }
    }

    public void Redirect(byte[] frame)
    {
        ErrorText = Process.StandardError.ReadToEndAsync();
        if (!Process.StartInfo.RedirectStandardInput)
        {
            Process.StandardOutput.ReadToEndAsync();
            return;
        }
        if (frame != null)
        {
            Reply = ReadReply(Process.StandardOutput.BaseStream);
            SendTick = Stopwatch.GetTimestamp();
            Stream input = Process.StandardInput.BaseStream;
            input.Write(frame, 0, frame.Length);
            input.Flush();
        }
        Process.StandardInput.Close();
    }

    public static byte[] EncodeFrame(string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        byte[] frame = new byte[4 + bytes.Length];
        Buffer.BlockCopy(BitConverter.GetBytes(bytes.Length), 0, frame, 0, 4);
        Buffer.BlockCopy(bytes, 0, frame, 4, bytes.Length);
        return frame;
    }

    private async Task<string> ReadReply(Stream output)
    {
        byte[] prefix = new byte[4];
        await ReadExactly(output, prefix).ConfigureAwait(false);
        int length = BitConverter.ToInt32(prefix, 0);
        if (length <= 0 || length > 65536) throw new InvalidDataException("Invalid native response length.");
        byte[] bytes = new byte[length];
        await ReadExactly(output, bytes).ConfigureAwait(false);
        Interlocked.Exchange(ref replyTick, Stopwatch.GetTimestamp());
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    private static async Task ReadExactly(Stream stream, byte[] buffer)
    {
        for (int offset = 0; offset < buffer.Length;)
        {
            int n = await stream.ReadAsync(buffer, offset, buffer.Length - offset).ConfigureAwait(false);
            if (n == 0) throw new EndOfStreamException("Incomplete native response.");
            offset += n;
        }
    }
}
