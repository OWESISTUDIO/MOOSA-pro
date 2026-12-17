using System;
using System.Data.SQLite;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Pharmacy.Core;

namespace Pharmacy.App
{
    public partial class App : Application
    {
        public static PharmacyDb Db;
        public static string DbPath;
        public static string DataFolder;
        public static string UserName = "";
        public static Role UserRole = Role.User;
        // Support number: login screen aur Settings dono yahin se
        // lete hain taake number kabhi do jagah alag na ho.
        public const string SupportPhone = "+923214929041";
        public static bool IsAdmin { get { return UserRole == Role.Admin; } }
        // Pharmacy name optional hai: khaali ho sakta hai, koi majboori nahi.
        public static string PharmacyName
        {
            get { return Db == null ? "" : Db.GetSetting("pharmacy_name", ""); }
        }
        // Top bar / headings ke liye: naam na ho to sirf MOOSApro.
        public static string PharmacyDisplayName
        {
            get { return string.IsNullOrWhiteSpace(PharmacyName) ? "MOOSApro" : PharmacyName; }
        }
        public static string WindowTitle
        {
            get
            {
                return string.IsNullOrWhiteSpace(PharmacyName)
                    ? "MOOSApro" : "MOOSApro — " + PharmacyName;
            }
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += OnUnhandled;
            // Baqi jagah ke crash bhi log mein jayen, user ko technical
            // error kabhi na dikhe.
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs args)
            {
                var ex = args.ExceptionObject as Exception;
                if (ex != null)
                {
                    Ui.LogError(ex);
                    // Crash voice.log mein bhi — ek hi file
                    // bhejne se poori kahani mil jaye.
                    VoiceLog.Write("CRASH (unhandled)", ex);
                }
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException +=
                delegate(object s, System.Threading.Tasks.UnobservedTaskExceptionEventArgs args)
                {
                    Ui.LogError(args.Exception);
                    args.SetObserved();
                };
            try
            {
                OpenDatabase();
            }
            catch (Exception ex)
            {
                Ui.LogError(ex);
                MessageBox.Show("Database open nahi ho saka.\n\nProgram band ho raha hai.",
                    "MOOSApro", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }
            // Voice log ki pehli line: konsa version, konsa
            // Windows — log parhne wale ko foran pata chale.
            VoiceLog.Write("=== MOOSApro " +
                System.Reflection.Assembly.GetExecutingAssembly()
                    .GetName().Version + " khula | " +
                Environment.OSVersion + " | " +
                (Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit") +
                " Windows, process " +
                (Environment.Is64BitProcess ? "64-bit" : "32-bit") + " ===");
            AutoBackupDaily();
            // License gate: trial / activation check before login.
            // Locked or expired -> activation screen only (data untouched).
            var lic = LicenseGate.EvaluateAndStamp();
            if (!lic.Usable)
            {
                var act = new ActivationWindow(false);
                act.ShowDialog();
                if (!act.WasActivated) { Shutdown(0); return; }
            }
            ShowLogin();
        }

        private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            VoiceLog.Write("CRASH roka gaya (dispatcher)", e.Exception);
            Ui.Err(e.Exception);
            e.Handled = true;
        }

        private static void OpenDatabase()
        {
            DataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "PharmaPro");
#if NORDIC_PREVIEW
            DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MOOSApro-Nordic-Preview");
#endif
            Directory.CreateDirectory(DataFolder);
            DbPath = Path.Combine(DataFolder, "pharmacy.db");

            bool fresh = !File.Exists(DbPath);
            if (fresh)
            {
                // First run: copy the pre-loaded seed (23k medicines) if it shipped with the exe.
                string seed = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "pharmacy-seed.db");
                if (File.Exists(seed))
                {
                    File.Copy(seed, DbPath);
                    fresh = false; // seed already has medicines + default admin
                }
            }

            string path = DbPath;
            Db = new PharmacyDb(path, delegate
            {
                // Pooling=False: ek hi lambi connection hai, pool ka
                // faida nahi — aur pooled handle restore/backup par
                // wal/shm band nahi hone deta tha.
                return new SQLiteConnection("Data Source=" + path + ";Version=3;Pooling=False;");
            });
#if NORDIC_PREVIEW
            if (fresh) Db.SeedIfEmpty();
#endif
        }

        // Roz ka auto-backup Documents\MOOSApro Backup mein (aakhri
        // 7 din). Khamoshi se hota hai; fail ho to sirf log.
        public static string AutoBackupFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
#if NORDIC_PREVIEW
                    "MOOSApro Nordic Preview Backup");
#else
                    "MOOSApro Backup");
#endif
            }
        }

        private static void AutoBackupDaily()
        {
            try
            {
                Db.FlushBackup();
                AutoBackup.EnsureDailyBackup(DbPath, AutoBackupFolder, DateTime.Today);
            }
            catch (Exception ex) { Ui.LogError(ex); }
        }

        public static void ShowLogin()
        {
            var login = new LoginWindow();
            login.Show();
        }

        public static void ShowMain()
        {
            // First run: setup abhi nahi hui -> Admin se poochho (naam optional
            // hai, khaali save bhi setup mukammal kar deta hai). Purani installs
            // jinka asal naam set hai, unko dobara nahi poochha jata; purana
            // default "City Pharmacy" sentinel bhi setup mangta hai.
            string shopName = Db.GetSetting("pharmacy_name", "");
            if (IsAdmin && Db.GetSetting("pharmacy_setup_done", "0") != "1" &&
                (string.IsNullOrWhiteSpace(shopName) || shopName == "City Pharmacy"))
                Dialogs.SetupPharmacy();
            // Search index pehle se tayyar — pehli dawai search bhi foran.
            try { Db.WarmSearchIndex(); } catch (Exception ex) { Ui.LogError(ex); }
            var main = new MainWindow();
            main.Show();
        }

        public static string PharmacyAddress
        {
            get { return Db == null ? "" : Db.GetSetting("pharmacy_address", ""); }
        }
        public static string PharmacyPhone
        {
            get { return Db == null ? "" : Db.GetSetting("pharmacy_phone", ""); }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { if (Db != null) Db.Dispose(); } catch { }
            base.OnExit(e);
        }
    }
}
