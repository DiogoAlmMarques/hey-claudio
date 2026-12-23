using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

// Says "Hey Claudio" -> opens one Claude chat in the desktop app and presses its voice button.
// Speech is matched on this PC by the built-in Windows recognizer. Audio is only saved when run with --record, and is never sent.
static partial class HeyClaudio
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string LogPath = Path.Combine(Dir, "log.txt");
    static readonly string ChatPath = Path.Combine(Dir, "chat.txt");
    static readonly string LevelPath = Path.Combine(Dir, "sensitivity.txt");

    // Similar-sounding phrases that must NOT start a call.
    static readonly string[] Decoys = { "hey", "hey audio", "the audio", "hey radio", "hey buddy", "hey you", "okay", "hello", "cloud", "in the cloud", "loud", "how", "now", "out loud", "a lot", "allowed" };
    static readonly string[] LevelNames = { "Strict", "Normal", "Easy" };
    static readonly float[] LevelValues = { 0.85f, 0.70f, 0.50f };

    static SpeechRecognitionEngine engine;
    static NotifyIcon tray;
    static int level = 1;
    static int busy;
    static bool paused;
    static DateTime lastCall = DateTime.MinValue;

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--test") return SelfTest(); if (args.Length > 2 && args[0] == "--record") return RecordTo(int.Parse(args[1]), args[2]); if (args.Length > 1 && args[0] == "--score") return Score(args[1]);
        if (args.Length > 0 && args[0] == "--call") { Topic to = args.Length > 1 ? FindTopic(args[1]) : null; if (args.Length > 1 && to == null) { Log("Unknown topic: " + args[1]); return 1; } string r = StartCall(to); Log(r); return r.StartsWith("OK") ? 0 : 1; }

        if (args.Length > 0 && args[0] == "--status") { bool on = CallActive(); Thread.Sleep(1500); on = on || CallActive(); Log(on ? "Status: in a call" : "Status: no call"); return on ? 0 : 1; }
        if (args.Length > 1 && args[0] == "--live") { MicStream.FakeFile = args[1]; BuildTray(); StartListening(); Application.Run(); return 0; }
        bool first;
        using (var mutex = new Mutex(true, "HeyClaudio.SingleInstance", out first))
        {
            if (!first) return 0;
            Application.EnableVisualStyles();
            int n;
            if (File.Exists(LevelPath) && int.TryParse(File.ReadAllText(LevelPath).Trim(), out n) && n >= 0 && n < 3) level = n;
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
            BuildTray();
            StartListening();
            Application.Run();
            tray.Visible = false;
        }
        return 0;
    }

    static SpeechRecognitionEngine MakeEngine()
    {
        var culture = new System.Globalization.CultureInfo("en-US");
        var e = new SpeechRecognitionEngine(culture);
        e.MaxAlternates = 1; e.LoadGrammar(WakeGrammar(true)); e.LoadGrammar(WakeGrammar(false)); e.LoadGrammar(BackGrammar());
        e.LoadGrammar(MakeGrammar("decoy", Decoys, culture));
        return e;
    }

    static Grammar MakeGrammar(string name, string[] phrases, System.Globalization.CultureInfo culture)
    {
        var b = new GrammarBuilder(new Choices(phrases));
        b.Culture = culture;
        return new Grammar(b) { Name = name };
    }

    static void StartListening()
    {
        try
        {
            engine = MakeEngine();
            mic = new MicStream(MicName(), Log); engine.SetInputToAudioStream(mic, new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
            engine.SpeechRecognized += OnSpeech;
            engine.SpeechRecognitionRejected += delegate { Log("Heard speech, no match"); };
            engine.RecognizeCompleted += delegate(object s, RecognizeCompletedEventArgs a) { Log("Recognizer stopped: " + (a.Error == null ? "no error" : a.Error.Message) + ", end of stream " + a.InputStreamEnded); };
            engine.RecognizeAsync(RecognizeMode.Multiple);

            Tip("Listening for \"Hey Claudio\"");
        }
        catch (Exception ex)
        {
            Log("Could not start listening: " + ex.Message);
            Tip("Can't use the microphone. Check the default input in Windows, then restart this app.");
        }
    }

    static void OnSpeech(object s, SpeechRecognizedEventArgs e)
    {
        bool back = e.Result.Grammar.Name == "back";
        if (paused || !(back || e.Result.Grammar.Name == "wake" || (level == 2 && e.Result.Grammar.Name == "name"))) { if (!paused) Log("Heard " + (e.Result.Grammar.Name == "name" ? "Claudio without hey " : "a different phrase ") + e.Result.Confidence.ToString("0.00")); return; }
        bool ok = e.Result.Confidence >= LevelValues[level];
        // Only near-matches of the wake phrase are logged, never other speech.
        Log("Wake phrase score " + e.Result.Confidence.ToString("0.00") + (ok ? " -> accepted" : " -> too low, ignored"));
        if (ok && (DateTime.Now - lastCall).TotalSeconds > 15) Trigger(!back);
    }

    static void Trigger(bool onlyIfNoCall = false)
    {
        if (MicStream.FakeFile != null) { Log("(live test: would start the call)"); return; }
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        lastCall = DateTime.Now;
        
        var t = new Thread(delegate()
        {
            string r;
            try
            {
                if (onlyIfNoCall && CallActive())
                {
                    Log("Already in a call, so staying in that chat");
                    lastCall = DateTime.MinValue;
                    busy = 0;
                    return;
                }
                r = StartCall(null);
            } catch (Exception ex) { r = "Failed: " + ex.Message; }
            Log(r);
            if (!r.StartsWith("OK")) { lastCall = DateTime.MinValue; Tip(r); }
            busy = 0;
        });
        t.IsBackground = true;
        t.Start();
    }

    static string StartCall(Topic topic)
    {
        string id = topic != null ? topic.Id : File.ReadAllText(ChatPath).Trim();
        Guid g;
        if (!Guid.TryParse(id, out g)) return "Failed: chat.txt has no valid chat ID";
        bool warm = Process.GetProcessesByName("claude").Length > 0;
        Process.Start("claude://claude.ai/chat/" + id);
        DateTime until = DateTime.Now.AddSeconds(warm ? 8 : 25);
        while (DateTime.Now < until)
        {
            Thread.Sleep(500);
            foreach (Process p in Process.GetProcessesByName("claude"))
            {
                try
                {
                    if (p.MainWindowHandle == IntPtr.Zero) continue;
                    AutomationElement win = AutomationElement.FromHandle(p.MainWindowHandle);
                    if (!ShowsChat(win, id)) continue;
                    AutomationElement b = win.FindFirst(TreeScope.Descendants, new AndCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                        new PropertyCondition(AutomationElement.IsEnabledProperty, true),
                        new OrCondition(
                            new PropertyCondition(AutomationElement.NameProperty, "Use voice mode"),
                            new PropertyCondition(AutomationElement.NameProperty, "Talk with Claude"))));
                    if (b == null) continue;
                    ((InvokePattern)b.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                    return "OK: voice button pressed" + (topic == null ? "" : " in " + topic.Name);
                }
                catch (ElementNotAvailableException) { }
                catch (InvalidOperationException) { }
                finally { p.Dispose(); }
            }
        }
        return "Couldn't find the voice button. Claude may still be answering, or a call may already be on.";
    }

    // During a call, Claude shows a microphone button. Talk that merely sounds like the wake phrase must not end it.
    static bool CallActive()
    {
        foreach (Process p in Process.GetProcessesByName("claude"))
        {
            try
            {
                if (p.MainWindowHandle == IntPtr.Zero) continue;
                if (AutomationElement.FromHandle(p.MainWindowHandle).FindFirst(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new OrCondition(
                        new PropertyCondition(AutomationElement.NameProperty, "Turn off microphone"),
                        new PropertyCondition(AutomationElement.NameProperty, "Turn on microphone")))) != null) return true;
            }
            catch (ElementNotAvailableException) { }
            catch (InvalidOperationException) { }
            finally { p.Dispose(); }
        }
        return false;
    }

    // Never press the button in some other chat: the page address must be ours.
    static bool ShowsChat(AutomationElement win, string id)
    {
        foreach (AutomationElement d in win.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)))
        {
            object v;
            if (d.TryGetCurrentPattern(ValuePattern.Pattern, out v) &&
                ((ValuePattern)v).Current.Value.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        return false;
    }

    static void BuildTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Start a call now", null, delegate { Trigger(); });
        var pause = new ToolStripMenuItem("Pause listening") { CheckOnClick = true };
        pause.CheckedChanged += delegate
        {
            paused = pause.Checked;
            if (mic != null) mic.Mute(paused);

        };
        menu.Items.Add(pause);
        var sens = new ToolStripMenuItem("Sensitivity");
        for (int i = 0; i < 3; i++)
        {
            int n = i;
            var item = new ToolStripMenuItem(LevelNames[i]) { Checked = i == level };
            item.Click += delegate
            {
                level = n;
                File.WriteAllText(LevelPath, n.ToString());
                foreach (ToolStripMenuItem m in sens.DropDownItems) m.Checked = m == item;
            };
            sens.DropDownItems.Add(item);
        }
        menu.Items.Add(sens); menu.Items.Add(MicMenu());
        var boot = new ToolStripMenuItem("Start with Windows") { CheckOnClick = true };
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) boot.Checked = k != null && k.GetValue("HeyClaudio") != null;
        boot.CheckedChanged += delegate
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (boot.Checked) k.SetValue("HeyClaudio", "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue("HeyClaudio", false);
            }
        };
        menu.Items.Add(boot);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, delegate { Application.Exit(); });
        tray = new NotifyIcon { Icon = MakeIcon(), Text = "Hey Claudio", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += delegate { Trigger(); };
    }

    static Icon MakeIcon()
    {
        using (var bmp = new Bitmap(32, 32))
        {
            using (Graphics gr = Graphics.FromImage(bmp))
            {
                gr.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                gr.FillEllipse(Brushes.SeaGreen, 1, 1, 30, 30);
                int[] h = { 8, 16, 22, 12 };
                for (int i = 0; i < 4; i++) gr.FillRectangle(Brushes.White, 7 + i * 5, 16 - h[i] / 2, 3, h[i]);
            }
            return Icon.FromHandle(bmp.GetHicon());
        }
    }

    static void Tip(string text)
    {
        if (tray != null) tray.ShowBalloonTip(5000, "Hey Claudio", text, ToolTipIcon.None);
    }

    static void Log(string text)
    {
        try
        {
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 200000) File.Delete(LogPath);
            File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine);
        }
        catch (IOException) { }
    }

    // Feeds synthetic speech through the same grammars, without using the microphone.
    static int SelfTest()
    {
        string[] say = { "Hey Claudio", "Hey Claudio!", "Hey, Claudio", "hey claude", "hey claudia", "hey cloud",
            "turn the audio down", "I was reading a book yesterday", "hey buddy how are you", "okay let's go", "what's on the radio", "go back to Claudio", "go back to the assistant", "go back to the menu", "back to Claude", "back to Claudio", "take me back to Claude", "return to the assistant", "switch back to Claudio", "back to the main chat", "back to work", "I will be back tomorrow", "take me to the shop" };
        var lines = new List<string>();
        using (var tts = new SpeechSynthesizer())
        {
            foreach (InstalledVoice voice in tts.GetInstalledVoices())
            {
                if (!voice.Enabled) continue;
                tts.SelectVoice(voice.VoiceInfo.Name);
                foreach (string text in say)
                {
                    using (var ms = new MemoryStream())
                    {
                        tts.SetOutputToWaveStream(ms);
                        tts.Speak(text);
                        tts.SetOutputToNull();
                        ms.Position = 0;
                        using (SpeechRecognitionEngine e = MakeEngine())
                        {
                            e.SetInputToWaveStream(ms);
                            RecognitionResult r = e.Recognize();
                            lines.Add(voice.VoiceInfo.Culture.Name + " | " + text + " => " + (r == null ? "nothing" :
                                r.Grammar.Name + " '" + r.Text + "' " + r.Confidence.ToString("0.00")));
                        }
                    }
                }
            }
        }
        File.WriteAllLines(Path.Combine(Dir, "test.txt"), lines.ToArray());
        return 0;
    }
}
