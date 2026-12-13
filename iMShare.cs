using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Path = System.IO.Path;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace iMShare
{
    #region Application Logger
    public static class AppLogger
    {
        private static readonly object _fileLock = new object();
        private static readonly string _logFilePath = ResolveLogFilePath();
        private static bool _sessionExitedLogged = false;

        private static string ResolveLogFilePath()
        {
            string basePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "log.txt");
            try
            {
                using (var fs = new FileStream(basePath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite))
                {
                }
                return basePath;
            }
            catch
            {
                try
                {
                    string appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iMShare");
                    if (!Directory.Exists(appDataDir)) Directory.CreateDirectory(appDataDir);
                    return Path.Combine(appDataDir, "log.txt");
                }
                catch
                {
                    return basePath;
                }
            }
        }

        public static string LogFilePath
        {
            get { return _logFilePath; }
        }

        public static void Log(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            string clean = message.Trim('\r', '\n');
            if (string.IsNullOrWhiteSpace(clean)) return;
            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                string formatted = string.Format("[{0}] {1}\r\n", timestamp, clean);
                lock (_fileLock)
                {
                    File.AppendAllText(_logFilePath, formatted, Encoding.UTF8);
                }
            }
            catch { }
        }

        public static void LogRaw(string rawText)
        {
            if (string.IsNullOrEmpty(rawText)) return;
            try
            {
                lock (_fileLock)
                {
                    File.AppendAllText(_logFilePath, rawText, Encoding.UTF8);
                }
            }
            catch { }
        }

        public static void LogException(string context, Exception ex)
        {
            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                string errDetails = ex != null ? ex.ToString() : "null exception";
                string block = string.Format("\r\n==================== [EXCEPTION: {0}] [{1}] ====================\r\n{2}\r\n================================================================================\r\n\r\n",
                    context ?? "UNKNOWN", timestamp, errDetails);
                lock (_fileLock)
                {
                    File.AppendAllText(_logFilePath, block, Encoding.UTF8);
                }
            }
            catch { }
        }

        public static long GetMonotonicMs()
        {
            return (Stopwatch.GetTimestamp() * 1000L) / Stopwatch.Frequency;
        }

        public static void LogSessionStart(string[] args)
        {
            try
            {
                try
                {
                    lock (_fileLock)
                    {
                        if (File.Exists(_logFilePath) && new FileInfo(_logFilePath).Length > 5L * 1024L * 1024L)
                        {
                            string oldLog = _logFilePath + ".old";
                            File.Copy(_logFilePath, oldLog, true);
                            File.WriteAllText(_logFilePath, "", Encoding.UTF8);
                        }
                    }
                }
                catch { }

                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                string argStr = args != null && args.Length > 0 ? string.Join(" ", args) : "(none)";
                string banner = string.Format(
                    "\r\n================================================================================\r\n" +
                    "[{0}] [SESSION START]\r\n" +
                    "  OS: {1} ({2}-bit)\r\n" +
                    "  CLR: {3}\r\n" +
                    "  App Base: {4}\r\n" +
                    "  Working Dir: {5}\r\n" +
                    "  Args: {6}\r\n" +
                    "================================================================================\r\n",
                    timestamp,
                    Environment.OSVersion.ToString(),
                    Environment.Is64BitOperatingSystem ? "64" : "32",
                    Environment.Version.ToString(),
                    AppDomain.CurrentDomain.BaseDirectory,
                    Directory.GetCurrentDirectory(),
                    argStr
                );
                lock (_fileLock)
                {
                    File.AppendAllText(_logFilePath, banner, Encoding.UTF8);
                }
            }
            catch { }
        }

        public static void LogSessionExit(string reason)
        {
            if (_sessionExitedLogged) return;
            _sessionExitedLogged = true;
            try
            {
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                string banner = string.Format(
                    "[{0}] [SESSION EXIT: {1}]\r\n" +
                    "================================================================================\r\n\r\n",
                    timestamp, reason ?? "Normal Exit"
                );
                lock (_fileLock)
                {
                    File.AppendAllText(_logFilePath, banner, Encoding.UTF8);
                }
            }
            catch { }
        }
    }
    #endregion

    public class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;

            AppLogger.LogSessionStart(args);
            AppUpdaterService.CleanupOldAppBinaries();
            CrocInstallerService.CleanupLegacyTempFiles();

            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try
                {
                    Exception ex = e.ExceptionObject as Exception;
                    string terminating = e.IsTerminating ? "TERMINATING" : "NON-TERMINATING";
                    AppLogger.LogException("AppDomain.UnhandledException (" + terminating + ")", ex);
                    CrocProcessManager.AppendDebugLog("\r\n[CRITICAL UNHANDLED EXCEPTION (" + terminating + ")]: " + (ex != null ? ex.ToString() : "Unknown exception") + "\r\n");
                    AppLogger.LogSessionExit("Crashed: AppDomain.UnhandledException");
                }
                catch { }
            };

            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                try
                {
                    if (e.Exception != null)
                    {
                        AppLogger.LogException("TaskScheduler.UnobservedTaskException", e.Exception);
                        CrocProcessManager.AppendDebugLog("\r\n[UNOBSERVED TASK EXCEPTION]: " + e.Exception.ToString() + "\r\n");
                    }
                    e.SetObserved();
                }
                catch { }
            };

            AppDomain.CurrentDomain.ProcessExit += (s, e) =>
            {
                try
                {
                    CrocProcessManager.KillAllCrocProcesses();
                    AppLogger.LogSessionExit("ProcessExit");
                }
                catch { }
            };

            string startMode = "download";
            string downloadTargetDir = null;
            string streamTargetCode = null;
            var filesToUpload = new List<string>();

            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (string.Equals(arg, "--upload", StringComparison.OrdinalIgnoreCase) || string.Equals(arg, "-upload", StringComparison.OrdinalIgnoreCase))
                    {
                        startMode = "upload";
                    }
                    else if (string.Equals(arg, "--download", StringComparison.OrdinalIgnoreCase) || string.Equals(arg, "-download", StringComparison.OrdinalIgnoreCase))
                    {
                        startMode = "download";
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                        {
                            downloadTargetDir = args[i + 1];
                            i++;
                        }
                    }
                    else if (string.Equals(arg, "--stream", StringComparison.OrdinalIgnoreCase) || string.Equals(arg, "-stream", StringComparison.OrdinalIgnoreCase))
                    {
                        startMode = "stream";
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                        {
                            streamTargetCode = args[i + 1];
                            i++;
                        }
                    }
                    else if (File.Exists(arg) || Directory.Exists(arg))
                    {
                        filesToUpload.Add(arg);
                        startMode = "upload";
                    }
                }
            }

            if (string.IsNullOrEmpty(downloadTargetDir))
            {
                string cwd = Directory.GetCurrentDirectory();
                if (!string.IsNullOrEmpty(cwd) && Directory.Exists(cwd) &&
                    !string.Equals(cwd, AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    downloadTargetDir = cwd;
                }
            }

            var app = new Application();
            app.DispatcherUnhandledException += (s, e) =>
            {
                try
                {
                    if (e.Exception != null)
                    {
                        AppLogger.LogException("Application.DispatcherUnhandledException", e.Exception);
                        CrocProcessManager.AppendDebugLog("\r\n[DISPATCHER UNHANDLED EXCEPTION]: " + e.Exception.ToString() + "\r\n");
                    }
                }
                catch { }
                e.Handled = true;
            };

            app.Exit += (s, e) =>
            {
                try
                {
                    CrocProcessManager.KillAllCrocProcesses();
                    AppLogger.LogSessionExit("Application.Exit (Code " + e.ApplicationExitCode + ")");
                }
                catch { }
            };

            AppLogger.Log("Starting MainWindow (Mode: " + startMode + ", Initial Files: " + filesToUpload.Count + ", DownloadDir: " + (downloadTargetDir ?? "default") + ", StreamTarget: " + (streamTargetCode ?? "none") + ")...");
            app.Run(new MainWindow(startMode, filesToUpload, downloadTargetDir, streamTargetCode));
        }
    }

    #region Win32 Native Methods
    public static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern int SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        public const uint SHGFI_ICON = 0x000000100;
        public const uint SHGFI_SMALLICON = 0x000000001;
        public const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
        public const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight, IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);

        [DllImport("user32.dll")]
        public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder strText, int maxCount);

        [DllImport("user32.dll")]
        public static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        [DllImport("user32.dll")]
        public static extern bool GetCursorInfo(out CURSORINFO pci);

        [DllImport("user32.dll")]
        public static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
        private static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetClassLongW")]
        private static extern IntPtr GetClassLong32(IntPtr hWnd, int nIndex);

        public static IntPtr GetClassLongPtr(IntPtr hWnd, int nIndex)
        {
            if (IntPtr.Size == 8) return GetClassLongPtr64(hWnd, nIndex);
            return GetClassLong32(hWnd, nIndex);
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
            public int Width { get { return Math.Max(0, Right - Left); } }
            public int Height { get { return Math.Max(0, Bottom - Top); } }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct CURSORINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hCursor;
            public POINT ptScreenPos;
        }

        public const int CURSOR_SHOWING = 0x00000001;
        public const uint DI_NORMAL = 0x0003;
        public const uint PW_RENDERFULLCONTENT = 0x00000002;
        public const int GCL_HICON = -14;
        public const int GCL_HICONSM = -34;
        public const int WM_GETICON = 0x007F;
        public const int ICON_SMALL = 0;
        public const int ICON_BIG = 1;
        public const int ICON_SMALL2 = 2;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        public static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        public const uint INPUT_MOUSE = 0;
        public const uint INPUT_KEYBOARD = 1;
        public const uint INPUT_HARDWARE = 2;

        public const uint MOUSEEVENTF_MOVE = 0x0001;
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        public const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        public const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        public const uint MOUSEEVENTF_WHEEL = 0x0800;
        public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint KEYEVENTF_UNICODE = 0x0004;
        public const uint KEYEVENTF_SCANCODE = 0x0008;

        public const int WM_GETMINMAXINFO = 0x0024;
        public const int MONITOR_DEFAULTTONEAREST = 0x00000002;

        [StructLayout(LayoutKind.Sequential)]
        public struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromWindow(IntPtr hwnd, int dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
    }
    #endregion

    #region Data Models
    public class FriendItem
    {
        public string name { get; set; }
        public string download_code { get; set; }
        public string image { get; set; }

        public FriendItem()
        {
            name = "";
            download_code = "";
            image = null;
        }
    }

    public class DownloadHistoryItem
    {
        public string queue_id { get; set; }
        public string filename { get; set; }
        public string filesize { get; set; }
        public string full_file_path { get; set; }
        public double completion_time { get; set; }
        public double? not_found_since { get; set; }

        public DownloadHistoryItem()
        {
            queue_id = Guid.NewGuid().ToString();
            filename = "";
            filesize = "";
            full_file_path = null;
            completion_time = 0;
            not_found_since = null;
        }
    }

    public class ActiveTransferInfo
    {
        public string code { get; set; }
        public double timestamp { get; set; }
        public string queue_id { get; set; }
        public string status { get; set; }
        public string instance_id { get; set; }

        public ActiveTransferInfo()
        {
            code = "";
            timestamp = 0;
            queue_id = "";
            status = "active";
            instance_id = "";
        }
    }

    public class AppSettings
    {
        public string code { get; set; }
        public string download_code { get; set; }
        public bool use_custom_download_dir { get; set; }
        public string custom_download_dir { get; set; }
        public string custom_relay_server { get; set; }
        public string custom_relay_password { get; set; }
        public int? last_successful_relay { get; set; }
        public List<FriendItem> friends { get; set; }
        public List<DownloadHistoryItem> download_history { get; set; }
        public ActiveTransferInfo active_transfer { get; set; }

        // Stream & Remote Control Settings
        public bool stream_require_consent { get; set; }
        public bool stream_allow_mouse { get; set; }
        public bool stream_allow_keyboard { get; set; }
        public bool stream_allow_gamepad { get; set; }
        public string stream_panic_shortcut { get; set; }
        public int stream_default_quality { get; set; }
        public bool compress_before_upload { get; set; }
        public bool auto_upload_diagnostics { get; set; }

        public AppSettings()
        {
            friends = new List<FriendItem>();
            download_history = new List<DownloadHistoryItem>();
            stream_require_consent = true;
            stream_allow_mouse = false;
            stream_allow_keyboard = false;
            stream_allow_gamepad = false;
            stream_panic_shortcut = "Ctrl+Shift+S";
            stream_default_quality = 1;
            compress_before_upload = false;
            auto_upload_diagnostics = true;
        }
    }

    public class QueueItemModel
    {
        public string QueueId { get; set; }
        public string FilePath { get; set; }
        public string DisplayName { get; set; }
        public string FileSizeText { get; set; }
        public bool IsDirectory { get; set; }
        public ImageSource IconSource { get; set; }

        public QueueItemModel()
        {
            QueueId = Guid.NewGuid().ToString();
            DisplayName = "";
            FileSizeText = "";
        }
    }

    public class RelayStrategy
    {
        public string Label { get; set; }
        public Dictionary<string, string> Flags { get; set; }
        public bool ClearProxyEnv { get; set; }
        public bool UseStoreMode { get; set; }
        public string RelayAddress { get; set; }
        public string CrocBinaryOverride { get; set; }

        public RelayStrategy(string label, Dictionary<string, string> flags)
        {
            Label = label;
            Flags = flags ?? new Dictionary<string, string>();
            ClearProxyEnv = true;
            UseStoreMode = false;
            RelayAddress = "";
            CrocBinaryOverride = null;
        }
    }
    #endregion

    #region Settings & System Services
    public class SettingsService
    {
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();
        private static readonly object _saveLock = new object();
        private readonly string _appDataDir;
        private readonly string _settingsFilePath;
        private readonly string _friendIconsDir;
        private readonly string _binDir;

        public string AppDataDirectory { get { return _appDataDir; } }
        public string FriendIconsDirectory { get { return _friendIconsDir; } }
        public string BinDirectory { get { return _binDir; } }
        public AppSettings Settings { get; private set; }
        public bool IsFirstRun { get; private set; }

        public SettingsService()
        {
            _appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iMShare");
            _settingsFilePath = Path.Combine(_appDataDir, "iMShare.json");
            _friendIconsDir = Path.Combine(_appDataDir, "friend_icons");
            _binDir = Path.Combine(_appDataDir, "bin");

            IsFirstRun = !File.Exists(_settingsFilePath);

            Settings = new AppSettings();
            EnsureDirectories();
            LoadSettings();
        }

        private void EnsureDirectories()
        {
            try
            {
                if (!Directory.Exists(_appDataDir)) Directory.CreateDirectory(_appDataDir);
                if (!Directory.Exists(_friendIconsDir)) Directory.CreateDirectory(_friendIconsDir);
                if (!Directory.Exists(_binDir)) Directory.CreateDirectory(_binDir);
            }
            catch { }
        }

        public void LoadSettings()
        {
            try
            {
                if (File.Exists(_settingsFilePath))
                {
                    string json = File.ReadAllText(_settingsFilePath);
                    var loaded = Serializer.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        Settings = loaded;
                        if (Settings.friends == null) Settings.friends = new List<FriendItem>();
                        if (Settings.download_history == null) Settings.download_history = new List<DownloadHistoryItem>();
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("SettingsService.LoadSettings", ex);
                Settings = new AppSettings();
            }

            if (string.IsNullOrEmpty(Settings.code) || Settings.code.StartsWith("imshare-"))
            {
                Settings.code = GenerateDefaultCode();
                SaveSettings();
            }
        }

        public void SaveSettings()
        {
            lock (_saveLock)
            {
                try
                {
                    EnsureDirectories();
                    string json = Serializer.Serialize(Settings);
                    string tmpPath = _settingsFilePath + ".tmp";
                    File.WriteAllText(tmpPath, json, Encoding.UTF8);
                    File.Copy(tmpPath, _settingsFilePath, true);
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                }
                catch (Exception ex)
                {
                    AppLogger.LogException("SettingsService.SaveSettings", ex);
                }
            }
        }

        public static string GenerateDefaultCode()
        {
            string part1 = Guid.NewGuid().ToString("N").Substring(0, 4);
            string part2 = Guid.NewGuid().ToString("N").Substring(0, 6);
            return part1 + "-imshare-" + part2;
        }

        public static string FormatFileSize(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double size = bytes;
            int unitIndex = 0;
            while (size >= 1024.0 && unitIndex < units.Length - 1)
            {
                size /= 1024.0;
                unitIndex++;
            }
            return string.Format("{0:0.1}{1}", size, units[unitIndex]);
        }

        public static long GetFolderSize(string folderPath)
        {
            long totalSize = 0;
            try
            {
                var di = new DirectoryInfo(folderPath);
                foreach (var fi in di.GetFiles("*", SearchOption.AllDirectories))
                {
                    totalSize += fi.Length;
                }
            }
            catch { }
            return totalSize;
        }

        public static double GetCurrentUnixTimestamp()
        {
            return (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
        }
    }

    public static class IconHelper
    {
        public static ImageSource GetFileIcon(string path, bool isDirectory)
        {
            try
            {
                var shinfo = new NativeMethods.SHFILEINFO();
                uint flags = NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_SMALLICON;
                uint attr = isDirectory ? NativeMethods.FILE_ATTRIBUTE_DIRECTORY : NativeMethods.FILE_ATTRIBUTE_NORMAL;

                if (!File.Exists(path) && !Directory.Exists(path))
                {
                    flags |= NativeMethods.SHGFI_USEFILEATTRIBUTES;
                }

                IntPtr res = NativeMethods.SHGetFileInfo(path, attr, ref shinfo, (uint)Marshal.SizeOf(shinfo), flags);
                if (res != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
                {
                    ImageSource imageSource = Imaging.CreateBitmapSourceFromHIcon(
                        shinfo.hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    NativeMethods.DestroyIcon(shinfo.hIcon);
                    imageSource.Freeze();
                    return imageSource;
                }
            }
            catch { }
            return null;
        }

        public static BitmapImage LoadBitmapImage(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.UriSource = new Uri(filePath, UriKind.Absolute);
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch
            {
                return null;
            }
        }

        public static ImageSource GetWindowIcon(IntPtr hWnd)
        {
            try
            {
                IntPtr hIcon = (IntPtr)NativeMethods.SendMessage(hWnd, NativeMethods.WM_GETICON, NativeMethods.ICON_SMALL2, 0);
                if (hIcon == IntPtr.Zero)
                    hIcon = (IntPtr)NativeMethods.SendMessage(hWnd, NativeMethods.WM_GETICON, NativeMethods.ICON_SMALL, 0);
                if (hIcon == IntPtr.Zero)
                    hIcon = (IntPtr)NativeMethods.SendMessage(hWnd, NativeMethods.WM_GETICON, NativeMethods.ICON_BIG, 0);
                if (hIcon == IntPtr.Zero)
                    hIcon = NativeMethods.GetClassLongPtr(hWnd, NativeMethods.GCL_HICONSM);
                if (hIcon == IntPtr.Zero)
                    hIcon = NativeMethods.GetClassLongPtr(hWnd, NativeMethods.GCL_HICON);

                if (hIcon != IntPtr.Zero)
                {
                    ImageSource src = Imaging.CreateBitmapSourceFromHIcon(
                        hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }

                uint pid;
                NativeMethods.GetWindowThreadProcessId(hWnd, out pid);
                if (pid > 0)
                {
                    using (var proc = Process.GetProcessById((int)pid))
                    {
                        if (proc != null && proc.MainModule != null && !string.IsNullOrEmpty(proc.MainModule.FileName))
                        {
                            return GetFileIcon(proc.MainModule.FileName, false);
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        public static BitmapSource BitmapToBitmapSource(System.Drawing.Bitmap bitmap)
        {
            if (bitmap == null) return null;
            try
            {
                IntPtr hBitmap = bitmap.GetHbitmap();
                try
                {
                    var src = Imaging.CreateBitmapSourceFromHBitmap(
                        hBitmap,
                        IntPtr.Zero,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
                finally
                {
                    DeleteObject(hBitmap);
                }
            }
            catch
            {
                return null;
            }
        }

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);
    }
    #endregion

    #region Croc Engine & Auto Downloader
    public static class CrocInstallerService
    {
        private const string FallbackVersionTag = "v11.7.2";
        private const string FallbackDownloadUrl = "https://github.com/schollz/croc/releases/download/v11.7.2/croc_v11.7.2_Windows-64bit.zip";
        private static readonly object _updateLock = new object();
        private static volatile bool _isUpdating = false;

        public static bool IsUpdating { get { return _isUpdating; } }
        public static event Action<string> CrocUpdated;

        private static bool IsDirectoryWritable(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir)) return false;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".imshare_write_" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var fs = File.Create(probe)) { }
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static string GetWritableBinDirectory()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (IsDirectoryWritable(baseDir)) return baseDir;
            string localBin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iMShare", "bin");
            try { if (!Directory.Exists(localBin)) Directory.CreateDirectory(localBin); } catch { }
            return localBin;
        }

        public static string GetVersionsDirectory()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iMShare", "bin", "versions");
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        public static string GetVersionedCrocPath(string tag)
        {
            string norm = NormalizeVersion(tag);
            if (string.IsNullOrEmpty(norm)) norm = "unknown";
            return Path.Combine(GetVersionsDirectory(), "croc_v" + norm + ".exe");
        }

        public static string FindCrocBinary()
        {
            string baseBin = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "croc.exe");
            if (File.Exists(baseBin)) return baseBin;
            string localBin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iMShare", "bin", "croc.exe");
            if (File.Exists(localBin)) return localBin;
            return Path.Combine(GetWritableBinDirectory(), "croc.exe");
        }

        public static void CleanupLegacyTempFiles()
        {
            string[] dirs = new string[]
            {
                AppDomain.CurrentDomain.BaseDirectory,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iMShare", "bin")
            };
            foreach (var dir in dirs)
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var zip in Directory.GetFiles(dir, "croc_update_*.zip"))
                    {
                        try { File.Delete(zip); } catch { }
                    }
                    foreach (var sub in Directory.GetDirectories(dir, "extract_*"))
                    {
                        try { Directory.Delete(sub, true); } catch { }
                    }
                    foreach (var oldExe in Directory.GetFiles(dir, "croc.exe.old.*"))
                    {
                        try { File.Delete(oldExe); } catch { }
                    }
                }
                catch { }
            }
        }

        public static string NormalizeVersion(string ver)
        {
            if (string.IsNullOrEmpty(ver)) return "";
            string trimmed = ver.Trim();
            if (trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(1);
            }
            var m = Regex.Match(trimmed, @"\d+(\.\d+)+");
            return m.Success ? m.Value : trimmed;
        }

        public static string GetCrocVersionForBinary(string bin)
        {
            if (string.IsNullOrEmpty(bin) || !File.Exists(bin)) return "Not installed";
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = bin,
                    Arguments = "--version",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var proc = Process.Start(psi))
                {
                    if (proc != null)
                    {
                        string outText = proc.StandardOutput.ReadToEnd().Trim();
                        proc.WaitForExit(2000);
                        var match = Regex.Match(outText, @"v?\d+(\.\d+)+");
                        if (match.Success) return match.Value;
                        return string.IsNullOrEmpty(outText) ? "Installed" : outText.Replace("croc version", "").Trim();
                    }
                }
            }
            catch { }
            return "Installed";
        }

        public static string GetInstalledCrocVersion()
        {
            return GetCrocVersionForBinary(FindCrocBinary());
        }

        public static bool IsVersionOlder(string currentVer, string latestVer)
        {
            try
            {
                if (string.IsNullOrEmpty(currentVer) || currentVer == "Not installed") return true;
                if (string.IsNullOrEmpty(latestVer)) return false;
                Version cur, lat;
                string c = Regex.Replace(currentVer, @"[^\d\.]", "").Trim('.');
                string l = Regex.Replace(latestVer, @"[^\d\.]", "").Trim('.');
                if (Version.TryParse(c, out cur) && Version.TryParse(l, out lat))
                {
                    return cur < lat;
                }
            }
            catch { }
            return false;
        }

        public static bool IsVersionDifferent(string verA, string verB)
        {
            string a = NormalizeVersion(verA);
            string b = NormalizeVersion(verB);
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return !string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static bool FetchLatestReleaseInfo(out string latestTag, out string downloadUrl)
        {
            latestTag = FallbackVersionTag;
            downloadUrl = FallbackDownloadUrl;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/schollz/croc/releases/latest");
                req.UserAgent = "iMShare-App";
                req.Timeout = 10000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                {
                    string json = reader.ReadToEnd();
                    var tagMatch = Regex.Match(json, @"tag_name"":\s*""([^""]+)""");
                    if (tagMatch.Success) latestTag = tagMatch.Groups[1].Value.Trim();

                    var match = Regex.Match(json, @"browser_download_url"":\s*""([^""]+Windows-64bit\.zip)""");
                    if (match.Success)
                    {
                        downloadUrl = match.Groups[1].Value;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool AtomicReplaceBinary(string sourceExe, string destExe)
        {
            string destDir = Path.GetDirectoryName(destExe);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            if (!File.Exists(destExe))
            {
                File.Copy(sourceExe, destExe, true);
                return true;
            }

            try
            {
                File.Copy(sourceExe, destExe, true);
                return true;
            }
            catch (IOException)
            {
                string backup = destExe + ".old." + Guid.NewGuid().ToString("N");
                File.Move(destExe, backup);
                File.Copy(sourceExe, destExe, true);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                string backup = destExe + ".old." + Guid.NewGuid().ToString("N");
                File.Move(destExe, backup);
                File.Copy(sourceExe, destExe, true);
                return true;
            }
        }

        public static void AutoCheckAndUpdateOnLaunchSilentAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    CleanupLegacyTempFiles();
                    bool wasUpdated;
                    CheckAndUpdateNowSync(null, out wasUpdated);
                }
                catch (Exception ex)
                {
                    AppLogger.LogException("CrocInstallerService.AutoCheck", ex);
                }
            });
        }

        public static bool CheckAndUpdateNowSync(Action<string> onStatus, out bool wasUpdated)
        {
            wasUpdated = false;
            lock (_updateLock)
            {
                _isUpdating = true;
                try
                {
                    if (onStatus != null) onStatus("Checking latest croc release...");
                    string bin = FindCrocBinary();
                    string currentVersion = GetCrocVersionForBinary(bin);

                    string latestTag;
                    string downloadUrl;
                    FetchLatestReleaseInfo(out latestTag, out downloadUrl);

                    bool needsUpdate = !File.Exists(bin) || IsVersionOlder(currentVersion, latestTag);
                    if (!needsUpdate)
                    {
                        if (onStatus != null) onStatus("Already up to date (v" + NormalizeVersion(currentVersion) + ")");
                        return true;
                    }

                    string targetDest = File.Exists(bin) && IsDirectoryWritable(Path.GetDirectoryName(bin))
                        ? bin
                        : Path.Combine(GetWritableBinDirectory(), "croc.exe");

                    bool ok = DownloadAndExtractCrocInternal(onStatus, downloadUrl, targetDest);
                    if (ok)
                    {
                        wasUpdated = true;
                        string newVer = GetInstalledCrocVersion();
                        var evt = CrocUpdated;
                        if (evt != null)
                        {
                            try { evt(newVer); } catch { }
                        }
                    }
                    return ok;
                }
                catch (Exception ex)
                {
                    AppLogger.LogException("CrocInstallerService.CheckAndUpdateNowSync", ex);
                    if (onStatus != null) onStatus("Update failed: " + ex.Message);
                    return false;
                }
                finally
                {
                    _isUpdating = false;
                }
            }
        }

        public static string EnsureCrocReadySync(Action<string> onStatus)
        {
            string bin = FindCrocBinary();
            if (File.Exists(bin) && !_isUpdating) return bin;

            lock (_updateLock)
            {
                bin = FindCrocBinary();
                if (File.Exists(bin)) return bin;

                bool wasUpdated;
                CheckAndUpdateNowSync(onStatus, out wasUpdated);
                return FindCrocBinary();
            }
        }

        public static string EnsureSpecificVersionSync(string versionTag, Action<string> onStatus)
        {
            string norm = NormalizeVersion(versionTag);
            if (string.IsNullOrEmpty(norm)) return null;

            string mainBin = FindCrocBinary();
            if (File.Exists(mainBin))
            {
                string mainVer = NormalizeVersion(GetCrocVersionForBinary(mainBin));
                if (string.Equals(mainVer, norm, StringComparison.OrdinalIgnoreCase))
                {
                    return mainBin;
                }
            }

            string cachedPath = GetVersionedCrocPath(norm);
            if (File.Exists(cachedPath))
            {
                return cachedPath;
            }

            lock (_updateLock)
            {
                if (File.Exists(cachedPath)) return cachedPath;

                string tagWithV = "v" + norm;
                string directUrl = string.Format("https://github.com/schollz/croc/releases/download/{0}/croc_{0}_Windows-64bit.zip", tagWithV);
                if (onStatus != null) onStatus("Downloading croc v" + norm + " for peer compatibility...");

                if (DownloadAndExtractCrocInternal(onStatus, directUrl, cachedPath))
                {
                    return cachedPath;
                }

                // Fallback: query GitHub release tag API in case asset naming differs
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/schollz/croc/releases/tags/" + tagWithV);
                    req.UserAgent = "iMShare-App";
                    req.Timeout = 8000;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream()))
                    {
                        string json = reader.ReadToEnd();
                        var match = Regex.Match(json, @"browser_download_url"":\s*""([^""]+Windows-64bit\.zip)""");
                        if (match.Success)
                        {
                            if (DownloadAndExtractCrocInternal(onStatus, match.Groups[1].Value, cachedPath))
                            {
                                return cachedPath;
                            }
                        }
                    }
                }
                catch { }
                return null;
            }
        }

        public static void EnsureCrocInstalledAsync(Action<string> onStatus, Action<bool> onComplete)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool wasUpdated;
                bool ok = CheckAndUpdateNowSync(onStatus, out wasUpdated);
                if (onComplete != null) onComplete(ok);
            });
        }

        public static bool DownloadAndExtractCroc(Action<string> onStatus, string explicitUrl)
        {
            lock (_updateLock)
            {
                _isUpdating = true;
                try
                {
                    string bin = FindCrocBinary();
                    string targetDest = File.Exists(bin) && IsDirectoryWritable(Path.GetDirectoryName(bin))
                        ? bin
                        : Path.Combine(GetWritableBinDirectory(), "croc.exe");
                    bool ok = DownloadAndExtractCrocInternal(onStatus, explicitUrl, targetDest);
                    if (ok)
                    {
                        string newVer = GetInstalledCrocVersion();
                        var evt = CrocUpdated;
                        if (evt != null)
                        {
                            try { evt(newVer); } catch { }
                        }
                    }
                    return ok;
                }
                finally
                {
                    _isUpdating = false;
                }
            }
        }

        private static bool DownloadAndExtractCrocInternal(Action<string> onStatus, string explicitUrl, string destExe)
        {
            string tempZip = null;
            string tempExtract = null;
            try
            {
                CleanupLegacyTempFiles();

                if (onStatus != null) onStatus("Checking official release...");

                string downloadUrl = explicitUrl;
                if (string.IsNullOrEmpty(downloadUrl))
                {
                    string tag;
                    FetchLatestReleaseInfo(out tag, out downloadUrl);
                }

                if (onStatus != null) onStatus("Downloading core engine...");

                string tempDir = Path.GetTempPath();
                tempZip = Path.Combine(tempDir, "croc_update_" + Guid.NewGuid().ToString("N") + ".zip");
                tempExtract = Path.Combine(tempDir, "extract_" + Guid.NewGuid().ToString("N"));

                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "iMShare-App");
                    client.DownloadFile(downloadUrl, tempZip);
                }

                if (onStatus != null) onStatus("Extracting core engine...");

                if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, true);
                Directory.CreateDirectory(tempExtract);

                ZipFile.ExtractToDirectory(tempZip, tempExtract);

                string foundExe = Directory.GetFiles(tempExtract, "croc.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (foundExe == null)
                {
                    if (onStatus != null) onStatus("croc.exe not found in archive.");
                    return false;
                }

                AtomicReplaceBinary(foundExe, destExe);

                string installedVer = GetCrocVersionForBinary(destExe);
                if (onStatus != null) onStatus("Core Engine ready (v" + NormalizeVersion(installedVer) + ")!");
                AppLogger.Log("Croc engine installed/updated at " + destExe + " -> version: " + installedVer);
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.LogException("CrocInstallerService.DownloadAndExtractCrocInternal", ex);
                if (onStatus != null) onStatus("Update failed: " + ex.Message);
                return false;
            }
            finally
            {
                try
                {
                    if (tempZip != null && File.Exists(tempZip)) File.Delete(tempZip);
                }
                catch { }
                try
                {
                    if (tempExtract != null && Directory.Exists(tempExtract)) Directory.Delete(tempExtract, true);
                }
                catch { }
            }
        }
    }

    public class AppUpdateInfo
    {
        public string Tag { get; set; }
        public string DownloadUrl { get; set; }
        public string ReleaseUrl { get; set; }
        public bool IsUpdateAvailable { get; set; }
        public string ErrorMessage { get; set; }

        public AppUpdateInfo()
        {
            Tag = "";
            DownloadUrl = "";
            ReleaseUrl = "";
            IsUpdateAvailable = false;
            ErrorMessage = "";
        }
    }

    public static class AppUpdaterService
    {
        public const string RepoOwner = "iMAboud";
        public const string RepoName = "iMShare-Beta";
        private const string LatestReleaseApiUrl = "https://api.github.com/repos/iMAboud/iMShare-Beta/releases/latest";
        private const string AllReleasesApiUrl = "https://api.github.com/repos/iMAboud/iMShare-Beta/releases?per_page=1";
        private static volatile bool _isUpdatingApp = false;

        public static bool IsUpdating { get { return _isUpdatingApp; } }

        public static string CurrentVersion
        {
            get
            {
                try
                {
                    var attrs = typeof(Program).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false);
                    if (attrs != null && attrs.Length > 0)
                    {
                        var attr = attrs[0] as System.Reflection.AssemblyInformationalVersionAttribute;
                        if (attr != null && !string.IsNullOrWhiteSpace(attr.InformationalVersion))
                        {
                            return attr.InformationalVersion.Trim();
                        }
                    }
                }
                catch { }
                return "beta-0";
            }
        }

        public static void CleanupOldAppBinaries()
        {
            string[] dirs = new string[]
            {
                AppDomain.CurrentDomain.BaseDirectory,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iMShare")
            };
            foreach (var dir in dirs)
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var oldExe in Directory.GetFiles(dir, "iMShare.exe.old.*"))
                    {
                        try { File.Delete(oldExe); } catch { }
                    }
                }
                catch { }
            }
        }

        private static bool IsDirWritable(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir)) return false;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".imshare_app_w_" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var fs = File.Create(probe)) { }
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsRemoteNewer(string currentTag, string remoteTag)
        {
            if (string.IsNullOrWhiteSpace(remoteTag)) return false;
            string cur = (currentTag ?? "").Trim();
            string rem = remoteTag.Trim();
            if (string.Equals(cur, rem, StringComparison.OrdinalIgnoreCase)) return false;

            var mCur = Regex.Match(cur, @"beta-(\d+)", RegexOptions.IgnoreCase);
            var mRem = Regex.Match(rem, @"beta-(\d+)", RegexOptions.IgnoreCase);
            if (mCur.Success && mRem.Success)
            {
                int cNum, rNum;
                if (int.TryParse(mCur.Groups[1].Value, out cNum) && int.TryParse(mRem.Groups[1].Value, out rNum))
                {
                    return rNum > cNum;
                }
            }

            if (string.Equals(cur, "beta-0", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            Version vCur, vRem;
            string sCur = Regex.Replace(cur, @"[^\d\.]", "").Trim('.');
            string sRem = Regex.Replace(rem, @"[^\d\.]", "").Trim('.');
            if (Version.TryParse(sCur, out vCur) && Version.TryParse(sRem, out vRem))
            {
                return vRem > vCur;
            }

            return !string.Equals(cur, rem, StringComparison.OrdinalIgnoreCase);
        }

        private static string FetchReleaseJson(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "iMShare-Beta";
            req.Accept = "application/vnd.github+json";
            req.Timeout = 10000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var reader = new StreamReader(resp.GetResponseStream()))
            {
                return reader.ReadToEnd();
            }
        }

        public static AppUpdateInfo CheckForUpdateSync()
        {
            var info = new AppUpdateInfo();
            try
            {
                string json = null;
                try
                {
                    json = FetchReleaseJson(LatestReleaseApiUrl);
                }
                catch (WebException wex)
                {
                    var httpResp = wex.Response as HttpWebResponse;
                    if (httpResp != null && httpResp.StatusCode == HttpStatusCode.NotFound)
                    {
                        json = FetchReleaseJson(AllReleasesApiUrl);
                    }
                    else
                    {
                        throw;
                    }
                }

                if (string.IsNullOrWhiteSpace(json))
                {
                    info.ErrorMessage = "No release data found.";
                    return info;
                }

                var tagMatch = Regex.Match(json, @"""tag_name""\s*:\s*""([^""]+)""");
                if (tagMatch.Success) info.Tag = tagMatch.Groups[1].Value.Trim();

                var htmlMatch = Regex.Match(json, @"""html_url""\s*:\s*""(https://github\.com/[^""]+/releases/tag/[^""]+)""");
                if (htmlMatch.Success) info.ReleaseUrl = htmlMatch.Groups[1].Value.Trim();

                var dlMatch = Regex.Match(json, @"""browser_download_url""\s*:\s*""([^""]+/iMShare\.exe)""", RegexOptions.IgnoreCase);
                if (dlMatch.Success) info.DownloadUrl = dlMatch.Groups[1].Value.Trim();

                if (!string.IsNullOrEmpty(info.Tag) && !string.IsNullOrEmpty(info.DownloadUrl))
                {
                    info.IsUpdateAvailable = IsRemoteNewer(CurrentVersion, info.Tag);
                }
                else
                {
                    info.ErrorMessage = "No iMShare.exe release asset found.";
                }
            }
            catch (Exception ex)
            {
                info.ErrorMessage = ex.Message;
                AppLogger.LogException("AppUpdaterService.CheckForUpdateSync", ex);
            }
            return info;
        }

        public static void CheckForUpdateAsync(Action<AppUpdateInfo> onComplete)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                var info = CheckForUpdateSync();
                if (onComplete != null)
                {
                    try { onComplete(info); } catch { }
                }
            });
        }

        public static void DownloadAndApplyUpdateAsync(AppUpdateInfo info, Action<string> onStatus, Action<int> onProgress, Action onBeforeExit, Action<string> onError)
        {
            if (info == null || string.IsNullOrEmpty(info.DownloadUrl))
            {
                if (onError != null) onError("Missing update download URL.");
                return;
            }
            if (_isUpdatingApp) return;
            _isUpdatingApp = true;

            ThreadPool.QueueUserWorkItem(delegate
            {
                string tempExe = Path.Combine(Path.GetTempPath(), "iMShare_update_" + Guid.NewGuid().ToString("N") + ".exe");
                try
                {
                    if (onStatus != null) onStatus("Downloading " + info.Tag + "...");

                    var req = (HttpWebRequest)WebRequest.Create(info.DownloadUrl);
                    req.UserAgent = "iMShare-Beta";
                    req.AllowAutoRedirect = true;
                    req.Timeout = 30000;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var respStream = resp.GetResponseStream())
                    using (var fs = new FileStream(tempExe, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        long totalBytes = resp.ContentLength;
                        byte[] buffer = new byte[16384];
                        long totalRead = 0;
                        int lastPct = -1;
                        int bytesRead;
                        while ((bytesRead = respStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            fs.Write(buffer, 0, bytesRead);
                            totalRead += bytesRead;
                            if (totalBytes > 0)
                            {
                                int pct = (int)((totalRead * 100L) / totalBytes);
                                if (pct != lastPct)
                                {
                                    lastPct = pct;
                                    if (onProgress != null) onProgress(pct);
                                }
                            }
                        }
                    }

                    var fi = new FileInfo(tempExe);
                    if (!fi.Exists || fi.Length < 100 * 1024)
                    {
                        throw new InvalidOperationException("Downloaded update file is incomplete.");
                    }
                    byte[] header = new byte[2];
                    using (var checkFs = File.OpenRead(tempExe))
                    {
                        if (checkFs.Read(header, 0, 2) < 2 || header[0] != 0x4D || header[1] != 0x5A)
                        {
                            throw new InvalidOperationException("Downloaded file is not a valid Windows executable.");
                        }
                    }

                    string currentExe = null;
                    try { currentExe = Process.GetCurrentProcess().MainModule.FileName; } catch { }
                    if (string.IsNullOrEmpty(currentExe)) currentExe = typeof(Program).Assembly.Location;

                    string currentDir = Path.GetDirectoryName(currentExe);
                    string targetExe = IsDirWritable(currentDir)
                        ? currentExe
                        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iMShare", "iMShare.exe");

                    string targetDir = Path.GetDirectoryName(targetExe);
                    if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

                    if (onStatus != null) onStatus("Installing & relaunching...");
                    if (onBeforeExit != null)
                    {
                        try { onBeforeExit(); } catch { }
                    }

                    string backup = null;
                    if (File.Exists(targetExe))
                    {
                        backup = targetExe + ".old." + Guid.NewGuid().ToString("N");
                        File.Move(targetExe, backup);
                    }

                    try
                    {
                        File.Copy(tempExe, targetExe, true);
                    }
                    catch
                    {
                        if (backup != null && File.Exists(backup) && !File.Exists(targetExe))
                        {
                            try { File.Move(backup, targetExe); } catch { }
                        }
                        throw;
                    }

                    try { if (File.Exists(tempExe)) File.Delete(tempExe); } catch { }

                    AppLogger.Log("AppUpdaterService: Updated to " + info.Tag + ", relaunching " + targetExe);
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = targetExe,
                        WorkingDirectory = targetDir,
                        UseShellExecute = true
                    });
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    _isUpdatingApp = false;
                    AppLogger.LogException("AppUpdaterService.DownloadAndApplyUpdateAsync", ex);
                    try { if (File.Exists(tempExe)) File.Delete(tempExe); } catch { }
                    if (onError != null) onError(ex.Message);
                }
            });
        }
    }

    public static class CrocProcessManager
    {
        private static readonly string[] FallbackPublicRelays = new string[]
        {
            "1.getcroc.com:9009",
            "2.getcroc.com:9009",
            "3.getcroc.com:9009",
            "4.getcroc.com:9009",
            "croc.fyrastack.com:9009",
            "relay.crocapp.dev:9009"
        };

        private static readonly object _relayCacheLock = new object();
        private static List<string> _cachedPublicRelays = null;
        private static DateTime _relayCacheTime = DateTime.MinValue;
        private static List<string> _probedRelayCache = null;
        private static DateTime _probedRelayCacheTime = DateTime.MinValue;
        private static readonly Dictionary<string, long> _lastRelayRtts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] RetryableErrorPatterns = new string[]
        {
            "could not connect", "i/o timeout", "connection refused", "no such host",
            "address already in use", "bind:", "dial tcp", "connection reset",
            "network is unreachable", "timed out", "EOF", "relay busy", "proxyconnect"
        };

        private static readonly string[] VersionOrAuthMismatchPatterns = new string[]
        {
            "bad secret", "authentication failed", "could not authenticate", "incompatible",
            "pake", "curve", "decryption", "unexpected eof", "eof", "version",
            "handshake", "invalid message"
        };

        private static readonly string[] NetworkBlockedPatterns = new string[]
        {
            "could not connect", "i/o timeout", "connection refused", "no such host",
            "dial tcp", "proxyconnect", "network is unreachable", "actively refused",
            "timed out", "connection reset", "no public relay"
        };

        private static readonly string[] FatalErrorPatterns = new string[]
        {
            "bad secret", "interrupted", "context canceled", "transfer canceled",
            "file already exists", "recipient refused", "incorrect code", "not ready"
        };

        public static void KillAllCrocProcesses()
        {
            try
            {
                var processes = Process.GetProcessesByName("croc");
                foreach (var p in processes)
                {
                    try { p.Kill(); } catch { }
                }
            }
            catch { }
        }

        public static List<string> DiscoverPublicRelays()
        {
            lock (_relayCacheLock)
            {
                if (_cachedPublicRelays != null && (DateTime.UtcNow - _relayCacheTime).TotalMinutes < 10)
                {
                    return new List<string>(_cachedPublicRelays);
                }
            }

            var discovered = new List<string>();
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("https://cloudflare-dns.com/dns-query?name=relays.getcroc.com&type=TXT");
                req.Accept = "application/dns-json";
                req.UserAgent = "iMShare-App";
                req.Timeout = 3500;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                {
                    string json = reader.ReadToEnd();
                    var m = Regex.Match(json, @"v=croc1;relays=([^""\\]+)");
                    if (m.Success)
                    {
                        string[] parts = m.Groups[1].Value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (string raw in parts)
                        {
                            string addr = raw.Trim();
                            if (!string.IsNullOrEmpty(addr) && addr.Contains(":") && !discovered.Contains(addr))
                            {
                                discovered.Add(addr);
                            }
                        }
                    }
                }
            }
            catch { }

            foreach (string fb in FallbackPublicRelays)
            {
                if (!discovered.Contains(fb)) discovered.Add(fb);
            }

            lock (_relayCacheLock)
            {
                _cachedPublicRelays = new List<string>(discovered);
                _relayCacheTime = DateTime.UtcNow;
            }
            return discovered;
        }

        private static bool TryParseHostPort(string hostPort, out string host, out int port)
        {
            host = "";
            port = 9009;
            if (string.IsNullOrEmpty(hostPort)) return false;
            string s = hostPort.Trim();
            if (s.StartsWith("["))
            {
                int closeIdx = s.IndexOf(']');
                if (closeIdx <= 1) return false;
                host = s.Substring(1, closeIdx - 1);
                if (closeIdx + 2 < s.Length && s[closeIdx + 1] == ':')
                {
                    int.TryParse(s.Substring(closeIdx + 2), out port);
                }
                return true;
            }
            int colonIdx = s.LastIndexOf(':');
            if (colonIdx > 0)
            {
                host = s.Substring(0, colonIdx);
                int.TryParse(s.Substring(colonIdx + 1), out port);
                return port > 0 && port <= 65535;
            }
            host = s;
            return !string.IsNullOrEmpty(host);
        }

        public static long GetRelayRttMs(string hostPort)
        {
            if (string.IsNullOrEmpty(hostPort)) return -1;
            lock (_relayCacheLock)
            {
                long rtt;
                if (_lastRelayRtts.TryGetValue(hostPort.Trim(), out rtt)) return rtt;
            }
            return -1;
        }

        public static bool ProbeTcpReachable(string hostPort, int timeoutMs)
        {
            long dummy;
            return ProbeTcpReachable(hostPort, timeoutMs, out dummy);
        }

        public static bool ProbeTcpReachable(string hostPort, int timeoutMs, out long rttMs)
        {
            rttMs = long.MaxValue;
            string host;
            int port;
            if (!TryParseHostPort(hostPort, out host, out port)) return false;

            TcpClient client = null;
            try
            {
                var sw = Stopwatch.StartNew();
                IPAddress ip;
                if (IPAddress.TryParse(host, out ip))
                {
                    client = new TcpClient(ip.AddressFamily);
                }
                else
                {
                    client = new TcpClient();
                }
                IAsyncResult ar = client.BeginConnect(host, port, null, null);
                bool ok = ar.AsyncWaitHandle.WaitOne(timeoutMs, false);
                if (!ok) return false;
                client.EndConnect(ar);
                sw.Stop();
                if (client.Connected)
                {
                    rttMs = Math.Max(1L, sw.ElapsedMilliseconds);
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (client != null)
                {
                    try { client.Close(); } catch { }
                }
            }
        }

        public static List<string> ProbeReachableRelays(List<string> candidates, int timeoutMs)
        {
            var result = new List<string>();
            if (candidates == null || candidates.Count == 0) return result;

            lock (_relayCacheLock)
            {
                if (_probedRelayCache != null && (DateTime.UtcNow - _probedRelayCacheTime).TotalMinutes < 3)
                {
                    return new List<string>(_probedRelayCache);
                }
            }

            bool[] flags = new bool[candidates.Count];
            long[] rtts = new long[candidates.Count];
            for (int i = 0; i < candidates.Count; i++) rtts[i] = long.MaxValue;

            using (var cde = new CountdownEvent(candidates.Count))
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    int idx = i;
                    string addr = candidates[idx];
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            long rtt;
                            flags[idx] = ProbeTcpReachable(addr, timeoutMs, out rtt);
                            rtts[idx] = rtt;
                        }
                        catch
                        {
                            flags[idx] = false;
                        }
                        finally
                        {
                            try { cde.Signal(); } catch { }
                        }
                    });
                }
                cde.Wait(timeoutMs + 600);
            }

            var ranked = new List<KeyValuePair<string, long>>();
            for (int i = 0; i < candidates.Count; i++)
            {
                if (flags[i])
                {
                    ranked.Add(new KeyValuePair<string, long>(candidates[i], rtts[i]));
                }
            }
            ranked.Sort(delegate(KeyValuePair<string, long> a, KeyValuePair<string, long> b)
            {
                return a.Value.CompareTo(b.Value);
            });

            lock (_relayCacheLock)
            {
                foreach (var kv in ranked)
                {
                    result.Add(kv.Key);
                    _lastRelayRtts[kv.Key] = kv.Value;
                }
                if (result.Count > 0)
                {
                    _probedRelayCache = new List<string>(result);
                    _probedRelayCacheTime = DateTime.UtcNow;
                }
            }

            if (ranked.Count > 0)
            {
                AppLogger.Log(string.Format("Fastest reachable relay: {0} ({1}ms)", ranked[0].Key, ranked[0].Value));
            }
            return result;
        }

        public static string GetRelayRttSnapshotJson()
        {
            lock (_relayCacheLock)
            {
                if (_lastRelayRtts.Count == 0) return "{}";
                try
                {
                    var dict = new Dictionary<string, long>();
                    foreach (var kv in _lastRelayRtts) dict[kv.Key] = kv.Value;
                    return new JavaScriptSerializer().Serialize(dict);
                }
                catch
                {
                    return "{}";
                }
            }
        }

        public static bool HasSystemProxyEnv()
        {
            try
            {
                var env = Environment.GetEnvironmentVariables();
                foreach (System.Collections.DictionaryEntry entry in env)
                {
                    string k = entry.Key != null ? entry.Key.ToString() : "";
                    string v = entry.Value != null ? entry.Value.ToString() : "";
                    if (string.IsNullOrWhiteSpace(v)) continue;
                    if (string.Equals(k, "HTTP_PROXY", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(k, "HTTPS_PROXY", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(k, "ALL_PROXY", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(k, "SOCKS5_PROXY", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static void ApplyProxyEnvironment(ProcessStartInfo psi, bool clearProxyEnv)
        {
            if (psi == null || !clearProxyEnv) return;
            try
            {
                var keysToRemove = new List<string>();
                foreach (string key in psi.EnvironmentVariables.Keys)
                {
                    if (string.Equals(key, "HTTP_PROXY", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(key, "HTTPS_PROXY", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(key, "ALL_PROXY", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(key, "SOCKS5_PROXY", StringComparison.OrdinalIgnoreCase))
                    {
                        keysToRemove.Add(key);
                    }
                }
                foreach (string k in keysToRemove)
                {
                    psi.EnvironmentVariables.Remove(k);
                }
                psi.EnvironmentVariables["HTTP_PROXY"] = "";
                psi.EnvironmentVariables["HTTPS_PROXY"] = "";
                psi.EnvironmentVariables["ALL_PROXY"] = "";
                psi.EnvironmentVariables["SOCKS5_PROXY"] = "";
            }
            catch { }
        }

        public static List<RelayStrategy> GetRelayStrategies(AppSettings settings)
        {
            bool anyReachable;
            return BuildTransferStrategies(settings, false, null, out anyReachable);
        }

        public static List<RelayStrategy> BuildTransferStrategies(AppSettings settings, bool isSender, string preferredPeerRelay, out bool anyPort9009Reachable)
        {
            var list = new List<RelayStrategy>();
            anyPort9009Reachable = true;
            bool hasProxy = HasSystemProxyEnv();

            if (settings != null && !string.IsNullOrEmpty(settings.custom_relay_server))
            {
                string customAddr = settings.custom_relay_server.Trim();
                string customPass = !string.IsNullOrEmpty(settings.custom_relay_password) ? settings.custom_relay_password.Trim() : "";

                var f1 = new Dictionary<string, string> { { "--relay", customAddr } };
                if (!string.IsNullOrEmpty(customPass)) f1["--pass"] = customPass;
                if (isSender)
                {
                    f1["--transport"] = "auto";
                    f1["--transfers"] = "8";
                }
                list.Add(new RelayStrategy("Custom Relay (" + customAddr + ")", f1) { RelayAddress = customAddr, ClearProxyEnv = true });

                var f2 = new Dictionary<string, string> { { "--relay", customAddr }, { "--internal-dns", null } };
                if (!string.IsNullOrEmpty(customPass)) f2["--pass"] = customPass;
                if (isSender)
                {
                    f2["--no-local"] = null;
                    f2["--no-multi"] = null;
                    f2["--transport"] = "relay";
                }
                list.Add(new RelayStrategy("Custom Relay Hardened (" + customAddr + ")", f2) { RelayAddress = customAddr, ClearProxyEnv = true });

                if (hasProxy)
                {
                    var f3 = new Dictionary<string, string> { { "--relay", customAddr } };
                    if (!string.IsNullOrEmpty(customPass)) f3["--pass"] = customPass;
                    list.Add(new RelayStrategy("Custom Relay via Proxy (" + customAddr + ")", f3) { RelayAddress = customAddr, ClearProxyEnv = false });
                }
                return list;
            }

            bool skipFullProbe = false;
            if (!string.IsNullOrEmpty(preferredPeerRelay))
            {
                long peerRtt;
                if (GetRelayRttMs(preferredPeerRelay) > 0 || ProbeTcpReachable(preferredPeerRelay.Trim(), 1200, out peerRtt))
                {
                    skipFullProbe = true;
                }
            }

            List<string> pool = DiscoverPublicRelays();
            List<string> reachable = skipFullProbe ? new List<string> { preferredPeerRelay.Trim() } : ProbeReachableRelays(pool, 1400);
            anyPort9009Reachable = reachable.Count > 0;

            string primaryRelay = reachable.Count > 0 ? reachable[0] : pool[0];
            string secondaryRelay = reachable.Count > 1 ? reachable[1] : (pool.Count > 1 ? pool[1] : primaryRelay);

            if (!string.IsNullOrEmpty(preferredPeerRelay))
            {
                string peerAddr = preferredPeerRelay.Trim();
                var p1 = new Dictionary<string, string> { { "--relay", peerAddr } };
                if (isSender)
                {
                    p1["--transport"] = "auto";
                    p1["--transfers"] = "8";
                }
                list.Add(new RelayStrategy("Peer Relay (" + peerAddr + ")", p1) { RelayAddress = peerAddr, ClearProxyEnv = true });

                var p2 = new Dictionary<string, string> { { "--relay", peerAddr }, { "--internal-dns", null } };
                if (isSender)
                {
                    p2["--no-local"] = null;
                    p2["--no-multi"] = null;
                    p2["--transport"] = "relay";
                }
                list.Add(new RelayStrategy("Peer Relay Hardened (" + peerAddr + ")", p2) { RelayAddress = peerAddr, ClearProxyEnv = true });
            }

            if (anyPort9009Reachable)
            {
                var s1 = new Dictionary<string, string>();
                s1["--relay"] = primaryRelay;
                if (isSender)
                {
                    s1["--transport"] = "auto";
                    s1["--transfers"] = "8";
                }
                list.Add(new RelayStrategy("Public Relay (" + primaryRelay + ")", s1) { RelayAddress = primaryRelay, ClearProxyEnv = true });

                var s2 = new Dictionary<string, string>
                {
                    { "--relay", primaryRelay },
                    { "--internal-dns", null }
                };
                if (isSender)
                {
                    s2["--no-local"] = null;
                    s2["--transport"] = "auto";
                }
                list.Add(new RelayStrategy("Internal DNS (" + primaryRelay + ")", s2) { RelayAddress = primaryRelay, ClearProxyEnv = true });

                var s3 = new Dictionary<string, string>
                {
                    { "--relay", secondaryRelay },
                    { "--internal-dns", null }
                };
                if (isSender)
                {
                    s3["--no-local"] = null;
                    s3["--no-multi"] = null;
                    s3["--transport"] = "relay";
                }
                list.Add(new RelayStrategy("Strict Firewall Bypass (" + secondaryRelay + ")", s3) { RelayAddress = secondaryRelay, ClearProxyEnv = true });

                if (hasProxy)
                {
                    var s4 = new Dictionary<string, string> { { "--relay", primaryRelay } };
                    if (isSender) s4["--transport"] = "auto";
                    list.Add(new RelayStrategy("System Proxy Relay (" + primaryRelay + ")", s4) { RelayAddress = primaryRelay, ClearProxyEnv = false });
                }

                if (isSender)
                {
                    list.Add(new RelayStrategy("Encrypted HTTPS Relay (Port 443)", new Dictionary<string, string>()) { UseStoreMode = true, ClearProxyEnv = false });
                }
            }
            else
            {
                if (isSender)
                {
                    list.Add(new RelayStrategy("Encrypted HTTPS Relay (Port 443)", new Dictionary<string, string>()) { UseStoreMode = true, ClearProxyEnv = false });
                }
                if (hasProxy)
                {
                    var sp = new Dictionary<string, string> { { "--relay", primaryRelay } };
                    if (isSender) sp["--transport"] = "auto";
                    list.Add(new RelayStrategy("System Proxy Relay (" + primaryRelay + ")", sp) { RelayAddress = primaryRelay, ClearProxyEnv = false });
                }
                var fb = new Dictionary<string, string>
                {
                    { "--relay", primaryRelay },
                    { "--internal-dns", null }
                };
                if (isSender)
                {
                    fb["--no-local"] = null;
                    fb["--no-multi"] = null;
                    fb["--transport"] = "relay";
                }
                list.Add(new RelayStrategy("Fallback Public Relay (" + primaryRelay + ")", fb) { RelayAddress = primaryRelay, ClearProxyEnv = true });
            }

            return list;
        }

        public static bool IsRetryableError(string output)
        {
            if (string.IsNullOrEmpty(output)) return false;
            string lower = output.ToLowerInvariant();
            return RetryableErrorPatterns.Any(p => lower.Contains(p.ToLowerInvariant()));
        }

        public static bool IsVersionOrAuthMismatchError(string output)
        {
            if (string.IsNullOrEmpty(output)) return false;
            string lower = output.ToLowerInvariant();
            return VersionOrAuthMismatchPatterns.Any(p => lower.Contains(p));
        }

        public static bool IsNetworkBlockedError(string output)
        {
            if (string.IsNullOrEmpty(output)) return false;
            string lower = output.ToLowerInvariant();
            return NetworkBlockedPatterns.Any(p => lower.Contains(p));
        }

        public static bool IsInvalidFlagError(string output)
        {
            if (string.IsNullOrEmpty(output)) return false;
            return output.IndexOf("flag provided but not defined", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsAnyCrocProcessRunning()
        {
            try
            {
                return Process.GetProcessesByName("croc").Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static readonly StringBuilder _debugLogBuffer = new StringBuilder();
        private static readonly object _debugLock = new object();
        public static event Action<string> DebugLogAppended;

        public static void AppendDebugLog(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            bool isProgressBarLine = Regex.IsMatch(text, @"\d+%\s*\|");
            if (!isProgressBarLine)
            {
                lock (_debugLock)
                {
                    if (_debugLogBuffer.Length > 200000) _debugLogBuffer.Remove(0, 50000);
                    _debugLogBuffer.Append(text);
                }
                AppLogger.Log(text);
            }
            if (DebugLogAppended != null && !isProgressBarLine)
            {
                try { DebugLogAppended(text); } catch { }
            }
        }

        public static string GetDebugLogs()
        {
            lock (_debugLock)
            {
                return _debugLogBuffer.ToString();
            }
        }

        public static void ClearDebugLogs()
        {
            lock (_debugLock)
            {
                _debugLogBuffer.Length = 0;
            }
        }
    }

    public class ChatMessage
    {
        public string id { get; set; }
        public string clientId { get; set; }
        public string sender { get; set; }
        public string senderCode { get; set; }
        public string machineName { get; set; }
        public string text { get; set; }
        public string time { get; set; }
        public bool isMe { get; set; }
    }

    public class TransferChatService : IDisposable
    {
        private ClientWebSocket _ws;
        private CancellationTokenSource _cts;
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();
        private string _currentRoom = "";
        private string _mySenderName = "User";
        private string _mySenderCode = "";
        private readonly string _myClientId = Guid.NewGuid().ToString("N");
        private readonly object _lock = new object();
        private bool _isConnecting = false;

        public event Action<ChatMessage> MessageReceived;
        public event Action<string, bool> StatusChanged;

        public bool IsConnected
        {
            get
            {
                try
                {
                    return _ws != null && _ws.State == WebSocketState.Open;
                }
                catch
                {
                    return false;
                }
            }
        }

        public void ConnectRoom(string roomCode, string mySenderName, string mySenderCode = "")
        {
            if (string.IsNullOrEmpty(roomCode)) return;

            string cleanRoom = Regex.Replace(roomCode, @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();
            if (string.IsNullOrEmpty(cleanRoom)) cleanRoom = "general";

            lock (_lock)
            {
                if (_currentRoom == cleanRoom && IsConnected) return;
                _currentRoom = cleanRoom;
                _mySenderName = mySenderName;
                _mySenderCode = mySenderCode ?? "";
                DisconnectInternal();

                _cts = new CancellationTokenSource();
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    CancellationToken token = CancellationToken.None;
                    lock (_lock)
                    {
                        if (_cts != null) token = _cts.Token;
                    }
                    ConnectAsync(cleanRoom, token);
                }
                catch { }
            });
        }

        private async void ConnectAsync(string room, CancellationToken token)
        {
            try
            {
                lock (_lock)
                {
                    if (_isConnecting) return;
                    _isConnecting = true;
                }

                if (StatusChanged != null)
                {
                    try { StatusChanged("Connecting...", false); } catch { }
                }

                var ws = new ClientWebSocket();
                lock (_lock) { _ws = ws; }

                string topic = "imshare_" + room;
                string url = "wss://ntfy.sh/" + topic + "/ws";
                await ws.ConnectAsync(new Uri(url), token);

                lock (_lock) { _isConnecting = false; }

                if (StatusChanged != null)
                {
                    try { StatusChanged("Connected", true); } catch { }
                }

                byte[] buffer = new byte[8192];
                var sb = new StringBuilder();

                while (!token.IsCancellationRequested && ws != null && ws.State == WebSocketState.Open)
                {
                    WebSocketReceiveResult result = null;
                    try
                    {
                        result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception)
                    {
                        break;
                    }

                    if (result == null || result.MessageType == WebSocketMessageType.Close)
                    {
                        try
                        {
                            if (ws.State == WebSocketState.Open)
                            {
                                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
                            }
                        }
                        catch { }
                        break;
                    }

                    sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                    if (result.EndOfMessage)
                    {
                        string rawMsg = sb.ToString();
                        sb.Length = 0;
                        ProcessIncomingRawMessage(rawMsg);
                    }
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                lock (_lock) { _isConnecting = false; }
                if (!token.IsCancellationRequested)
                {
                    if (StatusChanged != null)
                    {
                        try { StatusChanged("Reconnecting...", false); } catch { }
                    }

                    // Auto-reconnect after 2.5s if not cancelled
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            Thread.Sleep(2500);
                            lock (_lock)
                            {
                                if (!token.IsCancellationRequested && !string.IsNullOrEmpty(_currentRoom) && !IsConnected)
                                {
                                    ConnectAsync(_currentRoom, token);
                                }
                            }
                        }
                        catch { }
                    });
                }
            }
        }

        private void ProcessIncomingRawMessage(string raw)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(raw)) return;

                Dictionary<string, object> envelope = null;
                try
                {
                    envelope = _serializer.Deserialize<Dictionary<string, object>>(raw);
                }
                catch { }

                if (envelope == null) return;
                object eventObj;
                if (!envelope.TryGetValue("event", out eventObj) || eventObj == null || eventObj.ToString() != "message")
                {
                    return;
                }

                object messageObj;
                if (!envelope.TryGetValue("message", out messageObj) || messageObj == null)
                {
                    return;
                }

                string innerJson = messageObj.ToString();
                ChatMessage msg = null;
                try
                {
                    msg = _serializer.Deserialize<ChatMessage>(innerJson);
                }
                catch { }

                if (msg == null || string.IsNullOrEmpty(msg.text))
                {
                    if (string.IsNullOrEmpty(innerJson) || (innerJson.Contains(";") && (innerJson.Contains("9999") || innerJson.Contains("192.") || innerJson.Contains("10.") || innerJson.Contains("172.") || innerJson.Contains("Screen"))))
                    {
                        return; // Discard raw stream signaling heartbeat packets!
                    }

                    msg = new ChatMessage
                    {
                        id = Guid.NewGuid().ToString("N"),
                        clientId = "peer",
                        sender = "Peer",
                        text = innerJson,
                        time = DateTime.Now.ToString("HH:mm"),
                        isMe = false
                    };
                }
                else
                {
                    if (!string.IsNullOrEmpty(msg.clientId) && msg.clientId == _myClientId)
                    {
                        return;
                    }
                    msg.isMe = false;
                }

                if (MessageReceived != null)
                {
                    try { MessageReceived(msg); } catch { }
                }
            }
            catch { }
        }

        public async Task<bool> SendMessageAsync(string text, string mySenderCode = "")
        {
            if (string.IsNullOrWhiteSpace(text)) return false;

            if (string.IsNullOrEmpty(mySenderCode)) mySenderCode = _mySenderCode;

            var msg = new ChatMessage
            {
                id = Guid.NewGuid().ToString("N"),
                clientId = _myClientId,
                sender = !string.IsNullOrEmpty(_mySenderName) ? _mySenderName : Environment.MachineName,
                senderCode = mySenderCode,
                machineName = Environment.MachineName,
                text = text.Trim(),
                time = DateTime.Now.ToString("HH:mm"),
                isMe = true
            };

            string json = _serializer.Serialize(msg);
            byte[] bytes = Encoding.UTF8.GetBytes(json);

            if (MessageReceived != null)
            {
                try { MessageReceived(msg); } catch { }
            }

            try
            {
                string topic = "imshare_" + _currentRoom;
                var req = (HttpWebRequest)WebRequest.Create("https://ntfy.sh/" + topic);
                req.Method = "POST";
                req.Timeout = 5000;
                using (var stream = await req.GetRequestStreamAsync())
                {
                    await stream.WriteAsync(bytes, 0, bytes.Length);
                }
                using (var resp = (HttpWebResponse)await req.GetResponseAsync())
                {
                    return resp.StatusCode == HttpStatusCode.OK;
                }
            }
            catch
            {
                return false;
            }
        }

        private void DisconnectInternal()
        {
            try
            {
                if (_cts != null)
                {
                    _cts.Cancel();
                    _cts.Dispose();
                    _cts = null;
                }
                if (_ws != null)
                {
                    try
                    {
                        if (_ws.State == WebSocketState.Open)
                        {
                            _ws.Abort();
                        }
                    }
                    catch { }
                    _ws.Dispose();
                    _ws = null;
                }
            }
            catch { }
            if (StatusChanged != null)
            {
                try { StatusChanged("Offline", false); } catch { }
            }
        }

        public void Disconnect()
        {
            lock (_lock)
            {
                _currentRoom = "";
                DisconnectInternal();
            }
        }

        public void Dispose()
        {
            Disconnect();
        }
    }
    public class TransferSignalMessage
    {
        public string clientId { get; set; }
        public string type { get; set; }
        public string role { get; set; }
        public string crocVersion { get; set; }
        public string relay { get; set; }
        public string storeToken { get; set; }
        public double timestamp { get; set; }
    }

    public class TransferSignalService : IDisposable
    {
        private ClientWebSocket _ws;
        private CancellationTokenSource _cts;
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();
        private string _currentRoom = "";
        private readonly string _myClientId = Guid.NewGuid().ToString("N");
        private readonly object _lock = new object();
        private bool _isConnecting = false;

        public event Action<TransferSignalMessage> SignalReceived;
        public event Action Connected;

        public bool IsConnected
        {
            get
            {
                try
                {
                    return _ws != null && _ws.State == WebSocketState.Open;
                }
                catch
                {
                    return false;
                }
            }
        }

        public void ConnectRoom(string roomCode)
        {
            if (string.IsNullOrEmpty(roomCode)) return;
            string cleanRoom = Regex.Replace(roomCode, @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();
            if (string.IsNullOrEmpty(cleanRoom)) return;

            lock (_lock)
            {
                if (_currentRoom == cleanRoom && IsConnected) return;
                _currentRoom = cleanRoom;
                DisconnectInternal();
                _cts = new CancellationTokenSource();
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    CancellationToken token = CancellationToken.None;
                    lock (_lock)
                    {
                        if (_cts != null) token = _cts.Token;
                    }
                    ConnectAsync(cleanRoom, token);
                }
                catch { }
            });
        }

        private async void ConnectAsync(string room, CancellationToken token)
        {
            try
            {
                lock (_lock)
                {
                    if (_isConnecting) return;
                    _isConnecting = true;
                }

                var ws = new ClientWebSocket();
                lock (_lock) { _ws = ws; }

                string topic = "imshare_sig_" + room;
                string url = "wss://ntfy.sh/" + topic + "/ws?since=60s";
                await ws.ConnectAsync(new Uri(url), token);

                lock (_lock) { _isConnecting = false; }
                var connEvt = Connected;
                if (connEvt != null)
                {
                    try { connEvt(); } catch { }
                }

                byte[] buffer = new byte[8192];
                var sb = new StringBuilder();

                while (!token.IsCancellationRequested && ws != null && ws.State == WebSocketState.Open)
                {
                    WebSocketReceiveResult result = null;
                    try
                    {
                        result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception)
                    {
                        break;
                    }

                    if (result == null || result.MessageType == WebSocketMessageType.Close)
                    {
                        try
                        {
                            if (ws.State == WebSocketState.Open)
                            {
                                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
                            }
                        }
                        catch { }
                        break;
                    }

                    sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                    if (result.EndOfMessage)
                    {
                        string rawMsg = sb.ToString();
                        sb.Length = 0;
                        ProcessIncomingSignal(rawMsg);
                    }
                }
            }
            catch { }
            finally
            {
                lock (_lock) { _isConnecting = false; }
                if (!token.IsCancellationRequested)
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            Thread.Sleep(2500);
                            lock (_lock)
                            {
                                if (!token.IsCancellationRequested && !string.IsNullOrEmpty(_currentRoom) && !IsConnected)
                                {
                                    ConnectAsync(_currentRoom, token);
                                }
                            }
                        }
                        catch { }
                    });
                }
            }
        }

        private void ProcessIncomingSignal(string raw)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(raw)) return;
                var envelope = _serializer.Deserialize<Dictionary<string, object>>(raw);
                if (envelope == null) return;

                object eventObj;
                if (!envelope.TryGetValue("event", out eventObj) || eventObj == null || eventObj.ToString() != "message") return;

                object messageObj;
                if (!envelope.TryGetValue("message", out messageObj) || messageObj == null) return;

                var sig = _serializer.Deserialize<TransferSignalMessage>(messageObj.ToString());
                if (sig == null || string.IsNullOrEmpty(sig.type)) return;
                if (!string.IsNullOrEmpty(sig.clientId) && sig.clientId == _myClientId) return;
                if (sig.timestamp > 0 && Math.Abs(SettingsService.GetCurrentUnixTimestamp() - sig.timestamp) > 90) return;

                var evt = SignalReceived;
                if (evt != null)
                {
                    try { evt(sig); } catch { }
                }
            }
            catch { }
        }

        public void SendSignalAsync(TransferSignalMessage msg)
        {
            if (msg == null) return;
            string room;
            lock (_lock) { room = _currentRoom; }
            if (string.IsNullOrEmpty(room)) return;

            msg.clientId = _myClientId;
            msg.timestamp = SettingsService.GetCurrentUnixTimestamp();

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string json = _serializer.Serialize(msg);
                    byte[] bytes = Encoding.UTF8.GetBytes(json);
                    string topic = "imshare_sig_" + room;
                    var req = (HttpWebRequest)WebRequest.Create("https://ntfy.sh/" + topic);
                    req.Method = "POST";
                    req.Timeout = 5000;
                    using (var stream = req.GetRequestStream())
                    {
                        stream.Write(bytes, 0, bytes.Length);
                    }
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                    }
                }
                catch { }
            });
        }

        private void DisconnectInternal()
        {
            try
            {
                if (_cts != null)
                {
                    _cts.Cancel();
                    _cts.Dispose();
                    _cts = null;
                }
                if (_ws != null)
                {
                    try
                    {
                        if (_ws.State == WebSocketState.Open)
                        {
                            _ws.Abort();
                        }
                    }
                    catch { }
                    _ws.Dispose();
                    _ws = null;
                }
            }
            catch { }
        }

        public void Disconnect()
        {
            lock (_lock)
            {
                _currentRoom = "";
                DisconnectInternal();
            }
        }

        public void Dispose()
        {
            Disconnect();
        }
    }

    public static class SessionTelemetry
    {
        public const string EndpointUrl = "https://imshare-telemetry.a-boby14.workers.dev/ingest";
        private const string IngestHeaderValue = "ims_beta_ingest_v1_9f4c2a8e";

        public static string ComputeRoomHash(string roomCode)
        {
            try
            {
                string clean = Regex.Replace(roomCode ?? "", @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();
                if (string.IsNullOrEmpty(clean)) clean = "empty";
                using (var sha = System.Security.Cryptography.SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(clean));
                    var sb = new StringBuilder(16);
                    for (int i = 0; i < 8 && i < hash.Length; i++)
                    {
                        sb.Append(hash[i].ToString("x2"));
                    }
                    return sb.ToString();
                }
            }
            catch
            {
                return "unknown";
            }
        }

        public static void PostPayloadAsync(Dictionary<string, object> payload)
        {
            if (payload == null) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var js = new JavaScriptSerializer { MaxJsonLength = 512 * 1024 };
                    string json = js.Serialize(payload);
                    byte[] bytes = Encoding.UTF8.GetBytes(json);
                    var req = (HttpWebRequest)WebRequest.Create(EndpointUrl);
                    req.Method = "POST";
                    req.ContentType = "application/json";
                    req.Headers["X-iMShare-Ingest"] = IngestHeaderValue;
                    req.UserAgent = "iMShare-Telemetry/" + AppUpdaterService.CurrentVersion;
                    req.Timeout = 5000;
                    req.ReadWriteTimeout = 5000;
                    using (var s = req.GetRequestStream())
                    {
                        s.Write(bytes, 0, bytes.Length);
                    }
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                    }
                }
                catch { }
            });
        }
    }

    public class TransferSessionTrace
    {
        private readonly object _lock = new object();
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        private readonly List<Dictionary<string, object>> _events = new List<Dictionary<string, object>>();
        private readonly StringBuilder _rawHead = new StringBuilder();
        private readonly StringBuilder _rawTail = new StringBuilder();
        private const int MaxHeadChars = 16384;
        private const int MaxTailChars = 40000;

        public string session_id;
        public string room_hash;
        public string role;
        public string app_version;
        public string croc_version;
        public string machine_name;
        public string os_version;
        public string started_at_utc;
        public string ended_at_utc;

        public long? time_to_signal_ms;
        public long? time_to_relay_probe_ms;
        public long? time_to_croc_spawn_ms;
        public long? time_to_peer_connect_ms;
        public long? time_to_first_byte_ms;
        public long? transfer_ms;
        public long? total_ms;

        public string outcome = "in_progress";
        public string selected_relay = "";
        public string peer_relay = "";
        public string strategy_used = "";
        public int attempt_count = 0;
        public int nudge_restarts = 0;
        public int compress_enabled = 0;
        public int file_count = 0;
        public long total_bytes = 0;
        public long avg_speed_bps = 0;
        public string relay_rtts_json = "{}";
        private bool _interimUploaded = false;
        private long _firstByteMs = -1;

        public TransferSessionTrace(string roleName, string roomCode, string crocVer, int files, long bytes, bool compressOn)
        {
            session_id = Guid.NewGuid().ToString("N");
            role = roleName;
            room_hash = SessionTelemetry.ComputeRoomHash(roomCode);
            app_version = AppUpdaterService.CurrentVersion;
            croc_version = CrocInstallerService.NormalizeVersion(crocVer);
            try { machine_name = Environment.MachineName; } catch { machine_name = ""; }
            try { os_version = Environment.OSVersion.VersionString; } catch { os_version = ""; }
            started_at_utc = DateTime.UtcNow.ToString("o");
            file_count = files;
            total_bytes = bytes;
            compress_enabled = compressOn ? 1 : 0;
            RecordEvent("session_start", role);
        }

        public long ElapsedMs { get { return _sw.ElapsedMilliseconds; } }

        public void RecordEvent(string ev, string detail)
        {
            lock (_lock)
            {
                if (_events.Count >= 200) return;
                var d = new Dictionary<string, object>();
                d["t_ms"] = _sw.ElapsedMilliseconds;
                d["utc"] = DateTime.UtcNow.ToString("HH:mm:ss.fff");
                d["ev"] = ev ?? "";
                if (!string.IsNullOrEmpty(detail)) d["detail"] = detail.Length > 240 ? detail.Substring(0, 240) : detail;
                _events.Add(d);
            }
        }

        public void AppendRawLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string trimmed = line.Trim();
            if (trimmed.Contains("% |") && !trimmed.Contains("0% |") && !trimmed.Contains("100% |"))
            {
                return;
            }
            lock (_lock)
            {
                string entry = string.Format("[+{0}ms] {1}\n", _sw.ElapsedMilliseconds, trimmed);
                if (_rawHead.Length + entry.Length <= MaxHeadChars)
                {
                    _rawHead.Append(entry);
                }
                else
                {
                    _rawTail.Append(entry);
                    if (_rawTail.Length > MaxTailChars)
                    {
                        _rawTail.Remove(0, _rawTail.Length - MaxTailChars);
                    }
                }
            }
        }

        public void MarkSignalConnected()
        {
            lock (_lock)
            {
                if (!time_to_signal_ms.HasValue)
                {
                    time_to_signal_ms = _sw.ElapsedMilliseconds;
                    RecordEventLocked("signal_ws_open", "");
                }
            }
        }

        public void MarkRelayProbed(string rttsJson)
        {
            lock (_lock)
            {
                if (!time_to_relay_probe_ms.HasValue)
                {
                    time_to_relay_probe_ms = _sw.ElapsedMilliseconds;
                    if (!string.IsNullOrEmpty(rttsJson)) relay_rtts_json = rttsJson;
                    RecordEventLocked("relay_probe_done", "");
                }
            }
        }

        public void MarkCrocSpawn(string strategyLabel, string relay)
        {
            lock (_lock)
            {
                attempt_count++;
                if (!time_to_croc_spawn_ms.HasValue) time_to_croc_spawn_ms = _sw.ElapsedMilliseconds;
                strategy_used = strategyLabel ?? "";
                selected_relay = relay ?? "";
                RecordEventLocked("croc_spawn", strategy_used);
            }
        }

        public void MarkPeerConnect()
        {
            lock (_lock)
            {
                if (!time_to_peer_connect_ms.HasValue)
                {
                    time_to_peer_connect_ms = _sw.ElapsedMilliseconds;
                    RecordEventLocked("peer_connect", selected_relay);
                }
            }
        }

        public void MarkFirstByte()
        {
            lock (_lock)
            {
                if (!time_to_first_byte_ms.HasValue)
                {
                    long ms = _sw.ElapsedMilliseconds;
                    time_to_first_byte_ms = ms;
                    _firstByteMs = ms;
                    RecordEventLocked("first_byte", "");
                }
            }
        }

        public void Finish(string finalOutcome, long bytesTransferred)
        {
            lock (_lock)
            {
                long endMs = _sw.ElapsedMilliseconds;
                total_ms = endMs;
                ended_at_utc = DateTime.UtcNow.ToString("o");
                outcome = finalOutcome ?? "unknown";
                if (bytesTransferred > 0) total_bytes = bytesTransferred;
                if (_firstByteMs >= 0 && endMs >= _firstByteMs)
                {
                    long txMs = Math.Max(1L, endMs - _firstByteMs);
                    transfer_ms = txMs;
                    if (total_bytes > 0) avg_speed_bps = (total_bytes * 1000L) / txMs;
                }
                RecordEventLocked("session_end", outcome);
            }
        }

        public void MaybeUploadInterim(bool enabled)
        {
            if (!enabled) return;
            lock (_lock)
            {
                if (_interimUploaded || _sw.ElapsedMilliseconds < 10000) return;
                _interimUploaded = true;
            }
            UploadAsync(true);
        }

        public void UploadAsync(bool enabled)
        {
            if (!enabled) return;
            Dictionary<string, object> p;
            lock (_lock)
            {
                var js = new JavaScriptSerializer();
                string rawCombined = _rawHead.ToString();
                if (_rawTail.Length > 0)
                {
                    rawCombined = rawCombined + "\n...[middle omitted]...\n" + _rawTail.ToString();
                }

                p = new Dictionary<string, object>();
                p["session_id"] = session_id;
                p["room_hash"] = room_hash;
                p["role"] = role;
                p["app_version"] = app_version;
                p["croc_version"] = croc_version;
                p["machine_name"] = machine_name;
                p["os_version"] = os_version;
                p["started_at_utc"] = started_at_utc;
                p["ended_at_utc"] = ended_at_utc;
                p["total_ms"] = total_ms;
                p["time_to_signal_ms"] = time_to_signal_ms;
                p["time_to_relay_probe_ms"] = time_to_relay_probe_ms;
                p["time_to_croc_spawn_ms"] = time_to_croc_spawn_ms;
                p["time_to_peer_connect_ms"] = time_to_peer_connect_ms;
                p["time_to_first_byte_ms"] = time_to_first_byte_ms;
                p["transfer_ms"] = transfer_ms;
                p["outcome"] = outcome;
                p["selected_relay"] = selected_relay;
                p["peer_relay"] = peer_relay;
                p["strategy_used"] = strategy_used;
                p["attempt_count"] = attempt_count;
                p["nudge_restarts"] = nudge_restarts;
                p["compress_enabled"] = compress_enabled;
                p["file_count"] = file_count;
                p["total_bytes"] = total_bytes;
                p["avg_speed_bps"] = avg_speed_bps;
                p["relay_rtts_json"] = relay_rtts_json;
                p["events_json"] = js.Serialize(_events);
                p["raw_log"] = rawCombined;
            }
            SessionTelemetry.PostPayloadAsync(p);
        }

        private void RecordEventLocked(string ev, string detail)
        {
            if (_events.Count >= 200) return;
            var d = new Dictionary<string, object>();
            d["t_ms"] = _sw.ElapsedMilliseconds;
            d["utc"] = DateTime.UtcNow.ToString("HH:mm:ss.fff");
            d["ev"] = ev ?? "";
            if (!string.IsNullOrEmpty(detail)) d["detail"] = detail.Length > 240 ? detail.Substring(0, 240) : detail;
            _events.Add(d);
        }
    }
    #endregion

    #region WPF Style Helpers
    public static class UIStyles
    {
        public static Style CreatePillButtonStyle(Color baseColor, Color hoverColor, Color pressedColor, Color textColor, double radius = 10)
        {
            var style = new Style(typeof(Button));
            var template = new ControlTemplate(typeof(Button));

            var fefBorder = new FrameworkElementFactory(typeof(Border), "border");
            fefBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            fefBorder.SetValue(Border.BackgroundProperty, new SolidColorBrush(baseColor));
            fefBorder.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb((byte)(baseColor.A * 1.5), baseColor.R, baseColor.G, baseColor.B)));
            fefBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));

            var fefContent = new FrameworkElementFactory(typeof(ContentPresenter));
            fefContent.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            fefContent.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            fefContent.SetValue(ContentPresenter.MarginProperty, new Thickness(4, 2, 4, 2));

            fefBorder.AppendChild(fefContent);
            template.VisualTree = fefBorder;

            var triggerHover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            triggerHover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(hoverColor), "border"));
            template.Triggers.Add(triggerHover);

            var triggerPressed = new Trigger { Property = Button.IsPressedProperty, Value = true };
            triggerPressed.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(pressedColor), "border"));
            template.Triggers.Add(triggerPressed);

            style.Setters.Add(new Setter(Button.TemplateProperty, template));
            style.Setters.Add(new Setter(Button.ForegroundProperty, new SolidColorBrush(textColor)));
            style.Setters.Add(new Setter(Button.CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(Button.FontWeightProperty, FontWeights.Bold));

            return style;
        }

        public static Style CreateGradientButtonStyle(Brush normalBrush, Brush hoverBrush, Brush pressedBrush, Color textColor, double radius = 8)
        {
            var style = new Style(typeof(Button));
            var template = new ControlTemplate(typeof(Button));

            var fefBorder = new FrameworkElementFactory(typeof(Border), "border");
            fefBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            fefBorder.SetValue(Border.BackgroundProperty, normalBrush);
            fefBorder.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)));
            fefBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));

            var fefContent = new FrameworkElementFactory(typeof(ContentPresenter));
            fefContent.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            fefContent.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            fefContent.SetValue(ContentPresenter.MarginProperty, new Thickness(4, 2, 4, 2));

            fefBorder.AppendChild(fefContent);
            template.VisualTree = fefBorder;

            var triggerHover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            triggerHover.Setters.Add(new Setter(Border.BackgroundProperty, hoverBrush, "border"));
            template.Triggers.Add(triggerHover);

            var triggerPressed = new Trigger { Property = Button.IsPressedProperty, Value = true };
            triggerPressed.Setters.Add(new Setter(Border.BackgroundProperty, pressedBrush, "border"));
            template.Triggers.Add(triggerPressed);

            style.Setters.Add(new Setter(Button.TemplateProperty, template));
            style.Setters.Add(new Setter(Button.ForegroundProperty, new SolidColorBrush(textColor)));
            style.Setters.Add(new Setter(Button.CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(Button.FontWeightProperty, FontWeights.Bold));

            return style;
        }

        private static bool _cbHandlerRegistered = false;
        private static void EnsureComboBoxClickHandler()
        {
            if (!_cbHandlerRegistered)
            {
                _cbHandlerRegistered = true;
                EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, e) =>
                {
                    var cb = s as ComboBox;
                    if (cb != null && !cb.IsEditable)
                    {
                        var dep = e.OriginalSource as DependencyObject;
                        bool isInsidePopup = false;
                        DependencyObject cur = dep;
                        while (cur != null)
                        {
                            if (cur is ComboBoxItem) { isInsidePopup = true; break; }
                            cur = VisualTreeHelper.GetParent(cur);
                        }

                        if (!isInsidePopup)
                        {
                            cb.IsDropDownOpen = !cb.IsDropDownOpen;
                            e.Handled = true;
                        }
                    }
                }));
            }
        }

        public static Style CreatePillComboBoxStyle(double radius = 14)
        {
            EnsureComboBoxClickHandler();
            var style = new Style(typeof(ComboBox));
            var template = new ControlTemplate(typeof(ComboBox));

            var grid = new FrameworkElementFactory(typeof(Grid));
            var border = new FrameworkElementFactory(typeof(Border), "templateBorder");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(235, 14, 18, 28)));
            border.SetValue(Border.BorderBrushProperty, UIStyles.CreateBorderGradient(Color.FromArgb(160, 168, 85, 247), Color.FromArgb(140, 0, 229, 255)));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1.3));
            border.SetValue(Border.PaddingProperty, new Thickness(10, 0, 8, 0));

            var innerGrid = new FrameworkElementFactory(typeof(Grid));
            innerGrid.SetValue(Grid.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            innerGrid.SetValue(Grid.VerticalAlignmentProperty, VerticalAlignment.Center);
            innerGrid.SetValue(Grid.IsHitTestVisibleProperty, false);

            var col0 = new FrameworkElementFactory(typeof(ColumnDefinition));
            col0.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var col1 = new FrameworkElementFactory(typeof(ColumnDefinition));
            col1.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            innerGrid.AppendChild(col0);
            innerGrid.AppendChild(col1);

            var content = new FrameworkElementFactory(typeof(ContentPresenter), "ContentSite");
            content.SetValue(Grid.ColumnProperty, 0);
            content.SetValue(ContentPresenter.IsHitTestVisibleProperty, false);
            content.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
            content.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemTemplateProperty));
            content.SetValue(ContentPresenter.ContentTemplateSelectorProperty, new TemplateBindingExtension(ComboBox.ItemTemplateSelectorProperty));
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            content.SetValue(TextBlock.ForegroundProperty, Brushes.White);
            content.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            innerGrid.AppendChild(content);

            var arrow = new FrameworkElementFactory(typeof(TextBlock));
            arrow.SetValue(Grid.ColumnProperty, 1);
            arrow.SetValue(TextBlock.TextProperty, "▼");
            arrow.SetValue(TextBlock.FontSizeProperty, 8.5);
            arrow.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0, 229, 255)));
            arrow.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(TextBlock.MarginProperty, new Thickness(6, 0, 0, 0));
            innerGrid.AppendChild(arrow);

            border.AppendChild(innerGrid);
            grid.AppendChild(border);

            var popup = new FrameworkElementFactory(typeof(Popup), "PART_Popup");
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
            popup.SetValue(Popup.IsOpenProperty, new TemplateBindingExtension(ComboBox.IsDropDownOpenProperty));
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(Popup.FocusableProperty, false);
            popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.Slide);

            var dropBorder = new FrameworkElementFactory(typeof(Border), "DropDownBorder");
            dropBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            dropBorder.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(245, 12, 16, 24)));
            dropBorder.SetValue(Border.BorderBrushProperty, UIStyles.CreateBorderGradient(Color.FromArgb(200, 168, 85, 247), Color.FromArgb(200, 0, 229, 255)));
            dropBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1.2));
            dropBorder.SetValue(Border.PaddingProperty, new Thickness(4));
            dropBorder.SetValue(Border.MarginProperty, new Thickness(0, 4, 0, 4));
            dropBorder.SetValue(Border.MinWidthProperty, 170.0);
            dropBorder.SetValue(Border.EffectProperty, new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.7, Color = Color.FromRgb(0, 229, 255) });

            var sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.SetValue(ScrollViewer.CanContentScrollProperty, true);
            sv.SetValue(ScrollViewer.StyleProperty, CreateModernScrollViewerStyle());

            var items = new FrameworkElementFactory(typeof(ItemsPresenter));
            items.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Contained);
            sv.AppendChild(items);
            dropBorder.AppendChild(sv);
            popup.AppendChild(dropBorder);
            grid.AppendChild(popup);

            template.VisualTree = grid;

            var triggerHover = new Trigger { Property = ComboBox.IsMouseOverProperty, Value = true };
            triggerHover.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0, 229, 255)), "templateBorder"));
            template.Triggers.Add(triggerHover);

            style.Setters.Add(new Setter(ComboBox.TemplateProperty, template));
            style.Setters.Add(new Setter(ComboBox.ForegroundProperty, Brushes.White));
            style.Setters.Add(new Setter(ComboBox.FontSizeProperty, 11.0));
            style.Setters.Add(new Setter(ComboBox.CursorProperty, Cursors.Hand));

            var itemStyle = new Style(typeof(ComboBoxItem));
            var itemTemplate = new ControlTemplate(typeof(ComboBoxItem));
            var itemBorder = new FrameworkElementFactory(typeof(Border), "itemBorder");
            itemBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            itemBorder.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            itemBorder.SetValue(Border.PaddingProperty, new Thickness(10, 6, 10, 6));

            var itemContent = new FrameworkElementFactory(typeof(ContentPresenter));
            itemContent.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            itemContent.SetValue(TextBlock.ForegroundProperty, Brushes.White);
            itemContent.SetValue(TextBlock.FontSizeProperty, 11.0);
            itemBorder.AppendChild(itemContent);
            itemTemplate.VisualTree = itemBorder;

            var itemHoverTrigger = new Trigger { Property = ComboBoxItem.IsMouseOverProperty, Value = true };
            itemHoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(90, 0, 180, 216)), "itemBorder"));
            itemTemplate.Triggers.Add(itemHoverTrigger);

            var itemSelectedTrigger = new Trigger { Property = ComboBoxItem.IsSelectedProperty, Value = true };
            itemSelectedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(140, 168, 85, 247)), "itemBorder"));
            itemTemplate.Triggers.Add(itemSelectedTrigger);

            itemStyle.Setters.Add(new Setter(ComboBoxItem.TemplateProperty, itemTemplate));
            itemStyle.Setters.Add(new Setter(ComboBoxItem.ForegroundProperty, Brushes.White));
            itemStyle.Setters.Add(new Setter(ComboBoxItem.CursorProperty, Cursors.Hand));

            style.Setters.Add(new Setter(ComboBox.ItemContainerStyleProperty, itemStyle));

            return style;
        }

        public static FrameworkElement CreateDownloadIcon(Brush strokeBrush, double size = 14)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 7,2 L 7,10 M 3.5,6.5 L 7,10 L 10.5,6.5 M 2,13 L 12,13"),
                Stroke = strokeBrush,
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateUploadIcon(Brush strokeBrush, double size = 14)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 7,12 L 7,4 M 3.5,7.5 L 7,4 L 10.5,7.5 M 2,13 L 12,13"),
                Stroke = strokeBrush,
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateCopyIcon(Brush strokeBrush, double size = 14)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 4,4 L 4,12 L 10,12 L 10,4 Z M 7,4 L 7,2 L 13,2 L 13,9 L 10,9"),
                Stroke = strokeBrush,
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateCloseIcon(Brush fillBrush, double size = 11)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M15.891 0h6.023l-6.085 10.563c-1.853-3.305-1.822-7.32 0.062-10.563zm6.055 23.999L8.078 0.001H2.055l6.919 12.015L2.055 24h6.023L12 17.236 15.892 24z"),
                Fill = fillBrush,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateMaxIcon(Brush fillBrush, double size = 12)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M4.01 0A4.01 4.01 0 0 0 0 4.01v15.98c0 2.21 1.8 4 4.01 4.01h15.98C22.2 24 24 22.2 24 19.99V4A4.01 4.01 0 0 0 19.99 0H4zm1.62 4.36h12.74c.7 0 1.26.57 1.26 1.27v12.74c0 .7-.56 1.27-1.26 1.27H5.63c-.7 0-1.26-.57-1.26-1.27V5.63a1.27 1.27 0 0 1 1.26-1.27zm3.83 4.35a.73.73 0 0 0-.73.73v5.09c0 .4.32.72.72.72h5.1a.73.73 0 0 0 .73-.72V9.44a.73.73 0 0 0-.73-.73h-5.1Z"),
                Fill = fillBrush,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateRestoreIcon(Brush fillBrush, double size = 12)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 4,8 H 8 V 4 H 20 V 16 H 16 V 20 H 4 Z M 6,10 V 18 H 14 V 10 Z M 10,6 V 8 H 16 V 14 H 18 V 6 Z"),
                Fill = fillBrush,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateMinIcon(Brush fillBrush, double size = 12)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M12 15.6315L20.9679 10.8838L20.0321 9.11619L12 13.3685L3.9679 9.11619L3.03212 10.8838L12 15.6315Z"),
                Fill = fillBrush,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateClearIcon(Brush fillBrush, double size = 14)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M4 8H20V21C20 21.5523 19.5523 22 19 22H5C4.44772 22 4 21.5523 4 21V8ZM6 10V20H18V10H6ZM9 12H11V18H9V12ZM13 12H15V18H13V12ZM7 5V3C7 2.44772 7.44772 2 8 2H16C16.5523 2 17 2.44772 17 3V5H22V7H2V5H7ZM9 4V5H15V4H9Z"),
                Fill = fillBrush,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateSettingsIcon(Brush fillBrush, double size = 14)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M2.21232 14.0601C1.91928 12.6755 1.93115 11.2743 2.21316 9.94038C3.32308 10.0711 4.29187 9.7035 4.60865 8.93871C4.92544 8.17392 4.50032 7.22896 3.62307 6.53655C4.3669 5.3939 5.34931 4.39471 6.53554 3.62289C7.228 4.50059 8.17324 4.92601 8.93822 4.60914C9.7032 4.29227 10.0708 3.32308 9.93979 2.21281C11.3243 1.91977 12.7255 1.93164 14.0595 2.21364C13.9288 3.32356 14.2964 4.29235 15.0612 4.60914C15.8259 4.92593 16.7709 4.5008 17.4633 3.62356C18.606 4.36739 19.6052 5.3498 20.377 6.53602C19.4993 7.22849 19.0739 8.17373 19.3907 8.93871C19.7076 9.70369 20.6768 10.0713 21.7871 9.94028C22.0801 11.3248 22.0682 12.726 21.7862 14.06C20.6763 13.9293 19.7075 14.2969 19.3907 15.0616C19.0739 15.8264 19.4991 16.7714 20.3763 17.4638C19.6325 18.6064 18.6501 19.6056 17.4638 20.3775C16.7714 19.4998 15.8261 19.0743 15.0612 19.3912C14.2962 19.7081 13.9286 20.6773 14.0596 21.7875C12.675 22.0806 11.2738 22.0687 9.93989 21.7867C10.0706 20.6768 9.70301 19.708 8.93822 19.3912C8.17343 19.0744 7.22848 19.4995 6.53606 20.3768C5.39341 19.633 4.39422 18.6506 3.62241 17.4643C4.5001 16.7719 4.92552 15.8266 4.60865 15.0616C4.29179 14.2967 3.32259 13.9291 2.21232 14.0601ZM3.99975 12.2104C5.09956 12.5148 6.00718 13.2117 6.45641 14.2963C6.90564 15.3808 6.75667 16.5154 6.19421 17.5083C6.29077 17.61 6.38998 17.7092 6.49173 17.8056C7.4846 17.2432 8.61912 17.0943 9.70359 17.5435C10.7881 17.9927 11.485 18.9002 11.7894 19.9999C11.9295 20.0037 12.0697 20.0038 12.2099 20.0001C12.5143 18.9003 13.2112 17.9927 14.2958 17.5435C15.3803 17.0942 16.5149 17.2432 17.5078 17.8057C17.6096 17.7091 17.7087 17.6099 17.8051 17.5081C17.2427 16.5153 17.0938 15.3807 17.543 14.2963C17.9922 13.2118 18.8997 12.5149 19.9994 12.2105C20.0032 12.0704 20.0033 11.9301 19.9996 11.7899C18.8998 11.4856 17.9922 10.7886 17.543 9.70407C17.0937 8.61953 17.2427 7.48494 17.8052 6.49204C17.7086 6.39031 17.6094 6.2912 17.5076 6.19479C16.5148 6.75717 15.3803 6.9061 14.2958 6.4569C13.2113 6.0077 12.5144 5.10016 12.21 4.00044C12.0699 3.99666 11.9297 3.99659 11.7894 4.00024C11.4851 5.10005 10.7881 6.00767 9.70359 6.4569C8.61904 6.90613 7.48446 6.75715 6.49155 6.1947C6.38982 6.29126 6.29071 6.39047 6.19431 6.49222C6.75668 7.48509 6.90561 8.61961 6.45641 9.70407C6.00721 10.7885 5.09967 11.4855 3.99995 11.7899C3.99617 11.93 3.9961 12.0702 3.99975 12.2104ZM11.9997 15.0002C10.3428 15.0002 8.99969 13.657 8.99969 12.0002C8.99969 10.3433 10.3428 9.00018 11.9997 9.00018C13.6565 9.00018 14.9997 10.3433 14.9997 12.0002C14.9997 13.657 13.6565 15.0002 11.9997 15.0002ZM11.9997 13.0002C12.552 13.0002 12.9997 12.5525 12.9997 12.0002C12.9997 11.4479 12.552 11.0002 11.9997 11.0002C11.4474 11.0002 10.9997 11.4479 10.9997 12.0002C10.9997 12.5525 11.4474 13.0002 11.9997 13.0002Z"),
                Fill = fillBrush,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateBroomIcon(Brush strokeBrush, double size = 14)
        {
            return CreateClearIcon(strokeBrush, size);
        }

        public static FrameworkElement CreateGitHubIcon(Brush fillBrush, double size = 13)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M8,0 C3.58,0 0,3.58 0,8 C0,11.54 2.29,14.53 5.47,15.59 C5.87,15.66 6.02,15.42 6.02,15.21 C6.02,15.02 6.01,14.39 6.01,13.72 C4,14.09 3.48,13.23 3.32,12.78 C3.23,12.55 2.84,11.84 2.5,11.65 C2.22,11.5 1.82,11.13 2.49,11.12 C3.12,11.11 3.57,11.7 3.72,11.94 C4.44,13.15 5.59,12.81 6.05,12.6 C6.12,12.08 6.33,11.73 6.56,11.53 C4.78,11.33 2.92,10.64 2.92,7.58 C2.92,6.71 3.23,5.99 3.74,5.43 C3.66,5.23 3.38,4.41 3.82,3.31 C3.82,3.31 4.49,3.1 6.02,4.13 C6.66,3.95 7.34,3.86 8.02,3.86 C8.7,3.86 9.38,3.95 10.02,4.13 C11.55,3.09 12.22,3.31 12.22,3.31 C12.66,4.41 12.38,5.23 12.3,5.43 C12.81,5.99 13.12,6.7 13.12,7.58 C13.12,10.65 11.25,11.33 9.47,11.53 C9.76,11.78 10.01,12.26 10.01,13.01 C10.01,14.08 10,14.94 10,15.21 C10,15.42 10.15,15.67 10.55,15.59 C13.71,14.53 16,11.53 16,8 C16,3.58 12.42,0 8,0 Z"),
                Fill = fillBrush,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateTvIcon(Brush strokeBrush, double size = 14)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 3,4 H 21 A 1.5,1.5 0 0 1 22.5,5.5 V 15.5 A 1.5,1.5 0 0 1 21,17 H 3 A 1.5,1.5 0 0 1 1.5,15.5 V 5.5 A 1.5,1.5 0 0 1 3,4 Z M 8,21 H 16 M 12,17 V 21"),
                Stroke = strokeBrush,
                StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateFullscreenIcon(Brush strokeBrush, double size = 14)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 3,8 V 3 H 8 M 16,3 H 21 V 8 M 21,16 V 21 H 16 M 8,21 H 3 V 16"),
                Stroke = strokeBrush,
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateExitFullscreenIcon(Brush strokeBrush, double size = 14)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 8,3 V 8 H 3 M 16,3 V 8 H 21 M 21,16 H 16 V 21 M 3,16 H 8 V 21"),
                Stroke = strokeBrush,
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreatePopoutIcon(Brush strokeBrush, double size = 14)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 11,4 H 4 A 1,1 0 0 0 3,5 V 19 A 1,1 0 0 0 4,20 H 18 A 1,1 0 0 0 19,19 V 12 M 14,3 H 21 V 10 M 10,13 L 20.5,3.5"),
                Stroke = strokeBrush,
                StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateScreenShareIcon(Brush strokeBrush, double size = 14)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 2,4 H 22 V 16 H 2 Z M 7,20 H 17 M 12,16 V 20 M 12,7 L 9,10 H 11 V 13 H 13 V 10 H 15 Z"),
                Stroke = strokeBrush,
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        private sealed class HoverGlowState
        {
            public DropShadowEffect Effect;
            public double NormalBlur;
            public double HoverBlur;
            public double NormalOpacity;
            public double HoverOpacity;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, HoverGlowState> _hoverGlowStates =
            new System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, HoverGlowState>();

        public static void AttachHoverGlow(FrameworkElement element, Color glowColor, double normalBlur = 10, double hoverBlur = 28, double normalOpacity = 0.5, double hoverOpacity = 1.0)
        {
            if (element == null) return;
            HoverGlowState state;
            if (_hoverGlowStates.TryGetValue(element, out state))
            {
                state.NormalBlur = normalBlur;
                state.HoverBlur = hoverBlur;
                state.NormalOpacity = normalOpacity;
                state.HoverOpacity = hoverOpacity;
                if (state.Effect != null)
                {
                    state.Effect.Color = glowColor;
                    state.Effect.BlurRadius = normalBlur;
                    state.Effect.Opacity = normalOpacity;
                    element.Effect = state.Effect;
                }
                return;
            }

            var effect = new DropShadowEffect
            {
                Color = glowColor,
                BlurRadius = normalBlur,
                ShadowDepth = 0,
                Opacity = normalOpacity
            };
            state = new HoverGlowState
            {
                Effect = effect,
                NormalBlur = normalBlur,
                HoverBlur = hoverBlur,
                NormalOpacity = normalOpacity,
                HoverOpacity = hoverOpacity
            };
            _hoverGlowStates.Add(element, state);
            element.Effect = effect;

            element.MouseEnter += (s, e) =>
            {
                var blurAnim = new DoubleAnimation(state.HoverBlur, TimeSpan.FromMilliseconds(160));
                var opacAnim = new DoubleAnimation(state.HoverOpacity, TimeSpan.FromMilliseconds(160));
                state.Effect.BeginAnimation(DropShadowEffect.BlurRadiusProperty, blurAnim);
                state.Effect.BeginAnimation(DropShadowEffect.OpacityProperty, opacAnim);
            };
            element.MouseLeave += (s, e) =>
            {
                var blurAnim = new DoubleAnimation(state.NormalBlur, TimeSpan.FromMilliseconds(200));
                var opacAnim = new DoubleAnimation(state.NormalOpacity, TimeSpan.FromMilliseconds(200));
                state.Effect.BeginAnimation(DropShadowEffect.BlurRadiusProperty, blurAnim);
                state.Effect.BeginAnimation(DropShadowEffect.OpacityProperty, opacAnim);
            };
        }

        public static LinearGradientBrush CreateBorderGradient(Color topColor, Color bottomColor)
        {
            return new LinearGradientBrush(topColor, bottomColor, new Point(0, 0), new Point(0, 1));
        }

        public static DrawingBrush CreateWavePatternBrush()
        {
            var drawingGroup = new DrawingGroup();
            
            // Atmospheric soft ambient glow gradient
            var glowBrush = new RadialGradientBrush(Color.FromArgb(45, 0, 180, 216), Color.FromArgb(0, 18, 21, 28))
            {
                Center = new Point(0.35, 0.85),
                GradientOrigin = new Point(0.35, 0.85),
                RadiusX = 0.65,
                RadiusY = 0.55
            };
            drawingGroup.Children.Add(new GeometryDrawing(glowBrush, null, new RectangleGeometry(new Rect(0, 0, 600, 260))));

            var glowBrush2 = new RadialGradientBrush(Color.FromArgb(40, 156, 106, 222), Color.FromArgb(0, 18, 21, 28))
            {
                Center = new Point(0.75, 0.8),
                GradientOrigin = new Point(0.75, 0.8),
                RadiusX = 0.6,
                RadiusY = 0.5
            };
            drawingGroup.Children.Add(new GeometryDrawing(glowBrush2, null, new RectangleGeometry(new Rect(0, 0, 600, 260))));

            // Vivid, clearly visible flowing wave pens (cyan & purple harmonics)
            var penCyanSolid = new Pen(new SolidColorBrush(Color.FromArgb(120, 0, 229, 255)), 1.5);
            penCyanSolid.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);

            var penCyanDot = new Pen(new SolidColorBrush(Color.FromArgb(140, 56, 189, 248)), 1.8);
            penCyanDot.DashStyle = new DashStyle(new double[] { 1, 3 }, 1);

            var penPurpleSolid = new Pen(new SolidColorBrush(Color.FromArgb(130, 192, 132, 252)), 1.6);
            penPurpleSolid.DashStyle = new DashStyle(new double[] { 5, 4 }, 2);

            var penPurpleDot = new Pen(new SolidColorBrush(Color.FromArgb(140, 156, 106, 222)), 1.8);
            penPurpleDot.DashStyle = new DashStyle(new double[] { 1, 4 }, 0);

            var penVioletFlow = new Pen(new SolidColorBrush(Color.FromArgb(100, 139, 92, 246)), 1.3);
            penVioletFlow.DashStyle = new DashStyle(new double[] { 6, 3, 2, 3 }, 1);

            var penTealFlow = new Pen(new SolidColorBrush(Color.FromArgb(110, 20, 184, 166)), 1.4);
            penTealFlow.DashStyle = new DashStyle(new double[] { 3, 4 }, 2);

            var penBlueAccent = new Pen(new SolidColorBrush(Color.FromArgb(90, 96, 165, 250)), 1.2);
            penBlueAccent.DashStyle = new DashStyle(new double[] { 2, 4 }, 3);

            // Curve 1 (Main rising cyan harmonic)
            var g1 = new StreamGeometry();
            using (var ctx = g1.Open())
            {
                ctx.BeginFigure(new Point(0, 190), false, false);
                ctx.BezierTo(new Point(120, 210), new Point(230, 145), new Point(360, 175), true, true);
                ctx.BezierTo(new Point(450, 195), new Point(520, 135), new Point(600, 115), true, true);
            }
            g1.Freeze();

            // Curve 2 (Purple harmonic crest)
            var g2 = new StreamGeometry();
            using (var ctx = g2.Open())
            {
                ctx.BeginFigure(new Point(0, 205), false, false);
                ctx.BezierTo(new Point(130, 225), new Point(250, 160), new Point(370, 185), true, true);
                ctx.BezierTo(new Point(460, 205), new Point(530, 150), new Point(600, 130), true, true);
            }
            g2.Freeze();

            // Curve 3 (Dotted cyan rhythmic wave)
            var g3 = new StreamGeometry();
            using (var ctx = g3.Open())
            {
                ctx.BeginFigure(new Point(0, 220), false, false);
                ctx.BezierTo(new Point(140, 240), new Point(260, 175), new Point(380, 200), true, true);
                ctx.BezierTo(new Point(470, 220), new Point(545, 165), new Point(600, 145), true, true);
            }
            g3.Freeze();

            // Curve 4 (Dotted purple rhythmic wave)
            var g4 = new StreamGeometry();
            using (var ctx = g4.Open())
            {
                ctx.BeginFigure(new Point(0, 175), false, false);
                ctx.BezierTo(new Point(110, 195), new Point(220, 130), new Point(340, 160), true, true);
                ctx.BezierTo(new Point(430, 180), new Point(505, 120), new Point(600, 100), true, true);
            }
            g4.Freeze();

            // Curve 5 (Violet crossing wave)
            var g5 = new StreamGeometry();
            using (var ctx = g5.Open())
            {
                ctx.BeginFigure(new Point(0, 235), false, false);
                ctx.BezierTo(new Point(150, 255), new Point(275, 190), new Point(400, 215), true, true);
                ctx.BezierTo(new Point(480, 230), new Point(555, 180), new Point(600, 160), true, true);
            }
            g5.Freeze();

            // Curve 6 (Teal counter-undulation)
            var g6 = new StreamGeometry();
            using (var ctx = g6.Open())
            {
                ctx.BeginFigure(new Point(0, 160), false, false);
                ctx.BezierTo(new Point(100, 175), new Point(210, 120), new Point(330, 150), true, true);
                ctx.BezierTo(new Point(420, 170), new Point(495, 110), new Point(600, 90), true, true);
            }
            g6.Freeze();

            // Curve 7 (Deep base harmonic)
            var g7 = new StreamGeometry();
            using (var ctx = g7.Open())
            {
                ctx.BeginFigure(new Point(0, 250), false, false);
                ctx.BezierTo(new Point(160, 270), new Point(290, 205), new Point(420, 230), true, true);
                ctx.BezierTo(new Point(495, 245), new Point(570, 195), new Point(600, 175), true, true);
            }
            g7.Freeze();

            drawingGroup.Children.Add(new GeometryDrawing(null, penCyanSolid, g1));
            drawingGroup.Children.Add(new GeometryDrawing(null, penPurpleSolid, g2));
            drawingGroup.Children.Add(new GeometryDrawing(null, penCyanDot, g3));
            drawingGroup.Children.Add(new GeometryDrawing(null, penPurpleDot, g4));
            drawingGroup.Children.Add(new GeometryDrawing(null, penVioletFlow, g5));
            drawingGroup.Children.Add(new GeometryDrawing(null, penTealFlow, g6));
            drawingGroup.Children.Add(new GeometryDrawing(null, penBlueAccent, g7));

            var brush = new DrawingBrush(drawingGroup)
            {
                Stretch = Stretch.UniformToFill,
                TileMode = TileMode.None,
                AlignmentX = AlignmentX.Center,
                AlignmentY = AlignmentY.Bottom
            };
            brush.Freeze();
            return brush;
        }

        public static Style CreateRoundedTextBoxStyle(double radius = 8)
        {
            var style = new Style(typeof(TextBox));
            var template = new ControlTemplate(typeof(TextBox));

            var fefBorder = new FrameworkElementFactory(typeof(Border), "border");
            fefBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            fefBorder.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(200, 32, 34, 42)));
            fefBorder.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)));
            fefBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            fefBorder.SetValue(Border.PaddingProperty, new Thickness(8, 4, 8, 4));

            var fefScrollViewer = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            fefScrollViewer.SetValue(ScrollViewer.VerticalAlignmentProperty, VerticalAlignment.Center);

            fefBorder.AppendChild(fefScrollViewer);
            template.VisualTree = fefBorder;

            var triggerFocus = new Trigger { Property = TextBox.IsFocusedProperty, Value = true };
            triggerFocus.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(220, 0, 180, 216)), "border"));
            template.Triggers.Add(triggerFocus);

            style.Setters.Add(new Setter(TextBox.TemplateProperty, template));
            style.Setters.Add(new Setter(TextBox.ForegroundProperty, Brushes.White));
            style.Setters.Add(new Setter(TextBox.FontSizeProperty, 13.0));
            style.Setters.Add(new Setter(TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center));

            return style;
        }

        public static Style CreateModernScrollViewerStyle()
        {
            try
            {
                string xaml = @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='{x:Type ScrollViewer}'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Template'>
        <Setter.Value>
            <ControlTemplate TargetType='{x:Type ScrollViewer}'>
                <Grid Background='Transparent'>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width='*'/>
                        <ColumnDefinition Width='Auto'/>
                    </Grid.ColumnDefinitions>
                    <Grid.RowDefinitions>
                        <RowDefinition Height='*'/>
                        <RowDefinition Height='Auto'/>
                    </Grid.RowDefinitions>
                    <ScrollContentPresenter Grid.Column='0' Grid.Row='0' Margin='0,0,2,0' CanContentScroll='{TemplateBinding CanContentScroll}'/>
                    <ScrollBar Grid.Column='1' Grid.Row='0' x:Name='PART_VerticalScrollBar'
                               Value='{TemplateBinding VerticalOffset}'
                               Maximum='{TemplateBinding ScrollableHeight}'
                               ViewportSize='{TemplateBinding ViewportHeight}'
                               Visibility='{TemplateBinding ComputedVerticalScrollBarVisibility}'
                               Width='6' Margin='2,0,0,0'>
                        <ScrollBar.Style>
                            <Style TargetType='{x:Type ScrollBar}'>
                                <Setter Property='OverridesDefaultStyle' Value='True'/>
                                <Setter Property='Template'>
                                    <Setter.Value>
                                        <ControlTemplate TargetType='{x:Type ScrollBar}'>
                                            <Track x:Name='PART_Track' IsDirectionReversed='True'>
                                                <Track.Thumb>
                                                    <Thumb>
                                                        <Thumb.Template>
                                                            <ControlTemplate TargetType='{x:Type Thumb}'>
                                                                <Border x:Name='thumbBorder' CornerRadius='3' Background='#55FFFFFF' Margin='0,2,0,2'/>
                                                                <ControlTemplate.Triggers>
                                                                    <Trigger Property='IsMouseOver' Value='True'>
                                                                        <Setter TargetName='thumbBorder' Property='Background' Value='#99FFFFFF'/>
                                                                    </Trigger>
                                                                    <Trigger Property='IsDragging' Value='True'>
                                                                        <Setter TargetName='thumbBorder' Property='Background' Value='#CC00B4D8'/>
                                                                    </Trigger>
                                                                </ControlTemplate.Triggers>
                                                            </ControlTemplate>
                                                        </Thumb.Template>
                                                    </Thumb>
                                                </Track.Thumb>
                                            </Track>
                                        </ControlTemplate>
                                    </Setter.Value>
                                </Setter>
                            </Style>
                        </ScrollBar.Style>
                    </ScrollBar>
                    <ScrollBar Grid.Column='0' Grid.Row='1' x:Name='PART_HorizontalScrollBar'
                               Orientation='Horizontal'
                               Value='{TemplateBinding HorizontalOffset}'
                               Maximum='{TemplateBinding ScrollableWidth}'
                               ViewportSize='{TemplateBinding ViewportWidth}'
                               Visibility='{TemplateBinding ComputedHorizontalScrollBarVisibility}'
                               Height='6' Margin='0,2,0,0'>
                        <ScrollBar.Style>
                            <Style TargetType='{x:Type ScrollBar}'>
                                <Setter Property='OverridesDefaultStyle' Value='True'/>
                                <Setter Property='Template'>
                                    <Setter.Value>
                                        <ControlTemplate TargetType='{x:Type ScrollBar}'>
                                            <Track x:Name='PART_Track'>
                                                <Track.Thumb>
                                                    <Thumb>
                                                        <Thumb.Template>
                                                            <ControlTemplate TargetType='{x:Type Thumb}'>
                                                                <Border x:Name='thumbBorderH' CornerRadius='3' Background='#55FFFFFF' Margin='2,0,2,0'/>
                                                                <ControlTemplate.Triggers>
                                                                    <Trigger Property='IsMouseOver' Value='True'>
                                                                        <Setter TargetName='thumbBorderH' Property='Background' Value='#99FFFFFF'/>
                                                                    </Trigger>
                                                                    <Trigger Property='IsDragging' Value='True'>
                                                                        <Setter TargetName='thumbBorderH' Property='Background' Value='#CC00B4D8'/>
                                                                    </Trigger>
                                                                </ControlTemplate.Triggers>
                                                            </ControlTemplate>
                                                        </Thumb.Template>
                                                    </Thumb>
                                                </Track.Thumb>
                                            </Track>
                                        </ControlTemplate>
                                    </Setter.Value>
                                </Setter>
                            </Style>
                        </ScrollBar.Style>
                    </ScrollBar>
                </Grid>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>";
                return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
            }
            catch
            {
                return new Style(typeof(ScrollViewer));
            }
        }
    }
    #endregion

    #region Stream & Screen Share Engine
    public class WindowCaptureItem
    {
        public IntPtr Hwnd { get; set; }
        public string Title { get; set; }
        public string ProcessName { get; set; }
        public bool IsScreen { get; set; }
        public int ScreenIndex { get; set; }
        public System.Drawing.Rectangle Bounds { get; set; }
        public ImageSource AppIcon { get; set; }
        public ImageSource ThumbnailPreview { get; set; }

        public WindowCaptureItem()
        {
            Hwnd = IntPtr.Zero;
            Title = "";
            ProcessName = "";
            IsScreen = false;
            ScreenIndex = -1;
            Bounds = System.Drawing.Rectangle.Empty;
        }

        public override string ToString()
        {
            return Title;
        }
    }

    public static class WindowCaptureHelper
    {
        private static System.Drawing.Imaging.ImageCodecInfo _jpegEncoder = null;

        public static System.Drawing.Imaging.ImageCodecInfo GetJpegEncoder()
        {
            if (_jpegEncoder != null) return _jpegEncoder;
            foreach (var codec in System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders())
            {
                if (codec.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid)
                {
                    _jpegEncoder = codec;
                    return codec;
                }
            }
            return null;
        }

        public static List<WindowCaptureItem> GetCaptureSources()
        {
            var list = new List<WindowCaptureItem>();
            try
            {
                // 1. Screens
                var screens = System.Windows.Forms.Screen.AllScreens;
                for (int i = 0; i < screens.Length; i++)
                {
                    var scr = screens[i];
                    var item = new WindowCaptureItem
                    {
                        Hwnd = IntPtr.Zero,
                        IsScreen = true,
                        ScreenIndex = i,
                        Title = string.Format("Screen {0}", i + 1),
                        ProcessName = "Display Monitor",
                        Bounds = scr.Bounds
                    };

                    try
                    {
                        using (var bmp = new System.Drawing.Bitmap(scr.Bounds.Width, scr.Bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                        {
                            using (var g = System.Drawing.Graphics.FromImage(bmp))
                            {
                                IntPtr destDc = IntPtr.Zero;
                                IntPtr srcDc = IntPtr.Zero;
                                try
                                {
                                    destDc = g.GetHdc();
                                    srcDc = NativeMethods.GetDC(IntPtr.Zero);
                                    NativeMethods.BitBlt(destDc, 0, 0, scr.Bounds.Width, scr.Bounds.Height, srcDc, scr.Bounds.X, scr.Bounds.Y, 0x40CC0020);
                                }
                                finally
                                {
                                    if (destDc != IntPtr.Zero) { try { g.ReleaseHdc(destDc); } catch { } }
                                    if (srcDc != IntPtr.Zero) { try { NativeMethods.ReleaseDC(IntPtr.Zero, srcDc); } catch { } }
                                }
                            }

                            int thumbW = 200;
                            int thumbH = Math.Max(10, (int)(thumbW * ((double)scr.Bounds.Height / Math.Max(1, scr.Bounds.Width))));
                            if (thumbH > 140) thumbH = 140;
                            using (var thumb = new System.Drawing.Bitmap(thumbW, thumbH, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                            {
                                using (var g = System.Drawing.Graphics.FromImage(thumb))
                                {
                                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                                    g.DrawImage(bmp, 0, 0, thumbW, thumbH);
                                }
                                item.ThumbnailPreview = IconHelper.BitmapToBitmapSource(thumb);
                            }
                        }
                    }
                    catch { }

                    list.Add(item);
                }

                // 2. Open Windows
                uint myPid = (uint)Process.GetCurrentProcess().Id;
                var windows = new List<IntPtr>();

                NativeMethods.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    try
                    {
                        if (!NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd)) return true;

                        StringBuilder sb = new StringBuilder(256);
                        NativeMethods.GetWindowText(hWnd, sb, 256);
                        string title = sb.ToString().Trim();
                        if (string.IsNullOrEmpty(title)) return true;

                        if (title == "Program Manager" || title == "Windows Input Experience" || title == "Settings" || title == "iMShare") return true;

                        uint pid;
                        NativeMethods.GetWindowThreadProcessId(hWnd, out pid);
                        if (pid == myPid) return true;

                        NativeMethods.RECT rect;
                        NativeMethods.GetWindowRect(hWnd, out rect);
                        if (rect.Width < 80 || rect.Height < 80) return true;

                        windows.Add(hWnd);
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);

                foreach (var hWnd in windows)
                {
                    try
                    {
                        StringBuilder sb = new StringBuilder(256);
                        NativeMethods.GetWindowText(hWnd, sb, 256);
                        string title = sb.ToString().Trim();

                        uint pid;
                        NativeMethods.GetWindowThreadProcessId(hWnd, out pid);
                        string procName = "Application";
                        try
                        {
                            using (var p = Process.GetProcessById((int)pid))
                            {
                                procName = p.ProcessName;
                            }
                        }
                        catch { }

                        NativeMethods.RECT rect;
                        NativeMethods.GetClientRect(hWnd, out rect);
                        NativeMethods.POINT pt = new NativeMethods.POINT { X = rect.Left, Y = rect.Top };
                        NativeMethods.ClientToScreen(hWnd, ref pt);

                        int w = rect.Width > 0 ? rect.Width : 640;
                        int h = rect.Height > 0 ? rect.Height : 480;

                        var item = new WindowCaptureItem
                        {
                            Hwnd = hWnd,
                            IsScreen = false,
                            Title = title,
                            ProcessName = procName,
                            Bounds = new System.Drawing.Rectangle(pt.X, pt.Y, w, h),
                            AppIcon = IconHelper.GetWindowIcon(hWnd)
                        };

                        try
                        {
                            using (var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                            {
                                using (var g = System.Drawing.Graphics.FromImage(bmp))
                                {
                                    IntPtr destDc = IntPtr.Zero;
                                    IntPtr srcDc = IntPtr.Zero;
                                    try
                                    {
                                        destDc = g.GetHdc();
                                        bool printed = false;
                                        try { printed = NativeMethods.PrintWindow(hWnd, destDc, 2); } catch { }
                                        if (!printed)
                                        {
                                            srcDc = NativeMethods.GetDC(IntPtr.Zero);
                                            NativeMethods.BitBlt(destDc, 0, 0, w, h, srcDc, pt.X, pt.Y, 0x40CC0020);
                                        }
                                    }
                                    finally
                                    {
                                        if (destDc != IntPtr.Zero) { try { g.ReleaseHdc(destDc); } catch { } }
                                        if (srcDc != IntPtr.Zero) { try { NativeMethods.ReleaseDC(IntPtr.Zero, srcDc); } catch { } }
                                    }
                                }

                                int thumbW = 200;
                                int thumbH = Math.Max(10, (int)(thumbW * ((double)h / Math.Max(1, w))));
                                if (thumbH > 140) thumbH = 140;
                                using (var thumb = new System.Drawing.Bitmap(thumbW, thumbH, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                                {
                                    using (var g = System.Drawing.Graphics.FromImage(thumb))
                                    {
                                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                                        g.DrawImage(bmp, 0, 0, thumbW, thumbH);
                                    }
                                    item.ThumbnailPreview = IconHelper.BitmapToBitmapSource(thumb);
                                }
                            }
                        }
                        catch { }

                        list.Add(item);
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("GetCaptureSources", ex);
            }
            return list;
        }

        private static System.Drawing.Bitmap _cachedCaptureBmp = null;
        private static System.Drawing.Graphics _cachedCaptureG = null;
        private static int _cachedCapW = 0;
        private static int _cachedCapH = 0;

        private static System.Drawing.Bitmap _cachedScaledBmp = null;
        private static System.Drawing.Graphics _cachedScaledG = null;
        private static int _cachedScaledW = 0;
        private static int _cachedScaledH = 0;
        private static System.Drawing.Bitmap _cachedRelayBmp = null;
        private static System.Drawing.Graphics _cachedRelayG = null;
        private static int _cachedRelayW = 0;
        private static int _cachedRelayH = 0;
        private static readonly object _captureLock = new object();
        private static MemoryStream _captureMs = new MemoryStream(256 * 1024);
        private static MemoryStream _relayMs = new MemoryStream(128 * 1024);
        private static long _lastFrameHash = 0;

        public static void ReleaseBuffers()
        {
            lock (_captureLock)
            {
                if (_cachedCaptureG != null) { try { _cachedCaptureG.Dispose(); } catch { } _cachedCaptureG = null; }
                if (_cachedCaptureBmp != null) { try { _cachedCaptureBmp.Dispose(); } catch { } _cachedCaptureBmp = null; }
                if (_cachedScaledG != null) { try { _cachedScaledG.Dispose(); } catch { } _cachedScaledG = null; }
                if (_cachedScaledBmp != null) { try { _cachedScaledBmp.Dispose(); } catch { } _cachedScaledBmp = null; }
                if (_cachedRelayG != null) { try { _cachedRelayG.Dispose(); } catch { } _cachedRelayG = null; }
                if (_cachedRelayBmp != null) { try { _cachedRelayBmp.Dispose(); } catch { } _cachedRelayBmp = null; }
                _cachedCapW = 0; _cachedCapH = 0;
                _cachedScaledW = 0; _cachedScaledH = 0;
                _cachedRelayW = 0; _cachedRelayH = 0;
                _lastFrameHash = 0;
            }
        }

        private static long ComputeQuickFrameHash(System.Drawing.Bitmap bmp)
        {
            if (bmp == null) return 0;
            System.Drawing.Imaging.BitmapData bd = null;
            try
            {
                bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                long hash = 1469598103934665603L;
                int stepY = Math.Max(1, bmp.Height / 8);
                int stepX = Math.Max(1, bmp.Width / 8);
                for (int py = stepY / 2; py < bmp.Height; py += stepY)
                {
                    IntPtr rowPtr = IntPtr.Add(bd.Scan0, py * bd.Stride);
                    for (int px = stepX / 2; px < bmp.Width; px += stepX)
                    {
                        int pixel = Marshal.ReadInt32(rowPtr, px * 4);
                        hash ^= (uint)pixel;
                        hash *= 1099511628211L;
                    }
                }
                return hash == 0 ? 1 : hash;
            }
            catch
            {
                return 0;
            }
            finally
            {
                if (bd != null)
                {
                    try { bmp.UnlockBits(bd); } catch { }
                }
            }
        }

        public static byte[] EncodeAdaptiveRelayFrame(System.Drawing.Imaging.ImageCodecInfo encoder, int maxDim, long quality)
        {
            if (encoder == null) return null;
            lock (_captureLock)
            {
                if (_cachedCaptureBmp == null) return null;
                try
                {
                    int w = _cachedCaptureBmp.Width;
                    int h = _cachedCaptureBmp.Height;
                    int maxSide = Math.Max(w, h);
                    int targetW = w;
                    int targetH = h;
                    if (maxDim > 0 && maxSide > maxDim)
                    {
                        double ratio = (double)maxDim / maxSide;
                        targetW = Math.Max(16, (int)(w * ratio)) & ~1;
                        targetH = Math.Max(16, (int)(h * ratio)) & ~1;
                    }

                    System.Drawing.Bitmap srcBmp = _cachedCaptureBmp;
                    if (targetW != w || targetH != h)
                    {
                        if (_cachedRelayBmp == null || _cachedRelayW != targetW || _cachedRelayH != targetH)
                        {
                            if (_cachedRelayG != null) { try { _cachedRelayG.Dispose(); } catch { } _cachedRelayG = null; }
                            if (_cachedRelayBmp != null) { try { _cachedRelayBmp.Dispose(); } catch { } _cachedRelayBmp = null; }
                            _cachedRelayW = targetW;
                            _cachedRelayH = targetH;
                            _cachedRelayBmp = new System.Drawing.Bitmap(targetW, targetH, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                            _cachedRelayG = System.Drawing.Graphics.FromImage(_cachedRelayBmp);
                            _cachedRelayG.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                            _cachedRelayG.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighSpeed;
                            _cachedRelayG.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                            _cachedRelayG.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighSpeed;
                        }
                        _cachedRelayG.DrawImage(_cachedCaptureBmp, 0, 0, targetW, targetH);
                        srcBmp = _cachedRelayBmp;
                    }

                    if (_relayMs == null) _relayMs = new MemoryStream(128 * 1024);
                    using (var ep = new System.Drawing.Imaging.EncoderParameters(1))
                    {
                        ep.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                        try
                        {
                            _relayMs.SetLength(0);
                            srcBmp.Save(_relayMs, encoder, ep);
                            if (_relayMs.Length > 180 * 1024 && quality > 42L)
                            {
                                ep.Param[0].Dispose();
                                ep.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 40L);
                                _relayMs.SetLength(0);
                                srcBmp.Save(_relayMs, encoder, ep);
                            }
                            return _relayMs.ToArray();
                        }
                        finally
                        {
                            try { if (ep.Param[0] != null) ep.Param[0].Dispose(); } catch { }
                        }
                    }
                }
                catch
                {
                    return null;
                }
            }
        }

        public static byte[] CaptureTarget(WindowCaptureItem target, System.Drawing.Imaging.ImageCodecInfo encoder, System.Drawing.Imaging.EncoderParameters encParams, bool drawCursor, int maxDimension, bool forceEncode, out int outWidth, out int outHeight, out bool frameChanged)
        {
            outWidth = 0;
            outHeight = 0;
            frameChanged = true;
            if (target == null) return null;

            int x = 0, y = 0, w = 0, h = 0;
            if (target.IsScreen)
            {
                var scr = (target.ScreenIndex >= 0 && target.ScreenIndex < System.Windows.Forms.Screen.AllScreens.Length)
                    ? System.Windows.Forms.Screen.AllScreens[target.ScreenIndex]
                    : System.Windows.Forms.Screen.PrimaryScreen;
                x = scr.Bounds.X;
                y = scr.Bounds.Y;
                w = scr.Bounds.Width;
                h = scr.Bounds.Height;
            }
            else
            {
                if (!NativeMethods.IsWindow(target.Hwnd)) return null;

                NativeMethods.RECT rect;
                NativeMethods.GetClientRect(target.Hwnd, out rect);
                NativeMethods.POINT pt = new NativeMethods.POINT { X = rect.Left, Y = rect.Top };
                NativeMethods.ClientToScreen(target.Hwnd, ref pt);
                x = pt.X;
                y = pt.Y;
                w = rect.Right - rect.Left;
                h = rect.Bottom - rect.Top;
            }

            if (w <= 0 || h <= 0) return null;

            lock (_captureLock)
            {
                try
                {
                    if (_cachedCaptureBmp == null || _cachedCapW != w || _cachedCapH != h)
                    {
                        if (_cachedCaptureG != null) { try { _cachedCaptureG.Dispose(); } catch { } _cachedCaptureG = null; }
                        if (_cachedCaptureBmp != null) { try { _cachedCaptureBmp.Dispose(); } catch { } _cachedCaptureBmp = null; }

                        _cachedCapW = w;
                        _cachedCapH = h;
                        _cachedCaptureBmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                        _cachedCaptureG = System.Drawing.Graphics.FromImage(_cachedCaptureBmp);
                        _lastFrameHash = 0;
                    }

                    IntPtr destDc = IntPtr.Zero;
                    IntPtr srcDc = IntPtr.Zero;

                    try
                    {
                        destDc = _cachedCaptureG.GetHdc();

                        bool printed = false;
                        if (!target.IsScreen && target.Hwnd != IntPtr.Zero && NativeMethods.IsWindow(target.Hwnd))
                        {
                            try
                            {
                                printed = NativeMethods.PrintWindow(target.Hwnd, destDc, 2);
                            }
                            catch { }
                        }

                        if (!printed)
                        {
                            srcDc = NativeMethods.GetDC(IntPtr.Zero);
                            NativeMethods.BitBlt(destDc, 0, 0, w, h, srcDc, x, y, 0x40CC0020);
                        }

                        if (drawCursor)
                        {
                            try
                            {
                                NativeMethods.CURSORINFO curInfo;
                                curInfo.cbSize = Marshal.SizeOf(typeof(NativeMethods.CURSORINFO));
                                if (NativeMethods.GetCursorInfo(out curInfo) && curInfo.flags == NativeMethods.CURSOR_SHOWING && curInfo.hCursor != IntPtr.Zero)
                                {
                                    int curX = curInfo.ptScreenPos.X - x;
                                    int curY = curInfo.ptScreenPos.Y - y;
                                    if (curX >= -32 && curX <= w && curY >= -32 && curY <= h)
                                    {
                                        NativeMethods.DrawIconEx(destDc, curX, curY, curInfo.hCursor, 0, 0, 0, IntPtr.Zero, NativeMethods.DI_NORMAL);
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                    finally
                    {
                        if (destDc != IntPtr.Zero)
                        {
                            try { _cachedCaptureG.ReleaseHdc(destDc); } catch { }
                        }
                        if (srcDc != IntPtr.Zero)
                        {
                            try { NativeMethods.ReleaseDC(IntPtr.Zero, srcDc); } catch { }
                        }
                    }

                    long frameHash = ComputeQuickFrameHash(_cachedCaptureBmp);
                    if (!forceEncode && frameHash != 0 && frameHash == _lastFrameHash)
                    {
                        frameChanged = false;
                        return null;
                    }
                    _lastFrameHash = frameHash;
                    frameChanged = true;

                    // Scaled resolution handling (supports landscape and portrait)
                    int maxSide = Math.Max(w, h);
                    if (maxDimension > 0 && maxSide > maxDimension)
                    {
                        double ratio = (double)maxDimension / maxSide;
                        int targetW = Math.Max(16, (int)(w * ratio)) & ~1;
                        int targetH = Math.Max(16, (int)(h * ratio)) & ~1;

                        if (_cachedScaledBmp == null || _cachedScaledW != targetW || _cachedScaledH != targetH)
                        {
                            if (_cachedScaledG != null) { try { _cachedScaledG.Dispose(); } catch { } _cachedScaledG = null; }
                            if (_cachedScaledBmp != null) { try { _cachedScaledBmp.Dispose(); } catch { } _cachedScaledBmp = null; }

                            _cachedScaledW = targetW;
                            _cachedScaledH = targetH;
                            _cachedScaledBmp = new System.Drawing.Bitmap(targetW, targetH, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                            _cachedScaledG = System.Drawing.Graphics.FromImage(_cachedScaledBmp);
                            _cachedScaledG.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                            _cachedScaledG.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighSpeed;
                            _cachedScaledG.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                            _cachedScaledG.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighSpeed;
                        }

                        _cachedScaledG.DrawImage(_cachedCaptureBmp, 0, 0, targetW, targetH);
                        outWidth = targetW;
                        outHeight = targetH;

                        if (_captureMs == null) _captureMs = new MemoryStream(256 * 1024);
                        _captureMs.SetLength(0);
                        _cachedScaledBmp.Save(_captureMs, encoder, encParams);
                        return _captureMs.ToArray();
                    }
                    else
                    {
                        outWidth = w;
                        outHeight = h;

                        if (_captureMs == null) _captureMs = new MemoryStream(256 * 1024);
                        _captureMs.SetLength(0);
                        _cachedCaptureBmp.Save(_captureMs, encoder, encParams);
                        return _captureMs.ToArray();
                    }
                }
                catch
                {
                    return null;
                }
            }
        }
    }

    public class ViewerSession
    {
        public TcpClient Client { get; private set; }
        private readonly object _writeLock = new object();
        private readonly AutoResetEvent _frameSignal = new AutoResetEvent(false);
        private volatile byte[] _pendingFrame = null;
        private byte[] _sendBuf = new byte[64 * 1024];
        private Thread _senderThread;
        private volatile bool _isRunning = true;
        private int _closed = 0;

        public bool IsConnected { get { return _isRunning && Client != null && Client.Connected; } }

        public ViewerSession(TcpClient client)
        {
            Client = client;
            if (Client != null)
            {
                try
                {
                    Client.NoDelay = true;
                    Client.SendTimeout = 4000;
                    Client.ReceiveTimeout = 0;
                    Client.SendBufferSize = 512 * 1024;
                    Client.ReceiveBufferSize = 512 * 1024;
                    Client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                }
                catch { }
            }
            _senderThread = new Thread(SenderLoop) { IsBackground = true };
            _senderThread.Start();
        }

        public void EnqueueVideoFrame(byte[] frame)
        {
            if (!_isRunning || Client == null || !Client.Connected) return;
            _pendingFrame = frame;
            try { _frameSignal.Set(); } catch { }
        }

        private void SenderLoop()
        {
            while (_isRunning && Client != null && Client.Connected)
            {
                try
                {
                    bool signaled = _frameSignal.WaitOne(5000);
                    if (!_isRunning) break;

                    byte[] frame = Interlocked.Exchange(ref _pendingFrame, null);
                    if (frame != null && frame.Length > 0)
                    {
                        if (!SendPacketDirect(0x01, frame))
                        {
                            break;
                        }
                    }
                    else if (!signaled)
                    {
                        if (!SendPacketDirect(0x00, null))
                        {
                            break;
                        }
                    }
                }
                catch
                {
                    break;
                }
            }
            Close();
        }

        public bool SendPacketDirect(byte type, byte[] payload)
        {
            if (!_isRunning || Client == null || !Client.Connected) return false;
            try
            {
                lock (_writeLock)
                {
                    int len = payload != null ? payload.Length : 0;
                    int total = 5 + len;
                    if (_sendBuf.Length < total)
                    {
                        _sendBuf = new byte[Math.Max(total, _sendBuf.Length * 2)];
                    }
                    _sendBuf[0] = type;
                    Array.Copy(BitConverter.GetBytes(len), 0, _sendBuf, 1, 4);
                    if (len > 0)
                    {
                        Array.Copy(payload, 0, _sendBuf, 5, len);
                    }

                    var stream = Client.GetStream();
                    stream.Write(_sendBuf, 0, total);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            _isRunning = false;
            try { _frameSignal.Set(); } catch { }
            try { if (Client != null) Client.Close(); } catch { }
            try { _frameSignal.Dispose(); } catch { }
        }
    }

    public class FastMqttClient : IDisposable
    {
        private struct MqttEndpoint
        {
            public bool IsWebSocket;
            public string Host;
            public int Port;
            public string WsUrl;
        }

        private static readonly MqttEndpoint[] Endpoints = new MqttEndpoint[]
        {
            new MqttEndpoint { IsWebSocket = false, Host = "broker.hivemq.com", Port = 1883 },
            new MqttEndpoint { IsWebSocket = false, Host = "broker.emqx.io", Port = 1883 },
            new MqttEndpoint { IsWebSocket = true, WsUrl = "wss://broker.hivemq.com:8884/mqtt" },
            new MqttEndpoint { IsWebSocket = true, WsUrl = "wss://broker.emqx.io:8084/mqtt" }
        };

        private sealed class WsByteReader
        {
            private readonly ClientWebSocket _ws;
            private readonly byte[] _recvChunk = new byte[16384];
            private byte[] _buf = new byte[32768];
            private int _pos = 0;
            private int _len = 0;

            public WsByteReader(ClientWebSocket ws)
            {
                _ws = ws;
            }

            private void Fill()
            {
                _pos = 0;
                _len = 0;
                while (_len == 0)
                {
                    var res = _ws.ReceiveAsync(new ArraySegment<byte>(_recvChunk), CancellationToken.None).GetAwaiter().GetResult();
                    if (res.MessageType == WebSocketMessageType.Close) throw new IOException("WS closed");
                    if (res.Count > 0)
                    {
                        if (_buf.Length < res.Count) _buf = new byte[res.Count];
                        Array.Copy(_recvChunk, 0, _buf, 0, res.Count);
                        _len = res.Count;
                    }
                }
            }

            public int ReadByte()
            {
                if (_pos >= _len) Fill();
                return _buf[_pos++];
            }

            public void ReadExact(byte[] dst, int offset, int count)
            {
                int read = 0;
                while (read < count)
                {
                    if (_pos >= _len) Fill();
                    int avail = _len - _pos;
                    int take = Math.Min(avail, count - read);
                    Array.Copy(_buf, _pos, dst, offset + read, take);
                    _pos += take;
                    read += take;
                }
            }
        }

        private TcpClient _tcp;
        private Stream _stream;
        private ClientWebSocket _ws;
        private WsByteReader _wsReader;
        private readonly object _writeLock = new object();
        private volatile bool _disposed = false;
        private System.Threading.Timer _pingTimer;
        private readonly List<string> _subscriptions = new List<string>();
        private readonly object _subLock = new object();
        private int _reconnectingFlag = 0;
        private int _reconnectBackoffMs = 1500;
        private string _clientId;
        private int _endpointCursor = 0;

        public event Action<string, string> OnMessage;
        public event Action<string, byte[]> OnBinaryMessage;

        public bool IsConnected
        {
            get
            {
                if (_disposed) return false;
                if (_ws != null) return _ws.State == WebSocketState.Open;
                return _tcp != null && _tcp.Connected;
            }
        }

        private void CloseTransport()
        {
            lock (_writeLock)
            {
                try { if (_stream != null) _stream.Close(); } catch { }
                try { if (_tcp != null) _tcp.Close(); } catch { }
                try { if (_ws != null) { if (_ws.State == WebSocketState.Open) _ws.Abort(); _ws.Dispose(); } } catch { }
                _stream = null;
                _tcp = null;
                _ws = null;
                _wsReader = null;
            }
        }

        private void SendRaw(byte[] data)
        {
            lock (_writeLock)
            {
                if (_ws != null && _ws.State == WebSocketState.Open)
                {
                    _ws.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Binary, true, CancellationToken.None).GetAwaiter().GetResult();
                }
                else if (_stream != null && _tcp != null && _tcp.Connected)
                {
                    _stream.Write(data, 0, data.Length);
                }
                else
                {
                    throw new IOException("MQTT not connected");
                }
            }
        }

        public bool Connect()
        {
            if (_disposed) return false;
            CloseTransport();

            if (string.IsNullOrEmpty(_clientId))
            {
                _clientId = "im_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            }

            int startIdx = _endpointCursor % Endpoints.Length;
            for (int attempt = 0; attempt < Endpoints.Length; attempt++)
            {
                if (_disposed) return false;
                int idx = (startIdx + attempt) % Endpoints.Length;
                MqttEndpoint ep = Endpoints[idx];

                try
                {
                    if (!ep.IsWebSocket)
                    {
                        var tcp = new TcpClient();
                        var ar = tcp.BeginConnect(ep.Host, ep.Port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(2800) || !tcp.Connected)
                        {
                            try { tcp.Close(); } catch { }
                            continue;
                        }
                        tcp.EndConnect(ar);
                        tcp.NoDelay = true;
                        tcp.SendTimeout = 5000;
                        tcp.ReceiveTimeout = 0;
                        tcp.SendBufferSize = 256 * 1024;
                        tcp.ReceiveBufferSize = 256 * 1024;
                        lock (_writeLock)
                        {
                            _tcp = tcp;
                            _stream = tcp.GetStream();
                        }

                        byte[] conn = MakeConnect(_clientId);
                        SendRaw(conn);
                        byte[] ack = new byte[4];
                        ReadExact(_stream, ack, 0, 4);
                    }
                    else
                    {
                        var ws = new ClientWebSocket();
                        ws.Options.AddSubProtocol("mqtt");
                        using (var cts = new CancellationTokenSource(4500))
                        {
                            ws.ConnectAsync(new Uri(ep.WsUrl), cts.Token).GetAwaiter().GetResult();
                        }
                        var reader = new WsByteReader(ws);
                        lock (_writeLock)
                        {
                            _ws = ws;
                            _wsReader = reader;
                        }
                        byte[] conn = MakeConnect(_clientId);
                        SendRaw(conn);
                        byte[] ack = new byte[4];
                        reader.ReadExact(ack, 0, 4);
                    }

                    _endpointCursor = idx;
                    _reconnectBackoffMs = 1500;

                    if (_pingTimer == null)
                    {
                        _pingTimer = new System.Threading.Timer(delegate { SendPing(); }, null, 15000, 15000);
                    }

                    List<string> subsCopy;
                    lock (_subLock) { subsCopy = new List<string>(_subscriptions); }
                    foreach (var topic in subsCopy)
                    {
                        try { SendRaw(MakeSubscribe(topic, 1)); } catch { }
                    }

                    var t = new Thread(ReadLoop) { IsBackground = true };
                    t.Start();
                    return true;
                }
                catch
                {
                    CloseTransport();
                }
            }

            _endpointCursor = (_endpointCursor + 1) % Endpoints.Length;
            TriggerReconnect();
            return false;
        }

        private void SendPing()
        {
            if (_disposed || !IsConnected) return;
            try
            {
                SendRaw(new byte[] { 0xC0, 0x00 });
            }
            catch
            {
                TriggerReconnect();
            }
        }

        private void TriggerReconnect()
        {
            if (_disposed) return;
            if (Interlocked.CompareExchange(ref _reconnectingFlag, 1, 0) != 0) return;

            int waitMs = _reconnectBackoffMs;
            _reconnectBackoffMs = Math.Min(15000, _reconnectBackoffMs * 2);

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Thread.Sleep(waitMs);
                    if (!_disposed && !IsConnected)
                    {
                        Connect();
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _reconnectingFlag, 0);
                }
            });
        }

        public void Subscribe(string topic)
        {
            if (string.IsNullOrEmpty(topic)) return;
            lock (_subLock)
            {
                if (!_subscriptions.Contains(topic)) _subscriptions.Add(topic);
            }
            try
            {
                if (!IsConnected)
                {
                    TriggerReconnect();
                    return;
                }
                SendRaw(MakeSubscribe(topic, 1));
            }
            catch
            {
                TriggerReconnect();
            }
        }

        public void Publish(string topic, string message)
        {
            try
            {
                if (!IsConnected)
                {
                    TriggerReconnect();
                    return;
                }
                SendRaw(MakePublish(topic, Encoding.UTF8.GetBytes(message ?? "")));
            }
            catch
            {
                TriggerReconnect();
            }
        }

        public void PublishBinary(string topic, byte[] payload)
        {
            try
            {
                if (!IsConnected || payload == null || payload.Length == 0)
                {
                    if (!IsConnected) TriggerReconnect();
                    return;
                }
                SendRaw(MakePublish(topic, payload));
            }
            catch
            {
                TriggerReconnect();
            }
        }

        private int ReadByteUnified()
        {
            if (_wsReader != null) return _wsReader.ReadByte();
            var s = _stream;
            if (s == null) return -1;
            return s.ReadByte();
        }

        private void ReadExactUnified(byte[] buf, int offset, int count)
        {
            if (_wsReader != null)
            {
                _wsReader.ReadExact(buf, offset, count);
                return;
            }
            var s = _stream;
            if (s == null) throw new IOException("Closed");
            ReadExact(s, buf, offset, count);
        }

        private int ReadMqttLengthUnified()
        {
            int multiplier = 1;
            int value = 0;
            int digit;
            int steps = 0;
            do
            {
                digit = ReadByteUnified();
                if (digit < 0) return -1;
                value += (digit & 127) * multiplier;
                multiplier *= 128;
                steps++;
                if (steps > 4) return -1;
            } while ((digit & 128) != 0);
            return value;
        }

        private void ReadLoop()
        {
            try
            {
                while (IsConnected)
                {
                    int pkt = ReadByteUnified();
                    if (pkt < 0) break;
                    int len = ReadMqttLengthUnified();
                    if (len < 0 || len > 2 * 1024 * 1024) break;

                    byte[] data = new byte[len];
                    if (len > 0) ReadExactUnified(data, 0, len);

                    if ((pkt & 0xF0) == 0x30 && len >= 2)
                    {
                        int tLen = (data[0] << 8) | data[1];
                        if (tLen < 0 || 2 + tLen > len) continue;
                        string topic = Encoding.UTF8.GetString(data, 2, tLen);
                        int qos = (pkt >> 1) & 0x03;
                        int payloadOffset = 2 + tLen + (qos > 0 ? 2 : 0);
                        if (payloadOffset > len) continue;
                        int pLen = len - payloadOffset;

                        var bHandler = OnBinaryMessage;
                        if (bHandler != null)
                        {
                            byte[] payload = new byte[pLen];
                            if (pLen > 0) Array.Copy(data, payloadOffset, payload, 0, pLen);
                            try { bHandler(topic, payload); } catch { }
                        }

                        var handler = OnMessage;
                        if (handler != null)
                        {
                            string msg = pLen > 0 ? Encoding.UTF8.GetString(data, payloadOffset, pLen) : "";
                            ThreadPool.QueueUserWorkItem(delegate
                            {
                                try { handler(topic, msg); } catch { }
                            });
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (!_disposed) TriggerReconnect();
            }
        }

        private static void ReadExact(Stream s, byte[] buf, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int r = s.Read(buf, offset + read, count - read);
                if (r <= 0) throw new IOException("Closed");
                read += r;
            }
        }

        private static byte[] MakeConnect(string clientId)
        {
            byte[] proto = Encoding.UTF8.GetBytes("MQTT");
            byte[] cId = Encoding.UTF8.GetBytes(clientId);
            int bodyLen = 2 + proto.Length + 4 + 2 + cId.Length;
            var pkt = new MemoryStream(5 + bodyLen);
            pkt.WriteByte(0x10);
            WriteMqttLength(pkt, bodyLen);
            pkt.WriteByte(0x00); pkt.WriteByte((byte)proto.Length);
            pkt.Write(proto, 0, proto.Length);
            pkt.WriteByte(0x04);
            pkt.WriteByte(0x02);
            pkt.WriteByte(0x00); pkt.WriteByte(60);
            pkt.WriteByte((byte)(cId.Length >> 8)); pkt.WriteByte((byte)(cId.Length & 0xFF));
            pkt.Write(cId, 0, cId.Length);
            return pkt.ToArray();
        }

        private static byte[] MakeSubscribe(string topic, ushort packetId)
        {
            byte[] t = Encoding.UTF8.GetBytes(topic);
            int bodyLen = 2 + 2 + t.Length + 1;
            var pkt = new MemoryStream(5 + bodyLen);
            pkt.WriteByte(0x82);
            WriteMqttLength(pkt, bodyLen);
            pkt.WriteByte((byte)(packetId >> 8)); pkt.WriteByte((byte)(packetId & 0xFF));
            pkt.WriteByte((byte)(t.Length >> 8)); pkt.WriteByte((byte)(t.Length & 0xFF));
            pkt.Write(t, 0, t.Length);
            pkt.WriteByte(0x00);
            return pkt.ToArray();
        }

        private static byte[] MakePublish(string topic, byte[] payload)
        {
            byte[] t = Encoding.UTF8.GetBytes(topic);
            int pLen = payload != null ? payload.Length : 0;
            int bodyLen = 2 + t.Length + pLen;
            var pkt = new MemoryStream(5 + bodyLen);
            pkt.WriteByte(0x30);
            WriteMqttLength(pkt, bodyLen);
            pkt.WriteByte((byte)(t.Length >> 8)); pkt.WriteByte((byte)(t.Length & 0xFF));
            pkt.Write(t, 0, t.Length);
            if (pLen > 0) pkt.Write(payload, 0, pLen);
            return pkt.ToArray();
        }

        private static void WriteMqttLength(Stream s, int length)
        {
            do
            {
                byte d = (byte)(length % 128);
                length /= 128;
                if (length > 0) d |= 0x80;
                s.WriteByte(d);
            } while (length > 0);
        }

        public void Dispose()
        {
            _disposed = true;
            if (_pingTimer != null) { try { _pingTimer.Dispose(); } catch { } _pingTimer = null; }
            CloseTransport();
        }
    }

    public class StreamHost : IDisposable
    {
        private TcpListener _listener;
        private Thread _captureThread;
        private Thread _acceptThread;
        private readonly List<ViewerSession> _viewers = new List<ViewerSession>();
        private readonly object _viewersLock = new object();
        private bool _isRunning = false;
        private System.Threading.Timer _signalHeartbeatTimer;
        private int _signalingBusy = 0;
        private FastMqttClient _ctrlMqtt;
        private FastMqttClient _videoMqtt;
        private volatile bool _isRelayPublishing = false;
        private UdpClient _beaconUdp;
        private ushort _prevGamepadMask = 0;
        private long _lastRelayViewerPingMs = 0;
        private static readonly object _ipCacheLock = new object();
        private static string _cachedPublicIp = "";
        private static DateTime _publicIpCacheTime = DateTime.MinValue;
        private static string _cachedLocalIps = "";
        private static DateTime _localIpsCacheTime = DateTime.MinValue;

        public string HostId { get; private set; }
        public string HostCode { get; private set; }
        public int Port { get; private set; }
        public WindowCaptureItem TargetSource { get; set; }
        public int TargetFps { get; set; }
        public long Quality { get; set; }
        public int MaxDimension { get; set; }
        public bool DrawCursor { get; set; }
        public bool IsStreaming { get { return _isRunning; } }
        public int ViewerCount { get { lock (_viewersLock) { return _viewers.Count; } } }

        public bool AllowMouse { get; set; }
        public bool AllowKeyboard { get; set; }
        public bool AllowGamepad { get; set; }
        public bool RequireConsent { get; set; }

        public event Action<string> StatusChanged;
        public event Action<int, int> FrameBroadcasted;
        public event Action<byte[]> LocalFrameCaptured;
        public event Action<byte[]> ReverseFrameReceived;
        public event Action<string, byte, Action<bool>> ControlRequested;
        public event Action<bool, bool, bool> PermissionsChanged;

        public StreamHost()
        {
            HostId = Guid.NewGuid().ToString("N");
            Port = 9999;
            TargetFps = 30;
            Quality = 75L;
            MaxDimension = 1920;
            DrawCursor = true;
            AllowMouse = false;
            AllowKeyboard = false;
            AllowGamepad = false;
            RequireConsent = true;
        }

        public bool Start(string hostCode, WindowCaptureItem source, int fps = 30, long quality = 75L, int maxDimension = 0)
        {
            Stop();
            HostCode = hostCode;
            TargetSource = source;
            TargetFps = Math.Max(10, Math.Min(60, fps));
            Quality = Math.Max(30L, Math.Min(95L, quality));
            MaxDimension = maxDimension;

            for (int p = 9999; p <= 10005; p++)
            {
                try
                {
                    _listener = new TcpListener(IPAddress.Any, p);
                    _listener.Start();
                    Port = p;
                    break;
                }
                catch
                {
                    _listener = null;
                }
            }

            if (_listener == null)
            {
                if (StatusChanged != null) StatusChanged("Failed to bind stream TCP port.");
                return false;
            }

            _isRunning = true;
            string cleanCode = Regex.Replace(HostCode ?? "stream", @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();

            _ctrlMqtt = new FastMqttClient();
            _ctrlMqtt.OnMessage += delegate(string topic, string message)
            {
                if (topic.EndsWith("/join/" + cleanCode))
                {
                    OnViewerJoinAnnounced(message);
                }
            };
            _ctrlMqtt.OnBinaryMessage += delegate(string topic, byte[] payload)
            {
                if (topic.EndsWith("/input/" + cleanCode))
                {
                    ProcessInputPacket(payload);
                }
            };
            ThreadPool.QueueUserWorkItem(delegate
            {
                var m = _ctrlMqtt;
                if (m != null && m.Connect())
                {
                    m.Subscribe("imshare/join/" + cleanCode);
                    m.Subscribe("imshare/input/" + cleanCode);
                    PublishSignaling();
                }
            });

            _videoMqtt = new FastMqttClient();
            ThreadPool.QueueUserWorkItem(delegate
            {
                var m = _videoMqtt;
                if (m != null) m.Connect();
            });

            ThreadPool.QueueUserWorkItem(delegate { UdpBeaconListenLoop(cleanCode); });

            TryAddUpnpPortMapping(Port);
            PublishSignaling();

            _signalHeartbeatTimer = new System.Threading.Timer(delegate
            {
                if (_isRunning && Interlocked.CompareExchange(ref _signalingBusy, 1, 0) == 0)
                {
                    try { PublishSignaling(); }
                    finally { Interlocked.Exchange(ref _signalingBusy, 0); }
                }
            }, null, 2500, 2500);

            _acceptThread = new Thread(AcceptLoop) { IsBackground = true };
            _acceptThread.Start();

            _captureThread = new Thread(CaptureLoop) { IsBackground = true };
            _captureThread.Start();

            if (StatusChanged != null) StatusChanged(string.Format("Live • Broadcasting on port {0}", Port));
            AppLogger.Log(string.Format("StreamHost started on port {0} for code {1}", Port, HostCode));
            return true;
        }

        public void SetPermissions(bool mouse, bool keyboard, bool gamepad)
        {
            ReleaseAllInputs();
            AllowMouse = mouse;
            AllowKeyboard = keyboard;
            AllowGamepad = gamepad;
            BroadcastPermissions();
            if (PermissionsChanged != null)
            {
                try { PermissionsChanged(AllowMouse, AllowKeyboard, AllowGamepad); } catch { }
            }
        }

        public void RevokeAllRemoteAccess()
        {
            AllowMouse = false;
            AllowKeyboard = false;
            AllowGamepad = false;
            BroadcastRevoke();
            ReleaseAllInputs();
            if (PermissionsChanged != null)
            {
                try { PermissionsChanged(false, false, false); } catch { }
            }
            AppLogger.Log("StreamHost: All remote control access revoked by host safe-guard.");
        }

        public void BroadcastPermissions()
        {
            byte[] packet = new byte[] { (byte)(AllowMouse ? 1 : 0), (byte)(AllowKeyboard ? 1 : 0), (byte)(AllowGamepad ? 1 : 0) };
            ViewerSession[] vList;
            lock (_viewersLock)
            {
                vList = _viewers.ToArray();
            }
            foreach (var v in vList)
            {
                try { v.SendPacketDirect(0x03, packet); } catch { }
            }
            var cMqtt = _ctrlMqtt;
            if (cMqtt != null && cMqtt.IsConnected && !string.IsNullOrEmpty(HostCode))
            {
                string cleanCode = Regex.Replace(HostCode, @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();
                try { cMqtt.PublishBinary("imshare/perm/" + cleanCode, packet); } catch { }
            }
        }

        private void BroadcastRevoke()
        {
            ViewerSession[] vList;
            lock (_viewersLock)
            {
                vList = _viewers.ToArray();
            }
            foreach (var v in vList)
            {
                try { v.SendPacketDirect(0x04, null); } catch { }
            }
            var cMqtt = _ctrlMqtt;
            if (cMqtt != null && cMqtt.IsConnected && !string.IsNullOrEmpty(HostCode))
            {
                string cleanCode = Regex.Replace(HostCode, @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();
                try { cMqtt.PublishBinary("imshare/perm/" + cleanCode, new byte[] { 0, 0, 0 }); } catch { }
            }
        }

        private void PublishSignaling()
        {
            try
            {
                string localIps = GetLocalIps();
                string publicIp = GetPublicIp();

                var ips = new List<string>();
                if (!string.IsNullOrEmpty(localIps))
                {
                    foreach (var ip in localIps.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                        if (!ips.Contains(ip)) ips.Add(ip);
                }
                if (!string.IsNullOrEmpty(publicIp) && !ips.Contains(publicIp)) ips.Add(publicIp);

                string title = TargetSource != null ? TargetSource.Title : "Screen Share";
                string payload = string.Format("{0};{1};{2};{3};{4}", string.Join(";", ips.ToArray()), Port, title, Environment.MachineName, HostId);

                string cleanCode = Regex.Replace(HostCode ?? "stream", @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();

                if (_ctrlMqtt != null && _ctrlMqtt.IsConnected)
                {
                    _ctrlMqtt.Publish("imshare/sig/" + cleanCode, payload);
                }

                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        using (var udp = new UdpClient())
                        {
                            udp.EnableBroadcast = true;
                            byte[] data = Encoding.UTF8.GetBytes("IMSHARE_SIG:" + cleanCode + ":" + payload);
                            udp.Send(data, data.Length, new IPEndPoint(IPAddress.Broadcast, 9998));
                        }
                    }
                    catch { }
                });
            }
            catch { }
        }

        private void OnViewerJoinAnnounced(string payload)
        {
            if (string.IsNullOrEmpty(payload)) return;
            _lastRelayViewerPingMs = AppLogger.GetMonotonicMs();
            PublishSignaling();
            try
            {
                string[] parts = payload.Split(';');
                int vPort = 10000;
                var vIps = new List<string>();
                var myLocalIps = new List<string>(GetLocalIps().Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries));

                for (int i = 0; i < parts.Length; i++)
                {
                    int p;
                    if (int.TryParse(parts[i], out p) && p > 1000 && p < 65535)
                    {
                        vPort = p;
                    }
                    else if (!string.IsNullOrEmpty(parts[i]))
                    {
                        IPAddress dummy;
                        if (IPAddress.TryParse(parts[i].Trim(), out dummy))
                        {
                            string ipStr = parts[i].Trim();
                            if (!IPAddress.IsLoopback(dummy) && !myLocalIps.Contains(ipStr) && !ipStr.StartsWith("169.254.") && !vIps.Contains(ipStr))
                            {
                                vIps.Add(ipStr);
                            }
                        }
                    }
                }

                foreach (var vip in vIps)
                {
                    string tIp = vip;
                    int tPort = vPort;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            var client = new TcpClient();
                            var ar = client.BeginConnect(tIp, tPort, null, null);
                            if (ar.AsyncWaitHandle.WaitOne(3000) && client.Connected)
                            {
                                client.EndConnect(ar);
                                client.NoDelay = true;
                                var session = new ViewerSession(client);
                                lock (_viewersLock)
                                {
                                    _viewers.Add(session);
                                }
                                AppLogger.Log("StreamHost: Reverse connected to viewer at " + tIp + ":" + tPort);
                                session.SendPacketDirect(0x03, new byte[] { (byte)(AllowMouse ? 1 : 0), (byte)(AllowKeyboard ? 1 : 0), (byte)(AllowGamepad ? 1 : 0) });
                                ThreadPool.QueueUserWorkItem(delegate { HandleViewerClient(session); });
                            }
                            else
                            {
                                try { client.Close(); } catch { }
                            }
                        }
                        catch { }
                    });
                }
            }
            catch { }
        }

        private void UdpBeaconListenLoop(string cleanCode)
        {
            try
            {
                using (var udp = new UdpClient())
                {
                    _beaconUdp = udp;
                    udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    udp.Client.Bind(new IPEndPoint(IPAddress.Any, 9998));
                    while (_isRunning)
                    {
                        var ep = new IPEndPoint(IPAddress.Any, 0);
                        byte[] bytes = udp.Receive(ref ep);
                        string msg = Encoding.UTF8.GetString(bytes);
                        if (msg.StartsWith("IMSHARE_JOIN:" + cleanCode + ":"))
                        {
                            string payload = msg.Substring(("IMSHARE_JOIN:" + cleanCode + ":").Length);
                            OnViewerJoinAnnounced(payload);
                        }
                    }
                }
            }
            catch { }
            finally
            {
                _beaconUdp = null;
            }
        }

        public static void TryAddUpnpPortMapping(int port)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Type upnpNatType = Type.GetTypeFromProgID("HNetCfg.NATUPnP");
                    if (upnpNatType != null)
                    {
                        dynamic upnpNat = Activator.CreateInstance(upnpNatType);
                        dynamic mappings = upnpNat.StaticPortMappingCollection;
                        if (mappings != null)
                        {
                            string localIp = GetPrimaryLocalIp();
                            mappings.Add(port, "TCP", port, localIp, true, "iMShare Stream");
                            AppLogger.Log("UPnP: Port " + port + " mapped to " + localIp);
                        }
                    }
                }
                catch { }
            });
        }

        public static void TryRemoveUpnpPortMapping(int port)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Type upnpNatType = Type.GetTypeFromProgID("HNetCfg.NATUPnP");
                    if (upnpNatType != null)
                    {
                        dynamic upnpNat = Activator.CreateInstance(upnpNatType);
                        dynamic mappings = upnpNat.StaticPortMappingCollection;
                        if (mappings != null)
                        {
                            mappings.Remove(port, "TCP");
                            AppLogger.Log("UPnP: Port " + port + " unmapped.");
                        }
                    }
                }
                catch { }
            });
        }

        private void AcceptLoop()
        {
            while (_isRunning && _listener != null)
            {
                try
                {
                    var client = _listener.AcceptTcpClient();
                    var session = new ViewerSession(client);
                    lock (_viewersLock)
                    {
                        _viewers.Add(session);
                    }
                    AppLogger.Log("StreamHost: New viewer connected! Total viewers: " + ViewerCount);
                    if (StatusChanged != null) StatusChanged(string.Format("Live • {0} Viewer{1}", ViewerCount, ViewerCount == 1 ? "" : "s"));

                    session.SendPacketDirect(0x03, new byte[] { (byte)(AllowMouse ? 1 : 0), (byte)(AllowKeyboard ? 1 : 0), (byte)(AllowGamepad ? 1 : 0) });
                    ThreadPool.QueueUserWorkItem(delegate { HandleViewerClient(session); });
                }
                catch
                {
                    break;
                }
            }
        }

        private void HandleViewerClient(ViewerSession session)
        {
            try
            {
                var netStream = session.Client.GetStream();
                byte[] headerBuf = new byte[5];
                while (_isRunning && session.Client.Connected)
                {
                    int r = 0;
                    while (r < 5)
                    {
                        int read = netStream.Read(headerBuf, r, 5 - r);
                        if (read <= 0) return;
                        r += read;
                    }

                    byte packetType = headerBuf[0];
                    int payloadLen = BitConverter.ToInt32(headerBuf, 1);
                    if (payloadLen < 0 || payloadLen > 10 * 1024 * 1024) continue;
                    if (packetType == 0x00 && payloadLen == 0) continue;

                    byte[] payload = new byte[payloadLen];
                    r = 0;
                    while (r < payloadLen)
                    {
                        int read = netStream.Read(payload, r, payloadLen - r);
                        if (read <= 0) return;
                        r += read;
                    }

                    if (packetType == 0x01)
                    {
                        if (ReverseFrameReceived != null)
                        {
                            try { ReverseFrameReceived(payload); } catch { }
                        }
                    }
                    else if (packetType == 0x02)
                    {
                        ProcessInputPacket(payload);
                    }
                    else if (packetType == 0x05)
                    {
                        if (payload != null && payload.Length >= 1)
                        {
                            byte reqMask = payload[0];
                            string viewerName = payload.Length > 1 ? Encoding.UTF8.GetString(payload, 1, payload.Length - 1) : "Viewer";
                            if (RequireConsent && ControlRequested != null)
                            {
                                ControlRequested(viewerName, reqMask, allowed =>
                                {
                                    if (allowed)
                                    {
                                        AllowMouse = (reqMask & 1) != 0;
                                        AllowKeyboard = (reqMask & 2) != 0;
                                        AllowGamepad = (reqMask & 4) != 0;
                                        BroadcastPermissions();
                                        if (PermissionsChanged != null)
                                        {
                                            try { PermissionsChanged(AllowMouse, AllowKeyboard, AllowGamepad); } catch { }
                                        }
                                    }
                                    else
                                    {
                                        BroadcastRevoke();
                                    }
                                });
                            }
                            else if (!RequireConsent)
                            {
                                AllowMouse = (reqMask & 1) != 0;
                                AllowKeyboard = (reqMask & 2) != 0;
                                AllowGamepad = (reqMask & 4) != 0;
                                BroadcastPermissions();
                                if (PermissionsChanged != null)
                                {
                                    try { PermissionsChanged(AllowMouse, AllowKeyboard, AllowGamepad); } catch { }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            finally
            {
                lock (_viewersLock)
                {
                    _viewers.Remove(session);
                }
                session.Close();
                ReleaseAllInputs();
                if (StatusChanged != null) StatusChanged(_isRunning ? string.Format("Live • {0} Viewer{1}", ViewerCount, ViewerCount == 1 ? "" : "s") : "Stopped");
            }
        }

        private void ProcessInputPacket(byte[] payload)
        {
            if (payload == null || payload.Length == 0) return;
            byte kind = payload[0];

            try
            {
                if (kind == 0x01 && AllowMouse && payload.Length >= 9)
                {
                    float nx = BitConverter.ToSingle(payload, 1);
                    float ny = BitConverter.ToSingle(payload, 5);
                    InjectMouseMove(nx, ny);
                }
                else if (kind == 0x02 && AllowMouse && payload.Length >= 10)
                {
                    byte btn = payload[1];
                    float nx = BitConverter.ToSingle(payload, 2);
                    float ny = BitConverter.ToSingle(payload, 6);
                    InjectMouseDown(btn, nx, ny);
                }
                else if (kind == 0x03 && AllowMouse && payload.Length >= 10)
                {
                    byte btn = payload[1];
                    float nx = BitConverter.ToSingle(payload, 2);
                    float ny = BitConverter.ToSingle(payload, 6);
                    InjectMouseUp(btn, nx, ny);
                }
                else if (kind == 0x04 && AllowMouse && payload.Length >= 11)
                {
                    short delta = BitConverter.ToInt16(payload, 1);
                    float nx = BitConverter.ToSingle(payload, 3);
                    float ny = BitConverter.ToSingle(payload, 7);
                    InjectMouseWheel(delta, nx, ny);
                }
                else if (kind == 0x05 && AllowKeyboard && payload.Length >= 5)
                {
                    ushort vk = BitConverter.ToUInt16(payload, 1);
                    ushort scan = BitConverter.ToUInt16(payload, 3);
                    InjectKeyDown(vk, scan);
                }
                else if (kind == 0x06 && AllowKeyboard && payload.Length >= 5)
                {
                    ushort vk = BitConverter.ToUInt16(payload, 1);
                    ushort scan = BitConverter.ToUInt16(payload, 3);
                    InjectKeyUp(vk, scan);
                }
                else if (kind == 0x07 && AllowGamepad && payload.Length >= 13)
                {
                    InjectGamepad(payload);
                }
                else if (kind == 0x08 && payload.Length >= 2)
                {
                    byte reqMask = payload[1];
                    string viewerName = payload.Length > 2 ? Encoding.UTF8.GetString(payload, 2, payload.Length - 2) : "Viewer";
                    if (RequireConsent && ControlRequested != null)
                    {
                        ControlRequested(viewerName, reqMask, allowed =>
                        {
                            if (allowed)
                            {
                                AllowMouse = (reqMask & 1) != 0;
                                AllowKeyboard = (reqMask & 2) != 0;
                                AllowGamepad = (reqMask & 4) != 0;
                                BroadcastPermissions();
                                if (PermissionsChanged != null)
                                {
                                    try { PermissionsChanged(AllowMouse, AllowKeyboard, AllowGamepad); } catch { }
                                }
                            }
                            else
                            {
                                BroadcastRevoke();
                            }
                        });
                    }
                    else if (!RequireConsent)
                    {
                        AllowMouse = (reqMask & 1) != 0;
                        AllowKeyboard = (reqMask & 2) != 0;
                        AllowGamepad = (reqMask & 4) != 0;
                        BroadcastPermissions();
                        if (PermissionsChanged != null)
                        {
                            try { PermissionsChanged(AllowMouse, AllowKeyboard, AllowGamepad); } catch { }
                        }
                    }
                }
            }
            catch { }
        }

        private void ConvertNormToScreenCoords(float normX, float normY, out int screenX, out int screenY)
        {
            System.Drawing.Rectangle bounds;
            if (TargetSource != null && !TargetSource.IsScreen && TargetSource.Hwnd != IntPtr.Zero && NativeMethods.IsWindow(TargetSource.Hwnd))
            {
                NativeMethods.RECT r;
                if (NativeMethods.GetClientRect(TargetSource.Hwnd, out r))
                {
                    NativeMethods.POINT pt = new NativeMethods.POINT { X = r.Left, Y = r.Top };
                    NativeMethods.ClientToScreen(TargetSource.Hwnd, ref pt);
                    bounds = new System.Drawing.Rectangle(pt.X, pt.Y, Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top));
                }
                else
                {
                    bounds = (TargetSource.Bounds.Width > 0 && TargetSource.Bounds.Height > 0)
                        ? TargetSource.Bounds
                        : System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                }
            }
            else
            {
                bounds = (TargetSource != null && TargetSource.Bounds.Width > 0 && TargetSource.Bounds.Height > 0)
                    ? TargetSource.Bounds
                    : System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            }

            normX = Math.Max(0.0f, Math.Min(1.0f, normX));
            normY = Math.Max(0.0f, Math.Min(1.0f, normY));
            screenX = bounds.X + (int)Math.Round(normX * bounds.Width);
            screenY = bounds.Y + (int)Math.Round(normY * bounds.Height);
        }

        private void InjectMouseMove(float normX, float normY)
        {
            int sx, sy;
            ConvertNormToScreenCoords(normX, normY, out sx, out sy);
            NativeMethods.SetCursorPos(sx, sy);
        }

        private void InjectMouseDown(byte btn, float normX, float normY)
        {
            int sx, sy;
            ConvertNormToScreenCoords(normX, normY, out sx, out sy);
            NativeMethods.SetCursorPos(sx, sy);

            uint flag = NativeMethods.MOUSEEVENTF_LEFTDOWN;
            if (btn == 2) flag = NativeMethods.MOUSEEVENTF_RIGHTDOWN;
            else if (btn == 3) flag = NativeMethods.MOUSEEVENTF_MIDDLEDOWN;
            NativeMethods.mouse_event(flag, 0, 0, 0, UIntPtr.Zero);
        }

        private void InjectMouseUp(byte btn, float normX, float normY)
        {
            int sx, sy;
            ConvertNormToScreenCoords(normX, normY, out sx, out sy);
            NativeMethods.SetCursorPos(sx, sy);

            uint flag = NativeMethods.MOUSEEVENTF_LEFTUP;
            if (btn == 2) flag = NativeMethods.MOUSEEVENTF_RIGHTUP;
            else if (btn == 3) flag = NativeMethods.MOUSEEVENTF_MIDDLEUP;
            NativeMethods.mouse_event(flag, 0, 0, 0, UIntPtr.Zero);
        }

        private void InjectMouseWheel(short delta, float normX, float normY)
        {
            int sx, sy;
            ConvertNormToScreenCoords(normX, normY, out sx, out sy);
            NativeMethods.SetCursorPos(sx, sy);
            NativeMethods.mouse_event(NativeMethods.MOUSEEVENTF_WHEEL, 0, 0, (uint)delta, UIntPtr.Zero);
        }

        private static bool IsExtendedKey(byte vk)
        {
            return vk == 0x5B || vk == 0x5C || vk == 0x5D || // Win keys & Apps
                   (vk >= 0x21 && vk <= 0x28) ||             // PageUp, PageDown, End, Home, Left, Up, Right, Down
                   vk == 0x2D || vk == 0x2E ||               // Insert, Delete
                   vk == 0x90 ||                             // NumLock
                   vk == 0x6F;                               // Divide
        }

        private void InjectKeyDown(ushort vk, ushort scan)
        {
            if (vk == 0x5B || vk == 0x5C) return; // Prevent Windows key stuck states
            byte bVk = (byte)vk;
            byte bScan = scan > 0 ? (byte)scan : (byte)NativeMethods.MapVirtualKey((uint)bVk, 0);
            uint flags = 0;
            if (IsExtendedKey(bVk)) flags |= 0x0001; // KEYEVENTF_EXTENDEDKEY
            NativeMethods.keybd_event(bVk, bScan, flags, UIntPtr.Zero);
        }

        private void InjectKeyUp(ushort vk, ushort scan)
        {
            if (vk == 0x5B || vk == 0x5C) return;
            byte bVk = (byte)vk;
            byte bScan = scan > 0 ? (byte)scan : (byte)NativeMethods.MapVirtualKey((uint)bVk, 0);
            uint flags = 0x0002; // KEYEVENTF_KEYUP
            if (IsExtendedKey(bVk)) flags |= 0x0001; // KEYEVENTF_EXTENDEDKEY
            NativeMethods.keybd_event(bVk, bScan, flags, UIntPtr.Zero);
        }

        private void SyncGamepadKey(ushort mask, ushort bit, byte vk)
        {
            bool nowDown = (mask & bit) != 0;
            bool wasDown = (_prevGamepadMask & bit) != 0;
            if (nowDown == wasDown) return;
            byte bScan = (byte)NativeMethods.MapVirtualKey((uint)vk, 0);
            uint flags = nowDown ? 0u : 0x0002u;
            if (IsExtendedKey(vk)) flags |= 0x0001u;
            NativeMethods.keybd_event(vk, bScan, flags, UIntPtr.Zero);
        }

        private void InjectGamepad(byte[] payload)
        {
            if (payload == null || payload.Length < 13) return;
            ushort buttons = BitConverter.ToUInt16(payload, 1);
            short axisLX = BitConverter.ToInt16(payload, 3);
            short axisLY = BitConverter.ToInt16(payload, 5);

            ushort newMask = 0;
            if ((buttons & 0x0001) != 0) newMask |= 0x0001;
            if ((buttons & 0x0002) != 0) newMask |= 0x0002;
            if ((buttons & 0x0004) != 0) newMask |= 0x0004;
            if ((buttons & 0x0008) != 0) newMask |= 0x0008;
            if ((buttons & 0x1000) != 0) newMask |= 0x0010;
            if ((buttons & 0x2000) != 0) newMask |= 0x0020;
            if (axisLX < -16000) newMask |= 0x0040;
            if (axisLX > 16000) newMask |= 0x0080;
            if (axisLY > 16000) newMask |= 0x0100;
            if (axisLY < -16000) newMask |= 0x0200;

            SyncGamepadKey(newMask, 0x0001, 0x26);
            SyncGamepadKey(newMask, 0x0002, 0x28);
            SyncGamepadKey(newMask, 0x0004, 0x25);
            SyncGamepadKey(newMask, 0x0008, 0x27);
            SyncGamepadKey(newMask, 0x0010, 0x20);
            SyncGamepadKey(newMask, 0x0020, 0x1B);
            SyncGamepadKey(newMask, 0x0040, 0x41);
            SyncGamepadKey(newMask, 0x0080, 0x44);
            SyncGamepadKey(newMask, 0x0100, 0x57);
            SyncGamepadKey(newMask, 0x0200, 0x53);

            _prevGamepadMask = newMask;
        }

        public void ReleaseAllInputs()
        {
            _prevGamepadMask = 0;
            try
            {
                NativeMethods.mouse_event(NativeMethods.MOUSEEVENTF_LEFTUP | NativeMethods.MOUSEEVENTF_RIGHTUP | NativeMethods.MOUSEEVENTF_MIDDLEUP, 0, 0, 0, UIntPtr.Zero);
                byte[] keysToRelease = new byte[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x20, 0x1B, 0x25, 0x26, 0x27, 0x28, 0x57, 0x41, 0x53, 0x44 };
                foreach (byte vk in keysToRelease)
                {
                    byte bScan = (byte)NativeMethods.MapVirtualKey((uint)vk, 0);
                    NativeMethods.keybd_event(vk, bScan, 0x0002, UIntPtr.Zero);
                    if (IsExtendedKey(vk))
                    {
                        NativeMethods.keybd_event(vk, bScan, 0x0001 | 0x0002, UIntPtr.Zero);
                    }
                }
            }
            catch { }
        }

        private void CaptureLoop()
        {
            var jpegEncoder = WindowCaptureHelper.GetJpegEncoder();
            if (jpegEncoder == null) return;

            using (var encParams = new System.Drawing.Imaging.EncoderParameters(1))
            {
                encParams.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, Quality);
                try
                {
                    int frameIntervalMs = 1000 / TargetFps;
                    var sw = new Stopwatch();
                    long lastRelayPublishMs = 0;
                    long lastEncodedMs = 0;

                    while (_isRunning)
                    {
                        sw.Restart();
                        try
                        {
                            long nowMs = AppLogger.GetMonotonicMs();
                            bool forceEncode = (nowMs - lastEncodedMs) >= 1500;
                            int w, h;
                            bool frameChanged;
                            bool shouldDrawCursor = DrawCursor && !AllowMouse;
                            byte[] frame = WindowCaptureHelper.CaptureTarget(TargetSource, jpegEncoder, encParams, shouldDrawCursor, MaxDimension, forceEncode, out w, out h, out frameChanged);
                            if (frame != null && frame.Length > 0)
                            {
                                lastEncodedMs = nowMs;

                                if (LocalFrameCaptured != null)
                                {
                                    try { LocalFrameCaptured(frame); } catch { }
                                }

                                ViewerSession[] currentViewers;
                                lock (_viewersLock)
                                {
                                    currentViewers = _viewers.ToArray();
                                }

                                for (int i = 0; i < currentViewers.Length; i++)
                                {
                                    var session = currentViewers[i];
                                    if (session.IsConnected)
                                    {
                                        session.EnqueueVideoFrame(frame);
                                    }
                                    else
                                    {
                                        lock (_viewersLock)
                                        {
                                            _viewers.Remove(session);
                                        }
                                        session.Close();
                                    }
                                }

                                var vMqtt = _videoMqtt;
                                if (currentViewers.Length == 0 && !_isRelayPublishing && vMqtt != null && vMqtt.IsConnected && (nowMs - lastRelayPublishMs >= 66))
                                {
                                    lastRelayPublishMs = nowMs;
                                    byte[] relayFrame = frame;
                                    if (relayFrame.Length >= 150 * 1024)
                                    {
                                        byte[] adapted = WindowCaptureHelper.EncodeAdaptiveRelayFrame(jpegEncoder, 1280, 58L);
                                        if (adapted != null && adapted.Length > 0) relayFrame = adapted;
                                    }
                                    if (relayFrame != null && relayFrame.Length > 0 && relayFrame.Length < 250 * 1024)
                                    {
                                        _isRelayPublishing = true;
                                        string cleanCode = Regex.Replace(HostCode ?? "stream", @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();
                                        byte[] frameToPub = relayFrame;
                                        ThreadPool.QueueUserWorkItem(delegate
                                        {
                                            try
                                            {
                                                var m = _videoMqtt;
                                                if (m != null && m.IsConnected)
                                                {
                                                    m.PublishBinary("imshare/frame/" + cleanCode, frameToPub);
                                                }
                                            }
                                            catch { }
                                            finally { _isRelayPublishing = false; }
                                        });
                                    }
                                }

                                if (FrameBroadcasted != null)
                                {
                                    try { FrameBroadcasted(frame.Length, ViewerCount); } catch { }
                                }
                            }
                        }
                        catch { }

                        sw.Stop();
                        int sleepMs = frameIntervalMs - (int)sw.ElapsedMilliseconds;
                        if (sleepMs > 0) Thread.Sleep(sleepMs);
                    }
                }
                finally
                {
                    try { if (encParams.Param[0] != null) encParams.Param[0].Dispose(); } catch { }
                }
            }
        }

        public void Stop()
        {
            _isRunning = false;
            TryRemoveUpnpPortMapping(Port);

            if (_beaconUdp != null) { try { _beaconUdp.Close(); } catch { } _beaconUdp = null; }
            if (_signalHeartbeatTimer != null) { try { _signalHeartbeatTimer.Dispose(); } catch { } _signalHeartbeatTimer = null; }

            if (_captureThread != null)
            {
                try
                {
                    if (_captureThread.IsAlive && _captureThread != Thread.CurrentThread)
                    {
                        _captureThread.Join(500);
                    }
                }
                catch { }
                _captureThread = null;
            }

            if (_ctrlMqtt != null) { try { _ctrlMqtt.Dispose(); } catch { } _ctrlMqtt = null; }
            if (_videoMqtt != null) { try { _videoMqtt.Dispose(); } catch { } _videoMqtt = null; }

            ViewerSession[] viewersSnapshot = null;
            lock (_viewersLock)
            {
                viewersSnapshot = _viewers.ToArray();
                _viewers.Clear();
            }
            if (viewersSnapshot != null)
            {
                foreach (var v in viewersSnapshot)
                {
                    try { v.Close(); } catch { }
                }
            }

            if (_listener != null)
            {
                try { _listener.Stop(); } catch { }
                _listener = null;
            }

            WindowCaptureHelper.ReleaseBuffers();
            ReleaseAllInputs();
            if (StatusChanged != null) StatusChanged("Offline");
        }

        public void Dispose()
        {
            Stop();
        }

        public static string GetPrimaryLocalIp()
        {
            try
            {
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
                {
                    socket.Connect("8.8.8.8", 65530);
                    return ((IPEndPoint)socket.LocalEndPoint).Address.ToString();
                }
            }
            catch
            {
                var ips = GetLocalIps();
                if (!string.IsNullOrEmpty(ips))
                {
                    return ips.Split(';')[0];
                }
                return "127.0.0.1";
            }
        }

        private static bool IsVirtualOrTunnelAdapter(NetworkInterface ni)
        {
            if (ni == null) return true;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
            {
                return true;
            }
            string desc = ((ni.Description ?? "") + " " + (ni.Name ?? "")).ToLowerInvariant();
            return desc.Contains("virtual") || desc.Contains("hyper-v") || desc.Contains("vethernet") ||
                   desc.Contains("wsl") || desc.Contains("vmware") || desc.Contains("virtualbox") ||
                   desc.Contains("docker") || desc.Contains("tap-") || desc.Contains("loopback") ||
                   desc.Contains("pseudo");
        }

        public static string GetLocalIps()
        {
            lock (_ipCacheLock)
            {
                if (!string.IsNullOrEmpty(_cachedLocalIps) && (DateTime.UtcNow - _localIpsCacheTime).TotalSeconds < 30)
                {
                    return _cachedLocalIps;
                }
            }

            var list = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus == OperationalStatus.Up && !IsVirtualOrTunnelAdapter(ni))
                    {
                        var ipProps = ni.GetIPProperties();
                        foreach (var addr in ipProps.UnicastAddresses)
                        {
                            if (addr.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr.Address))
                            {
                                string ipStr = addr.Address.ToString();
                                if (!ipStr.StartsWith("169.254.") && !list.Contains(ipStr)) list.Add(ipStr);
                            }
                        }
                    }
                }
            }
            catch { }

            if (list.Count == 0)
            {
                try
                {
                    foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
                    {
                        if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                        {
                            string ipStr = ip.ToString();
                            if (!ipStr.StartsWith("169.254.") && !list.Contains(ipStr)) list.Add(ipStr);
                        }
                    }
                }
                catch { }
            }

            string joined = string.Join(";", list.ToArray());
            lock (_ipCacheLock)
            {
                _cachedLocalIps = joined;
                _localIpsCacheTime = DateTime.UtcNow;
            }
            return joined;
        }

        public static string GetPublicIp()
        {
            lock (_ipCacheLock)
            {
                if (!string.IsNullOrEmpty(_cachedPublicIp) && (DateTime.UtcNow - _publicIpCacheTime).TotalMinutes < 10)
                {
                    return _cachedPublicIp;
                }
            }

            string[] endpoints = new string[]
            {
                "https://api.ipify.org",
                "https://icanhazip.com",
                "https://checkip.amazonaws.com"
            };
            foreach (string url in endpoints)
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.UserAgent = "iMShare";
                    req.Timeout = 2500;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream()))
                    {
                        string ipStr = sr.ReadToEnd().Trim();
                        IPAddress parsed;
                        if (IPAddress.TryParse(ipStr, out parsed))
                        {
                            lock (_ipCacheLock)
                            {
                                _cachedPublicIp = ipStr;
                                _publicIpCacheTime = DateTime.UtcNow;
                            }
                            return ipStr;
                        }
                    }
                }
                catch { }
            }
            return "";
        }

        public static string GetDefaultGateway()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus == OperationalStatus.Up)
                    {
                        foreach (var gw in ni.GetIPProperties().GatewayAddresses)
                        {
                            if (gw.Address.AddressFamily == AddressFamily.InterNetwork)
                            {
                                return gw.Address.ToString();
                            }
                        }
                    }
                }
            }
            catch { }
            return "";
        }
    }

    public class StreamViewer : IDisposable
    {
        private TcpClient _client;
        private TcpListener _reverseListener;
        private Thread _recvThread;
        private bool _isConnected = false;
        private bool _isConnecting = false;
        private string _activeCode = "";
        private int _frameCount = 0;
        private long _totalBytesReceived = 0;
        private DateTime _lastMetricCalc = DateTime.UtcNow;
        private double _currentFps = 0;
        private double _currentBitrateKbps = 0;
        private readonly object _stateLock = new object();
        private FastMqttClient _ctrlMqtt;
        private FastMqttClient _videoMqtt;
        private long _lastDirectFrameMs = 0;
        private long _lastMouseMoveMs = 0;
        private double _lastNormX = -1;
        private double _lastNormY = -1;
        private byte[] _latestRelayBytes = null;
        private int _relayProcessPending = 0;
        private UdpClient _beaconUdp;
        private int _reverseListenPort = 0;
        private readonly HashSet<string> _inFlightIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private byte[] _recvFrameBuf = new byte[256 * 1024];
        private readonly object _inputQueueLock = new object();
        private readonly Queue<byte[]> _inputQueue = new Queue<byte[]>();
        private byte[] _pendingMouseMoveInput = null;
        private AutoResetEvent _inputSignal = null;
        private Thread _inputThread = null;
        private volatile bool _inputRunning = false;

        public StreamHost LocalHost { get; set; }
        public bool IsConnected { get { return _isConnected; } }
        public bool IsDirectP2P { get { return _isConnected && _client != null && _client.Connected; } }
        public string ActiveCode { get { return _activeCode; } }
        public double CurrentFps { get { return _currentFps; } }
        public double CurrentBitrateKbps { get { return _currentBitrateKbps; } }

        public bool CanSendMouse { get; set; }
        public bool CanSendKeyboard { get; set; }
        public bool CanSendGamepad { get; set; }
        public bool IsControlActive { get { return CanSendMouse || CanSendKeyboard || CanSendGamepad; } }

        public event Action<BitmapSource, int, int, long> FrameReceived;
        public event Action<string> StatusChanged;
        public event Action<string> Connected;
        public event Action Disconnected;
        public event Action<bool, bool, bool> PermissionsUpdated;
        public event Action ControlRevoked;

        public void Connect(string hostCode)
        {
            Disconnect();
            if (string.IsNullOrEmpty(hostCode)) return;

            _activeCode = hostCode.Trim();
            _isConnecting = true;
            _isConnected = false;
            if (StatusChanged != null) StatusChanged("Connecting to stream...");

            string cleanCode = Regex.Replace(_activeCode, @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();

            int localListenPort = 10000;
            for (int p = 10000; p <= 10005; p++)
            {
                try
                {
                    _reverseListener = new TcpListener(IPAddress.Any, p);
                    _reverseListener.Start();
                    localListenPort = p;
                    _reverseListenPort = p;
                    break;
                }
                catch { _reverseListener = null; }
            }
            if (_reverseListener != null)
            {
                StreamHost.TryAddUpnpPortMapping(localListenPort);
                ThreadPool.QueueUserWorkItem(delegate { AcceptReverseLoop(_reverseListener); });
            }

            StartInputThread();

            _ctrlMqtt = new FastMqttClient();
            _ctrlMqtt.OnMessage += delegate(string topic, string message)
            {
                if (topic.EndsWith("/sig/" + cleanCode))
                {
                    OnHostSignalingReceived(message);
                }
            };
            _ctrlMqtt.OnBinaryMessage += delegate(string topic, byte[] payload)
            {
                if (topic.EndsWith("/perm/" + cleanCode))
                {
                    if (payload != null && payload.Length >= 3)
                    {
                        CanSendMouse = payload[0] == 1;
                        CanSendKeyboard = payload[1] == 1;
                        CanSendGamepad = payload[2] == 1;
                        if (PermissionsUpdated != null)
                        {
                            try { PermissionsUpdated(CanSendMouse, CanSendKeyboard, CanSendGamepad); } catch { }
                        }
                    }
                }
            };
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (_ctrlMqtt.Connect())
                {
                    _ctrlMqtt.Subscribe("imshare/sig/" + cleanCode);
                    _ctrlMqtt.Subscribe("imshare/perm/" + cleanCode);

                    string pubIp = StreamHost.GetPublicIp();
                    string joinPayload = string.Format("{0};{1};{2}", StreamHost.GetLocalIps(), pubIp, localListenPort);
                    _ctrlMqtt.Publish("imshare/join/" + cleanCode, joinPayload);
                }
            });

            _videoMqtt = new FastMqttClient();
            _videoMqtt.OnBinaryMessage += delegate(string topic, byte[] payload)
            {
                if (topic.EndsWith("/frame/" + cleanCode))
                {
                    OnRelayFrameReceived(payload);
                }
            };
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (_videoMqtt.Connect())
                {
                    _videoMqtt.Subscribe("imshare/frame/" + cleanCode);
                }
            });

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    using (var udp = new UdpClient())
                    {
                        udp.EnableBroadcast = true;
                        string joinPayload = string.Format("{0};{1}", StreamHost.GetLocalIps(), localListenPort);
                        byte[] data = Encoding.UTF8.GetBytes("IMSHARE_JOIN:" + cleanCode + ":" + joinPayload);
                        udp.Send(data, data.Length, new IPEndPoint(IPAddress.Broadcast, 9998));
                    }
                }
                catch { }
            });

            ThreadPool.QueueUserWorkItem(delegate { UdpBeaconListenLoop(cleanCode); });
        }

        private void UdpBeaconListenLoop(string cleanCode)
        {
            try
            {
                using (var udp = new UdpClient())
                {
                    _beaconUdp = udp;
                    udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    udp.Client.Bind(new IPEndPoint(IPAddress.Any, 9998));
                    while (_isConnecting && !_isConnected)
                    {
                        var ep = new IPEndPoint(IPAddress.Any, 0);
                        byte[] bytes = udp.Receive(ref ep);
                        string msg = Encoding.UTF8.GetString(bytes);
                        if (msg.StartsWith("IMSHARE_SIG:" + cleanCode + ":"))
                        {
                            string payload = msg.Substring(("IMSHARE_SIG:" + cleanCode + ":").Length);
                            OnHostSignalingReceived(payload);
                        }
                    }
                }
            }
            catch { }
            finally
            {
                _beaconUdp = null;
            }
        }

        private void OnHostSignalingReceived(string signalingData)
        {
            if (!_isConnecting || _isConnected || string.IsNullOrEmpty(signalingData)) return;

            try
            {
                string[] parts = signalingData.Split(';');
                string hostId = parts.Length > 4 ? parts[4].Trim() : "";

                // Self-host loopback guard
                if (!string.IsNullOrEmpty(hostId) && LocalHost != null && LocalHost.IsStreaming && string.Equals(hostId, LocalHost.HostId, StringComparison.OrdinalIgnoreCase))
                {
                    _isConnecting = false;
                    if (StatusChanged != null) StatusChanged("Viewing own broadcast.");
                    return;
                }

                int port = 9999;
                var myLocalIps = new List<string>(StreamHost.GetLocalIps().Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                var candidateIps = new List<string>();

                for (int i = 0; i < parts.Length; i++)
                {
                    string p = parts[i].Trim();
                    int parsedPort;
                    if (int.TryParse(p, out parsedPort) && parsedPort > 1000 && parsedPort < 65535)
                    {
                        port = parsedPort;
                    }
                    else
                    {
                        IPAddress dummy;
                        if (IPAddress.TryParse(p, out dummy))
                        {
                            if (!candidateIps.Contains(p) && !IPAddress.IsLoopback(dummy) && !myLocalIps.Contains(p) && !p.StartsWith("169.254."))
                            {
                                candidateIps.Add(p);
                            }
                        }
                    }
                }

                foreach (string ip in candidateIps)
                {
                    string targetIp = ip;
                    int targetPort = port;
                    string epKey = targetIp + ":" + targetPort;
                    lock (_inFlightIps)
                    {
                        if (_inFlightIps.Contains(epKey)) continue;
                        _inFlightIps.Add(epKey);
                    }
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            if (!_isConnecting || _isConnected) return;
                            var testClient = new TcpClient();
                            var ar = testClient.BeginConnect(targetIp, targetPort, null, null);
                            if (ar.AsyncWaitHandle.WaitOne(2600) && testClient.Connected)
                            {
                                testClient.EndConnect(ar);
                                testClient.NoDelay = true;
                                testClient.SendTimeout = 4000;
                                testClient.ReceiveTimeout = 0;
                                testClient.SendBufferSize = 512 * 1024;
                                testClient.ReceiveBufferSize = 512 * 1024;
                                try { testClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true); } catch { }
                                lock (_stateLock)
                                {
                                    if (_client == null || !_client.Connected)
                                    {
                                        _client = testClient;
                                        _isConnected = true;
                                        _isConnecting = false;
                                        AppLogger.Log("StreamViewer: Direct TCP connected to host at " + targetIp + ":" + targetPort);
                                        if (Connected != null) Connected(_activeCode);
                                        if (StatusChanged != null) StatusChanged("Live Stream");

                                        _recvThread = new Thread(ReceiveLoop) { IsBackground = true };
                                        _recvThread.Start();
                                    }
                                    else
                                    {
                                        try { testClient.Close(); } catch { }
                                    }
                                }
                            }
                            else
                            {
                                try { testClient.Close(); } catch { }
                            }
                        }
                        catch { }
                        finally
                        {
                            lock (_inFlightIps) { _inFlightIps.Remove(epKey); }
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("StreamViewer.OnHostSignalingReceived", ex);
            }
        }

        private void OnRelayFrameReceived(byte[] frameBytes)
        {
            if (frameBytes == null || frameBytes.Length == 0) return;
            if (_client != null && _client.Connected && (AppLogger.GetMonotonicMs() - _lastDirectFrameMs < 2500))
            {
                return; // Prefer direct socket if actively receiving frames
            }

            _latestRelayBytes = frameBytes;
            if (Interlocked.CompareExchange(ref _relayProcessPending, 1, 0) == 0)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        byte[] fb = null;
                        while ((fb = Interlocked.Exchange(ref _latestRelayBytes, null)) != null)
                        {
                            if (fb.Length == 0) continue;
                            using (var ms = new MemoryStream(fb, false))
                            {
                                var bi = new BitmapImage();
                                bi.BeginInit();
                                bi.CacheOption = BitmapCacheOption.OnLoad;
                                bi.StreamSource = ms;
                                bi.EndInit();
                                bi.Freeze();

                                _frameCount++;
                                _totalBytesReceived += fb.Length;

                                var now = DateTime.UtcNow;
                                double elapsedSec = (now - _lastMetricCalc).TotalSeconds;
                                if (elapsedSec >= 1.0)
                                {
                                    _currentFps = _frameCount / elapsedSec;
                                    _currentBitrateKbps = (_totalBytesReceived * 8.0 / 1024.0) / elapsedSec;
                                    _frameCount = 0;
                                    _totalBytesReceived = 0;
                                    _lastMetricCalc = now;
                                }

                                if (!_isConnected)
                                {
                                    _isConnected = true;
                                    _isConnecting = false;
                                    if (Connected != null) Connected(_activeCode);
                                    if (StatusChanged != null) StatusChanged("Live Stream (Cloud Relay)");
                                }

                                if (FrameReceived != null)
                                {
                                    FrameReceived(bi, bi.PixelWidth, bi.PixelHeight, fb.Length);
                                }
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        _relayProcessPending = 0;
                    }
                });
            }
        }

        private void AcceptReverseLoop(TcpListener listener)
        {
            try
            {
                while (_isConnecting && listener != null)
                {
                    var client = listener.AcceptTcpClient();
                    client.NoDelay = true;
                    client.SendTimeout = 4000;
                    client.ReceiveTimeout = 0;
                    client.SendBufferSize = 512 * 1024;
                    client.ReceiveBufferSize = 512 * 1024;
                    try { client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true); } catch { }
                    lock (_stateLock)
                    {
                        if (_client == null || !_client.Connected)
                        {
                            _client = client;
                            _isConnected = true;
                            _isConnecting = false;
                            AppLogger.Log("StreamViewer: Reverse TCP connection established from host!");
                            if (Connected != null) Connected(_activeCode);
                            if (StatusChanged != null) StatusChanged("Live Stream");

                            _recvThread = new Thread(ReceiveLoop) { IsBackground = true };
                            _recvThread.Start();
                            break;
                        }
                        else
                        {
                            try { client.Close(); } catch { }
                        }
                    }
                }
            }
            catch { }
            finally
            {
                try { listener.Stop(); } catch { }
            }
        }

        private void ReceiveLoop()
        {
            byte[] headerBuf = new byte[5];
            var netStream = _client.GetStream();

            while (_isConnected && _client.Connected)
            {
                try
                {
                    int r = 0;
                    while (r < 5)
                    {
                        int read = netStream.Read(headerBuf, r, 5 - r);
                        if (read <= 0) { Disconnect(); return; }
                        r += read;
                    }

                    byte packetType = headerBuf[0];
                    int frameSize = BitConverter.ToInt32(headerBuf, 1);
                    if (frameSize < 0 || frameSize > 15 * 1024 * 1024) continue;
                    if (packetType == 0x00 && frameSize == 0) continue;

                    if (_recvFrameBuf.Length < frameSize)
                    {
                        _recvFrameBuf = new byte[Math.Max(frameSize, _recvFrameBuf.Length * 2)];
                    }
                    r = 0;
                    while (r < frameSize)
                    {
                        int read = netStream.Read(_recvFrameBuf, r, frameSize - r);
                        if (read <= 0) { Disconnect(); return; }
                        r += read;
                    }

                    if (packetType == 0x01)
                    {
                        _lastDirectFrameMs = AppLogger.GetMonotonicMs();
                        _frameCount++;
                        _totalBytesReceived += frameSize;

                        var now = DateTime.UtcNow;
                        double elapsedSec = (now - _lastMetricCalc).TotalSeconds;
                        if (elapsedSec >= 1.0)
                        {
                            _currentFps = _frameCount / elapsedSec;
                            _currentBitrateKbps = (_totalBytesReceived * 8.0 / 1024.0) / elapsedSec;
                            _frameCount = 0;
                            _totalBytesReceived = 0;
                            _lastMetricCalc = now;
                        }

                        try
                        {
                            using (var ms = new MemoryStream(_recvFrameBuf, 0, frameSize, false))
                            {
                                var bi = new BitmapImage();
                                bi.BeginInit();
                                bi.CacheOption = BitmapCacheOption.OnLoad;
                                bi.StreamSource = ms;
                                bi.EndInit();
                                bi.Freeze();

                                if (FrameReceived != null)
                                {
                                    FrameReceived(bi, bi.PixelWidth, bi.PixelHeight, frameSize);
                                }
                            }
                        }
                        catch { }
                    }
                    else if (packetType == 0x03)
                    {
                        if (frameSize >= 3)
                        {
                            CanSendMouse = _recvFrameBuf[0] == 1;
                            CanSendKeyboard = _recvFrameBuf[1] == 1;
                            CanSendGamepad = _recvFrameBuf[2] == 1;
                            if (PermissionsUpdated != null)
                            {
                                try { PermissionsUpdated(CanSendMouse, CanSendKeyboard, CanSendGamepad); } catch { }
                            }
                        }
                    }
                    else if (packetType == 0x04)
                    {
                        CanSendMouse = false;
                        CanSendKeyboard = false;
                        CanSendGamepad = false;
                        if (ControlRevoked != null)
                        {
                            try { ControlRevoked(); } catch { }
                        }
                    }
                }
                catch
                {
                    break;
                }
            }

            Disconnect();
        }

        public void RequestControl(bool mouse, bool keyboard, bool gamepad, string viewerName)
        {
            if (!_isConnected && !_isConnecting) return;
            try
            {
                byte mask = 0;
                if (mouse) mask |= 1;
                if (keyboard) mask |= 2;
                if (gamepad) mask |= 4;

                byte[] nameBytes = Encoding.UTF8.GetBytes(viewerName ?? Environment.MachineName);
                byte[] payload = new byte[1 + nameBytes.Length];
                payload[0] = mask;
                Array.Copy(nameBytes, 0, payload, 1, nameBytes.Length);

                lock (_stateLock)
                {
                    if (_client != null && _client.Connected)
                    {
                        byte[] packet = new byte[5 + payload.Length];
                        packet[0] = 0x05;
                        Array.Copy(BitConverter.GetBytes(payload.Length), 0, packet, 1, 4);
                        Array.Copy(payload, 0, packet, 5, payload.Length);

                        var stream = _client.GetStream();
                        stream.Write(packet, 0, packet.Length);
                        stream.Flush();
                        return;
                    }
                }

                if (_ctrlMqtt != null && _ctrlMqtt.IsConnected && !string.IsNullOrEmpty(_activeCode))
                {
                    string cleanCode = Regex.Replace(_activeCode, @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();
                    byte[] reqPayload = new byte[1 + payload.Length];
                    reqPayload[0] = 0x08;
                    Array.Copy(payload, 0, reqPayload, 1, payload.Length);
                    _ctrlMqtt.PublishBinary("imshare/input/" + cleanCode, reqPayload);
                }
            }
            catch { }
        }

        private void StartInputThread()
        {
            StopInputThread();
            _inputRunning = true;
            _inputSignal = new AutoResetEvent(false);
            _inputThread = new Thread(InputSendLoop) { IsBackground = true };
            _inputThread.Start();
        }

        private void StopInputThread()
        {
            _inputRunning = false;
            var sig = _inputSignal;
            if (sig != null)
            {
                try { sig.Set(); } catch { }
            }
            lock (_inputQueueLock)
            {
                _inputQueue.Clear();
                _pendingMouseMoveInput = null;
            }
            var t = _inputThread;
            _inputThread = null;
            if (t != null && t.IsAlive && t != Thread.CurrentThread)
            {
                try { t.Join(200); } catch { }
            }
            if (sig != null)
            {
                _inputSignal = null;
                try { sig.Dispose(); } catch { }
            }
        }

        private void InputSendLoop()
        {
            while (_inputRunning)
            {
                var sig = _inputSignal;
                if (sig != null)
                {
                    try { sig.WaitOne(500); } catch { break; }
                }
                if (!_inputRunning) break;

                while (_inputRunning)
                {
                    byte[] payload = null;
                    lock (_inputQueueLock)
                    {
                        if (_inputQueue.Count > 0)
                        {
                            payload = _inputQueue.Dequeue();
                        }
                        else if (_pendingMouseMoveInput != null)
                        {
                            payload = _pendingMouseMoveInput;
                            _pendingMouseMoveInput = null;
                        }
                    }
                    if (payload == null) break;
                    DispatchInputPacket(payload);
                }
            }
        }

        private void DispatchInputPacket(byte[] payload)
        {
            if (!_isConnected || payload == null || payload.Length == 0) return;
            try
            {
                lock (_stateLock)
                {
                    if (_client != null && _client.Connected)
                    {
                        byte[] packet = new byte[5 + payload.Length];
                        packet[0] = 0x02;
                        Array.Copy(BitConverter.GetBytes(payload.Length), 0, packet, 1, 4);
                        Array.Copy(payload, 0, packet, 5, payload.Length);

                        var stream = _client.GetStream();
                        stream.Write(packet, 0, packet.Length);
                        return;
                    }
                }

                if (_ctrlMqtt != null && _ctrlMqtt.IsConnected && !string.IsNullOrEmpty(_activeCode))
                {
                    string cleanCode = Regex.Replace(_activeCode, @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();
                    _ctrlMqtt.PublishBinary("imshare/input/" + cleanCode, payload);
                }
            }
            catch { }
        }

        public void SendInputEvent(byte[] payload)
        {
            if (!_isConnected || payload == null || payload.Length == 0) return;
            lock (_inputQueueLock)
            {
                if (payload[0] == 0x01)
                {
                    _pendingMouseMoveInput = payload;
                }
                else
                {
                    if (_inputQueue.Count > 256) _inputQueue.Dequeue();
                    _inputQueue.Enqueue(payload);
                }
            }
            var sig = _inputSignal;
            if (sig != null)
            {
                try { sig.Set(); } catch { }
            }
        }

        public void SendMouseMove(double normX, double normY)
        {
            if (!CanSendMouse) return;
            long now = AppLogger.GetMonotonicMs();
            if (now - _lastMouseMoveMs < 16 && Math.Abs(normX - _lastNormX) < 0.001 && Math.Abs(normY - _lastNormY) < 0.001)
            {
                return;
            }
            _lastMouseMoveMs = now;
            _lastNormX = normX;
            _lastNormY = normY;

            byte[] payload = new byte[9];
            payload[0] = 0x01;
            Array.Copy(BitConverter.GetBytes((float)normX), 0, payload, 1, 4);
            Array.Copy(BitConverter.GetBytes((float)normY), 0, payload, 5, 4);
            SendInputEvent(payload);
        }

        public void SendMouseDown(byte button, double normX, double normY)
        {
            if (!CanSendMouse) return;
            byte[] payload = new byte[10];
            payload[0] = 0x02;
            payload[1] = button;
            Array.Copy(BitConverter.GetBytes((float)normX), 0, payload, 2, 4);
            Array.Copy(BitConverter.GetBytes((float)normY), 0, payload, 6, 4);
            SendInputEvent(payload);
        }

        public void SendMouseUp(byte button, double normX, double normY)
        {
            if (!CanSendMouse) return;
            byte[] payload = new byte[10];
            payload[0] = 0x03;
            payload[1] = button;
            Array.Copy(BitConverter.GetBytes((float)normX), 0, payload, 2, 4);
            Array.Copy(BitConverter.GetBytes((float)normY), 0, payload, 6, 4);
            SendInputEvent(payload);
        }

        public void SendMouseWheel(short delta, double normX, double normY)
        {
            if (!CanSendMouse) return;
            byte[] payload = new byte[11];
            payload[0] = 0x04;
            Array.Copy(BitConverter.GetBytes(delta), 0, payload, 1, 2);
            Array.Copy(BitConverter.GetBytes((float)normX), 0, payload, 3, 4);
            Array.Copy(BitConverter.GetBytes((float)normY), 0, payload, 7, 4);
            SendInputEvent(payload);
        }

        public void SendKeyDown(ushort vk, ushort scan)
        {
            if (!CanSendKeyboard || vk == 0x5B || vk == 0x5C) return;
            byte[] payload = new byte[5];
            payload[0] = 0x05;
            Array.Copy(BitConverter.GetBytes(vk), 0, payload, 1, 2);
            Array.Copy(BitConverter.GetBytes(scan), 0, payload, 3, 2);
            SendInputEvent(payload);
        }

        public void SendKeyUp(ushort vk, ushort scan)
        {
            if (!CanSendKeyboard || vk == 0x5B || vk == 0x5C) return;
            byte[] payload = new byte[5];
            payload[0] = 0x06;
            Array.Copy(BitConverter.GetBytes(vk), 0, payload, 1, 2);
            Array.Copy(BitConverter.GetBytes(scan), 0, payload, 3, 2);
            SendInputEvent(payload);
        }

        public void ReleaseAllKeys()
        {
            if (!CanSendKeyboard) return;
            ushort[] keys = new ushort[] { 0x10, 0x11, 0x12, 0x20, 0x1B, 0x25, 0x26, 0x27, 0x28, 0x57, 0x41, 0x53, 0x44 };
            foreach (var vk in keys)
            {
                byte[] payload = new byte[5];
                payload[0] = 0x06;
                Array.Copy(BitConverter.GetBytes(vk), 0, payload, 1, 2);
                SendInputEvent(payload);
            }
        }

        public void SendGamepadState(ushort buttons, short axisLX, short axisLY, short axisRX, short axisRY, byte trigL, byte trigR)
        {
            if (!CanSendGamepad) return;
            byte[] payload = new byte[13];
            payload[0] = 0x07;
            Array.Copy(BitConverter.GetBytes(buttons), 0, payload, 1, 2);
            Array.Copy(BitConverter.GetBytes(axisLX), 0, payload, 3, 2);
            Array.Copy(BitConverter.GetBytes(axisLY), 0, payload, 5, 2);
            Array.Copy(BitConverter.GetBytes(axisRX), 0, payload, 7, 2);
            Array.Copy(BitConverter.GetBytes(axisRY), 0, payload, 9, 2);
            payload[11] = trigL;
            payload[12] = trigR;
            SendInputEvent(payload);
        }

        public void SendReverseFrame(byte[] jpegBytes)
        {
            if (!_isConnected || jpegBytes == null || jpegBytes.Length == 0) return;
            try
            {
                lock (_stateLock)
                {
                    if (_client != null && _client.Connected)
                    {
                        byte[] header = new byte[5];
                        header[0] = 0x01;
                        Array.Copy(BitConverter.GetBytes(jpegBytes.Length), 0, header, 1, 4);

                        var stream = _client.GetStream();
                        stream.Write(header, 0, 5);
                        stream.Write(jpegBytes, 0, jpegBytes.Length);
                        stream.Flush();
                    }
                }
            }
            catch { }
        }

        public void Disconnect()
        {
            _isConnecting = false;
            bool wasConnected = _isConnected;
            _isConnected = false;
            CanSendMouse = false;
            CanSendKeyboard = false;
            CanSendGamepad = false;

            StopInputThread();

            if (_reverseListenPort > 0)
            {
                StreamHost.TryRemoveUpnpPortMapping(_reverseListenPort);
                _reverseListenPort = 0;
            }

            if (_beaconUdp != null)
            {
                try { _beaconUdp.Close(); } catch { }
                _beaconUdp = null;
            }

            lock (_inFlightIps) { _inFlightIps.Clear(); }

            if (_reverseListener != null)
            {
                try { _reverseListener.Stop(); } catch { }
                _reverseListener = null;
            }

            if (_recvThread != null)
            {
                try
                {
                    if (_recvThread.IsAlive && _recvThread != Thread.CurrentThread)
                    {
                        _recvThread.Join(300);
                    }
                }
                catch { }
                _recvThread = null;
            }

            if (_ctrlMqtt != null)
            {
                try { _ctrlMqtt.Dispose(); } catch { }
                _ctrlMqtt = null;
            }

            if (_videoMqtt != null)
            {
                try { _videoMqtt.Dispose(); } catch { }
                _videoMqtt = null;
            }

            lock (_stateLock)
            {
                if (_client != null)
                {
                    try { _client.Close(); } catch { }
                    _client = null;
                }
            }

            if (wasConnected && Disconnected != null)
            {
                try { Disconnected(); } catch { }
            }
        }

        public void Dispose()
        {
            Disconnect();
        }
    }
    #endregion

    #region Screen Picker Modal (Discord Style)
    public class ScreenPickerModal : Window
    {
        public WindowCaptureItem SelectedSource { get; private set; }
        public int SelectedFps { get; private set; }
        public long SelectedQuality { get; private set; }
        public int SelectedMaxDimension { get; private set; }

        private WrapPanel _wpScreens;
        private WrapPanel _wpWindows;
        private ScrollViewer _svContent;
        private Border _tabScreens;
        private Border _tabWindows;
        private TextBlock _lblTabScreens;
        private TextBlock _lblTabWindows;
        private string _activeTab = "screens";

        private List<WindowCaptureItem> _sources = new List<WindowCaptureItem>();
        private Border _selectedCardBorder = null;
        private ComboBox _cbQuality;
        private Button _btnGoLive;

        public ScreenPickerModal()
        {
            SelectedFps = 30;
            SelectedQuality = 75L;
            SelectedMaxDimension = 1920;

            Title = "Share Your Screen";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = 740;
            Height = 520;
            MinWidth = 660;
            MinHeight = 440;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);

            BuildUI();
            RefreshSources();
        }

        private void BuildUI()
        {
            var rootBorder = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Color.FromArgb(255, 10, 13, 20)),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(200, 168, 85, 247), Color.FromArgb(190, 0, 229, 255)),
                BorderThickness = new Thickness(1.4),
                Margin = new Thickness(10),
                ClipToBounds = true,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 32,
                    ShadowDepth = 4,
                    Opacity = 0.85,
                    Color = Colors.Black
                }
            };

            var rootLayerGrid = new Grid();

            // Background subtle wave pattern
            var waveBg = new Border
            {
                Background = UIStyles.CreateWavePatternBrush(),
                IsHitTestVisible = false,
                Opacity = 0.16
            };
            rootLayerGrid.Children.Add(waveBg);

            var mainGrid = new Grid { Margin = new Thickness(16, 12, 16, 14) };
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Tabs
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Content
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer Actions

            // 1. Header
            var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var spTitle = new StackPanel();
            var tbTitle = new TextBlock
            {
                Text = "📺  Share Your Screen",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 16
            };
            var tbSub = new TextBlock
            {
                Text = "Select an entire screen or an application window to stream live to friends",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205)),
                FontSize = 11,
                Margin = new Thickness(0, 2, 0, 0)
            };
            spTitle.Children.Add(tbTitle);
            spTitle.Children.Add(tbSub);
            headerGrid.Children.Add(spTitle);
            Grid.SetColumn(spTitle, 0);

            var btnClose = new Button
            {
                Content = UIStyles.CreateCloseIcon(Brushes.White, 11),
                Width = 28,
                Height = 28,
                ToolTip = "Close",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 255, 255, 255), Color.FromArgb(180, 235, 75, 75), Color.FromArgb(220, 235, 75, 75), Colors.White, 14)
            };
            btnClose.Click += (s, e) => { DialogResult = false; Close(); };
            UIStyles.AttachHoverGlow(btnClose, Color.FromRgb(239, 68, 68), 6, 16, 0.4, 0.9);
            headerGrid.Children.Add(btnClose);
            Grid.SetColumn(btnClose, 1);

            mainGrid.Children.Add(headerGrid);
            Grid.SetRow(headerGrid, 0);

            // 2. Segmented Tabs
            var tabContainer = new Border
            {
                Height = 36,
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(200, 16, 20, 30)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 60, 80, 120)),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 0, 10)
            };

            var spTabs = new StackPanel { Orientation = Orientation.Horizontal };

            _tabScreens = new Border
            {
                CornerRadius = new CornerRadius(15),
                Background = new SolidColorBrush(Color.FromArgb(90, 0, 180, 216)),
                Padding = new Thickness(16, 0, 16, 0),
                Cursor = Cursors.Hand
            };
            _lblTabScreens = new TextBlock
            {
                Text = "🖥  Screens",
                Foreground = Brushes.White,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _tabScreens.Child = _lblTabScreens;
            _tabScreens.MouseLeftButtonDown += (s, e) => SwitchTab("screens");

            _tabWindows = new Border
            {
                CornerRadius = new CornerRadius(15),
                Background = Brushes.Transparent,
                Padding = new Thickness(16, 0, 16, 0),
                Cursor = Cursors.Hand
            };
            _lblTabWindows = new TextBlock
            {
                Text = "🪟  Applications",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205)),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _tabWindows.Child = _lblTabWindows;
            _tabWindows.MouseLeftButtonDown += (s, e) => SwitchTab("windows");

            spTabs.Children.Add(_tabScreens);
            spTabs.Children.Add(_tabWindows);
            tabContainer.Child = spTabs;

            mainGrid.Children.Add(tabContainer);
            Grid.SetRow(tabContainer, 1);

            // 3. Content ScrollViewer with Card Grids
            _svContent = new ScrollViewer
            {
                Style = UIStyles.CreateModernScrollViewerStyle(),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 0, 0, 10)
            };

            var contentGrid = new Grid();
            _wpScreens = new WrapPanel { Orientation = Orientation.Horizontal };
            _wpWindows = new WrapPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };

            contentGrid.Children.Add(_wpScreens);
            contentGrid.Children.Add(_wpWindows);
            _svContent.Content = contentGrid;

            mainGrid.Children.Add(_svContent);
            Grid.SetRow(_svContent, 2);

            // 4. Footer Actions
            var footerGrid = new Grid();
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var spQuality = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var lblStreamQual = new TextBlock
            {
                Text = "Stream Quality: ",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205)),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            _cbQuality = new ComboBox
            {
                Width = 156,
                Height = 28,
                FontSize = 11,
                Style = UIStyles.CreatePillComboBoxStyle(14),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _cbQuality.Items.Add("720p @ 30 FPS");
            _cbQuality.Items.Add("1080p @ 30 FPS");
            _cbQuality.Items.Add("1080p @ 60 FPS");
            _cbQuality.Items.Add("1440p @ 60 FPS (2K)");
            _cbQuality.Items.Add("4K @ 60 FPS (Ultra)");
            _cbQuality.SelectedIndex = 1; // Default 1080p 30 FPS

            var btnRefresh = new Button
            {
                Content = "🔄 Refresh",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(10, 0, 0, 0),
                FontSize = 11,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(100, 255, 255, 255), Colors.White, 14)
            };
            btnRefresh.Click += (s, e) => RefreshSources();
            UIStyles.AttachHoverGlow(btnRefresh, Color.FromArgb(150, 255, 255, 255), 4, 12, 0.4, 0.8);

            spQuality.Children.Add(lblStreamQual);
            spQuality.Children.Add(_cbQuality);
            spQuality.Children.Add(btnRefresh);
            footerGrid.Children.Add(spQuality);
            Grid.SetColumn(spQuality, 0);

            var spActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

            var btnCancel = new Button
            {
                Content = "Cancel",
                Width = 80,
                Height = 32,
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 11.5,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(100, 255, 255, 255), Colors.White, 16)
            };
            btnCancel.Click += (s, e) => { DialogResult = false; Close(); };
            UIStyles.AttachHoverGlow(btnCancel, Color.FromArgb(160, 255, 255, 255), 4, 14, 0.3, 0.8);

            _btnGoLive = new Button
            {
                Content = "🚀  Go Live",
                Width = 110,
                Height = 32,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                IsEnabled = false,
                Style = UIStyles.CreateGradientButtonStyle(
                    new SolidColorBrush(Color.FromArgb(200, 0, 180, 216)),
                    new SolidColorBrush(Color.FromArgb(240, 0, 220, 255)),
                    new SolidColorBrush(Color.FromArgb(255, 0, 220, 255)),
                    Colors.White, 16),
                Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(0, 229, 255),
                    BlurRadius = 18,
                    ShadowDepth = 0,
                    Opacity = 0.85
                }
            };
            _btnGoLive.Click += (s, e) => ConfirmSelection();
            UIStyles.AttachHoverGlow(_btnGoLive, Color.FromRgb(0, 229, 255), 8, 24, 0.6, 1.0);

            spActions.Children.Add(btnCancel);
            spActions.Children.Add(_btnGoLive);
            footerGrid.Children.Add(spActions);
            Grid.SetColumn(spActions, 2);

            mainGrid.Children.Add(footerGrid);
            Grid.SetRow(footerGrid, 3);

            rootLayerGrid.Children.Add(mainGrid);
            rootBorder.Child = rootLayerGrid;
            Content = rootBorder;

            MouseDown += (s, e) =>
            {
                if (e.ChangedButton == MouseButton.Left) DragMove();
            };
        }

        private void SwitchTab(string tab)
        {
            _activeTab = tab;
            if (tab == "screens")
            {
                _tabScreens.Background = new SolidColorBrush(Color.FromArgb(90, 0, 180, 216));
                _lblTabScreens.Foreground = Brushes.White;
                _lblTabScreens.FontWeight = FontWeights.Bold;

                _tabWindows.Background = Brushes.Transparent;
                _lblTabWindows.Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205));
                _lblTabWindows.FontWeight = FontWeights.SemiBold;

                _wpScreens.Visibility = Visibility.Visible;
                _wpWindows.Visibility = Visibility.Collapsed;
            }
            else
            {
                _tabWindows.Background = new SolidColorBrush(Color.FromArgb(90, 168, 85, 247));
                _lblTabWindows.Foreground = Brushes.White;
                _lblTabWindows.FontWeight = FontWeights.Bold;

                _tabScreens.Background = Brushes.Transparent;
                _lblTabScreens.Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205));
                _lblTabScreens.FontWeight = FontWeights.SemiBold;

                _wpWindows.Visibility = Visibility.Visible;
                _wpScreens.Visibility = Visibility.Collapsed;
            }
        }

        public void RefreshSources()
        {
            _wpScreens.Children.Clear();
            _wpWindows.Children.Clear();
            _selectedCardBorder = null;
            SelectedSource = null;
            if (_btnGoLive != null) _btnGoLive.IsEnabled = false;

            ThreadPool.QueueUserWorkItem(delegate
            {
                var sources = WindowCaptureHelper.GetCaptureSources();
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _sources = sources;
                    foreach (var src in _sources)
                    {
                        var card = CreateSourceCard(src);
                        if (src.IsScreen) _wpScreens.Children.Add(card);
                        else _wpWindows.Children.Add(card);
                    }

                    // Select first screen by default if available
                    if (_wpScreens.Children.Count > 0)
                    {
                        var firstCard = _wpScreens.Children[0] as Border;
                        if (firstCard != null && _sources.Count > 0)
                        {
                            SelectCard(firstCard, _sources[0]);
                        }
                    }
                }));
            });
        }

        private UIElement CreateSourceCard(WindowCaptureItem src)
        {
            var cardBorder = new Border
            {
                Width = 210,
                Height = 150,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(240, 18, 22, 32)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 60, 80, 110)),
                BorderThickness = new Thickness(1.4),
                Margin = new Thickness(6),
                Padding = new Thickness(6),
                Cursor = Cursors.Hand,
                ClipToBounds = true,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };

            var scale = new ScaleTransform(1.0, 1.0);
            cardBorder.RenderTransform = scale;

            var cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(100) }); // Thumbnail
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Info

            // Thumbnail container
            var thumbBorder = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(200, 10, 12, 18)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };

            var imgThumb = new Image
            {
                Source = src.ThumbnailPreview,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            thumbBorder.Child = imgThumb;
            cardGrid.Children.Add(thumbBorder);
            Grid.SetRow(thumbBorder, 0);

            // Title and Icon
            var spInfo = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 6, 2, 0)
            };

            if (src.AppIcon != null)
            {
                var imgIcon = new Image
                {
                    Source = src.AppIcon,
                    Width = 16,
                    Height = 16,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                spInfo.Children.Add(imgIcon);
            }
            else
            {
                var tbTv = new TextBlock
                {
                    Text = src.IsScreen ? "🖥" : "🪟",
                    FontSize = 13,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                spInfo.Children.Add(tbTv);
            }

            var tbTitle = new TextBlock
            {
                Text = src.Title,
                Foreground = Brushes.White,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 160,
                VerticalAlignment = VerticalAlignment.Center
            };
            spInfo.Children.Add(tbTitle);

            cardGrid.Children.Add(spInfo);
            Grid.SetRow(spInfo, 1);

            cardBorder.Child = cardGrid;

            // Hover animations
            cardBorder.MouseEnter += (s, e) =>
            {
                if (cardBorder != _selectedCardBorder)
                {
                    cardBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(200, 0, 229, 255));
                    cardBorder.BorderThickness = new Thickness(1.8);
                }
                var anim = new DoubleAnimation(1.03, TimeSpan.FromMilliseconds(120));
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            };

            cardBorder.MouseLeave += (s, e) =>
            {
                if (cardBorder != _selectedCardBorder)
                {
                    cardBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(90, 60, 80, 110));
                    cardBorder.BorderThickness = new Thickness(1.4);
                }
                var anim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150));
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            };

            cardBorder.MouseLeftButtonDown += (s, e) =>
            {
                SelectCard(cardBorder, src);
                if (e.ClickCount == 2)
                {
                    ConfirmSelection();
                }
            };

            return cardBorder;
        }

        private void SelectCard(Border card, WindowCaptureItem src)
        {
            if (_selectedCardBorder != null)
            {
                _selectedCardBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(90, 60, 80, 110));
                _selectedCardBorder.BorderThickness = new Thickness(1.4);
                _selectedCardBorder.Effect = null;
            }

            _selectedCardBorder = card;
            SelectedSource = src;

            if (_selectedCardBorder != null)
            {
                _selectedCardBorder.BorderBrush = UIStyles.CreateBorderGradient(Color.FromRgb(0, 229, 255), Color.FromRgb(168, 85, 247));
                _selectedCardBorder.BorderThickness = new Thickness(2.2);
                _selectedCardBorder.Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(0, 229, 255),
                    BlurRadius = 18,
                    ShadowDepth = 0,
                    Opacity = 0.85
                };
            }

            if (_btnGoLive != null) _btnGoLive.IsEnabled = (SelectedSource != null);
        }

        private void ConfirmSelection()
        {
            if (SelectedSource == null) return;

            if (_cbQuality != null)
            {
                if (_cbQuality.SelectedIndex == 0) { SelectedFps = 30; SelectedQuality = 80L; SelectedMaxDimension = 1280; }
                else if (_cbQuality.SelectedIndex == 1) { SelectedFps = 30; SelectedQuality = 85L; SelectedMaxDimension = 1920; }
                else if (_cbQuality.SelectedIndex == 2) { SelectedFps = 60; SelectedQuality = 85L; SelectedMaxDimension = 1920; }
                else if (_cbQuality.SelectedIndex == 3) { SelectedFps = 60; SelectedQuality = 88L; SelectedMaxDimension = 2560; }
                else if (_cbQuality.SelectedIndex == 4) { SelectedFps = 60; SelectedQuality = 90L; SelectedMaxDimension = 0; }
            }

            DialogResult = true;
            Close();
        }
    }
    #endregion

    #region Main WPF Window
    public class MainWindow : Window
    {
        private readonly SettingsService _settingsService;
        private string _currentMode = "download";
        private readonly List<string> _initialFiles;

        private Process _activeUploadProcess;
        private Process _activeDownloadProcess;
        private readonly object _processLock = new object();
        private volatile bool _isUploadCancelled = false;
        private volatile bool _isDownloadCancelled = false;
        private int _downloadSessionId = 0;
        private volatile bool _uploadTransferActive = false;
        private volatile bool _downloadTransferActive = false;
        private volatile bool _senderNudgeRestart = false;
        private volatile bool _receiverNudgeRestart = false;
        private TransferSignalService _uploadSignalService;
        private TransferSignalService _downloadSignalService;
        private string _activeUploadCode = null;
        private string _peerUploadCrocVersion = null;
        private volatile bool _peerUploadNeedsHttps = false;
        private string _activeUploadRelay = null;
        private string _activeUploadStoreToken = null;
        private readonly Dictionary<string, string> _lastStoreTokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private string _peerDownloadCrocVersion = null;
        private string _peerDownloadRelay = null;
        private string _peerDownloadStoreToken = null;

        private Border _rootBorder;
        private TextBlock _lblTitle;
        private Button _btnAppUpdate;
        private AppUpdateInfo _pendingAppUpdate;
        private Button _btnSwitchMode;
        private Button _btnSettings;
        private Button _btnMin;
        private Button _btnMax;
        private Button _btnClose;

        private Grid _viewContainer;

        // Upload View Controls
        private Grid _uploadGrid;
        private Button _btnSendFile;
        private StackPanel _spUploadQueue;
        private Border _borderUploadThumb;
        private Image _imgUploadFileThumb;
        private Border _queueDropContainer;
        private ScaleTransform _queueDropScale;
        private Button _btnMergeUpload;
        private TextBlock _lblQueueHeader;
        private QueueItemModel _currentActiveUploadItem = null;
        private readonly List<string> _activeUploadPaths = new List<string>();
        private readonly List<string> _originalActiveUploadPaths = new List<string>();
        private int _uploadSessionId = 0;
        private TextBlock _lblUploadFileName;
        private Button _btnCompressToggle;
        private Button _btnCopyUploadCode;
        private volatile bool _isCompressingUpload = false;
        private volatile bool _compressRequestedMidUpload = false;
        private long _lastUploadUiTickMs = 0;
        private long _lastDownloadUiTickMs = 0;
        private string _activeDownloadRelay = "";
        private string _lastDownloadCode = null;
        private TransferSessionTrace _activeUploadTrace = null;
        private TransferSessionTrace _activeDownloadTrace = null;
        private TextBlock _lblDownloadPlaceholder;
        private TextBlock _lblUploadFileSize;
        private TextBox _txtUploadPath;
        private Button _btnClearUpload;
        private Border _pbUploadTrack;
        private Border _pbUploadFill;
        private TextBlock _lblUploadETA;
        private TextBlock _lblUploadPercent;
        private TextBlock _lblUploadSpeed;

        // Animated Success Indicators
        private Border _uploadSuccessCard;
        private ScaleTransform _uploadSuccessScale;
        private TextBlock _lblUploadSuccessText;

        private Border _downloadSuccessCard;
        private ScaleTransform _downloadSuccessScale;
        private TextBlock _lblDownloadSuccessText;

        // Upload Chat Controls
        private TextBlock _lblUploadChatStatus;
        private StackPanel _spUploadChatMessages;
        private ScrollViewer _svUploadChat;
        private TextBox _txtUploadChatInput;
        private Button _btnUploadSendChat;

        // Download View Controls
        private Grid _downloadGrid;
        private StackPanel _spDownloadHistory;
        private Button _btnClearHistory;
        private Canvas _orbitCanvas;
        private TextBox _txtDownloadCode;
        private Button _btnStartDownload;
        private Border _pbDownloadTrack;
        private Border _pbDownloadFill;
        private TextBlock _lblDownloadPercent;
        private TextBlock _lblDownloadSpeed;
        private TextBlock _lblDownloadETA;

        // Title Bar Status Badge Controls
        private Border _statusPillBorder;
        private Ellipse _statusDot;
        private TextBlock _lblTitleStatus;
        private TextBlock _lblStatusSignal;

        private static readonly Color[] _satelliteAccentColors = new Color[]
        {
            Color.FromRgb(168, 85, 247), // Neon Violet (M)
            Color.FromRgb(0, 229, 255),  // Electric Cyan (A)
            Color.FromRgb(251, 146, 60), // Sunset Amber (R)
            Color.FromRgb(244, 114, 182),// Rose Magenta (K)
            Color.FromRgb(56, 189, 248), // Sky Blue (S)
            Color.FromRgb(74, 222, 128)  // Emerald Green
        };

        // Download Chat Controls
        private TextBlock _lblDownloadChatStatus;
        private StackPanel _spDownloadChatMessages;
        private ScrollViewer _svDownloadChat;
        private TextBox _txtDownloadChatInput;
        private Button _btnDownloadSendChat;

        private int _uploadPercent = 0;
        private int _downloadPercent = 0;

        // Chat Service
        private TransferChatService _chatService;

        // Timers & Working State
        private DispatcherTimer _dotTimer;
        private DispatcherTimer _statusClearTimer;
        private DispatcherTimer _downloadDebounceTimer;
        private string _statusBaseText = "";
        private int _dotCount = 0;
        private bool _isUploadWorking = false;
        private bool _isDownloadWorking = false;
        private string _activeDownloadCode = null;
        private readonly string _localSessionInstanceId = Guid.NewGuid().ToString("N");

        private readonly string _explicitDownloadDir;

        // Stream Engine & UI Controls
        private StreamHost _streamHost;
        private StreamViewer _streamViewer;
        private string _previousMode = "download";
        private string _initialStreamTargetCode = null;
        private Button _btnStream;

        private Grid _streamGrid;
        private Border _borderOutgoingPreview;
        private Image _imgOutgoingPreview;
        private TextBlock _lblOutgoingTitle;
        private Button _btnShareScreen;
        private Button _btnStopShare;

        private Image _imgStreamPlayer;
        private Grid _streamStandbyOverlay;
        private Border _playerOverlayControls;
        private TextBlock _lblStreamStatus;
        private TextBlock _lblStreamMetrics;
        private Button _btnFullscreen;
        private Button _btnPopout;
        private Button _btnDisconnectStream;
        private TextBox _txtStreamTargetCode;
        private Button _btnStreamWatchCode;
        private UniformGrid _ugStreamStandbyFriends;
        private StackPanel _spStreamSidebarFriends;
        private bool _isWatchingSelfStream = false;
        private DateTime _lastThumbPreviewUpdate = DateTime.MinValue;
        private volatile BitmapSource _latestViewerFrame = null;
        private int _renderDispatchPending = 0;
        private volatile BitmapSource _latestLocalFrame = null;
        private int _localRenderDispatchPending = 0;
        private Image _imgPopoutPlayer = null;

        // Remote Control UI Controls
        private Border _borderHostRemoteDock;
        private StackPanel _spHostRemoteControls;
        private Button _btnPermMouse;
        private Button _btnPermKeyboard;
        private Button _btnPermGamepad;
        private Button _btnPanicRevoke;
        private Button _btnViewerReqControl;
        private Border _borderViewerControlBadge;
        private TextBlock _lblViewerControlBadge;
        private Border _consentPromptCard;
        private TextBlock _lblConsentPromptText;
        private Action<bool> _pendingConsentCallback;

        // Stream Chat Controls
        private TextBlock _lblStreamChatStatus;
        private StackPanel _spStreamChatMessages;
        private ScrollViewer _svStreamChat;
        private TextBox _txtStreamChatInput;
        private Button _btnStreamSendChat;

        private Window _popoutWindow = null;
        private StreamFullscreenWindow _fullscreenWindow = null;

        private readonly List<QueueItemModel> _uploadQueue = new List<QueueItemModel>();
        private readonly List<string> _tempFilesToDelete = new List<string>();

        public MainWindow(string startMode, List<string> initialFiles, string explicitDownloadDir = null, string initialStreamTargetCode = null)
        {
            _settingsService = new SettingsService();
            _initialFiles = initialFiles ?? new List<string>();
            _currentMode = startMode ?? "download";
            _explicitDownloadDir = explicitDownloadDir;
            _initialStreamTargetCode = initialStreamTargetCode;

            _streamHost = new StreamHost();
            _streamHost.StatusChanged += OnStreamHostStatusChanged;
            _streamHost.LocalFrameCaptured += OnLocalFrameCaptured;
            _streamHost.ReverseFrameReceived += OnReverseFrameReceived;
            _streamHost.ControlRequested += OnStreamControlRequested;
            _streamHost.PermissionsChanged += OnStreamHostPermissionsChanged;
            _streamHost.RequireConsent = true;
            _streamHost.AllowMouse = false;
            _streamHost.AllowKeyboard = false;
            _streamHost.AllowGamepad = false;

            _streamViewer = new StreamViewer();
            _streamViewer.LocalHost = _streamHost;
            _streamViewer.FrameReceived += OnStreamViewerFrameReceived;
            _streamViewer.StatusChanged += OnStreamViewerStatusChanged;
            _streamViewer.Connected += OnStreamViewerConnected;
            _streamViewer.Disconnected += OnStreamViewerDisconnected;
            _streamViewer.PermissionsUpdated += OnStreamViewerPermissionsUpdated;
            _streamViewer.ControlRevoked += OnStreamViewerControlRevoked;

            PreviewKeyDown += MainWindow_PreviewKeyDown;
            PreviewKeyUp += MainWindow_PreviewKeyUp;

            _chatService = new TransferChatService();
            _chatService.MessageReceived += OnChatMessageReceived;
            _chatService.StatusChanged += OnChatStatusChanged;

            _uploadSignalService = new TransferSignalService();
            _uploadSignalService.SignalReceived += OnUploadSignalReceived;
            _uploadSignalService.Connected += delegate
            {
                var tr = _activeUploadTrace;
                if (tr != null) tr.MarkSignalConnected();
            };
            _downloadSignalService = new TransferSignalService();
            _downloadSignalService.SignalReceived += OnDownloadSignalReceived;
            _downloadSignalService.Connected += delegate
            {
                var tr = _activeDownloadTrace;
                if (tr != null) tr.MarkSignalConnected();
            };
            CrocInstallerService.CrocUpdated += OnCrocEngineUpdated;

            Title = "iMShare";
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = 980;
            Height = 640;
            MinWidth = 880;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);

            SourceInitialized += (s, e) =>
            {
                var handle = new WindowInteropHelper(this).Handle;
                var source = HwndSource.FromHwnd(handle);
                if (source != null)
                {
                    source.AddHook(WindowProc);
                }
            };

            BuildModernWpfUI();

            _dotTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
            _dotTimer.Tick += DotTimer_Tick;

            _statusClearTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _statusClearTimer.Tick += StatusClearTimer_Tick;

            _downloadDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _downloadDebounceTimer.Tick += DownloadDebounceTimer_Tick;

            StateChanged += (s, e) =>
            {
                OnWindowStateChanged();
            };

            Loaded += (s, e) =>
            {
                if (_settingsService.IsFirstRun)
                {
                    ShowFirstLaunchCodeDialog();
                }
            };

            Closing += (s, e) =>
            {
                try
                {
                    if (_streamHost != null) _streamHost.Stop();
                    if (_streamViewer != null) _streamViewer.Disconnect();
                    if (_popoutWindow != null) _popoutWindow.Close();
                }
                catch { }
            };

            CrocInstallerService.AutoCheckAndUpdateOnLaunchSilentAsync();

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var pool = CrocProcessManager.DiscoverPublicRelays();
                    CrocProcessManager.ProbeReachableRelays(pool, 1200);
                }
                catch { }
            });

            AppUpdaterService.CheckForUpdateAsync(info =>
            {
                if (info != null && info.IsUpdateAvailable)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try
                        {
                            _pendingAppUpdate = info;
                            if (_btnAppUpdate != null)
                            {
                                _btnAppUpdate.Content = "⬆ Update " + info.Tag;
                                _btnAppUpdate.ToolTip = "Update iMShare to " + info.Tag + " and relaunch";
                                _btnAppUpdate.Visibility = Visibility.Visible;
                            }
                        }
                        catch { }
                    }));
                }
            });

            SwitchMode(_currentMode);

            if (_initialFiles.Count > 0)
            {
                AddPathsToUploadQueue(_initialFiles);
            }
        }

        private void BuildModernWpfUI()
        {
            _rootBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(252, 17, 19, 24)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(44, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(12),
                ClipToBounds = true,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 28,
                    ShadowDepth = 4,
                    Opacity = 0.65,
                    Color = Colors.Black
                }
            };

            // Main Grid layered with background ambient glows
            Grid rootLayerGrid = new Grid();

            // Background Ambient Glows: Soft Mica-inspired subtle accents
            Grid glowGrid = new Grid { IsHitTestVisible = false };
            
            var purpleGlow = new Ellipse
            {
                Width = 380,
                Height = 280,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(-60, 0, 0, -60),
                Fill = new RadialGradientBrush(Color.FromArgb(42, 138, 92, 246), Color.FromArgb(0, 138, 92, 246)),
                Effect = new BlurEffect { Radius = 75 },
                Opacity = 0.45
            };

            var tealGlow = new Ellipse
            {
                Width = 400,
                Height = 300,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -70, -70),
                Fill = new RadialGradientBrush(Color.FromArgb(36, 0, 210, 245), Color.FromArgb(0, 0, 210, 245)),
                Effect = new BlurEffect { Radius = 85 },
                Opacity = 0.40
            };

            glowGrid.Children.Add(purpleGlow);
            glowGrid.Children.Add(tealGlow);
            rootLayerGrid.Children.Add(glowGrid);

            // Subtle whole-app wave background pattern
            Border appWaveBg = new Border
            {
                Background = UIStyles.CreateWavePatternBrush(),
                IsHitTestVisible = false,
                Opacity = 0.06
            };
            rootLayerGrid.Children.Add(appWaveBg);

            Grid mainGrid = new Grid();
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Title Bar
            Grid titleBar = new Grid { Background = Brushes.Transparent, Margin = new Thickness(16, 6, 16, 0) };
            titleBar.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2)
                {
                    ToggleMaximize();
                }
                else if (e.ButtonState == MouseButtonState.Pressed)
                {
                    if (WindowState == WindowState.Maximized)
                    {
                        var mousePos = PointToScreen(e.GetPosition(this));
                        WindowState = WindowState.Normal;
                        Left = mousePos.X - (Width / 2);
                        Top = mousePos.Y - 20;
                    }
                    DragMove();
                }
            };

            StackPanel spTitleLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbTitleBold = new TextBlock
            {
                Text = "iMShare",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 14.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            TextBlock tbTitleSep = new TextBlock
            {
                Text = " | ",
                Foreground = new SolidColorBrush(Color.FromArgb(180, 160, 175, 200)),
                FontWeight = FontWeights.Normal,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblTitle = new TextBlock
            {
                Text = "Download",
                Foreground = new SolidColorBrush(Color.FromArgb(245, 240, 245, 255)),
                FontWeight = FontWeights.SemiBold,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center
            };
            Border versionBadge = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(55, 0, 229, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(110, 0, 229, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(8, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            versionBadge.Child = new TextBlock
            {
                Text = AppUpdaterService.CurrentVersion,
                Foreground = new SolidColorBrush(Color.FromRgb(125, 235, 255)),
                FontSize = 9.5,
                FontWeight = FontWeights.Bold
            };
            spTitleLeft.Children.Add(tbTitleBold);
            spTitleLeft.Children.Add(tbTitleSep);
            spTitleLeft.Children.Add(_lblTitle);
            spTitleLeft.Children.Add(versionBadge);

            var spGitHubBtn = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            spGitHubBtn.Children.Add(UIStyles.CreateGitHubIcon(Brushes.White, 12));
            spGitHubBtn.Children.Add(new TextBlock
            {
                Text = "GitHub",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            Button btnGitHub = new Button
            {
                Content = spGitHubBtn,
                Height = 24,
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(8, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Open GitHub Repo (iMAboud/iMShare-Beta)",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 168, 85, 247), Color.FromArgb(80, 168, 85, 247), Color.FromArgb(115, 168, 85, 247), Colors.White, 12)
            };
            btnGitHub.Click += (s, e) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo("https://github.com/iMAboud/iMShare-Beta") { UseShellExecute = true });
                }
                catch { }
            };
            UIStyles.AttachHoverGlow(btnGitHub, Color.FromRgb(168, 85, 247), 6, 16, 0.35, 0.9);
            spTitleLeft.Children.Add(btnGitHub);

            titleBar.Children.Add(spTitleLeft);

            // Title bar Action buttons & Status Pill
            StackPanel spTitleBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            _btnAppUpdate = new Button
            {
                Content = "⬆ Update",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Visibility = Visibility.Collapsed,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(55, 34, 197, 94), Color.FromArgb(95, 34, 197, 94), Color.FromArgb(140, 34, 197, 94), Color.FromRgb(74, 222, 128), 14)
            };
            _btnAppUpdate.Click += (s, e) =>
            {
                if (_pendingAppUpdate == null) return;
                _btnAppUpdate.IsEnabled = false;
                _btnAppUpdate.Content = "Updating...";
                AppUpdaterService.DownloadAndApplyUpdateAsync(
                    _pendingAppUpdate,
                    statusMsg => { Dispatcher.BeginInvoke(new Action(delegate { if (_btnAppUpdate != null) _btnAppUpdate.Content = statusMsg; })); },
                    pct => { Dispatcher.BeginInvoke(new Action(delegate { if (_btnAppUpdate != null) _btnAppUpdate.Content = string.Format("Updating {0}%", pct); })); },
                    CleanupBeforeSelfUpdate,
                    errMsg =>
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (_btnAppUpdate != null)
                            {
                                _btnAppUpdate.IsEnabled = true;
                                _btnAppUpdate.Content = "⬆ Retry " + _pendingAppUpdate.Tag;
                                _btnAppUpdate.ToolTip = "Update failed: " + errMsg;
                            }
                        }));
                    }
                );
            };
            UIStyles.AttachHoverGlow(_btnAppUpdate, Color.FromRgb(74, 222, 128), 8, 18, 0.5, 0.95);

            // Status Badge Pill: ● Ready  ılı
            _statusPillBorder = new Border
            {
                Height = 28,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(220, 26, 29, 38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 0, 12, 0),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            StackPanel spStatusPill = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _statusDot = new Ellipse
            {
                Width = 7.5,
                Height = 7.5,
                Fill = new SolidColorBrush(Color.FromRgb(74, 222, 128)),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            _lblTitleStatus = new TextBlock
            {
                Text = "Ready",
                Foreground = Brushes.White,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };

            _lblStatusSignal = new TextBlock
            {
                Text = "ılı",
                Foreground = new SolidColorBrush(Color.FromArgb(200, 160, 175, 205)),
                FontSize = 11,
                FontWeight = FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };

            spStatusPill.Children.Add(_statusDot);
            spStatusPill.Children.Add(_lblTitleStatus);
            spStatusPill.Children.Add(_lblStatusSignal);
            _statusPillBorder.Child = spStatusPill;

            _btnSwitchMode = new Button
            {
                Content = "⇄  Upload",
                Width = 92,
                Height = 28,
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11.5,
                Style = UIStyles.CreateGradientButtonStyle(
                    new SolidColorBrush(Color.FromArgb(70, 0, 180, 216)),
                    new SolidColorBrush(Color.FromArgb(110, 0, 180, 216)),
                    new SolidColorBrush(Color.FromArgb(150, 0, 180, 216)),
                    Color.FromRgb(0, 235, 255), 8),
                Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(0, 229, 255),
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Opacity = 0.40
                }
            };
            _btnSwitchMode.Click += (s, e) =>
            {
                string nextMode = _currentMode == "upload" ? "download" : "upload";
                AppLogger.Log("Switch Mode button clicked -> " + nextMode);
                SwitchMode(nextMode);
            };

            _btnStream = new Button
            {
                Content = UIStyles.CreateTvIcon(Brushes.White, 14),
                Width = 34,
                Height = 30,
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = "Screen Share & Watch",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 255, 255, 255), Color.FromArgb(75, 255, 255, 255), Color.FromArgb(100, 255, 255, 255), Colors.White, 15)
            };
            _btnStream.Click += (s, e) =>
            {
                if (_currentMode != "stream")
                {
                    _previousMode = _currentMode;
                    SwitchMode("stream");
                }
                else
                {
                    SwitchMode(_previousMode ?? "download");
                }
            };
            UIStyles.AttachHoverGlow(_btnStream, Color.FromRgb(168, 85, 247), 6, 18, 0.4, 0.95);

            _btnSettings = new Button
            {
                Content = UIStyles.CreateSettingsIcon(Brushes.White, 14),
                Width = 32,
                Height = 28,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "Settings",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(24, 255, 255, 255), Color.FromArgb(52, 255, 255, 255), Color.FromArgb(80, 255, 255, 255), Colors.White, 6)
            };
            _btnSettings.Click += (s, e) =>
            {
                AppLogger.Log("Settings button clicked");
                OpenSettingsDialog();
            };
            UIStyles.AttachHoverGlow(_btnSettings, Color.FromArgb(140, 255, 255, 255), 2, 10, 0.2, 0.6);

            _btnMin = new Button
            {
                Content = UIStyles.CreateMinIcon(Brushes.White, 12),
                Width = 36,
                Height = 28,
                Margin = new Thickness(0, 0, 2, 0),
                ToolTip = "Minimize",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(26, 255, 255, 255), Color.FromArgb(44, 255, 255, 255), Colors.White, 6)
            };
            _btnMin.Click += (s, e) =>
            {
                AppLogger.Log("Minimize button clicked");
                WindowState = WindowState.Minimized;
            };

            _btnMax = new Button
            {
                Content = UIStyles.CreateMaxIcon(Brushes.White, 12),
                Width = 36,
                Height = 28,
                Margin = new Thickness(0, 0, 2, 0),
                ToolTip = "Maximize",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(26, 255, 255, 255), Color.FromArgb(44, 255, 255, 255), Colors.White, 6)
            };
            _btnMax.Click += (s, e) =>
            {
                ToggleMaximize();
            };

            _btnClose = new Button
            {
                Content = UIStyles.CreateCloseIcon(Brushes.White, 11),
                Width = 36,
                Height = 28,
                ToolTip = "Close",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 196, 43, 28), Color.FromRgb(196, 43, 28), Color.FromRgb(175, 35, 22), Colors.White, 6)
            };
            _btnClose.Click += (s, e) =>
            {
                AppLogger.Log("Close button clicked");
                Close();
            };

            spTitleBtns.Children.Add(_btnAppUpdate);
            spTitleBtns.Children.Add(_statusPillBorder);
            spTitleBtns.Children.Add(_btnSwitchMode);
            spTitleBtns.Children.Add(_btnStream);
            spTitleBtns.Children.Add(_btnSettings);
            spTitleBtns.Children.Add(_btnMin);
            spTitleBtns.Children.Add(_btnMax);
            spTitleBtns.Children.Add(_btnClose);

            titleBar.Children.Add(spTitleBtns);
            mainGrid.Children.Add(titleBar);
            Grid.SetRow(titleBar, 0);

            _viewContainer = new Grid { Margin = new Thickness(16, 6, 16, 16) };

            BuildUploadWpfView();
            BuildDownloadWpfView();
            BuildStreamWpfView();

            _viewContainer.Children.Add(_uploadGrid);
            _viewContainer.Children.Add(_downloadGrid);
            _viewContainer.Children.Add(_streamGrid);

            mainGrid.Children.Add(_viewContainer);
            Grid.SetRow(_viewContainer, 1);

            rootLayerGrid.Children.Add(mainGrid);
            _rootBorder.Child = rootLayerGrid;
            Content = _rootBorder;
        }

        private void ToggleMaximize()
        {
            if (WindowState == WindowState.Maximized)
            {
                AppLogger.Log("Restore button clicked -> Normal");
                WindowState = WindowState.Normal;
            }
            else
            {
                AppLogger.Log("Maximize button clicked -> Maximized");
                WindowState = WindowState.Maximized;
            }
        }

        private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_GETMINMAXINFO)
            {
                WmGetMinMaxInfo(hwnd, lParam);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private static void WmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
        {
            var mmi = (NativeMethods.MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(NativeMethods.MINMAXINFO));
            IntPtr monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                var monitorInfo = new NativeMethods.MONITORINFO();
                monitorInfo.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
                if (NativeMethods.GetMonitorInfo(monitor, ref monitorInfo))
                {
                    var rcWorkArea = monitorInfo.rcWork;
                    var rcMonitorArea = monitorInfo.rcMonitor;
                    mmi.ptMaxPosition.X = Math.Abs(rcWorkArea.Left - rcMonitorArea.Left);
                    mmi.ptMaxPosition.Y = Math.Abs(rcWorkArea.Top - rcMonitorArea.Top);
                    mmi.ptMaxSize.X = Math.Abs(rcWorkArea.Right - rcWorkArea.Left);
                    mmi.ptMaxSize.Y = Math.Abs(rcWorkArea.Bottom - rcWorkArea.Top);
                }
            }
            Marshal.StructureToPtr(mmi, lParam, true);
        }

        private void OnWindowStateChanged()
        {
            if (_btnMax == null) return;
            if (WindowState == WindowState.Maximized)
            {
                _btnMax.Content = UIStyles.CreateRestoreIcon(Brushes.White, 12);
                _btnMax.ToolTip = "Restore";
                if (_rootBorder != null)
                {
                    _rootBorder.Margin = new Thickness(0);
                    _rootBorder.CornerRadius = new CornerRadius(0);
                }
            }
            else if (WindowState == WindowState.Normal)
            {
                _btnMax.Content = UIStyles.CreateMaxIcon(Brushes.White, 12);
                _btnMax.ToolTip = "Maximize";
                if (_rootBorder != null)
                {
                    _rootBorder.Margin = new Thickness(12);
                    _rootBorder.CornerRadius = new CornerRadius(18);
                }
            }
        }

        private void BuildUploadWpfView()
        {
            _uploadGrid = new Grid { Visibility = Visibility.Collapsed };
            _uploadGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _uploadGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(285) });

            // Left Column: Upload Hub (Floating minimal design)
            Border uploadOuterBorder = new Border
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 0, 14, 0),
                ClipToBounds = true
            };

            Grid uploadMainGrid = new Grid { Margin = new Thickness(4, 2, 4, 2) };
            uploadMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            uploadMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            uploadMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            uploadMainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            uploadMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top Action Bar (Clean floating bar with clear button)
            Grid topActionBar = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            topActionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topActionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel spTopLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbUploadBadge = new TextBlock
            {
                Text = "📤  Upload Files & Folders",
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            spTopLeft.Children.Add(tbUploadBadge);
            topActionBar.Children.Add(spTopLeft);
            Grid.SetColumn(spTopLeft, 0);

            StackPanel spUploadActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _btnCompressToggle = new Button
            {
                Content = "Compress: OFF",
                Height = 30,
                Padding = new Thickness(11, 0, 11, 0),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                ToolTip = "Optional zip compression before upload (toggleable anytime)"
            };
            _btnCompressToggle.Click += (s, e) => OnCompressToggleClick();
            UpdateCompressToggleVisual();
            spUploadActions.Children.Add(_btnCompressToggle);

            StackPanel spCopyQuick = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            spCopyQuick.Children.Add(UIStyles.CreateCopyIcon(Brushes.White, 12));
            spCopyQuick.Children.Add(new TextBlock
            {
                Text = "Code",
                Margin = new Thickness(5, 0, 0, 0),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            });
            _btnCopyUploadCode = new Button
            {
                Content = spCopyQuick,
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "Copy upload secret code",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 0, 229, 255), Color.FromArgb(75, 0, 229, 255), Color.FromArgb(115, 0, 229, 255), Colors.White, 8)
            };
            _btnCopyUploadCode.Click += (s, e) => CopyUploadCodeQuick();
            UIStyles.AttachHoverGlow(_btnCopyUploadCode, Color.FromRgb(0, 229, 255), 4, 12, 0.25, 0.65);
            spUploadActions.Children.Add(_btnCopyUploadCode);

            _btnClearUpload = new Button
            {
                Content = UIStyles.CreateClearIcon(Brushes.White, 14),
                Width = 30,
                Height = 28,
                ToolTip = "Clear Upload",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(24, 255, 255, 255), Color.FromArgb(140, 230, 70, 70), Color.FromArgb(180, 230, 70, 70), Colors.White, 8)
            };
            _btnClearUpload.Click += (s, e) => ClearUpload();
            UIStyles.AttachHoverGlow(_btnClearUpload, Color.FromRgb(239, 68, 68), 4, 14, 0.25, 0.65);
            spUploadActions.Children.Add(_btnClearUpload);
            topActionBar.Children.Add(spUploadActions);
            Grid.SetColumn(spUploadActions, 1);
            UpdateStatusPillTooltip();

            uploadMainGrid.Children.Add(topActionBar);
            Grid.SetRow(topActionBar, 0);

            // Active Transfer Fluent Card & Progress
            Border activeCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(185, 24, 27, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 8)
            };

            StackPanel spActive = new StackPanel();

            Grid gActiveTitles = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            gActiveTitles.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gActiveTitles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gActiveTitles.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _borderUploadThumb = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(70, 0, 180, 216)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 0, 229, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 0),
                ClipToBounds = true,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            _imgUploadFileThumb = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(_imgUploadFileThumb, BitmapScalingMode.HighQuality);
            _borderUploadThumb.Child = _imgUploadFileThumb;

            _lblUploadFileName = new TextBlock
            {
                Text = "No File Selected",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _lblUploadFileSize = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153)),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };

            gActiveTitles.Children.Add(_borderUploadThumb);
            Grid.SetColumn(_borderUploadThumb, 0);
            gActiveTitles.Children.Add(_lblUploadFileName);
            Grid.SetColumn(_lblUploadFileName, 1);
            gActiveTitles.Children.Add(_lblUploadFileSize);
            Grid.SetColumn(_lblUploadFileSize, 2);

            // Progress Bar Track
            _pbUploadTrack = new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(200, 24, 32, 46)),
                Height = 6,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 0, 6)
            };
            _pbUploadTrack.SizeChanged += (s, e) => UpdateUploadFillWidth();

            var uploadFillGradient = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(168, 85, 247), 0.0),
                    new GradientStop(Color.FromRgb(0, 229, 255), 1.0)
                },
                new Point(0, 0.5), new Point(1, 0.5));

            _pbUploadFill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = uploadFillGradient,
                Width = 0,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            _pbUploadTrack.Child = _pbUploadFill;

            // Speed, ETA, Percent
            Grid speedEtaGrid = new Grid();
            speedEtaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            speedEtaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            speedEtaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _lblUploadETA = new TextBlock { Text = "", Foreground = new SolidColorBrush(Color.FromArgb(200, 180, 195, 220)), FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Left };
            _lblUploadPercent = new TextBlock { Text = "", Foreground = new SolidColorBrush(Color.FromRgb(0, 235, 255)), FontWeight = FontWeights.Bold, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
            _lblUploadSpeed = new TextBlock { Text = "", Foreground = new SolidColorBrush(Color.FromArgb(200, 180, 195, 220)), FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };

            speedEtaGrid.Children.Add(_lblUploadETA);
            Grid.SetColumn(_lblUploadETA, 0);
            speedEtaGrid.Children.Add(_lblUploadPercent);
            Grid.SetColumn(_lblUploadPercent, 1);
            speedEtaGrid.Children.Add(_lblUploadSpeed);
            Grid.SetColumn(_lblUploadSpeed, 2);

            spActive.Children.Add(gActiveTitles);
            spActive.Children.Add(_pbUploadTrack);
            spActive.Children.Add(speedEtaGrid);

            // Animated Success Notification Card (Auto-fades on complete)
            _uploadSuccessCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new LinearGradientBrush(Color.FromArgb(245, 12, 65, 38), Color.FromArgb(245, 8, 44, 26), new Point(0, 0), new Point(1, 0)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(52, 211, 153)),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 6, 0, 2),
                Visibility = Visibility.Collapsed,
                Opacity = 0,
                RenderTransformOrigin = new Point(0.5, 0.5),
                Effect = new DropShadowEffect { Color = Color.FromRgb(52, 211, 153), BlurRadius = 26, Opacity = 0.95, ShadowDepth = 0 }
            };
            _uploadSuccessScale = new ScaleTransform(1.0, 1.0);
            _uploadSuccessCard.RenderTransform = _uploadSuccessScale;

            StackPanel spUpSucc = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbUpSuccIcon = new TextBlock { Text = "✓  ", Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128)), FontWeight = FontWeights.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            _lblUploadSuccessText = new TextBlock { Text = "Upload Complete!", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            spUpSucc.Children.Add(tbUpSuccIcon);
            spUpSucc.Children.Add(_lblUploadSuccessText);
            _uploadSuccessCard.Child = spUpSucc;

            spActive.Children.Add(_uploadSuccessCard);
            activeCard.Child = spActive;

            uploadMainGrid.Children.Add(activeCard);
            Grid.SetRow(activeCard, 1);

            // Queue Header Bar with "Merge All" Action Button
            Grid queueHeaderBar = new Grid { Margin = new Thickness(2, 4, 2, 6) };
            queueHeaderBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            queueHeaderBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel spQueueTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbQueueIcon = new TextBlock { Text = "📋  ", Foreground = new SolidColorBrush(Color.FromArgb(200, 160, 175, 200)), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            _lblQueueHeader = new TextBlock { Text = "Transfer Queue", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            spQueueTitle.Children.Add(tbQueueIcon);
            spQueueTitle.Children.Add(_lblQueueHeader);

            _btnMergeUpload = new Button
            {
                Content = "⚡ Merge All",
                Height = 26,
                Padding = new Thickness(14, 0, 14, 0),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                ToolTip = "Merge active and queued items into a single transfer batch",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(35, 138, 92, 246), Color.FromArgb(95, 138, 92, 246), Color.FromArgb(145, 138, 92, 246), Color.FromRgb(200, 165, 255), 8)
            };
            _btnMergeUpload.Click += (s, e) => MergeAllQueueIntoOneTransfer();
            UIStyles.AttachHoverGlow(_btnMergeUpload, Color.FromRgb(168, 85, 247), 4, 14, 0.25, 0.65);

            queueHeaderBar.Children.Add(spQueueTitle);
            Grid.SetColumn(spQueueTitle, 0);
            queueHeaderBar.Children.Add(_btnMergeUpload);
            Grid.SetColumn(_btnMergeUpload, 1);

            uploadMainGrid.Children.Add(queueHeaderBar);
            Grid.SetRow(queueHeaderBar, 2);

            // Queue Items & Drop Zone Container
            _queueDropContainer = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(200, 21, 24, 32)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 8),
                Padding = new Thickness(8, 8, 8, 8),
                AllowDrop = true,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _queueDropScale = new ScaleTransform(1.0, 1.0);
            _queueDropContainer.RenderTransform = _queueDropScale;
            _queueDropContainer.DragEnter += Upload_DragEnter;
            _queueDropContainer.DragOver += Upload_DragOver;
            _queueDropContainer.DragLeave += Upload_DragLeave;
            _queueDropContainer.Drop += Upload_Drop;

            Grid gQueueRoot = new Grid();
            gQueueRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            gQueueRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Dotted border layer
            System.Windows.Shapes.Rectangle queueDashedBorder = new System.Windows.Shapes.Rectangle
            {
                RadiusX = 10,
                RadiusY = 10,
                Stroke = new SolidColorBrush(Color.FromArgb(95, 0, 210, 245)),
                StrokeThickness = 1.2,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                IsHitTestVisible = false
            };
            Grid.SetRowSpan(queueDashedBorder, 2);
            gQueueRoot.Children.Add(queueDashedBorder);

            // Queue ScrollViewer
            ScrollViewer svQueue = new ScrollViewer
            {
                Style = UIStyles.CreateModernScrollViewerStyle(),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(4, 4, 4, 6)
            };
            _spUploadQueue = new StackPanel();
            svQueue.Content = _spUploadQueue;
            gQueueRoot.Children.Add(svQueue);
            Grid.SetRow(svQueue, 0);

            // Upload Button Centered at Bottom of Queue (Raised with bottom margin so not touching container border)
            var sendBrush = new LinearGradientBrush(Color.FromRgb(138, 92, 246), Color.FromRgb(0, 210, 245), new Point(0, 0.5), new Point(1, 0.5));
            var sendHover = new LinearGradientBrush(Color.FromRgb(160, 110, 255), Color.FromRgb(0, 235, 255), new Point(0, 0.5), new Point(1, 0.5));
            var sendPress = new LinearGradientBrush(Color.FromRgb(115, 75, 215), Color.FromRgb(0, 180, 216), new Point(0, 0.5), new Point(1, 0.5));

            StackPanel spSendContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            spSendContent.Children.Add(UIStyles.CreateUploadIcon(Brushes.White, 14));
            TextBlock tbSendLabel = new TextBlock
            {
                Text = "Upload",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 4,
                    ShadowDepth = 1,
                    Opacity = 0.95
                }
            };
            spSendContent.Children.Add(tbSendLabel);

            _btnSendFile = new Button
            {
                Content = spSendContent,
                Height = 36,
                Padding = new Thickness(28, 0, 28, 0),
                Margin = new Thickness(0, 6, 0, 12),
                HorizontalAlignment = HorizontalAlignment.Center,
                Style = UIStyles.CreateGradientButtonStyle(sendBrush, sendHover, sendPress, Colors.White, 8)
            };
            _btnSendFile.Click += BtnSendFile_Click;
            UIStyles.AttachHoverGlow(_btnSendFile, Color.FromRgb(0, 210, 245), 6, 16, 0.35, 0.75);

            gQueueRoot.Children.Add(_btnSendFile);
            Grid.SetRow(_btnSendFile, 1);

            _queueDropContainer.Child = gQueueRoot;
            uploadMainGrid.Children.Add(_queueDropContainer);
            Grid.SetRow(_queueDropContainer, 3);

            // Secret Code Bottom Fluent Card
            Border codeBottomCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(185, 24, 27, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 2, 0, 0)
            };

            Grid gCodeBottom = new Grid();
            gCodeBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gCodeBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel spCodeInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbCodePrompt = new TextBlock { Text = "Your Secret Transfer Code", Foreground = new SolidColorBrush(Color.FromRgb(190, 205, 225)), FontSize = 10.5, FontWeight = FontWeights.Medium };
            _txtUploadPath = new TextBox
            {
                Text = _settingsService.Settings.code ?? "",
                IsReadOnly = true,
                Foreground = new SolidColorBrush(Color.FromRgb(0, 235, 255)),
                FontWeight = FontWeights.Bold,
                FontSize = 13,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 2, 0, 0)
            };
            spCodeInfo.Children.Add(tbCodePrompt);
            spCodeInfo.Children.Add(_txtUploadPath);

            Button btnCopyCode = new Button
            {
                Content = UIStyles.CreateCopyIcon(Brushes.White, 14),
                Width = 32,
                Height = 32,
                ToolTip = "Copy Code",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 255, 255, 255), Color.FromArgb(75, 255, 255, 255), Color.FromArgb(100, 255, 255, 255), Colors.White, 16)
            };
            btnCopyCode.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(_settingsService.Settings.code ?? "");
                    SetUploadStatus("Code copied to clipboard!", Color.FromRgb(74, 222, 128));
                }
                catch { }
            };
            UIStyles.AttachHoverGlow(btnCopyCode, Color.FromRgb(0, 229, 255), 8, 20, 0.45, 0.95);

            gCodeBottom.Children.Add(spCodeInfo);
            Grid.SetColumn(spCodeInfo, 0);
            gCodeBottom.Children.Add(btnCopyCode);
            Grid.SetColumn(btnCopyCode, 1);

            codeBottomCard.Child = gCodeBottom;
            uploadMainGrid.Children.Add(codeBottomCard);
            Grid.SetRow(codeBottomCard, 4);

            uploadOuterBorder.Child = uploadMainGrid;
            _uploadGrid.Children.Add(uploadOuterBorder);
            Grid.SetColumn(uploadOuterBorder, 0);

            // Right Column: Upload Live Chat Panel (Fluent Surface)
            Border uploadChatBorder = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(200, 21, 24, 32)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };

            Grid upChatMainGrid = new Grid();

            Grid upChatContentGrid = new Grid { Margin = new Thickness(12, 10, 12, 10) };
            upChatContentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            upChatContentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            upChatContentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Header
            Grid upChatHeader = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            upChatHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            upChatHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel spUpChatTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbUpChatIcon = new TextBlock { Text = "💬  ", Foreground = Brushes.White, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            TextBlock lblUpChatTitle = new TextBlock { Text = "Live Transfer Chat", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            spUpChatTitle.Children.Add(tbUpChatIcon);
            spUpChatTitle.Children.Add(lblUpChatTitle);

            _lblUploadChatStatus = new TextBlock
            {
                Text = "○ Offline",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205)),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            upChatHeader.Children.Add(spUpChatTitle);
            Grid.SetColumn(spUpChatTitle, 0);
            upChatHeader.Children.Add(_lblUploadChatStatus);
            Grid.SetColumn(_lblUploadChatStatus, 1);

            upChatContentGrid.Children.Add(upChatHeader);
            Grid.SetRow(upChatHeader, 0);

            // Messages
            _svUploadChat = new ScrollViewer
            {
                Style = UIStyles.CreateModernScrollViewerStyle(),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 4, 0, 8)
            };
            _spUploadChatMessages = new StackPanel();
            _svUploadChat.Content = _spUploadChatMessages;

            upChatContentGrid.Children.Add(_svUploadChat);
            Grid.SetRow(_svUploadChat, 1);

            // Input Pill
            Border upChatInputPill = new Border
            {
                Height = 42,
                CornerRadius = new CornerRadius(21),
                Background = new SolidColorBrush(Color.FromArgb(245, 14, 18, 28)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 55, 75, 110)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 2, 4, 2)
            };

            Grid gUpChatInput = new Grid();
            gUpChatInput.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gUpChatInput.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _txtUploadChatInput = new TextBox
            {
                Height = 34,
                FontSize = 12,
                Foreground = Brushes.White,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                CaretBrush = new SolidColorBrush(Color.FromRgb(0, 229, 255))
            };
            _txtUploadChatInput.KeyDown += (s, e) => { if (e.Key == Key.Enter) SendUploadChatMessage(); };

            _btnUploadSendChat = new Button
            {
                Content = "➤",
                Width = 32,
                Height = 32,
                FontSize = 12.5,
                Style = UIStyles.CreateGradientButtonStyle(sendBrush, sendBrush, sendBrush, Colors.White, 16)
            };
            _btnUploadSendChat.Click += (s, e) => SendUploadChatMessage();
            UIStyles.AttachHoverGlow(_btnUploadSendChat, Color.FromRgb(138, 92, 246), 10, 22, 0.6, 0.95);

            gUpChatInput.Children.Add(_txtUploadChatInput);
            Grid.SetColumn(_txtUploadChatInput, 0);
            gUpChatInput.Children.Add(_btnUploadSendChat);
            Grid.SetColumn(_btnUploadSendChat, 1);

            upChatInputPill.Child = gUpChatInput;
            upChatContentGrid.Children.Add(upChatInputPill);
            Grid.SetRow(upChatInputPill, 2);

            uploadChatBorder.Child = upChatMainGrid;
            upChatMainGrid.Children.Add(upChatContentGrid);

            _uploadGrid.Children.Add(uploadChatBorder);
            Grid.SetColumn(uploadChatBorder, 1);
        }

        private void BuildDownloadWpfView()
        {
            _downloadGrid = new Grid { Visibility = Visibility.Visible };
            _downloadGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _downloadGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(285) });

            // Left Column: Orbital Hub & Recent Transfers (Floating Minimal Design)
            Border hubOuterBorder = new Border
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 0, 14, 0),
                ClipToBounds = false
            };

            Grid hubMainGrid = new Grid();
            hubMainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            hubMainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(125) });

            // --- ROW 0: ORBITAL WHEEL SECTION ---
            Grid orbitContainerGrid = new Grid();

            // Background radial atmospheric glow
            var orbitGlow = new Ellipse
            {
                Width = 320,
                Height = 320,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = new RadialGradientBrush(Color.FromArgb(45, 138, 92, 246), Colors.Transparent),
                Effect = new BlurEffect { Radius = 50 },
                IsHitTestVisible = false
            };
            orbitContainerGrid.Children.Add(orbitGlow);

            _orbitCanvas = new Canvas
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                ClipToBounds = false
            };
            orbitContainerGrid.Children.Add(_orbitCanvas);

            // Center interactive element: StackPanel centered with Title, Subtitle, and Pill Input
            StackPanel spCenterHub = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = true,
                Margin = new Thickness(0, -6, 0, 0)
            };

            TextBlock lblConnectPrompt = new TextBlock
            {
                Text = "Connect to receive files",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 14.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 3)
            };

            TextBlock lblConnectSubtitle = new TextBlock
            {
                Text = "Enter sender's code or click a friend",
                Foreground = new SolidColorBrush(Color.FromRgb(185, 198, 218)),
                FontSize = 10.5,
                FontWeight = FontWeights.Medium,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            };

            // Fluent Code Input Box (fits cleanly inside the satellite orbit)
            Border pillInputBorder = new Border
            {
                Width = 196,
                Height = 40,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(235, 22, 25, 34)),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(165, 168, 85, 247), Color.FromArgb(155, 0, 229, 255)),
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(12, 2, 4, 2),
                Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.35, Color = Color.FromRgb(138, 92, 246) }
            };

            Grid gPill = new Grid();
            gPill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gPill.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _lblDownloadPlaceholder = new TextBlock
            {
                Text = "Enter code...",
                Foreground = new SolidColorBrush(Color.FromArgb(115, 175, 190, 215)),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Margin = new Thickness(2, 0, 0, 0)
            };

            _txtDownloadCode = new TextBox
            {
                Height = 32,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                CaretBrush = new SolidColorBrush(Color.FromRgb(0, 229, 255))
            };
            _txtDownloadCode.KeyDown += (s, e) => { if (e.Key == Key.Enter) StartDownload(); };
            _txtDownloadCode.TextChanged += (s, e) =>
            {
                if (_lblDownloadPlaceholder != null)
                {
                    _lblDownloadPlaceholder.Visibility = string.IsNullOrEmpty(_txtDownloadCode.Text) ? Visibility.Visible : Visibility.Collapsed;
                }
                _downloadDebounceTimer.Stop();
                string c = _txtDownloadCode.Text.Trim();
                if (c.Length >= 6) _downloadDebounceTimer.Start();
            };

            var btnGradient = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(168, 85, 247), 0.0),
                    new GradientStop(Color.FromRgb(0, 229, 255), 1.0)
                },
                new Point(0, 0), new Point(1, 1));

            _btnStartDownload = new Button
            {
                Content = UIStyles.CreateDownloadIcon(Brushes.White, 14),
                Width = 30,
                Height = 30,
                ToolTip = "Download",
                Style = UIStyles.CreateGradientButtonStyle(btnGradient, btnGradient, btnGradient, Colors.White, 8),
                Margin = new Thickness(2, 0, 0, 0)
            };
            _btnStartDownload.Click += (s, e) => StartDownload();
            UIStyles.AttachHoverGlow(_btnStartDownload, Color.FromRgb(0, 229, 255), 6, 16, 0.35, 0.75);

            gPill.Children.Add(_lblDownloadPlaceholder);
            Grid.SetColumn(_lblDownloadPlaceholder, 0);
            gPill.Children.Add(_txtDownloadCode);
            Grid.SetColumn(_txtDownloadCode, 0);
            gPill.Children.Add(_btnStartDownload);
            Grid.SetColumn(_btnStartDownload, 1);

            pillInputBorder.Child = gPill;

            // Animated Success Notification Card (Auto-fades on complete)
            _downloadSuccessCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new LinearGradientBrush(Color.FromArgb(245, 12, 65, 38), Color.FromArgb(245, 8, 44, 26), new Point(0, 0), new Point(1, 0)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(52, 211, 153)),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(14, 6, 14, 6),
                Margin = new Thickness(0, 8, 0, 0),
                Visibility = Visibility.Collapsed,
                Opacity = 0,
                HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                Effect = new DropShadowEffect { Color = Color.FromRgb(52, 211, 153), BlurRadius = 26, Opacity = 0.95, ShadowDepth = 0 }
            };
            _downloadSuccessScale = new ScaleTransform(1.0, 1.0);
            _downloadSuccessCard.RenderTransform = _downloadSuccessScale;

            StackPanel spDlSucc = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbDlSuccIcon = new TextBlock { Text = "✓  ", Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128)), FontWeight = FontWeights.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            _lblDownloadSuccessText = new TextBlock { Text = "Download Complete!", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            spDlSucc.Children.Add(tbDlSuccIcon);
            spDlSucc.Children.Add(_lblDownloadSuccessText);
            _downloadSuccessCard.Child = spDlSucc;

            spCenterHub.Children.Add(lblConnectPrompt);
            spCenterHub.Children.Add(lblConnectSubtitle);
            spCenterHub.Children.Add(pillInputBorder);
            spCenterHub.Children.Add(_downloadSuccessCard);

            orbitContainerGrid.Children.Add(spCenterHub);
            orbitContainerGrid.SizeChanged += (s, e) => UpdateOrbitLayout();

            hubMainGrid.Children.Add(orbitContainerGrid);
            Grid.SetRow(orbitContainerGrid, 0);

            // --- ROW 1: RECENT TRANSFERS SECTION WITH PROGRESS BAR INSTEAD OF DIVIDER ---
            Grid recentSectionGrid = new Grid
            {
                Background = Brushes.Transparent,
                Margin = new Thickness(0, 0, 0, 0)
            };
            recentSectionGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Progress bar replacing line divider
            recentSectionGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Recent transfers list

            // Glowing Download Progress Bar replacing the line divider
            _pbDownloadTrack = new Border
            {
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Color.FromArgb(160, 22, 29, 42)),
                Height = 5,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ClipToBounds = true,
                Margin = new Thickness(6, 0, 6, 8)
            };
            _pbDownloadTrack.SizeChanged += (s, e) => UpdateDownloadFillWidth();

            var downloadFillGradient = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(168, 85, 247), 0.0),
                    new GradientStop(Color.FromRgb(0, 229, 255), 1.0)
                },
                new Point(0, 0.5), new Point(1, 0.5));

            _pbDownloadFill = new Border
            {
                CornerRadius = new CornerRadius(3),
                Background = downloadFillGradient,
                Width = 0,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            _pbDownloadTrack.Child = _pbDownloadFill;

            recentSectionGrid.Children.Add(_pbDownloadTrack);
            Grid.SetRow(_pbDownloadTrack, 0);

            Grid recentGrid = new Grid { Margin = new Thickness(6, 0, 6, 4) };
            recentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            recentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid recentHeader = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            recentHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            recentHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            recentHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: Recent Transfers Label
            StackPanel spRecentTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbClockIcon = new TextBlock { Text = "🕒  ", Foreground = new SolidColorBrush(Color.FromRgb(200, 215, 240)), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            TextBlock lblRecentTitle = new TextBlock { Text = "Recent Transfers", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            spRecentTitle.Children.Add(tbClockIcon);
            spRecentTitle.Children.Add(lblRecentTitle);

            // Middle: Live Progress Info (Percentage + Speed + ETA aligned with title)
            StackPanel spDownloadLiveInfo = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };

            _lblDownloadPercent = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromRgb(0, 235, 255)),
                FontWeight = FontWeights.Bold,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };

            _lblDownloadSpeed = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromArgb(220, 185, 200, 220)),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };

            _lblDownloadETA = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromArgb(190, 165, 180, 205)),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            spDownloadLiveInfo.Children.Add(_lblDownloadPercent);
            spDownloadLiveInfo.Children.Add(_lblDownloadSpeed);
            spDownloadLiveInfo.Children.Add(_lblDownloadETA);

            _btnClearHistory = new Button
            {
                Content = UIStyles.CreateClearIcon(Brushes.White, 12),
                Width = 26,
                Height = 26,
                ToolTip = "Clear History",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 255, 255, 255), Color.FromArgb(140, 239, 68, 68), Color.FromArgb(190, 239, 68, 68), Colors.White, 13)
            };
            _btnClearHistory.Click += (s, e) => ClearDownloadHistory();
            UIStyles.AttachHoverGlow(_btnClearHistory, Color.FromRgb(239, 68, 68), 8, 18, 0.45, 0.95);

            recentHeader.Children.Add(spRecentTitle);
            Grid.SetColumn(spRecentTitle, 0);
            recentHeader.Children.Add(spDownloadLiveInfo);
            Grid.SetColumn(spDownloadLiveInfo, 1);
            recentHeader.Children.Add(_btnClearHistory);
            Grid.SetColumn(_btnClearHistory, 2);

            recentGrid.Children.Add(recentHeader);
            Grid.SetRow(recentHeader, 0);

            ScrollViewer svRecent = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Style = UIStyles.CreateModernScrollViewerStyle()
            };
            _spDownloadHistory = new StackPanel { Orientation = Orientation.Horizontal };
            svRecent.Content = _spDownloadHistory;

            recentGrid.Children.Add(svRecent);
            Grid.SetRow(svRecent, 1);

            recentSectionGrid.Children.Add(recentGrid);
            Grid.SetRow(recentGrid, 1);

            hubMainGrid.Children.Add(recentSectionGrid);
            Grid.SetRow(recentSectionGrid, 1);

            hubOuterBorder.Child = hubMainGrid;
            _downloadGrid.Children.Add(hubOuterBorder);
            Grid.SetColumn(hubOuterBorder, 0);

            // --- RIGHT COLUMN: LIVE TRANSFER CHAT PANEL (Fluent Surface) ---
            Border chatPanelBorder = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(200, 21, 24, 32)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };

            Grid chatMainGrid = new Grid();

            Grid chatContentGrid = new Grid { Margin = new Thickness(12, 10, 12, 10) };
            chatContentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            chatContentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            chatContentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Chat Header
            Grid chatHeader = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            chatHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            chatHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel spChatTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbChatIcon = new TextBlock { Text = "💬  ", Foreground = Brushes.White, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            TextBlock lblChatTitle = new TextBlock { Text = "Live Transfer Chat", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            spChatTitle.Children.Add(tbChatIcon);
            spChatTitle.Children.Add(lblChatTitle);

            _lblDownloadChatStatus = new TextBlock
            {
                Text = "○ Offline",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205)),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            chatHeader.Children.Add(spChatTitle);
            Grid.SetColumn(spChatTitle, 0);
            chatHeader.Children.Add(_lblDownloadChatStatus);
            Grid.SetColumn(_lblDownloadChatStatus, 1);

            chatContentGrid.Children.Add(chatHeader);
            Grid.SetRow(chatHeader, 0);

            // Message ScrollViewer
            _svDownloadChat = new ScrollViewer
            {
                Style = UIStyles.CreateModernScrollViewerStyle(),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 4, 0, 8)
            };
            _spDownloadChatMessages = new StackPanel();
            _svDownloadChat.Content = _spDownloadChatMessages;

            chatContentGrid.Children.Add(_svDownloadChat);
            Grid.SetRow(_svDownloadChat, 1);

            // Chat Input Bar (Pill Shape)
            Border chatInputPill = new Border
            {
                Height = 42,
                CornerRadius = new CornerRadius(21),
                Background = new SolidColorBrush(Color.FromArgb(245, 14, 18, 28)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 55, 75, 110)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 2, 4, 2)
            };

            Grid gChatInput = new Grid();
            gChatInput.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gChatInput.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _txtDownloadChatInput = new TextBox
            {
                Height = 34,
                FontSize = 12,
                Foreground = Brushes.White,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _txtDownloadChatInput.KeyDown += (s, e) => { if (e.Key == Key.Enter) SendDownloadChatMessage(); };

            _btnDownloadSendChat = new Button
            {
                Content = "➤",
                Width = 32,
                Height = 32,
                FontSize = 12.5,
                Style = UIStyles.CreateGradientButtonStyle(btnGradient, btnGradient, btnGradient, Colors.White, 16)
            };
            _btnDownloadSendChat.Click += (s, e) => SendDownloadChatMessage();
            UIStyles.AttachHoverGlow(_btnDownloadSendChat, Color.FromRgb(138, 92, 246), 10, 22, 0.5, 0.95);

            gChatInput.Children.Add(_txtDownloadChatInput);
            Grid.SetColumn(_txtDownloadChatInput, 0);
            gChatInput.Children.Add(_btnDownloadSendChat);
            Grid.SetColumn(_btnDownloadSendChat, 1);

            chatInputPill.Child = gChatInput;
            chatContentGrid.Children.Add(chatInputPill);
            Grid.SetRow(chatInputPill, 2);

            chatPanelBorder.Child = chatMainGrid;
            chatMainGrid.Children.Add(chatContentGrid);

            _downloadGrid.Children.Add(chatPanelBorder);
            Grid.SetColumn(chatPanelBorder, 1);
        }

        #region Stream View Construction & Logic
        private void BuildStreamWpfView()
        {
            _streamGrid = new Grid { Visibility = Visibility.Collapsed };
            _streamGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _streamGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(285) });

            // LEFT COLUMN: Screen Share & Live Watch Hub
            Border streamMainBorder = new Border
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 0, 14, 0),
                ClipToBounds = false
            };

            Grid streamMainGrid = new Grid();
            streamMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Top Broadcaster Control Bar
            streamMainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Main Stage / Player
            streamMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Host Remote Control Access Bar & Consent Card

            // 1. TOP BROADCASTER CONTROL BAR
            Border topBarBorder = new Border
            {
                Height = 44,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(220, 14, 18, 28)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 60, 80, 120)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 0, 8)
            };

            Grid gTopBar = new Grid();
            gTopBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gTopBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gTopBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: My Stream Code Pill
            StackPanel spMyCode = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbStreamCodeLabel = new TextBlock
            {
                Text = "📡 My Stream Code: ",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205)),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            TextBlock tbMyCodeVal = new TextBlock
            {
                Text = _settingsService.Settings.code,
                Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255)),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 6, 0)
            };
            Button btnCopyStreamCode = new Button
            {
                Content = UIStyles.CreateCopyIcon(Brushes.White, 12),
                Width = 24,
                Height = 24,
                ToolTip = "Copy Stream Code",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(100, 255, 255, 255), Colors.White, 12)
            };
            btnCopyStreamCode.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(_settingsService.Settings.code);
                    SetStreamStatus("Stream Code Copied!", Color.FromRgb(74, 222, 128));
                }
                catch { }
            };
            UIStyles.AttachHoverGlow(btnCopyStreamCode, Color.FromRgb(0, 229, 255), 4, 12, 0.4, 0.8);

            spMyCode.Children.Add(tbStreamCodeLabel);
            spMyCode.Children.Add(tbMyCodeVal);
            spMyCode.Children.Add(btnCopyStreamCode);
            gTopBar.Children.Add(spMyCode);
            Grid.SetColumn(spMyCode, 0);

            // Center: Broadcaster Outgoing Status
            StackPanel spBroadcasterStatus = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblOutgoingTitle = new TextBlock
            {
                Text = "Not Sharing",
                Foreground = new SolidColorBrush(Color.FromRgb(140, 155, 175)),
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            spBroadcasterStatus.Children.Add(_lblOutgoingTitle);
            gTopBar.Children.Add(spBroadcasterStatus);
            Grid.SetColumn(spBroadcasterStatus, 1);

            // Right: Broadcast Actions & Outgoing PiP Card
            StackPanel spBroadcastActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _borderOutgoingPreview = new Border
            {
                Width = 52,
                Height = 32,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(200, 10, 12, 18)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(150, 0, 229, 255)),
                BorderThickness = new Thickness(1.4),
                Margin = new Thickness(0, 0, 8, 0),
                ClipToBounds = true,
                Visibility = Visibility.Collapsed,
                Cursor = Cursors.Hand,
                ToolTip = "Live Broadcast Preview (Click to toggle self-preview on stage)"
            };
            _borderOutgoingPreview.MouseLeftButtonDown += (s, e) => ToggleSelfStreamWatch();
            _imgOutgoingPreview = new Image { Stretch = Stretch.Uniform };
            _borderOutgoingPreview.Child = _imgOutgoingPreview;
            UIStyles.AttachHoverGlow(_borderOutgoingPreview, Color.FromRgb(0, 229, 255), 4, 14, 0.4, 0.95);

            _btnShareScreen = new Button
            {
                Content = "🎥  Share Screen",
                Height = 30,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Style = UIStyles.CreateGradientButtonStyle(
                    new SolidColorBrush(Color.FromArgb(180, 168, 85, 247)),
                    new SolidColorBrush(Color.FromArgb(220, 168, 85, 247)),
                    new SolidColorBrush(Color.FromArgb(255, 168, 85, 247)),
                    Colors.White, 15),
                Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 0, Opacity = 0.75, Color = Color.FromRgb(168, 85, 247) }
            };
            _btnShareScreen.Click += (s, e) => OpenScreenPickerAndStartHost();
            UIStyles.AttachHoverGlow(_btnShareScreen, Color.FromRgb(168, 85, 247), 6, 20, 0.5, 0.95);

            _btnStopShare = new Button
            {
                Content = "⏹  Stop Sharing",
                Height = 30,
                Padding = new Thickness(10, 0, 10, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Visibility = Visibility.Collapsed,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(70, 239, 68, 68), Color.FromArgb(160, 239, 68, 68), Color.FromArgb(200, 239, 68, 68), Colors.White, 15)
            };
            _btnStopShare.Click += (s, e) => StopSharing();
            UIStyles.AttachHoverGlow(_btnStopShare, Color.FromRgb(239, 68, 68), 6, 18, 0.5, 0.95);

            spBroadcastActions.Children.Add(_borderOutgoingPreview);
            spBroadcastActions.Children.Add(_btnShareScreen);
            spBroadcastActions.Children.Add(_btnStopShare);
            gTopBar.Children.Add(spBroadcastActions);
            Grid.SetColumn(spBroadcastActions, 2);

            topBarBorder.Child = gTopBar;
            streamMainGrid.Children.Add(topBarBorder);
            Grid.SetRow(topBarBorder, 0);

            // 2. MAIN STAGE / VIDEO PLAYER AREA
            Border playerContainerBorder = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromArgb(240, 9, 12, 18)),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(120, 168, 85, 247), Color.FromArgb(100, 0, 229, 255)),
                BorderThickness = new Thickness(1.2),
                ClipToBounds = true
            };

            Grid playerStageGrid = new Grid { Background = Brushes.Transparent };

            var stageGlow = new Ellipse
            {
                Width = 360,
                Height = 360,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = new RadialGradientBrush(Color.FromArgb(30, 0, 229, 255), Colors.Transparent),
                Effect = new BlurEffect { Radius = 60 },
                IsHitTestVisible = false
            };
            playerStageGrid.Children.Add(stageGlow);

            _imgStreamPlayer = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Focusable = true
            };
            RenderOptions.SetBitmapScalingMode(_imgStreamPlayer, BitmapScalingMode.LowQuality);
            playerStageGrid.Children.Add(_imgStreamPlayer);

            // Forward mouse inputs on video stage directly
            playerStageGrid.MouseMove += (s, e) =>
            {
                if (_streamViewer != null && _streamViewer.IsConnected && _streamViewer.CanSendMouse && _imgStreamPlayer.Source != null)
                {
                    var pos = e.GetPosition(_imgStreamPlayer);
                    double normX, normY;
                    if (CalculateNormalizedCoordinates(pos, _imgStreamPlayer, out normX, out normY))
                    {
                        _streamViewer.SendMouseMove(normX, normY);
                    }
                }
            };

            playerStageGrid.MouseDown += (s, e) =>
            {
                if (_streamViewer != null && _streamViewer.IsConnected && _streamViewer.CanSendMouse && _imgStreamPlayer.Source != null)
                {
                    _imgStreamPlayer.Focus();
                    var pos = e.GetPosition(_imgStreamPlayer);
                    double normX, normY;
                    if (CalculateNormalizedCoordinates(pos, _imgStreamPlayer, out normX, out normY))
                    {
                        byte btn = 1;
                        if (e.ChangedButton == MouseButton.Right) btn = 2;
                        else if (e.ChangedButton == MouseButton.Middle) btn = 3;
                        _streamViewer.SendMouseDown(btn, normX, normY);
                    }
                }
            };

            playerStageGrid.MouseUp += (s, e) =>
            {
                if (_streamViewer != null && _streamViewer.IsConnected && _streamViewer.CanSendMouse && _imgStreamPlayer.Source != null)
                {
                    var pos = e.GetPosition(_imgStreamPlayer);
                    double normX, normY;
                    if (CalculateNormalizedCoordinates(pos, _imgStreamPlayer, out normX, out normY))
                    {
                        byte btn = 1;
                        if (e.ChangedButton == MouseButton.Right) btn = 2;
                        else if (e.ChangedButton == MouseButton.Middle) btn = 3;
                        _streamViewer.SendMouseUp(btn, normX, normY);
                    }
                }
            };

            playerStageGrid.MouseWheel += (s, e) =>
            {
                if (_streamViewer != null && _streamViewer.IsConnected && _streamViewer.CanSendMouse && _imgStreamPlayer.Source != null)
                {
                    var pos = e.GetPosition(_imgStreamPlayer);
                    double normX, normY;
                    if (CalculateNormalizedCoordinates(pos, _imgStreamPlayer, out normX, out normY))
                    {
                        _streamViewer.SendMouseWheel((short)e.Delta, normX, normY);
                    }
                }
            };

            _streamStandbyOverlay = new Grid { Background = Brushes.Transparent };
            BuildStreamStandbyOverlay(_streamStandbyOverlay);
            playerStageGrid.Children.Add(_streamStandbyOverlay);

            _playerOverlayControls = new Border
            {
                Height = 36,
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(235, 10, 14, 22)),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(140, 168, 85, 247), Color.FromArgb(140, 0, 229, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 0, 8, 0),
                Margin = new Thickness(10, 8, 10, 0),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = true
            };

            Grid gOverlayTop = new Grid();
            gOverlayTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gOverlayTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gOverlayTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel spStreamInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border liveBadge = new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromRgb(239, 68, 68)),
                Padding = new Thickness(5, 2, 5, 2),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            liveBadge.Child = new TextBlock { Text = "LIVE", Foreground = Brushes.White, FontSize = 9, FontWeight = FontWeights.Bold };

            _lblStreamStatus = new TextBlock
            {
                Text = "Live Stream",
                Foreground = Brushes.White,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                MaxWidth = 130,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            spStreamInfo.Children.Add(liveBadge);
            spStreamInfo.Children.Add(_lblStreamStatus);
            gOverlayTop.Children.Add(spStreamInfo);
            Grid.SetColumn(spStreamInfo, 0);

            _lblStreamMetrics = new TextBlock
            {
                Text = "30 FPS • 0 kb/s",
                Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255)),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(4, 0, 4, 0)
            };
            gOverlayTop.Children.Add(_lblStreamMetrics);
            Grid.SetColumn(_lblStreamMetrics, 1);

            StackPanel spOverlayBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _borderViewerControlBadge = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(140, 16, 185, 129)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 4, 0),
                Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblViewerControlBadge = new TextBlock { Text = "⚡ Controlling", Foreground = Brushes.White, FontSize = 9.5, FontWeight = FontWeights.Bold };
            _borderViewerControlBadge.Child = _lblViewerControlBadge;

            _btnViewerReqControl = new Button
            {
                Content = "🎮 Control",
                Height = 24,
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(0, 0, 4, 0),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                ToolTip = "Request Remote Control Permission from Host",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(35, 255, 255, 255), Color.FromArgb(80, 0, 229, 255), Color.FromArgb(110, 0, 229, 255), Colors.White, 12)
            };
            _btnViewerReqControl.Click += (s, e) =>
            {
                if (_streamViewer != null && _streamViewer.IsConnected)
                {
                    _streamViewer.RequestControl(true, true, true, Environment.MachineName);
                    SetStreamStatus("Requested remote control from host...", Color.FromRgb(0, 229, 255));
                }
            };
            UIStyles.AttachHoverGlow(_btnViewerReqControl, Color.FromRgb(0, 229, 255), 4, 12, 0.4, 0.85);

            _btnPopout = new Button
            {
                Content = UIStyles.CreatePopoutIcon(Brushes.White, 11),
                Width = 26,
                Height = 26,
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Popout Player Window",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(100, 255, 255, 255), Colors.White, 13)
            };
            _btnPopout.Click += (s, e) => TogglePopoutWindow();
            UIStyles.AttachHoverGlow(_btnPopout, Color.FromArgb(160, 255, 255, 255), 4, 12, 0.4, 0.8);

            _btnFullscreen = new Button
            {
                Content = UIStyles.CreateFullscreenIcon(Brushes.White, 11),
                Width = 26,
                Height = 26,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "Toggle Fullscreen (F11)",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(100, 255, 255, 255), Colors.White, 13)
            };
            _btnFullscreen.Click += (s, e) => ToggleFullscreenStream();
            UIStyles.AttachHoverGlow(_btnFullscreen, Color.FromArgb(160, 255, 255, 255), 4, 12, 0.4, 0.8);

            _btnDisconnectStream = new Button
            {
                Content = "✕ Exit",
                Height = 24,
                Padding = new Thickness(8, 0, 8, 0),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(80, 239, 68, 68), Color.FromArgb(180, 239, 68, 68), Color.FromArgb(220, 239, 68, 68), Colors.White, 12)
            };
            _btnDisconnectStream.Click += (s, e) => DisconnectViewer();
            UIStyles.AttachHoverGlow(_btnDisconnectStream, Color.FromRgb(239, 68, 68), 6, 16, 0.5, 0.95);

            spOverlayBtns.Children.Add(_borderViewerControlBadge);
            spOverlayBtns.Children.Add(_btnViewerReqControl);
            spOverlayBtns.Children.Add(_btnPopout);
            spOverlayBtns.Children.Add(_btnFullscreen);
            spOverlayBtns.Children.Add(_btnDisconnectStream);
            gOverlayTop.Children.Add(spOverlayBtns);
            Grid.SetColumn(spOverlayBtns, 2);

            _playerOverlayControls.Child = gOverlayTop;
            playerStageGrid.Children.Add(_playerOverlayControls);

            // Host Remote Control Dock (placed directly below main stage in Row 2)
            _borderHostRemoteDock = new Border
            {
                Height = 42,
                CornerRadius = new CornerRadius(21),
                Background = new SolidColorBrush(Color.FromArgb(240, 14, 18, 28)),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(160, 168, 85, 247), Color.FromArgb(160, 0, 229, 255)),
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(14, 0, 14, 0),
                Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 3, Opacity = 0.85, Color = Colors.Black },
                Visibility = Visibility.Collapsed
            };

            _spHostRemoteControls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            TextBlock lblHostRemoteTitle = new TextBlock
            {
                Text = "🎮 Remote Access:",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205)),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            _spHostRemoteControls.Children.Add(lblHostRemoteTitle);

            _btnPermMouse = new Button
            {
                Content = "🖱️ Mouse: OFF",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                ToolTip = "Click to give / revoke remote mouse control",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(70, 0, 229, 255), Color.FromArgb(100, 0, 229, 255), Colors.White, 14)
            };
            _btnPermMouse.Click += (s, e) =>
            {
                if (_streamHost != null)
                {
                    _streamHost.SetPermissions(!_streamHost.AllowMouse, _streamHost.AllowKeyboard, _streamHost.AllowGamepad);
                    UpdateHostPermissionButtons();
                }
            };
            UIStyles.AttachHoverGlow(_btnPermMouse, Color.FromRgb(0, 229, 255), 4, 12, 0.4, 0.85);

            _btnPermKeyboard = new Button
            {
                Content = "⌨️ Keyboard: OFF",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                ToolTip = "Click to give / revoke remote keyboard control",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(70, 168, 85, 247), Color.FromArgb(100, 168, 85, 247), Colors.White, 14)
            };
            _btnPermKeyboard.Click += (s, e) =>
            {
                if (_streamHost != null)
                {
                    _streamHost.SetPermissions(_streamHost.AllowMouse, !_streamHost.AllowKeyboard, _streamHost.AllowGamepad);
                    UpdateHostPermissionButtons();
                }
            };
            UIStyles.AttachHoverGlow(_btnPermKeyboard, Color.FromRgb(168, 85, 247), 4, 12, 0.4, 0.85);

            _btnPermGamepad = new Button
            {
                Content = "🎮 Controller: OFF",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                ToolTip = "Click to give / revoke remote gamepad control",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(70, 251, 146, 60), Color.FromArgb(100, 251, 146, 60), Colors.White, 14)
            };
            _btnPermGamepad.Click += (s, e) =>
            {
                if (_streamHost != null)
                {
                    _streamHost.SetPermissions(_streamHost.AllowMouse, _streamHost.AllowKeyboard, !_streamHost.AllowGamepad);
                    UpdateHostPermissionButtons();
                }
            };
            UIStyles.AttachHoverGlow(_btnPermGamepad, Color.FromRgb(251, 146, 60), 4, 12, 0.4, 0.85);

            Border sep = new Border { Width = 1, Height = 18, Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), Margin = new Thickness(2, 0, 8, 0) };
            _spHostRemoteControls.Children.Add(_btnPermMouse);
            _spHostRemoteControls.Children.Add(_btnPermKeyboard);
            _spHostRemoteControls.Children.Add(_btnPermGamepad);
            _spHostRemoteControls.Children.Add(sep);

            _btnPanicRevoke = new Button
            {
                Content = "✕ Revoke All",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 0, 0),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                ToolTip = "Immediately revoke all remote access (" + (_settingsService.Settings.stream_panic_shortcut ?? "Ctrl+Shift+S") + ")",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(80, 239, 68, 68), Color.FromArgb(180, 239, 68, 68), Color.FromArgb(220, 239, 68, 68), Colors.White, 14)
            };
            _btnPanicRevoke.Click += (s, e) => RevokeRemoteControlSafeguard();
            UIStyles.AttachHoverGlow(_btnPanicRevoke, Color.FromRgb(239, 68, 68), 6, 16, 0.5, 0.95);
            _spHostRemoteControls.Children.Add(_btnPanicRevoke);

            _borderHostRemoteDock.Child = _spHostRemoteControls;

            // Consent Prompt Card
            _consentPromptCard = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromArgb(245, 10, 14, 22)),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromRgb(168, 85, 247), Color.FromRgb(0, 229, 255)),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 0, 0, 6),
                HorizontalAlignment = HorizontalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 3, Opacity = 0.85, Color = Color.FromRgb(168, 85, 247) }
            };

            var spConsent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _lblConsentPromptText = new TextBlock
            {
                Text = "👤 Peer requested Remote Control",
                Foreground = Brushes.White,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };

            var btnAllowMouse = new Button
            {
                Content = "🖱️ Mouse",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                ToolTip = "Allow Mouse Control Only",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 0, 229, 255), Color.FromArgb(90, 0, 229, 255), Color.FromArgb(130, 0, 229, 255), Color.FromRgb(0, 229, 255), 14)
            };
            btnAllowMouse.Click += (s, e) => AllowControlConsent(1);
            UIStyles.AttachHoverGlow(btnAllowMouse, Color.FromRgb(0, 229, 255), 4, 12, 0.4, 0.85);

            var btnAllowKeyboard = new Button
            {
                Content = "⌨️ Keyboard",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                ToolTip = "Allow Keyboard Control Only",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 168, 85, 247), Color.FromArgb(90, 168, 85, 247), Color.FromArgb(130, 168, 85, 247), Color.FromRgb(168, 85, 247), 14)
            };
            btnAllowKeyboard.Click += (s, e) => AllowControlConsent(2);
            UIStyles.AttachHoverGlow(btnAllowKeyboard, Color.FromRgb(168, 85, 247), 4, 12, 0.4, 0.85);

            var btnAllowGamepad = new Button
            {
                Content = "🎮 Controller",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                ToolTip = "Allow Controller Control Only",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 251, 146, 60), Color.FromArgb(90, 251, 146, 60), Color.FromArgb(130, 251, 146, 60), Color.FromRgb(251, 146, 60), 14)
            };
            btnAllowGamepad.Click += (s, e) => AllowControlConsent(4);
            UIStyles.AttachHoverGlow(btnAllowGamepad, Color.FromRgb(251, 146, 60), 4, 12, 0.4, 0.85);

            var btnAllowAll = new Button
            {
                Content = "✓ Give All",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                ToolTip = "Allow Mouse, Keyboard, and Controller",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(60, 74, 222, 128), Color.FromArgb(120, 74, 222, 128), Color.FromArgb(160, 74, 222, 128), Colors.White, 14)
            };
            btnAllowAll.Click += (s, e) => AllowControlConsent(7);
            UIStyles.AttachHoverGlow(btnAllowAll, Color.FromRgb(74, 222, 128), 6, 16, 0.5, 0.95);

            Border sepConsent = new Border { Width = 1, Height = 18, Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), Margin = new Thickness(2, 0, 8, 0) };

            var btnDeny = new Button
            {
                Content = "✕ Deny",
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                ToolTip = "Deny Control Request",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(50, 239, 68, 68), Color.FromArgb(140, 239, 68, 68), Color.FromArgb(180, 239, 68, 68), Colors.White, 14)
            };
            btnDeny.Click += (s, e) => DenyControlConsent();
            UIStyles.AttachHoverGlow(btnDeny, Color.FromRgb(239, 68, 68), 6, 16, 0.5, 0.95);

            spConsent.Children.Add(_lblConsentPromptText);
            spConsent.Children.Add(btnAllowMouse);
            spConsent.Children.Add(btnAllowKeyboard);
            spConsent.Children.Add(btnAllowGamepad);
            spConsent.Children.Add(btnAllowAll);
            spConsent.Children.Add(sepConsent);
            spConsent.Children.Add(btnDeny);
            _consentPromptCard.Child = spConsent;

            playerContainerBorder.Child = playerStageGrid;
            streamMainGrid.Children.Add(playerContainerBorder);
            Grid.SetRow(playerContainerBorder, 1);

            // Row 2: Host Control Bar & Consent Card
            var spHostControlRow = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 4)
            };
            spHostControlRow.Children.Add(_consentPromptCard);
            spHostControlRow.Children.Add(_borderHostRemoteDock);
            streamMainGrid.Children.Add(spHostControlRow);
            Grid.SetRow(spHostControlRow, 2);

            streamMainBorder.Child = streamMainGrid;
            _streamGrid.Children.Add(streamMainBorder);
            Grid.SetColumn(streamMainBorder, 0);

            BuildStreamSidebar();
        }

        private void BuildStreamStandbyOverlay(Grid container)
        {
            StackPanel spCenter = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16)
            };

            var tvIcon = UIStyles.CreateTvIcon(new SolidColorBrush(Color.FromRgb(0, 229, 255)), 36);
            tvIcon.HorizontalAlignment = HorizontalAlignment.Center;
            tvIcon.Margin = new Thickness(0, 0, 0, 10);
            spCenter.Children.Add(tvIcon);

            TextBlock tbTitle = new TextBlock
            {
                Text = "Live Screen Watching",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 14.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 3)
            };
            spCenter.Children.Add(tbTitle);

            TextBlock tbSubtitle = new TextBlock
            {
                Text = "Enter a stream code or pick a friend below to start watching",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205)),
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 14)
            };
            spCenter.Children.Add(tbSubtitle);

            Border pillBorder = new Border
            {
                Width = 220,
                Height = 38,
                CornerRadius = new CornerRadius(19),
                Background = new SolidColorBrush(Color.FromArgb(245, 13, 17, 26)),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(200, 168, 85, 247), Color.FromArgb(180, 0, 229, 255)),
                BorderThickness = new Thickness(1.4),
                Padding = new Thickness(12, 2, 4, 2),
                HorizontalAlignment = HorizontalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.55, Color = Color.FromRgb(138, 92, 246) }
            };

            Grid gPill = new Grid();
            gPill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gPill.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _txtStreamTargetCode = new TextBox
            {
                Height = 30,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                CaretBrush = new SolidColorBrush(Color.FromRgb(0, 229, 255))
            };
            _txtStreamTargetCode.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    string target = _txtStreamTargetCode.Text.Trim();
                    if (!string.IsNullOrEmpty(target)) WatchStream(target);
                }
            };

            _btnStreamWatchCode = new Button
            {
                Content = UIStyles.CreateTvIcon(Brushes.White, 13),
                Width = 30,
                Height = 30,
                ToolTip = "Watch Stream",
                Style = UIStyles.CreateGradientButtonStyle(
                    new SolidColorBrush(Color.FromArgb(200, 0, 180, 216)),
                    new SolidColorBrush(Color.FromArgb(240, 0, 220, 255)),
                    new SolidColorBrush(Color.FromArgb(255, 0, 220, 255)),
                    Colors.White, 15)
            };
            _btnStreamWatchCode.Click += (s, e) =>
            {
                string target = _txtStreamTargetCode.Text.Trim();
                if (!string.IsNullOrEmpty(target)) WatchStream(target);
            };
            UIStyles.AttachHoverGlow(_btnStreamWatchCode, Color.FromRgb(0, 229, 255), 8, 20, 0.6, 1.0);

            gPill.Children.Add(_txtStreamTargetCode);
            Grid.SetColumn(_txtStreamTargetCode, 0);
            gPill.Children.Add(_btnStreamWatchCode);
            Grid.SetColumn(_btnStreamWatchCode, 1);
            pillBorder.Child = gPill;
            spCenter.Children.Add(pillBorder);

            // 5x2 Friends Grid in Stream View
            var svStandbyFriends = new ScrollViewer
            {
                MaxHeight = 200,
                MaxWidth = 520,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Style = UIStyles.CreateModernScrollViewerStyle(),
                Margin = new Thickness(0, 12, 0, 0)
            };

            _ugStreamStandbyFriends = new UniformGrid
            {
                Columns = 5,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            svStandbyFriends.Content = _ugStreamStandbyFriends;
            spCenter.Children.Add(svStandbyFriends);

            container.Children.Add(spCenter);
        }

        private void BuildStreamSidebar()
        {
            Border sidebarBorder = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Color.FromArgb(220, 10, 14, 22)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(110, 55, 75, 110)),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };

            Grid sidebarGrid = new Grid { Margin = new Thickness(12, 10, 12, 10) };
            sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Friends header
            sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(100) }); // Friends list
            sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Divider
            sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Chat header
            sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Chat messages
            sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Chat input

            // 1. Friends Header
            Grid fHeader = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            fHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock tbFTitle = new TextBlock { Text = "👥  Friends & Contacts", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12 };
            fHeader.Children.Add(tbFTitle);
            Grid.SetColumn(tbFTitle, 0);

            sidebarGrid.Children.Add(fHeader);
            Grid.SetRow(fHeader, 0);

            // 2. Friends ScrollViewer
            ScrollViewer svFriends = new ScrollViewer
            {
                Style = UIStyles.CreateModernScrollViewerStyle(),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 0, 0, 6)
            };
            _spStreamSidebarFriends = new StackPanel();
            svFriends.Content = _spStreamSidebarFriends;
            sidebarGrid.Children.Add(svFriends);
            Grid.SetRow(svFriends, 1);

            // 3. Divider
            Border divider = new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                Margin = new Thickness(0, 4, 0, 6)
            };
            sidebarGrid.Children.Add(divider);
            Grid.SetRow(divider, 2);

            // 4. Chat Header
            Grid chatHeader = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            chatHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            chatHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock tbChatTitle = new TextBlock { Text = "💬  Stream Chat", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12 };
            _lblStreamChatStatus = new TextBlock { Text = "○ Offline", Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205)), FontSize = 10 };
            chatHeader.Children.Add(tbChatTitle);
            Grid.SetColumn(tbChatTitle, 0);
            chatHeader.Children.Add(_lblStreamChatStatus);
            Grid.SetColumn(_lblStreamChatStatus, 1);

            sidebarGrid.Children.Add(chatHeader);
            Grid.SetRow(chatHeader, 3);

            // 5. Chat Messages ScrollViewer
            _svStreamChat = new ScrollViewer
            {
                Style = UIStyles.CreateModernScrollViewerStyle(),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 2, 0, 6)
            };
            _spStreamChatMessages = new StackPanel();
            _svStreamChat.Content = _spStreamChatMessages;
            sidebarGrid.Children.Add(_svStreamChat);
            Grid.SetRow(_svStreamChat, 4);

            // 6. Chat Input Bar
            Border chatInputPill = new Border
            {
                Height = 38,
                CornerRadius = new CornerRadius(19),
                Background = new SolidColorBrush(Color.FromArgb(245, 14, 18, 28)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 55, 75, 110)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 2, 4, 2)
            };

            Grid gChatInput = new Grid();
            gChatInput.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gChatInput.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _txtStreamChatInput = new TextBox
            {
                Height = 30,
                FontSize = 11.5,
                Foreground = Brushes.White,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _txtStreamChatInput.KeyDown += (s, e) => { if (e.Key == Key.Enter) SendStreamChatMessage(); };

            var sendBrush = new LinearGradientBrush(Color.FromRgb(168, 85, 247), Color.FromRgb(0, 229, 255), new Point(0, 0), new Point(1, 1));
            _btnStreamSendChat = new Button
            {
                Content = "➤",
                Width = 28,
                Height = 28,
                FontSize = 11.5,
                Style = UIStyles.CreateGradientButtonStyle(sendBrush, sendBrush, sendBrush, Colors.White, 14)
            };
            _btnStreamSendChat.Click += (s, e) => SendStreamChatMessage();
            UIStyles.AttachHoverGlow(_btnStreamSendChat, Color.FromRgb(138, 92, 246), 6, 16, 0.5, 0.95);

            gChatInput.Children.Add(_txtStreamChatInput);
            Grid.SetColumn(_txtStreamChatInput, 0);
            gChatInput.Children.Add(_btnStreamSendChat);
            Grid.SetColumn(_btnStreamSendChat, 1);

            chatInputPill.Child = gChatInput;
            sidebarGrid.Children.Add(chatInputPill);
            Grid.SetRow(chatInputPill, 5);

            sidebarBorder.Child = sidebarGrid;
            _streamGrid.Children.Add(sidebarBorder);
            Grid.SetColumn(sidebarBorder, 1);
        }

        public void LoadStreamFriendsUI()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { LoadStreamFriendsUI(); })); } catch { }
                return;
            }

            if (_ugStreamStandbyFriends != null) _ugStreamStandbyFriends.Children.Clear();
            if (_spStreamSidebarFriends != null) _spStreamSidebarFriends.Children.Clear();

            var friends = _settingsService.Settings.friends ?? new List<FriendItem>();
            for (int i = 0; i < friends.Count; i++)
            {
                var friend = friends[i];
                Color accent = _satelliteAccentColors[i % _satelliteAccentColors.Length];

                if (_ugStreamStandbyFriends != null)
                {
                    var standbyCard = CreateStreamStandbyFriendCard(friend, accent);
                    _ugStreamStandbyFriends.Children.Add(standbyCard);
                }

                if (_spStreamSidebarFriends != null)
                {
                    var sidebarItem = CreateStreamSidebarFriendItem(friend, accent);
                    _spStreamSidebarFriends.Children.Add(sidebarItem);
                }
            }
        }

        private UIElement CreateStreamStandbyFriendCard(FriendItem friend, Color accent)
        {
            var border = new Border
            {
                Width = 92,
                Height = 88,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(200, 16, 20, 30)),
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(1.2),
                Margin = new Thickness(4),
                Padding = new Thickness(4),
                Cursor = Cursors.Hand
            };

            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

            var avatarBorder = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Color.FromArgb(245, 13, 17, 26)),
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(1.5),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 3)
            };

            string imgPath = !string.IsNullOrEmpty(friend.image) ? Path.Combine(_settingsService.FriendIconsDirectory, friend.image) : null;
            ImageSource srcImg = IconHelper.LoadBitmapImage(imgPath);
            if (srcImg != null)
            {
                var ell = new Ellipse { Width = 28, Height = 28, Fill = new ImageBrush(srcImg) { Stretch = Stretch.UniformToFill } };
                avatarBorder.Child = ell;
            }
            else
            {
                string letter = (!string.IsNullOrEmpty(friend.name) ? friend.name.Substring(0, 1) : "?").ToUpperInvariant();
                avatarBorder.Child = new TextBlock { Text = letter, Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            }

            var tbName = new TextBlock
            {
                Text = friend.name,
                Foreground = Brushes.White,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 82
            };

            var btnWatch = new Button
            {
                Content = "▶ Watch",
                Height = 20,
                Margin = new Thickness(0, 3, 0, 0),
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 0, 180, 216), Color.FromArgb(100, 0, 180, 216), Color.FromArgb(140, 0, 180, 216), Color.FromRgb(0, 229, 255), 10)
            };
            btnWatch.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(friend.download_code)) WatchStream(friend.download_code);
            };

            sp.Children.Add(avatarBorder);
            sp.Children.Add(tbName);
            sp.Children.Add(btnWatch);
            border.Child = sp;

            border.MouseLeftButtonDown += (s, e) =>
            {
                if (!string.IsNullOrEmpty(friend.download_code)) WatchStream(friend.download_code);
            };
            UIStyles.AttachHoverGlow(border, accent, 4, 14, 0.3, 0.85);

            return border;
        }

        private UIElement CreateStreamSidebarFriendItem(FriendItem friend, Color accent)
        {
            var border = new Border
            {
                Height = 38,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(120, 18, 22, 32)),
                Margin = new Thickness(0, 2, 0, 3),
                Padding = new Thickness(6, 2, 6, 2),
                Cursor = Cursors.Hand
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var avatarBorder = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = new SolidColorBrush(Color.FromArgb(245, 13, 17, 26)),
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(1.2),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            string imgPath = !string.IsNullOrEmpty(friend.image) ? Path.Combine(_settingsService.FriendIconsDirectory, friend.image) : null;
            ImageSource srcImg = IconHelper.LoadBitmapImage(imgPath);
            if (srcImg != null)
            {
                avatarBorder.Child = new Ellipse { Width = 22, Height = 22, Fill = new ImageBrush(srcImg) { Stretch = Stretch.UniformToFill } };
            }
            else
            {
                string letter = (!string.IsNullOrEmpty(friend.name) ? friend.name.Substring(0, 1) : "?").ToUpperInvariant();
                avatarBorder.Child = new TextBlock { Text = letter, Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            }
            grid.Children.Add(avatarBorder);
            Grid.SetColumn(avatarBorder, 0);

            var tbName = new TextBlock
            {
                Text = friend.name,
                Foreground = Brushes.White,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            grid.Children.Add(tbName);
            Grid.SetColumn(tbName, 1);

            var btnWatch = new Button
            {
                Content = "Watch",
                Height = 22,
                Padding = new Thickness(8, 0, 8, 0),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 0, 180, 216), Color.FromArgb(90, 0, 180, 216), Color.FromArgb(130, 0, 180, 216), Color.FromRgb(0, 229, 255), 11)
            };
            btnWatch.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(friend.download_code)) WatchStream(friend.download_code);
            };
            grid.Children.Add(btnWatch);
            Grid.SetColumn(btnWatch, 2);

            border.Child = grid;
            border.MouseLeftButtonDown += (s, e) =>
            {
                if (!string.IsNullOrEmpty(friend.download_code)) WatchStream(friend.download_code);
            };
            UIStyles.AttachHoverGlow(border, accent, 2, 10, 0.2, 0.7);

            return border;
        }

        private void ToggleSelfStreamWatch()
        {
            _isWatchingSelfStream = !_isWatchingSelfStream;
            if (_isWatchingSelfStream)
            {
                _streamStandbyOverlay.Visibility = Visibility.Collapsed;
                _playerOverlayControls.Visibility = Visibility.Visible;
                _lblStreamStatus.Text = "Watching Your Stream (Self-Preview)";
                _borderOutgoingPreview.BorderBrush = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                _borderOutgoingPreview.Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(74, 222, 128),
                    BlurRadius = 12,
                    ShadowDepth = 0,
                    Opacity = 0.9
                };
            }
            else
            {
                _borderOutgoingPreview.BorderBrush = new SolidColorBrush(Color.FromArgb(150, 0, 229, 255));
                _borderOutgoingPreview.Effect = null;
                if (_streamViewer == null || !_streamViewer.IsConnected)
                {
                    _streamStandbyOverlay.Visibility = Visibility.Visible;
                    _playerOverlayControls.Visibility = Visibility.Collapsed;
                    if (_imgStreamPlayer != null) _imgStreamPlayer.Source = null;
                }
                else
                {
                    _lblStreamStatus.Text = "Watching " + _streamViewer.ActiveCode;
                }
            }
        }

        private void OpenScreenPickerAndStartHost()
        {
            try
            {
                var modal = new ScreenPickerModal { Owner = this };
                if (modal.ShowDialog() == true && modal.SelectedSource != null)
                {
                    string code = _settingsService.Settings.code;
                    bool ok = _streamHost.Start(code, modal.SelectedSource, modal.SelectedFps, modal.SelectedQuality, modal.SelectedMaxDimension);
                    if (ok)
                    {
                        _lblOutgoingTitle.Text = string.Format("🟢 Sharing: {0}", modal.SelectedSource.Title);
                        _lblOutgoingTitle.Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                        if (_btnShareScreen != null) _btnShareScreen.Visibility = Visibility.Collapsed;
                        if (_btnStopShare != null) _btnStopShare.Visibility = Visibility.Visible;
                        if (_borderOutgoingPreview != null) _borderOutgoingPreview.Visibility = Visibility.Visible;
                        if (_borderHostRemoteDock != null) _borderHostRemoteDock.Visibility = Visibility.Visible;
                        if (_spHostRemoteControls != null) _spHostRemoteControls.Visibility = Visibility.Visible;
                        UpdateHostPermissionButtons();
                        SetStreamStatus("Broadcasting Screen Live!", Color.FromRgb(74, 222, 128));
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("OpenScreenPickerAndStartHost", ex);
            }
        }

        private void StopSharing()
        {
            try
            {
                _streamHost.Stop();
                _isWatchingSelfStream = false;
                _lblOutgoingTitle.Text = "Not Sharing";
                _lblOutgoingTitle.Foreground = new SolidColorBrush(Color.FromRgb(140, 155, 175));
                if (_btnShareScreen != null) _btnShareScreen.Visibility = Visibility.Visible;
                if (_btnStopShare != null) _btnStopShare.Visibility = Visibility.Collapsed;
                if (_borderHostRemoteDock != null) _borderHostRemoteDock.Visibility = Visibility.Collapsed;
                if (_spHostRemoteControls != null) _spHostRemoteControls.Visibility = Visibility.Collapsed;
                if (_consentPromptCard != null) _consentPromptCard.Visibility = Visibility.Collapsed;
                if (_borderOutgoingPreview != null)
                {
                    _borderOutgoingPreview.Visibility = Visibility.Collapsed;
                    _borderOutgoingPreview.BorderBrush = new SolidColorBrush(Color.FromArgb(150, 0, 229, 255));
                    _borderOutgoingPreview.Effect = null;
                }
                if (_fullscreenWindow != null)
                {
                    _fullscreenWindow.Close();
                    _fullscreenWindow = null;
                }
                if (_streamViewer == null || !_streamViewer.IsConnected)
                {
                    _streamStandbyOverlay.Visibility = Visibility.Visible;
                    _playerOverlayControls.Visibility = Visibility.Collapsed;
                    if (_imgStreamPlayer != null) _imgStreamPlayer.Source = null;
                }
                SetStreamStatus("Broadcast Stopped", Color.FromArgb(200, 200, 200, 200));
            }
            catch (Exception ex)
            {
                AppLogger.LogException("StopSharing", ex);
            }
        }

        private void WatchStream(string hostCode)
        {
            if (string.IsNullOrEmpty(hostCode)) return;
            string code = hostCode.Trim();

            // 1. If user entered their own code while sharing
            if (_streamHost != null && _streamHost.IsStreaming && string.Equals(code, _settingsService.Settings.code, StringComparison.OrdinalIgnoreCase))
            {
                _isWatchingSelfStream = true;
                _streamStandbyOverlay.Visibility = Visibility.Collapsed;
                _playerOverlayControls.Visibility = Visibility.Visible;
                _lblStreamStatus.Text = "Your Stream Preview";
                return;
            }

            _isWatchingSelfStream = false;
            if (_borderOutgoingPreview != null)
            {
                _borderOutgoingPreview.BorderBrush = new SolidColorBrush(Color.FromArgb(150, 0, 229, 255));
                _borderOutgoingPreview.Effect = null;
            }

            _streamStandbyOverlay.Visibility = Visibility.Collapsed;
            _playerOverlayControls.Visibility = Visibility.Visible;
            _lblStreamStatus.Text = "Connecting to " + code + "...";

            _chatService.ConnectRoom("streamchat_" + code, "Viewer");
            _streamViewer.Connect(code);
            UpdateViewerControlBadge();
        }

        private void DisconnectViewer()
        {
            _streamViewer.Disconnect();
            _isWatchingSelfStream = false;
            if (_fullscreenWindow != null)
            {
                _fullscreenWindow.Close();
                _fullscreenWindow = null;
            }
            _streamStandbyOverlay.Visibility = Visibility.Visible;
            _playerOverlayControls.Visibility = Visibility.Collapsed;
            if (_imgStreamPlayer != null) _imgStreamPlayer.Source = null;
            UpdateViewerControlBadge();
            SetStreamStatus("Disconnected from stream", Color.FromArgb(200, 200, 200, 200));
        }

        private void ToggleFullscreenStream()
        {
            if (_fullscreenWindow != null)
            {
                _fullscreenWindow.Close();
                _fullscreenWindow = null;
                if (_btnFullscreen != null) _btnFullscreen.Content = UIStyles.CreateFullscreenIcon(Brushes.White, 12);
                return;
            }

            var src = (_imgStreamPlayer != null) ? _imgStreamPlayer.Source : null;
            string title = (_lblStreamStatus != null) ? _lblStreamStatus.Text : "Live Stream";
            _fullscreenWindow = new StreamFullscreenWindow(this, _streamViewer, src, title, () =>
            {
                _fullscreenWindow = null;
                if (_btnFullscreen != null) _btnFullscreen.Content = UIStyles.CreateFullscreenIcon(Brushes.White, 12);
            });
            _fullscreenWindow.Show();
            if (_btnFullscreen != null) _btnFullscreen.Content = UIStyles.CreateExitFullscreenIcon(Brushes.White, 12);
        }

        private void TogglePopoutWindow()
        {
            if (_popoutWindow != null && _popoutWindow.IsLoaded)
            {
                _popoutWindow.Close();
                _popoutWindow = null;
                return;
            }

            _popoutWindow = new Window
            {
                Title = "iMShare Stream Player",
                Width = 960,
                Height = 540,
                MinWidth = 400,
                MinHeight = 225,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };

            var popRootBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(245, 7, 9, 14)),
                BorderBrush = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(1.5),
                ClipToBounds = true
            };

            var popGrid = new Grid();

            _imgPopoutPlayer = new Image
            {
                Source = _imgStreamPlayer != null ? _imgStreamPlayer.Source : null,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(_imgPopoutPlayer, BitmapScalingMode.LowQuality);
            popGrid.Children.Add(_imgPopoutPlayer);

            var popTopBar = new Border
            {
                Height = 36,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(220, 10, 14, 22)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 0, 8, 0),
                Margin = new Thickness(10, 8, 10, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Opacity = 0.0
            };

            var gTop = new Grid();
            gTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var spTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            spTitle.Children.Add(new TextBlock { Text = "📡 iMShare Stream", Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            gTop.Children.Add(spTitle);
            Grid.SetColumn(spTitle, 0);

            var spBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnClosePop = new Button
            {
                Content = UIStyles.CreateCloseIcon(Brushes.White, 10),
                Width = 24,
                Height = 24,
                ToolTip = "Close Popout",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(60, 239, 68, 68), Color.FromArgb(160, 239, 68, 68), Color.FromArgb(220, 239, 68, 68), Colors.White, 12)
            };
            btnClosePop.Click += (s, e) => { _popoutWindow.Close(); };
            UIStyles.AttachHoverGlow(btnClosePop, Color.FromRgb(239, 68, 68), 4, 12, 0.5, 0.95);

            spBtns.Children.Add(btnClosePop);
            gTop.Children.Add(spBtns);
            Grid.SetColumn(spBtns, 1);

            popTopBar.Child = gTop;
            popGrid.Children.Add(popTopBar);

            // Hover fade-in / fade-out animations for border and top bar
            popRootBorder.MouseEnter += (s, e) =>
            {
                popRootBorder.BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(200, 168, 85, 247), Color.FromArgb(200, 0, 229, 255));
                var anim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150));
                popTopBar.BeginAnimation(UIElement.OpacityProperty, anim);
            };

            popRootBorder.MouseLeave += (s, e) =>
            {
                popRootBorder.BorderBrush = new SolidColorBrush(Colors.Transparent);
                var anim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(200));
                popTopBar.BeginAnimation(UIElement.OpacityProperty, anim);
            };

            popRootBorder.MouseDown += (s, e) =>
            {
                if (e.ChangedButton == MouseButton.Left)
                {
                    if (e.ClickCount == 2)
                    {
                        _popoutWindow.WindowState = _popoutWindow.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                    }
                    else
                    {
                        _popoutWindow.DragMove();
                    }
                }
            };

            popRootBorder.Child = popGrid;
            _popoutWindow.Content = popRootBorder;
            _popoutWindow.Closed += (s, e) =>
            {
                _popoutWindow = null;
                _imgPopoutPlayer = null;
            };
            _popoutWindow.Show();
        }

        private async void SendStreamChatMessage()
        {
            try
            {
                if (_txtStreamChatInput == null) return;
                string text = _txtStreamChatInput.Text.Trim();
                if (string.IsNullOrEmpty(text)) return;
                _txtStreamChatInput.Clear();

                string targetCode = (_streamViewer != null && _streamViewer.IsConnected) ? _streamViewer.ActiveCode : _settingsService.Settings.code;
                string room = "streamchat_" + targetCode;
                _chatService.ConnectRoom(room, "User");
                await _chatService.SendMessageAsync(text);
            }
            catch { }
        }

        private void SetStreamStatus(string text, Color color)
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { SetStreamStatus(text, color); })); } catch { }
                return;
            }
            if (_lblTitleStatus != null) _lblTitleStatus.Text = text;
            if (_statusDot != null) _statusDot.Fill = new SolidColorBrush(color);
            ScheduleStatusReset(3);
        }

        private void OnStreamHostStatusChanged(string status)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_streamHost != null && _streamHost.IsStreaming && _streamHost.TargetSource != null)
                {
                    _lblOutgoingTitle.Text = string.Format("🟢 {0} ({1})", _streamHost.TargetSource.Title, _streamHost.ViewerCount);
                    _lblOutgoingTitle.Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                }
            }));
        }

        private void OnLocalFrameCaptured(byte[] frameBytes)
        {
            if (_streamHost == null || !_streamHost.IsStreaming || frameBytes == null || frameBytes.Length == 0) return;

            // 1. If self-watching is active on main stage
            if (_isWatchingSelfStream && Interlocked.CompareExchange(ref _localRenderDispatchPending, 1, 0) == 0)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        using (var ms = new MemoryStream(frameBytes, false))
                        {
                            var bi = new BitmapImage();
                            bi.BeginInit();
                            bi.CacheOption = BitmapCacheOption.OnLoad;
                            bi.StreamSource = ms;
                            bi.EndInit();
                            bi.Freeze();
                            _latestLocalFrame = bi;

                            Dispatcher.BeginInvoke(new Action(delegate
                            {
                                try
                                {
                                    var f = _latestLocalFrame;
                                    if (f != null && _isWatchingSelfStream)
                                    {
                                        if (_imgStreamPlayer != null) _imgStreamPlayer.Source = f;
                                        if (_popoutWindow != null && _imgPopoutPlayer != null) _imgPopoutPlayer.Source = f;
                                        if (_fullscreenWindow != null) _fullscreenWindow.UpdateFrame(f, f.PixelWidth, f.PixelHeight, _streamHost.TargetFps, 0);
                                    }
                                }
                                finally
                                {
                                    _localRenderDispatchPending = 0;
                                }
                            }));
                        }
                    }
                    catch
                    {
                        _localRenderDispatchPending = 0;
                    }
                });
            }

            // 2. Throttled update for tiny 52x32 thumbnail (3 FPS, decoded on background thread)
            if (!_isWatchingSelfStream && _borderOutgoingPreview != null && _borderOutgoingPreview.Visibility == Visibility.Visible && (DateTime.UtcNow - _lastThumbPreviewUpdate).TotalMilliseconds >= 333)
            {
                _lastThumbPreviewUpdate = DateTime.UtcNow;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        using (var ms = new MemoryStream(frameBytes, false))
                        {
                            var bi = new BitmapImage();
                            bi.BeginInit();
                            bi.DecodePixelWidth = 80;
                            bi.CacheOption = BitmapCacheOption.OnLoad;
                            bi.StreamSource = ms;
                            bi.EndInit();
                            bi.Freeze();

                            Dispatcher.BeginInvoke(new Action(delegate
                            {
                                if (_imgOutgoingPreview != null && !_isWatchingSelfStream) _imgOutgoingPreview.Source = bi;
                            }));
                        }
                    }
                    catch { }
                });
            }
        }

        private void OnReverseFrameReceived(byte[] frameBytes)
        {
            try
            {
                using (var ms = new MemoryStream(frameBytes, false))
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = ms;
                    bi.EndInit();
                    bi.Freeze();

                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_imgStreamPlayer != null)
                        {
                            _imgStreamPlayer.Source = bi;
                            _streamStandbyOverlay.Visibility = Visibility.Collapsed;
                            _playerOverlayControls.Visibility = Visibility.Visible;
                            _lblStreamStatus.Text = "Friend's Share";
                        }
                        if (_fullscreenWindow != null)
                        {
                            _fullscreenWindow.UpdateFrame(bi, bi.PixelWidth, bi.PixelHeight, 30, 0);
                        }
                    }));
                }
            }
            catch { }
        }

        private void OnStreamViewerFrameReceived(BitmapSource frame, int width, int height, long bytes)
        {
            _latestViewerFrame = frame;
            if (Interlocked.CompareExchange(ref _renderDispatchPending, 1, 0) == 0)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate
                {
                    _renderDispatchPending = 0;
                    var f = _latestViewerFrame;
                    if (f == null || _isWatchingSelfStream) return;

                    if (_streamStandbyOverlay != null && _streamStandbyOverlay.Visibility != Visibility.Collapsed)
                    {
                        _streamStandbyOverlay.Visibility = Visibility.Collapsed;
                    }
                    if (_playerOverlayControls != null && _playerOverlayControls.Visibility != Visibility.Visible)
                    {
                        _playerOverlayControls.Visibility = Visibility.Visible;
                    }
                    if (_imgStreamPlayer != null) _imgStreamPlayer.Source = f;
                    if (_popoutWindow != null && _imgPopoutPlayer != null) _imgPopoutPlayer.Source = f;
                    if (_fullscreenWindow != null)
                    {
                        _fullscreenWindow.UpdateFrame(f, f.PixelWidth, f.PixelHeight, _streamViewer != null ? _streamViewer.CurrentFps : 30, _streamViewer != null ? _streamViewer.CurrentBitrateKbps : 0);
                    }
                    if (_lblStreamMetrics != null && _streamViewer != null)
                    {
                        _lblStreamMetrics.Text = string.Format("{0:0} FPS • {1:0.0} Mb/s", _streamViewer != null ? _streamViewer.CurrentFps : 30, (_streamViewer != null ? _streamViewer.CurrentBitrateKbps : 0) / 1024.0);
                    }
                }));
            }
        }

        private void OnStreamViewerStatusChanged(string status)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_lblStreamStatus != null) _lblStreamStatus.Text = status;
            }));
        }

        private void OnStreamViewerConnected(string code)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _lblStreamStatus.Text = code;
                UpdateViewerControlBadge();
                SetStreamStatus("Connected to stream!", Color.FromRgb(74, 222, 128));
            }));
        }

        private void OnStreamViewerDisconnected()
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _streamStandbyOverlay.Visibility = Visibility.Visible;
                _playerOverlayControls.Visibility = Visibility.Collapsed;
                if (_imgStreamPlayer != null) _imgStreamPlayer.Source = null;
                UpdateViewerControlBadge();
                SetStreamStatus("Stream disconnected", Color.FromArgb(200, 200, 200, 200));
            }));
        }

        private bool CalculateNormalizedCoordinates(Point pos, Image img, out double normX, out double normY)
        {
            normX = 0;
            normY = 0;
            if (img.Source == null || img.ActualWidth <= 0 || img.ActualHeight <= 0) return false;

            double srcW = img.Source.Width;
            double srcH = img.Source.Height;
            if (srcW <= 0 || srcH <= 0) return false;

            double scale = Math.Min(img.ActualWidth / srcW, img.ActualHeight / srcH);
            double renderW = srcW * scale;
            double renderH = srcH * scale;

            double offsetX = (img.ActualWidth - renderW) / 2.0;
            double offsetY = (img.ActualHeight - renderH) / 2.0;

            if (pos.X < offsetX || pos.X > offsetX + renderW || pos.Y < offsetY || pos.Y > offsetY + renderH)
                return false;

            normX = Math.Max(0.0, Math.Min(1.0, (pos.X - offsetX) / renderW));
            normY = Math.Max(0.0, Math.Min(1.0, (pos.Y - offsetY) / renderH));
            return true;
        }

        private void UpdateHostPermissionButtons()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { UpdateHostPermissionButtons(); })); } catch { }
                return;
            }

            if (_streamHost == null) return;

            if (_btnPermMouse != null)
            {
                _btnPermMouse.Content = _streamHost.AllowMouse ? "🖱️ Mouse: ON" : "🖱️ Mouse: OFF";
                _btnPermMouse.BorderBrush = _streamHost.AllowMouse ? new SolidColorBrush(Color.FromRgb(0, 229, 255)) : new SolidColorBrush(Color.FromArgb(80, 100, 120, 150));
                _btnPermMouse.Background = _streamHost.AllowMouse ? new SolidColorBrush(Color.FromArgb(100, 0, 229, 255)) : new SolidColorBrush(Color.FromArgb(25, 255, 255, 255));
                _btnPermMouse.Opacity = _streamHost.AllowMouse ? 1.0 : 0.65;
            }

            if (_btnPermKeyboard != null)
            {
                _btnPermKeyboard.Content = _streamHost.AllowKeyboard ? "⌨️ Keyboard: ON" : "⌨️ Keyboard: OFF";
                _btnPermKeyboard.BorderBrush = _streamHost.AllowKeyboard ? new SolidColorBrush(Color.FromRgb(168, 85, 247)) : new SolidColorBrush(Color.FromArgb(80, 100, 120, 150));
                _btnPermKeyboard.Background = _streamHost.AllowKeyboard ? new SolidColorBrush(Color.FromArgb(100, 168, 85, 247)) : new SolidColorBrush(Color.FromArgb(25, 255, 255, 255));
                _btnPermKeyboard.Opacity = _streamHost.AllowKeyboard ? 1.0 : 0.65;
            }

            if (_btnPermGamepad != null)
            {
                _btnPermGamepad.Content = _streamHost.AllowGamepad ? "🎮 Controller: ON" : "🎮 Controller: OFF";
                _btnPermGamepad.BorderBrush = _streamHost.AllowGamepad ? new SolidColorBrush(Color.FromRgb(251, 146, 60)) : new SolidColorBrush(Color.FromArgb(80, 100, 120, 150));
                _btnPermGamepad.Background = _streamHost.AllowGamepad ? new SolidColorBrush(Color.FromArgb(100, 251, 146, 60)) : new SolidColorBrush(Color.FromArgb(25, 255, 255, 255));
                _btnPermGamepad.Opacity = _streamHost.AllowGamepad ? 1.0 : 0.65;
            }

            if (_borderHostRemoteDock != null)
            {
                _borderHostRemoteDock.Visibility = _streamHost.IsStreaming ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void UpdateViewerControlBadge()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { UpdateViewerControlBadge(); })); } catch { }
                return;
            }

            if (_streamViewer == null || !_streamViewer.IsConnected)
            {
                if (_borderViewerControlBadge != null) _borderViewerControlBadge.Visibility = Visibility.Collapsed;
                if (_btnViewerReqControl != null) _btnViewerReqControl.Visibility = Visibility.Visible;
                return;
            }

            bool hasAny = _streamViewer.CanSendMouse || _streamViewer.CanSendKeyboard || _streamViewer.CanSendGamepad;
            if (_borderViewerControlBadge != null)
            {
                _borderViewerControlBadge.Visibility = hasAny ? Visibility.Visible : Visibility.Collapsed;
                if (hasAny && _lblViewerControlBadge != null)
                {
                    var activeList = new List<string>();
                    if (_streamViewer.CanSendMouse) activeList.Add("🖱️");
                    if (_streamViewer.CanSendKeyboard) activeList.Add("⌨️");
                    if (_streamViewer.CanSendGamepad) activeList.Add("🎮");
                    _lblViewerControlBadge.Text = "⚡ Control: " + string.Join(" ", activeList.ToArray());
                }
            }

            if (_btnViewerReqControl != null)
            {
                _btnViewerReqControl.Visibility = hasAny ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private void OnStreamControlRequested(string viewerName, byte mask, Action<bool> callback)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _pendingConsentCallback = callback;
                if (_lblConsentPromptText != null)
                {
                    _lblConsentPromptText.Text = string.Format("👤 {0} requested Remote Control", string.IsNullOrEmpty(viewerName) ? "Friend" : viewerName);
                }
                if (_consentPromptCard != null) _consentPromptCard.Visibility = Visibility.Visible;
                if (_borderHostRemoteDock != null) _borderHostRemoteDock.Visibility = Visibility.Visible;
                SetStreamStatus(string.Format("👤 {0} requested Remote Control!", string.IsNullOrEmpty(viewerName) ? "Friend" : viewerName), Color.FromRgb(0, 229, 255));
            }));
        }

        private void AllowControlConsent(byte mask)
        {
            if (_consentPromptCard != null) _consentPromptCard.Visibility = Visibility.Collapsed;
            if (_streamHost != null)
            {
                bool allowMouse = (mask & 0x01) != 0;
                bool allowKb = (mask & 0x02) != 0;
                bool allowPad = (mask & 0x04) != 0;
                _streamHost.SetPermissions(allowMouse, allowKb, allowPad);
                UpdateHostPermissionButtons();
            }
            if (_borderHostRemoteDock != null) _borderHostRemoteDock.Visibility = Visibility.Visible;
            if (_pendingConsentCallback != null)
            {
                try { _pendingConsentCallback(true); } catch { }
                _pendingConsentCallback = null;
            }
            SetStreamStatus("Granted remote control access", Color.FromRgb(74, 222, 128));
        }

        private void DenyControlConsent()
        {
            if (_consentPromptCard != null) _consentPromptCard.Visibility = Visibility.Collapsed;
            if (_pendingConsentCallback != null)
            {
                try { _pendingConsentCallback(false); } catch { }
                _pendingConsentCallback = null;
            }
            SetStreamStatus("Declined remote control request", Color.FromArgb(200, 200, 200, 200));
        }

        private void OnStreamHostPermissionsChanged(bool mouse, bool keyboard, bool gamepad)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                UpdateHostPermissionButtons();
            }));
        }

        private void OnStreamViewerPermissionsUpdated(bool mouse, bool keyboard, bool gamepad)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                UpdateViewerControlBadge();
                if (mouse || keyboard || gamepad)
                {
                    SetStreamStatus("Remote control enabled by host!", Color.FromRgb(74, 222, 128));
                }
            }));
        }

        private void OnStreamViewerControlRevoked()
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                UpdateViewerControlBadge();
                SetStreamStatus("Remote control was revoked by host (view-only)", Color.FromRgb(239, 68, 68));
            }));
        }

        private void RevokeRemoteControlSafeguard()
        {
            if (_streamHost != null && _streamHost.IsStreaming)
            {
                _streamHost.RevokeAllRemoteAccess();
                UpdateHostPermissionButtons();
                if (_consentPromptCard != null) _consentPromptCard.Visibility = Visibility.Collapsed;
                SetStreamStatus("🛡️ Safe-Guard: Remote access revoked • View-Only mode", Color.FromRgb(239, 68, 68));
                AppLogger.Log("Safe-guard panic shortcut triggered: all remote control revoked.");
            }
        }

        private bool IsPanicShortcutPressed(KeyEventArgs e)
        {
            string shortcut = _settingsService.Settings.stream_panic_shortcut ?? "Ctrl+Shift+S";
            bool needCtrl = shortcut.IndexOf("Ctrl", StringComparison.OrdinalIgnoreCase) >= 0;
            bool needShift = shortcut.IndexOf("Shift", StringComparison.OrdinalIgnoreCase) >= 0;
            bool needAlt = shortcut.IndexOf("Alt", StringComparison.OrdinalIgnoreCase) >= 0;

            bool ctrlPressed = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shiftPressed = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            bool altPressed = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

            if (needCtrl != ctrlPressed || needShift != shiftPressed || needAlt != altPressed)
                return false;

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            string keyStr = key.ToString();

            string[] parts = shortcut.Split(new char[] { '+', '-', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0)
            {
                string targetKey = parts[parts.Length - 1].Trim();
                if (keyStr.Equals(targetKey, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (IsPanicShortcutPressed(e))
            {
                RevokeRemoteControlSafeguard();
                e.Handled = true;
                return;
            }

            if (_currentMode == "upload" && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && e.Key == Key.V)
            {
                if (!(Keyboard.FocusedElement is TextBoxBase) && !(Keyboard.FocusedElement is PasswordBox))
                {
                    try
                    {
                        if (Clipboard.ContainsFileDropList())
                        {
                            var drop = Clipboard.GetFileDropList();
                            var pasted = new List<string>();
                            foreach (string p in drop)
                            {
                                if (!string.IsNullOrEmpty(p)) pasted.Add(p);
                            }
                            if (pasted.Count > 0)
                            {
                                AddPathsToUploadQueue(pasted);
                                e.Handled = true;
                                return;
                            }
                        }
                    }
                    catch { }
                }
            }

            if (e.Key == Key.F11 && _currentMode == "stream")
            {
                ToggleFullscreenStream();
                e.Handled = true;
                return;
            }

            if (_currentMode == "stream" && _streamViewer != null && _streamViewer.IsConnected && _streamViewer.CanSendKeyboard)
            {
                if (_txtStreamChatInput != null && _txtStreamChatInput.IsFocused) return;
                if (_txtStreamTargetCode != null && _txtStreamTargetCode.IsFocused) return;

                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.LWin || key == Key.RWin) return;
                int vk = KeyInterop.VirtualKeyFromKey(key);
                if (vk > 0 && vk != 0x5B && vk != 0x5C)
                {
                    _streamViewer.SendKeyDown((ushort)vk, 0);
                    e.Handled = true;
                }
            }
        }

        private void MainWindow_PreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (_currentMode == "stream" && _streamViewer != null && _streamViewer.IsConnected && _streamViewer.CanSendKeyboard)
            {
                if (_txtStreamChatInput != null && _txtStreamChatInput.IsFocused) return;
                if (_txtStreamTargetCode != null && _txtStreamTargetCode.IsFocused) return;

                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.LWin || key == Key.RWin) return;
                int vk = KeyInterop.VirtualKeyFromKey(key);
                if (vk > 0 && vk != 0x5B && vk != 0x5C)
                {
                    _streamViewer.SendKeyUp((ushort)vk, 0);
                    e.Handled = true;
                }
            }
        }
        #endregion

        public void SwitchMode(string mode)
        {
            _currentMode = mode.ToLowerInvariant();
            if (_currentMode == "upload")
            {
                if (_downloadGrid != null) _downloadGrid.Visibility = Visibility.Collapsed;
                if (_streamGrid != null) _streamGrid.Visibility = Visibility.Collapsed;
                if (_uploadGrid != null) _uploadGrid.Visibility = Visibility.Visible;
                _lblTitle.Text = "Upload";
                _btnSwitchMode.Content = "⇄  Download";
                _rootBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(70, 168, 85, 247));
                _btnSwitchMode.Style = UIStyles.CreateGradientButtonStyle(
                    new SolidColorBrush(Color.FromArgb(45, 156, 106, 222)),
                    new SolidColorBrush(Color.FromArgb(85, 156, 106, 222)),
                    new SolidColorBrush(Color.FromArgb(120, 156, 106, 222)),
                    Color.FromRgb(185, 135, 255), 8);
                UIStyles.AttachHoverGlow(_btnSwitchMode, Color.FromRgb(185, 135, 255), 4, 12, 0.30, 0.65);

                if (_btnStream != null)
                {
                    _btnStream.Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(24, 255, 255, 255), Color.FromArgb(52, 255, 255, 255), Color.FromArgb(80, 255, 255, 255), Colors.White, 6);
                    UIStyles.AttachHoverGlow(_btnStream, Color.FromRgb(168, 85, 247), 2, 10, 0.2, 0.6);
                }

                string code = _settingsService.Settings.code;
                if (!string.IsNullOrEmpty(code)) _chatService.ConnectRoom(code, "Sender");

                if (!_isUploadWorking && _uploadQueue.Count > 0)
                {
                    ProcessNextUpload();
                }
            }
            else if (_currentMode == "stream")
            {
                if (_uploadGrid != null) _uploadGrid.Visibility = Visibility.Collapsed;
                if (_downloadGrid != null) _downloadGrid.Visibility = Visibility.Collapsed;
                if (_streamGrid != null) _streamGrid.Visibility = Visibility.Visible;
                _lblTitle.Text = "Stream & Watch";
                _rootBorder.BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(160, 168, 85, 247), Color.FromArgb(140, 0, 229, 255));

                if (_btnStream != null)
                {
                    _btnStream.Style = UIStyles.CreateGradientButtonStyle(
                        new SolidColorBrush(Color.FromArgb(140, 168, 85, 247)),
                        new SolidColorBrush(Color.FromArgb(200, 168, 85, 247)),
                        new SolidColorBrush(Color.FromArgb(240, 168, 85, 247)),
                        Colors.White, 15);
                    _btnStream.Effect = new DropShadowEffect
                    {
                        Color = Color.FromRgb(168, 85, 247),
                        BlurRadius = 18,
                        ShadowDepth = 0,
                        Opacity = 0.90
                    };
                }

                string code = _settingsService.Settings.code;
                if (!string.IsNullOrEmpty(code)) _chatService.ConnectRoom("streamchat_" + code, "User");

                LoadStreamFriendsUI();

                if (!string.IsNullOrEmpty(_initialStreamTargetCode))
                {
                    string target = _initialStreamTargetCode;
                    _initialStreamTargetCode = null;
                    WatchStream(target);
                }
            }
            else
            {
                if (_uploadGrid != null) _uploadGrid.Visibility = Visibility.Collapsed;
                if (_streamGrid != null) _streamGrid.Visibility = Visibility.Collapsed;
                if (_downloadGrid != null) _downloadGrid.Visibility = Visibility.Visible;
                _lblTitle.Text = "Download";
                _btnSwitchMode.Content = "⇄  Upload";
                _rootBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(70, 0, 210, 245));
                _btnSwitchMode.Style = UIStyles.CreateGradientButtonStyle(
                    new SolidColorBrush(Color.FromArgb(45, 0, 180, 216)),
                    new SolidColorBrush(Color.FromArgb(85, 0, 180, 216)),
                    new SolidColorBrush(Color.FromArgb(120, 0, 180, 216)),
                    Color.FromRgb(0, 210, 245), 8);
                UIStyles.AttachHoverGlow(_btnSwitchMode, Color.FromRgb(0, 210, 245), 4, 12, 0.30, 0.65);

                if (_btnStream != null)
                {
                    _btnStream.Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(24, 255, 255, 255), Color.FromArgb(52, 255, 255, 255), Color.FromArgb(80, 255, 255, 255), Colors.White, 6);
                    UIStyles.AttachHoverGlow(_btnStream, Color.FromRgb(168, 85, 247), 2, 10, 0.2, 0.6);
                }

                string saved = _settingsService.Settings.download_code ?? _settingsService.Settings.code;
                if (!string.IsNullOrEmpty(saved))
                {
                    if (_txtDownloadCode != null) _txtDownloadCode.Text = saved;
                    if (_lblDownloadPlaceholder != null) _lblDownloadPlaceholder.Visibility = Visibility.Collapsed;
                    _chatService.ConnectRoom(saved, "Receiver");
                }

                LoadDownloadHistoryUI();
                LoadFriendsUI();
            }
        }

        #region Upload Logic
        private void BtnSendFile_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var cm = new ContextMenu
                {
                    Background = new SolidColorBrush(Color.FromArgb(245, 24, 26, 34)),
                    BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(120, 0, 180, 216), Color.FromArgb(100, 156, 106, 222)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(4)
                };

                var miFile = new MenuItem
                {
                    Header = "📄  Select Files...",
                    Foreground = Brushes.White,
                    FontSize = 12.5,
                    Padding = new Thickness(10, 6, 10, 6)
                };
                miFile.Click += (s, ev) =>
                {
                    try
                    {
                        var ofd = new System.Windows.Forms.OpenFileDialog { Title = "Select Files to Send", Multiselect = true };
                        if (ofd.ShowDialog() == System.Windows.Forms.DialogResult.OK && ofd.FileNames != null && ofd.FileNames.Length > 0)
                        {
                            AppLogger.Log("OpenFileDialog: selected " + ofd.FileNames.Length + " file(s)");
                            AddPathsToUploadQueue(ofd.FileNames.ToList());
                        }
                    }
                    catch (Exception ex) { AppLogger.LogException("PickFiles", ex); }
                };

                var miFolder = new MenuItem
                {
                    Header = "📁  Select Folder...",
                    Foreground = Brushes.White,
                    FontSize = 12.5,
                    Padding = new Thickness(10, 6, 10, 6)
                };
                miFolder.Click += (s, ev) =>
                {
                    try
                    {
                        var fbd = new System.Windows.Forms.FolderBrowserDialog { Description = "Select Folder to Send", ShowNewFolderButton = false };
                        if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrEmpty(fbd.SelectedPath))
                        {
                            AppLogger.Log("FolderBrowserDialog: selected folder: " + fbd.SelectedPath);
                            AddPathsToUploadQueue(new List<string> { fbd.SelectedPath });
                        }
                    }
                    catch (Exception ex) { AppLogger.LogException("PickFolder", ex); }
                };

                cm.Items.Add(miFile);
                cm.Items.Add(miFolder);
                cm.PlacementTarget = _btnSendFile;
                cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                cm.IsOpen = true;
            }
            catch (Exception ex)
            {
                AppLogger.LogException("BtnSendFile_Click", ex);
            }
        }

        #region Chat System Handlers
        private async void SendUploadChatMessage()
        {
            try
            {
                if (_txtUploadChatInput == null) return;
                string text = _txtUploadChatInput.Text.Trim();
                if (string.IsNullOrEmpty(text)) return;
                _txtUploadChatInput.Clear();

                string code = _settingsService.Settings.code;
                AppLogger.Log("Sending chat message (Upload mode, Room: " + code + "): " + text);
                _chatService.ConnectRoom(code, "Sender");
                bool sent = await _chatService.SendMessageAsync(text);
                AppLogger.Log("Chat send status: " + (sent ? "Success" : "Failed"));
            }
            catch (Exception ex)
            {
                AppLogger.LogException("SendUploadChatMessage", ex);
            }
        }

        private async void SendDownloadChatMessage()
        {
            try
            {
                if (_txtDownloadChatInput == null) return;
                string text = _txtDownloadChatInput.Text.Trim();
                if (string.IsNullOrEmpty(text)) return;
                _txtDownloadChatInput.Clear();

                string code = _txtDownloadCode != null ? _txtDownloadCode.Text.Trim() : _settingsService.Settings.download_code;
                AppLogger.Log("Sending chat message (Download mode, Room: " + code + "): " + text);
                _chatService.ConnectRoom(code, "Receiver");
                bool sent = await _chatService.SendMessageAsync(text);
                AppLogger.Log("Chat send status: " + (sent ? "Success" : "Failed"));
            }
            catch (Exception ex)
            {
                AppLogger.LogException("SendDownloadChatMessage", ex);
            }
        }

        private void OnChatMessageReceived(ChatMessage msg)
        {
            Dispatcher.Invoke(new Action(delegate
            {
                AddChatMessageToUI(msg);
            }));
        }

        private void OnChatStatusChanged(string status, bool connected)
        {
            Dispatcher.Invoke(new Action(delegate
            {
                string text = (connected ? "● " : "○ ") + status;
                var color = new SolidColorBrush(connected ? Color.FromRgb(74, 222, 128) : Color.FromArgb(180, 160, 160, 175));
                if (_lblUploadChatStatus != null)
                {
                    _lblUploadChatStatus.Text = text;
                    _lblUploadChatStatus.Foreground = color;
                }
                if (_lblDownloadChatStatus != null)
                {
                    _lblDownloadChatStatus.Text = text;
                    _lblDownloadChatStatus.Foreground = color;
                }
                if (_lblStreamChatStatus != null)
                {
                    _lblStreamChatStatus.Text = text;
                    _lblStreamChatStatus.Foreground = color;
                }
            }));
        }

        private void AddChatMessageToUI(ChatMessage msg)
        {
            if (_spUploadChatMessages != null)
            {
                _spUploadChatMessages.Children.Add(CreateChatMessageBubble(msg, true));
                if (_svUploadChat != null) _svUploadChat.ScrollToEnd();
            }
            if (_spDownloadChatMessages != null)
            {
                _spDownloadChatMessages.Children.Add(CreateChatMessageBubble(msg, false));
                if (_svDownloadChat != null) _svDownloadChat.ScrollToEnd();
            }
            if (_spStreamChatMessages != null)
            {
                _spStreamChatMessages.Children.Add(CreateChatMessageBubble(msg, false));
                if (_svStreamChat != null) _svStreamChat.ScrollToEnd();
            }
        }

        private UIElement CreateChatMessageBubble(ChatMessage msg, bool isUploadMode)
        {
            Border bubble = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 2, 0, 4),
                MaxWidth = 360,
                HorizontalAlignment = msg.isMe ? HorizontalAlignment.Right : HorizontalAlignment.Left
            };

            if (msg.isMe)
            {
                if (isUploadMode)
                {
                    bubble.Background = new LinearGradientBrush(Color.FromRgb(123, 94, 167), Color.FromRgb(156, 106, 222), new Point(0, 0), new Point(1, 1));
                }
                else
                {
                    bubble.Background = new LinearGradientBrush(Color.FromRgb(0, 119, 182), Color.FromRgb(0, 180, 216), new Point(0, 0), new Point(1, 1));
                }
            }
            else
            {
                bubble.Background = new SolidColorBrush(Color.FromArgb(200, 36, 38, 48));
                bubble.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                bubble.BorderThickness = new Thickness(1);
            }

            string displaySender = msg.sender;
            FriendItem matchingFriend = null;

            if (!msg.isMe)
            {
                if (_settingsService.Settings.friends != null)
                {
                    matchingFriend = _settingsService.Settings.friends.FirstOrDefault(f =>
                        (!string.IsNullOrEmpty(f.download_code) && !string.IsNullOrEmpty(msg.senderCode) && f.download_code.Equals(msg.senderCode, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(f.download_code) && f.download_code.Equals(msg.sender, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(f.name) && !string.IsNullOrEmpty(msg.machineName) && f.name.Equals(msg.machineName, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(f.name) && f.name.Equals(msg.sender, StringComparison.OrdinalIgnoreCase)));
                }

                if (matchingFriend != null && !string.IsNullOrEmpty(matchingFriend.name))
                {
                    displaySender = matchingFriend.name;
                }
                else if (!string.IsNullOrEmpty(msg.machineName))
                {
                    displaySender = msg.machineName;
                }
                else if (!string.IsNullOrEmpty(msg.senderCode))
                {
                    displaySender = "Peer (" + msg.senderCode + ")";
                }
            }

            StackPanel sp = new StackPanel();
            if (!msg.isMe && !string.IsNullOrEmpty(displaySender))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = displaySender,
                    Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255)),
                    FontWeight = FontWeights.Bold,
                    FontSize = 10.5,
                    Margin = new Thickness(0, 0, 0, 2)
                });
            }

            sp.Children.Add(new TextBlock
            {
                Text = msg.text,
                Foreground = Brushes.White,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });

            // If incoming message from unknown peer with valid senderCode, offer 1-click "+ Add to Friends"
            if (!msg.isMe && matchingFriend == null && !string.IsNullOrEmpty(msg.senderCode) && msg.senderCode.Length >= 4)
            {
                string peerCode = msg.senderCode;
                string peerSuggestedName = !string.IsNullOrEmpty(msg.machineName) ? msg.machineName : "Peer (" + peerCode + ")";

                Border addSuggestionCard = new Border
                {
                    Margin = new Thickness(0, 4, 0, 2),
                    Padding = new Thickness(6, 3, 6, 3),
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(Color.FromArgb(100, 0, 180, 216)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(140, 0, 229, 255)),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand
                };

                TextBlock tbSuggest = new TextBlock
                {
                    Text = "+ Add \"" + peerSuggestedName + "\" to Friends",
                    Foreground = Brushes.White,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                addSuggestionCard.Child = tbSuggest;

                addSuggestionCard.MouseLeftButtonDown += (s, e) =>
                {
                    var newFriend = new FriendItem
                    {
                        name = peerSuggestedName,
                        download_code = peerCode
                    };
                    OpenFriendModal(newFriend);
                };

                sp.Children.Add(addSuggestionCard);
            }

            sp.Children.Add(new TextBlock
            {
                Text = msg.time ?? DateTime.Now.ToString("HH:mm"),
                Foreground = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)),
                FontSize = 9.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 2, 0, 0)
            });

            bubble.Child = sp;
            return bubble;
        }
        #endregion

        public void AddPathsToUploadQueue(List<string> paths)
        {
            try
            {
                var valid = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
                if (valid.Count == 0) return;

                AppLogger.Log("Adding " + valid.Count + " item(s) to upload queue: " + string.Join(", ", valid.ToArray()));

                if (valid.Count == 1)
                {
                    string p = valid[0];
                    bool isDir = Directory.Exists(p);
                    long sz = isDir ? SettingsService.GetFolderSize(p) : new FileInfo(p).Length;

                    _uploadQueue.Add(new QueueItemModel
                    {
                        FilePath = p,
                        DisplayName = Path.GetFileName(p),
                        FileSizeText = SettingsService.FormatFileSize(sz),
                        IsDirectory = isDir,
                        IconSource = IconHelper.GetFileIcon(p, isDir)
                    });
                }
                else
                {
                    long totalSz = valid.Sum(p => Directory.Exists(p) ? SettingsService.GetFolderSize(p) : new FileInfo(p).Length);
                    int dirCount = valid.Count(p => Directory.Exists(p));
                    int fileCount = valid.Count - dirCount;
                    string name = dirCount == 0 ? valid.Count + " files" : (fileCount == 0 ? valid.Count + " folders" : valid.Count + " files");

                    _uploadQueue.Add(new QueueItemModel
                    {
                        FilePath = string.Join("||", valid.ToArray()),
                        DisplayName = name,
                        FileSizeText = SettingsService.FormatFileSize(totalSz),
                        IsDirectory = true
                    });
                }

                RefreshUploadQueueUI();
                ProcessNextUpload();
            }
            catch (Exception ex)
            {
                AppLogger.LogException("AddPathsToUploadQueue", ex);
            }
        }

        private void Upload_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                if (_queueDropScale != null)
                {
                    _queueDropScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.025, TimeSpan.FromMilliseconds(150)));
                    _queueDropScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.025, TimeSpan.FromMilliseconds(150)));
                }
                if (_queueDropContainer != null)
                {
                    _queueDropContainer.Effect = new DropShadowEffect
                    {
                        Color = Color.FromRgb(0, 229, 255),
                        BlurRadius = 26,
                        ShadowDepth = 0,
                        Opacity = 0.95
                    };
                }
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void Upload_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void Upload_DragLeave(object sender, DragEventArgs e)
        {
            if (_queueDropScale != null)
            {
                _queueDropScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150)));
                _queueDropScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150)));
            }
            if (_queueDropContainer != null)
            {
                _queueDropContainer.Effect = null;
            }
            e.Handled = true;
        }

        private void Upload_Drop(object sender, DragEventArgs e)
        {
            try
            {
                if (_queueDropScale != null)
                {
                    _queueDropScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150)));
                    _queueDropScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150)));
                }
                if (_queueDropContainer != null)
                {
                    _queueDropContainer.Effect = null;
                }

                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files != null && files.Length > 0)
                    {
                        AppLogger.Log("Upload_Drop: dropped " + files.Length + " item(s)");
                        AddPathsToUploadQueue(files.ToList());
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("Upload_Drop", ex);
            }
            e.Handled = true;
        }

        private void UpdateUploadPreview(string path, bool isDir)
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    if (_imgUploadFileThumb != null) _imgUploadFileThumb.Source = null;
                    if (_borderUploadThumb != null) _borderUploadThumb.Visibility = Visibility.Collapsed;
                    return;
                }

                if (_borderUploadThumb != null) _borderUploadThumb.Visibility = Visibility.Visible;

                if (!isDir && File.Exists(path))
                {
                    string ext = Path.GetExtension(path).ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif" || ext == ".webp" || ext == ".ico")
                    {
                        var img = IconHelper.LoadBitmapImage(path);
                        if (img != null && _imgUploadFileThumb != null)
                        {
                            _imgUploadFileThumb.Source = img;
                            _imgUploadFileThumb.Stretch = Stretch.UniformToFill;
                            return;
                        }
                    }
                }

                var shellIcon = IconHelper.GetFileIcon(path, isDir);
                if (_imgUploadFileThumb != null)
                {
                    _imgUploadFileThumb.Source = shellIcon;
                    _imgUploadFileThumb.Stretch = Stretch.Uniform;
                }
            }
            catch { }
        }

        private void RefreshUploadQueueUI()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { RefreshUploadQueueUI(); })); } catch { }
                return;
            }

            if (_lblQueueHeader != null)
            {
                _lblQueueHeader.Text = _uploadQueue.Count > 0 ? ("Transfer Queue (" + _uploadQueue.Count + ")") : "Transfer Queue";
            }

            _spUploadQueue.Children.Clear();

            if (_uploadQueue.Count == 0)
            {
                Border emptyBox = new Border
                {
                    Height = 65,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 8, 0, 0)
                };
                StackPanel spEmpty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                TextBlock tbEmptyIcon = new TextBlock
                {
                    Text = "📂  Drop files or folders here",
                    Foreground = new SolidColorBrush(Color.FromArgb(150, 160, 175, 200)),
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                TextBlock tbEmptySub = new TextBlock
                {
                    Text = "or click Upload, or press Ctrl+V",
                    Foreground = new SolidColorBrush(Color.FromArgb(115, 150, 165, 190)),
                    FontSize = 10.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 3, 0, 0)
                };
                spEmpty.Children.Add(tbEmptyIcon);
                spEmpty.Children.Add(tbEmptySub);
                emptyBox.Child = spEmpty;
                _spUploadQueue.Children.Add(emptyBox);
                return;
            }

            for (int i = 0; i < _uploadQueue.Count; i++)
            {
                int itemIndex = i;
                var item = _uploadQueue[i];

                Border card = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Color.FromArgb(140, 24, 28, 38)),
                    BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(40, 255, 255, 255), Color.FromArgb(10, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Height = 44,
                    Margin = new Thickness(0, 0, 0, 6),
                    Padding = new Thickness(8, 0, 8, 0)
                };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border iconHolder = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(4),
                    Background = new SolidColorBrush(Color.FromArgb(35, 0, 180, 216)),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                };

                Image img = new Image { Width = 14, Height = 14, Source = item.IconSource };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                if (img.Source != null) iconHolder.Child = img;
                else
                {
                    iconHolder.Child = new TextBlock
                    {
                        Text = "📦",
                        FontSize = 10,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }

                TextBlock tb = new TextBlock
                {
                    Text = item.DisplayName + " (" + item.FileSizeText + ")",
                    Foreground = new SolidColorBrush(Color.FromArgb(230, 235, 240, 250)),
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(6, 0, 6, 0)
                };

                StackPanel spActions = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };

                if (_uploadQueue.Count > 1)
                {
                    Button btnUp = new Button
                    {
                        Content = "▲",
                        Width = 20,
                        Height = 20,
                        FontSize = 8,
                        Margin = new Thickness(0, 0, 3, 0),
                        ToolTip = "Move Up (Send Earlier)",
                        IsEnabled = itemIndex > 0,
                        Opacity = itemIndex > 0 ? 1.0 : 0.3,
                        Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(90, 0, 210, 245), Color.FromArgb(140, 0, 210, 245), Colors.White, 10)
                    };
                    btnUp.Click += (s, e) =>
                    {
                        int idx = _uploadQueue.IndexOf(item);
                        if (idx > 0)
                        {
                            _uploadQueue.RemoveAt(idx);
                            _uploadQueue.Insert(idx - 1, item);
                            RefreshUploadQueueUI();
                        }
                    };
                    if (itemIndex > 0) UIStyles.AttachHoverGlow(btnUp, Color.FromRgb(0, 210, 245), 3, 8, 0.2, 0.8);
                    spActions.Children.Add(btnUp);

                    Button btnDown = new Button
                    {
                        Content = "▼",
                        Width = 20,
                        Height = 20,
                        FontSize = 8,
                        Margin = new Thickness(0, 0, 3, 0),
                        ToolTip = "Move Down (Send Later)",
                        IsEnabled = itemIndex < _uploadQueue.Count - 1,
                        Opacity = itemIndex < _uploadQueue.Count - 1 ? 1.0 : 0.3,
                        Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(90, 0, 210, 245), Color.FromArgb(140, 0, 210, 245), Colors.White, 10)
                    };
                    btnDown.Click += (s, e) =>
                    {
                        int idx = _uploadQueue.IndexOf(item);
                        if (idx >= 0 && idx < _uploadQueue.Count - 1)
                        {
                            _uploadQueue.RemoveAt(idx);
                            _uploadQueue.Insert(idx + 1, item);
                            RefreshUploadQueueUI();
                        }
                    };
                    if (itemIndex < _uploadQueue.Count - 1) UIStyles.AttachHoverGlow(btnDown, Color.FromRgb(0, 210, 245), 3, 8, 0.2, 0.8);
                    spActions.Children.Add(btnDown);
                }

                Button btnRemove = new Button
                {
                    Content = "✕",
                    Width = 20,
                    Height = 20,
                    FontSize = 9.5,
                    ToolTip = "Remove from Queue",
                    Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(35, 235, 75, 75), Color.FromArgb(160, 235, 75, 75), Color.FromArgb(200, 235, 75, 75), Colors.White, 10)
                };
                btnRemove.Click += (s, e) =>
                {
                    _uploadQueue.Remove(item);
                    RefreshUploadQueueUI();
                };
                UIStyles.AttachHoverGlow(btnRemove, Color.FromRgb(235, 75, 75), 4, 10, 0.2, 0.8);
                spActions.Children.Add(btnRemove);

                g.Children.Add(iconHolder);
                Grid.SetColumn(iconHolder, 0);
                g.Children.Add(tb);
                Grid.SetColumn(tb, 1);
                g.Children.Add(spActions);
                Grid.SetColumn(spActions, 2);

                card.Child = g;
                _spUploadQueue.Children.Add(card);
            }
        }

        private void MergeAllQueueIntoOneTransfer()
        {
            try
            {
                var allPaths = new List<string>();

                // 1. Gather active upload paths
                if (_activeUploadPaths.Count > 0)
                {
                    allPaths.AddRange(_activeUploadPaths);
                }
                else if (_currentActiveUploadItem != null && !string.IsNullOrEmpty(_currentActiveUploadItem.FilePath))
                {
                    if (_currentActiveUploadItem.FilePath.Contains("||"))
                    {
                        allPaths.AddRange(_currentActiveUploadItem.FilePath.Split(new[] { "||" }, StringSplitOptions.RemoveEmptyEntries));
                    }
                    else
                    {
                        allPaths.Add(_currentActiveUploadItem.FilePath);
                    }
                }

                // 2. Gather all queued paths
                foreach (var q in _uploadQueue)
                {
                    if (!string.IsNullOrEmpty(q.FilePath))
                    {
                        if (q.FilePath.Contains("||"))
                        {
                            allPaths.AddRange(q.FilePath.Split(new[] { "||" }, StringSplitOptions.RemoveEmptyEntries));
                        }
                        else
                        {
                            allPaths.Add(q.FilePath);
                        }
                    }
                }

                // 3. Filter valid paths (files/folders) and deduplicate
                var validPaths = allPaths.Where(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

                if (validPaths.Count < 2)
                {
                    SetUploadStatus("Need 2+ items to merge", Color.FromRgb(250, 200, 80));
                    ScheduleStatusReset(2);
                    return;
                }

                AppLogger.Log("MergeAllQueueIntoOneTransfer: Invalidating old sessions and merging " + validPaths.Count + " item(s)...");

                // 4. Invalidate previous worker session & terminate previous croc process
                Interlocked.Increment(ref _uploadSessionId);
                _isUploadCancelled = true;
                lock (_processLock)
                {
                    if (_activeUploadProcess != null && !_activeUploadProcess.HasExited)
                    {
                        try { _activeUploadProcess.Kill(); } catch { }
                        _activeUploadProcess = null;
                    }
                }

                _isUploadWorking = false;
                _currentActiveUploadItem = null;
                _activeUploadPaths.Clear();
                _uploadQueue.Clear();

                // 5. Calculate total combined size
                long totalSz = 0;
                foreach (var p in validPaths)
                {
                    try
                    {
                        if (Directory.Exists(p)) totalSz += SettingsService.GetFolderSize(p);
                        else if (File.Exists(p)) totalSz += new FileInfo(p).Length;
                    }
                    catch { }
                }

                // 6. Create the single merged batch item
                int dirCount = validPaths.Count(p => Directory.Exists(p));
                int fileCount = validPaths.Count - dirCount;
                string name = dirCount == 0 ? validPaths.Count + " files" : (fileCount == 0 ? validPaths.Count + " folders" : validPaths.Count + " files");

                var mergedItem = new QueueItemModel
                {
                    FilePath = string.Join("||", validPaths.ToArray()),
                    DisplayName = name,
                    FileSizeText = SettingsService.FormatFileSize(totalSz),
                    IsDirectory = true,
                    IconSource = IconHelper.GetFileIcon(validPaths[0], Directory.Exists(validPaths[0]))
                };

                _uploadQueue.Add(mergedItem);
                RefreshUploadQueueUI();

                SetUploadStatus("Merged " + validPaths.Count + " files!", Color.FromRgb(74, 222, 128), "Uploading merged batch...", "📦", true);

                // 7. Brief debounce before starting new upload to allow OS sockets & relay room to reset cleanly
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    ProcessNextUpload();
                };
                timer.Start();
            }
            catch (Exception ex)
            {
                AppLogger.LogException("MergeAllQueueIntoOneTransfer", ex);
            }
        }

        private void ProcessNextUpload()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { ProcessNextUpload(); })); } catch { }
                return;
            }

            if (_isUploadWorking || _uploadQueue.Count == 0) return;

            _isUploadWorking = true;
            var current = _uploadQueue[0];
            _currentActiveUploadItem = current;
            _uploadQueue.RemoveAt(0);
            RefreshUploadQueueUI();

            _lblUploadFileName.Text = current.DisplayName;
            _lblUploadFileSize.Text = "(" + current.FileSizeText + ")";
            UpdateUploadPreview(current.FilePath, current.IsDirectory);
            SetUploadProgress(0);

            var paths = current.FilePath.Contains("||") ? current.FilePath.Split(new[] { "||" }, StringSplitOptions.RemoveEmptyEntries).ToList() : new List<string> { current.FilePath };
            _activeUploadPaths.Clear();
            _activeUploadPaths.AddRange(paths);
            _originalActiveUploadPaths.Clear();
            _originalActiveUploadPaths.AddRange(paths);

            string code = _settingsService.Settings.code ?? SettingsService.GenerateDefaultCode();

            long rawTotalBytes = 0;
            for (int pi = 0; pi < paths.Count; pi++)
            {
                try
                {
                    if (Directory.Exists(paths[pi])) rawTotalBytes += SettingsService.GetFolderSize(paths[pi]);
                    else if (File.Exists(paths[pi])) rawTotalBytes += new FileInfo(paths[pi]).Length;
                }
                catch { }
            }
            _activeUploadTrace = new TransferSessionTrace(
                "sender",
                code,
                CrocInstallerService.GetInstalledCrocVersion(),
                paths.Count,
                rawTotalBytes,
                _settingsService.Settings.compress_before_upload);

            _settingsService.Settings.active_transfer = new ActiveTransferInfo
            {
                code = code,
                queue_id = current.QueueId,
                timestamp = SettingsService.GetCurrentUnixTimestamp(),
                status = "active",
                instance_id = _localSessionInstanceId
            };
            _settingsService.SaveSettings();

            StartUploadWithCompressionPipeline(paths, code, false);
        }

        private void CopyUploadCodeQuick()
        {
            try
            {
                Clipboard.SetText(_settingsService.Settings.code ?? "");
                SetUploadStatus("Code copied to clipboard!", Color.FromRgb(74, 222, 128));
            }
            catch { }
        }

        private void UpdateCompressToggleVisual()
        {
            if (_btnCompressToggle == null) return;
            bool enabled = _settingsService != null && _settingsService.Settings != null && _settingsService.Settings.compress_before_upload;
            _btnCompressToggle.Content = enabled ? "Compress: ON" : "Compress: OFF";
            if (enabled)
            {
                _btnCompressToggle.Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(75, 168, 85, 247), Color.FromArgb(130, 168, 85, 247), Color.FromArgb(170, 168, 85, 247), Colors.White, 8);
                UIStyles.AttachHoverGlow(_btnCompressToggle, Color.FromRgb(168, 85, 247), 4, 12, 0.25, 0.65);
            }
            else
            {
                _btnCompressToggle.Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(24, 255, 255, 255), Color.FromArgb(52, 255, 255, 255), Color.FromArgb(80, 255, 255, 255), Color.FromRgb(205, 215, 230), 8);
                UIStyles.AttachHoverGlow(_btnCompressToggle, Color.FromRgb(140, 155, 180), 2, 10, 0.15, 0.45);
            }
        }

        private void UpdateStatusPillTooltip()
        {
            if (_statusPillBorder == null) return;
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { UpdateStatusPillTooltip(); })); } catch { }
                return;
            }
            string ver = CrocInstallerService.NormalizeVersion(CrocInstallerService.GetInstalledCrocVersion());
            string relay = !string.IsNullOrEmpty(_activeUploadRelay) ? _activeUploadRelay : _activeDownloadRelay;
            var sb = new StringBuilder();
            sb.Append("Engine: croc v").Append(string.IsNullOrEmpty(ver) ? "?" : ver);
            if (!string.IsNullOrEmpty(relay))
            {
                long rtt = CrocProcessManager.GetRelayRttMs(relay);
                sb.Append(" | Relay: ").Append(relay);
                if (rtt >= 0) sb.Append(" (").Append(rtt).Append(" ms)");
            }
            _statusPillBorder.ToolTip = sb.ToString();
        }

        private void OnCompressToggleClick()
        {
            if (_settingsService == null || _settingsService.Settings == null) return;
            bool targetOn = !_settingsService.Settings.compress_before_upload;
            _settingsService.Settings.compress_before_upload = targetOn;
            _settingsService.SaveSettings();
            UpdateCompressToggleVisual();

            if (!_isUploadWorking) return;

            string code = !string.IsNullOrEmpty(_activeUploadCode)
                ? _activeUploadCode
                : (_settingsService.Settings.code ?? SettingsService.GenerateDefaultCode());

            if (_isCompressingUpload && !targetOn)
            {
                Interlocked.Increment(ref _uploadSessionId);
                _isCompressingUpload = false;
                _compressRequestedMidUpload = false;
                var rawCopy = new List<string>(_originalActiveUploadPaths);
                _activeUploadPaths.Clear();
                _activeUploadPaths.AddRange(rawCopy);
                RestoreUploadItemMetadata(rawCopy);
                SetUploadStatus("Compression skipped — uploading raw...", Color.FromRgb(156, 106, 222));
                StartUploadWorker(rawCopy, code, true);
                return;
            }

            if (!_isCompressingUpload && _originalActiveUploadPaths.Count > 0)
            {
                if (_uploadTransferActive)
                {
                    string promptMsg = targetOn
                        ? "A peer is currently downloading this transfer.\n\nCancel active transfer, compress now, and re-upload automatically?\n(The receiver will be prompted to retry after compression completes.)"
                        : "A peer is currently downloading compressed data.\n\nCancel active transfer and re-upload original uncompressed files?\n(The receiver will be prompted to retry.)";
                    var res = MessageBox.Show(promptMsg, "Change Compression Mid-Upload?", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res != MessageBoxResult.Yes)
                    {
                        _settingsService.Settings.compress_before_upload = !targetOn;
                        _settingsService.SaveSettings();
                        UpdateCompressToggleVisual();
                        return;
                    }
                    _compressRequestedMidUpload = true;
                    if (_uploadSignalService != null)
                    {
                        _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                        {
                            type = targetOn ? "compressing_reupload" : "reupload_compressed",
                            role = "sender",
                            crocVersion = CrocInstallerService.GetInstalledCrocVersion()
                        });
                    }
                }

                Interlocked.Increment(ref _uploadSessionId);
                _uploadTransferActive = false;
                lock (_processLock)
                {
                    if (_activeUploadProcess != null && !_activeUploadProcess.HasExited)
                    {
                        try { _activeUploadProcess.Kill(); } catch { }
                        _activeUploadProcess = null;
                    }
                }

                var rawCopy = new List<string>(_originalActiveUploadPaths);
                _activeUploadPaths.Clear();
                _activeUploadPaths.AddRange(rawCopy);

                if (targetOn)
                {
                    StartUploadWithCompressionPipeline(rawCopy, code, false);
                }
                else
                {
                    RestoreUploadItemMetadata(rawCopy);
                    SetUploadStatus("Compression disabled — re-uploading...", Color.FromRgb(156, 106, 222));
                    StartUploadWorker(rawCopy, code, true);
                }
            }
        }

        private void RestoreUploadItemMetadata(List<string> rawPaths)
        {
            if (rawPaths == null || rawPaths.Count == 0) return;
            long totalSz = 0;
            for (int i = 0; i < rawPaths.Count; i++)
            {
                string p = rawPaths[i];
                if (Directory.Exists(p)) totalSz += SettingsService.GetFolderSize(p);
                else if (File.Exists(p)) totalSz += new FileInfo(p).Length;
            }
            string dispName = rawPaths.Count == 1 ? Path.GetFileName(rawPaths[0].TrimEnd('\\', '/')) : (rawPaths.Count + " items");
            if (_lblUploadFileName != null) _lblUploadFileName.Text = dispName;
            if (_lblUploadFileSize != null) _lblUploadFileSize.Text = "(" + SettingsService.FormatFileSize(totalSz) + ")";
        }

        private void StartUploadWithCompressionPipeline(List<string> rawPaths, string code, bool skipCompression)
        {
            if (skipCompression || _settingsService == null || _settingsService.Settings == null || !_settingsService.Settings.compress_before_upload)
            {
                StartUploadWorker(rawPaths, code, true);
                return;
            }

            int mySessionId = Interlocked.Increment(ref _uploadSessionId);
            _isUploadCancelled = false;
            _uploadTransferActive = false;
            _isCompressingUpload = true;
            _activeUploadCode = code;

            if (_uploadSignalService != null && !string.IsNullOrEmpty(code))
            {
                _uploadSignalService.ConnectRoom(code);
                if (_uploadSignalService.IsConnected && _activeUploadTrace != null) _activeUploadTrace.MarkSignalConnected();
            }
            if (_activeUploadTrace != null) _activeUploadTrace.RecordEvent("compress_start", rawPaths.Count + " item(s)");

            SetUploadProgress(0);
            if (_lblUploadSpeed != null) _lblUploadSpeed.Text = "";
            if (_lblUploadETA != null) _lblUploadETA.Text = "";
            SetUploadStatus("Compressing... 0%", Color.FromRgb(168, 85, 247));
            if (!_dotTimer.IsEnabled) _dotTimer.Start();

            ThreadPool.QueueUserWorkItem(delegate
            {
                CompressPathsWithProgress(rawPaths, code, mySessionId);
            });
        }

        private void CompressPathsWithProgress(List<string> rawPaths, string code, int mySessionId)
        {
            string zipPath = null;
            try
            {
                var filesToPack = new List<KeyValuePair<string, string>>();
                var usedEntryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long totalBytes = 0;

                for (int i = 0; i < rawPaths.Count; i++)
                {
                    string root = rawPaths[i];
                    if (string.IsNullOrEmpty(root)) continue;
                    if (File.Exists(root))
                    {
                        string entryName = Path.GetFileName(root);
                        int dup = 1;
                        while (!usedEntryNames.Add(entryName))
                        {
                            entryName = Path.GetFileNameWithoutExtension(root) + "_" + (dup++) + Path.GetExtension(root);
                        }
                        filesToPack.Add(new KeyValuePair<string, string>(root, entryName));
                        totalBytes += new FileInfo(root).Length;
                    }
                    else if (Directory.Exists(root))
                    {
                        string dirClean = root.TrimEnd('\\', '/');
                        string rootFolder = Path.GetFileName(dirClean);
                        if (string.IsNullOrEmpty(rootFolder)) rootFolder = "folder";
                        string[] dirFiles = Directory.GetFiles(dirClean, "*", SearchOption.AllDirectories);
                        for (int j = 0; j < dirFiles.Length; j++)
                        {
                            string fp = dirFiles[j];
                            string rel = fp.Substring(dirClean.Length).TrimStart('\\', '/').Replace('\\', '/');
                            string entryName = rawPaths.Count == 1 ? rel : (rootFolder + "/" + rel);
                            if (usedEntryNames.Add(entryName))
                            {
                                filesToPack.Add(new KeyValuePair<string, string>(fp, entryName));
                                totalBytes += new FileInfo(fp).Length;
                            }
                        }
                    }
                }

                if (filesToPack.Count == 0 || _isUploadCancelled || mySessionId != _uploadSessionId)
                {
                    return;
                }

                string baseName = rawPaths.Count == 1
                    ? Path.GetFileNameWithoutExtension(rawPaths[0].TrimEnd('\\', '/'))
                    : ("iMShare_Batch_" + rawPaths.Count + "items");
                if (string.IsNullOrEmpty(baseName)) baseName = "archive";
                zipPath = Path.Combine(Path.GetTempPath(), "imshare_" + baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".zip");
                lock (_tempFilesToDelete) { _tempFilesToDelete.Add(zipPath); }

                long safeTotal = totalBytes > 0 ? totalBytes : 1;
                long processedBytes = 0;
                byte[] buffer = new byte[65536];
                long lastTick = 0;

                using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    for (int i = 0; i < filesToPack.Count; i++)
                    {
                        if (_isUploadCancelled || mySessionId != _uploadSessionId) break;
                        var item = filesToPack[i];
                        var entry = archive.CreateEntry(item.Value, CompressionLevel.Optimal);
                        using (var src = new FileStream(item.Key, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536))
                        using (var dst = entry.Open())
                        {
                            int read;
                            while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                if (_isUploadCancelled || mySessionId != _uploadSessionId) break;
                                dst.Write(buffer, 0, read);
                                processedBytes += read;
                                long now = AppLogger.GetMonotonicMs();
                                if (now - lastTick >= 66)
                                {
                                    lastTick = now;
                                    int pct = (int)Math.Min(99, (processedBytes * 100L) / safeTotal);
                                    string sizeRatio = SettingsService.FormatFileSize(processedBytes) + " / " + SettingsService.FormatFileSize(totalBytes);
                                    Dispatcher.BeginInvoke(new Action(delegate
                                    {
                                        if (mySessionId != _uploadSessionId || _isUploadCancelled) return;
                                        SetUploadProgress(pct);
                                        if (_lblUploadSpeed != null) _lblUploadSpeed.Text = sizeRatio;
                                        SetUploadStatus("Compressing... " + pct + "%", Color.FromRgb(168, 85, 247));
                                    }));
                                }
                            }
                        }
                    }
                }

                if (_isUploadCancelled || mySessionId != _uploadSessionId)
                {
                    try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                    return;
                }

                long zippedBytes = new FileInfo(zipPath).Length;
                string zippedName = Path.GetFileName(zipPath);
                string zippedSizeText = "(" + SettingsService.FormatFileSize(zippedBytes) + ")";
                bool notifyPeer = _compressRequestedMidUpload;
                _compressRequestedMidUpload = false;
                var trComp = _activeUploadTrace;
                if (trComp != null)
                {
                    trComp.total_bytes = zippedBytes;
                    trComp.RecordEvent("compress_done", totalBytes + " -> " + zippedBytes);
                }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        if (mySessionId != _uploadSessionId || _isUploadCancelled) return;
                        _isCompressingUpload = false;
                        _activeUploadPaths.Clear();
                        _activeUploadPaths.Add(zipPath);
                        if (_lblUploadFileName != null) _lblUploadFileName.Text = zippedName;
                        if (_lblUploadFileSize != null) _lblUploadFileSize.Text = zippedSizeText;
                        SetUploadProgress(100);
                        SetUploadStatus("Compressed (" + SettingsService.FormatFileSize(zippedBytes) + ") — uploading...", Color.FromRgb(74, 222, 128));

                        if (notifyPeer && _uploadSignalService != null)
                        {
                            _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                            {
                                type = "reupload_compressed",
                                role = "sender",
                                crocVersion = CrocInstallerService.GetInstalledCrocVersion()
                            });
                        }

                        StartUploadWorker(new List<string> { zipPath }, code, true);
                    }
                    catch { }
                }));
            }
            catch (Exception ex)
            {
                AppLogger.LogException("CompressPathsWithProgress", ex);
                if (!string.IsNullOrEmpty(zipPath))
                {
                    try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (mySessionId != _uploadSessionId || _isUploadCancelled) return;
                    _isCompressingUpload = false;
                    _compressRequestedMidUpload = false;
                    SetUploadStatus("Compress error — uploading raw...", Color.FromRgb(250, 200, 80));
                    StartUploadWorker(new List<string>(rawPaths), code, true);
                }));
            }
        }

        private void OnCrocEngineUpdated(string newVersion)
        {
            string norm = CrocInstallerService.NormalizeVersion(newVersion);
            Dispatcher.BeginInvoke(new Action(delegate
            {
                try
                {
                    if (_isUploadWorking && !_uploadTransferActive && _activeUploadPaths.Count > 0 && !string.IsNullOrEmpty(_activeUploadCode))
                    {
                        SetUploadStatus("Engine updated to v" + norm + " — resuming...", Color.FromRgb(156, 106, 222));
                        StartUploadWorker(new List<string>(_activeUploadPaths), _activeUploadCode);
                    }
                    if (_isDownloadWorking && !_downloadTransferActive && !string.IsNullOrEmpty(_activeDownloadCode))
                    {
                        SetDownloadStatus("Engine updated to v" + norm + " — resuming...", Color.FromRgb(0, 180, 216));
                        StartDownloadWithCode(_activeDownloadCode, true);
                    }
                }
                catch { }
            }));
        }

        private void OnUploadSignalReceived(TransferSignalMessage sig)
        {
            if (sig == null || !_isUploadWorking || string.IsNullOrEmpty(_activeUploadCode)) return;
            if (!string.Equals(sig.role, "receiver", StringComparison.OrdinalIgnoreCase)) return;

            var trSig = _activeUploadTrace;
            if (trSig != null)
            {
                trSig.RecordEvent("signal_rx_" + (sig.type ?? ""), (sig.relay ?? "") + " v=" + (sig.crocVersion ?? ""));
                if (!string.IsNullOrEmpty(sig.relay) && string.IsNullOrEmpty(trSig.peer_relay)) trSig.peer_relay = sig.relay;
            }

            if (sig.type == "hello")
            {
                if (!string.IsNullOrEmpty(sig.crocVersion))
                {
                    _peerUploadCrocVersion = sig.crocVersion;
                }

                string storedToken;
                lock (_lastStoreTokens)
                {
                    _lastStoreTokens.TryGetValue(_activeUploadCode, out storedToken);
                }
                if (!string.IsNullOrEmpty(_activeUploadStoreToken)) storedToken = _activeUploadStoreToken;

                if (!string.IsNullOrEmpty(storedToken))
                {
                    _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                    {
                        type = "store_token",
                        role = "sender",
                        crocVersion = CrocInstallerService.GetInstalledCrocVersion(),
                        storeToken = storedToken
                    });
                }
                else
                {
                    _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                    {
                        type = "hello",
                        role = "sender",
                        crocVersion = CrocInstallerService.GetInstalledCrocVersion(),
                        relay = _activeUploadRelay ?? ""
                    });
                }

                if (!_uploadTransferActive && !string.IsNullOrEmpty(sig.crocVersion))
                {
                    string myVer = CrocInstallerService.GetInstalledCrocVersion();
                    if (CrocInstallerService.IsVersionOlder(myVer, sig.crocVersion))
                    {
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            bool updated;
                            CrocInstallerService.CheckAndUpdateNowSync(null, out updated);
                        });
                    }
                    else
                    {
                        string myNorm = CrocInstallerService.NormalizeVersion(myVer);
                        string peerNorm = CrocInstallerService.NormalizeVersion(sig.crocVersion);
                        int myDot = myNorm.IndexOf('.');
                        int peerDot = peerNorm.IndexOf('.');
                        string myMaj = myDot > 0 ? myNorm.Substring(0, myDot) : myNorm;
                        string peerMaj = peerDot > 0 ? peerNorm.Substring(0, peerDot) : peerNorm;
                        if (!string.IsNullOrEmpty(myMaj) && !string.IsNullOrEmpty(peerMaj) && myMaj != peerMaj)
                        {
                            _senderNudgeRestart = true;
                            lock (_processLock)
                            {
                                if (_activeUploadProcess != null && !_activeUploadProcess.HasExited)
                                {
                                    try { _activeUploadProcess.Kill(); } catch { }
                                }
                            }
                        }
                    }
                }
            }
            else if (sig.type == "need_https")
            {
                _peerUploadNeedsHttps = true;
                if (!_uploadTransferActive)
                {
                    _senderNudgeRestart = true;
                    lock (_processLock)
                    {
                        if (_activeUploadProcess != null && !_activeUploadProcess.HasExited)
                        {
                            try { _activeUploadProcess.Kill(); } catch { }
                        }
                    }
                }
            }
        }

        private void OnDownloadSignalReceived(TransferSignalMessage sig)
        {
            if (sig == null) return;
            if (!string.Equals(sig.role, "sender", StringComparison.OrdinalIgnoreCase)) return;

            string targetCode = !string.IsNullOrEmpty(_activeDownloadCode) ? _activeDownloadCode : _lastDownloadCode;
            if (string.IsNullOrEmpty(targetCode)) return;

            if (sig.type == "compressing_reupload")
            {
                SetDownloadStatus("Sender compressing files — waiting to retry...", Color.FromRgb(250, 200, 80));
                return;
            }
            if (sig.type == "reupload_compressed")
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        var res = MessageBox.Show(
                            "The sender updated compression for this transfer.\n\nRetry download now?",
                            "Sender Re-Uploaded Transfer",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Question);
                        if (res == MessageBoxResult.Yes)
                        {
                            StartDownloadWithCode(targetCode, false);
                        }
                    }
                    catch { }
                }));
                return;
            }

            if (!_isDownloadWorking || string.IsNullOrEmpty(_activeDownloadCode)) return;

            if (!string.IsNullOrEmpty(sig.crocVersion))
            {
                _peerDownloadCrocVersion = sig.crocVersion;
            }

            var trSig = _activeDownloadTrace;
            if (trSig != null)
            {
                trSig.RecordEvent("signal_rx_" + (sig.type ?? ""), (sig.relay ?? "") + " v=" + (sig.crocVersion ?? ""));
                if (!string.IsNullOrEmpty(sig.relay)) trSig.peer_relay = sig.relay;
            }

            if (sig.type == "store_token" && !string.IsNullOrEmpty(sig.storeToken))
            {
                _peerDownloadStoreToken = sig.storeToken;
                if (!_downloadTransferActive)
                {
                    _receiverNudgeRestart = true;
                    lock (_processLock)
                    {
                        if (_activeDownloadProcess != null && !_activeDownloadProcess.HasExited)
                        {
                            try { _activeDownloadProcess.Kill(); } catch { }
                        }
                    }
                }
            }
            else if ((sig.type == "hello" || sig.type == "relay_update") && !string.IsNullOrEmpty(sig.relay))
            {
                bool changed = !string.Equals(_peerDownloadRelay, sig.relay, StringComparison.OrdinalIgnoreCase);
                bool sameAsActive = !string.IsNullOrEmpty(_activeDownloadRelay) && string.Equals(_activeDownloadRelay, sig.relay, StringComparison.OrdinalIgnoreCase);
                _peerDownloadRelay = sig.relay;
                if (changed && !sameAsActive && !_downloadTransferActive)
                {
                    _receiverNudgeRestart = true;
                    lock (_processLock)
                    {
                        if (_activeDownloadProcess != null && !_activeDownloadProcess.HasExited)
                        {
                            try { _activeDownloadProcess.Kill(); } catch { }
                        }
                    }
                }
            }
        }

        private static string BuildCrocArguments(RelayStrategy strategy, bool isSender, string code, List<string> paths, string targetDownloadDir, bool stripModernFlags, bool disableCrocCompression)
        {
            var sb = new StringBuilder();
            sb.Append("--yes --ignore-stdin --overwrite ");
            if (!stripModernFlags)
            {
                sb.Append("--no-update-check ");
                if (isSender && disableCrocCompression)
                {
                    sb.Append("--no-compress ");
                }
            }

            if (!isSender && !string.IsNullOrEmpty(targetDownloadDir))
            {
                sb.Append("--out \"" + targetDownloadDir + "\" ");
            }

            bool hasTransfersFlag = false;
            var sendOnlyFlags = new List<string>();
            foreach (var kvp in strategy.Flags)
            {
                bool isSendFlag = string.Equals(kvp.Key, "--transport", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(kvp.Key, "--no-local", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(kvp.Key, "--no-multi", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(kvp.Key, "--transfers", StringComparison.OrdinalIgnoreCase);

                if (stripModernFlags && (isSendFlag || string.Equals(kvp.Key, "--internal-dns", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                string formatted = kvp.Value == null ? (kvp.Key + " ") : (kvp.Key + " \"" + kvp.Value + "\" ");
                if (isSendFlag)
                {
                    if (isSender)
                    {
                        if (string.Equals(kvp.Key, "--transfers", StringComparison.OrdinalIgnoreCase)) hasTransfersFlag = true;
                        sendOnlyFlags.Add(formatted);
                    }
                }
                else
                {
                    sb.Append(formatted);
                }
            }

            if (isSender)
            {
                sb.Append("send ");
                foreach (var sf in sendOnlyFlags) sb.Append(sf);
                if (!stripModernFlags && !hasTransfersFlag) sb.Append("--transfers 8 ");
                bool hasDirectory = paths != null && paths.Any(p => Directory.Exists(p));
                if (hasDirectory) sb.Append("--zip ");
                sb.Append("--hash imohash ");
                if (!string.IsNullOrEmpty(code)) sb.Append("--code \"" + code + "\" ");
                foreach (var p in paths) sb.Append("\"" + p + "\" ");
            }
            else
            {
                sb.Append("\"" + code + "\"");
            }
            return sb.ToString();
        }

        private static string StripAnsiCodes(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            return Regex.Replace(input, @"\x1B\[[0-9;]*[A-Za-z]", "");
        }

        private void StartUploadWorker(List<string> paths, string code, bool disableCrocCompression = true)
        {
            int mySessionId = Interlocked.Increment(ref _uploadSessionId);
            _isUploadCancelled = false;
            _uploadTransferActive = false;
            _senderNudgeRestart = false;
            _activeUploadCode = code;
            _peerUploadCrocVersion = null;
            _peerUploadNeedsHttps = false;
            _activeUploadRelay = null;
            _activeUploadStoreToken = null;

            _statusBaseText = "Loading...";
            if (_lblTitleStatus != null)
            {
                _lblTitleStatus.Text = _statusBaseText;
                _lblTitleStatus.Foreground = new SolidColorBrush(Color.FromRgb(156, 106, 222));
            }
            _dotTimer.Start();

            if (_uploadSignalService != null && !string.IsNullOrEmpty(code))
            {
                _uploadSignalService.ConnectRoom(code);
            }

            if (_activeUploadTrace == null || !string.Equals(_activeUploadTrace.room_hash, SessionTelemetry.ComputeRoomHash(code), StringComparison.Ordinal))
            {
                long estBytes = 0;
                if (paths != null)
                {
                    for (int pi = 0; pi < paths.Count; pi++)
                    {
                        try
                        {
                            if (Directory.Exists(paths[pi])) estBytes += SettingsService.GetFolderSize(paths[pi]);
                            else if (File.Exists(paths[pi])) estBytes += new FileInfo(paths[pi]).Length;
                        }
                        catch { }
                    }
                }
                _activeUploadTrace = new TransferSessionTrace(
                    "sender",
                    code,
                    CrocInstallerService.GetInstalledCrocVersion(),
                    paths != null ? paths.Count : 0,
                    estBytes,
                    _settingsService != null && _settingsService.Settings != null && _settingsService.Settings.compress_before_upload);
            }
            TransferSessionTrace trace = _activeUploadTrace;
            if (_uploadSignalService != null && _uploadSignalService.IsConnected) trace.MarkSignalConnected();

            ThreadPool.QueueUserWorkItem(delegate
            {
                string crocBin = CrocInstallerService.EnsureCrocReadySync(msg => SetUploadStatus(msg, Color.FromRgb(156, 106, 222)));
                if (string.IsNullOrEmpty(crocBin) || !File.Exists(crocBin))
                {
                    crocBin = CrocInstallerService.FindCrocBinary();
                }
                trace.croc_version = CrocInstallerService.NormalizeVersion(CrocInstallerService.GetCrocVersionForBinary(crocBin));

                int maxGlobalRetries = 8;
                int globalRetry = 0;
                bool transferSuccess = false;
                bool triedMidTransferUpdate = false;
                string peerOverrideBin = null;

                while (globalRetry < maxGlobalRetries && !_isUploadCancelled && mySessionId == _uploadSessionId && !transferSuccess)
                {
                    bool anyPort9009;
                    var strategies = CrocProcessManager.BuildTransferStrategies(_settingsService.Settings, true, null, out anyPort9009);
                    trace.MarkRelayProbed(CrocProcessManager.GetRelayRttSnapshotJson());

                    if (_peerUploadNeedsHttps)
                    {
                        var storeOnly = strategies.Where(s => s.UseStoreMode).ToList();
                        if (storeOnly.Count > 0) strategies = storeOnly;
                    }

                    if (!string.IsNullOrEmpty(peerOverrideBin) && File.Exists(peerOverrideBin))
                    {
                        foreach (var st in strategies)
                        {
                            if (!st.UseStoreMode) st.CrocBinaryOverride = peerOverrideBin;
                        }
                    }

                    for (int attempt = 0; attempt < strategies.Count; attempt++)
                    {
                        if (_isUploadCancelled || mySessionId != _uploadSessionId) break;
                        var strategy = strategies[attempt];
                        bool nudgedOut = false;

                        if (_peerUploadNeedsHttps && !strategy.UseStoreMode)
                        {
                            continue;
                        }

                        if (globalRetry > 0 || attempt > 0)
                        {
                            string infoMsg = globalRetry > 0
                                ? string.Format("Retrying ({0}, attempt {1}/{2})...", strategy.Label, globalRetry + 1, maxGlobalRetries)
                                : string.Format("Trying ({0})...", strategy.Label);
                            AppendUploadLog("\n" + infoMsg + "\n");
                            SetUploadStatus(infoMsg, Color.FromRgb(250, 200, 80));
                        }

                        if (strategy.UseStoreMode)
                        {
                            List<string> storeTempZips = new List<string>();
                            try
                            {
                                var regularFiles = new List<string>();
                                foreach (var p in paths)
                                {
                                    if (Directory.Exists(p))
                                    {
                                        string dirName = Path.GetFileName(p.TrimEnd('\\', '/'));
                                        if (string.IsNullOrEmpty(dirName)) dirName = "folder";
                                        string zipPath = Path.Combine(Path.GetTempPath(), "imshare_store_" + dirName + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".zip");
                                        SetUploadStatus("Packing folder for HTTPS...", Color.FromRgb(156, 106, 222));
                                        ZipFile.CreateFromDirectory(p, zipPath);
                                        storeTempZips.Add(zipPath);
                                        regularFiles.Add(zipPath);
                                    }
                                    else if (File.Exists(p))
                                    {
                                        regularFiles.Add(p);
                                    }
                                }

                                if (regularFiles.Count == 0) continue;

                                var storeArgs = new StringBuilder("--yes --ignore-stdin --no-update-check send --store --store-downloads 1 --store-expiration 2h ");
                                foreach (var rf in regularFiles) storeArgs.Append("\"" + rf + "\" ");

                                var storePsi = new ProcessStartInfo
                                {
                                    FileName = crocBin,
                                    Arguments = storeArgs.ToString(),
                                    RedirectStandardOutput = true,
                                    RedirectStandardError = true,
                                    UseShellExecute = false,
                                    CreateNoWindow = true
                                };
                                CrocProcessManager.ApplyProxyEnvironment(storePsi, strategy.ClearProxyEnv);

                                StringBuilder storeOut = new StringBuilder();
                                _senderNudgeRestart = false;
                                string capturedToken = null;
                                bool nextLineIsToken = false;

                                using (var proc = new Process { StartInfo = storePsi })
                                {
                                    lock (_processLock)
                                    {
                                        if (mySessionId != _uploadSessionId) return;
                                        _activeUploadProcess = proc;
                                    }

                                    proc.Start();

                                    Action<string> handleStoreLine = line =>
                                    {
                                        if (mySessionId != _uploadSessionId) return;
                                        string plain = StripAnsiCodes(line).Trim();
                                        storeOut.AppendLine(plain);
                                        AppendUploadLog(plain + "\r\n");

                                        if (nextLineIsToken && !string.IsNullOrEmpty(plain) && !plain.StartsWith("Revoke", StringComparison.OrdinalIgnoreCase) && !plain.StartsWith("croc ", StringComparison.OrdinalIgnoreCase))
                                        {
                                            capturedToken = plain;
                                            nextLineIsToken = false;
                                        }
                                        if (plain.IndexOf("paste this token", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            nextLineIsToken = true;
                                        }
                                        else if (plain.StartsWith("croc-", StringComparison.OrdinalIgnoreCase) && plain.Length > 10 && !plain.Contains(" "))
                                        {
                                            capturedToken = plain;
                                        }
                                        ParseUploadProgress(plain);
                                    };

                                    var tOut = new Thread(() => { try { ReadStreamCharactersWithCrLf(proc.StandardOutput, handleStoreLine); } catch { } }) { IsBackground = true };
                                    var tErr = new Thread(() => { try { ReadStreamCharactersWithCrLf(proc.StandardError, handleStoreLine); } catch { } }) { IsBackground = true };
                                    tOut.Start();
                                    tErr.Start();

                                    while (!proc.WaitForExit(4000))
                                    {
                                        if (_isUploadCancelled || mySessionId != _uploadSessionId)
                                        {
                                            try { if (!proc.HasExited) proc.Kill(); } catch { }
                                            break;
                                        }
                                        if (!_uploadTransferActive && _uploadSignalService != null)
                                        {
                                            _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                                            {
                                                type = "hello",
                                                role = "sender",
                                                crocVersion = CrocInstallerService.GetCrocVersionForBinary(crocBin),
                                                relay = _activeUploadRelay ?? ""
                                            });
                                        }
                                    }
                                    tOut.Join(1000);
                                    tErr.Join(1000);

                                    lock (_processLock)
                                    {
                                        if (_activeUploadProcess == proc) _activeUploadProcess = null;
                                    }

                                    if (_isUploadCancelled || mySessionId != _uploadSessionId) break;

                                    if (proc.ExitCode == 0 && !string.IsNullOrEmpty(capturedToken))
                                    {
                                        _activeUploadStoreToken = capturedToken;
                                        lock (_lastStoreTokens) { _lastStoreTokens[code] = capturedToken; }
                                        AppendUploadLog("\n[HTTPS Relay Token]: " + capturedToken + "\n");
                                        if (_uploadSignalService != null)
                                        {
                                            _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                                            {
                                                type = "store_token",
                                                role = "sender",
                                                crocVersion = CrocInstallerService.GetInstalledCrocVersion(),
                                                storeToken = capturedToken
                                            });
                                        }
                                        transferSuccess = true;
                                        break;
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                AppendUploadLog("\nHTTPS Store Error: " + ex.Message + "\n");
                            }
                            finally
                            {
                                foreach (var z in storeTempZips)
                                {
                                    try { if (File.Exists(z)) File.Delete(z); } catch { }
                                }
                            }
                            if (transferSuccess) break;
                            continue;
                        }

                        bool stripModern = false;
                        for (int flagPass = 0; flagPass < 2; flagPass++)
                        {
                            if (_isUploadCancelled || mySessionId != _uploadSessionId) break;

                            string exeToRun = !string.IsNullOrEmpty(strategy.CrocBinaryOverride) && File.Exists(strategy.CrocBinaryOverride)
                                ? strategy.CrocBinaryOverride
                                : crocBin;

                            string argsStr = BuildCrocArguments(strategy, true, code, paths, null, stripModern, disableCrocCompression);
                            var psi = new ProcessStartInfo
                            {
                                FileName = exeToRun,
                                Arguments = argsStr,
                                RedirectStandardOutput = true,
                                RedirectStandardError = true,
                                UseShellExecute = false,
                                CreateNoWindow = true
                            };
                            CrocProcessManager.ApplyProxyEnvironment(psi, strategy.ClearProxyEnv);

                            _activeUploadRelay = strategy.RelayAddress ?? "";
                            UpdateStatusPillTooltip();
                            _senderNudgeRestart = false;
                            trace.MarkCrocSpawn(strategy.Label, _activeUploadRelay);
                            if (_uploadSignalService != null)
                            {
                                _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                                {
                                    type = "hello",
                                    role = "sender",
                                    crocVersion = CrocInstallerService.GetCrocVersionForBinary(exeToRun),
                                    relay = _activeUploadRelay
                                });
                            }

                            StringBuilder fullOut = new StringBuilder();
                            bool shouldRetryWithoutModernFlags = false;

                            try
                            {
                                using (var proc = new Process { StartInfo = psi })
                                {
                                    lock (_processLock)
                                    {
                                        if (mySessionId != _uploadSessionId) return;
                                        _activeUploadProcess = proc;
                                    }

                                    proc.Start();

                                    var tOut = new Thread(() =>
                                    {
                                        try
                                        {
                                            ReadStreamCharactersWithCrLf(proc.StandardOutput, line =>
                                            {
                                                try
                                                {
                                                    if (mySessionId != _uploadSessionId) return;
                                                    fullOut.AppendLine(line);
                                                    trace.AppendRawLine(line);
                                                    AppendUploadLog(line + "\r\n");
                                                    ParseUploadProgress(line);
                                                }
                                                catch { }
                                            });
                                        }
                                        catch { }
                                    }) { IsBackground = true };

                                    var tErr = new Thread(() =>
                                    {
                                        try
                                        {
                                            ReadStreamCharactersWithCrLf(proc.StandardError, line =>
                                            {
                                                try
                                                {
                                                    if (mySessionId != _uploadSessionId) return;
                                                    fullOut.AppendLine(line);
                                                    trace.AppendRawLine(line);
                                                    AppendUploadLog(line + "\r\n");
                                                    ParseUploadProgress(line);
                                                }
                                                catch { }
                                            });
                                        }
                                        catch { }
                                    }) { IsBackground = true };

                                    tOut.Start();
                                    tErr.Start();

                                    while (!proc.WaitForExit(2000))
                                    {
                                        if (_isUploadCancelled || mySessionId != _uploadSessionId)
                                        {
                                            try { if (!proc.HasExited) proc.Kill(); } catch { }
                                            break;
                                        }
                                        trace.MaybeUploadInterim(_settingsService.Settings.auto_upload_diagnostics);
                                        if (!_uploadTransferActive && _uploadSignalService != null)
                                        {
                                            _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                                            {
                                                type = "hello",
                                                role = "sender",
                                                crocVersion = CrocInstallerService.GetCrocVersionForBinary(exeToRun),
                                                relay = _activeUploadRelay ?? ""
                                            });
                                        }
                                    }
                                    tOut.Join(1000);
                                    tErr.Join(1000);

                                    lock (_processLock)
                                    {
                                        if (_activeUploadProcess == proc) _activeUploadProcess = null;
                                    }

                                    if (_isUploadCancelled || mySessionId != _uploadSessionId) break;
                                    trace.RecordEvent("croc_exit", "code=" + proc.ExitCode);

                                    if (proc.ExitCode == 0)
                                    {
                                        transferSuccess = true;
                                        break;
                                    }

                                    if (_senderNudgeRestart)
                                    {
                                        nudgedOut = true;
                                        trace.nudge_restarts++;
                                        trace.RecordEvent("nudge_restart", _peerUploadCrocVersion ?? "");
                                        if (!_peerUploadNeedsHttps && !string.IsNullOrEmpty(_peerUploadCrocVersion))
                                        {
                                            string matchedBin = CrocInstallerService.EnsureSpecificVersionSync(_peerUploadCrocVersion, msg => SetUploadStatus(msg, Color.FromRgb(156, 106, 222)));
                                            if (!string.IsNullOrEmpty(matchedBin)) peerOverrideBin = matchedBin;
                                        }
                                        break;
                                    }

                                    string outStr = fullOut.ToString();
                                    if (!stripModern && CrocProcessManager.IsInvalidFlagError(outStr))
                                    {
                                        stripModern = true;
                                        shouldRetryWithoutModernFlags = true;
                                    }
                                    else if (CrocProcessManager.IsVersionOrAuthMismatchError(outStr))
                                    {
                                        if (!triedMidTransferUpdate)
                                        {
                                            triedMidTransferUpdate = true;
                                            SetUploadStatus("Version mismatch — updating engine...", Color.FromRgb(156, 106, 222));
                                            bool updated;
                                            CrocInstallerService.CheckAndUpdateNowSync(msg => SetUploadStatus(msg, Color.FromRgb(156, 106, 222)), out updated);
                                            crocBin = CrocInstallerService.FindCrocBinary();
                                            if (updated)
                                            {
                                                attempt--;
                                                break;
                                            }
                                        }
                                        if (!string.IsNullOrEmpty(_peerUploadCrocVersion) &&
                                            CrocInstallerService.IsVersionDifferent(CrocInstallerService.GetCrocVersionForBinary(exeToRun), _peerUploadCrocVersion))
                                        {
                                            SetUploadStatus("Matching peer croc v" + CrocInstallerService.NormalizeVersion(_peerUploadCrocVersion) + "...", Color.FromRgb(156, 106, 222));
                                            string matchedBin = CrocInstallerService.EnsureSpecificVersionSync(_peerUploadCrocVersion, null);
                                            if (!string.IsNullOrEmpty(matchedBin) && !string.Equals(matchedBin, exeToRun, StringComparison.OrdinalIgnoreCase))
                                            {
                                                peerOverrideBin = matchedBin;
                                                strategy.CrocBinaryOverride = matchedBin;
                                                attempt--;
                                                break;
                                            }
                                        }
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                AppendUploadLog("\nError: " + ex.Message + "\n");
                                break;
                            }

                            if (!shouldRetryWithoutModernFlags) break;
                        }

                        if (transferSuccess || _isUploadCancelled || mySessionId != _uploadSessionId) break;
                        if (nudgedOut || _senderNudgeRestart) break;
                        if (_peerUploadNeedsHttps && !strategy.UseStoreMode) continue;
                    }

                    if (transferSuccess || _isUploadCancelled || mySessionId != _uploadSessionId) break;

                    if (_senderNudgeRestart || _peerUploadNeedsHttps || !string.IsNullOrEmpty(peerOverrideBin))
                    {
                        _senderNudgeRestart = false;
                        globalRetry++;
                        continue;
                    }

                    globalRetry++;
                    if (globalRetry < maxGlobalRetries && !_isUploadCancelled && mySessionId == _uploadSessionId)
                    {
                        int waitSec = globalRetry <= 2 ? 1 : 2;
                        for (int countdown = waitSec; countdown >= 1; countdown--)
                        {
                            if (_isUploadCancelled || mySessionId != _uploadSessionId) break;
                            SetUploadStatus(string.Format("Interrupted. Auto-retrying in {0}s... ({1}/{2})", countdown, globalRetry, maxGlobalRetries), Color.FromRgb(250, 200, 80));
                            Thread.Sleep(1000);
                        }
                    }
                }

                trace.Finish(transferSuccess ? "success" : (_isUploadCancelled ? "cancelled" : "failed"), 0);
                trace.UploadAsync(_settingsService.Settings.auto_upload_diagnostics);

                if (mySessionId != _uploadSessionId) return;

                try
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try
                        {
                            if (mySessionId != _uploadSessionId) return;

                            _isUploadWorking = false;
                            _uploadTransferActive = false;
                            _isCompressingUpload = false;
                            _compressRequestedMidUpload = false;
                            string succName = _currentActiveUploadItem != null ? _currentActiveUploadItem.DisplayName : "File";
                            _currentActiveUploadItem = null;
                            _activeUploadPaths.Clear();
                            _originalActiveUploadPaths.Clear();
                            _dotTimer.Stop();

                            if (transferSuccess)
                            {
                                SetUploadProgress(100);
                                SetUploadStatus("Complete!", Color.FromRgb(74, 222, 128));
                                TriggerSuccessAnimation(_uploadSuccessCard, _uploadSuccessScale, "Upload Complete! (" + succName + ")", _lblUploadSuccessText);

                                foreach (var p in paths)
                                {
                                    bool removeTemp = false;
                                    lock (_tempFilesToDelete) { removeTemp = _tempFilesToDelete.Contains(p); if (removeTemp) _tempFilesToDelete.Remove(p); }
                                    if (removeTemp)
                                    {
                                        try { File.Delete(p); } catch { }
                                    }
                                }
                            }
                            else if (_isUploadCancelled)
                            {
                                SetUploadStatus("Cancelled.", Color.FromRgb(250, 200, 80));
                            }
                            else
                            {
                                SetUploadStatus("Failed after retries.", Color.FromRgb(255, 107, 107));
                            }

                            if (_settingsService.Settings.active_transfer != null)
                            {
                                _settingsService.Settings.active_transfer.status = transferSuccess ? "completed" : (_isUploadCancelled ? "cancelled" : "failed");
                                _settingsService.SaveSettings();
                            }

                            ProcessNextUpload();
                        }
                        catch { }
                    }));
                }
                catch { }
            });
        }

        private void ParseUploadProgress(string line)
        {
            try
            {
                string trimmedCheck = (line ?? "").Trim();
                var quickProgM = Regex.Match(trimmedCheck, @"(?:([^\s|]+)\s+)?(\d+)%\s*\|\s*[^|]*\s*\|\s*\(([^)]+)\)(?:\s*\[([^\]]+)\])?(?:\s*(\d+)/(\d+))?");
                if (!quickProgM.Success)
                {
                    quickProgM = Regex.Match(trimmedCheck, @"(\d+)%\s+.*?\(([^)]+)\)");
                }
                if (quickProgM.Success && !trimmedCheck.StartsWith("Hashing", StringComparison.OrdinalIgnoreCase))
                {
                    int qPct;
                    int qpIdx = (quickProgM.Groups[2].Success && int.TryParse(quickProgM.Groups[2].Value, out qPct)) ? 2 : 1;
                    if (int.TryParse(quickProgM.Groups[qpIdx].Value, out qPct) && qPct < 100)
                    {
                        long now = AppLogger.GetMonotonicMs();
                        if (now - _lastUploadUiTickMs < 66) return;
                        _lastUploadUiTickMs = now;
                    }
                }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        string cleanLine = line.Trim();

                        if (cleanLine.Contains("Code is:") || cleanLine.Contains("On the other computer"))
                        {
                            var tr = _activeUploadTrace;
                            if (tr != null) tr.RecordEvent("croc_waiting", _activeUploadRelay ?? "");
                            SetUploadProgress(100);
                            string codeVal = _settingsService.Settings.code ?? "";
                            if (cleanLine.Contains("Code is:"))
                            {
                                codeVal = cleanLine.Substring(cleanLine.IndexOf("Code is:") + 8).Trim();
                            }
                            SetUploadStatus("Waiting for receiver...", Color.FromRgb(96, 165, 250), "Code: " + codeVal + " — ready to connect", "⏳", true);
                            if (!string.IsNullOrEmpty(codeVal))
                            {
                                _chatService.ConnectRoom(codeVal, "Sender");
                            }
                            return;
                        }

                        if (cleanLine.StartsWith("Sending (->") || cleanLine.IndexOf("opening transfer channels", StringComparison.OrdinalIgnoreCase) >= 0 || cleanLine.IndexOf("authenticating code", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            _uploadTransferActive = true;
                            var tr = _activeUploadTrace;
                            if (tr != null)
                            {
                                if (cleanLine.StartsWith("Sending (->"))
                                {
                                    tr.MarkPeerConnect();
                                    tr.RecordEvent("croc_channels_open", cleanLine);
                                }
                                else if (cleanLine.IndexOf("authenticating code", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    tr.MarkPeerConnect();
                                    tr.RecordEvent("croc_authenticating", cleanLine);
                                }
                                else
                                {
                                    tr.MarkPeerConnect();
                                }
                            }
                            SetUploadStatus("Receiver connected!", Color.FromRgb(74, 222, 128), "Transferring data to peer...", "⚡", true);
                            return;
                        }

                        if (cleanLine.IndexOf("transfer interruption", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            cleanLine.IndexOf("Retrying securely", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            SetUploadStatus("Interrupted. Croc reconnecting...", Color.FromRgb(250, 200, 80));
                            return;
                        }

                        if (cleanLine.IndexOf("authentication failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            cleanLine.IndexOf("broken pipe", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            SetUploadStatus("Connection lost. Retrying...", Color.FromRgb(250, 200, 80));
                            return;
                        }

                        var hashM = Regex.Match(cleanLine, @"Hashing\s+(.+?)\s+(\d+)%\s+.*?\(([^)]+)\)");
                        if (hashM.Success)
                        {
                            int pct;
                            if (int.TryParse(hashM.Groups[2].Value, out pct))
                            {
                                SetUploadProgress(pct);
                            }
                            string sp = hashM.Groups[3].Value.Trim();
                            _lblUploadSpeed.Text = sp;
                            SetUploadStatus("Hashing... " + pct + "%", Color.FromRgb(250, 200, 80));
                            return;
                        }

                        var singleSendM = Regex.Match(cleanLine, @"Sending '(.+)' \((.+)\)");
                        if (singleSendM.Success)
                        {
                            string singleName = singleSendM.Groups[1].Value.Trim();
                            string singleSz = singleSendM.Groups[2].Value.Trim();
                            _lblUploadFileName.Text = singleName;
                            _lblUploadFileSize.Text = "(" + singleSz + ")";
                            if (_currentActiveUploadItem != null)
                            {
                                _currentActiveUploadItem.DisplayName = singleName;
                            }
                        }

                        var sendM = Regex.Match(cleanLine, @"Sending (\d+) files(?: and (\d+) folders)? \(([^)]+)\)");
                        if (sendM.Success)
                        {
                            int fc;
                            if (int.TryParse(sendM.Groups[1].Value, out fc))
                            {
                                string nameStr = fc == 1 ? "1 file" : fc + " files";
                                _lblUploadFileName.Text = nameStr;
                                if (_currentActiveUploadItem != null)
                                {
                                    _currentActiveUploadItem.DisplayName = nameStr;
                                }
                            }
                            string totalSz = sendM.Groups[3].Value.Trim();
                            _lblUploadFileSize.Text = "(" + totalSz + ")";
                            SetUploadStatus("Loading...", Color.FromRgb(250, 200, 80));
                            return;
                        }

                        var progM = Regex.Match(cleanLine, @"(?:([^\s|]+)\s+)?(\d+)%\s*\|\s*[^|]*\s*\|\s*\(([^)]+)\)(?:\s*\[([^\]]+)\])?(?:\s*(\d+)/(\d+))?");
                        if (!progM.Success)
                        {
                            progM = Regex.Match(cleanLine, @"(\d+)%\s+.*?\(([^)]+)\)");
                        }
                        if (progM.Success)
                        {
                            int pct;
                            int pIdx = (progM.Groups[2].Success && int.TryParse(progM.Groups[2].Value, out pct)) ? 2 : 1;
                            if (int.TryParse(progM.Groups[pIdx].Value, out pct))
                            {
                                if (pct > 0)
                                {
                                    var tr = _activeUploadTrace;
                                    if (tr != null) tr.MarkFirstByte();
                                }
                                SetUploadProgress(pct);
                            }
                            string info = progM.Groups[3].Success ? progM.Groups[3].Value.Trim() : (progM.Groups[2].Success ? progM.Groups[2].Value.Trim() : "");
                            if (info.Contains(","))
                            {
                                string[] sp = info.Split(',');
                                if (sp.Length > 1) _lblUploadSpeed.Text = sp[1].Trim();
                            }
                            else
                            {
                                _lblUploadSpeed.Text = info;
                            }
                            if (progM.Groups.Count > 4 && progM.Groups[4].Success)
                            {
                                _lblUploadETA.Text = progM.Groups[4].Value.Trim();
                            }

                            string curIdx = (progM.Groups.Count > 5 && progM.Groups[5].Success) ? progM.Groups[5].Value : null;
                            string totIdx = (progM.Groups.Count > 6 && progM.Groups[6].Success) ? progM.Groups[6].Value : null;
                            if (!string.IsNullOrEmpty(curIdx) && !string.IsNullOrEmpty(totIdx))
                            {
                                SetUploadStatus(string.Format("Uploading file {0}/{1}... {2}%", curIdx, totIdx, pct), Color.FromRgb(156, 106, 222));
                            }
                            else
                            {
                                SetUploadStatus("Uploading... " + pct + "%", Color.FromRgb(156, 106, 222));
                            }
                        }
                    }
                    catch { }
                }));
            }
            catch { }
        }

        private void UpdateUploadFillWidth()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { UpdateUploadFillWidth(); })); } catch { }
                return;
            }

            if (_pbUploadTrack != null && _pbUploadFill != null)
            {
                double trackW = _pbUploadTrack.ActualWidth;
                if (trackW > 0)
                {
                    _pbUploadFill.Width = (trackW * _uploadPercent) / 100.0;
                }
            }
        }

        private void SetUploadProgress(int percent)
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { SetUploadProgress(percent); })); } catch { }
                return;
            }

            _uploadPercent = Math.Max(0, Math.Min(100, percent));
            UpdateUploadFillWidth();
            if (_lblUploadPercent != null)
            {
                _lblUploadPercent.Text = _uploadPercent > 0 ? (_uploadPercent + "%") : "";
            }
        }

        private void ClearUpload()
        {
            try
            {
                AppLogger.Log("ClearUpload button clicked: cancelling current active upload...");
                Interlocked.Increment(ref _uploadSessionId);
                _isUploadCancelled = true;
                _uploadTransferActive = false;
                _isCompressingUpload = false;
                _compressRequestedMidUpload = false;
                _activeUploadCode = null;
                lock (_processLock)
                {
                    if (_activeUploadProcess != null && !_activeUploadProcess.HasExited)
                    {
                        try { _activeUploadProcess.Kill(); } catch { }
                        _activeUploadProcess = null;
                    }
                }

                lock (_tempFilesToDelete)
                {
                    for (int i = 0; i < _tempFilesToDelete.Count; i++)
                    {
                        try { if (File.Exists(_tempFilesToDelete[i])) File.Delete(_tempFilesToDelete[i]); } catch { }
                    }
                    _tempFilesToDelete.Clear();
                }

                _currentActiveUploadItem = null;
                _activeUploadPaths.Clear();
                _originalActiveUploadPaths.Clear();

                _txtUploadPath.Clear();
                _lblUploadFileName.Text = "No File Selected";
                _lblUploadFileSize.Text = "";
                UpdateUploadPreview(null, false);
                SetUploadProgress(0);
                _lblUploadSpeed.Text = "";
                _lblUploadETA.Text = "";
                _isUploadWorking = false;

                string code = _settingsService.Settings.code;
                if (!string.IsNullOrEmpty(code))
                {
                    _chatService.ConnectRoom(code, "Sender");
                }

                if (_uploadQueue.Count > 0)
                {
                    AppLogger.Log("ClearUpload: " + _uploadQueue.Count + " item(s) in queue -> processing next.");
                    SetUploadStatus("Skipped", Color.FromRgb(250, 200, 80), "Loading next item in queue...", "⏳", true);
                    ProcessNextUpload();
                }
                else
                {
                    SetUploadStatus("Cleared!", Color.FromRgb(250, 200, 80), "Upload queue is empty", "✓", false);
                    ScheduleStatusReset(3);
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("ClearUpload", ex);
            }
        }

        private void TriggerSuccessAnimation(Border card, ScaleTransform scale, string message, TextBlock label = null)
        {
            if (card == null) return;
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { TriggerSuccessAnimation(card, scale, message, label); })); } catch { }
                return;
            }

            if (label != null && !string.IsNullOrEmpty(message))
            {
                label.Text = message;
            }

            card.Visibility = Visibility.Visible;
            card.Opacity = 0;

            if (scale != null)
            {
                var scaleAnim = new DoubleAnimation(0.92, 1.0, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut }
                };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
            }

            var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200));
            card.BeginAnimation(UIElement.OpacityProperty, fadeIn);

            // Auto-fade timer after 3.5 seconds
            var fadeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3500) };
            fadeTimer.Tick += (s, e) =>
            {
                fadeTimer.Stop();
                var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(450));
                fadeOut.Completed += (s2, e2) =>
                {
                    card.Visibility = Visibility.Collapsed;
                };
                card.BeginAnimation(UIElement.OpacityProperty, fadeOut);
            };
            fadeTimer.Start();
        }

        private void SetUploadStatus(string text, Color color)
        {
            SetUploadStatus(text, color, null);
        }

        private void SetUploadStatus(string title, Color color, string subtitle, string icon = "📡", bool showDots = true)
        {
            if (title.StartsWith("Complete", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Cleared", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Cancelled", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Failed", StringComparison.OrdinalIgnoreCase))
            {
                showDots = false;
                ScheduleStatusReset(3);
            }

            _statusBaseText = title ?? "";

            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { SetUploadStatus(title, color, subtitle, icon, showDots); })); } catch { }
                return;
            }

            if (_lblTitleStatus != null)
            {
                _lblTitleStatus.Text = _statusBaseText;
            }
            if (_statusDot != null)
            {
                _statusDot.Fill = new SolidColorBrush(color);
            }

            if (showDots)
            {
                if (!_dotTimer.IsEnabled) _dotTimer.Start();
            }
            else
            {
                _dotTimer.Stop();
                if (_lblStatusSignal != null) _lblStatusSignal.Text = "ılı";
            }
        }

        private void AppendUploadLog(string text)
        {
            CrocProcessManager.AppendDebugLog(text);
        }
        #endregion

        #region Download Logic
        private void StartDownload()
        {
            string code = _txtDownloadCode != null ? _txtDownloadCode.Text.Trim() : "";
            StartDownloadWithCode(code, false);
        }

        private void StartDownloadWithCode(string code, bool isHotRestart)
        {
            try
            {
                if (_downloadDebounceTimer != null) _downloadDebounceTimer.Stop();

                if (string.IsNullOrEmpty(code))
                {
                    SetDownloadStatus("Please enter a code.", Color.FromRgb(255, 107, 107));
                    return;
                }

                if (code.Length < 6)
                {
                    SetDownloadStatus("Code must be at least 6 characters.", Color.FromRgb(255, 107, 107));
                    return;
                }

                if (_isDownloadWorking && !isHotRestart)
                {
                    if (!string.IsNullOrEmpty(_activeDownloadCode) && _activeDownloadCode.Equals(code, StringComparison.OrdinalIgnoreCase))
                    {
                        SetDownloadStatus("Connecting to sender (" + code + ")...", Color.FromRgb(0, 180, 216));
                        return;
                    }

                    AppLogger.Log("StartDownload: Cancelling current receive (" + _activeDownloadCode + ") to start new code: " + code);
                    ClearDownload();
                }

                if (isHotRestart)
                {
                    lock (_processLock)
                    {
                        if (_activeDownloadProcess != null && !_activeDownloadProcess.HasExited)
                        {
                            try { _activeDownloadProcess.Kill(); } catch { }
                            _activeDownloadProcess = null;
                        }
                    }
                }

                AppLogger.Log("StartDownload: initiating receive for code: " + code + (isHotRestart ? " (hot-restart)" : ""));
                _activeDownloadCode = code;
                _lastDownloadCode = code;
                _chatService.ConnectRoom(code, "Receiver");

                if (_downloadSignalService != null)
                {
                    _downloadSignalService.ConnectRoom(code);
                }

                _isDownloadCancelled = false;
                _downloadTransferActive = false;
                _receiverNudgeRestart = false;
                if (!isHotRestart)
                {
                    _peerDownloadCrocVersion = null;
                    _peerDownloadRelay = null;
                    _peerDownloadStoreToken = null;
                }
                _isDownloadWorking = true;
                _settingsService.Settings.download_code = code;
                _settingsService.SaveSettings();

                if (_btnStartDownload != null)
                {
                    _btnStartDownload.Content = "⏳";
                }

                SetDownloadStatus("Connecting to sender...", Color.FromRgb(0, 180, 216));
                _dotTimer.Start();
            }
            catch (Exception ex)
            {
                AppLogger.LogException("StartDownload.Init", ex);
                return;
            }

            int mySessionId = Interlocked.Increment(ref _downloadSessionId);
            TransferSessionTrace trace = new TransferSessionTrace(
                "receiver",
                code,
                CrocInstallerService.GetInstalledCrocVersion(),
                0,
                0,
                false);
            _activeDownloadTrace = trace;
            if (_downloadSignalService != null && _downloadSignalService.IsConnected) trace.MarkSignalConnected();

            ThreadPool.QueueUserWorkItem(delegate
            {
                string crocBin = CrocInstallerService.EnsureCrocReadySync(msg => SetDownloadStatus(msg, Color.FromRgb(0, 180, 216)));
                if (string.IsNullOrEmpty(crocBin) || !File.Exists(crocBin))
                {
                    crocBin = CrocInstallerService.FindCrocBinary();
                }
                trace.croc_version = CrocInstallerService.NormalizeVersion(CrocInstallerService.GetCrocVersionForBinary(crocBin));

                if (_downloadSignalService != null)
                {
                    _downloadSignalService.SendSignalAsync(new TransferSignalMessage
                    {
                        type = "hello",
                        role = "receiver",
                        crocVersion = CrocInstallerService.GetCrocVersionForBinary(crocBin)
                    });
                }

                // Wait up to 1600ms for sender's relay hello/replay from WebSocket before spawning croc
                for (int w = 0; w < 64; w++)
                {
                    if (_isDownloadCancelled || mySessionId != _downloadSessionId) break;
                    if (!string.IsNullOrEmpty(_peerDownloadRelay) || !string.IsNullOrEmpty(_peerDownloadStoreToken)) break;
                    Thread.Sleep(25);
                }

                int maxGlobalRetries = 8;
                int globalRetry = 0;
                bool transferSuccess = false;
                bool triedSelfUpdate = false;
                bool triedLegacyMatrix = false;
                string downloadedPath = null;
                string downloadedName = null;
                string downloadedSize = null;
                string peerOverrideBin = null;

                while (globalRetry < maxGlobalRetries && !_isDownloadCancelled && mySessionId == _downloadSessionId && !transferSuccess)
                {
                    string targetDownloadDir = null;
                    if (_settingsService.Settings.use_custom_download_dir && !string.IsNullOrEmpty(_settingsService.Settings.custom_download_dir))
                    {
                        targetDownloadDir = _settingsService.Settings.custom_download_dir.Trim().Trim('"');
                    }
                    else if (!string.IsNullOrEmpty(_explicitDownloadDir))
                    {
                        targetDownloadDir = _explicitDownloadDir.Trim().Trim('"');
                    }
                    else
                    {
                        string cwd = Directory.GetCurrentDirectory();
                        if (!string.IsNullOrEmpty(cwd) && !string.Equals(cwd, AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                        {
                            targetDownloadDir = cwd;
                        }
                        else
                        {
                            string baseDirTest = AppDomain.CurrentDomain.BaseDirectory;
                            try
                            {
                                string probe = Path.Combine(baseDirTest, ".imshare_dl_" + Guid.NewGuid().ToString("N") + ".tmp");
                                using (var fs = File.Create(probe)) { }
                                File.Delete(probe);
                            }
                            catch
                            {
                                targetDownloadDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                            }
                        }
                    }

                    if (!string.IsNullOrEmpty(targetDownloadDir))
                    {
                        try { Directory.CreateDirectory(targetDownloadDir); } catch { }
                    }

                    // 1. If sender provided an HTTPS Port-443 store token, receive directly via HTTPS!
                    if (!string.IsNullOrEmpty(_peerDownloadStoreToken))
                    {
                        string tokenToUse = _peerDownloadStoreToken;
                        SetDownloadStatus("Downloading via HTTPS relay...", Color.FromRgb(0, 180, 216));
                        AppendDownloadLog("\nReceiving via Encrypted HTTPS Relay (Port 443)...\n");

                        var storePsi = new ProcessStartInfo
                        {
                            FileName = crocBin,
                            Arguments = "--yes --ignore-stdin --overwrite " +
                                (!string.IsNullOrEmpty(targetDownloadDir) ? "--out \"" + targetDownloadDir + "\" " : "") +
                                "\"" + tokenToUse + "\"",
                            RedirectStandardOutput = true,
                            RedirectStandardError = true,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WorkingDirectory = (!string.IsNullOrEmpty(targetDownloadDir) && Directory.Exists(targetDownloadDir))
                                ? targetDownloadDir
                                : AppDomain.CurrentDomain.BaseDirectory
                        };

                        try
                        {
                            using (var proc = new Process { StartInfo = storePsi })
                            {
                                lock (_processLock)
                                {
                                    if (mySessionId != _downloadSessionId) return;
                                    _activeDownloadProcess = proc;
                                }
                                proc.Start();

                                var tOut = new Thread(() => { try { ReadStreamCharactersWithCrLf(proc.StandardOutput, line => { if (mySessionId == _downloadSessionId) { AppendDownloadLog(line + "\r\n"); ParseDownloadProgress(line, ref downloadedName, ref downloadedSize, ref downloadedPath); } }); } catch { } }) { IsBackground = true };
                                var tErr = new Thread(() => { try { ReadStreamCharactersWithCrLf(proc.StandardError, line => { if (mySessionId == _downloadSessionId) { AppendDownloadLog(line + "\r\n"); ParseDownloadProgress(line, ref downloadedName, ref downloadedSize, ref downloadedPath); } }); } catch { } }) { IsBackground = true };
                                tOut.Start();
                                tErr.Start();
                                proc.WaitForExit();
                                tOut.Join(1000);
                                tErr.Join(1000);

                                lock (_processLock) { if (_activeDownloadProcess == proc) _activeDownloadProcess = null; }

                                if (_isDownloadCancelled || mySessionId != _downloadSessionId) break;
                                if (proc.ExitCode == 0)
                                {
                                    transferSuccess = true;
                                    if (string.IsNullOrEmpty(downloadedPath) && !string.IsNullOrEmpty(downloadedName))
                                    {
                                        string targetBase = targetDownloadDir ?? Directory.GetCurrentDirectory();
                                        downloadedPath = Path.Combine(targetBase, downloadedName);
                                    }
                                    break;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            AppendDownloadLog("\nHTTPS Receive Error: " + ex.Message + "\n");
                        }
                    }

                    bool anyPort9009;
                    var strategies = CrocProcessManager.BuildTransferStrategies(_settingsService.Settings, false, _peerDownloadRelay, out anyPort9009);
                    trace.MarkRelayProbed(CrocProcessManager.GetRelayRttSnapshotJson());
                    if (!string.IsNullOrEmpty(_peerDownloadRelay)) trace.peer_relay = _peerDownloadRelay;

                    if (!anyPort9009 && string.IsNullOrEmpty(_peerDownloadStoreToken) && _downloadSignalService != null)
                    {
                        SetDownloadStatus("Port 9009 blocked — requesting HTTPS...", Color.FromRgb(250, 200, 80));
                        _downloadSignalService.SendSignalAsync(new TransferSignalMessage
                        {
                            type = "need_https",
                            role = "receiver",
                            crocVersion = CrocInstallerService.GetCrocVersionForBinary(crocBin)
                        });
                        for (int w = 0; w < 25; w++)
                        {
                            if (_isDownloadCancelled || mySessionId != _downloadSessionId || !string.IsNullOrEmpty(_peerDownloadStoreToken)) break;
                            Thread.Sleep(500);
                        }
                        if (!string.IsNullOrEmpty(_peerDownloadStoreToken))
                        {
                            continue;
                        }
                    }

                    if (!string.IsNullOrEmpty(peerOverrideBin) && File.Exists(peerOverrideBin))
                    {
                        foreach (var st in strategies) st.CrocBinaryOverride = peerOverrideBin;
                    }

                    for (int attempt = 0; attempt < strategies.Count; attempt++)
                    {
                        if (_isDownloadCancelled || mySessionId != _downloadSessionId) break;
                        if (!string.IsNullOrEmpty(_peerDownloadStoreToken)) break;

                        var strategy = strategies[attempt];
                        bool nudgedOut = false;

                        if (globalRetry > 0 || attempt > 0)
                        {
                            string infoMsg = globalRetry > 0
                                ? string.Format("Waiting for sender... (Attempt {0}/{1})", globalRetry + 1, maxGlobalRetries)
                                : string.Format("Connecting ({0})...", strategy.Label);
                            AppendDownloadLog("\n" + infoMsg + "\n");
                            SetDownloadStatus(infoMsg, Color.FromRgb(250, 200, 80));
                        }

                        bool stripModern = false;
                        for (int flagPass = 0; flagPass < 2; flagPass++)
                        {
                            if (_isDownloadCancelled || mySessionId != _downloadSessionId) break;

                            string exeToRun = !string.IsNullOrEmpty(strategy.CrocBinaryOverride) && File.Exists(strategy.CrocBinaryOverride)
                                ? strategy.CrocBinaryOverride
                                : crocBin;

                            string argsStr = BuildCrocArguments(strategy, false, code, null, targetDownloadDir, stripModern, false);
                            var psi = new ProcessStartInfo
                            {
                                FileName = exeToRun,
                                Arguments = argsStr,
                                RedirectStandardOutput = true,
                                RedirectStandardError = true,
                                UseShellExecute = false,
                                CreateNoWindow = true,
                                WorkingDirectory = (!string.IsNullOrEmpty(targetDownloadDir) && Directory.Exists(targetDownloadDir))
                                    ? targetDownloadDir
                                    : AppDomain.CurrentDomain.BaseDirectory
                            };
                            CrocProcessManager.ApplyProxyEnvironment(psi, strategy.ClearProxyEnv);
                            _activeDownloadRelay = strategy.RelayAddress ?? "";
                            UpdateStatusPillTooltip();
                            trace.MarkCrocSpawn(strategy.Label, _activeDownloadRelay);

                            StringBuilder fullOut = new StringBuilder();
                            _receiverNudgeRestart = false;
                            bool shouldRetryWithoutModernFlags = false;

                            try
                            {
                                using (var proc = new Process { StartInfo = psi })
                                {
                                    lock (_processLock)
                                    {
                                        if (mySessionId != _downloadSessionId) return;
                                        _activeDownloadProcess = proc;
                                    }

                                    proc.Start();

                                    var tOut = new Thread(() =>
                                    {
                                        try
                                        {
                                            ReadStreamCharactersWithCrLf(proc.StandardOutput, line =>
                                            {
                                                try
                                                {
                                                    if (mySessionId != _downloadSessionId) return;
                                                    fullOut.AppendLine(line);
                                                    trace.AppendRawLine(line);
                                                    AppendDownloadLog(line + "\r\n");
                                                    ParseDownloadProgress(line, ref downloadedName, ref downloadedSize, ref downloadedPath);
                                                }
                                                catch { }
                                            });
                                        }
                                        catch { }
                                    }) { IsBackground = true };

                                    var tErr = new Thread(() =>
                                    {
                                        try
                                        {
                                            ReadStreamCharactersWithCrLf(proc.StandardError, line =>
                                            {
                                                try
                                                {
                                                    if (mySessionId != _downloadSessionId) return;
                                                    fullOut.AppendLine(line);
                                                    trace.AppendRawLine(line);
                                                    AppendDownloadLog(line + "\r\n");
                                                    ParseDownloadProgress(line, ref downloadedName, ref downloadedSize, ref downloadedPath);
                                                }
                                                catch { }
                                            });
                                        }
                                        catch { }
                                    }) { IsBackground = true };

                                    tOut.Start();
                                    tErr.Start();

                                    while (!proc.WaitForExit(2000))
                                    {
                                        if (_isDownloadCancelled || mySessionId != _downloadSessionId)
                                        {
                                            try { if (!proc.HasExited) proc.Kill(); } catch { }
                                            break;
                                        }
                                        trace.MaybeUploadInterim(_settingsService.Settings.auto_upload_diagnostics);
                                        if (!_downloadTransferActive && _downloadSignalService != null)
                                        {
                                            _downloadSignalService.SendSignalAsync(new TransferSignalMessage
                                            {
                                                type = "hello",
                                                role = "receiver",
                                                crocVersion = CrocInstallerService.GetCrocVersionForBinary(crocBin),
                                                relay = _activeDownloadRelay ?? ""
                                            });
                                        }
                                    }
                                    tOut.Join(1000);
                                    tErr.Join(1000);

                                    lock (_processLock)
                                    {
                                        if (_activeDownloadProcess == proc) _activeDownloadProcess = null;
                                    }

                                    if (_isDownloadCancelled || mySessionId != _downloadSessionId) break;
                                    trace.RecordEvent("croc_exit", "code=" + proc.ExitCode);

                                    if (proc.ExitCode == 0)
                                    {
                                        transferSuccess = true;
                                        if (string.IsNullOrEmpty(downloadedPath) && !string.IsNullOrEmpty(downloadedName))
                                        {
                                            string targetBase = targetDownloadDir ?? Directory.GetCurrentDirectory();
                                            downloadedPath = Path.Combine(targetBase, downloadedName);
                                        }
                                        break;
                                    }

                                    if (_receiverNudgeRestart)
                                    {
                                        nudgedOut = true;
                                        trace.nudge_restarts++;
                                        trace.RecordEvent("nudge_restart", _peerDownloadRelay ?? "");
                                        break;
                                    }

                                    string outStr = fullOut.ToString();
                                    if (!stripModern && CrocProcessManager.IsInvalidFlagError(outStr))
                                    {
                                        stripModern = true;
                                        shouldRetryWithoutModernFlags = true;
                                    }
                                    else if (CrocProcessManager.IsVersionOrAuthMismatchError(outStr))
                                    {
                                        if (!triedSelfUpdate)
                                        {
                                            triedSelfUpdate = true;
                                            SetDownloadStatus("Version mismatch — updating engine...", Color.FromRgb(0, 180, 216));
                                            bool updated;
                                            CrocInstallerService.CheckAndUpdateNowSync(msg => SetDownloadStatus(msg, Color.FromRgb(0, 180, 216)), out updated);
                                            crocBin = CrocInstallerService.FindCrocBinary();
                                            if (updated)
                                            {
                                                attempt--;
                                                break;
                                            }
                                        }
                                        if (!string.IsNullOrEmpty(_peerDownloadCrocVersion) &&
                                            CrocInstallerService.IsVersionDifferent(CrocInstallerService.GetCrocVersionForBinary(exeToRun), _peerDownloadCrocVersion))
                                        {
                                            SetDownloadStatus("Matching sender croc v" + CrocInstallerService.NormalizeVersion(_peerDownloadCrocVersion) + "...", Color.FromRgb(0, 180, 216));
                                            string matchedBin = CrocInstallerService.EnsureSpecificVersionSync(_peerDownloadCrocVersion, null);
                                            if (!string.IsNullOrEmpty(matchedBin) && !string.Equals(matchedBin, exeToRun, StringComparison.OrdinalIgnoreCase))
                                            {
                                                peerOverrideBin = matchedBin;
                                                strategy.CrocBinaryOverride = matchedBin;
                                                attempt--;
                                                break;
                                            }
                                        }
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                AppendDownloadLog("\nError: " + ex.Message + "\n");
                                break;
                            }

                            if (!shouldRetryWithoutModernFlags) break;
                        }

                        if (transferSuccess || _isDownloadCancelled || mySessionId != _downloadSessionId) break;
                        if (nudgedOut || !string.IsNullOrEmpty(_peerDownloadStoreToken) || _receiverNudgeRestart) break;
                    }

                    if (transferSuccess || _isDownloadCancelled || mySessionId != _downloadSessionId) break;

                    if (!string.IsNullOrEmpty(_peerDownloadStoreToken) || _receiverNudgeRestart)
                    {
                        _receiverNudgeRestart = false;
                        globalRetry++;
                        continue;
                    }

                    // Legacy plain-croc compatibility matrix (v11.4.0 / v10.4.2) when sender has no iMShare signaling
                    if (globalRetry >= 1 && string.IsNullOrEmpty(_peerDownloadCrocVersion) && !triedLegacyMatrix && string.IsNullOrEmpty(_settingsService.Settings.custom_relay_server))
                    {
                        triedLegacyMatrix = true;
                        var legacyPairs = new[]
                        {
                            new { Tag = "v11.4.0", Relay = "142.132.189.179:9009" },
                            new { Tag = "v10.4.2", Relay = "croc.schollz.com:9009" }
                        };
                        foreach (var lp in legacyPairs)
                        {
                            if (_isDownloadCancelled || mySessionId != _downloadSessionId || transferSuccess) break;
                            SetDownloadStatus("Trying legacy compatibility (" + lp.Tag + ")...", Color.FromRgb(250, 200, 80));
                            string legacyBin = CrocInstallerService.EnsureSpecificVersionSync(lp.Tag, null);
                            if (string.IsNullOrEmpty(legacyBin) || !File.Exists(legacyBin)) continue;

                            var legacyPsi = new ProcessStartInfo
                            {
                                FileName = legacyBin,
                                Arguments = "--yes --ignore-stdin --overwrite " +
                                    (!string.IsNullOrEmpty(targetDownloadDir) ? "--out \"" + targetDownloadDir + "\" " : "") +
                                    "--relay \"" + lp.Relay + "\" \"" + code + "\"",
                                RedirectStandardOutput = true,
                                RedirectStandardError = true,
                                UseShellExecute = false,
                                CreateNoWindow = true,
                                WorkingDirectory = (!string.IsNullOrEmpty(targetDownloadDir) && Directory.Exists(targetDownloadDir))
                                    ? targetDownloadDir
                                    : AppDomain.CurrentDomain.BaseDirectory
                            };
                            CrocProcessManager.ApplyProxyEnvironment(legacyPsi, true);

                            try
                            {
                                using (var proc = new Process { StartInfo = legacyPsi })
                                {
                                    lock (_processLock)
                                    {
                                        if (mySessionId != _downloadSessionId) return;
                                        _activeDownloadProcess = proc;
                                    }
                                    proc.Start();
                                    var tOut = new Thread(() => { try { ReadStreamCharactersWithCrLf(proc.StandardOutput, line => { if (mySessionId == _downloadSessionId) { AppendDownloadLog(line + "\r\n"); ParseDownloadProgress(line, ref downloadedName, ref downloadedSize, ref downloadedPath); } }); } catch { } }) { IsBackground = true };
                                    var tErr = new Thread(() => { try { ReadStreamCharactersWithCrLf(proc.StandardError, line => { if (mySessionId == _downloadSessionId) { AppendDownloadLog(line + "\r\n"); ParseDownloadProgress(line, ref downloadedName, ref downloadedSize, ref downloadedPath); } }); } catch { } }) { IsBackground = true };
                                    tOut.Start();
                                    tErr.Start();
                                    proc.WaitForExit();
                                    tOut.Join(1000);
                                    tErr.Join(1000);
                                    lock (_processLock) { if (_activeDownloadProcess == proc) _activeDownloadProcess = null; }
                                    if (proc.ExitCode == 0)
                                    {
                                        transferSuccess = true;
                                        if (string.IsNullOrEmpty(downloadedPath) && !string.IsNullOrEmpty(downloadedName))
                                        {
                                            string targetBase = targetDownloadDir ?? Directory.GetCurrentDirectory();
                                            downloadedPath = Path.Combine(targetBase, downloadedName);
                                        }
                                        break;
                                    }
                                }
                            }
                            catch { }
                        }
                        if (transferSuccess || _isDownloadCancelled || mySessionId != _downloadSessionId) break;
                    }

                    globalRetry++;
                    if (globalRetry < maxGlobalRetries && !_isDownloadCancelled && mySessionId == _downloadSessionId)
                    {
                        int waitSec = globalRetry <= 2 ? 1 : 2;
                        for (int countdown = waitSec; countdown >= 1; countdown--)
                        {
                            if (_isDownloadCancelled || mySessionId != _downloadSessionId) break;
                            SetDownloadStatus(string.Format("Waiting for sender to send file... ({0}s)", countdown), Color.FromRgb(250, 200, 80));
                            Thread.Sleep(1000);
                        }
                    }
                }

                long rxBytes = 0;
                try
                {
                    if (!string.IsNullOrEmpty(downloadedPath))
                    {
                        if (File.Exists(downloadedPath)) rxBytes = new FileInfo(downloadedPath).Length;
                        else if (Directory.Exists(downloadedPath)) rxBytes = SettingsService.GetFolderSize(downloadedPath);
                    }
                }
                catch { }
                trace.Finish(transferSuccess ? "success" : (_isDownloadCancelled ? "cancelled" : "failed"), rxBytes);
                trace.UploadAsync(_settingsService.Settings.auto_upload_diagnostics);

                if (mySessionId != _downloadSessionId) return;

                try
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try
                        {
                            if (mySessionId != _downloadSessionId) return;

                            _isDownloadWorking = false;
                            _downloadTransferActive = false;
                            _activeDownloadCode = null;
                            _dotTimer.Stop();

                            if (_btnStartDownload != null)
                            {
                                _btnStartDownload.Content = UIStyles.CreateDownloadIcon(Brushes.White, 14);
                                _btnStartDownload.IsEnabled = true;
                            }

                            if (_isDownloadCancelled)
                            {
                                return;
                            }

                            if (transferSuccess)
                            {
                                SetDownloadProgress(100);
                                SetDownloadStatus("Complete!", Color.FromRgb(74, 222, 128));
                                TriggerSuccessAnimation(_downloadSuccessCard, _downloadSuccessScale, "Download Complete! (" + (downloadedName ?? "File") + ")", _lblDownloadSuccessText);

                                var item = new DownloadHistoryItem
                                {
                                    queue_id = Guid.NewGuid().ToString(),
                                    filename = downloadedName ?? "Downloaded File",
                                    filesize = downloadedSize ?? "N/A",
                                    full_file_path = downloadedPath,
                                    completion_time = SettingsService.GetCurrentUnixTimestamp()
                                };
                                _settingsService.Settings.download_history.Insert(0, item);
                                _settingsService.SaveSettings();
                                LoadDownloadHistoryUI();
                            }
                            else if (_isDownloadCancelled)
                            {
                                SetDownloadStatus("Cancelled.", Color.FromRgb(250, 200, 80));
                            }
                            else
                            {
                                SetDownloadStatus("Failed after retries.", Color.FromRgb(255, 107, 107));
                            }
                        }
                        catch { }
                    }));
                }
                catch { }
            });
        }

        private void ParseDownloadProgress(string line, ref string downloadedName, ref string downloadedSize, ref string downloadedPath)
        {
            try
            {
                string cleanLine = line.Trim();
                string dName = null, dSize = null, dPath = null;

                if (cleanLine.IndexOf("looking for sender", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var tr = _activeDownloadTrace;
                    if (tr != null) tr.RecordEvent("croc_looking_sender", _activeDownloadRelay ?? "");
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { SetDownloadStatus("Looking for sender...", Color.FromRgb(0, 180, 216), "Contacting relay server...", "📡", true); } catch { }
                    }));
                    return;
                }

                if (cleanLine.IndexOf("waiting for sender", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var tr = _activeDownloadTrace;
                    if (tr != null) tr.RecordEvent("croc_waiting", _activeDownloadRelay ?? "");
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { SetDownloadStatus("Waiting for sender...", Color.FromRgb(250, 200, 80), "Pairing with sender's code...", "⏳", true); } catch { }
                    }));
                    return;
                }

                if (cleanLine.IndexOf("authenticating code", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _downloadTransferActive = true;
                    var tr = _activeDownloadTrace;
                    if (tr != null) tr.MarkPeerConnect();
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { SetDownloadStatus("Authenticating...", Color.FromRgb(156, 106, 222), "Verifying security keys...", "🔒", true); } catch { }
                    }));
                    return;
                }

                if (cleanLine.IndexOf("opening transfer channels", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _downloadTransferActive = true;
                    var tr = _activeDownloadTrace;
                    if (tr != null) { tr.MarkPeerConnect(); tr.RecordEvent("croc_channels_open", cleanLine); }
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { SetDownloadStatus("Opening channels...", Color.FromRgb(74, 222, 128), "Connecting transfer sockets...", "⚡", true); } catch { }
                    }));
                    return;
                }

                if (cleanLine.IndexOf("waiting for file list", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _downloadTransferActive = true;
                    var tr = _activeDownloadTrace;
                    if (tr != null) tr.RecordEvent("croc_file_list", "");
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { SetDownloadStatus("Preparing files...", Color.FromRgb(0, 180, 216), "Receiving file manifest...", "📥", true); } catch { }
                    }));
                    return;
                }

                if (cleanLine.IndexOf("Already up to date", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { SetDownloadStatus("Already up to date", Color.FromRgb(74, 222, 128), "File is already downloaded", "✓", false); } catch { }
                    }));
                    return;
                }

                if (cleanLine.StartsWith("Unzipping file", StringComparison.OrdinalIgnoreCase))
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { SetDownloadStatus("Unpacking files...", Color.FromRgb(74, 222, 128), "Extracting downloaded folder...", "📦", true); } catch { }
                    }));
                    return;
                }

                if (cleanLine.IndexOf("transfer interruption", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cleanLine.IndexOf("Retrying securely", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try
                        {
                            SetDownloadStatus("Interrupted. Croc reconnecting...", Color.FromRgb(250, 200, 80));
                        }
                        catch { }
                    }));
                    return;
                }

                if (cleanLine.IndexOf("authentication failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cleanLine.IndexOf("broken pipe", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try
                        {
                            SetDownloadStatus("Connection lost. Retrying...", Color.FromRgb(250, 200, 80));
                        }
                        catch { }
                    }));
                    return;
                }

                var singleM = Regex.Match(cleanLine, @"(?:Receiving|Accept)\s+'(.+)'\s+\((.+)\)");
                if (singleM.Success)
                {
                    dName = singleM.Groups[1].Value.Trim();
                    dSize = singleM.Groups[2].Value.Trim();
                }

                var summaryM = Regex.Match(cleanLine, @"(?:Receiving|Accept)\s+(\d+)\s+files(?: and (\d+) folders)?\s+\((.+)\)");
                if (summaryM.Success)
                {
                    int fc;
                    if (int.TryParse(summaryM.Groups[1].Value, out fc))
                    {
                        dName = fc == 1 ? "1 file" : fc + " files";
                    }
                    else
                    {
                        dName = summaryM.Groups[1].Value + " files";
                    }
                    dSize = summaryM.Groups[3].Value.Trim();
                }

                var fileCreated = Regex.Match(cleanLine, @"file:\s*(.+)");
                if (fileCreated.Success)
                {
                    dPath = fileCreated.Groups[1].Value.Trim();
                }

                int? foundPct = null;
                string foundSpeed = null;
                string foundETA = null;
                string fileIndexStatus = null;

                var progM = Regex.Match(cleanLine, @"(?:([^\s|]+)\s+)?(\d+)%\s*\|\s*[^|]*\s*\|\s*\(([^)]+)\)(?:\s*\[([^\]]+)\])?(?:\s*(\d+)/(\d+))?");
                if (!progM.Success)
                {
                    progM = Regex.Match(cleanLine, @"(\d+)%\s+.*?\(([^)]+)\)");
                }
                if (progM.Success)
                {
                    int p;
                    int pIdx = (progM.Groups[2].Success && int.TryParse(progM.Groups[2].Value, out p)) ? 2 : 1;
                    if (int.TryParse(progM.Groups[pIdx].Value, out p))
                    {
                        foundPct = p;
                        if (p > 0)
                        {
                            var tr = _activeDownloadTrace;
                            if (tr != null) tr.MarkFirstByte();
                        }
                    }

                    string info = progM.Groups[3].Success ? progM.Groups[3].Value.Trim() : (progM.Groups[2].Success ? progM.Groups[2].Value.Trim() : "");
                    if (info.Contains(","))
                    {
                        string[] sp = info.Split(',');
                        if (sp.Length > 1) foundSpeed = sp[1].Trim();
                    }
                    else
                    {
                        foundSpeed = info;
                    }
                    if (progM.Groups.Count > 4 && progM.Groups[4].Success)
                    {
                        foundETA = progM.Groups[4].Value.Trim();
                    }

                    string curIdx = (progM.Groups.Count > 5 && progM.Groups[5].Success) ? progM.Groups[5].Value : null;
                    string totIdx = (progM.Groups.Count > 6 && progM.Groups[6].Success) ? progM.Groups[6].Value : null;
                    if (!string.IsNullOrEmpty(curIdx) && !string.IsNullOrEmpty(totIdx))
                    {
                        if (dName == null || dName.StartsWith("Receiving"))
                        {
                            dName = totIdx + " files";
                        }
                        fileIndexStatus = string.Format("Downloading file {0}/{1}... {2}%", curIdx, totIdx, p);
                    }
                }

                if (dName != null) downloadedName = dName;
                if (dSize != null) downloadedSize = dSize;
                if (dPath != null) downloadedPath = dPath;

                string capturedName = downloadedName;
                string capturedSize = downloadedSize;
                string capturedSpeed = foundSpeed;
                string capturedETA = foundETA;
                string capturedStatus = fileIndexStatus;

                if (foundPct.HasValue && foundPct.Value < 100 && string.IsNullOrEmpty(fileIndexStatus))
                {
                    long now = AppLogger.GetMonotonicMs();
                    if (now - _lastDownloadUiTickMs < 66) return;
                    _lastDownloadUiTickMs = now;
                }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        if (foundPct.HasValue)
                        {
                            SetDownloadProgress(foundPct.Value);
                            if (!string.IsNullOrEmpty(capturedStatus))
                            {
                                SetDownloadStatus(capturedStatus, Color.FromRgb(0, 180, 216));
                            }
                            else
                            {
                                SetDownloadStatus("Downloading... " + foundPct.Value + "%", Color.FromRgb(0, 180, 216));
                            }
                        }
                        if (_lblDownloadSpeed != null && !string.IsNullOrEmpty(capturedSpeed)) _lblDownloadSpeed.Text = capturedSpeed;
                        if (_lblDownloadETA != null && !string.IsNullOrEmpty(capturedETA)) _lblDownloadETA.Text = capturedETA;
                    }
                    catch { }
                }));
            }
            catch { }
        }

        private static void ReadStreamCharactersWithCrLf(StreamReader reader, Action<string> onLineReceived)
        {
            try
            {
                var sb = new StringBuilder();
                int ch;
                while ((ch = reader.Read()) != -1)
                {
                    char c = (char)ch;
                    if (c == '\r' || c == '\n')
                    {
                        if (sb.Length > 0)
                        {
                            string line = sb.ToString();
                            sb.Length = 0;
                            onLineReceived(line);
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                if (sb.Length > 0)
                {
                    onLineReceived(sb.ToString());
                }
            }
            catch { }
        }

        private void UpdateDownloadFillWidth()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { UpdateDownloadFillWidth(); })); } catch { }
                return;
            }

            if (_pbDownloadTrack != null && _pbDownloadFill != null)
            {
                double trackW = _pbDownloadTrack.ActualWidth;
                if (trackW > 0)
                {
                    _pbDownloadFill.Width = (trackW * _downloadPercent) / 100.0;
                }
            }
        }

        private void SetDownloadProgress(int percent)
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { SetDownloadProgress(percent); })); } catch { }
                return;
            }

            _downloadPercent = Math.Max(0, Math.Min(100, percent));
            UpdateDownloadFillWidth();
        }

        private void LoadDownloadHistoryUI()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { LoadDownloadHistoryUI(); })); } catch { }
                return;
            }

            if (_spDownloadHistory == null) return;
            _spDownloadHistory.Children.Clear();

            var history = _settingsService.Settings.download_history ?? new List<DownloadHistoryItem>();
            var sorted = history.OrderByDescending(h => h.completion_time).Take(12).ToList();

            if (sorted.Count == 0)
            {
                TextBlock tbEmpty = new TextBlock
                {
                    Text = "No recent transfers",
                    Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 205)),
                    FontSize = 11,
                    FontWeight = FontWeights.Medium,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };
                _spDownloadHistory.Children.Add(tbEmpty);
                return;
            }

            string customDir = _settingsService.Settings.use_custom_download_dir && !string.IsNullOrEmpty(_settingsService.Settings.custom_download_dir)
                ? _settingsService.Settings.custom_download_dir.Trim().Trim('"') : null;
            string defaultDownloadDir = customDir ?? (!string.IsNullOrEmpty(_explicitDownloadDir) ? _explicitDownloadDir : Directory.GetCurrentDirectory());

            foreach (var item in sorted)
            {
                string displayTitle = item.filename ?? "File";
                if (displayTitle.Equals("Receiving folder...", StringComparison.OrdinalIgnoreCase) || displayTitle.Equals("Received folder", StringComparison.OrdinalIgnoreCase))
                {
                    displayTitle = "Multiple files";
                }

                bool isMulti = displayTitle.EndsWith(" files", StringComparison.OrdinalIgnoreCase) || displayTitle.EndsWith(" items", StringComparison.OrdinalIgnoreCase) || displayTitle.Equals("Multiple files", StringComparison.OrdinalIgnoreCase);
                bool isDir = !string.IsNullOrEmpty(item.full_file_path) ? Directory.Exists(item.full_file_path) : (isMulti || (displayTitle != null && !displayTitle.Contains(".")));
                bool isFile = !string.IsNullOrEmpty(item.full_file_path) && File.Exists(item.full_file_path);
                bool exists = isDir || isFile || Directory.Exists(defaultDownloadDir);

                Border card = new Border
                {
                    Height = 54,
                    MinWidth = 150,
                    MaxWidth = 220,
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Color.FromArgb(240, 13, 18, 28)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(120, 55, 75, 110)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 4, 10, 4),
                    Margin = new Thickness(0, 0, 8, 0),
                    Cursor = exists ? Cursors.Hand : Cursors.Arrow
                };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Border iconHolder = new Border
                {
                    Width = 28,
                    Height = 28,
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(Color.FromArgb(220, 20, 28, 44)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                string pathForIcon = (!string.IsNullOrEmpty(item.full_file_path) && (isFile || isDir)) ? item.full_file_path : displayTitle;
                ImageSource iconSrc = isMulti ? null : IconHelper.GetFileIcon(pathForIcon, isDir);

                if (iconSrc != null)
                {
                    Image img = new Image
                    {
                        Width = 18,
                        Height = 18,
                        Source = iconSrc,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    iconHolder.Child = img;
                }
                else
                {
                    iconHolder.Child = new TextBlock
                    {
                        Text = isMulti ? "📦" : (isDir ? "📁" : "📄"),
                        FontSize = 13,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }

                StackPanel spText = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };

                TextBlock tbName = new TextBlock
                {
                    Text = displayTitle,
                    Foreground = exists ? Brushes.White : new SolidColorBrush(Color.FromArgb(160, 165, 175, 190)),
                    FontWeight = FontWeights.Bold,
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                TextBlock tbSub = new TextBlock
                {
                    Text = !string.IsNullOrEmpty(item.filesize) ? item.filesize : "Completed",
                    Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153)),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 10
                };

                spText.Children.Add(tbName);
                spText.Children.Add(tbSub);

                g.Children.Add(iconHolder);
                Grid.SetColumn(iconHolder, 0);
                g.Children.Add(spText);
                Grid.SetColumn(spText, 1);

                card.Child = g;

                if (exists)
                {
                    card.MouseLeftButtonDown += (s, e) =>
                    {
                        if (e.ClickCount == 2)
                        {
                            try
                            {
                                if (!string.IsNullOrEmpty(item.full_file_path) && File.Exists(item.full_file_path))
                                {
                                    Process.Start("explorer.exe", "/select,\"" + item.full_file_path + "\"");
                                }
                                else if (!string.IsNullOrEmpty(item.full_file_path) && Directory.Exists(item.full_file_path))
                                {
                                    Process.Start("explorer.exe", "\"" + item.full_file_path + "\"");
                                }
                                else if (Directory.Exists(defaultDownloadDir))
                                {
                                    Process.Start("explorer.exe", "\"" + defaultDownloadDir + "\"");
                                }
                            }
                            catch { }
                        }
                    };
                }

                _spDownloadHistory.Children.Add(card);
            }
        }

        private void ClearDownloadHistory()
        {
            try
            {
                _settingsService.Settings.download_history.Clear();
                _settingsService.SaveSettings();
                LoadDownloadHistoryUI();
                AppLogger.Log("Download history cleared");
            }
            catch (Exception ex)
            {
                AppLogger.LogException("ClearDownloadHistory", ex);
            }
        }

        private void LoadFriendsUI()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { LoadFriendsUI(); })); } catch { }
                return;
            }

            UpdateOrbitLayout();
        }

        private void UpdateOrbitLayout()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { UpdateOrbitLayout(); })); } catch { }
                return;
            }

            if (_orbitCanvas == null) return;
            _orbitCanvas.Children.Clear();

            double w = _orbitCanvas.ActualWidth;
            double h = _orbitCanvas.ActualHeight;
            if (w < 40 || h < 40) return;

            var friends = _settingsService.Settings.friends ?? new List<FriendItem>();
            int totalNodes = friends.Count + 1; // friends + Add Friend node

            // Dynamic sizing based on number of added friends
            double nodeCircleSize;
            double spWidth;
            double fontSize;
            if (totalNodes <= 3)
            {
                nodeCircleSize = 64.0;
                spWidth = 84.0;
                fontSize = 12.0;
            }
            else if (totalNodes <= 5)
            {
                nodeCircleSize = 56.0;
                spWidth = 74.0;
                fontSize = 11.0;
            }
            else if (totalNodes <= 7)
            {
                nodeCircleSize = 48.0;
                spWidth = 66.0;
                fontSize = 10.5;
            }
            else
            {
                nodeCircleSize = 42.0;
                spWidth = 58.0;
                fontSize = 10.0;
            }

            double cx = w / 2.0;
            double cy = h / 2.0 - 4.0;

            // Compute ideal radius ensuring nodes are always within canvas and never overlap center pill
            double maxAllowedRadius = (Math.Min(w, h) / 2.0) - (nodeCircleSize / 2.0) - 20.0;
            double radius = Math.Max(120.0, Math.Min(165.0, maxAllowedRadius));

            // Crisp dashed orbital circle
            var orbitPath = new Ellipse
            {
                Width = radius * 2,
                Height = radius * 2,
                Stroke = new SolidColorBrush(Color.FromArgb(90, 100, 145, 200)),
                StrokeThickness = 1.2,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                IsHitTestVisible = false
            };
            Canvas.SetLeft(orbitPath, cx - radius);
            Canvas.SetTop(orbitPath, cy - radius);
            _orbitCanvas.Children.Add(orbitPath);

            double angleStep = (2.0 * Math.PI) / totalNodes;
            double startAngle = -Math.PI / 2.0;

            for (int i = 0; i < friends.Count; i++)
            {
                var friend = friends[i];
                double angle = startAngle + i * angleStep;
                double nx = cx + radius * Math.Cos(angle);
                double ny = cy + radius * Math.Sin(angle);

                Color accent = _satelliteAccentColors[i % _satelliteAccentColors.Length];
                var node = CreateFriendSatelliteNode(friend, accent, nodeCircleSize, spWidth, fontSize);

                Canvas.SetLeft(node, nx - spWidth / 2.0);
                Canvas.SetTop(node, ny - (nodeCircleSize / 2.0 + 8.0));
                _orbitCanvas.Children.Add(node);
            }

            // Add Friend Node
            double addAngle = startAngle + friends.Count * angleStep;
            double ax = cx + radius * Math.Cos(addAngle);
            double ay = cy + radius * Math.Sin(addAngle);

            var addNode = CreateAddFriendSatelliteNode(nodeCircleSize, spWidth, fontSize);
            Canvas.SetLeft(addNode, ax - spWidth / 2.0);
            Canvas.SetTop(addNode, ay - (nodeCircleSize / 2.0 + 8.0));
            _orbitCanvas.Children.Add(addNode);
        }

        private UIElement CreateFriendSatelliteNode(FriendItem friend, Color accent, double circleDiameter, double panelWidth, double labelFontSize)
        {
            StackPanel sp = new StackPanel
            {
                Width = panelWidth,
                HorizontalAlignment = HorizontalAlignment.Center,
                Cursor = Cursors.Hand,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            Panel.SetZIndex(sp, 1);

            ScaleTransform nodeScale = new ScaleTransform(1.0, 1.0);
            sp.RenderTransform = nodeScale;

            Border circleBorder = new Border
            {
                Width = circleDiameter,
                Height = circleDiameter,
                CornerRadius = new CornerRadius(circleDiameter / 2.0),
                Background = new SolidColorBrush(Color.FromArgb(245, 13, 17, 26)),
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(2.0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 18,
                    ShadowDepth = 0,
                    Opacity = 0.75,
                    Color = accent
                }
            };

            Grid innerGrid = new Grid
            {
                Width = circleDiameter - 4.0,
                Height = circleDiameter - 4.0,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            string imgPath = !string.IsNullOrEmpty(friend.image) ? Path.Combine(_settingsService.FriendIconsDirectory, friend.image) : null;
            ImageSource srcImg = IconHelper.LoadBitmapImage(imgPath);

            if (srcImg != null)
            {
                Ellipse avatarEllipse = new Ellipse
                {
                    Width = circleDiameter - 4.0,
                    Height = circleDiameter - 4.0,
                    Fill = new ImageBrush(srcImg) { Stretch = Stretch.UniformToFill },
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(avatarEllipse, BitmapScalingMode.HighQuality);
                innerGrid.Children.Add(avatarEllipse);
            }
            else
            {
                string letter = (!string.IsNullOrEmpty(friend.name) ? friend.name.Substring(0, 1) : "?").ToUpperInvariant();
                TextBlock tbInitial = new TextBlock
                {
                    Text = letter,
                    Foreground = Brushes.White,
                    FontWeight = FontWeights.Bold,
                    FontSize = Math.Max(14.0, circleDiameter * 0.36),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                innerGrid.Children.Add(tbInitial);
            }

            // Glowing status indicator dot
            double dotSize = Math.Max(7.0, circleDiameter * 0.16);
            Ellipse statusDot = new Ellipse
            {
                Width = dotSize,
                Height = dotSize,
                Fill = new SolidColorBrush(Color.FromRgb(74, 222, 128)),
                Stroke = new SolidColorBrush(Color.FromArgb(255, 7, 9, 14)),
                StrokeThickness = 1.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 2, 2)
            };
            innerGrid.Children.Add(statusDot);

            circleBorder.Child = innerGrid;

            TextBlock lblName = new TextBlock
            {
                Text = friend.name ?? "Friend",
                Foreground = Brushes.White,
                FontSize = labelFontSize,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 4, 0, 0)
            };

            sp.Children.Add(circleBorder);
            sp.Children.Add(lblName);

            // Compute a brighter / vivid version of the friend's accent color for border
            Color brightAccent = Color.FromRgb(
                (byte)Math.Min(255, (int)(accent.R * 1.25 + 30)),
                (byte)Math.Min(255, (int)(accent.G * 1.25 + 30)),
                (byte)Math.Min(255, (int)(accent.B * 1.25 + 30))
            );

            sp.MouseEnter += (s, e) =>
            {
                Panel.SetZIndex(sp, 99);
                var sAnim = new DoubleAnimation(1.12, TimeSpan.FromMilliseconds(160))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                nodeScale.BeginAnimation(ScaleTransform.ScaleXProperty, sAnim);
                nodeScale.BeginAnimation(ScaleTransform.ScaleYProperty, sAnim);

                circleBorder.BorderBrush = new SolidColorBrush(brightAccent);
                circleBorder.BorderThickness = new Thickness(2.4);
                var glowAnim = new DoubleAnimation(38, TimeSpan.FromMilliseconds(160));
                var opacAnim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160));
                var eff = circleBorder.Effect as DropShadowEffect;
                if (eff != null)
                {
                    eff.Color = accent;
                    eff.BeginAnimation(DropShadowEffect.BlurRadiusProperty, glowAnim);
                    eff.BeginAnimation(DropShadowEffect.OpacityProperty, opacAnim);
                }
                lblName.Foreground = Brushes.White;
                lblName.FontWeight = FontWeights.Bold;
            };
            sp.MouseLeave += (s, e) =>
            {
                Panel.SetZIndex(sp, 1);
                var sAnim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(200))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                nodeScale.BeginAnimation(ScaleTransform.ScaleXProperty, sAnim);
                nodeScale.BeginAnimation(ScaleTransform.ScaleYProperty, sAnim);

                circleBorder.BorderBrush = new SolidColorBrush(accent);
                circleBorder.BorderThickness = new Thickness(2.0);
                var glowAnim = new DoubleAnimation(18, TimeSpan.FromMilliseconds(200));
                var opacAnim = new DoubleAnimation(0.75, TimeSpan.FromMilliseconds(200));
                var eff = circleBorder.Effect as DropShadowEffect;
                if (eff != null)
                {
                    eff.Color = accent;
                    eff.BeginAnimation(DropShadowEffect.BlurRadiusProperty, glowAnim);
                    eff.BeginAnimation(DropShadowEffect.OpacityProperty, opacAnim);
                }
                lblName.FontWeight = FontWeights.SemiBold;
            };

            sp.MouseLeftButtonDown += (s, e) =>
            {
                if (_txtDownloadCode != null && !string.IsNullOrEmpty(friend.download_code))
                {
                    if (_downloadDebounceTimer != null) _downloadDebounceTimer.Stop();
                    _txtDownloadCode.Text = friend.download_code;
                    StartDownload();
                }
            };

            ContextMenu cm = new ContextMenu();
            MenuItem miEdit = new MenuItem { Header = "Edit " + friend.name };
            miEdit.Click += (s, ev) => OpenFriendModal(friend);
            MenuItem miDelete = new MenuItem { Header = "Delete " + friend.name };
            miDelete.Click += (s, ev) =>
            {
                _settingsService.Settings.friends.Remove(friend);
                _settingsService.SaveSettings();
                LoadFriendsUI();
            };
            cm.Items.Add(miEdit);
            cm.Items.Add(miDelete);
            sp.ContextMenu = cm;

            return sp;
        }

        private UIElement CreateAddFriendSatelliteNode(double circleDiameter, double panelWidth, double labelFontSize)
        {
            double addDiameter = Math.Max(38.0, circleDiameter - 6.0);
            StackPanel sp = new StackPanel
            {
                Width = panelWidth,
                HorizontalAlignment = HorizontalAlignment.Center,
                Cursor = Cursors.Hand,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            Panel.SetZIndex(sp, 1);

            ScaleTransform addScale = new ScaleTransform(1.0, 1.0);
            sp.RenderTransform = addScale;

            Border circleBorder = new Border
            {
                Width = addDiameter,
                Height = addDiameter,
                CornerRadius = new CornerRadius(addDiameter / 2.0),
                Background = new SolidColorBrush(Color.FromArgb(200, 13, 18, 28)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(130, 148, 163, 184)),
                BorderThickness = new Thickness(1.4),
                HorizontalAlignment = HorizontalAlignment.Center,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 14,
                    ShadowDepth = 0,
                    Opacity = 0.55,
                    Color = Color.FromRgb(0, 229, 255)
                }
            };

            TextBlock tbPlus = new TextBlock
            {
                Text = "+",
                Foreground = new SolidColorBrush(Color.FromRgb(220, 230, 245)),
                FontSize = Math.Max(16.0, addDiameter * 0.46),
                FontWeight = FontWeights.Light,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -2, 0, 0)
            };
            circleBorder.Child = tbPlus;

            TextBlock lblAdd = new TextBlock
            {
                Text = "Add Friend",
                Foreground = new SolidColorBrush(Color.FromRgb(200, 215, 235)),
                FontSize = labelFontSize,
                FontWeight = FontWeights.Medium,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 0)
            };

            sp.Children.Add(circleBorder);
            sp.Children.Add(lblAdd);

            sp.MouseEnter += (s, e) =>
            {
                Panel.SetZIndex(sp, 99);
                var sAnim = new DoubleAnimation(1.12, TimeSpan.FromMilliseconds(160))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                addScale.BeginAnimation(ScaleTransform.ScaleXProperty, sAnim);
                addScale.BeginAnimation(ScaleTransform.ScaleYProperty, sAnim);

                circleBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0, 229, 255));
                circleBorder.BorderThickness = new Thickness(2.0);
                var glowAnim = new DoubleAnimation(32, TimeSpan.FromMilliseconds(160));
                var opacAnim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160));
                var eff = circleBorder.Effect as DropShadowEffect;
                if (eff != null)
                {
                    eff.BeginAnimation(DropShadowEffect.BlurRadiusProperty, glowAnim);
                    eff.BeginAnimation(DropShadowEffect.OpacityProperty, opacAnim);
                }
                tbPlus.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255));
                lblAdd.Foreground = Brushes.White;
                lblAdd.FontWeight = FontWeights.Bold;
            };
            sp.MouseLeave += (s, e) =>
            {
                Panel.SetZIndex(sp, 1);
                var sAnim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(200))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                addScale.BeginAnimation(ScaleTransform.ScaleXProperty, sAnim);
                addScale.BeginAnimation(ScaleTransform.ScaleYProperty, sAnim);

                circleBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(130, 148, 163, 184));
                circleBorder.BorderThickness = new Thickness(1.4);
                var glowAnim = new DoubleAnimation(14, TimeSpan.FromMilliseconds(200));
                var opacAnim = new DoubleAnimation(0.55, TimeSpan.FromMilliseconds(200));
                var eff = circleBorder.Effect as DropShadowEffect;
                if (eff != null)
                {
                    eff.BeginAnimation(DropShadowEffect.BlurRadiusProperty, glowAnim);
                    eff.BeginAnimation(DropShadowEffect.OpacityProperty, opacAnim);
                }
                tbPlus.Foreground = new SolidColorBrush(Color.FromRgb(220, 230, 245));
                lblAdd.Foreground = new SolidColorBrush(Color.FromRgb(200, 215, 235));
                lblAdd.FontWeight = FontWeights.Medium;
            };

            sp.MouseLeftButtonDown += (s, e) => OpenFriendModal(null);

            return sp;
        }

        private void OpenFriendModal(FriendItem existing)
        {
            try
            {
                AppLogger.Log("Opening Friend Modal (" + (existing == null ? "Add" : "Edit: " + existing.name) + ")...");
                var modal = new FriendDialog(_settingsService.FriendIconsDirectory, existing);
                try { modal.Owner = this; } catch { }
                if (modal.ShowDialog() == true && modal.ResultFriend != null)
                {
                    if (existing == null)
                    {
                        _settingsService.Settings.friends.Add(modal.ResultFriend);
                    }
                    else
                    {
                        existing.name = modal.ResultFriend.name;
                        existing.download_code = modal.ResultFriend.download_code;
                        existing.image = modal.ResultFriend.image;
                    }
                    _settingsService.SaveSettings();
                    AppLogger.Log("Friend saved: " + modal.ResultFriend.name + " (" + modal.ResultFriend.download_code + ")");
                    LoadFriendsUI();
                }
                else
                {
                    AppLogger.Log("Friend Modal cancelled.");
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("OpenFriendModal", ex);
                CrocProcessManager.AppendDebugLog("\r\n[FRIEND MODAL ERROR]: " + ex.ToString() + "\r\n");
            }
        }

        private void ClearDownload()
        {
            try
            {
                AppLogger.Log("ClearDownload button clicked: cancelling receive and resetting UI...");
                Interlocked.Increment(ref _downloadSessionId);
                _isDownloadCancelled = true;
                _downloadTransferActive = false;
                lock (_processLock)
                {
                    if (_activeDownloadProcess != null && !_activeDownloadProcess.HasExited)
                    {
                        try { _activeDownloadProcess.Kill(); } catch { }
                        _activeDownloadProcess = null;
                    }
                }

                if (_downloadDebounceTimer != null) _downloadDebounceTimer.Stop();

                if (_txtDownloadCode != null) _txtDownloadCode.Clear();
                SetDownloadProgress(0);
                if (_lblDownloadSpeed != null) _lblDownloadSpeed.Text = "";
                if (_lblDownloadETA != null) _lblDownloadETA.Text = "";
                if (_lblDownloadPercent != null) _lblDownloadPercent.Text = "";
                _isDownloadWorking = false;
                _activeDownloadCode = null;

                if (_btnStartDownload != null)
                {
                    _btnStartDownload.Content = UIStyles.CreateDownloadIcon(Brushes.White, 14);
                    _btnStartDownload.IsEnabled = true;
                }

                SetDownloadStatus("Cleared!", Color.FromRgb(250, 200, 80), "Download reset", "✓", false);
                ScheduleStatusReset(3);
            }
            catch (Exception ex)
            {
                AppLogger.LogException("ClearDownload", ex);
            }
        }

        private void SetDownloadStatus(string text, Color color)
        {
            SetDownloadStatus(text, color, null);
        }

        private void SetDownloadStatus(string title, Color color, string subtitle, string icon = "📡", bool showDots = true)
        {
            if (title.StartsWith("Complete", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Cleared", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Cancelled", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Failed", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Please enter", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Code must be", StringComparison.OrdinalIgnoreCase))
            {
                showDots = false;
                ScheduleStatusReset(3);
            }

            _statusBaseText = title ?? "";

            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { SetDownloadStatus(title, color, subtitle, icon, showDots); })); } catch { }
                return;
            }

            if (_lblTitleStatus != null)
            {
                _lblTitleStatus.Text = _statusBaseText;
            }
            if (_statusDot != null)
            {
                _statusDot.Fill = new SolidColorBrush(color);
            }

            if (showDots)
            {
                if (!_dotTimer.IsEnabled) _dotTimer.Start();
            }
            else
            {
                _dotTimer.Stop();
                if (_lblStatusSignal != null) _lblStatusSignal.Text = "ılı";
            }
        }

        private void AppendDownloadLog(string text)
        {
            CrocProcessManager.AppendDebugLog(text);
        }
        #endregion

        #region Common Dialogs & Auto Handlers
        private void ShowFirstLaunchCodeDialog()
        {
            try
            {
                AppLogger.Log("First launch detected: Showing styled code setup dialog...");
                var dlg = new SecretCodeDialog(
                    _settingsService.Settings.code,
                    "Welcome to iMShare",
                    "Choose your secret transfer code for peer-to-peer sharing (minimum 6 characters).",
                    "Get Started"
                )
                {
                    Owner = this
                };

                if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.ResultCode))
                {
                    _settingsService.Settings.code = dlg.ResultCode;
                    _settingsService.SaveSettings();
                    AppLogger.Log("First launch code set to: " + dlg.ResultCode);
                    if (_currentMode == "upload")
                    {
                        _chatService.ConnectRoom(dlg.ResultCode, "Sender");
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("ShowFirstLaunchCodeDialog", ex);
            }
        }

        private void CleanupBeforeSelfUpdate()
        {
            try
            {
                if (_dotTimer != null) _dotTimer.Stop();
                if (_statusClearTimer != null) _statusClearTimer.Stop();
                if (_downloadDebounceTimer != null) _downloadDebounceTimer.Stop();
                if (_streamHost != null) _streamHost.Stop();
                if (_streamViewer != null) _streamViewer.Disconnect();
                if (_chatService != null) _chatService.Dispose();
                if (_uploadSignalService != null) _uploadSignalService.Dispose();
                if (_downloadSignalService != null) _downloadSignalService.Dispose();
                CrocProcessManager.KillAllCrocProcesses();
            }
            catch { }
        }

        private void OpenSettingsDialog()
        {
            try
            {
                AppLogger.Log("Opening Settings Dialog (Current mode: " + _currentMode + ")...");
                var modal = new SettingsDialog(_settingsService, _currentMode, CleanupBeforeSelfUpdate) { Owner = this };
                if (modal.ShowDialog() == true)
                {
                    AppLogger.Log("Settings Dialog saved successfully.");
                    _settingsService.SaveSettings();
                    if (_currentMode == "upload")
                    {
                        string code = _settingsService.Settings.code;
                        if (!string.IsNullOrEmpty(code)) _chatService.ConnectRoom(code, "Sender");
                    }
                }
                else
                {
                    AppLogger.Log("Settings Dialog closed without saving.");
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("OpenSettingsDialog", ex);
            }
        }

        private void DotTimer_Tick(object sender, EventArgs e)
        {
            _dotCount = (_dotCount + 1) % 4;
            if (_lblStatusSignal != null)
            {
                switch (_dotCount)
                {
                    case 0: _lblStatusSignal.Text = "ılı"; break;
                    case 1: _lblStatusSignal.Text = "ı|ı"; break;
                    case 2: _lblStatusSignal.Text = "||ı"; break;
                    case 3: _lblStatusSignal.Text = "|||"; break;
                }
            }
            if (_statusDot != null)
            {
                _statusDot.Opacity = (_dotCount % 2 == 0) ? 1.0 : 0.65;
            }
        }

        private void ScheduleStatusReset(int delaySeconds = 3)
        {
            if (_statusClearTimer != null)
            {
                _statusClearTimer.Stop();
                _statusClearTimer.Interval = TimeSpan.FromSeconds(delaySeconds);
                _statusClearTimer.Start();
            }
        }

        private void StatusClearTimer_Tick(object sender, EventArgs e)
        {
            _statusClearTimer.Stop();
            if (_currentMode == "upload" && !_isUploadWorking)
            {
                SetUploadStatus("Ready", Color.FromRgb(0, 210, 245), "Ready to transfer files", "📡", false);
            }
            else if (_currentMode == "download" && !_isDownloadWorking)
            {
                SetDownloadStatus("Ready", Color.FromRgb(0, 210, 245), "Enter code or select a friend", "📡", false);
            }
        }

        private void DownloadDebounceTimer_Tick(object sender, EventArgs e)
        {
            _downloadDebounceTimer.Stop();
            if (_isDownloadWorking) return;

            string code = _txtDownloadCode != null ? _txtDownloadCode.Text.Trim() : "";
            if (code.Length >= 6)
            {
                _chatService.ConnectRoom(code, "Receiver");
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                AppLogger.Log("MainWindow OnClosing triggered (cleaning up timers, processes, chat)...");
                if (_dotTimer != null) _dotTimer.Stop();
                if (_statusClearTimer != null) _statusClearTimer.Stop();
                if (_downloadDebounceTimer != null) _downloadDebounceTimer.Stop();

                lock (_processLock)
                {
                    if (_activeUploadProcess != null && !_activeUploadProcess.HasExited)
                    {
                        try { _activeUploadProcess.Kill(); } catch { }
                        _activeUploadProcess = null;
                    }
                    if (_activeDownloadProcess != null && !_activeDownloadProcess.HasExited)
                    {
                        try { _activeDownloadProcess.Kill(); } catch { }
                        _activeDownloadProcess = null;
                    }
                }
                CrocProcessManager.KillAllCrocProcesses();

                CrocInstallerService.CrocUpdated -= OnCrocEngineUpdated;

                if (_chatService != null)
                {
                    _chatService.Dispose();
                }
                if (_uploadSignalService != null)
                {
                    _uploadSignalService.Dispose();
                }
                if (_downloadSignalService != null)
                {
                    _downloadSignalService.Dispose();
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("MainWindow.OnClosing", ex);
            }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            try
            {
                AppLogger.Log("MainWindow OnClosed: Window closed successfully.");
            }
            catch { }
            base.OnClosed(e);
        }
        #endregion
    }
    #endregion

    #region WPF Rounded Modals
    public class SecretCodeDialog : Window
    {
        public string ResultCode { get; private set; }
        private TextBox _txtCode;
        private TextBlock _lblError;

        public SecretCodeDialog(string initialCode, string title = "Set Your Secret Code", string subtitle = "This code is used by others to receive your files.", string confirmText = "Set Code")
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = 440;
            Height = 310;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);

            Border mainBorder = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(255, 10, 13, 20)),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(220, 168, 85, 247), Color.FromArgb(190, 0, 229, 255)),
                BorderThickness = new Thickness(1.5),
                Margin = new Thickness(12),
                ClipToBounds = true,
                Effect = new DropShadowEffect { BlurRadius = 36, ShadowDepth = 6, Opacity = 0.85, Color = Colors.Black }
            };
            mainBorder.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

            Grid rootGrid = new Grid();

            // Background Wave Layer matching chat aesthetic
            Border waveLayer = new Border
            {
                Background = UIStyles.CreateWavePatternBrush(),
                IsHitTestVisible = false,
                Opacity = 0.95
            };
            rootGrid.Children.Add(waveLayer);

            // Ambient corner glow spots
            Border glowSpot1 = new Border
            {
                Width = 150,
                Height = 150,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Background = new RadialGradientBrush(Color.FromArgb(65, 168, 85, 247), Colors.Transparent),
                IsHitTestVisible = false
            };
            rootGrid.Children.Add(glowSpot1);

            Border glowSpot2 = new Border
            {
                Width = 150,
                Height = 150,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new RadialGradientBrush(Color.FromArgb(65, 0, 229, 255), Colors.Transparent),
                IsHitTestVisible = false
            };
            rootGrid.Children.Add(glowSpot2);

            StackPanel sp = new StackPanel
            {
                Margin = new Thickness(26, 22, 26, 22),
                VerticalAlignment = VerticalAlignment.Center
            };

            TextBlock lblTitle = new TextBlock
            {
                Text = title,
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 17,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            };

            TextBlock lblDesc = new TextBlock
            {
                Text = subtitle,
                Foreground = new SolidColorBrush(Color.FromRgb(195, 205, 225)),
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 16)
            };

            _txtCode = new TextBox
            {
                Text = initialCode ?? "",
                Height = 38,
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center,
                Style = UIStyles.CreateRoundedTextBoxStyle(12),
                Margin = new Thickness(0, 0, 0, 4)
            };
            _txtCode.TextChanged += (s, e) =>
            {
                if (_txtCode.Text.Contains(" "))
                {
                    _txtCode.Text = _txtCode.Text.Replace(" ", "");
                    _lblError.Text = "No spaces allowed";
                    return;
                }
                _lblError.Text = (_txtCode.Text.Length > 0 && _txtCode.Text.Length < 6) ? "6+ characters required" : "";
            };

            _lblError = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromRgb(255, 107, 107)),
                FontWeight = FontWeights.Bold,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 14)
            };

            StackPanel spBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            Button btnCancel = new Button
            {
                Content = "Cancel",
                Width = 105,
                Height = 36,
                Margin = new Thickness(0, 0, 12, 0),
                FontSize = 12,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(95, 255, 255, 255), Colors.White, 10)
            };
            btnCancel.Click += (s, e) => { DialogResult = false; Close(); };

            var saveGradient = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(168, 85, 247), 0.0),
                    new GradientStop(Color.FromRgb(0, 229, 255), 1.0)
                },
                new Point(0, 0.5), new Point(1, 0.5));

            var saveHover = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(188, 105, 255), 0.0),
                    new GradientStop(Color.FromRgb(30, 240, 255), 1.0)
                },
                new Point(0, 0.5), new Point(1, 0.5));

            var savePress = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(148, 65, 227), 0.0),
                    new GradientStop(Color.FromRgb(0, 199, 225), 1.0)
                },
                new Point(0, 0.5), new Point(1, 0.5));

            Button btnSave = new Button
            {
                Content = confirmText,
                Width = 120,
                Height = 36,
                FontSize = 12.5,
                Style = UIStyles.CreateGradientButtonStyle(saveGradient, saveHover, savePress, Colors.White, 10)
            };
            btnSave.Click += (s, e) =>
            {
                string c = _txtCode.Text.Trim();
                if (c.Length < 6)
                {
                    _lblError.Text = "Code must be at least 6 characters";
                    return;
                }
                ResultCode = c;
                DialogResult = true;
                Close();
            };
            UIStyles.AttachHoverGlow(btnSave, Color.FromRgb(0, 229, 255), 10, 22, 0.55, 0.95);

            spBtns.Children.Add(btnCancel);
            spBtns.Children.Add(btnSave);

            sp.Children.Add(lblTitle);
            sp.Children.Add(lblDesc);
            sp.Children.Add(_txtCode);
            sp.Children.Add(_lblError);
            sp.Children.Add(spBtns);

            rootGrid.Children.Add(sp);
            mainBorder.Child = rootGrid;
            Content = mainBorder;

            Loaded += (s, e) =>
            {
                _txtCode.Focus();
                _txtCode.SelectAll();
            };
        }
    }

    public class SettingsDialog : Window
    {
        private readonly SettingsService _settingsService;
        private readonly string _mode;
        private TextBox _txtSecretCode;
        private TextBlock _lblCodeError;
        private CheckBox _chkCustomDir;
        private TextBox _txtDir;
        private Button _btnBrowse;
        private TextBox _txtRelayHost;
        private TextBox _txtRelayPass;
        private TextBlock _lblCrocVersion;
        private TextBlock _lblCrocStatus;
        private Button _btnUpdateCroc;
        private readonly Action _onBeforeAppExit;
        private TextBlock _lblAppVersion;
        private TextBlock _lblAppUpdateStatus;
        private Button _btnUpdateApp;
        private CheckBox _chkAutoTelemetry;

        // Stream & Remote Control Settings Controls
        private TextBox _txtPanicShortcut;
        private ComboBox _cbStreamQuality;

        private Border _tabTransfers;
        private Border _tabStream;
        private TextBlock _lblTabTransfers;
        private TextBlock _lblTabStream;
        private StackPanel _spTransfersView;
        private StackPanel _spStreamView;

        public SettingsDialog(SettingsService settingsService, string mode = "download", Action onBeforeAppExit = null)
        {
            _settingsService = settingsService;
            _mode = (mode ?? "download").ToLowerInvariant();
            _onBeforeAppExit = onBeforeAppExit;
            bool isUpload = _mode == "upload";

            Color primaryColor = isUpload ? Color.FromRgb(168, 85, 247) : Color.FromRgb(0, 229, 255);
            Color hoverColor = isUpload ? Color.FromArgb(90, 168, 85, 247) : Color.FromArgb(90, 0, 229, 255);
            Color pressColor = isUpload ? Color.FromArgb(120, 168, 85, 247) : Color.FromArgb(120, 0, 229, 255);

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = 530;
            Height = isUpload ? 645 : 625;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);

            Border mainBorder = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Color.FromArgb(255, 10, 13, 20)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(180, primaryColor.R, primaryColor.G, primaryColor.B)),
                BorderThickness = new Thickness(1.5),
                Margin = new Thickness(12),
                Padding = new Thickness(18),
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.6, Color = Colors.Black }
            };
            mainBorder.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

            StackPanel sp = new StackPanel();

            // Window Header
            TextBlock lblTitle = new TextBlock
            {
                Text = "Preferences & Settings",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            };
            sp.Children.Add(lblTitle);

            // Tab Selector Pill
            Border tabPillBorder = new Border
            {
                Height = 36,
                Width = 320,
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(220, 18, 22, 32)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            };

            Grid gTabs = new Grid();
            gTabs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gTabs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _tabTransfers = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Color.FromArgb(180, primaryColor.R, primaryColor.G, primaryColor.B)),
                Cursor = Cursors.Hand
            };
            _lblTabTransfers = new TextBlock
            {
                Text = "⚡ Transfers & Relay",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _tabTransfers.Child = _lblTabTransfers;
            gTabs.Children.Add(_tabTransfers);
            Grid.SetColumn(_tabTransfers, 0);

            _tabStream = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            _lblTabStream = new TextBlock
            {
                Text = "📡 Stream & Remote",
                Foreground = new SolidColorBrush(Color.FromArgb(160, 180, 200, 220)),
                FontWeight = FontWeights.SemiBold,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _tabStream.Child = _lblTabStream;
            gTabs.Children.Add(_tabStream);
            Grid.SetColumn(_tabStream, 1);

            tabPillBorder.Child = gTabs;
            sp.Children.Add(tabPillBorder);

            // TAB 1: TRANSFERS & RELAY VIEW
            _spTransfersView = new StackPanel { Visibility = Visibility.Visible };

            if (isUpload)
            {
                Border codeCard = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Color.FromArgb(180, 28, 30, 38)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(50, 156, 106, 222)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                StackPanel spCode = new StackPanel();

                TextBlock lblCodeHeader = new TextBlock
                {
                    Text = "Secret Transfer Code",
                    Foreground = Brushes.White,
                    FontWeight = FontWeights.Bold,
                    FontSize = 12,
                    Margin = new Thickness(0, 0, 0, 4)
                };

                _txtSecretCode = new TextBox
                {
                    Text = _settingsService.Settings.code ?? SettingsService.GenerateDefaultCode(),
                    Height = 32,
                    FontSize = 13,
                    Style = UIStyles.CreateRoundedTextBoxStyle(8),
                    Margin = new Thickness(0, 0, 0, 4)
                };
                _txtSecretCode.TextChanged += (s, e) =>
                {
                    if (_txtSecretCode.Text.Contains(" "))
                    {
                        _txtSecretCode.Text = _txtSecretCode.Text.Replace(" ", "");
                        _lblCodeError.Text = "No spaces allowed";
                        return;
                    }
                    _lblCodeError.Text = (_txtSecretCode.Text.Length < 6) ? "Minimum 6 characters required" : "";
                };

                Grid gCodeSub = new Grid();
                gCodeSub.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                gCodeSub.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                TextBlock lblCodeDesc = new TextBlock
                {
                    Text = "Code receiver enters to download your files.",
                    Foreground = new SolidColorBrush(Color.FromArgb(180, 160, 160, 175)),
                    FontSize = 10.5
                };
                _lblCodeError = new TextBlock
                {
                    Text = "",
                    Foreground = new SolidColorBrush(Color.FromRgb(255, 107, 107)),
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Right
                };

                gCodeSub.Children.Add(lblCodeDesc);
                Grid.SetColumn(lblCodeDesc, 0);
                gCodeSub.Children.Add(_lblCodeError);
                Grid.SetColumn(_lblCodeError, 1);

                spCode.Children.Add(lblCodeHeader);
                spCode.Children.Add(_txtSecretCode);
                spCode.Children.Add(gCodeSub);
                codeCard.Child = spCode;
                _spTransfersView.Children.Add(codeCard);
            }
            else
            {
                Border dirCard = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Color.FromArgb(180, 28, 30, 38)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                StackPanel spDir = new StackPanel();
                _chkCustomDir = new CheckBox
                {
                    Content = "Custom Download Location",
                    IsChecked = _settingsService.Settings.use_custom_download_dir,
                    Foreground = Brushes.White,
                    FontWeight = FontWeights.Bold,
                    FontSize = 12,
                    Margin = new Thickness(0, 0, 0, 8)
                };

                Grid gDir = new Grid();
                gDir.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                gDir.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });

                _txtDir = new TextBox
                {
                    Text = _settingsService.Settings.custom_download_dir ?? "",
                    IsReadOnly = true,
                    Height = 30,
                    Style = UIStyles.CreateRoundedTextBoxStyle(8),
                    Margin = new Thickness(0, 0, 6, 0)
                };
                _btnBrowse = new Button
                {
                    Content = "Browse",
                    Height = 30,
                    FontSize = 11,
                    Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 0, 180, 216), Color.FromArgb(70, 0, 180, 216), Color.FromArgb(100, 0, 180, 216), Color.FromRgb(0, 180, 216), 15)
                };
                _btnBrowse.Click += (s, e) =>
                {
                    var fbd = new System.Windows.Forms.FolderBrowserDialog { Description = "Select Download Directory" };
                    if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK) _txtDir.Text = fbd.SelectedPath;
                };
                UIStyles.AttachHoverGlow(_btnBrowse, Color.FromRgb(0, 180, 216), 6, 16, 0.3, 0.85);

                gDir.Children.Add(_txtDir);
                Grid.SetColumn(_txtDir, 0);
                gDir.Children.Add(_btnBrowse);
                Grid.SetColumn(_btnBrowse, 1);

                spDir.Children.Add(_chkCustomDir);
                spDir.Children.Add(gDir);
                dirCard.Child = spDir;
                _spTransfersView.Children.Add(dirCard);
            }

            Border relayCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(180, 28, 30, 38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            StackPanel spRelay = new StackPanel();
            TextBlock lblRelay = new TextBlock { Text = "Custom Relay Server (Optional)", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };

            Grid gRelay1 = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            gRelay1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            gRelay1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock lblHost = new TextBlock { Text = "Host:Port", Foreground = new SolidColorBrush(Color.FromArgb(180, 160, 160, 175)), VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
            _txtRelayHost = new TextBox { Text = _settingsService.Settings.custom_relay_server ?? "", Height = 28, Style = UIStyles.CreateRoundedTextBoxStyle(6) };
            gRelay1.Children.Add(lblHost);
            Grid.SetColumn(lblHost, 0);
            gRelay1.Children.Add(_txtRelayHost);
            Grid.SetColumn(_txtRelayHost, 1);

            Grid gRelay2 = new Grid();
            gRelay2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            gRelay2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock lblPass = new TextBlock { Text = "Password", Foreground = new SolidColorBrush(Color.FromArgb(180, 160, 160, 175)), VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
            _txtRelayPass = new TextBox { Text = _settingsService.Settings.custom_relay_password ?? "", Height = 28, Style = UIStyles.CreateRoundedTextBoxStyle(6) };
            gRelay2.Children.Add(lblPass);
            Grid.SetColumn(lblPass, 0);
            gRelay2.Children.Add(_txtRelayPass);
            Grid.SetColumn(_txtRelayPass, 1);

            spRelay.Children.Add(lblRelay);
            spRelay.Children.Add(gRelay1);
            spRelay.Children.Add(gRelay2);
            relayCard.Child = spRelay;
            _spTransfersView.Children.Add(relayCard);

            Border crocCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(180, 28, 30, 38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid gCroc = new Grid();
            gCroc.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gCroc.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });

            StackPanel spCrocInfo = new StackPanel();
            TextBlock lblCrocTitle = new TextBlock { Text = "Core Engine", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12, Margin = new Thickness(0, 0, 0, 2) };
            _lblCrocVersion = new TextBlock { Text = "Version: " + CrocInstallerService.GetInstalledCrocVersion(), Foreground = new SolidColorBrush(Color.FromArgb(180, 160, 160, 175)), FontSize = 11, Margin = new Thickness(0, 0, 0, 2) };
            _lblCrocStatus = new TextBlock { Text = "", Foreground = new SolidColorBrush(primaryColor), FontSize = 10.5 };
            spCrocInfo.Children.Add(lblCrocTitle);
            spCrocInfo.Children.Add(_lblCrocVersion);
            spCrocInfo.Children.Add(_lblCrocStatus);

            _btnUpdateCroc = new Button
            {
                Content = "Update",
                Height = 32,
                FontSize = 11.5,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, primaryColor.R, primaryColor.G, primaryColor.B), hoverColor, pressColor, primaryColor, 16)
            };
            _btnUpdateCroc.Click += (s, e) =>
            {
                _btnUpdateCroc.IsEnabled = false;
                _lblCrocStatus.Text = "Checking latest release...";

                CrocInstallerService.EnsureCrocInstalledAsync(
                    msg => { Dispatcher.Invoke(new Action(delegate { _lblCrocStatus.Text = msg; })); },
                    ok =>
                    {
                        Dispatcher.Invoke(new Action(delegate
                        {
                            _btnUpdateCroc.IsEnabled = true;
                            _lblCrocVersion.Text = "Version: " + CrocInstallerService.GetInstalledCrocVersion();
                            _lblCrocStatus.Text = ok ? "Engine up to date (active transfers auto-sync)!" : "Update failed.";
                        }));
                    }
                );
            };
            UIStyles.AttachHoverGlow(_btnUpdateCroc, primaryColor, 6, 16, 0.3, 0.85);

            gCroc.Children.Add(spCrocInfo);
            Grid.SetColumn(spCrocInfo, 0);
            gCroc.Children.Add(_btnUpdateCroc);
            Grid.SetColumn(_btnUpdateCroc, 1);
            crocCard.Child = gCroc;
            _spTransfersView.Children.Add(crocCard);

            Border appUpdateCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(180, 28, 30, 38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(50, 74, 222, 128)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid gAppUp = new Grid();
            gAppUp.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gAppUp.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });

            StackPanel spAppInfo = new StackPanel();
            TextBlock lblAppTitle = new TextBlock { Text = "iMShare App (Beta)", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12, Margin = new Thickness(0, 0, 0, 2) };
            _lblAppVersion = new TextBlock { Text = "Build: " + AppUpdaterService.CurrentVersion, Foreground = new SolidColorBrush(Color.FromArgb(180, 160, 160, 175)), FontSize = 11, Margin = new Thickness(0, 0, 0, 2) };
            _lblAppUpdateStatus = new TextBlock { Text = "", Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128)), FontSize = 10.5 };
            spAppInfo.Children.Add(lblAppTitle);
            spAppInfo.Children.Add(_lblAppVersion);
            spAppInfo.Children.Add(_lblAppUpdateStatus);

            _btnUpdateApp = new Button
            {
                Content = "Update App",
                Height = 32,
                FontSize = 11.5,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 34, 197, 94), Color.FromArgb(75, 34, 197, 94), Color.FromArgb(115, 34, 197, 94), Color.FromRgb(74, 222, 128), 16)
            };
            _btnUpdateApp.Click += (s, e) =>
            {
                _btnUpdateApp.IsEnabled = false;
                _lblAppUpdateStatus.Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                _lblAppUpdateStatus.Text = "Checking iMShare-Beta releases...";

                AppUpdaterService.CheckForUpdateAsync(info =>
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (info == null || !string.IsNullOrEmpty(info.ErrorMessage))
                        {
                            _btnUpdateApp.IsEnabled = true;
                            _lblAppUpdateStatus.Foreground = new SolidColorBrush(Color.FromRgb(255, 107, 107));
                            _lblAppUpdateStatus.Text = info != null ? info.ErrorMessage : "Check failed.";
                            return;
                        }

                        if (!info.IsUpdateAvailable)
                        {
                            _btnUpdateApp.IsEnabled = true;
                            _lblAppUpdateStatus.Text = "Up to date (" + info.Tag + ")";
                            return;
                        }

                        _lblAppUpdateStatus.Text = "Downloading " + info.Tag + "...";
                        AppUpdaterService.DownloadAndApplyUpdateAsync(
                            info,
                            msg => { Dispatcher.BeginInvoke(new Action(delegate { _lblAppUpdateStatus.Text = msg; })); },
                            pct => { Dispatcher.BeginInvoke(new Action(delegate { _lblAppUpdateStatus.Text = string.Format("Downloading {0} ({1}%)...", info.Tag, pct); })); },
                            _onBeforeAppExit,
                            err =>
                            {
                                Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    _btnUpdateApp.IsEnabled = true;
                                    _lblAppUpdateStatus.Foreground = new SolidColorBrush(Color.FromRgb(255, 107, 107));
                                    _lblAppUpdateStatus.Text = "Failed: " + err;
                                }));
                            }
                        );
                    }));
                });
            };
            UIStyles.AttachHoverGlow(_btnUpdateApp, Color.FromRgb(74, 222, 128), 6, 16, 0.3, 0.85);

            gAppUp.Children.Add(spAppInfo);
            Grid.SetColumn(spAppInfo, 0);
            gAppUp.Children.Add(_btnUpdateApp);
            Grid.SetColumn(_btnUpdateApp, 1);
            appUpdateCard.Child = gAppUp;
            _spTransfersView.Children.Add(appUpdateCard);

            Border debugCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(180, 28, 30, 38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid gDebug = new Grid();
            gDebug.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gDebug.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });

            StackPanel spDebugInfo = new StackPanel();
            TextBlock lblDebugTitle = new TextBlock { Text = "Diagnostics & Logs", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12, Margin = new Thickness(0, 0, 0, 2) };
            TextBlock lblDebugDesc = new TextBlock { Text = "Inspect real-time transfer output & errors", Foreground = new SolidColorBrush(Color.FromArgb(180, 160, 160, 175)), FontSize = 11 };
            _chkAutoTelemetry = new CheckBox
            {
                Content = "Auto-upload session diagnostics (Beta)",
                IsChecked = _settingsService.Settings.auto_upload_diagnostics,
                Foreground = new SolidColorBrush(Color.FromRgb(200, 215, 235)),
                FontSize = 10.5,
                Margin = new Thickness(0, 6, 0, 0)
            };
            spDebugInfo.Children.Add(lblDebugTitle);
            spDebugInfo.Children.Add(lblDebugDesc);
            spDebugInfo.Children.Add(_chkAutoTelemetry);

            Button btnOpenLogs = new Button
            {
                Content = "View Logs",
                Height = 32,
                FontSize = 11.5,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(100, 255, 255, 255), Colors.White, 16)
            };
            btnOpenLogs.Click += (s, e) =>
            {
                var dlg = new DebugLogDialog { Owner = this };
                dlg.ShowDialog();
            };
            UIStyles.AttachHoverGlow(btnOpenLogs, Color.FromArgb(140, 255, 255, 255), 6, 16, 0.3, 0.85);

            gDebug.Children.Add(spDebugInfo);
            Grid.SetColumn(spDebugInfo, 0);
            gDebug.Children.Add(btnOpenLogs);
            Grid.SetColumn(btnOpenLogs, 1);
            debugCard.Child = gDebug;
            _spTransfersView.Children.Add(debugCard);

            sp.Children.Add(_spTransfersView);

            // TAB 2: STREAM & REMOTE CONTROL VIEW
            _spStreamView = new StackPanel { Visibility = Visibility.Collapsed };

            // Card 1: Viewer Consent & Access Permissions
            // Card 1: Remote Control Security Policy
            Border permCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(180, 28, 30, 38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 0, 229, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 8)
            };
            StackPanel spPerm = new StackPanel();

            TextBlock lblPermTitle = new TextBlock
            {
                Text = "🔒 Remote Control Access Policy",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 6)
            };

            TextBlock lblPermDesc = new TextBlock
            {
                Text = "For your security, remote control (Mouse, Keyboard, Controller) is disabled by default for all sessions. When a viewer requests access, you can grant or toggle individual access buttons directly below the stream stage.",
                Foreground = new SolidColorBrush(Color.FromArgb(200, 200, 215, 230)),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 16
            };

            spPerm.Children.Add(lblPermTitle);
            spPerm.Children.Add(lblPermDesc);
            permCard.Child = spPerm;
            _spStreamView.Children.Add(permCard);

            // Card 2: Safe-Guard Emergency Panic Shortcut
            Border panicCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(180, 28, 30, 38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 239, 68, 68)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 8)
            };
            StackPanel spPanic = new StackPanel();

            TextBlock lblPanicTitle = new TextBlock
            {
                Text = "Safe-Guard Emergency Panic Shortcut",
                Foreground = new SolidColorBrush(Color.FromRgb(252, 165, 165)),
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 2)
            };

            TextBlock lblPanicDesc = new TextBlock
            {
                Text = "Instantly terminates all remote control and restricts stream to view-only mode.",
                Foreground = new SolidColorBrush(Color.FromArgb(180, 160, 160, 175)),
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 0, 8)
            };

            _txtPanicShortcut = new TextBox
            {
                Text = _settingsService.Settings.stream_panic_shortcut ?? "Ctrl+Shift+S",
                Height = 30,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Style = UIStyles.CreateRoundedTextBoxStyle(8)
            };

            spPanic.Children.Add(lblPanicTitle);
            spPanic.Children.Add(lblPanicDesc);
            spPanic.Children.Add(_txtPanicShortcut);
            panicCard.Child = spPanic;
            _spStreamView.Children.Add(panicCard);

            // Card 3: Default Stream Broadcast Quality
            Border qualityCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(180, 28, 30, 38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 12)
            };
            StackPanel spQuality = new StackPanel();

            TextBlock lblQualTitle = new TextBlock
            {
                Text = "Default Broadcast Stream Quality",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 6)
            };

            _cbStreamQuality = new ComboBox
            {
                Height = 32,
                Style = UIStyles.CreatePillComboBoxStyle(12)
            };
            _cbStreamQuality.Items.Add(new ComboBoxItem { Content = "720p @ 30 FPS (Standard Low-Latency)" });
            _cbStreamQuality.Items.Add(new ComboBoxItem { Content = "1080p @ 30 FPS (Crisp HD Default)" });
            _cbStreamQuality.Items.Add(new ComboBoxItem { Content = "1080p @ 60 FPS (Ultra Smooth 60 FPS)" });

            string curQual = (_settingsService.Settings.stream_default_quality == 0) ? "720p30" : ((_settingsService.Settings.stream_default_quality == 2) ? "1080p60" : "1080p30");
            if (curQual == "720p30") _cbStreamQuality.SelectedIndex = 0;
            else if (curQual == "1080p60") _cbStreamQuality.SelectedIndex = 2;
            else _cbStreamQuality.SelectedIndex = 1;

            spQuality.Children.Add(lblQualTitle);
            spQuality.Children.Add(_cbStreamQuality);
            qualityCard.Child = spQuality;
            _spStreamView.Children.Add(qualityCard);

            sp.Children.Add(_spStreamView);

            // Tab Switching Click Listeners
            _tabTransfers.MouseLeftButtonDown += (s, e) =>
            {
                _spTransfersView.Visibility = Visibility.Visible;
                _spStreamView.Visibility = Visibility.Collapsed;
                _tabTransfers.Background = new SolidColorBrush(Color.FromArgb(180, primaryColor.R, primaryColor.G, primaryColor.B));
                _lblTabTransfers.Foreground = Brushes.White;
                _tabStream.Background = Brushes.Transparent;
                _lblTabStream.Foreground = new SolidColorBrush(Color.FromArgb(160, 180, 200, 220));
            };

            _tabStream.MouseLeftButtonDown += (s, e) =>
            {
                _spTransfersView.Visibility = Visibility.Collapsed;
                _spStreamView.Visibility = Visibility.Visible;
                _tabStream.Background = new SolidColorBrush(Color.FromArgb(180, 168, 85, 247));
                _lblTabStream.Foreground = Brushes.White;
                _tabTransfers.Background = Brushes.Transparent;
                _lblTabTransfers.Foreground = new SolidColorBrush(Color.FromArgb(160, 180, 200, 220));
            };

            // Bottom Buttons
            StackPanel spBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            Button btnCancel = new Button
            {
                Content = "Cancel",
                Width = 100,
                Height = 34,
                Margin = new Thickness(0, 0, 12, 0),
                FontSize = 12,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(50, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Colors.White, 17)
            };
            btnCancel.Click += (s, e) => { DialogResult = false; Close(); };
            UIStyles.AttachHoverGlow(btnCancel, Color.FromArgb(120, 255, 255, 255), 6, 16, 0.3, 0.85);

            Button btnSave = new Button
            {
                Content = "Save",
                Width = 110,
                Height = 34,
                FontSize = 12,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(50, primaryColor.R, primaryColor.G, primaryColor.B), hoverColor, pressColor, primaryColor, 17)
            };
            btnSave.Click += (s, e) =>
            {
                if (isUpload && _txtSecretCode != null)
                {
                    string codeVal = _txtSecretCode.Text.Trim();
                    if (codeVal.Length < 6)
                    {
                        _lblCodeError.Text = "Minimum 6 characters required";
                        return;
                    }
                    _settingsService.Settings.code = codeVal;
                }

                if (!isUpload && _chkCustomDir != null)
                {
                    _settingsService.Settings.use_custom_download_dir = _chkCustomDir.IsChecked == true;
                    _settingsService.Settings.custom_download_dir = string.IsNullOrEmpty(_txtDir.Text.Trim()) ? null : _txtDir.Text.Trim();
                }

                _settingsService.Settings.custom_relay_server = string.IsNullOrEmpty(_txtRelayHost.Text.Trim()) ? null : _txtRelayHost.Text.Trim();
                _settingsService.Settings.custom_relay_password = string.IsNullOrEmpty(_txtRelayPass.Text.Trim()) ? null : _txtRelayPass.Text.Trim();

                if (_txtPanicShortcut != null && !string.IsNullOrEmpty(_txtPanicShortcut.Text.Trim()))
                {
                    _settingsService.Settings.stream_panic_shortcut = _txtPanicShortcut.Text.Trim();
                }
                if (_cbStreamQuality != null)
                {
                    _settingsService.Settings.stream_default_quality = _cbStreamQuality.SelectedIndex;
                }
                if (_chkAutoTelemetry != null)
                {
                    _settingsService.Settings.auto_upload_diagnostics = _chkAutoTelemetry.IsChecked == true;
                }

                AppLogger.Log("SettingsDialog: Saved settings (UploadCode: " + _settingsService.Settings.code + ", CustomDir: " + _settingsService.Settings.custom_download_dir + ", Relay: " + _settingsService.Settings.custom_relay_server + ", StreamConsent: " + _settingsService.Settings.stream_require_consent + ")");
                DialogResult = true;
                Close();
            };
            UIStyles.AttachHoverGlow(btnSave, primaryColor, 8, 20, 0.4, 0.9);

            spBtns.Children.Add(btnCancel);
            spBtns.Children.Add(btnSave);
            sp.Children.Add(spBtns);

            mainBorder.Child = sp;
            Content = mainBorder;
        }
    }

    public class DebugLogDialog : Window
    {
        private TextBox _txtLogs;

        public DebugLogDialog()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = 620;
            Height = 440;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);

            Border border = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromArgb(255, 10, 13, 20)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(180, 0, 229, 255)),
                BorderThickness = new Thickness(1.5),
                Margin = new Thickness(12),
                Padding = new Thickness(16),
                Effect = new DropShadowEffect { BlurRadius = 32, ShadowDepth = 4, Opacity = 0.8, Color = Colors.Black }
            };
            border.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

            Grid mainGrid = new Grid();
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock lblTitle = new TextBlock
            {
                Text = "Croc Debug & Live Process Logs",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 10)
            };
            mainGrid.Children.Add(lblTitle);
            Grid.SetRow(lblTitle, 0);

            _txtLogs = new TextBox
            {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = new SolidColorBrush(Color.FromArgb(240, 7, 9, 14)),
                Foreground = new SolidColorBrush(Color.FromRgb(225, 235, 250)),
                FontFamily = new FontFamily("Consolas, Courier New"),
                FontSize = 11,
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 55, 75, 110)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8),
                Text = CrocProcessManager.GetDebugLogs()
            };
            mainGrid.Children.Add(_txtLogs);
            Grid.SetRow(_txtLogs, 1);

            StackPanel spBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 12, 0, 0)
            };

            Button btnCopy = new Button
            {
                Content = "Copy Logs",
                Height = 30,
                Width = 100,
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 8, 0),
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(50, 0, 180, 216), Color.FromArgb(90, 0, 180, 216), Color.FromArgb(120, 0, 180, 216), Color.FromRgb(0, 229, 255), 15)
            };
            btnCopy.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(_txtLogs.Text);
                    AppLogger.Log("DebugLogDialog: Logs copied to clipboard");
                }
                catch (Exception ex)
                {
                    AppLogger.LogException("DebugLogDialog.Copy", ex);
                }
            };
            UIStyles.AttachHoverGlow(btnCopy, Color.FromRgb(0, 229, 255), 6, 16, 0.35, 0.9);

            Button btnClear = new Button
            {
                Content = "Clear",
                Height = 30,
                Width = 80,
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 8, 0),
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(50, 230, 70, 70), Color.FromArgb(150, 230, 70, 70), Color.FromArgb(190, 230, 70, 70), Colors.White, 15)
            };
            btnClear.Click += (s, e) =>
            {
                try
                {
                    CrocProcessManager.ClearDebugLogs();
                    _txtLogs.Clear();
                    AppLogger.Log("DebugLogDialog: Debug logs cleared from UI");
                }
                catch (Exception ex)
                {
                    AppLogger.LogException("DebugLogDialog.Clear", ex);
                }
            };
            UIStyles.AttachHoverGlow(btnClear, Color.FromRgb(230, 70, 70), 6, 16, 0.35, 0.9);

            Button btnDone = new Button
            {
                Content = "Close",
                Height = 30,
                Width = 80,
                FontSize = 11.5,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(95, 255, 255, 255), Colors.White, 15)
            };
            btnDone.Click += (s, e) => Close();
            UIStyles.AttachHoverGlow(btnDone, Color.FromArgb(180, 255, 255, 255), 6, 16, 0.35, 0.9);

            spBtns.Children.Add(btnCopy);
            spBtns.Children.Add(btnClear);
            spBtns.Children.Add(btnDone);

            mainGrid.Children.Add(spBtns);
            Grid.SetRow(spBtns, 2);

            border.Child = mainGrid;
            Content = border;

            CrocProcessManager.DebugLogAppended += OnLogAppended;
            Closed += (s, e) => CrocProcessManager.DebugLogAppended -= OnLogAppended;
        }

        private void OnLogAppended(string text)
        {
            Dispatcher.Invoke(new Action(delegate
            {
                _txtLogs.AppendText(text);
                _txtLogs.ScrollToEnd();
            }));
        }
    }

    public class FriendDialog : Window
    {
        private readonly string _iconsDir;
        private string _selectedImagePath;
        private string _existingImage;

        public FriendItem ResultFriend { get; private set; }

        private Border _avatarBorder;
        private Image _imgAvatar;
        private TextBox _txtName;
        private TextBox _txtCode;
        private TextBlock _lblError;

        public FriendDialog(string iconsDir, FriendItem existing)
        {
            _iconsDir = iconsDir;
            _existingImage = existing != null ? existing.image : null;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = 410;
            Height = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);

            Border mainBorder = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(255, 10, 13, 20)),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(220, 168, 85, 247), Color.FromArgb(190, 0, 229, 255)),
                BorderThickness = new Thickness(1.5),
                Margin = new Thickness(12),
                ClipToBounds = true,
                Effect = new DropShadowEffect { BlurRadius = 36, ShadowDepth = 6, Opacity = 0.85, Color = Colors.Black }
            };
            mainBorder.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

            Grid rootGrid = new Grid();

            // Background wave pattern
            Border waveLayer = new Border
            {
                Background = UIStyles.CreateWavePatternBrush(),
                IsHitTestVisible = false,
                Opacity = 0.95
            };
            rootGrid.Children.Add(waveLayer);

            // Ambient corner glow spots
            Border glowSpot1 = new Border
            {
                Width = 150,
                Height = 150,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Background = new RadialGradientBrush(Color.FromArgb(65, 168, 85, 247), Colors.Transparent),
                IsHitTestVisible = false
            };
            rootGrid.Children.Add(glowSpot1);

            Border glowSpot2 = new Border
            {
                Width = 150,
                Height = 150,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new RadialGradientBrush(Color.FromArgb(65, 0, 229, 255), Colors.Transparent),
                IsHitTestVisible = false
            };
            rootGrid.Children.Add(glowSpot2);

            StackPanel sp = new StackPanel
            {
                Margin = new Thickness(24, 20, 24, 20),
                VerticalAlignment = VerticalAlignment.Center
            };

            TextBlock lblTitle = new TextBlock
            {
                Text = existing == null ? "Add Friend" : "Edit Friend",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            };

            string imgPath = !string.IsNullOrEmpty(_existingImage) ? Path.Combine(_iconsDir, _existingImage) : null;
            ImageSource srcImg = IconHelper.LoadBitmapImage(imgPath);

            _avatarBorder = new Border
            {
                Width = 64,
                Height = 64,
                CornerRadius = new CornerRadius(32),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(200, 156, 106, 222), Color.FromArgb(200, 0, 180, 216)),
                BorderThickness = new Thickness(2),
                ClipToBounds = true,
                Background = new SolidColorBrush(Color.FromArgb(200, 24, 26, 36)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 0, 10),
                Effect = new DropShadowEffect { BlurRadius = 14, Color = Color.FromRgb(0, 210, 245), Opacity = 0.5, ShadowDepth = 0 }
            };

            _imgAvatar = new Image
            {
                Stretch = Stretch.UniformToFill,
                Source = srcImg,
                Clip = new EllipseGeometry(new Point(30, 30), 30, 30)
            };
            _avatarBorder.Child = _imgAvatar;
            _avatarBorder.MouseLeftButtonDown += (s, e) =>
            {
                var ofd = new System.Windows.Forms.OpenFileDialog { Title = "Select Avatar Image", Filter = "Image Files|*.png;*.jpg;*.jpeg;*.bmp" };
                if (ofd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _selectedImagePath = ofd.FileName;
                    _imgAvatar.Source = IconHelper.LoadBitmapImage(_selectedImagePath);
                }
            };

            TextBlock lblName = new TextBlock { Text = "Friend Name", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) };
            _txtName = new TextBox { Text = existing != null ? existing.name : "", Height = 32, FontSize = 12.5, Style = UIStyles.CreateRoundedTextBoxStyle(10), Margin = new Thickness(0, 0, 0, 8) };

            TextBlock lblCode = new TextBlock { Text = "Download Code", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) };
            _txtCode = new TextBox { Text = existing != null ? existing.download_code : "", Height = 32, FontSize = 12.5, Style = UIStyles.CreateRoundedTextBoxStyle(10), Margin = new Thickness(0, 0, 0, 4) };

            _lblError = new TextBlock { Text = "", Foreground = new SolidColorBrush(Color.FromRgb(255, 107, 107)), FontWeight = FontWeights.Bold, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };

            StackPanel spBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            Button btnCancel = new Button
            {
                Content = "Cancel",
                Width = 105,
                Height = 36,
                Margin = new Thickness(0, 0, 12, 0),
                FontSize = 12,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(55, 255, 255, 255), Color.FromArgb(80, 255, 255, 255), Colors.White, 18)
            };
            btnCancel.Click += (s, e) => { DialogResult = false; Close(); };
            UIStyles.AttachHoverGlow(btnCancel, Color.FromArgb(120, 255, 255, 255), 6, 16, 0.3, 0.85);

            var saveGradient = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(156, 106, 222), 0.0),
                    new GradientStop(Color.FromRgb(0, 180, 216), 1.0)
                },
                new Point(0, 0.5), new Point(1, 0.5));

            var saveHover = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(176, 126, 242), 0.0),
                    new GradientStop(Color.FromRgb(0, 205, 240), 1.0)
                },
                new Point(0, 0.5), new Point(1, 0.5));

            var savePress = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(136, 86, 202), 0.0),
                    new GradientStop(Color.FromRgb(0, 160, 195), 1.0)
                },
                new Point(0, 0.5), new Point(1, 0.5));

            Button btnSave = new Button
            {
                Content = existing == null ? "Add Friend" : "Save Changes",
                Width = 120,
                Height = 36,
                FontSize = 12,
                Style = UIStyles.CreateGradientButtonStyle(saveGradient, saveHover, savePress, Colors.White, 18)
            };
            btnSave.Click += (s, e) =>
            {
                string name = _txtName.Text.Trim();
                string code = _txtCode.Text.Trim();
                if (string.IsNullOrEmpty(code))
                {
                    _lblError.Text = "Code is required";
                    return;
                }

                string imgFileName = _existingImage;
                if (!string.IsNullOrEmpty(_selectedImagePath) && File.Exists(_selectedImagePath))
                {
                    try
                    {
                        if (!Directory.Exists(_iconsDir)) Directory.CreateDirectory(_iconsDir);
                        imgFileName = Guid.NewGuid().ToString("N") + Path.GetExtension(_selectedImagePath);
                        File.Copy(_selectedImagePath, Path.Combine(_iconsDir, imgFileName), true);
                    }
                    catch { }
                }

                ResultFriend = new FriendItem
                {
                    name = string.IsNullOrEmpty(name) ? "Friend" : name,
                    download_code = code,
                    image = imgFileName
                };

                AppLogger.Log("FriendDialog: saved friend " + ResultFriend.name + " (" + ResultFriend.download_code + ")");
                DialogResult = true;
                Close();
            };
            UIStyles.AttachHoverGlow(btnSave, Color.FromRgb(0, 210, 245), 10, 24, 0.5, 0.95);

            spBtns.Children.Add(btnCancel);
            spBtns.Children.Add(btnSave);

            sp.Children.Add(lblTitle);
            sp.Children.Add(_avatarBorder);
            sp.Children.Add(lblName);
            sp.Children.Add(_txtName);
            sp.Children.Add(lblCode);
            sp.Children.Add(_txtCode);
            sp.Children.Add(_lblError);
            sp.Children.Add(spBtns);

            rootGrid.Children.Add(sp);
            mainBorder.Child = rootGrid;
            Content = mainBorder;
        }
    }

    public class StreamFullscreenWindow : Window
    {
        private readonly StreamViewer _viewer;
        private readonly Action _onExit;
        private Image _imgPlayer;
        private Border _topBar;
        private DispatcherTimer _autoHideTimer;
        private TextBlock _lblMetrics;
        private TextBlock _lblTitle;

        public StreamFullscreenWindow(Window owner, StreamViewer viewer, ImageSource initialFrame, string titleText, Action onExit)
        {
            _viewer = viewer;
            _onExit = onExit;

            if (owner != null)
            {
                try { Owner = owner; } catch { }
            }

            IntPtr targetHwnd = IntPtr.Zero;
            if (owner != null)
            {
                try { targetHwnd = new WindowInteropHelper(owner).Handle; } catch { }
            }
            if (targetHwnd == IntPtr.Zero)
            {
                targetHwnd = NativeMethods.GetForegroundWindow();
            }

            int monLeft = 0;
            int monTop = 0;
            int monWidth = (int)SystemParameters.PrimaryScreenWidth;
            int monHeight = (int)SystemParameters.PrimaryScreenHeight;

            IntPtr monitor = NativeMethods.MonitorFromWindow(targetHwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                var monitorInfo = new NativeMethods.MONITORINFO();
                monitorInfo.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
                if (NativeMethods.GetMonitorInfo(monitor, ref monitorInfo))
                {
                    monLeft = monitorInfo.rcMonitor.Left;
                    monTop = monitorInfo.rcMonitor.Top;
                    monWidth = monitorInfo.rcMonitor.Right - monitorInfo.rcMonitor.Left;
                    monHeight = monitorInfo.rcMonitor.Bottom - monitorInfo.rcMonitor.Top;
                }
            }

            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Left = monLeft;
            Top = monTop;
            Width = monWidth;
            Height = monHeight;
            WindowState = WindowState.Normal;
            Background = Brushes.Black;
            Topmost = true;

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.LowQuality);

            var rootGrid = new Grid { Background = Brushes.Black };

            _imgPlayer = new Image
            {
                Source = initialFrame,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Focusable = true
            };
            rootGrid.Children.Add(_imgPlayer);

            // Floating auto-hiding Discord-style top bar
            _topBar = new Border
            {
                Height = 44,
                CornerRadius = new CornerRadius(22),
                Background = new SolidColorBrush(Color.FromArgb(235, 12, 16, 26)),
                BorderBrush = UIStyles.CreateBorderGradient(Color.FromArgb(180, 168, 85, 247), Color.FromArgb(180, 0, 229, 255)),
                BorderThickness = new Thickness(1.4),
                Padding = new Thickness(16, 0, 12, 0),
                Margin = new Thickness(0, 18, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 3, Opacity = 0.85, Color = Colors.Black },
                Opacity = 1.0
            };

            var gTop = new Grid();
            gTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            gTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            gTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: LIVE badge & title
            var spLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var liveBadge = new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromRgb(239, 68, 68)),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            liveBadge.Child = new TextBlock { Text = "LIVE", Foreground = Brushes.White, FontSize = 9.5, FontWeight = FontWeights.Bold };
            spLeft.Children.Add(liveBadge);

            _lblTitle = new TextBlock { Text = titleText ?? "Live Stream", Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            spLeft.Children.Add(_lblTitle);
            gTop.Children.Add(spLeft);
            Grid.SetColumn(spLeft, 0);

            // Center: Metrics
            _lblMetrics = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255)),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            gTop.Children.Add(_lblMetrics);
            Grid.SetColumn(_lblMetrics, 2);

            // Right: Exit Fullscreen button
            var btnExit = new Button
            {
                Content = "✕  Exit Fullscreen (Esc)",
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(50, 255, 255, 255), Color.FromArgb(90, 239, 68, 68), Color.FromArgb(180, 239, 68, 68), Colors.White, 14)
            };
            btnExit.Click += (s, e) => CloseFullscreen();
            UIStyles.AttachHoverGlow(btnExit, Color.FromRgb(239, 68, 68), 4, 14, 0.4, 0.9);
            gTop.Children.Add(btnExit);
            Grid.SetColumn(btnExit, 4);

            _topBar.Child = gTop;
            rootGrid.Children.Add(_topBar);

            // Auto-hide timer for top bar
            _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _autoHideTimer.Tick += (s, e) =>
            {
                _autoHideTimer.Stop();
                var fadeOut = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(300));
                _topBar.BeginAnimation(UIElement.OpacityProperty, fadeOut);
            };
            _autoHideTimer.Start();

            rootGrid.MouseMove += (s, e) =>
            {
                if (_topBar.Opacity < 0.95)
                {
                    var fadeIn = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150));
                    _topBar.BeginAnimation(UIElement.OpacityProperty, fadeIn);
                }
                _autoHideTimer.Stop();
                _autoHideTimer.Start();

                if (_viewer != null && _viewer.IsConnected && _viewer.CanSendMouse && _imgPlayer.Source != null)
                {
                    var pos = e.GetPosition(_imgPlayer);
                    double nx, ny;
                    if (CalculateNormCoords(pos, _imgPlayer, out nx, out ny))
                    {
                        _viewer.SendMouseMove(nx, ny);
                    }
                }
            };

            rootGrid.MouseDown += (s, e) =>
            {
                if (_viewer != null && _viewer.IsConnected && _viewer.CanSendMouse && _imgPlayer.Source != null)
                {
                    var pos = e.GetPosition(_imgPlayer);
                    double nx, ny;
                    if (CalculateNormCoords(pos, _imgPlayer, out nx, out ny))
                    {
                        byte btn = 1;
                        if (e.ChangedButton == MouseButton.Right) btn = 2;
                        else if (e.ChangedButton == MouseButton.Middle) btn = 3;
                        _viewer.SendMouseDown(btn, nx, ny);
                    }
                }
            };

            rootGrid.MouseUp += (s, e) =>
            {
                if (_viewer != null && _viewer.IsConnected && _viewer.CanSendMouse && _imgPlayer.Source != null)
                {
                    var pos = e.GetPosition(_imgPlayer);
                    double nx, ny;
                    if (CalculateNormCoords(pos, _imgPlayer, out nx, out ny))
                    {
                        byte btn = 1;
                        if (e.ChangedButton == MouseButton.Right) btn = 2;
                        else if (e.ChangedButton == MouseButton.Middle) btn = 3;
                        _viewer.SendMouseUp(btn, nx, ny);
                    }
                }
            };

            rootGrid.MouseWheel += (s, e) =>
            {
                if (_viewer != null && _viewer.IsConnected && _viewer.CanSendMouse && _imgPlayer.Source != null)
                {
                    var pos = e.GetPosition(_imgPlayer);
                    double nx, ny;
                    if (CalculateNormCoords(pos, _imgPlayer, out nx, out ny))
                    {
                        _viewer.SendMouseWheel((short)e.Delta, nx, ny);
                    }
                }
            };

            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape || e.Key == Key.F11)
                {
                    CloseFullscreen();
                    e.Handled = true;
                    return;
                }

                if (_viewer != null && _viewer.IsConnected && _viewer.CanSendKeyboard)
                {
                    Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                    if (key == Key.LWin || key == Key.RWin) return;
                    int vk = KeyInterop.VirtualKeyFromKey(key);
                    if (vk > 0 && vk != 0x5B && vk != 0x5C)
                    {
                        _viewer.SendKeyDown((ushort)vk, 0);
                        e.Handled = true;
                    }
                }
            };

            KeyUp += (s, e) =>
            {
                if (_viewer != null && _viewer.IsConnected && _viewer.CanSendKeyboard)
                {
                    Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                    if (key == Key.LWin || key == Key.RWin) return;
                    int vk = KeyInterop.VirtualKeyFromKey(key);
                    if (vk > 0 && vk != 0x5B && vk != 0x5C)
                    {
                        _viewer.SendKeyUp((ushort)vk, 0);
                        e.Handled = true;
                    }
                }
            };

            Content = rootGrid;
        }

        public void UpdateFrame(ImageSource src, int width, int height, double fps, double bitrateKbps)
        {
            if (_imgPlayer != null) _imgPlayer.Source = src;
            if (_lblMetrics != null)
            {
                _lblMetrics.Text = string.Format("{0}x{1} • {2:0} FPS • {3:0.0} Mb/s", width, height, fps, bitrateKbps / 1024.0);
            }
        }

        private void CloseFullscreen()
        {
            if (_autoHideTimer != null) _autoHideTimer.Stop();
            Close();
            if (_onExit != null) _onExit();
        }

        private bool CalculateNormCoords(Point pos, Image img, out double normX, out double normY)
        {
            normX = 0; normY = 0;
            if (img.Source == null || img.ActualWidth <= 0 || img.ActualHeight <= 0) return false;
            double srcW = img.Source.Width; double srcH = img.Source.Height;
            if (srcW <= 0 || srcH <= 0) return false;
            double scale = Math.Min(img.ActualWidth / srcW, img.ActualHeight / srcH);
            double renderW = srcW * scale; double renderH = srcH * scale;
            double offsetX = (img.ActualWidth - renderW) / 2.0;
            double offsetY = (img.ActualHeight - renderH) / 2.0;
            if (pos.X < offsetX || pos.X > offsetX + renderW || pos.Y < offsetY || pos.Y > offsetY + renderH) return false;
            normX = Math.Max(0.0, Math.Min(1.0, (pos.X - offsetX) / renderW));
            normY = Math.Max(0.0, Math.Min(1.0, (pos.Y - offsetY) / renderH));
            return true;
        }
    }
    #endregion
}
