using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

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

public sealed class AddPathColdProbe : IDisposable
{
    private const int PipePollIntervalMs = 1;
    private const int DesktopPollIntervalMs = 2;
    private const int FileNotFound = 2;
    private const int PipeBusy = 231;
    private const int WaitTimeout = 121;
    private const uint HighResolutionTimer = 0x00000002;
    private const uint TimerModifyAndSynchronize = 0x00100002;

    private readonly string desktopExe;
    private readonly string pipeName;
    private readonly int sessionId;
    private readonly Thread pipeWorker;
    private readonly Thread desktopWorker;
    private readonly CountdownEvent ready = new CountdownEvent(2);
    private long lastProcPoll;
    private long lastPipePoll;
    private string error;
    private volatile bool stopping;

    // Read the observations after Dispose joins the worker.
    public int DesktopPid { get; private set; }
    public long ProcTick { get; private set; }
    public long PipeTick { get; private set; }
    public long WindowTick { get; private set; }
    public long ProcPollMaxTicks { get; private set; }
    public long PipePollMaxTicks { get; private set; }
    public long PipeDetectionGapTicks { get; private set; }
    public string Error { get { return error; } }

    public AddPathColdProbe(string desktopExe, string pipeName, int sessionId)
    {
        this.desktopExe = desktopExe;
        this.pipeName = pipeName;
        this.sessionId = sessionId;
        // Keep process enumeration and window lookup off the pipe polling thread.
        pipeWorker = StartProbe("pipe", PipePollIntervalMs, SamplePipe, () => PipeTick != 0, () => PipeTick != 0);
        desktopWorker = StartProbe("desktop", DesktopPollIntervalMs, SampleDesktop, () => ProcTick != 0, () => WindowTick != 0);
        ready.Wait();
        if (error == null) return;
        Dispose();
        throw new InvalidOperationException(error);
    }

    private Thread StartProbe(string name, int intervalMs, Action sample, Func<bool> observed, Func<bool> complete)
    {
        var worker = new Thread(() =>
        {
            bool signalled = false;
            try
            {
                using (var timer = CreateWaitableTimerEx(IntPtr.Zero, null, HighResolutionTimer, TimerModifyAndSynchronize))
                {
                    if (timer.IsInvalid)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the cold probe timer.");
                    WaitForPoll(timer, intervalMs);
                    sample();
                    if (observed())
                        throw new InvalidOperationException("Already present before the cold trial.");
                    signalled = true;
                    ready.Signal();
                    while (!stopping && !complete())
                    {
                        WaitForPoll(timer, intervalMs);
                        if (!stopping) sample();
                    }
                }
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref error, name + ": " + ex.Message, null);
            }
            finally
            {
                if (!signalled) ready.Signal();
            }
        }) { IsBackground = true, Name = "AddPath cold " + name };
        worker.Start();
        return worker;
    }

    private static void WaitForPoll(SafeWaitHandle timer, int intervalMs)
    {
        long dueTime = -intervalMs * 10000L; // Relative time in 100 ns units.
        if (!SetWaitableTimer(timer, ref dueTime, 0, IntPtr.Zero, IntPtr.Zero, false)
            || WaitForSingleObject(timer, 1000) != 0)
            throw new InvalidOperationException("Cold probe timer did not fire.");
    }

    private void SamplePipe()
    {
        // WaitNamedPipe does not connect. A busy pipe still counts as present.
        bool listening = WaitNamedPipe(pipeName, 1);
        int probeError = listening ? 0 : Marshal.GetLastWin32Error();
        long tick = Stopwatch.GetTimestamp();
        long gap = lastPipePoll == 0 ? 0 : tick - lastPipePoll;
        PipePollMaxTicks = Math.Max(PipePollMaxTicks, gap);
        if (listening || probeError == WaitTimeout || probeError == PipeBusy)
        {
            PipeDetectionGapTicks = gap;
            PipeTick = tick;
        }
        else if (probeError != FileNotFound) throw new Win32Exception(probeError, "Could not probe " + pipeName);
        lastPipePoll = tick;
    }

    private void SampleDesktop()
    {
        if (ProcTick == 0)
        {
            Process[] candidates = Process.GetProcessesByName("BoltFetch");
            long tick = Stopwatch.GetTimestamp();
            if (lastProcPoll != 0) ProcPollMaxTicks = Math.Max(ProcPollMaxTicks, tick - lastProcPoll);
            lastProcPoll = tick;
            try
            {
                foreach (Process candidate in candidates)
                {
                    try
                    {
                        if (candidate.SessionId != sessionId) continue;
                        ProcessModule module = candidate.MainModule;
                        if (module == null || !String.Equals(module.FileName, desktopExe, StringComparison.OrdinalIgnoreCase))
                            continue;
                        DesktopPid = candidate.Id;
                        ProcTick = tick;
                        break;
                    }
                    catch (InvalidOperationException) { } // Process exited during enumeration.
                    catch (Win32Exception) { } // Exited or inaccessible process.
                }
            }
            finally
            {
                foreach (Process candidate in candidates) candidate.Dispose();
            }
        }

        if (DesktopPid != 0 && WindowTick == 0)
        {
            var text = new StringBuilder(128);
            EnumWindows(delegate (IntPtr hwnd, IntPtr unused)
            {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid != DesktopPid) return true;
                GetWindowText(hwnd, text, text.Capacity);
                if (!String.Equals(text.ToString(), "BoltFetch", StringComparison.Ordinal)) return true;
                GetClassName(hwnd, text, text.Capacity);
                if (!text.ToString().StartsWith("HwndWrapper", StringComparison.Ordinal)) return true;
                WindowTick = Stopwatch.GetTimestamp();
                return false;
            }, IntPtr.Zero);
        }
    }

    public void Dispose()
    {
        stopping = true;
        pipeWorker.Join();
        desktopWorker.Join();
        ready.Dispose();
    }

    private delegate bool EnumWindowCallback(IntPtr hwnd, IntPtr parameter);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WaitNamedPipe(string name, uint timeout);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeWaitHandle CreateWaitableTimerEx(IntPtr attributes, string name, uint flags, uint access);

    [DllImport("kernel32.dll")]
    private static extern bool SetWaitableTimer(SafeWaitHandle handle, ref long dueTime, int period,
        IntPtr callback, IntPtr argument, bool resume);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint timeout);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int capacity);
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
