using System;
using System.Collections.Generic;

namespace Pharmacy.Core
{
    // ============================================================
    // Voice activity detection (bolna shuru / khamoshi par khatam)
    // + Whisper ko bhejne se pehle audio trim/compress.
    //
    // ROOT FIX (FAISAL ka log 2026-12-17, v1.46): mic khulte hi
    // recording shuru ho gayi, 30.1 second (poori had) record hua,
    // phir Whisper ko 34.1 second lage aur suna bhi ghalat
    // ("حول سیل بل بناو حول سیل بل بنای بنای"). Doosri dafa bhi
    // 30.1 second. Yani bolne ke baad jawab minute se zyada mein
    // aya aur koi feedback bhi nahi mila ke suna ja raha hai.
    //
    // Wajah purani VAD mein thi:
    //  1. noiseFloor 120 se shuru hota tha aur startThresh kam se
    //     kam 280 tha. Dukaan/mic ka aam shor (pankha, mic gain)
    //     is se zyada ho to PEHLA buffer hi "bolna shuru" ban
    //     jata tha — shor ki satah naapne ka mauqa hi nahi milta
    //     tha, kyunke threshold se upar wale buffer par floor
    //     update hi nahi hota tha.
    //  2. Bolne ke doran noiseFloor jam (freeze) ho jata tha aur
    //     khamoshi ki had startThresh*0.6 (takreeban 252) thi.
    //     Aam shor is se zyada ho to khamoshi kabhi ginni hi nahi
    //     jati thi — recording sirf 30s ki had par rukti thi.
    //  3. Phir 30s ka shor-bhara audio Whisper par jata tha:
    //     temperature fallback (log mein 3 fallbacks) se decode
    //     baar baar hua, 34 second lage, aur shor par model ne
    //     wohi jumla dohrana shuru kar diya.
    //
    // Nayi VAD:
    //  - Bolne se pehle har buffer par shor ki satah tezi se
    //    naapi jati hai. Bolna tab shuru hota hai jab awaaz shor
    //    se wazeh zyada (3 guna, kam se kam 320 RMS) lagataar
    //    2 buffer (0.2s) rahe. Lagataar shor khud apni satah
    //    barha deta hai, is liye shor bolna nahi banta.
    //  - Bolne ke doran khamoshi ki had shor ki satah aur boli
    //    gayi awaaz ki bulandi dono se banti hai, aur khamoshi
    //    wale buffer par shor ki satah bhi taza hoti rehti hai.
    //  - 2.2s khamoshi = baat khatam (dawaiyon ke beech FAISAL
    //    ki awaaz mein 1.3-2.1s khamoshi hoti hai).
    // Yehi class app, exact test aur unit tests teeno istemal
    // karte hain — test wala rasta aur software wala rasta ek hi.
    // ============================================================
    public enum VoiceVadAction
    {
        Wait = 0,     // abhi bolna shuru nahi (pre-roll mein rakhen)
        Start = 1,    // bolna shuru — pre-roll + ye buffer likhen
        Speech = 2,   // bolne ke doran ka buffer likhen
        Finished = 3  // khamoshi poori — ye buffer likh kar khatam
    }

    public class VoiceVad
    {
        public bool Speaking { get; private set; }
        public double NoiseFloor { get; private set; }
        public double SpeechPeak { get; private set; }
        public double SpeechLevel { get; private set; }
        public int SpeechBufs { get; private set; }
        public int SilenceBufs { get; private set; }
        public int WaitBufs { get; private set; }
        public double LastRms { get; private set; }

        private int _candidates;
        private readonly List<double> _calib = new List<double>();

        public VoiceVad()
        {
            NoiseFloor = 120;
        }

        public double StartThreshold
        {
            get { return Math.Max(320, NoiseFloor * 3.0); }
        }

        public double SilenceThreshold
        {
            get
            {
                // Bulandi (peak) par had na rakhen: ek tez
                // lafz peak 17000 kar deta hai, phir halki
                // awaaz bhi khamoshi ginni jati hai aur jumla
                // beech mein kat jata hai (exact test
                // 2026-12-17). Aam boli gayi satah (level)
                // istemal karen.
                double level = SpeechLevel > 0 ? SpeechLevel
                                               : SpeechPeak;
                double t = Math.Max(NoiseFloor * 1.7,
                                    Math.Max(level * 0.15, 200));
                if (level > 0)
                    t = Math.Min(t, Math.Max(200, level * 0.45));
                return t;
            }
        }

        // Ek 0.1s buffer ka RMS den.
        public VoiceVadAction Feed(double rms)
        {
            LastRms = rms;
            // Pehle 0.5s shor naapen. Lagataar shor (pankha/mic
            // gain) calibration mein apni satah bana leta hai,
            // phir bolna nahi banta. Calibration ke doran hi
            // bolna shuru ho jaye to awaaz shor se wazeh zyada
            // hogi — pre-roll mein woh hissa mehfooz hai, wahin
            // se bolna shuru mana jayega.
            if (!Speaking && _calib.Count < 5)
            {
                _calib.Add(rms);
                WaitBufs++;
                if (_calib.Count < 5) return VoiceVadAction.Wait;
                var sorted = new List<double>(_calib);
                sorted.Sort();
                double low = sorted[1], high = sorted[4];
                if (high > Math.Max(700, low * 3))
                {
                    NoiseFloor = Math.Max(30, low);
                    Speaking = true;
                    SpeechBufs = 2;
                    SpeechPeak = high;
                    SpeechLevel = high;
                    return VoiceVadAction.Start;
                }
                NoiseFloor = Math.Max(30, sorted[3]);
                return VoiceVadAction.Wait;
            }
            if (!Speaking)
            {
                WaitBufs++;
                if (rms > StartThreshold)
                {
                    _candidates++;
                    if (_candidates >= 2)
                    {
                        Speaking = true;
                        SpeechBufs = _candidates;
                        SilenceBufs = 0;
                        SpeechPeak = rms;
                        SpeechLevel = rms;
                        return VoiceVadAction.Start;
                    }
                    return VoiceVadAction.Wait;
                }
                _candidates = 0;
                // Shor ki satah tezi se naapen: neeche jaye to
                // foran, upar jaye to bhi jaldi (0.25) taake
                // lagataar shor bolna na ban jaye. Bolne ki
                // asal awaaz achanak 3 guna se zyada ati hai,
                // woh candidate ban kar floor ko nahi khaati.
                NoiseFloor = rms < NoiseFloor
                    ? rms
                    : NoiseFloor * 0.75 + rms * 0.25;
                if (NoiseFloor < 30) NoiseFloor = 30;
                return VoiceVadAction.Wait;
            }

            if (rms > SpeechPeak) SpeechPeak = rms;
            else SpeechPeak *= 0.998;
            if (rms > SilenceThreshold)
            {
                SpeechLevel = SpeechLevel <= 0 ? rms
                    : SpeechLevel * 0.85 + rms * 0.15;
                SpeechBufs++;
                SilenceBufs = 0;
                return VoiceVadAction.Speech;
            }
            SilenceBufs++;
            // Khamoshi wale buffer se shor ki satah taza rakhen
            // (pankha tez ho jaye to bhi khamoshi pehchani jaye).
            if (rms < NoiseFloor * 1.5)
                NoiseFloor = NoiseFloor * 0.9 + rms * 0.1;
            if (SilenceBufs >= 22) return VoiceVadAction.Finished;
            return VoiceVadAction.Speech;
        }
    }

    public static class VoiceAudio
    {
        // 16kHz mono 16-bit PCM ke 0.1s frame ka RMS.
        public static double FrameRms(byte[] pcm, int offset, int bytes)
        {
            int n = bytes / 2;
            if (n <= 0) return 0;
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                short v = (short)(pcm[offset + i * 2] |
                                  (pcm[offset + i * 2 + 1] << 8));
                sum += (double)v * v;
            }
            return Math.Sqrt(sum / n);
        }

        // Whisper ko bhejne se pehle: shuru/aakhir ki khamoshi
        // kaaten aur beech ki lambi khamoshi 0.8s tak chhoti
        // karen. 30s ke shor-bhare audio par Whisper 34s leta
        // tha aur jumla dohrata tha; chhota saaf audio tez bhi
        // hai aur sahi bhi. Lafz ke aas paas 0.2s jagah rehti
        // hai taake shuru/aakhir ka harf na kate.
        public static byte[] TrimAndCompress(byte[] pcm, double noiseFloor)
        {
            const int frame = 3200; // 0.1s
            int frames = pcm.Length / frame;
            if (frames <= 4) return pcm;
            double thresh = Math.Max(220, noiseFloor * 1.7);
            var loud = new bool[frames];
            double peak = 0;
            var rms = new double[frames];
            for (int i = 0; i < frames; i++)
            {
                rms[i] = FrameRms(pcm, i * frame, frame);
                if (rms[i] > peak) peak = rms[i];
            }
            // Awaaz halki ho to had bulandi ke hisaab se neeche
            // rakhen warna poora jumla kat jayega.
            thresh = Math.Min(thresh, Math.Max(160, peak * 0.18));
            for (int i = 0; i < frames; i++) loud[i] = rms[i] > thresh;
            int first = -1, last = -1;
            for (int i = 0; i < frames; i++)
                if (loud[i]) { if (first < 0) first = i; last = i; }
            if (first < 0) return pcm; // kuch saaf nahi, waisa hi bhejen
            first = Math.Max(0, first - 3);
            last = Math.Min(frames - 1, last + 5);
            var keep = new List<int>();
            int quietRun = 0;
            for (int i = first; i <= last; i++)
            {
                if (loud[i]) { quietRun = 0; keep.Add(i); }
                else
                {
                    quietRun++;
                    if (quietRun <= 8) keep.Add(i); // 0.8s khamoshi bas
                }
            }
            var outPcm = new byte[keep.Count * frame];
            for (int k = 0; k < keep.Count; k++)
                Array.Copy(pcm, keep[k] * frame, outPcm, k * frame, frame);
            return outPcm;
        }

        // Whisper audio context: 1500 = 30s. Chhote jumle par
        // poora context encode karna hi susti hai (test: 2s ke
        // jumle par -ac 512 se waqt aadha, transcript wohi).
        // Lambai ke hisaab se rakhen, hamesha kuch jagah zyada;
        // boht chhota context lambe jumle ko bigaar deta hai
        // (test mein dohrana shuru ho gaya tha), is liye had
        // 512 se neeche kabhi nahi.
        public static int AudioContextFor(double seconds)
        {
            int ac = (int)Math.Ceiling((seconds + 4) * 50);
            if (ac < 512) ac = 512;
            if (ac > 1500) ac = 1500;
            return ac;
        }
    }
}
