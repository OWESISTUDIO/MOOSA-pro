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
    // Machine fingerprint: Windows MachineGuid + system-drive volume serial + first MAC.
    // Stable across app reinstalls; a copied database on another PC won't match.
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

        private static string FirstMac()
        {
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var mac = nic.GetPhysicalAddress().ToString();
                    if (!string.IsNullOrEmpty(mac) && mac != "000000000000") return mac;
                }
            }
            catch { }
            return "";
        }

        private static byte[] _hash;
        public static byte[] FingerprintHash
        {
            get
            {
                if (_hash == null)
                {
                    string raw = "PharmaPro|" + MachineGuid() + "|" + VolumeSerial() + "|" + FirstMac();
                    using (var sha = SHA256.Create())
                        _hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                }
                return _hash;
            }
        }
        public static byte[] Binding { get { return Licensing.PcBinding(FingerprintHash); } }
        public static string PcCode { get { return Licensing.PcCode(FingerprintHash); } }
    }

    // License state lives in %AppData%\MOOSApro\license.dat AND mirrored in DB
    // settings (earliest trial start / latest last-seen wins), so deleting one
    // copy or restoring an old backup does not reset the trial.
    public static class LicenseGate
    {
        public static LicenseInfo Current { get; private set; }

        private static string StatePath { get { return Path.Combine(App.DataFolder, "license.dat"); } }

        private static Dictionary<string, string> ReadState()
        {
            var d = new Dictionary<string, string>();
            try
            {
                if (File.Exists(StatePath))
                    foreach (var line in File.ReadAllLines(StatePath))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
            }
            catch { }
            return d;
        }

        private static void WriteState(Dictionary<string, string> d)
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var kv in d) sb.AppendLine(kv.Key + "=" + kv.Value);
                File.WriteAllText(StatePath, sb.ToString());
            }
            catch { }
        }

        private static DateTime? ParseDate(string s)
        {
            DateTime v;
            return s != null && DateTime.TryParseExact(s, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out v) ? (DateTime?)v : null;
        }
        private static string Fmt(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        // Call once at startup (after DB open). Updates trial/last-seen, returns status.
        public static LicenseInfo EvaluateAndStamp()
        {
            var today = DateTime.Today;
            var state = ReadState();

            DateTime? trialFile = state.ContainsKey("trial_start") ? ParseDate(state["trial_start"]) : null;
            DateTime? trialDb = ParseDate(App.Db.GetSetting("license_trial_start", ""));
            DateTime trialStart = trialFile ?? trialDb ?? today;
            if (trialDb.HasValue && trialDb.Value < trialStart) trialStart = trialDb.Value;
            if (trialFile.HasValue && trialFile.Value < trialStart) trialStart = trialFile.Value;

            DateTime? seenFile = state.ContainsKey("last_seen") ? ParseDate(state["last_seen"]) : null;
            DateTime? seenDb = ParseDate(App.Db.GetSetting("license_last_seen", ""));
            DateTime lastSeen = seenFile ?? seenDb ?? today;
            if (seenDb.HasValue && seenDb.Value > lastSeen) lastSeen = seenDb.Value;
            if (seenFile.HasValue && seenFile.Value > lastSeen) lastSeen = seenFile.Value;

            string code = state.ContainsKey("code") ? state["code"] : App.Db.GetSetting("license_code", "");

            Current = Licensing.Evaluate(today, trialStart, lastSeen, code, MachineId.Binding);

            // Stamp: trial start fixed forever; last-seen only moves forward.
            state["trial_start"] = Fmt(trialStart);
            var newSeen = today > lastSeen ? today : lastSeen;
            state["last_seen"] = Fmt(newSeen);
            if (!string.IsNullOrWhiteSpace(code)) state["code"] = code.Trim();
            WriteState(state);
            try
            {
                App.Db.SetSetting("license_trial_start", Fmt(trialStart));
                App.Db.SetSetting("license_last_seen", Fmt(newSeen));
                if (!string.IsNullOrWhiteSpace(code)) App.Db.SetSetting("license_code", code.Trim());
            }
            catch { }
            return Current;
        }

        // Try to activate with a pasted code. Returns null on success, error text otherwise.
        public static string TryActivate(string code)
        {
            var info = Licensing.VerifyCode(code, MachineId.Binding, DateTime.Today);
            if (info == null)
                return "Ye activation code is computer ke liye sahi nahi hai.\n" +
                       "Check karen ke code poora copy hua hai aur PC Code wahi bheja tha jo neeche likha hai.";
            if (info.Status == LicenseStatus.LicenseExpired)
                return "Is code ki muddat khatam ho chuki hai (" +
                       info.Expiry.Value.ToString("dd MMM yyyy") + "). Naya code len.";
            var state = ReadState();
            state["code"] = code.Trim();
            WriteState(state);
            try { App.Db.SetSetting("license_code", code.Trim()); } catch { }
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
            panel.Children.Add(Ui.T("MOOSApro Activation", 22, true, Ui.White));
            _status = Ui.T(LicenseGate.StatusText(LicenseGate.Current), 15, false, Ui.Ink, true);
            _status.Margin = new Thickness(0, 10, 0, 18);
            panel.Children.Add(_status);

            panel.Children.Add(Ui.T("Is computer ka PC Code:", 14, true, Ui.Muted));
            var pcRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
            var pcText = Ui.T(MachineId.PcCode, 24, true, Ui.White);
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
                var cont = Ui.Btn("Abhi Trial Mein Chalayen", "OutlineBtn");
                cont.MinHeight = 50; cont.Margin = new Thickness(0, 12, 0, 0);
                cont.Click += delegate { Close(); };
                panel.Children.Add(cont);
            }

            var exit = Ui.Btn("Band Karen", "GhostBtn");
            exit.MinHeight = 46; exit.Margin = new Thickness(0, 12, 0, 0);
            exit.Click += delegate { Application.Current.Shutdown(); };
            panel.Children.Add(exit);

            Content = Ui.Card(panel, 6);
            PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e)
            {
                // Code wala khaana multiline hai (paste ke liye), is liye
                // Enter nayi line hai; Ctrl+Enter = Activate.
                if (e.Key == System.Windows.Input.Key.Enter &&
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
