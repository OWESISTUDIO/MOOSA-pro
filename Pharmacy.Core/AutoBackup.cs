using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Pharmacy.Core
{
    // Roz ka auto-backup: din mein ek dafa data file ki copy
    // Documents\MOOSApro Backup mein, aakhri 7 din ki copies rehti
    // hain, purani khud saaf. User ko kuch karna nahi parta — computer
    // kharab ho jaye to kal tak ka data mehfooz milta hai.
    public static class AutoBackup
    {
        public const string FilePrefix = "moosapro-backup-";
        public const int KeepDays = 7;

        public static string FileNameFor(DateTime day)
        {
            return FilePrefix + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".db";
        }

        // Aaj ki copy na ho to banata hai; purani (7 se zyada) saaf karta
        // hai. Return: bani hui file ka path, ya null agar aaj ki pehle
        // se mojood thi. Caller pehle Db.Checkpoint() kare taake WAL
        // wala data bhi copy mein aye.
        public static string EnsureDailyBackup(string dbPath, string folder, DateTime today)
        {
            if (string.IsNullOrEmpty(dbPath) || !File.Exists(dbPath)) return null;
            Directory.CreateDirectory(folder);
            string target = Path.Combine(folder, FileNameFor(today));
            string made = null;
            if (!File.Exists(target))
            {
                string tmp = target + ".tmp";
                File.Copy(dbPath, tmp, true);
                if (File.Exists(target)) File.Delete(tmp);
                else { File.Move(tmp, target); made = target; }
            }
            Prune(folder, KeepDays);
            return made;
        }

        public static void Prune(string folder, int keep)
        {
            if (!Directory.Exists(folder)) return;
            var files = new List<string>();
            foreach (var f in Directory.GetFiles(folder, FilePrefix + "*.db"))
            {
                string name = Path.GetFileName(f);
                // Sirf apni date wali files: moosapro-backup-yyyy-MM-dd.db
                DateTime day;
                if (name.Length == FilePrefix.Length + 10 + 3 &&
                    DateTime.TryParseExact(
                        name.Substring(FilePrefix.Length, 10), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
                    files.Add(f);
            }
            files.Sort(StringComparer.Ordinal); // date naam mein hai, purani pehle
            while (files.Count > keep)
            {
                try { File.Delete(files[0]); } catch { }
                files.RemoveAt(0);
            }
        }

        // Sab se nayi auto-backup file (Backup screen par dikhane ke liye).
        public static string LastBackup(string folder)
        {
            if (!Directory.Exists(folder)) return null;
            string best = null;
            foreach (var f in Directory.GetFiles(folder, FilePrefix + "*.db"))
                if (best == null || string.CompareOrdinal(f, best) > 0) best = f;
            return best;
        }
    }
}
