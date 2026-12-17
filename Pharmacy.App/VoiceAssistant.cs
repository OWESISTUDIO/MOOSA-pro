using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pharmacy.Core;

namespace Pharmacy.App
{
    // ============================================================
    // Voice Assistant — Jarvis/Skydive tarz (FAISAL): Voice mode
    // on karen, Urdu/Roman Urdu mein bolen, kaam screen par
    // hota dikhe jese koi keyboard/mouse chala raha ho.
    //
    // Awaaz -> text ke do offline raaste (internet kabhi nahi,
    // kharcha kabhi nahi):
    //  1. Whisper (behtareen Urdu): exe ke sath "voice" folder
    //     mein whisper-cli.exe + ggml model ho to mic ki
    //     recording usi se Urdu mein text banti hai. FULLY AUTOMATIC: bolen, chup hon, khud samajh
    //     kar kaam karega, phir dobara sunega.
    //  2. Windows ki apni speech recognition (har Windows mein
    //     hoti hai): lagataar sunti hai. Urdu recognizer
    //     installed ho to wahi, warna default (aam tor par
    //     English) — panel par saaf likha ayega konsa chal
    //     raha hai, jhooti tasalli nahi.
    // Teesra raasta hamesha hai: panel mein likh kar Enter —
    // wohi commands, wohi kaam (shor wali dukaan ke liye).
    //
    // Hifazat: ghalat dawai bill par kabhi nahi — naam qareeb
    // qareeb hon to panel par choice ayegi. Delete/Logout par
    // confirmation, kam confidence par Print/Save se pehle
    // poochha jayega. Saved bill undo se nahi hatega (purana
    // usool waisa hi).
    // ============================================================
    public class VoiceAssistant
    {
        private readonly MainWindow _main;
        private Border _panel;
        private TextBlock _status, _heard, _result, _engineLabel;
        private StackPanel _choices;
        private TextBox _typed;
        private Button _micBtn;
        private volatile bool _on;
        // TurnOn par preflight ke baad tay hota hai ke Whisper
        // chalega ya Windows speech (files adhoori hon to
        // Whisper chala kar crash/error nahi karwana).
        private volatile bool _useWhisper;
        private SpeechRecognitionEngine _recognizer;
        // Windows recognizer ke events background thread par
        // ate hain. OFF/ON jaldi ho to purane recognizer ka
        // event nayi session mein command na chala de —
        // generation + pehchan dono check hote hain.
        private volatile int _recognizerGen;
        private DateTime _lastRejectedLog = DateTime.MinValue;
        private volatile bool _autoListen;
        private Thread _listenThread;
        // Listen state (gen/autoListen/thread) UI thread aur
        // sunne wale thread dono badalte hain. Lock ke baghair
        // purana thread "give up" par _autoListen=false kar
        // sakta tha bilkul usi lamhe jab UI nayi session shuru
        // kar chuka ho — nayi session sunna band kar deti aur
        // panel jhoot bolta "sun raha hoon". Saari state
        // tabdeeli is lock ke andar hoti hai.
        private readonly object _listenGate = new object();
        // Whisper prompt ka snapshot, UI thread par banta hai.
        // Pehle sunne wala thread prompt ke liye seedha DB
        // (party naam) parhta tha jabke screen bhi wohi ek
        // SQLite connection istemal karti hai — do thread ek
        // connection par = crash/kharabi ka wohi khaandan jis
        // se mic wala 0xc0000005 aya tha. Ab background thread
        // sirf ye tayyar string parhta hai, DB kabhi nahi.
        private volatile string _promptContext;
        // Har Start/Stop par generation badal jata hai. Log
        // (2026-12-17) mein Voice OFF ke foran baad ON karne par
        // purana thread Whisper mein tha aur naya thread mic
        // khol baitha — do thread ek sath mic/Whisper chala
        // rahe thay, ek ko buffer mile hi nahi. Ab purani
        // generation wala thread natija phenk kar band ho jata
        // hai, aur naya thread purane ke khatam honay ka
        // intezaar karke hi mic kholta hai.
        private volatile int _listenGen;
        private VoiceCommand _pendingCmd;
        private List<VoiceMatch> _pendingChoices;
        // Choice ke baad baqi commands (kai dawaiyan ek
        // jumle mein hon to baqi gum na hon).
        private List<VoiceCommand> _pendingQueue;
        private double _pendingConfidence;
        // Context (FAISAL 2026-12-17): print party ki wajah se
        // ruka ho to agla jumla party ka naam hai, dawai nahi.
        // Naam miltay hi ruka hua print/save khud chalega.
        private volatile bool _expectParty;
        private volatile int _resumeAfterParty; // 0 none 1 print 2 save
        private volatile bool _askPrintAfterMedicine;

        public VoiceAssistant(MainWindow main)
        {
            _main = main;
            BuildPanel();
        }

        public bool IsOn { get { return _on; } }
        public Border Panel { get { return _panel; } }

        private string VoiceDir
        {
            get
            {
                return Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "voice");
            }
        }

        private string WhisperExe
        {
            get
            {
                string p = Path.Combine(VoiceDir, "whisper-cli.exe");
                if (File.Exists(p)) return p;
                p = Path.Combine(VoiceDir, "main.exe");
                return File.Exists(p) ? p : null;
            }
        }

        private string WhisperModel
        {
            get
            {
                try
                {
                    if (!Directory.Exists(VoiceDir)) return null;
                    string best = null; long bestSize = 0;
                    foreach (var f in Directory.GetFiles(VoiceDir, "ggml*.bin"))
                    {
                        long size = new FileInfo(f).Length;
                        if (size > bestSize) { bestSize = size; best = f; }
                    }
                    return best;
                }
                catch { return null; }
            }
        }

        // whisper-cli ko ye files voice folder mein chahiyein.
        // Ek bhi na ho to Windows "MSVCP140.dll was not found"
        // wala system error deta hai aur Whisper band ho jata
        // hai (FAISAL ke PC par yahi hua tha) — is liye chalane
        // se pehle sab check karen, kami ho to saaf bata kar
        // Windows speech par chale jayen, crash kabhi nahi.
        private static readonly string[] WhisperDlls =
        {
            "whisper.dll", "ggml.dll", "ggml-base.dll", "ggml-cpu.dll",
            "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll",
            "vcomp140.dll"
        };

        // null = sab theek, Whisper chal sakta hai. Warna wajah
        // (panel + voice.log dono ke liye).
        private string WhisperProblem()
        {
            if (!Environment.Is64BitOperatingSystem)
                return "ye Windows 32-bit hai, Whisper 64-bit mangta hai";
            if (!Directory.Exists(VoiceDir))
                return "voice folder hi nahi hai (" + VoiceDir + ")";
            if (WhisperExe == null)
                return "whisper-cli.exe voice folder mein nahi hai";
            string model = WhisperModel;
            if (model == null)
                return "Whisper model (ggml*.bin) voice folder mein nahi hai";
            if (new FileInfo(model).Length < 1024 * 1024)
                return "Whisper model adhoora hai (" +
                       Path.GetFileName(model) + ", sirf " +
                       new FileInfo(model).Length + " bytes)";
            var missing = new List<string>();
            foreach (var dll in WhisperDlls)
            {
                string p = Path.Combine(VoiceDir, dll);
                if (!File.Exists(p) || new FileInfo(p).Length == 0)
                    missing.Add(dll);
            }
            if (missing.Count > 0)
                return "ye files voice folder mein nahi hain: " +
                       string.Join(", ", missing.ToArray());
            return null;
        }

        // Voice on hotay hi folder ki poori list log mein —
        // masla aye to log se hi pata chal jaye kia hai, kia nahi.
        private void LogVoiceFolder()
        {
            try
            {
                VoiceLog.Write("voice folder: " + VoiceDir);
                if (!Directory.Exists(VoiceDir))
                {
                    VoiceLog.Write("voice folder mojood nahi");
                    return;
                }
                foreach (var f in Directory.GetFiles(VoiceDir))
                    VoiceLog.Write("  " + Path.GetFileName(f) + "  " +
                                   new FileInfo(f).Length + " bytes");
            }
            catch (Exception ex) { VoiceLog.Write("voice folder list", ex); }
        }

        private void BuildPanel()
        {
            _status = Ui.T("Voice band hai", 15, true, Ui.White);
            _engineLabel = Ui.T("", 11.5, false, Ui.OnTealMuted, true);
            _heard = Ui.T("", 14, false, Ui.White, true);
            _result = Ui.T(
                "Misal: “Wholesale bill banao” · “Panadol 2 dabba " +
                "12 percent aur 2 percent discount” · “Rate 250 kar do” · " +
                "“Print karo”", 12.5, false, Ui.OnTealMuted, true);
            _choices = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };

            _micBtn = Ui.Btn("🎙  Bolen", "PrimaryBtn");
            _micBtn.MinHeight = 40;
            _micBtn.Padding = new Thickness(16, 6, 16, 7);
            _micBtn.Click += delegate { MicClicked(); };

            var closeBtn = Ui.Btn("Band Karen", "GhostBtn");
            closeBtn.MinHeight = 40;
            closeBtn.Margin = new Thickness(8, 0, 0, 0);
            closeBtn.Click += delegate { TurnOff(); };

            // FAISAL: "logs banao taake pata chale ke kia error
            // aaya" — ek click par voice.log khul jaye, wahi
            // file bhejni hai jab bhi voice ka masla aye.
            var logBtn = Ui.Btn("Log kholen", "GhostBtn");
            logBtn.MinHeight = 40;
            logBtn.Margin = new Thickness(8, 0, 0, 0);
            logBtn.ToolTip = "Voice ki log file kholen — error ki " +
                "tafseel ismein hoti hai";
            logBtn.Click += delegate { OpenVoiceLog(); };

            _typed = Ui.Input("", 14.5);
            _typed.MinHeight = 40;
            _typed.ToolTip = "Bolne ki jagah yahan likh kar Enter dabayen — wohi kaam hoga";
            _typed.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    string text = _typed.Text.Trim();
                    _typed.Text = "";
                    if (text.Length > 0) Execute(text, 1.0);
                    e.Handled = true;
                }
            };
            var typedLabel = Ui.T("Ya likhen:", 12.5, true, Ui.OnTealMuted);
            typedLabel.Margin = new Thickness(0, 8, 0, 3);

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition
                { Width = GridLength.Auto });
            var title = Ui.T("🎙  Voice Assistant", 16, true, Ui.White);
            head.Children.Add(title);
            _status.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(_status, 1);
            head.Children.Add(_status);

            var btnRow = Ui.Row(_micBtn, closeBtn, logBtn);
            btnRow.Margin = new Thickness(0, 8, 0, 0);

            var body = Ui.Col(head, _engineLabel, _heard, _result,
                              _choices, typedLabel, _typed, btnRow);
            _panel = new Border
            {
                Background = Ui.Teal800,
                BorderBrush = Ui.Teal500,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16, 12, 16, 14),
                Width = 520,
                MaxWidth = 560,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(16, 0, 0, 16),
                Visibility = Visibility.Collapsed,
                Child = body
            };
        }

        public void Toggle()
        {
            if (_on) TurnOff(); else TurnOn();
        }

        private void OpenVoiceLog()
        {
            try
            {
                VoiceLog.Write("log panel se khola gaya");
                if (File.Exists(VoiceLog.LogPath))
                    Process.Start("notepad.exe",
                        "\"" + VoiceLog.LogPath + "\"");
                else
                    Process.Start("explorer.exe",
                        "\"" + Path.GetDirectoryName(VoiceLog.LogPath) + "\"");
            }
            catch (Exception ex)
            {
                VoiceLog.Write("log kholna", ex);
                _result.Text = "Log nahi khula. File yahan hai: " +
                               VoiceLog.LogPath;
            }
        }

        // Sunne wala thread UI ko yahin se chhoota hai. Window
        // band ho rahi ho (logout/close) to Dispatcher par
        // BeginInvoke exception deta hai aur wohi poore
        // software ko crash kar deta tha — ab har UI kaam is
        // hifazat se guzrega, crash kabhi nahi.
        // true = kaam UI queue mein gaya. false par caller
        // intezaar na kare (warna sunne wala thread atka rahe).
        private bool SafeUi(Action action)
        {
            try
            {
                var d = _main.Dispatcher;
                if (d == null || d.HasShutdownStarted ||
                    d.HasShutdownFinished) return false;
                d.BeginInvoke(new Action(delegate
                {
                    try { action(); }
                    catch (Exception ex)
                    {
                        VoiceLog.Write("voice UI kaam", ex);
                        Ui.LogError(ex);
                    }
                }));
                return true;
            }
            catch (Exception ex)
            {
                VoiceLog.Write("voice SafeUi", ex);
                return false;
            }
        }

        public void TurnOn()
        {
            // Pehle se on ho to doosra recognizer/thread na
            // khule — do sunne wale ek mic par takrate hain.
            if (_on) { _panel.Visibility = Visibility.Visible; return; }
            _on = true;
            _promptContext = null;
            _panel.Visibility = Visibility.Visible;
            VoiceLog.Write("=== Voice ON ===");
            LogVoiceFolder();
            string problem = null;
            try { problem = WhisperProblem(); }
            catch (Exception ex)
            {
                VoiceLog.Write("Whisper preflight", ex);
                problem = ex.Message;
            }
            _useWhisper = problem == null;
            if (_useWhisper)
            {
                VoiceLog.Write("engine: Whisper, exe=" + WhisperExe +
                               ", model=" + WhisperModel);
                _engineLabel.Text = "Engine: Whisper (offline Urdu) — " +
                    Path.GetFileName(WhisperModel) +
                    ". Fully automatic: bas bolen, chup honay par khud " +
                    "samajh kar kaam karega, phir dobara sunega.";
                _status.Text = "● Sun raha hoon — bolen";
                _micBtn.Content = "🎙  Sun raha hai…";
                StartAutoListen();
            }
            else
            {
                // Whisper nahi chal sakta to usay chala kar
                // system error/crash nahi karwana — wajah saaf
                // bata kar Windows speech par chale jayen.
                VoiceLog.Write("engine: Windows speech (Whisper nahi: " +
                               problem + ")");
                _engineLabel.Text =
                    "Engine: Windows speech (offline). Whisper nahi " +
                    "chal sakta: " + problem +
                    ". Tafseel ke liye “Log kholen” dabayen.";
                _micBtn.Content = "🎙  Sun raha hai…";
                StartWindowsRecognizer();
            }
            _typed.Focus();
        }

        public void TurnOff()
        {
            if (_on) VoiceLog.Write("=== Voice OFF ===");
            lock (_listenGate)
            {
                _on = false;
                _useWhisper = false;
                Interlocked.Increment(ref _listenGen);
                _autoListen = false;
            }
            _promptContext = null;
            StopWindowsRecognizer();
            _panel.Visibility = Visibility.Collapsed;
            _pendingCmd = null;
            _pendingChoices = null;
            _pendingQueue = null;
            _expectParty = false;
            _resumeAfterParty = 0;
            _askPrintAfterMedicine = false;
            _choices.Children.Clear();
        }

        private void ClearContext()
        {
            _expectParty = false;
            _resumeAfterParty = 0;
            _askPrintAfterMedicine = false;
        }

        // ---------- Windows speech (lagataar sunna) ----------
        private void StartWindowsRecognizer()
        {
            // Purana recognizer pehle band — do recognizer ek
            // mic par kabhi nahi.
            StopWindowsRecognizer();
            int gen = Interlocked.Increment(ref _recognizerGen);
            SpeechRecognitionEngine rec = null;
            try
            {
                RecognizerInfo urdu = null, any = null;
                foreach (var info in SpeechRecognitionEngine.InstalledRecognizers())
                {
                    if (any == null) any = info;
                    if (info.Culture != null &&
                        info.Culture.TwoLetterISOLanguageName == "ur")
                        urdu = info;
                }
                if (any == null)
                {
                    VoiceLog.Write("Windows speech: koi recognizer " +
                                   "installed nahi");
                    _status.Text = "● Mic recognizer nahi mila";
                    _result.Text = "Is Windows mein speech recognition " +
                        "installed nahi hai. Neeche likh kar Enter dabayen — " +
                        "wohhi kaam hoga. Urdu ke liye Whisper model rakhen.";
                    return;
                }
                var chosen = urdu ?? any;
                rec = new SpeechRecognitionEngine(chosen);
                rec.LoadGrammar(new DictationGrammar());
                rec.SetInputToDefaultAudioDevice();
                rec.SpeechRecognized += delegate(object sender,
                    SpeechRecognizedEventArgs e)
                {
                    try
                    {
                        // Purani session ka event nayi session
                        // mein command na chalaye.
                        if (!_on || _useWhisper || gen != _recognizerGen ||
                            !object.ReferenceEquals(sender, rec) ||
                            e.Result == null) return;
                        string text = e.Result.Text;
                        double conf = e.Result.Confidence;
                        VoiceLog.Write("Windows speech suna: \"" + text +
                            "\" confidence " +
                            conf.ToString("0.00", CultureInfo.InvariantCulture));
                        SafeUi(delegate
                        {
                            if (!_on || gen != _recognizerGen) return;
                            if (conf < 0.30)
                            {
                                _heard.Text = "Suna: “" + text + "” (saaf nahi)";
                                _result.Text = "Awaaz saaf nahi aayi — dobara bolen, " +
                                    "mic ke qareeb se.";
                                return;
                            }
                            Execute(text, conf);
                        });
                    }
                    catch (Exception ex)
                    { VoiceLog.Write("Windows speech event", ex); }
                };
                rec.SpeechRecognitionRejected += delegate(object sender,
                    SpeechRecognitionRejectedEventArgs e)
                {
                    // Shor mein ye event baar baar ata hai —
                    // har dafa log likhne se log bhar jata hai.
                    // 30 second mein ek dafa kaafi hai.
                    if (gen != _recognizerGen) return;
                    var now = DateTime.UtcNow;
                    if ((now - _lastRejectedLog).TotalSeconds < 30) return;
                    _lastRejectedLog = now;
                    VoiceLog.Write("Windows speech: awaaz reject ho gayi" +
                        (e.Result != null ? " (\"" + e.Result.Text + "\")" : ""));
                };
                _recognizer = rec;
                rec.RecognizeAsync(RecognizeMode.Multiple);
                VoiceLog.Write("Windows speech chal raha hai: " +
                               chosen.Culture.DisplayName);
                _status.Text = "● Sun raha hoon";
                _engineLabel.Text = "Engine: Windows speech (offline) — " +
                    chosen.Culture.DisplayName +
                    (urdu == null
                        ? ". Urdu recognizer installed nahi; English/Roman " +
                          "alfaz zyada saaf samjhega. Behtareen Urdu ke liye " +
                          "Whisper model voice folder mein rakhen."
                        : ". Urdu mein bolen.");
            }
            catch (Exception ex)
            {
                VoiceLog.Write("Windows speech shuru karna", ex);
                // Adhoora bana recognizer peeche na rahe.
                if (object.ReferenceEquals(_recognizer, rec))
                    _recognizer = null;
                if (rec != null)
                {
                    try { rec.RecognizeAsyncCancel(); } catch { }
                    try { rec.Dispose(); } catch { }
                }
                _status.Text = "● Mic nahi khula";
                _result.Text = "Mic/speech shuru nahi hua: " + ex.Message +
                    " Neeche likh kar Enter dabayen — wohi kaam hoga.";
            }
        }

        private void StopWindowsRecognizer()
        {
            Interlocked.Increment(ref _recognizerGen);
            var rec = _recognizer;
            _recognizer = null;
            if (rec == null) return;
            try { rec.RecognizeAsyncCancel(); }
            catch (Exception ex) { VoiceLog.Write("recognizer cancel", ex); }
            try { rec.Dispose(); }
            catch (Exception ex) { VoiceLog.Write("recognizer dispose", ex); }
        }

        // ---------- Whisper: FULLY AUTOMATIC sunna ----------
        // Voice on = lagataar sunta hai. Bolna shuru karen to
        // recording, ~2.2 second chup hon to khud ruk kar
        // Whisper se Urdu text, command chalegi, phir dobara
        // sunna shuru. Button dabana nahi parta (Jarvis tarz).
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct WaveFormatEx
        {
            public short wFormatTag, nChannels;
            public int nSamplesPerSec, nAvgBytesPerSec;
            public short nBlockAlign, wBitsPerSample, cbSize;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHdr
        {
            public IntPtr lpData;
            public int dwBufferLength, dwBytesRecorded;
            public IntPtr dwUser;
            public int dwFlags, dwLoops;
            public IntPtr lpNext, reserved;
        }
        // fmt bhi unmanaged pointer hai (CaptureUtterance dekhen)
        // — driver ko diya gaya koi bhi pointer managed memory
        // ki taraf ishara na kare, GC move wala masla dobara na aye.
        [DllImport("winmm.dll")] private static extern int waveInOpen(
            out IntPtr h, int device, IntPtr fmt,
            IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(
            IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(
            IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveInGetNumDevs();
        [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(
            IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr h);

        private void MicClicked()
        {
            if (!_useWhisper)
            {
                _status.Text = _recognizer != null
                    ? "● Sun raha hoon — bolen"
                    : "● Mic recognizer nahi mila";
                return;
            }
            // Button = pause/resume. Aam tor par dabana nahi parta.
            if (_autoListen)
            {
                lock (_listenGate)
                {
                    Interlocked.Increment(ref _listenGen);
                    _autoListen = false;
                }
                _status.Text = "● Ruka hua hai";
                _micBtn.Content = "🎙  Dobara sunen";
            }
            else if (_on)
            {
                _status.Text = "● Sun raha hoon — bolen";
                _micBtn.Content = "🎙  Sun raha hai…";
                StartAutoListen();
            }
        }

        private void StartAutoListen()
        {
            int gen;
            lock (_listenGate)
            {
                if (_autoListen || !_on) return;
                _autoListen = true;
                gen = Interlocked.Increment(ref _listenGen);
                Thread prev = _listenThread;
                _listenThread = new Thread(new ThreadStart(delegate
                { AutoListenLoop(gen, prev); }));
                _listenThread.IsBackground = true;
                _listenThread.Name = "MOOSApro Voice Listen";
                _listenThread.Start();
            }
            VoiceLog.Write("sunne wala thread shuru (gen " + gen + ")");
        }

        // Sunne wala thread rukay to _autoListen sirf tab saaf
        // ho jab yehi generation abhi chal rahi ho — nayi
        // session ki state purana thread kabhi na chhede.
        private bool StopListeningIfCurrent(int gen)
        {
            lock (_listenGate)
            {
                if (gen != _listenGen) return false;
                _autoListen = false;
                return true;
            }
        }

        private bool ListenAlive(int gen)
        {
            return _on && _autoListen && gen == _listenGen;
        }

        private void SetStatus(string text, int gen)
        {
            SafeUi(delegate
            { if (ListenAlive(gen)) _status.Text = text; });
        }

        // Command UI par chala kar uske khatam honay ka
        // intezaar karen, phir hi dobara sunen. Pehle sirf
        // 400ms ruk kar mic dobara khul jata tha: agli baat
        // ka Whisper purane context (party/choice) par chal
        // sakta tha, aur modal confirmation khula ho to
        // boli hui baat baad mein achanak chal jati thi.
        // Session beech mein band/badli ho to intezaar chor
        // den — queued action khud bhi gen check karke
        // purana natija phenk dega.
        private void SafeUiAndWait(Action action, int gen)
        {
            using (var done = new ManualResetEventSlim(false))
            {
                if (!SafeUi(delegate
                {
                    try { if (ListenAlive(gen)) action(); }
                    finally { done.Set(); }
                })) return;
                while (!done.Wait(200))
                    if (!ListenAlive(gen)) return;
            }
        }

        private void AutoListenLoop(int gen, Thread prev)
        {
            // Is thread ki koi bhi exception bahar na jaye —
            // background thread ki unhandled exception poore
            // software ko crash kar deti hai (FAISAL: "crash kar
            // raha hai software"). Jo bhi ho, log + panel message.
            try
            {
                // Purana thread (masalan Whisper mein atka) khatam
                // ho tab hi mic kholen — do capture ek sath kabhi
                // nahi. Purani generation ka natija istemal nahi hoga.
                if (prev != null && prev != Thread.CurrentThread &&
                    prev.IsAlive)
                {
                    VoiceLog.Write("purane voice thread ke khatam " +
                                   "honay ka intezaar (gen " + gen + ")");
                    prev.Join();
                }
                int micFails = 0;
                while (ListenAlive(gen))
                {
                    string wav = null;
                    try { wav = CaptureUtterance(gen); micFails = 0; }
                    catch (Exception ex)
                    {
                        // Session band/badli ho chuki ho to ye
                        // purani session ka error hai — nayi
                        // session ki screen par na likho.
                        if (!ListenAlive(gen)) break;
                        // Ek dafa mic atak jaye to khud dobara koshish —
                        // khamoshi se band ho jana hi "koi response nahi"
                        // wala masla tha. Teen dafa fail ho to saaf batao.
                        micFails++;
                        bool giveUp = micFails >= 3;
                        VoiceLog.Write("mic capture fail (" + micFails +
                                       "/3)", ex);
                        string msg = ex.Message;
                        SafeUi(delegate
                        {
                            if (!ListenAlive(gen)) return;
                            _result.Text = "Mic nahi khula: " + msg +
                                (giveUp
                                    ? " Neeche likh kar Enter dabayen — wohi kaam hoga."
                                    : " Dobara koshish kar raha hoon…");
                            _status.Text = giveUp
                                ? "● Mic masla" : "● Mic dobara khol raha hoon…";
                            if (giveUp)
                                _micBtn.Content = "🎙  Dobara sunen";
                        });
                        if (giveUp)
                        {
                            StopListeningIfCurrent(gen);
                            return;
                        }
                        Thread.Sleep(1000);
                        continue;
                    }
                    if (wav == null) continue;   // khamoshi / ruka hua
                    // Voice OFF/pause recording ke doran hua ho
                    // to purani baat Whisper par bhi na chalao
                    // (log mein OFF ke baad Whisper chala tha).
                    if (!ListenAlive(gen))
                    {
                        try { File.Delete(wav); } catch { }
                        break;
                    }
                    // Feedback (FAISAL: "koi feedback nahi suna,
                    // minute baad samajh aya"): baat khatam hotay
                    // hi chhoti beep + panel par waqt ginna shuru,
                    // taake pata chale awaaz mil gayi hai aur
                    // software samajh raha hai, atka nahi.
                    BeepAsync(880, 70);
                    SetStatus("● Awaaz mil gayi — samajh raha hoon…", gen);
                    string text = null, error = null;
                    var whisperDone = new ManualResetEventSlim(false);
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        var t0 = DateTime.UtcNow;
                        while (!whisperDone.Wait(1000))
                            SetStatus("● Samajh raha hoon… " +
                                (int)(DateTime.UtcNow - t0).TotalSeconds +
                                " second", gen);
                    });
                    try { text = RunWhisper(wav); }
                    catch (Exception ex)
                    {
                        error = ex.Message;
                        VoiceLog.Write("Whisper chalana", ex);
                    }
                    finally { whisperDone.Set(); }
                    try { File.Delete(wav); } catch { }
                    if (!ListenAlive(gen)) break;
                    string heardText = text, errText = error;
                    SafeUiAndWait(delegate
                    {
                        if (errText != null)
                            _result.Text = "Whisper nahi chala: " + errText +
                                " Tafseel ke liye “Log kholen” dabayen.";
                        else if (!string.IsNullOrWhiteSpace(heardText))
                            Execute(heardText.Trim(), 0.9);
                        else
                        {
                            // Khali transcript par khamoshi nahi — user ko
                            // pata chale ke suna, magar saaf nahi aya.
                            _heard.Text = "Suna: (saaf nahi)";
                            _result.Text = "Awaaz saaf nahi aayi — mic ke " +
                                "qareeb se dobara bolen.";
                        }
                        if (ListenAlive(gen))
                        {
                            _status.Text = "● Sun raha hoon — bolen";
                            _micBtn.Content = "🎙  Sun raha hai…";
                        }
                    }, gen);
                    // Kaam ho gaya ki beep — mic dobara khulne se
                    // pehle, taake beep recording mein na jaye.
                    if (ListenAlive(gen))
                    {
                        try
                        {
                            Beep(errText != null ||
                                 string.IsNullOrWhiteSpace(heardText)
                                 ? 440u : 660u, 60);
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                VoiceLog.Write("sunne wala thread band ho gaya", ex);
                Ui.LogError(ex);
                // Pehle _autoListen saaf karke phir ListenAlive
                // check hota tha — hamesha false, message kabhi
                // dikhta hi nahi tha (khamoshi wala masla).
                bool wasCurrent = StopListeningIfCurrent(gen);
                if (wasCurrent && _on)
                    SafeUi(delegate
                    {
                        if (!_on || _autoListen) return;
                        _status.Text = "● Voice ruk gaya";
                        _result.Text = "Voice mein masla aa gaya — software " +
                            "band nahi hoga. “Log kholen” se tafseel dekhen, " +
                            "ya neeche likh kar Enter dabayen.";
                        _micBtn.Content = "🎙  Dobara sunen";
                    });
            }
            VoiceLog.Write("sunne wala thread khatam (gen " + gen + ")");
        }

        [DllImport("kernel32.dll")]
        private static extern bool Beep(uint freq, uint durMs);
        private static void BeepAsync(uint freq, uint durMs)
        {
            // Mic band honay ke baad hi bulayen warna beep
            // recording mein chali jayegi.
            ThreadPool.QueueUserWorkItem(delegate
            { try { Beep(freq, durMs); } catch { } });
        }

        // Ek baat record karen: awaaz aye to shuru, 2.2s
        // khamoshi par khatam. Khamoshi hi rahe to null.
        private string CaptureUtterance(int gen)
        {
            var fmt = new WaveFormatEx
            {
                wFormatTag = 1, nChannels = 1, nSamplesPerSec = 16000,
                nAvgBytesPerSec = 32000, nBlockAlign = 2,
                wBitsPerSample = 16, cbSize = 0
            };
            // Format bhi unmanaged memory mein — driver ko
            // diya gaya har pointer GC ke move se mehfooz ho.
            // waveInOpen format ko usi waqt parh leta hai,
            // is liye khulne ke baad ye memory free ho sakti hai.
            IntPtr fmtMem = Marshal.AllocHGlobal(
                Marshal.SizeOf(typeof(WaveFormatEx)));
            IntPtr h;
            int rc;
            try
            {
                Marshal.StructureToPtr(fmt, fmtMem, false);
                rc = waveInOpen(out h, -1, fmtMem, IntPtr.Zero,
                                IntPtr.Zero, 0);
            }
            finally { Marshal.FreeHGlobal(fmtMem); }
            if (rc != 0)
                throw new InvalidOperationException(
                    "mic nahi khula (waveInOpen error " + rc + ")" +
                    (rc == 2 ? " — koi mic nahi mila" :
                     rc == 4 ? " — mic kisi aur program mein istemal ho raha hai" : ""));
            const int bufBytes = 3200;   // 0.1 second
            const int nBufs = 8;
            int hdrSize = Marshal.SizeOf(typeof(WaveHdr));
            int flagsOff = (int)Marshal.OffsetOf(typeof(WaveHdr),
                                                 "dwFlags");
            int bytesOff = (int)Marshal.OffsetOf(typeof(WaveHdr),
                                                 "dwBytesRecorded");
            // ROOT FIX (FAISAL ka log 2026-12-17, System Error
            // 0xc0000005): WAVEHDR pehle managed array (hdrs[i])
            // mein thay. waveInAddBuffer ke baad driver usi
            // header ka pointer apne paas rakhta hai aur buffer
            // bhar kar WHDR_DONE wahi likhta hai — lekin GC
            // managed array ko move kar de to driver purani
            // (free shuda) jagah par likhta hai: buffer kabhi
            // DONE nahi hota ("mic se awaaz nahi aa rahi",
            // baar baar), memory kharab hoti hai aur aakhir
            // 0xc0000005 access violation popup/crash ata hai.
            // Log mein bilkul yahi hua: 3 dafa mic fail, ek
            // dafa record ho gaya, phir system error. Ab header
            // bhi unmanaged memory mein hain (buffer ki tarah),
            // GC unhen move kar hi nahi sakta.
            IntPtr hdrMem = IntPtr.Zero;
            var bufs = new IntPtr[nBufs];
            // Har buffer ki halat yaad rakhen. Pehle safai mein
            // har buffer par unprepare chal jata tha — jo
            // buffer prepare hi nahi hua tha (shuru mein error)
            // us par unprepare fail, memory leak aur mic handle
            // band na honay se agli dafa mic busy milta tha.
            var prepared = new bool[nBufs];
            var queued = new bool[nBufs];
            bool started = false;
            var pcm = new MemoryStream();
            long buffersDone = 0;
            try
            {
                hdrMem = Marshal.AllocHGlobal(hdrSize * nBufs);
                for (int i = 0; i < hdrSize * nBufs; i++)
                    Marshal.WriteByte(hdrMem, i, 0);
                for (int i = 0; i < nBufs; i++)
                {
                    bufs[i] = Marshal.AllocHGlobal(bufBytes);
                    IntPtr hdr = IntPtr.Add(hdrMem, i * hdrSize);
                    Marshal.StructureToPtr(new WaveHdr
                    { lpData = bufs[i], dwBufferLength = bufBytes },
                        hdr, false);
                    int prc = waveInPrepareHeader(h, hdr, hdrSize);
                    if (prc != 0)
                        throw new InvalidOperationException(
                            "mic buffer tayyar nahi hua (error " + prc + ")");
                    prepared[i] = true;
                    int arc0 = waveInAddBuffer(h, hdr, hdrSize);
                    if (arc0 != 0)
                        throw new InvalidOperationException(
                            "mic buffer nahi laga (error " + arc0 + ")");
                    queued[i] = true;
                }
                int src = waveInStart(h);
                if (src != 0)
                    throw new InvalidOperationException(
                        "mic shuru nahi hua (error " + src + ")");
                started = true;
                VoiceLog.Write("mic khul gaya (devices " +
                               waveInGetNumDevs() + ", gen " + gen + ")");
                // VAD Core mein hai (VoiceVad) — app, exact test
                // aur unit tests ek hi logic. Purani VAD shor ko
                // bolna samajh kar 30s record kar leti thi aur
                // khamoshi kabhi pehchanti hi nahi thi (log
                // 2026-12-17: 30.1s record, 34.1s Whisper, ghalat
                // suna). Ab shor ki satah pehle naapi jati hai.
                var vad = new VoiceVad();
                var lastBufAt = DateTime.UtcNow;
                var preRoll = new Queue<byte[]>();
                string endReason = "session band";
                int statusTick = 0;
                while (ListenAlive(gen))
                {
                    bool any = false;
                    for (int i = 0; i < nBufs; i++)
                    {
                        IntPtr hdr = IntPtr.Add(hdrMem, i * hdrSize);
                        int flags = Marshal.ReadInt32(hdr, flagsOff);
                        if ((flags & 1) == 0) continue; // WHDR_DONE
                        any = true;
                        buffersDone++;
                        lastBufAt = DateTime.UtcNow;
                        int bytes = Math.Max(0, Math.Min(bufBytes,
                            Marshal.ReadInt32(hdr, bytesOff)));
                        var data = new byte[bytes];
                        if (bytes > 0) Marshal.Copy(bufs[i], data, 0, bytes);
                        // Sirf WHDR_DONE saaf karen, WHDR_PREPARED
                        // (2) rehne den — dwFlags = 0 karne se
                        // buffer dobara queue hi nahi hota tha
                        // (v1.42 wala "koi response nahi").
                        Marshal.WriteInt32(hdr, flagsOff, flags & ~1);
                        Marshal.WriteInt32(hdr, bytesOff, 0);
                        queued[i] = false;
                        int arc = waveInAddBuffer(h, hdr, hdrSize);
                        if (arc != 0)
                        {
                            int prc2 = waveInPrepareHeader(h, hdr, hdrSize);
                            if (prc2 == 0) prepared[i] = true;
                            arc = waveInAddBuffer(h, hdr, hdrSize);
                            if (arc != 0)
                                throw new InvalidOperationException(
                                    "mic buffer error " + arc +
                                    " (prepare " + prc2 + ")");
                        }
                        queued[i] = true;
                        double rms = Rms(data);
                        var act = vad.Feed(rms);
                        if (act == VoiceVadAction.Wait)
                        {
                            preRoll.Enqueue(data);
                            while (preRoll.Count > 8) preRoll.Dequeue();
                            if (vad.WaitBufs > 600)
                            { endReason = "60s khamoshi"; goto CaptureDone; }
                        }
                        else if (act == VoiceVadAction.Start)
                        {
                            foreach (var b in preRoll)
                                pcm.Write(b, 0, b.Length);
                            preRoll.Clear();
                            pcm.Write(data, 0, data.Length);
                            SetStatus("● Sun raha hoon… bolte rahen", gen);
                        }
                        else
                        {
                            pcm.Write(data, 0, data.Length);
                            // Live feedback har 0.5s: waqt + awaaz
                            // ki satah, taake bolne wale ko pata
                            // chale suna ja raha hai.
                            if (++statusTick % 5 == 0)
                            {
                                int secs = (int)(pcm.Length / 32000.0);
                                string bars = rms > vad.SilenceThreshold * 3
                                    ? "▂▄▆█" : rms > vad.SilenceThreshold
                                    ? "▂▄▆" : "▂";
                                SetStatus(vad.SilenceBufs >= 10
                                    ? "● Chup… samajhne wala hoon"
                                    : "● Sun raha hoon… " + secs +
                                      " second " + bars, gen);
                            }
                            if (act == VoiceVadAction.Finished)
                            { endReason = "khamoshi"; goto CaptureDone; }
                            if (pcm.Length > 32000 * 30)
                            { endReason = "30s had"; goto CaptureDone; }
                        }
                    }
                    if (!any)
                    {
                        if ((DateTime.UtcNow - lastBufAt).TotalSeconds > 4)
                            throw new InvalidOperationException(
                                "mic se awaaz nahi aa rahi (buffers " +
                                buffersDone + " aye, phir ruk gaye)");
                        Thread.Sleep(15);
                    }
                }
            CaptureDone:
                // Session band/badli ho chuki ho to record ki
                // hui baat phenk den, Whisper par na chalaye.
                if (!vad.Speaking || vad.SpeechBufs < 2 || !ListenAlive(gen))
                    return null;
                // Whisper ko sirf boli gayi awaaz bhejen:
                // shuru/aakhir ki khamoshi kati, beech ki lambi
                // khamoshi chhoti. 30s shor par Whisper 34s leta
                // tha aur jumla dohrata tha.
                byte[] rawPcm = pcm.ToArray();
                byte[] sendPcm = VoiceAudio.TrimAndCompress(
                    rawPcm, vad.NoiseFloor);
                string wav = Path.Combine(Path.GetTempPath(),
                    "moosapro-voice-" + Guid.NewGuid().ToString("N") + ".wav");
                try { WriteWav(wav, sendPcm); }
                catch
                {
                    // Adhoori wav file temp mein na reh jaye.
                    try { File.Delete(wav); } catch { }
                    throw;
                }
                VoiceLog.Write("awaaz record ho gayi: " +
                    (rawPcm.Length / 32000.0).ToString("0.0",
                        CultureInfo.InvariantCulture) + " second, Whisper ko " +
                    (sendPcm.Length / 32000.0).ToString("0.0",
                        CultureInfo.InvariantCulture) +
                    " second bheja (khatam: " + endReason +
                    ", shor satah " + (int)vad.NoiseFloor +
                    ", awaaz bulandi " + (int)vad.SpeechPeak + ")");
                return wav;
            }
            finally
            {
                // Mic band karna: Reset ke baad har buffer
                // unprepare kamiyab ho tab hi uski memory (aur
                // header memory) free karen; na ho to chor den
                // (chhota leak, crash se behtar) aur log karen.
                // Jo buffer prepare hi nahi hua tha uski memory
                // seedhi free hoti hai — driver ke paas uska
                // pointer gaya hi nahi.
                try
                {
                    bool anyQueued = started;
                    foreach (var q in queued) if (q) anyQueued = true;
                    if (anyQueued)
                    {
                        int rrc = waveInReset(h);
                        if (rrc != 0)
                            VoiceLog.Write("mic waveInReset error " + rrc);
                    }
                    var deadline = DateTime.UtcNow.AddMilliseconds(2000);
                    bool allFree = false;
                    while (!allFree)
                    {
                        allFree = true;
                        for (int i = 0; i < nBufs; i++)
                        {
                            if (bufs[i] == IntPtr.Zero) continue;
                            if (!prepared[i])
                            {
                                Marshal.FreeHGlobal(bufs[i]);
                                bufs[i] = IntPtr.Zero;
                                continue;
                            }
                            IntPtr hdr = IntPtr.Add(hdrMem,
                                                    i * hdrSize);
                            int urc = waveInUnprepareHeader(h, hdr,
                                                            hdrSize);
                            if (urc == 0)
                            {
                                prepared[i] = false;
                                queued[i] = false;
                                Marshal.FreeHGlobal(bufs[i]);
                                bufs[i] = IntPtr.Zero;
                            }
                            else allFree = false;
                        }
                        if (allFree || DateTime.UtcNow > deadline) break;
                        Thread.Sleep(20);
                    }
                    if (allFree && hdrMem != IntPtr.Zero)
                        Marshal.FreeHGlobal(hdrMem);
                    else if (!allFree)
                        VoiceLog.Write("mic ke kuch buffer driver se " +
                            "wapis nahi aye — crash se bachne ke liye " +
                            "woh memory chor di gayi");
                    int crc = waveInClose(h);
                    if (crc != 0)
                        VoiceLog.Write("mic waveInClose error " + crc);
                }
                catch (Exception ex)
                { VoiceLog.Write("mic band karna", ex); }
                pcm.Dispose();
            }
        }

        private static double Rms(byte[] data)
        {
            if (data.Length < 2) return 0;
            double sum = 0; int n = data.Length / 2;
            for (int i = 0; i < n; i++)
            {
                short v = (short)(data[i * 2] | (data[i * 2 + 1] << 8));
                sum += (double)v * v;
            }
            return Math.Sqrt(sum / n);
        }

        private static void WriteWav(string path, byte[] pcm)
        {
            using (var fs = new FileStream(path, FileMode.Create))
            using (var w = new BinaryWriter(fs))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + pcm.Length);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(16000); w.Write(32000);
                w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write(pcm.Length);
                w.Write(pcm);
            }
        }

        // Windows ka "MSVCP140.dll was not found" system-error
        // popup aur crash dialog Whisper ke liye band karen —
        // error popup ki jagah exit code milega jo log mein
        // likha jayega aur panel par saada wajah ayegi. Ye
        // setting child process ko wirasat mein milti hai.
        [DllImport("kernel32.dll")]
        private static extern uint SetErrorMode(uint mode);
        private const uint SEM_FAILCRITICALERRORS = 0x0001;
        private const uint SEM_NOGPFAULTERRORBOX = 0x0002;
        private const uint SEM_NOOPENFILEERRORBOX = 0x8000;

        private static double WavSeconds(string wav)
        {
            try
            {
                long bytes = new FileInfo(wav).Length - 44;
                return bytes > 0 ? bytes / 32000.0 : 0;
            }
            catch { return 0; }
        }

        private string RunWhisper(string wav)
        {
            string outBase = Path.Combine(Path.GetTempPath(),
                "moosapro-voice-" + Guid.NewGuid().ToString("N"));
            // Exe/model ek dafa parhen — beech mein file badal/
            // delete ho jaye to aadha purana aadha naya na chale,
            // saaf error aye.
            string exe = WhisperExe, model = WhisperModel;
            if (exe == null || model == null)
                throw new InvalidOperationException(
                    "Whisper ki files voice folder mein nahi milin — " +
                    "voice band karke dobara on karen.");
            // ROOT FIX (??? encoding, FAISAL v1.47 log
            // 2026-12-17): Urdu prompt command-line par bheja
            // jata tha. Windows par whisper-cli ke argv system
            // code page (ANSI) mein badal jate hain — Urdu ke
            // har harf ki jagah "?" reh jata tha, yani model ko
            // prompt hi "????? ????? ..." milta tha aur woh
            // wohi dohrata tha: chhoti baat par transcript
            // "??? ??? ???" ata tha (lambe jumle par awaaz
            // prompt par jeet jati thi, is liye kabhi sahi
            // bhi aya). Hal: whisper-cli arguments ek file
            // se bhi parh sakta hai ("@file", har argument
            // apni line par) — file UTF-8 likhen to Urdu
            // prompt salamat model tak jata hai. Yahan test
            // mein ??? wala prompt de kar wohi "??? ???"
            // transcript reproduce hua, file wala prompt de
            // kar sahi Urdu aya.
            // -l ur: Urdu; prompt dawaiyon/command alfaaz ki
            // taraf ishara karta hai taake naam saaf aye.
            // Speed: -nf (temperature fallback band) aur -ac
            // lambai ke hisaab se, threads PC ke cores jitne.
            string prompt = WhisperPrompt()
                .Replace('\r', ' ').Replace('\n', ' ');
            var whisperArgs = new[]
            {
                "-m", model, "-f", wav,
                "-l", "ur", "-nt", "-bs", "5", "-bo", "1",
                "-nf", "-ac",
                VoiceAudio.AudioContextFor(WavSeconds(wav))
                    .ToString(CultureInfo.InvariantCulture),
                "-t", Math.Max(2, Math.Min(8,
                    Environment.ProcessorCount))
                    .ToString(CultureInfo.InvariantCulture),
                "--prompt", prompt,
                "-otxt", "-of", outBase
            };
            string argsFile = Path.Combine(Path.GetTempPath(),
                "moosapro-voice-args-" +
                Guid.NewGuid().ToString("N") + ".txt");
            // BOM nahi: pehli line "-m" hai, BOM usay bigaar
            // dega.
            File.WriteAllLines(argsFile, whisperArgs,
                new UTF8Encoding(false));
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = VoiceDir,
                Arguments = "@\"" + argsFile + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                // Whisper stdout/stderr UTF-8 hai; encoding na
                // den to Urdu log mein mojibake banta tha.
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            VoiceLog.Write("Whisper chala raha hoon: " + psi.FileName +
                           " " + string.Join(" ", whisperArgs));
            var watch = Stopwatch.StartNew();
            Process proc = null;
            uint oldMode = SetErrorMode(SEM_FAILCRITICALERRORS |
                SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
            try { proc = Process.Start(psi); }
            catch (Exception ex)
            {
                // Masalan exe band/block ho to yahin pakra jaye,
                // software crash kabhi na ho.
                VoiceLog.Write("Whisper process shuru nahi hua", ex);
                try { File.Delete(argsFile); } catch { }
                throw new InvalidOperationException(
                    "Whisper shuru hi nahi hua: " + ex.Message);
            }
            finally { SetErrorMode(oldMode); }
            try
            {
            using (proc)
            {
                // ROOT FIX: pehle stdout ReadToEnd() se parha jata
                // tha aur stderr redirect hone ke bawajood parha
                // hi nahi jata tha. Whisper model/timing ki tafseel
                // stderr par likhta hai; pipe bhar jaye to Whisper
                // likhne par atak jata aur hum parhne par — dono
                // hamesha ke liye rukay, panel par koi response
                // nahi. Dono streams sath sath async parhen.
                var stdout = new StringBuilder();
                var stderr = new StringBuilder();
                proc.OutputDataReceived += delegate(object s,
                    DataReceivedEventArgs e)
                { if (e.Data != null) lock (stdout) stdout.AppendLine(e.Data); };
                proc.ErrorDataReceived += delegate(object s,
                    DataReceivedEventArgs e)
                { if (e.Data != null) lock (stderr) stderr.AppendLine(e.Data); };
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                if (!proc.WaitForExit(120000))
                {
                    try { proc.Kill(); } catch { }
                    // Kill ke baad process ke asal khatam honay
                    // ka intezaar — warna woh wav file pakde
                    // peeche chalta rehta aur agli baat se takrata.
                    bool dead = false;
                    try { dead = proc.WaitForExit(5000); } catch { }
                    VoiceLog.Write("Whisper 120 second mein khatam " +
                                   "nahi hua, band kar diya" +
                                   (dead ? "" : " (phir bhi band nahi hua)"));
                    throw new TimeoutException(
                        "Whisper bohat dair laga raha hai, band kar diya.");
                }
                // Async readers flush hon — magar be-had intezaar
                // nahi: pipe kabhi band na ho to sunne wala
                // thread hamesha ke liye atak jata tha. Asal
                // transcript txt file se ata hai, stdout sirf
                // backup hai.
                try { proc.WaitForExit(5000); } catch { }
                watch.Stop();
                int exit = proc.ExitCode;
                string outText, errText;
                lock (stdout) outText = stdout.ToString();
                lock (stderr) errText = stderr.ToString();
                // Poora error log mein — panel par sirf saada
                // wajah, tafseel yahan taake masla pakra jaye.
                VoiceLog.Write("Whisper khatam: exit " + exit +
                    " (0x" + unchecked((uint)exit).ToString("X8") +
                    ") — " + WhisperExit.Describe(exit) + ", waqt " +
                    watch.Elapsed.TotalSeconds.ToString("0.0",
                        CultureInfo.InvariantCulture) + " second");
                if (errText.Trim().Length > 0)
                    VoiceLog.Write("Whisper stderr:" + Environment.NewLine +
                        Truncate(errText.Trim(), 8000));
                if (outText.Trim().Length > 0)
                    VoiceLog.Write("Whisper stdout:" + Environment.NewLine +
                        Truncate(outText.Trim(), 2000));
                string txt = outBase + ".txt";
                try
                {
                    if (File.Exists(txt))
                    {
                        string text = File.ReadAllText(txt, Encoding.UTF8);
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            VoiceLog.Write("Whisper suna: \"" +
                                           text.Trim() + "\"");
                            return text;
                        }
                        VoiceLog.Write("Whisper transcript khaali aya");
                    }
                }
                finally
                {
                    // Khaali/error transcript ki txt bhi temp
                    // mein na reh jaye.
                    try { File.Delete(txt); } catch { }
                }
                if (exit != 0)
                    throw new InvalidOperationException(
                        WhisperExit.Describe(exit) +
                        " (code " + exit + ").");
                return outText;
            }
            }
            finally
            {
                // Arguments wali temp file har soorat mein
                // saaf — prompt/party naam temp mein na rahe.
                try { File.Delete(argsFile); } catch { }
            }
        }

        // Whisper ko context: aam halat mein wohi tested prompt;
        // party ka naam poochha ho to party naam, choice pending
        // ho to un dawaiyon ke naam — taake jawab saaf suna jaye.
        // Snapshot UI thread par banta hai (RefreshPromptContext),
        // sunne wala thread sirf tayyar string parhta hai —
        // background thread DB ko kabhi nahi chhoota.
        private const string DefaultWhisperPrompt =
            "کالپول بروفین آگمنٹن پیناڈول " +
            "سیرپ ڈبہ ڈسکاؤنٹ پرسنٹ فری میں سب کے اوپر " +
            "ہول سیل بل بناؤ پرچیز ریٹ پرنٹ کرو رپورٹ دکھاؤ " +
            "پورے ہفتے مہینے واپس بل ایک دو تین چار " +
            "پانچ دس بارہ بیس تیس";

        private string WhisperPrompt()
        {
            return _promptContext ?? DefaultWhisperPrompt;
        }

        // Prompt command-line par quotes ke andar jata hai —
        // naam mein quote/backslash/newline ho to argument
        // toot jata tha. Wo harf space ban jayen.
        private static string PromptSafe(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            return name.Replace('"', ' ').Replace('\\', ' ')
                       .Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        // Sirf UI thread se bulayen (Execute ke aakhir mein,
        // choice click par, TurnOff par saaf).
        private void RefreshPromptContext()
        {
            // Import ke doran main window band (disabled) hoti
            // hai aur DB background thread par istemal ho raha
            // hota hai — us waqt party naam parhna wohi do-
            // thread-ek-connection wala masla hai. Purana
            // snapshot rehne den.
            if (!_main.IsEnabled) return;
            try
            {
                if (_pendingChoices != null && _pendingChoices.Count > 0)
                {
                    var names = new List<string>();
                    foreach (var c in _pendingChoices)
                    {
                        string n = PromptSafe(c.Medicine.Name);
                        if (n.Length > 0) names.Add(n);
                    }
                    _promptContext = string.Join(" ", names.ToArray()) +
                                     " ایک دو تین چار پانچ";
                    return;
                }
                if (_expectParty)
                {
                    var names = new List<string>();
                    int chars = 0;
                    foreach (var party in App.Db.ListParties())
                    {
                        string n = PromptSafe(party.Name);
                        if (n.Length == 0) continue;
                        names.Add(n);
                        chars += n.Length + 1;
                        // Lambi prompt transcript bigaarti aur
                        // sust karti hai (exact test 2026-12-17).
                        if (names.Count >= 25 || chars > 400) break;
                    }
                    _promptContext = "پارٹی کا نام لکھ دو نئی پارٹی بناؤ " +
                                     string.Join(" ", names.ToArray());
                    return;
                }
            }
            catch (Exception ex) { VoiceLog.Write("whisper prompt", ex); }
            _promptContext = null;
        }

        // Hukm shaklen (print kar/karo/kar do/karen/
        // isko print karo, parchi nikalo, chhaap do)
        // parser samajhta hai — prompt mein daalna
        // exact test mein nuqsan nikla (2026-12-17:
        // lambi prompt par syrup چھرپ suna, bill
        // 0 row, waqt bhi barha; sirf 2 lafz barhane
        // par bhi transcript bigra). Prompt wohi
        // tested wali rakhi hai (DefaultWhisperPrompt).

        private static string Truncate(string text, int max)
        {
            return text.Length <= max
                ? text : text.Substring(0, max) + " …[aur bhi tha]";
        }

        private string MaybeAskPrint(string msg)
        {
            if (!_askPrintAfterMedicine) return msg;
            _askPrintAfterMedicine = false;
            return msg + "\nAb 'print karo' bolen to print ho jayega.";
        }

        // Party jawab lagao; kamiyab ho to ruka hua print/save
        // khud chalao, na mile to context rakho aur dobara poochho
        // — naam ko dawai kabhi na samjho.
        private string ApplyPartyAnswer(VoiceCommand cmd)
        {
            _main.ShowView("Billing");
            string msg;
            bool ok;
            if (cmd.CreateParty)
            {
                msg = _main.Billing.VoiceCreateParty(cmd.Text);
                ok = true;
            }
            else
            {
                List<string> near;
                msg = _main.Billing.VoiceSetParty(cmd.Text, out near);
                ok = msg != null;
                if (!ok)
                    msg = near.Count > 0
                        ? "'" + cmd.Text + "' naam ki party pakki nahi " +
                          "mili. Qareebi: " +
                          string.Join(", ", near.ToArray()) +
                          " — poora naam dobara bolen."
                        : "'" + cmd.Text + "' naam ki party nahi hai. " +
                          "Naam dobara bolen, ya 'nayi party banao " +
                          cmd.Text + "' bolen, ya 'cancel' bolen.";
            }
            if (!ok) return msg;
            int resume = _resumeAfterParty;
            _expectParty = false;
            _resumeAfterParty = 0;
            if (resume == 1)
                return msg + "\n" + ExecuteOne(
                    new VoiceCommand { Action = VoiceAction.Print,
                                       Heard = cmd.Heard }, 1.0);
            if (resume == 2)
                return msg + "\n" + ExecuteOne(
                    new VoiceCommand { Action = VoiceAction.Save,
                                       Heard = cmd.Heard }, 1.0);
            return msg;
        }

        // ---------- Commands chalana (screen par dikhta hua) ----------
        public void Execute(string heard, double confidence)
        {
            // Poora Execute hifazat mein: parser ya screen ka
            // koi masla software crash na kare, log mein jaye.
            try
            {
                VoiceLog.Write("command suna: \"" + heard + "\"");
                _heard.Text = "Suna: “" + heard + "”";

                // Import chal raha ho to main window disabled
                // hai aur DB background thread par hai. Voice
                // command usi DB ko UI se chhooye to do thread
                // ek connection par takrayenge. Sirf "voice
                // band karo" chale, baqi rok kar bata den —
                // pending party/choice context mehfooz rahega.
                if (!_main.IsEnabled)
                {
                    bool stop = false;
                    foreach (var pc in VoiceParser.Parse(heard))
                        if (pc.Action == VoiceAction.StopVoice) stop = true;
                    if (stop) { TurnOff(); return; }
                    _result.Text = "Import chal raha hai — khatam honay " +
                        "par dobara bolen. Bill/context mehfooz hai.";
                    VoiceLog.Write("import ke doran command roka: " + heard);
                    return;
                }

                // Pending choice: number, dawai ka naam, cancel,
                // ya wazeh doosra hukm — chaaron chalen. Pehle
                // number ke ilawa sab atak jata tha aur purani
                // choice chipki rehti thi.
                if (_pendingChoices != null && _pendingCmd != null)
                {
                    if (VoiceParser.IsCancel(heard))
                    {
                        ClearChoices();
                        _pendingQueue = null;
                        _result.Text = "Dawai choice cancel ho gayi — " +
                            "jo chahiye dobara bolen.";
                        VoiceLog.Write("choice cancel");
                        return;
                    }
                    int pick = PickNumber(heard);
                    if (pick < 1 || pick > _pendingChoices.Count)
                    {
                        // Naam bol kar bhi chun sakte hain.
                        double best = 0.6; int bestIdx = -1;
                        for (int i = 0; i < _pendingChoices.Count; i++)
                        {
                            double sc = VoiceMatcher.Score(heard,
                                _pendingChoices[i].Medicine.Name);
                            if (sc > best) { best = sc; bestIdx = i; }
                        }
                        if (bestIdx >= 0) pick = bestIdx + 1;
                    }
                    if (pick >= 1 && pick <= _pendingChoices.Count)
                    {
                        var cmd = _pendingCmd;
                        var med = _pendingChoices[pick - 1].Medicine;
                        RememberVoicePick(cmd.Text, med);
                        VoiceLog.Write("choice chuni: " + pick + ". " +
                                       med.Name);
                        ClearChoices();
                        _main.ShowView("Billing");
                        _result.Text = MaybeAskPrint(
                            _main.Billing.VoiceAddMedicine(med, cmd));
                        VoiceLog.Write("natija: " + _result.Text);
                        ResumeQueue();
                        return;
                    }
                    var probe = VoiceParser.Parse(heard);
                    bool explicitCmd = false;
                    foreach (var pc in probe)
                        if (pc.Action != VoiceAction.Unknown)
                            explicitCmd = true;
                    if (!explicitCmd)
                    {
                        _result.Text = "Konsi dawai? Number ya naam " +
                            "bolen, ya 'cancel' bolen.";
                        return;
                    }
                    // Beech mein sirf dekhne wala hukm (reports
                    // waghaira): choice aur baqi queue mehfooz
                    // rakho — dekh kar number bolen to wohi
                    // dawai lagegi, kaam gum nahi hoga.
                    if (VoiceParser.IsLookAway(probe))
                    {
                        VoiceLog.Write("choice pending, beech hukm: " +
                                       heard);
                        RunCommands(probe, confidence);
                        _result.Text += "\nDawai choice abhi baqi " +
                            "hai — number ya naam bolen.";
                        VoiceLog.Write("natija: " + _result.Text);
                        return;
                    }
                    VoiceLog.Write("choice chor kar doosra hukm: " + heard);
                    ClearChoices();
                    _pendingQueue = null;
                }

                // Party ka naam poochha tha: agla jumla jawab hai.
                if (_expectParty)
                {
                    if (VoiceParser.IsCancel(heard))
                    {
                        ClearContext();
                        _result.Text = "Theek hai, print/save rok diya. " +
                            "Party ka naam jab chahen bol den.";
                        VoiceLog.Write("party context cancel");
                        return;
                    }
                    var answer = VoiceParser.ExtractPartyAnswer(heard);
                    if (answer != null)
                    {
                        _result.Text = ApplyPartyAnswer(answer);
                        VoiceLog.Write("natija: " + _result.Text);
                        return;
                    }
                    // Beech mein sirf dekhne wala hukm (reports
                    // waghaira): party sawal aur ruka print/save
                    // mehfooz rakho — naam bolte hi wohi chalega.
                    var probe2 = VoiceParser.Parse(heard);
                    if (VoiceParser.IsLookAway(probe2))
                    {
                        VoiceLog.Write("party pending, beech hukm: " +
                                       heard);
                        RunCommands(probe2, confidence);
                        _result.Text += "\nParty ka naam abhi baqi " +
                            "hai — naam bolen to " +
                            (_resumeAfterParty == 1 ? "print" :
                             _resumeAfterParty == 2 ? "save" : "bill") +
                            " khud ho jayega.";
                        VoiceLog.Write("natija: " + _result.Text);
                        return;
                    }
                    // Wazeh doosra hukm (masalan retail kar do,
                    // dawai add, undo) — context khatam, hukm chalega.
                    VoiceLog.Write("party context chor kar hukm: " + heard);
                    ClearContext();
                }

                var commands = VoiceParser.Parse(heard);
                foreach (var c in commands)
                    VoiceLog.Write("  samjha: " + c.Action +
                        (string.IsNullOrEmpty(c.Text)
                            ? "" : " \"" + c.Text + "\""));
                RunCommands(commands, confidence);
                VoiceLog.Write("natija: " + _result.Text);
            }
            catch (Exception ex)
            {
                VoiceLog.Write("command chalana", ex);
                Ui.LogError(ex);
                _result.Text = "Command mein masla aa gaya — software " +
                    "band nahi hoga. “Log kholen” se tafseel dekhen.";
            }
            finally
            {
                // Agli baat ke Whisper ke liye context snapshot
                // UI thread par taaza — background thread DB
                // kabhi nahi parhega.
                RefreshPromptContext();
            }
        }

        private void RunCommands(List<VoiceCommand> commands,
                                 double confidence)
        {
            var messages = new List<string>();
            var choiceBefore = _pendingChoices;
            for (int i = 0; i < commands.Count; i++)
            {
                string msg = ExecuteOne(commands[i], confidence);
                if (!string.IsNullOrEmpty(msg)) messages.Add(msg);
                // Choice pending ho gayi to baqi commands
                // yaad rakhen — dawai tay hotay hi woh khud
                // chalenge, gum nahi honge. Pehle se pending
                // choice (beech hukm) ki queue na chhedo.
                if (_pendingChoices != null &&
                    _pendingChoices != choiceBefore)
                {
                    _pendingQueue = commands.GetRange(
                        i + 1, commands.Count - i - 1);
                    _pendingConfidence = confidence;
                    break;
                }
            }
            if (messages.Count > 0)
                _result.Text = string.Join("\n", messages.ToArray());
        }

        private void ResumeQueue()
        {
            var queue = _pendingQueue;
            _pendingQueue = null;
            if (queue != null && queue.Count > 0)
                RunCommands(queue, _pendingConfidence);
        }

        private static int PickNumber(string heard)
        {
            string norm = VoiceParser.Normalize(heard);
            foreach (var t in norm.Split(' '))
            {
                int n;
                if (int.TryParse(t, out n)) return n;
                if (t == "ek" || t == "aik" || t == "one" || t == "pehli") return 1;
                if (t == "do" || t == "two" || t == "doosri" || t == "dusri") return 2;
                if (t == "teen" || t == "three" || t == "teesri") return 3;
                if (t == "char" || t == "chaar" || t == "four") return 4;
                if (t == "paanch" || t == "panch" || t == "five") return 5;
            }
            return 0;
        }

        private void ClearChoices()
        {
            _pendingCmd = null;
            _pendingChoices = null;
            _choices.Children.Clear();
        }

        private string ExecuteOne(VoiceCommand cmd, double confidence)
        {
            try
            {
                switch (cmd.Action)
                {
                    case VoiceAction.StopVoice:
                        TurnOff();
                        return "Voice band ho gaya.";
                    case VoiceAction.Help:
                        return "Bol sakte hain: wholesale/retail bill banao, " +
                            "dawai ka naam + dabba/loose + discount + rate, " +
                            "party ka naam, cash/paid, print karo, save karo, " +
                            "draft, undo, redo, aaj ki sale, stock kam dikhao, " +
                            "poore hafte ki reports dikhao, wapis bill par jao, " +
                            "voice band karo.";
                    case VoiceAction.Shortcuts:
                        _main.VoiceShowShortcuts();
                        return "Shortcuts khul gaye.";
                    case VoiceAction.Navigate:
                        // Beech kaam mein screen dekhna bill ya
                        // pending sawal khatam nahi karta.
                        if (!App.IsAdmin &&
                            (cmd.Text == "Purchases" || cmd.Text == "Suppliers" ||
                             cmd.Text == "Parties" || cmd.Text == "Reports" ||
                             cmd.Text == "Admin"))
                            return "Ye screen sirf Admin ke liye hai.";
                        if (cmd.Text == "Reports")
                        {
                            _main.ShowReports(cmd.Mode);
                            string period = cmd.Mode == "week"
                                ? "Poore hafte ki reports"
                                : cmd.Mode == "month"
                                ? "Is mahine ki reports"
                                : cmd.Mode == "today"
                                ? "Aaj ki reports" : "Reports";
                            return period + " khul gayi." +
                                (_main.VoiceHasUnsavedBill
                                    ? " Bill waisa hi hai — 'wapis bill " +
                                      "par jao' bolen to wahin se aage " +
                                      "chalega."
                                    : "");
                        }
                        _main.ShowView(cmd.Text);
                        return ScreenName(cmd.Text) + " screen khul gayi." +
                            (cmd.Text != "Billing" &&
                             _main.VoiceHasUnsavedBill
                                ? " Bill waisa hi hai — 'wapis bill par " +
                                  "jao' bolen."
                                : "");
                    case VoiceAction.NewBill:
                        ClearContext();
                        _main.ShowView("Billing");
                        _main.Billing.NewBill(true);
                        if (cmd.Mode.Length > 0)
                            return "Naya bill tayyar hai. " +
                                   _main.Billing.VoiceSetMode(cmd.Mode);
                        return "Naya bill tayyar hai — dawai bolen.";
                    case VoiceAction.SetMode:
                        ClearContext();
                        _main.ShowView("Billing");
                        return _main.Billing.VoiceSetMode(cmd.Mode);
                    case VoiceAction.AddMedicine:
                        return AddMedicineByVoice(cmd);
                    case VoiceAction.SetLineField:
                        _main.ShowView("Billing");
                        return _main.Billing.VoiceSetLineFields(cmd);
                    case VoiceAction.DeleteLine:
                        _main.ShowView("Billing");
                        return _main.Billing.VoiceDeleteLine(cmd.Text);
                    case VoiceAction.Print:
                    {
                        // FAISAL: print bina confirmation, seedha —
                        // lekin party na ho to modal error ki jagah
                        // naam poochho aur agla jumla jawab samjho.
                        _main.ShowView("Billing");
                        string blocker = _main.Billing.VoiceBillBlocker();
                        if (blocker == "party")
                        {
                            _expectParty = true;
                            _resumeAfterParty = 1;
                            return "Wholesale bill hai, party ka naam " +
                                "bolen — naam atay hi print kar dunga. " +
                                "(Rokna ho to 'cancel' bolen)";
                        }
                        if (blocker == "empty")
                        {
                            _askPrintAfterMedicine = true;
                            return "Bill khaali hai — pehle dawai bolen, " +
                                "phir print hoga.";
                        }
                        _askPrintAfterMedicine = false;
                        _main.Billing.PrintBill();
                        return "Bill print ho raha hai.";
                    }
                    case VoiceAction.Save:
                    {
                        _main.ShowView("Billing");
                        string blocker = _main.Billing.VoiceBillBlocker();
                        if (blocker == "party")
                        {
                            _expectParty = true;
                            _resumeAfterParty = 2;
                            return "Wholesale bill hai, party ka naam " +
                                "bolen — naam atay hi save kar dunga. " +
                                "(Rokna ho to 'cancel' bolen)";
                        }
                        if (blocker == "empty")
                            return "Bill khaali hai — pehle dawai bolen, " +
                                "phir save hoga.";
                        if (confidence < 0.55 &&
                            !Ui.Confirm("Bill save karun? (awaaz saaf nahi aayi thi)"))
                            return "Save rok diya.";
                        _main.Billing.SaveBillOnly();
                        return "Bill save ho gaya.";
                    }
                    case VoiceAction.Draft:
                        _main.ShowView("Billing");
                        _main.Billing.SaveDraft();
                        return "Draft save ho gaya.";
                    case VoiceAction.LastBill:
                        _main.ShowView("Billing");
                        _main.Billing.LoadLastBillCopy();
                        return "Aakhri bill ki copy khul gayi.";
                    case VoiceAction.Undo:
                        _main.DoUndo();
                        return "Undo ho gaya.";
                    case VoiceAction.Redo:
                        _main.DoRedo();
                        return "Redo ho gaya.";
                    case VoiceAction.TodaySale:
                        _main.ShowTodaySale();
                        return "Aaj ki sale khul gayi.";
                    case VoiceAction.Refresh:
                        _main.RefreshCurrentView();
                        return "Screen taaza ho gayi.";
                    case VoiceAction.SetParty:
                    {
                        _main.ShowView("Billing");
                        if (cmd.CreateParty)
                        {
                            string created =
                                _main.Billing.VoiceCreateParty(cmd.Text);
                            int resume = _resumeAfterParty;
                            ClearContext();
                            if (resume == 1)
                                return created + "\n" + ExecuteOne(
                                    new VoiceCommand {
                                        Action = VoiceAction.Print,
                                        Heard = cmd.Heard }, 1.0);
                            if (resume == 2)
                                return created + "\n" + ExecuteOne(
                                    new VoiceCommand {
                                        Action = VoiceAction.Save,
                                        Heard = cmd.Heard }, 1.0);
                            return created;
                        }
                        // Sirf customer/naam kaha aur bill retail hai
                        // to customer naam hai, wholesale party nahi.
                        if (cmd.Mode.Length == 0 &&
                            !_main.Billing.VoiceIsWholesale)
                            return _main.Billing.VoiceSetCustomerName(
                                cmd.Text);
                        List<string> near;
                        string msg = _main.Billing.VoiceSetParty(cmd.Text, out near);
                        if (msg != null)
                        {
                            int resume = _resumeAfterParty;
                            ClearContext();
                            if (resume == 1)
                                return msg + "\n" + ExecuteOne(
                                    new VoiceCommand {
                                        Action = VoiceAction.Print,
                                        Heard = cmd.Heard }, 1.0);
                            if (resume == 2)
                                return msg + "\n" + ExecuteOne(
                                    new VoiceCommand {
                                        Action = VoiceAction.Save,
                                        Heard = cmd.Heard }, 1.0);
                            return msg;
                        }
                        // Na mile to context rakho: agla jumla
                        // (sirf naam bhi) party jawab hoga.
                        _expectParty = true;
                        return near.Count > 0
                            ? "'" + cmd.Text + "' naam ki party pakki nahi mili. " +
                              "Qareebi: " + string.Join(", ", near.ToArray()) +
                              " — poora naam dobara bolen."
                            : "'" + cmd.Text + "' naam ki party nahi hai. " +
                              "Naam dobara bolen, ya 'nayi party banao " +
                              cmd.Text + "' bolen, ya 'cancel' bolen.";
                    }
                    case VoiceAction.SetCash:
                        _main.ShowView("Billing");
                        return _main.Billing.VoiceSetCash(cmd.Number ?? 0m);
                    case VoiceAction.SetPaid:
                        _main.ShowView("Billing");
                        return _main.Billing.VoiceSetPaid(cmd.Number ?? 0m);
                    case VoiceAction.SetBillDiscount:
                        _main.ShowView("Billing");
                        return _main.Billing.VoiceSetBillDiscount(
                            cmd.Number ?? 0m, cmd.Percent);
                    case VoiceAction.SearchMedicine:
                        _main.ShowView("Medicines");
                        _main.VoiceSearchMedicines(cmd.Text);
                        return "'" + cmd.Text + "' ki dawaiyan dikha di hain.";
                    case VoiceAction.MedicineFilter:
                        _main.ShowMedicinesStock(FilterKey(cmd.Text));
                        return FilterName(cmd.Text) + " wali dawaiyan dikha di hain.";
                    case VoiceAction.RateHistory:
                        _main.ShowView("Billing");
                        _main.Billing.RateHistory();
                        return "Wholesale rate history khul gayi (F9).";
                    case VoiceAction.PurchaseHistory:
                        _main.ShowView("Billing");
                        _main.Billing.AllRateHistory();
                        return "Purchase history khul gayi (F8) — dawai kitne ki aayi.";
                    case VoiceAction.EditMedicine:
                        _main.ShowView("Billing");
                        _main.Billing.EditSelectedMedicine();
                        return "Dawai ki edit khul gayi (F3).";
                    case VoiceAction.Logout:
                        _main.Logout(true);
                        return "Logout ho raha hai.";
                    default:
                        return "Samajh nahi aya: “" + cmd.Heard + "”. " +
                            "Misal: “Panadol 2 dabba 12 percent discount” " +
                            "ya “madad” bolen.";
                }
            }
            catch (Exception ex)
            {
                VoiceLog.Write("command " + cmd.Action, ex);
                return "Masla ho gaya: " + Ui.FriendlyMessage(ex);
            }
        }

        private static string VoicePrefKey(string text)
        {
            return "voice_pref:" +
                VoiceParser.Normalize(text ?? "");
        }

        private static void RememberVoicePick(string text,
                                              Medicine med)
        {
            try
            {
                if (med != null && !string.IsNullOrEmpty(text))
                    App.Db.SetSetting(VoicePrefKey(text),
                                      med.Id.ToString());
            }
            catch { }
        }

        private static Medicine RecalledVoicePick(
            string text, List<VoiceMatch> ranked)
        {
            try
            {
                long id;
                if (!long.TryParse(
                        App.Db.GetSetting(VoicePrefKey(text), ""),
                        out id)) return null;
                foreach (var m in ranked)
                    if (m.Medicine.Id == id) return m.Medicine;
            }
            catch { }
            return null;
        }

        private string AddMedicineByVoice(VoiceCommand cmd)
        {
            // Candidates: poora suna naam, phir pehla lafz —
            // dono search mila kar fuzzy rank.
            var seen = new Dictionary<long, Medicine>();
            foreach (var m in App.Db.SearchMedicines(cmd.Text, 60))
                seen[m.Id] = m;
            string first = cmd.Text.Split(' ')[0];
            if (first.Length >= 3 && first != cmd.Text)
                foreach (var m in App.Db.SearchMedicines(first, 60))
                    seen[m.Id] = m;
            if (seen.Count == 0 && first.Length > 4)
                foreach (var m in App.Db.SearchMedicines(
                             first.Substring(0, 4), 60))
                    seen[m.Id] = m;

            var ranked = VoiceMatcher.Rank(cmd.Text, seen.Values, 5);
            if (ranked.Count == 0)
                return "'" + cmd.Text + "' naam ki dawai nahi mili. " +
                    "Naam dobara saaf bolen ya search mein likhen.";
            if (VoiceMatcher.Confident(ranked))
            {
                RememberVoicePick(cmd.Text, ranked[0].Medicine);
                _main.ShowView("Billing");
                return MaybeAskPrint(
                    _main.Billing.VoiceAddMedicine(ranked[0].Medicine, cmd));
            }
            // Seekhi hui pasand: pehle isi bole hue naam par
            // jo variant chuni gayi thi, wohi khud lage —
            // har dafa choice na poochho. Ghalat lage to
            // undo / row delete hai, aur doosri variant
            // chunne se pasand badal jati hai.
            var pref = RecalledVoicePick(cmd.Text, ranked);
            if (pref != null)
            {
                VoiceLog.Write("seekhi pasand lagi: " + cmd.Text +
                               " -> " + pref.Name);
                _main.ShowView("Billing");
                return MaybeAskPrint(
                    _main.Billing.VoiceAddMedicine(pref, cmd));
            }
            // Qareebi naam — andaza nahi, choice den.
            _pendingCmd = cmd;
            _pendingChoices = ranked;
            _choices.Children.Clear();
            var label = Ui.T("Konsi dawai? Number bolen ya click karen:",
                13, true, Ui.White, true);
            _choices.Children.Add(label);
            for (int i = 0; i < ranked.Count; i++)
            {
                var med = ranked[i].Medicine;
                var b = Ui.Btn((i + 1) + ".  " + med.Name +
                    (string.IsNullOrEmpty(med.Pack) ? "" : "  (" + med.Pack + ")"),
                    "GhostBtn");
                b.HorizontalAlignment = HorizontalAlignment.Left;
                b.MinHeight = 36;
                b.Margin = new Thickness(0, 4, 0, 0);
                var captured = med;
                b.Click += delegate
                {
                    try
                    {
                        var pending = _pendingCmd;
                        // Purana/stale button (choice pehle hi
                        // tay/cancel ho chuki) — pending null par
                        // VoiceAddMedicine crash karta tha.
                        if (pending == null) return;
                        RememberVoicePick(pending.Text, captured);
                        ClearChoices();
                        _main.ShowView("Billing");
                        _result.Text = MaybeAskPrint(
                            _main.Billing.VoiceAddMedicine(captured, pending));
                        ResumeQueue();
                    }
                    catch (Exception ex)
                    {
                        VoiceLog.Write("choice click", ex);
                        _result.Text = "Dawai lagane mein masla aa gaya — " +
                            "“Log kholen” se tafseel dekhen.";
                    }
                    finally { RefreshPromptContext(); }
                };
                _choices.Children.Add(b);
            }
            return "'" + cmd.Text + "' se milti julti dawaiyan hain — " +
                "konsi wali?";
        }

        private static string ScreenName(string key)
        {
            switch (key)
            {
                case "Billing": return "Billing";
                case "Drafts": return "Drafts";
                case "Previous": return "Previous Bills";
                case "Medicines": return "Medicines & Stock";
                case "Purchases": return "Purchases";
                case "Suppliers": return "Suppliers";
                case "Parties": return "Parties (Khata)";
                case "Reports": return "Reports";
                case "Admin": return "Admin / Settings";
                default: return key;
            }
        }

        private static string FilterKey(string filter)
        {
            switch (filter)
            {
                case "Low": return "low";
                case "Expiry": return "expiry";
                case "Expired": return "expired";
                case "NoStock": return "nostock";
                case "Locked": return "locked";
                default: return "all";
            }
        }

        private static string FilterName(string filter)
        {
            switch (filter)
            {
                case "Low": return "Stock kam";
                case "Expiry": return "Expiry qareeb";
                case "Expired": return "Expired";
                case "NoStock": return "Stock nahi";
                case "Locked": return "Lock for Sale";
                default: return "Sab";
            }
        }
    }
}
