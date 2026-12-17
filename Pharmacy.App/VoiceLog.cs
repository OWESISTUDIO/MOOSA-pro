using System;
using System.IO;

namespace Pharmacy.App
{
    // ============================================================
    // Voice log — FAISAL: "logs banao taake pata chale ke kia
    // error aaya". Voice ka har qadam yahan likha jata hai:
    // engine konsa chala, voice folder mein konsi files mili,
    // mic khula ya nahi, Whisper ka poora error/exit code,
    // suna hua jumla aur us par kia kaam hua. Masla aye to ye
    // file (%AppData%\PharmaPro\voice.log) bhej den, wajah
    // wahi se pakri jayegi. Panel par "Log kholen" button hai.
    // Log likhne mein masla ho to app kabhi nahi rukta.
    // ============================================================
    public static class VoiceLog
    {
        private static readonly object Gate = new object();

        public static string LogPath
        {
            get
            {
                string folder = !string.IsNullOrEmpty(App.DataFolder)
                    ? App.DataFolder
                    : Path.Combine(
                        Environment.GetFolderPath(
                            Environment.SpecialFolder.ApplicationData),
                        "PharmaPro");
                return Path.Combine(folder, "voice.log");
            }
        }

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    string path = LogPath;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    Rotate(path);
                    File.AppendAllText(path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                        "  " + message + Environment.NewLine);
                }
            }
            catch { /* log na bane to bhi app na ruke */ }
        }

        public static void Write(string context, Exception ex)
        {
            if (ex == null) { Write(context); return; }
            Write(context + " | " + ex.GetType().FullName + ": " +
                  ex.Message + Environment.NewLine + ex.StackTrace);
        }

        // Log be-hisaab bara na ho: 1MB par purani copy rakh kar
        // naya shuru (error.log wala hi usool).
        private static void Rotate(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 1024 * 1024)
                {
                    string old = Path.Combine(
                        Path.GetDirectoryName(path), "voice-old.log");
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
            }
            catch { }
        }
    }
}
