using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;

namespace Pharmacy.App
{
    // Windows version detection that does NOT depend on the app manifest
    // (Environment.OSVersion lies on Win8+ without supportedOS entries).
    // Safe to call on every Windows version — no WinRT types touched here.
    public static class OsDetect
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct OsVersionInfo
        {
            public int Size;
            public int Major;
            public int Minor;
            public int Build;
            public int PlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string CsdVersion;
        }

        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref OsVersionInfo version);

        private static OsVersionInfo _cached;
        private static bool _loaded;

        public static int WindowsMajor { get { Load(); return _cached.Major; } }
        public static int WindowsBuild { get { Load(); return _cached.Build; } }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                var v = new OsVersionInfo { Size = Marshal.SizeOf(typeof(OsVersionInfo)) };
                if (RtlGetVersion(ref v) == 0) { _cached = v; return; }
            }
            catch { }
            var os = Environment.OSVersion.Version;
            _cached = new OsVersionInfo { Major = os.Major, Minor = os.Minor, Build = os.Build };
        }

        // Windows Share sheet for desktop apps needs Win10 1809 (build 17763)+.
        // Win11 reports major 10 with build 22000+. Win7/8 -> false, button hidden.
        public static bool ShareAvailable
        {
            get { return WindowsMajor >= 10 && WindowsBuild >= 17763; }
        }
    }

    // WinRT share sheet (DataTransferManager). ONLY call after
    // OsDetect.ShareAvailable is true — this class references WinRT types
    // that do not exist on Windows 7/8, so it must never be touched there.
    public static class WinRtShare
    {
        [ComImport]
        [Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDataTransferManagerInterop
        {
            DataTransferManager GetForWindow(IntPtr appWindow, ref Guid riid);
            void ShowShareUIForWindow(IntPtr appWindow);
        }

        // Kept alive while the share sheet is open.
        private static DataTransferManager _manager;
        private static TypedEventHandler<DataTransferManager, DataRequestedEventArgs> _handler;
        private static TypedEventHandler<DataTransferManager, TargetApplicationChosenEventArgs> _chosen;

        private static string Hr(Exception ex)
        {
            return "HRESULT 0x" + Marshal.GetHRForException(ex).ToString("X8");
        }

        // Throws on failure (caller shows fallback). Har stage error.log
        // mein likha jata hai taake agli dafa masla wahi se pakra jaye.
        // FAISAL (Win10) par share kaam nahi kiya tha: button dikh raha tha
        // (detection theek), lekin sheet/WhatsApp tak baat nahi pohanchi aur
        // wajah kahin likhi bhi nahi gayi thi.
        public static void ShareFile(IntPtr hwnd, string path, string title)
        {
            Ui.LogError("Share: start, Windows build " + OsDetect.WindowsBuild +
                        ", hwnd=" + hwnd + ", file exists=" + File.Exists(path) +
                        ", path=" + path);
            if (hwnd == IntPtr.Zero)
                throw new InvalidOperationException("Share: window handle nahi mila.");
            if (!File.Exists(path))
                throw new FileNotFoundException("Share: PDF file nahi mili.", path);

            // StorageFile pehle bana lo (background thread par, UI deadlock
            // na ho) taake DataRequested handler synchronous rahe — async
            // handler + deferral unpackaged desktop apps mein share sheet ko
            // khaali/"try again" par atka sakta hai.
            StorageFile file;
            try
            {
                file = Task.Run(async delegate
                {
                    return await StorageFile.GetFileFromPathAsync(path);
                }).GetAwaiter().GetResult();
                Ui.LogError("Share: StorageFile tayyar hai.");
            }
            catch (Exception ex)
            {
                Ui.LogError("Share: StorageFile fail, " + Hr(ex) + " " + ex.Message);
                throw;
            }

            IDataTransferManagerInterop interop;
            DataTransferManager manager;
            try
            {
                interop = (IDataTransferManagerInterop)
                    System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeMarshal
                        .GetActivationFactory(typeof(DataTransferManager));
                Guid iid = typeof(DataTransferManager).GUID;
                manager = interop.GetForWindow(hwnd, ref iid);
                Ui.LogError("Share: DataTransferManager mil gaya.");
            }
            catch (Exception ex)
            {
                Ui.LogError("Share: GetForWindow fail, " + Hr(ex) + " " + ex.Message);
                throw;
            }

            if (_manager != null)
            {
                try { if (_handler != null) _manager.DataRequested -= _handler; } catch { }
                try { if (_chosen != null) _manager.TargetApplicationChosen -= _chosen; } catch { }
            }
            _manager = manager;
            _handler = delegate(DataTransferManager sender, DataRequestedEventArgs e)
            {
                try
                {
                    Ui.LogError("Share: DataRequested aya, data de rahe hain.");
                    e.Request.Data.Properties.Title = title;
                    e.Request.Data.Properties.Description = title;
                    e.Request.Data.SetStorageItems(new IStorageItem[] { file });
                }
                catch (Exception ex)
                {
                    Ui.LogError("Share: DataRequested fail, " + Hr(ex) + " " + ex.Message);
                    try { e.Request.FailWithDisplayText("Report PDF share nahi ho saki."); }
                    catch { }
                }
            };
            _chosen = delegate(DataTransferManager sender, TargetApplicationChosenEventArgs e)
            {
                Ui.LogError("Share: user ne app chuni: " + e.ApplicationName);
            };
            _manager.DataRequested += _handler;
            try { _manager.TargetApplicationChosen += _chosen; } catch { }

            try
            {
                interop.ShowShareUIForWindow(hwnd);
                Ui.LogError("Share: ShowShareUIForWindow call ho gaya (sheet khulni chahiye).");
            }
            catch (Exception ex)
            {
                Ui.LogError("Share: ShowShareUIForWindow fail, " + Hr(ex) + " " + ex.Message);
                throw;
            }
        }
    }
}
