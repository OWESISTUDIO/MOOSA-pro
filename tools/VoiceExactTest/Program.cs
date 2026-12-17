using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;
using Pharmacy.Core;

// ============================================================
// VoiceExactTest — FAISAL ki mang (2026-12-17): "test ka aysa
// tareeqa ke software ke andar jo result ayenge exact wohi
// yahan aayen, agr mera mic thk hai".
//
// Ye harness software ka wohi rasta chalata hai jo app ke
// andar chalta hai, sirf mic ki jagah voice file hai:
//   1. File -> 16kHz mono 16-bit PCM (app ke mic ka format)
//   2. CaptureUtterance wali segmentation hू-ba-hू: 0.1s
//      buffer, adaptive noiseFloor, startThresh, 0.3s
//      pre-roll, 2.2s khamoshi = baat khatam, 30s had,
//      speechBufs < 2 to khamoshi. Har baat ke baad naya
//      capture (noiseFloor reset) — bilkul AutoListenLoop.
//   3. Whisper: installer wala wohi model file
//      (dist/PharmaPro/voice/ggml-base-q5_1.bin) aur wohi
//      arguments: -l ur -nt -bs 5 -bo 1 -t 4 --prompt ...
//      Prompt pending halat (choice/party) ke hisaab se
//      wohi jo WhisperPrompt() deta hai.
//   4. Parser/Matcher/Calculator/SearchMedicines: Pharmacy.Core
//      ka asal code, seed DB (23,012 dawaiyan) ki copy par.
//   5. Execute/AddMedicine/party/print-blocker ki logic
//      VoiceAssistant.cs + BillingView.cs se hू-ba-hू naqal,
//      panel wale message samet. Bill ki halat (Retail
//      default, khaali bill, koi party nahi, Admin login)
//      shuru mein likhi jati hai.
//
// Jo exact NAHI ho sakta (README mein tafseel): asal mic ki
// awaaz/gain/shor, WhatsApp file ki compression, Whisper
// Windows exe vs yahan ka Linux build (model+settings wohi),
// aur ye ke app mein processing ke doran boli hui baat mic
// nahi sunta — file test mein har baat ke baad rukna farz hai.
// ============================================================
namespace VoiceExactTest
{
    class Program
    {
        static string Root;        // pharmacy-software/
        static string WhisperCli;  // linux whisper-cli
        static string Model;       // installer wala model
        static PharmacyDb Db;
        static Sim Sim;

        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            var files = new List<string>();
            string mode = null;    // shuru ka mode: retail (default) / wholesale
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--wholesale") mode = "Wholesale";
                else if (args[i] == "--retail") mode = "Retail";
                else files.Add(args[i]);
            }
            if (files.Count == 0)
            {
                Console.WriteLine("Istemaal: run.sh [--wholesale] voice-file [aur files...]");
                Console.WriteLine("Har file alag test hai (naya khaali bill).");
                return 2;
            }
            Root = FindRoot();
            WhisperCli = Environment.GetEnvironmentVariable("WHISPER_CLI")
                ?? Path.Combine(Root, "..", "voice-exact-test",
                                "whisper.cpp", "build", "bin", "whisper-cli");
            Model = Path.Combine(Root, "dist", "PharmaPro", "voice",
                                 "ggml-base-q5_1.bin");
            if (!File.Exists(WhisperCli))
            {
                Console.WriteLine("whisper-cli nahi mila: " + WhisperCli);
                Console.WriteLine("Pehle build karen (README dekhen) ya WHISPER_CLI set karen.");
                return 2;
            }
            if (!File.Exists(Model))
            {
                Console.WriteLine("Installer wala model nahi mila: " + Model);
                return 2;
            }
            Console.WriteLine("Model (installer wala): " + Model +
                " (" + new FileInfo(Model).Length / 1048576 + " MB)");
            Console.WriteLine("Whisper arguments: -l ur -nt -bs " + Bs() +
                " -bo 1 -t " + Threads() +
                " --prompt <halat ke hisaab se>" +
                (Bs() == "5" && Threads() == "4"
                    ? " (app walay)"
                    : " (SPEED TEST: app se mukhtalif, WHISPER_BS/WHISPER_T env)"));

            foreach (var file in files) RunFile(file, mode);
            return 0;
        }

        static string FindRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 8 && dir != null; i++)
            {
                if (Directory.Exists(Path.Combine(dir, "Pharmacy.Core")) &&
                    Directory.Exists(Path.Combine(dir, "dist")))
                    return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(
                    Path.DirectorySeparatorChar));
            }
            return Directory.GetCurrentDirectory();
        }

        static void RunFile(string file, string mode)
        {
            Console.WriteLine();
            Console.WriteLine("==================================================");
            Console.WriteLine("FILE: " + file);
            if (!File.Exists(file))
            {
                Console.WriteLine("  file nahi mili");
                return;
            }
            // Seed DB ki taaza copy — asal data ko haath nahi.
            string tmp = Path.Combine(Path.GetTempPath(),
                "voice-exact-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            string dbPath = Path.Combine(tmp, "pharmacy.db");
            File.Copy(Path.Combine(Root, "dist", "PharmaPro",
                                   "pharmacy-seed.db"), dbPath);
            Db = new PharmacyDb(dbPath,
                () => new SqliteConnection("Data Source=" + dbPath));
            Sim = new Sim(Db);
            if (mode != null) Sim.SetMode(mode);
            Console.WriteLine("Shuru ki halat: " + Sim.StateText() +
                ", dawaiyan DB mein " + Db.CountMedicines() +
                ", party " + Db.ListParties().Count + " (seed)");

            byte[] pcm = Decode(file, tmp);
            if (pcm == null) { Db.Dispose(); return; }
            // App mein baat 2.2s khamoshi par khatam hoti hai aur
            // woh khamoshi record mein shamil hoti hai; voice note
            // file bolte hi khatam ho jati hai. Shuru mein 1s aur
            // aakhir mein 3s khamoshi jod kar wohi halat banai hai
            // jo mic par hoti (user bol kar chup ho gaya).
            var padded = new byte[32000 + pcm.Length + 96000];
            Array.Copy(pcm, 0, padded, 32000, pcm.Length);
            pcm = padded;
            Console.WriteLine("Note: shuru 1s + aakhir 3s khamoshi jodi hai, jese mic par bol kar chup honay se hoti hai.");
            Console.WriteLine("Awaaz: " + (pcm.Length / 32000.0)
                .ToString("0.0", CultureInfo.InvariantCulture) +
                " second (16kHz mono, app ke mic wala format)");

            var utterances = Segment(pcm);
            if (utterances.Count == 0)
                Console.WriteLine("App is file mein koi baat nahi sunega " +
                    "(khamoshi / awaaz threshold se neeche).");
            int n = 0;
            foreach (var u in utterances)
            {
                n++;
                string wav = Path.Combine(tmp, "utt" + n + ".wav");
                WriteWav(wav, u.Pcm);
                Console.WriteLine();
                Console.WriteLine("-- Baat " + n + ": file ke " +
                    u.StartSec.ToString("0.0", CultureInfo.InvariantCulture) +
                    "s se, record " + (u.Pcm.Length / 32000.0)
                    .ToString("0.0", CultureInfo.InvariantCulture) +
                    " second (2.2s khamoshi samet, jese app record karta hai)");
                var watch = Stopwatch.StartNew();
                string heard = RunWhisper(wav, Sim.WhisperPrompt());
                watch.Stop();
                Console.WriteLine("   Whisper waqt: " +
                    watch.Elapsed.TotalSeconds.ToString("0.0",
                        CultureInfo.InvariantCulture) + " second");
                if (string.IsNullOrWhiteSpace(heard))
                {
                    Console.WriteLine("   Panel: Suna: (saaf nahi)");
                    Console.WriteLine("   Panel: Awaaz saaf nahi aayi — mic ke qareeb se dobara bolen.");
                    continue;
                }
                heard = heard.Trim();
                Console.WriteLine("   Panel: Suna: “" + heard + "”");
                foreach (var c in VoiceParser.Parse(heard))
                    Console.WriteLine("   Log samjha: " + c.Action +
                        (string.IsNullOrEmpty(c.Text) ? "" : " \"" + c.Text + "\"") +
                        DescribeCmd(c));
                string result = Sim.Execute(heard, 0.9);
                foreach (var line in result.Split('\n'))
                    Console.WriteLine("   Panel: " + line);
                Console.WriteLine("   Bill ab: " + Sim.BillText());
            }
            Console.WriteLine();
            Console.WriteLine("AAKHIR MEIN BILL: " + Sim.BillText());
            foreach (var l in Sim.Lines)
                Console.WriteLine("   " + l.Name +
                    " | Dabba " + l.PackQty + " Loose " + l.LooseQty +
                    " FreeDabba " + l.FreeQty + " FreeLoose " + l.FreeLooseQty +
                    " | Rate " + l.Rate + " Disc " + l.DiscountPct +
                    "+" + l.DiscountPct2 + "% GST " + l.GstPct + "%");
            if (Sim.Printed) Console.WriteLine("   >>> PRINT ho gaya hota");
            if (Sim.Saved) Console.WriteLine("   >>> SAVE ho gaya hota");
            Db.Dispose();
            try { Directory.Delete(tmp, true); } catch { }
        }

        static string DescribeCmd(VoiceCommand c)
        {
            var parts = new List<string>();
            if (c.Mode.Length > 0) parts.Add("mode=" + c.Mode);
            if (c.Dabba.HasValue) parts.Add("dabba=" + c.Dabba.Value + (c.BareQty ? "(bare)" : ""));
            if (c.Loose.HasValue) parts.Add("loose=" + c.Loose.Value);
            if (c.FreeDabba.HasValue) parts.Add("freeDabba=" + c.FreeDabba.Value);
            if (c.FreeLoose.HasValue) parts.Add("freeLoose=" + c.FreeLoose.Value);
            if (c.Rate.HasValue) parts.Add("rate=" + c.Rate.Value);
            if (c.Disc1.HasValue) parts.Add("disc1=" + c.Disc1.Value + "%");
            if (c.Disc2.HasValue) parts.Add("disc2=" + c.Disc2.Value + "%");
            if (c.Gst.HasValue) parts.Add("gst=" + c.Gst.Value + "%");
            if (c.Number.HasValue) parts.Add("number=" + c.Number.Value);
            return parts.Count == 0 ? "" : " [" + string.Join(" ", parts.ToArray()) + "]";
        }

        // WhatsApp file -> app ke mic wala format. App mein mic
        // raw PCM deta hai; file compressed hai, ye farq README mein.
        static byte[] Decode(string file, string tmp)
        {
            string wav = Path.Combine(tmp, "in.wav");
            var psi = new ProcessStartInfo("ffmpeg",
                "-v error -y -i \"" + file +
                "\" -ar 16000 -ac 1 -c:a pcm_s16le \"" + wav + "\"")
            { UseShellExecute = false, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                string err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0 || !File.Exists(wav))
                {
                    Console.WriteLine("  ffmpeg decode fail: " + err.Trim());
                    return null;
                }
            }
            var bytes = File.ReadAllBytes(wav);
            // WAV header ke baad PCM (data chunk dhoondo)
            for (int i = 0; i + 8 < bytes.Length; i++)
            {
                if (bytes[i] == 'd' && bytes[i + 1] == 'a' &&
                    bytes[i + 2] == 't' && bytes[i + 3] == 'a')
                {
                    int len = BitConverter.ToInt32(bytes, i + 4);
                    len = Math.Min(len, bytes.Length - i - 8);
                    var pcm = new byte[len];
                    Array.Copy(bytes, i + 8, pcm, 0, len);
                    return pcm;
                }
            }
            Console.WriteLine("  WAV mein data nahi mila");
            return null;
        }

        class Utterance { public byte[] Pcm; public double StartSec; }

        // CaptureUtterance wala wohi rasta: Core ki VoiceVad
        // (app bhi yehi istemal karta hai) + TrimAndCompress.
        // Har baat ke baad naya capture, bilkul AutoListenLoop.
        static List<Utterance> Segment(byte[] pcm)
        {
            const int bufBytes = 3200;   // 0.1 second
            var result = new List<Utterance>();
            int pos = 0;
            int totalBufs = pcm.Length / bufBytes;
            while (pos < totalBufs)
            {
                var vad = new VoiceVad();
                var preRoll = new Queue<byte[]>();
                var rec = new MemoryStream();
                int startBuf = pos;
                bool done = false, giveUp = false;
                while (pos < totalBufs && !done)
                {
                    var data = new byte[bufBytes];
                    Array.Copy(pcm, pos * bufBytes, data, 0, bufBytes);
                    pos++;
                    var act = vad.Feed(Rms(data));
                    if (act == VoiceVadAction.Wait)
                    {
                        preRoll.Enqueue(data);
                        while (preRoll.Count > 8) preRoll.Dequeue();
                        if (vad.WaitBufs > 600) { giveUp = true; done = true; }
                    }
                    else if (act == VoiceVadAction.Start)
                    {
                        startBuf = pos - 1 - preRoll.Count;
                        foreach (var b in preRoll) rec.Write(b, 0, b.Length);
                        preRoll.Clear();
                        rec.Write(data, 0, data.Length);
                    }
                    else
                    {
                        rec.Write(data, 0, data.Length);
                        if (act == VoiceVadAction.Finished) done = true;
                        if (rec.Length > 32000 * 30) done = true;
                    }
                }
                if (vad.Speaking && vad.SpeechBufs >= 2)
                {
                    byte[] raw = rec.ToArray();
                    byte[] send = VoiceAudio.TrimAndCompress(
                        raw, vad.NoiseFloor);
                    Console.WriteLine("   VAD: record " +
                        (raw.Length / 32000.0).ToString("0.0",
                            CultureInfo.InvariantCulture) +
                        "s, Whisper ko " +
                        (send.Length / 32000.0).ToString("0.0",
                            CultureInfo.InvariantCulture) +
                        "s (shor " + (int)vad.NoiseFloor +
                        ", bulandi " + (int)vad.SpeechPeak + ")");
                    result.Add(new Utterance
                    { Pcm = send, StartSec = startBuf * 0.1 });
                }
                else if (!giveUp && pos >= totalBufs) break;
                if (pos >= totalBufs) break;
            }
            return result;
        }

        static double Rms(byte[] data)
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

        static void WriteWav(string path, byte[] pcm)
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

        // Speed test ke liye env se badal sakte hain; default
        // app walay hi hain (-bs 5 -t 4). App badle to yahan
        // default bhi badlen.
        static string Bs()
        {
            return Environment.GetEnvironmentVariable("WHISPER_BS") ?? "5";
        }
        static string Threads()
        {
            return Environment.GetEnvironmentVariable("WHISPER_T") ?? "4";
        }

        // RunWhisper ke wohi arguments, wohi tareeqa: app
        // arguments UTF-8 file ("@file") se deta hai kyunke
        // Windows command-line par Urdu prompt "???" ban
        // jata tha (v1.47 log). Sirf exe Linux wala hai,
        // model file installer wali wohi hai.
        static string RunWhisper(string wav, string prompt)
        {
            string outBase = wav + ".out";
            var whisperArgs = new[]
            {
                "-m", Model, "-f", wav,
                "-l", "ur", "-nt", "-bs", Bs(), "-bo", "1",
                "-nf", "-ac",
                VoiceAudio.AudioContextFor(
                    Math.Max(0, new FileInfo(wav).Length - 44) / 32000.0)
                    .ToString(CultureInfo.InvariantCulture),
                "-t", Threads(),
                "--prompt", prompt.Replace('\r', ' ').Replace('\n', ' '),
                "-otxt", "-of", outBase
            };
            string argsFile = wav + ".args.txt";
            File.WriteAllLines(argsFile, whisperArgs,
                new UTF8Encoding(false));
            var psi = new ProcessStartInfo(WhisperCli,
                "@\"" + argsFile + "\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var proc = Process.Start(psi))
            {
                var stdout = proc.StandardOutput.ReadToEndAsync();
                var stderr = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(120000))
                {
                    try { proc.Kill(); } catch { }
                    return null;
                }
                stdout.Wait(); stderr.Wait();
                // Whisper ki apni timing taqseem (model load vs
                // encode/decode) — speed test mein kaam ati hai.
                foreach (var line in stderr.Result.Split('\n'))
                {
                    string l = line.Trim();
                    if (l.Contains("load time") || l.Contains("fallbacks") ||
                        l.Contains("mel time") || l.Contains("sample time") ||
                        l.Contains("encode time") || l.Contains("decode time") ||
                        l.Contains("batchd time") || l.Contains("prompt time") ||
                        l.Contains("total time"))
                        Console.WriteLine("   Timing: " + l);
                }
                string txt = outBase + ".txt";
                if (File.Exists(txt))
                {
                    string text = File.ReadAllText(txt, Encoding.UTF8);
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
                return stdout.Result;
            }
        }
    }
}
