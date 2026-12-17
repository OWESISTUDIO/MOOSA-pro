using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Pharmacy.Core;

namespace Pharmacy.App
{
    // Machine fingerprint.
    //
    // ROOT CAUSE of "activate kiya, update kiya, phir code mang raha hai":
    // the old fingerprint included the FIRST network adapter's MAC.
    // Windows does not guarantee adapter enumeration order — a reboot,
    // update, VPN/virtual adapter or Wi-Fi/Ethernet change can put a
    // different adapter first, the PC Code changed, and the stored
    // Forever code no longer matched this PC.
    //
    // Fix: the PC Code shown now comes from a STABLE binding
    // (Windows MachineGuid + system-drive volume serial, no MAC), and
    // verification accepts every legacy variant this PC may have had
    // (each adapter's MAC, no MAC, GUID/MAC and volume/MAC pairs), so
    // codes issued before this fix keep working on the same PC forever.
    public static class MachineId
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool GetVolumeInformation(string root, StringBuilder volName,
            int volNameSize, out uint serial, out uint maxLen, out uint flags,
            StringBuilder fsName, int fsNameSize);

        private static string VolumeSerial()
        {
            try
            {
                string root = Path.GetPathRoot(Environment.SystemDirectory);
                uint serial, maxLen, flags;
                var vol = new StringBuilder(64); var fs = new StringBuilder(64);
                if (GetVolumeInformation(root, vol, vol.Capacity, out serial, out maxLen, out flags, fs, fs.Capacity))
                    return serial.ToString("X8");
            }
            catch { }
            return "";
        }

        private static string MachineGuid()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    if (key != null) return Convert.ToString(key.GetValue("MachineGuid")) ?? "";
            }
            catch { }
            return "";
        }

        private static List<string> AllMacs()
        {
            var macs = new List<string>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                        var mac = nic.GetPhysicalAddress().ToString();
                        if (!string.IsNullOrEmpty(mac) && mac != "000000000000" &&
                            !macs.Contains(mac)) macs.Add(mac);
                    }
                    catch { /* ek adapter kharab ho to baqi phir bhi milen */ }
                }
            }
            catch { }
            return macs;
        }

        private static byte[] Hash(string raw)
        {
            using (var sha = SHA256.Create())
                return sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
        }

        private static List<byte[]> _bindings;
        private static byte[] _stableHash;

        private static void Build()
        {
            if (_bindings != null) return;
            string guid = MachineGuid();
            string volume = VolumeSerial();
            var macs = AllMacs();

            // Stable identity: no MAC, so adapter order can never change it.
            // Only when Windows gives neither GUID nor volume do we fall
            // back to the sorted MAC set (still order-independent).
            string stableRaw = (!string.IsNullOrEmpty(guid) || !string.IsNullOrEmpty(volume))
                ? "PharmaPro|stable|" + guid + "|" + volume
                : "PharmaPro|stable-macs|" + string.Join(",", Sorted(macs));
            _stableHash = Hash(stableRaw);

            var seen = new HashSet<string>();
            _bindings = new List<byte[]>();
            Action<string> add = delegate(string raw)
            {
                var binding = Licensing.PcBinding(Hash(raw));
                if (seen.Add(Licensing.ToHex(binding))) _bindings.Add(binding);
            };
            add(stableRaw);
            // Legacy exact format, once per adapter + no-adapter: whichever
            // adapter used to be "first", its code still verifies.
            foreach (var mac in macs) add("PharmaPro|" + guid + "|" + volume + "|" + mac);
            add("PharmaPro|" + guid + "|" + volume + "|");
            // Partial-identity variants: Windows reinstall (new GUID) or
            // disk format (new volume) alone must not orphan a paid code.
            foreach (var mac in macs)
            {
                if (!string.IsNullOrEmpty(guid)) add("PharmaPro|guid-mac|" + guid + "|" + mac);
                if (!string.IsNullOrEmpty(volume)) add("PharmaPro|volume-mac|" + volume + "|" + mac);
            }
            if (!string.IsNullOrEmpty(guid)) add("PharmaPro|guid|" + guid);
            if (!string.IsNullOrEmpty(volume)) add("PharmaPro|volume|" + volume);
        }

        private static List<string> Sorted(List<string> values)
        {
            var copy = new List<string>(values);
            copy.Sort(StringComparer.Ordinal);
            return copy;
        }

        public static byte[] FingerprintHash { get { Build(); return _stableHash; } }
        public static byte[] Binding { get { Build(); return Licensing.PcBinding(_stableHash); } }
        // Every binding a code for this PC may have been issued against.
        public static List<byte[]> AllBindings { get { Build(); return _bindings; } }
        public static string PcCode { get { Build(); return Licensing.PcCode(_stableHash); } }
    }

    // License state lives in %AppData%\PharmaPro\license.dat, mirrored
    // in DB settings AND machine-wide in %ProgramData%\PharmaPro, so an
    // update, a different Windows user, a deleted copy or a restored old
    // backup can never make a paid PC ask for activation again. Every
    // copy is read; whichever copy holds a code that verifies for this
    // PC wins and is rewritten into all mirrors.
    public static class LicenseGate
    {
        public static LicenseInfo Current { get; private set; }

        private static string StatePath { get { return Path.Combine(App.DataFolder, "license.dat"); } }

        private static string CommonStatePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "PharmaPro", "license.dat");
            }
        }

        // Folders older/other builds may have activated in. Only a code
        // that verifies for THIS PC is ever taken from them.
        private static List<string> LegacyStatePaths()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return new List<string>
            {
                Path.Combine(appData, "MOOSApro", "license.dat"),
                Path.Combine(appData, "MOOSApro-Nordic-Preview", "license.dat"),
                Path.Combine(common, "MOOSApro", "license.dat"),
            };
        }

        private static Dictionary<string, string> ReadState(string path)
        {
            var d = new Dictionary<string, string>();
            try
            {
                if (File.Exists(path))
                    foreach (var line in File.ReadAllLines(path))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
            }
            catch { }
            return d;
        }

        // Atomic + flushed to disk: the installer force-kills a running
        // MOOSApro during update, and a half-written license.dat was
        // another way activation "bhool" jata tha.
        private static bool WriteState(string path, Dictionary<string, string> d)
        {
            string tmp = null;
            try
            {
                string dir = Path.GetDirectoryName(path);
                Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                foreach (var kv in d) sb.AppendLine(kv.Key + "=" + kv.Value);
                tmp = Path.Combine(dir, "license-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var bytes = Encoding.UTF8.GetBytes(sb.ToString());
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
                tmp = null;
                return true;
            }
            catch { return false; }
            finally
            {
                try { if (tmp != null && File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        private static DateTime? ParseDate(string s)
        {
            DateTime v;
            return s != null && DateTime.TryParseExact(s, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out v) ? (DateTime?)v : null;
        }
        private static string Fmt(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        private static void AddCode(List<string> codes, string code)
        {
            if (!string.IsNullOrWhiteSpace(code) && !codes.Contains(code.Trim()))
                codes.Add(code.Trim());
        }

        // Call once at startup (after DB open). Updates trial/last-seen, returns status.
        public static LicenseInfo EvaluateAndStamp()
        {
            var today = DateTime.Today;
            var state = ReadState(StatePath);
            var common = ReadState(CommonStatePath);

            DateTime? trialStart = null;
            foreach (var candidate in new[]
            {
                state.ContainsKey("trial_start") ? ParseDate(state["trial_start"]) : null,
                common.ContainsKey("trial_start") ? ParseDate(common["trial_start"]) : null,
                ParseDate(App.Db.GetSetting("license_trial_start", "")),
            })
                if (candidate.HasValue && (!trialStart.HasValue || candidate.Value < trialStart.Value))
                    trialStart = candidate;
            if (!trialStart.HasValue) trialStart = today;

            DateTime? lastSeen = null;
            foreach (var candidate in new[]
            {
                state.ContainsKey("last_seen") ? ParseDate(state["last_seen"]) : null,
                common.ContainsKey("last_seen") ? ParseDate(common["last_seen"]) : null,
                ParseDate(App.Db.GetSetting("license_last_seen", "")),
            })
                if (candidate.HasValue && (!lastSeen.HasValue || candidate.Value > lastSeen.Value))
                    lastSeen = candidate;
            if (!lastSeen.HasValue) lastSeen = today;

            // Har copy ka code try karo — ek khaali/kharab copy valid
            // code ko chhupa na sake.
            var codes = new List<string>();
            AddCode(codes, state.ContainsKey("code") ? state["code"] : null);
            AddCode(codes, App.Db.GetSetting("license_code", ""));
            AddCode(codes, common.ContainsKey("code") ? common["code"] : null);
            foreach (var legacy in LegacyStatePaths())
            {
                var legacyState = ReadState(legacy);
                AddCode(codes, legacyState.ContainsKey("code") ? legacyState["code"] : null);
            }

            Current = Licensing.Evaluate(today, trialStart.Value, lastSeen.Value,
                codes, MachineId.AllBindings);

            // Stamp: trial start fixed forever; last-seen only moves forward.
            // Winning code har mirror mein dobara likho taake agli update /
            // agla open kisi ek copy par nirbhar na ho.
            string keepCode = Current.ActivationCodeUsed ??
                (codes.Count > 0 ? codes[0] : null);
            var newSeen = today > lastSeen.Value ? today : lastSeen.Value;
            foreach (var target in new[] { state, common })
            {
                target["trial_start"] = Fmt(trialStart.Value);
                target["last_seen"] = Fmt(newSeen);
                if (!string.IsNullOrWhiteSpace(keepCode)) target["code"] = keepCode.Trim();
            }
            WriteState(StatePath, state);
            WriteState(CommonStatePath, common);
            try
            {
                App.Db.SetSetting("license_trial_start", Fmt(trialStart.Value));
                App.Db.SetSetting("license_last_seen", Fmt(newSeen));
                if (!string.IsNullOrWhiteSpace(keepCode))
                    App.Db.SetSetting("license_code", keepCode.Trim());
                App.Db.Checkpoint();
            }
            catch { }
            return Current;
        }

        // Activation tabhi kamyab mano jab code save + read-back verify
        // ho jaye — warna "activated" dikha kar agle open par phir
        // mangna hi asal bug tha.
        private static bool PersistCode(string code)
        {
            code = code.Trim();
            bool fileOk = false, dbOk = false;
            foreach (var path in new[] { StatePath, CommonStatePath })
            {
                var state = ReadState(path);
                state["code"] = code;
                if (WriteState(path, state) &&
                    ReadState(path).ContainsKey("code") &&
                    ReadState(path)["code"] == code)
                    fileOk = true;
            }
            try
            {
                App.Db.SetSetting("license_code", code);
                App.Db.Checkpoint();
                dbOk = App.Db.GetSetting("license_code", "") == code;
            }
            catch { }
            return fileOk || dbOk;
        }

        // Try to activate with a pasted code. Returns null on success, error text otherwise.
        public static string TryActivate(string code)
        {
            var info = Licensing.VerifyCode(code, MachineId.AllBindings, DateTime.Today);
            if (info == null)
                return "Ye activation code is computer ke liye sahi nahi hai.\n" +
                       "Check karen ke code poora copy hua hai aur PC Code wahi bheja tha jo neeche likha hai.";
            if (info.Status == LicenseStatus.LicenseExpired)
                return "Is code ki muddat khatam ho chuki hai (" +
                       info.Expiry.Value.ToString("dd MMM yyyy") + "). Naya code len.";
            if (!PersistCode(code))
                return "Activation save nahi ho saka. Software band karke dobara kholen, " +
                       "phir code dalen — agar phir bhi ye aye to ye message bhej den.";
            Current = info;
            return null;
        }

        public static string StatusText(LicenseInfo info)
        {
            if (info == null) return "";
            switch (info.Status)
            {
                case LicenseStatus.Licensed:
                    return info.IsLifetime
                        ? "MOOSApro activated hai — Lifetime license."
                        : "MOOSApro activated hai — expiry " + info.Expiry.Value.ToString("dd MMM yyyy") +
                          " (" + info.DaysLeft + " din baqi).";
                case LicenseStatus.Trial:
                    return "Trial chal raha hai — " + info.DaysLeft + " din baqi hain. " +
                           "Activation ke liye apna PC Code bhej kar code len.";
                case LicenseStatus.TrialExpired:
                    return "Trial khatam ho gaya hai. Software istemal karne ke liye activation code dalen. " +
                           "Aap ka data bilkul mehfooz hai.";
                case LicenseStatus.LicenseExpired:
                    return "License ki muddat khatam ho gayi hai (" +
                           info.Expiry.Value.ToString("dd MMM yyyy") + "). Naya code dalen — data mehfooz hai.";
                case LicenseStatus.ClockTampered:
                    return "Computer ki date peeche lag rahi hai. Date theek karke software dobara chalayen.";
                default:
                    return "Activation code sahi nahi hai. Sahi code dalen.";
            }
        }
    }

    // Activation screen: shown when locked/expired, and from Admin settings to renew.
    public class ActivationWindow : Window
    {
        public bool WasActivated { get; private set; }
        private readonly TextBox _codeBox;
        private readonly TextBlock _status;

        public ActivationWindow(bool allowContinueTrial)
        {
            Title = "MOOSApro — Activation";
            Width = 560; Height = 600;
            SizeToContent = SizeToContent.Height;
            MaxHeight = SystemParameters.WorkArea.Height - 16;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = Ui.Bg;

            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            panel.Children.Add(Ui.T("MOOSApro Activation", 22, true, Ui.Ink));
            _status = Ui.T(LicenseGate.StatusText(LicenseGate.Current), 15, false, Ui.Ink, true);
            _status.Margin = new Thickness(0, 10, 0, 18);
            panel.Children.Add(_status);

            panel.Children.Add(Ui.T("Is computer ka PC Code:", 14, true, Ui.Muted));
            var pcRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
            var pcText = Ui.T(MachineId.PcCode, 24, true, Ui.Ink);
            pcText.FontFamily = new System.Windows.Media.FontFamily("Consolas");
            pcRow.Children.Add(pcText);
            var copy = Ui.Btn("Copy", "OutlineBtn");
            copy.MinHeight = 44; copy.Margin = new Thickness(16, 0, 0, 0);
            copy.Click += delegate
            {
                try { Clipboard.SetText(MachineId.PcCode); Ui.Info("PC Code copy ho gaya:\n" + MachineId.PcCode); }
                catch { }
            };
            pcRow.Children.Add(copy);
            panel.Children.Add(pcRow);
            var how = Ui.T("Ye PC Code WhatsApp par bhejen, badle mein activation code milega. " +
                           "Code sirf isi computer par chalega.", 13.5, false, Ui.Muted, true);
            how.Margin = new Thickness(0, 0, 0, 20);
            panel.Children.Add(how);

            panel.Children.Add(Ui.T("Activation Code yahan paste karen:", 14, true, Ui.Muted));
            _codeBox = Ui.Input("", 15);
            _codeBox.MinHeight = 84;
            _codeBox.AcceptsReturn = true;
            _codeBox.TextWrapping = TextWrapping.Wrap;
            _codeBox.FontFamily = new System.Windows.Media.FontFamily("Consolas");
            _codeBox.Margin = new Thickness(0, 6, 0, 16);
            panel.Children.Add(_codeBox);

            var activate = Ui.Btn("Activate Karen");
            activate.MinHeight = 54;
            activate.Click += delegate
            {
                string err = LicenseGate.TryActivate(_codeBox.Text);
                if (err != null) { Ui.Err(err); return; }
                WasActivated = true;
                Ui.Info(LicenseGate.StatusText(LicenseGate.Current));
                Close();
            };
            panel.Children.Add(activate);

            if (allowContinueTrial)
            {
                // Ye window app ke andar se khuli hai (trial chip /
                // Settings renew) — yahan se poora software band NAHI
                // hona chahiye, sirf ye window band ho. Pehle "Band
                // Karen" yahan bhi Shutdown kar deta tha. Label bhi
                // halat ke hisaab se: activated/renew par "Trial" wala
                // label ghalat tha.
                bool onTrial = LicenseGate.Current != null &&
                    LicenseGate.Current.Status == LicenseStatus.Trial;
                var cont = Ui.Btn(onTrial
                    ? "Abhi Trial Mein Chalayen" : "Wapis Jayen", "OutlineBtn");
                cont.MinHeight = 50; cont.Margin = new Thickness(0, 12, 0, 0);
                cont.Click += delegate { Close(); };
                panel.Children.Add(cont);
            }
            else
            {
                // Sirf asal license gate (trial/license khatam, login se
                // pehle) par "Band Karen" = software band.
                var exit = Ui.Btn("Band Karen", "GhostBtn");
                exit.MinHeight = 46; exit.Margin = new Thickness(0, 12, 0, 0);
                exit.Click += delegate { Application.Current.Shutdown(); };
                panel.Children.Add(exit);
            }

            Content = Ui.Card(panel, 6);
            PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e)
            {
                // Code wala khaana multiline hai (paste ke liye), is liye
                // Enter nayi line hai; Ctrl+Enter = Activate.
                if (e.Key == System.Windows.Input.Key.Enter &&
                    !Ui.EnterOnFocusedButton(e) &&
                    (System.Windows.Input.Keyboard.Modifiers &
                     System.Windows.Input.ModifierKeys.Control) ==
                    System.Windows.Input.ModifierKeys.Control)
                {
                    activate.RaiseEvent(new RoutedEventArgs(
                        System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    e.Handled = true;
                }
                else if (allowContinueTrial &&
                         e.Key == System.Windows.Input.Key.Escape)
                { Close(); e.Handled = true; }
            };
            Loaded += delegate { _codeBox.Focus(); };
        }
    }
}
