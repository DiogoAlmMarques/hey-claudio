using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Threading;
using System.Windows.Forms;

// Live 16 kHz mono audio from a named Windows input, as an endless stream for the recognizer.
class MicStream : Stream
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct Caps { public ushort Mid, Pid; public uint Ver; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public uint Formats; public ushort Channels, Reserved; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Fmt { public ushort Tag, Channels; public uint Rate, BytesPerSec; public ushort Align, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Hdr { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

    [DllImport("winmm.dll")] static extern int waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetDevCapsW(IntPtr id, out Caps c, int size);
    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, int id, ref Fmt f, IntPtr evt, IntPtr inst, int flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);

    const int Chunk = 3200; // 100 ms
    readonly Queue<byte[]> queue = new Queue<byte[]>();
    readonly Action<string> log;
    readonly Queue<byte[]> recent = new Queue<byte[]>(); int quiet = 100;
    byte[] current; int pos;
    volatile string device; volatile bool closed, reopen;
    public volatile bool Muted;
    public static bool Raw;
    readonly AutoResetEvent resume = new AutoResetEvent(false);
    public void Mute(bool m) { Muted = m; if (!m) resume.Set(); }
    public volatile int Peak;

    public MicStream(string name, Action<string> logger)
    {
        device = name; log = logger;
        var t = new Thread(Capture); t.IsBackground = true; t.Priority = ThreadPriority.Highest; t.Start();
    }

    public void Use(string name) { device = name; reopen = true; }

    public static List<string> Names()
    {
        var list = new List<string>();
        for (int i = 0; i < waveInGetNumDevs(); i++)
        {
            Caps c;
            if (waveInGetDevCapsW((IntPtr)i, out c, Marshal.SizeOf(typeof(Caps))) == 0) list.Add(c.Name);
        }
        return list;
    }

    public static string FakeFile;
    public volatile int Reads;
    void Capture()
    {
        if (FakeFile != null)
        {
            byte[] all = File.ReadAllBytes(FakeFile);
            for (int i = 44; i + Chunk <= all.Length; i += Chunk) { var c = new byte[Chunk]; Buffer.BlockCopy(all, i, c, 0, Chunk); Push(c); Thread.Sleep(100); }
            for (int i = 0; i < 20; i++) { Push(new byte[Chunk]); Thread.Sleep(100); }
            log("Live test finished, bytes read by recognizer: " + Reads);
            Environment.Exit(0);
        }
        string lastProblem = null;
        while (!closed)
        {
            recent.Clear(); quiet = 100;
            if (!Raw) lock (queue) { for (int i = 0; i < 15; i++) queue.Enqueue(new byte[Chunk]); Monitor.Pulse(queue); }
            if (Muted) { resume.WaitOne(); continue; }
            reopen = false;
            string name = device;
            int id = name == "" ? -1 : Names().FindIndex(n => n.StartsWith(name, StringComparison.OrdinalIgnoreCase));
            string problem = id < 0 && name != "" ? "Input not found: " + name : Record(id, name);
            if (problem != null && problem != lastProblem) log(problem);
            lastProblem = problem;
            if (problem != null) for (int i = 0; i < 50 && !reopen && !closed; i++) Thread.Sleep(100);
        }
    }

    string Record(int id, string name)
    {
        var f = new Fmt { Tag = 1, Channels = 1, Rate = 16000, BytesPerSec = 32000, Align = 2, Bits = 16 };
        int size = Marshal.SizeOf(typeof(Hdr));
        var evt = new AutoResetEvent(false);
        IntPtr h;
        int err = waveInOpen(out h, id, ref f, evt.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000);
        if (err != 0) return "Could not open " + name + " (error " + err + ")";
        var hdrs = new IntPtr[8];
        for (int i = 0; i < hdrs.Length; i++)
        {
            hdrs[i] = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(new Hdr { Data = Marshal.AllocHGlobal(Chunk), Length = Chunk }, hdrs[i], false);
            waveInPrepareHeader(h, hdrs[i], size);
            waveInAddBuffer(h, hdrs[i], size);
        }
        waveInStart(h);
        log("Listening on " + (name == "" ? "the default microphone" : name));
        string problem = null;
        int next = 0;
        while (!closed && !reopen && !Muted && problem == null)
        {
            if (!evt.WaitOne(3000)) { problem = "No audio arriving from " + name; break; }
            while (true)
            {
                var hd = (Hdr)Marshal.PtrToStructure(hdrs[next], typeof(Hdr));
                if ((hd.Flags & 1) == 0) break;
                var data = new byte[hd.Recorded];
                Marshal.Copy(hd.Data, data, 0, data.Length);
                Push(data);
                if (waveInAddBuffer(h, hdrs[next], size) != 0) { problem = "Lost " + name; break; }
                next = (next + 1) % hdrs.Length;
            }
        }
        waveInReset(h);
        foreach (IntPtr p in hdrs)
        {
            var hd = (Hdr)Marshal.PtrToStructure(p, typeof(Hdr));
            waveInUnprepareHeader(h, p, size);
            Marshal.FreeHGlobal(hd.Data);
            Marshal.FreeHGlobal(p);
        }
        waveInClose(h);
        return problem;
    }

    void Push(byte[] d)
    {
        int peak = 0;
        for (int i = 0; i + 1 < d.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(d, i)));
        if (peak > Peak) Peak = peak;
        if (Muted || d.Length == 0) return;
        // Only wake the recognizer for sound: keep 0.4 s from before it starts and 1.5 s after it ends.
        if (Raw || peak >= 150) quiet = 0; else quiet++;
        if (quiet > 15) { recent.Enqueue(d); if (recent.Count > 4) recent.Dequeue(); return; }
        lock (queue)
        {
            while (recent.Count > 0) queue.Enqueue(recent.Dequeue());
            queue.Enqueue(d);
            while (queue.Count > 100) queue.Dequeue();
            Monitor.Pulse(queue);
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int done = 0;
        while (done < count && !closed)
        {
            if (current == null || pos >= current.Length)
            {
                lock (queue)
                {
                    while (queue.Count == 0 && !closed) Monitor.Wait(queue, 5000);
                    if (closed) return done;
                    current = queue.Dequeue(); pos = 0;
                }
            }
            int n = Math.Min(count - done, current.Length - pos);
            Buffer.BlockCopy(current, pos, buffer, offset + done, n);
            pos += n; done += n; Reads += n;
        }
        return done;
    }

    protected override void Dispose(bool d) { closed = true; base.Dispose(d); }
    public override bool CanRead { get { return true; } }
    public override bool CanSeek { get { return false; } }
    public override bool CanWrite { get { return false; } }
    public override long Length { get { return -1; } }
    public override long Position { get { return 0; } set { } }
    public override long Seek(long o, SeekOrigin s) { return 0; }
    public override void SetLength(long v) { }
    public override void Write(byte[] b, int o, int c) { }
    public override void Flush() { }
}

static partial class HeyClaudio
{
    static readonly string MicPath = Path.Combine(Dir, "mic.txt");
    static MicStream mic;

    static string MicName()
    {
        string s = File.Exists(MicPath) ? File.ReadAllText(MicPath).Trim() : "";
        return s; // empty means the Windows default input
    }

    static ToolStripMenuItem MicMenu()
    {
        var menu = new ToolStripMenuItem("Microphone");
        foreach (string name in MicStream.Names())
        {
            string n = name;
            var item = new ToolStripMenuItem(n) { Checked = MicName() != "" && n.StartsWith(MicName(), StringComparison.OrdinalIgnoreCase) };
            item.Click += delegate
            {
                File.WriteAllText(MicPath, n);
                if (mic != null) mic.Use(n);
                foreach (ToolStripMenuItem m in menu.DropDownItems) m.Checked = m == item;
            };
            menu.DropDownItems.Add(item);
        }
        return menu;
    }

    // --record <seconds> <file.wav>
    static int RecordTo(int seconds, string file)
    {
        MicStream.Raw = true;
        var m = new MicStream(MicName(), Log);
        var data = new byte[seconds * 32000];
        int got = m.Read(data, 0, data.Length);
        using (var w = new BinaryWriter(File.Create(file)))
        {
            w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + got); w.Write("WAVEfmt ".ToCharArray());
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(got); w.Write(data, 0, got);
        }
        Log("Recorded " + seconds + "s, loudest sample " + m.Peak + " of 32767");
        return 0;
    }

    // --score <file.wav>: what the recognizer hears in a recording
    static int Score(string file)
    {
        var lines = new List<string>();
        using (SpeechRecognitionEngine e = MakeEngine())
        {
            e.SetInputToWaveFile(file);
            var done = new ManualResetEvent(false);
            e.SpeechRecognized += delegate(object s, SpeechRecognizedEventArgs a) { lines.Add(a.Result.Audio.AudioPosition.TotalSeconds.ToString("0.0") + "s " + a.Result.Grammar.Name + " '" + a.Result.Text + "' " + a.Result.Confidence.ToString("0.00")); };
            e.SpeechRecognitionRejected += delegate(object s, SpeechRecognitionRejectedEventArgs a)
            {
                string alt = a.Result.Alternates.Count > 0 ? a.Result.Alternates[0].Text + " " + a.Result.Alternates[0].Confidence.ToString("0.00") : "none";
                lines.Add(a.Result.Audio.AudioPosition.TotalSeconds.ToString("0.0") + "s rejected, best guess: " + alt);
            };
            e.RecognizeCompleted += delegate { done.Set(); };
            e.RecognizeAsync(RecognizeMode.Multiple);
            done.WaitOne(60000);
        }
        File.WriteAllLines(Path.Combine(Dir, "score.txt"), lines.ToArray());
        return 0;
    }
}
