using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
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
            var filesToUpload = new List<string>();
            string initialCwd = "";
            try { initialCwd = Directory.GetCurrentDirectory(); } catch { }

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
                            downloadTargetDir = CleanPathArg(args[i + 1]);
                            i++;
                        }
                    }
                    else if (arg.StartsWith("--download=", StringComparison.OrdinalIgnoreCase))
                    {
                        startMode = "download";
                        downloadTargetDir = CleanPathArg(arg.Substring(11));
                    }
                    else
                    {
                        string cleaned = CleanPathArg(arg);
                        if (!string.IsNullOrEmpty(cleaned) && (File.Exists(cleaned) || Directory.Exists(cleaned)))
                        {
                            filesToUpload.Add(cleaned);
                            startMode = "upload";
                        }
                    }
                }
            }

            if (string.IsNullOrEmpty(downloadTargetDir) && !string.IsNullOrEmpty(initialCwd) && Directory.Exists(initialCwd))
            {
                string baseTrimmed = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
                string sysDir = "";
                try { sysDir = Environment.SystemDirectory.TrimEnd('\\', '/'); } catch { }
                string cwdTrimmed = initialCwd.TrimEnd('\\', '/');
                if (!string.Equals(cwdTrimmed, baseTrimmed, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(cwdTrimmed, sysDir, StringComparison.OrdinalIgnoreCase))
                {
                    downloadTargetDir = CleanPathArg(initialCwd);
                }
            }

            if (!string.IsNullOrEmpty(downloadTargetDir))
            {
                AppUpdaterService.RelaunchWorkingDirectory = downloadTargetDir;
                string escapedDir = downloadTargetDir.EndsWith("\\") ? (downloadTargetDir + "\\") : downloadTargetDir;
                AppUpdaterService.RelaunchArguments = startMode == "download" ? ("--download \"" + escapedDir + "\"") : "";
            }
            if (startMode == "upload" && filesToUpload.Count > 0)
            {
                var quoted = new List<string>();
                foreach (var fp in filesToUpload)
                {
                    string ep = fp.EndsWith("\\") ? (fp + "\\") : fp;
                    quoted.Add("\"" + ep + "\"");
                }
                AppUpdaterService.RelaunchArguments = "--upload " + string.Join(" ", quoted.ToArray());
                AppUpdaterService.RelaunchWorkingDirectory = !string.IsNullOrEmpty(initialCwd) ? initialCwd : AppDomain.CurrentDomain.BaseDirectory;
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

            string ipcKey = GetPerUserIpcKey();
            bool createdMutex = false;
            Mutex siMutex = null;
            try
            {
                siMutex = new Mutex(true, "Local\\iMShare_SI_" + ipcKey, out createdMutex);
            }
            catch
            {
                createdMutex = true;
            }

            string pipeName = "iMShare_Pipe_" + ipcKey;
            if (!createdMutex)
            {
                if (TryForwardToRunningInstance(pipeName, startMode, downloadTargetDir, filesToUpload))
                {
                    AppLogger.Log("Forwarded CLI args to active instance; exiting.");
                    try { if (siMutex != null) siMutex.Dispose(); } catch { }
                    return;
                }
            }

            var mainWindow = new MainWindow(startMode, filesToUpload, downloadTargetDir);
            StartIpcPipeServer(pipeName, mainWindow);

            app.Exit += (s, e) =>
            {
                try
                {
                    CrocProcessManager.KillAllCrocProcesses();
                    AppLogger.LogSessionExit("Application.Exit (Code " + e.ApplicationExitCode + ")");
                }
                catch { }
            };

            AppLogger.Log("Starting MainWindow (Mode: " + startMode + ", Initial Files: " + filesToUpload.Count + ", DownloadDir: " + (downloadTargetDir ?? "default") + ")...");
            app.Run(mainWindow);
            GC.KeepAlive(siMutex);
        }

        private class IpcLaunchPayload
        {
            public string mode { get; set; }
            public string download_dir { get; set; }
            public List<string> files { get; set; }
        }

        private static string GetPerUserIpcKey()
        {
            try
            {
                var id = WindowsIdentity.GetCurrent();
                string raw = (id != null && id.User != null) ? id.User.Value : Environment.UserName;
                return Regex.Replace(raw ?? "user", "[^A-Za-z0-9_]", "_");
            }
            catch
            {
                return "default";
            }
        }

        private static bool TryForwardToRunningInstance(string pipeName, string startMode, string downloadTargetDir, List<string> filesToUpload)
        {
            try
            {
                var payload = new IpcLaunchPayload
                {
                    mode = startMode ?? "download",
                    download_dir = downloadTargetDir ?? "",
                    files = filesToUpload ?? new List<string>()
                };
                string json = new JavaScriptSerializer().Serialize(payload);
                using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out))
                {
                    client.Connect(1200);
                    byte[] data = Encoding.UTF8.GetBytes(json);
                    client.Write(data, 0, data.Length);
                    client.Flush();
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static void StartIpcPipeServer(string pipeName, MainWindow mainWindow)
        {
            var t = new Thread(() =>
            {
                var serializer = new JavaScriptSerializer();
                while (true)
                {
                    try
                    {
                        using (var server = new NamedPipeServerStream(pipeName, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.None))
                        {
                            server.WaitForConnection();
                            using (var reader = new StreamReader(server, Encoding.UTF8))
                            {
                                string json = reader.ReadToEnd();
                                if (!string.IsNullOrEmpty(json))
                                {
                                    var p = serializer.Deserialize<IpcLaunchPayload>(json);
                                    if (p != null && mainWindow != null)
                                    {
                                        mainWindow.HandleForwardedCliLaunch(p.mode, p.download_dir, p.files);
                                    }
                                }
                            }
                        }
                    }
                    catch
                    {
                        Thread.Sleep(250);
                    }
                }
            })
            { IsBackground = true };
            t.Start();
        }

        private static string CleanPathArg(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim().Trim('"').Trim();
            if (string.IsNullOrEmpty(s)) return null;
            if (s.Length == 2 && s[1] == ':') s += "\\";
            else if (s.Length > 3) s = s.TrimEnd('\\', '/');
            try { s = Path.GetFullPath(s); } catch { }
            if (s.Length > 3) s = s.TrimEnd('\\', '/');
            return s;
        }
    }

    #region Win32 Native Methods
    public static class NativeMethods
    {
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

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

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

        [StructLayout(LayoutKind.Sequential)]
        public struct DWM_MARGINS
        {
            public int Left;
            public int Right;
            public int Top;
            public int Bottom;
        }

        [DllImport("dwmapi.dll")]
        public static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref DWM_MARGINS pMarInset);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

        public static bool ConfigureUnifiedWin11Frame(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                int darkMode = 1;
                DwmSetWindowAttribute(hwnd, 20, ref darkMode, 4);
                int cornerPref = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref cornerPref, 4);
                int borderColor = 0x003C2E24; // consistent subtle dark slate border focused/unfocused
                DwmSetWindowAttribute(hwnd, 34, ref borderColor, 4);
                return true;
            }
            catch
            {
                return false;
            }
        }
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
        public string sender_code { get; set; }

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
        public bool compress_before_upload { get; set; }
        public bool auto_zip_large_batches { get; set; }
        public bool auto_upload_diagnostics { get; set; }
        public bool show_toast_notifications { get; set; }
        public bool play_notification_sound { get; set; }
        public string download_conflict_policy { get; set; }
        public bool offline_store_enabled { get; set; }
        public string offline_store_expiration { get; set; }
        public int offline_store_downloads { get; set; }

        public AppSettings()
        {
            friends = new List<FriendItem>();
            download_history = new List<DownloadHistoryItem>();
            compress_before_upload = false;
            auto_zip_large_batches = true;
            auto_upload_diagnostics = true;
            show_toast_notifications = true;
            play_notification_sound = true;
            download_conflict_policy = "overwrite";
            offline_store_enabled = false;
            offline_store_expiration = "30d";
            offline_store_downloads = 1000;
        }
    }

    public class QueueItemModel
    {
        public string QueueId { get; set; }
        public string FilePath { get; set; }
        public string DisplayName { get; set; }
        public string FileSizeText { get; set; }
        public long FileSizeBytes { get; set; }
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
        private const string WebLatestReleaseUrl = "https://github.com/iMAboud/iMShare-Beta/releases/latest";
        private static volatile bool _isUpdatingApp = false;

        public static string RelaunchArguments = "";
        public static string RelaunchWorkingDirectory = "";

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

        private static bool TryCheckLatestViaWebRedirect(AppUpdateInfo info)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(WebLatestReleaseUrl);
                req.UserAgent = "iMShare-Beta";
                req.AllowAutoRedirect = false;
                req.Timeout = 10000;
                string tagUrl = null;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    tagUrl = resp.Headers["Location"];
                }

                if (string.IsNullOrEmpty(tagUrl))
                {
                    var reqFollow = (HttpWebRequest)WebRequest.Create(WebLatestReleaseUrl);
                    reqFollow.UserAgent = "iMShare-Beta";
                    reqFollow.AllowAutoRedirect = true;
                    reqFollow.Timeout = 10000;
                    using (var respFollow = (HttpWebResponse)reqFollow.GetResponse())
                    {
                        tagUrl = respFollow.ResponseUri != null ? respFollow.ResponseUri.AbsoluteUri : "";
                    }
                }

                if (!string.IsNullOrEmpty(tagUrl))
                {
                    var m = Regex.Match(tagUrl, @"/releases/tag/([^/?#]+)", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        string tag = m.Groups[1].Value.Trim();
                        info.Tag = tag;
                        info.ReleaseUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases/tag/" + tag;
                        info.DownloadUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases/download/" + tag + "/iMShare.exe";
                        info.IsUpdateAvailable = IsRemoteNewer(CurrentVersion, tag);
                        info.ErrorMessage = "";
                        return true;
                    }
                }
            }
            catch { }
            return false;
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
                        try { json = FetchReleaseJson(AllReleasesApiUrl); } catch { }
                    }
                    if (string.IsNullOrWhiteSpace(json) && TryCheckLatestViaWebRedirect(info))
                    {
                        return info;
                    }
                    if (string.IsNullOrWhiteSpace(json)) throw;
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

                    AppLogger.Log("AppUpdaterService: Updated to " + info.Tag + ", relaunching " + targetExe + (string.IsNullOrEmpty(RelaunchArguments) ? "" : (" (" + RelaunchArguments + ")")));
                    string relaunchDir = (!string.IsNullOrEmpty(RelaunchWorkingDirectory) && Directory.Exists(RelaunchWorkingDirectory))
                        ? RelaunchWorkingDirectory
                        : targetDir;
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = targetExe,
                        Arguments = RelaunchArguments ?? "",
                        WorkingDirectory = relaunchDir,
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

        public static List<string> ReprobeRelaysNow()
        {
            lock (_relayCacheLock)
            {
                _cachedPublicRelays = null;
                _probedRelayCache = null;
                _probedRelayCacheTime = DateTime.MinValue;
                _lastRelayRtts.Clear();
            }
            var pool = DiscoverPublicRelays();
            return ProbeReachableRelays(pool, 2000);
        }

        public static string GetFormattedRelayHealth()
        {
            var lines = new List<string>();
            lock (_relayCacheLock)
            {
                var ordered = _lastRelayRtts.OrderBy(kv => kv.Value).ToList();
                foreach (var kv in ordered)
                {
                    string statusTag = kv.Value < 120 ? "Fast" : (kv.Value < 260 ? "OK" : "Slow");
                    lines.Add(string.Format("{0}  —  {1} ms ({2})", kv.Key, kv.Value, statusTag));
                }
            }
            return lines.Count > 0 ? string.Join("\n", lines.ToArray()) : "No relays probed yet (click Re-probe).";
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
            if (psi == null) return;
            try
            {
                psi.EnvironmentVariables["CROC_NO_UPDATE_CHECK"] = "1";
            }
            catch { }
            if (!clearProxyEnv) return;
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

        public static bool IsSenderRecentlyActive(string roomCode)
        {
            if (string.IsNullOrEmpty(roomCode)) return false;
            string cleanRoom = Regex.Replace(roomCode, @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();
            if (string.IsNullOrEmpty(cleanRoom)) return false;
            try
            {
                string topic = "imshare_sig_" + cleanRoom;
                string url = "https://ntfy.sh/" + topic + "/json?poll=1&since=90s";
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 2500;
                req.ReadWriteTimeout = 2500;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                {
                    var js = new JavaScriptSerializer();
                    bool senderActive = false;
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        var env = js.Deserialize<Dictionary<string, object>>(line);
                        if (env == null) continue;
                        object evObj;
                        if (!env.TryGetValue("event", out evObj) || evObj == null || evObj.ToString() != "message") continue;
                        object msgObj;
                        if (!env.TryGetValue("message", out msgObj) || msgObj == null) continue;
                        var sig = js.Deserialize<TransferSignalMessage>(msgObj.ToString());
                        if (sig == null) continue;
                        if (!string.Equals(sig.role, "sender", StringComparison.OrdinalIgnoreCase)) continue;

                        if (string.Equals(sig.type, "bye", StringComparison.OrdinalIgnoreCase))
                        {
                            senderActive = false;
                        }
                        else if (string.Equals(sig.type, "hello", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(sig.type, "relay_update", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(sig.type, "store_token", StringComparison.OrdinalIgnoreCase))
                        {
                            senderActive = true;
                        }
                    }
                    return senderActive;
                }
            }
            catch { }
            return false;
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

    public class OfflineDropItem
    {
        public string drop_id { get; set; }
        public string room_hash { get; set; }
        public string file_name { get; set; }
        public long file_size_bytes { get; set; }
        public string share_url { get; set; }
        public string store_token { get; set; }
        public string revoke_id { get; set; }
        public int max_downloads { get; set; }
        public int downloads_used { get; set; }
        public long expires_at_sec { get; set; }
        public long created_at { get; set; }

        public int RemainingDownloads
        {
            get { return Math.Max(0, max_downloads - downloads_used); }
        }

        public string FormatRemainingTime(long nowSec)
        {
            long rem = expires_at_sec - nowSec;
            if (rem <= 0) return "Expired";
            if (rem >= 86400)
            {
                long d = rem / 86400;
                long h = (rem % 86400) / 3600;
                return h > 0 ? (d + "d " + h + "h left") : (d + "d left");
            }
            if (rem >= 3600)
            {
                long h = rem / 3600;
                long m = (rem % 3600) / 60;
                return m > 0 ? (h + "h " + m + "m left") : (h + "h left");
            }
            return Math.Max(1, rem / 60) + "m left";
        }
    }

    public static class OfflineDropService
    {
        private const string BaseUrl = "https://imshare-telemetry.a-boby14.workers.dev";
        private const string ApiKey = "ims_beta_ingest_v1_9f4c2a8e";

        public static long ParseDurationSeconds(string dur)
        {
            if (string.IsNullOrEmpty(dur)) return 30L * 86400L;
            string s = dur.Trim().ToLowerInvariant();
            long n;
            if (s.EndsWith("w") && long.TryParse(s.Substring(0, s.Length - 1), out n)) return Math.Max(60, n * 604800L);
            if (s.EndsWith("d") && long.TryParse(s.Substring(0, s.Length - 1), out n)) return Math.Max(60, n * 86400L);
            if (s.EndsWith("h") && long.TryParse(s.Substring(0, s.Length - 1), out n)) return Math.Max(60, n * 3600L);
            if (s.EndsWith("m") && long.TryParse(s.Substring(0, s.Length - 1), out n)) return Math.Max(60, n * 60L);
            return 30L * 86400L;
        }

        public static string ExtractRevokeIdFromUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            int idx = url.IndexOf("/s/", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            string rest = url.Substring(idx + 3);
            int hashIdx = rest.IndexOfAny(new char[] { '#', '?', '/' });
            if (hashIdx >= 0) rest = rest.Substring(0, hashIdx);
            return string.IsNullOrEmpty(rest) ? null : rest.Trim();
        }

        private static string PostJsonSync(string path, Dictionary<string, object> payload)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = 256 * 1024 };
            byte[] bytes = Encoding.UTF8.GetBytes(js.Serialize(payload));
            var req = (HttpWebRequest)WebRequest.Create(BaseUrl + path);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Headers["X-iMShare-Ingest"] = ApiKey;
            req.UserAgent = "iMShare-Offline/" + AppUpdaterService.CurrentVersion;
            req.Timeout = 5000;
            req.ReadWriteTimeout = 5000;
            using (var s = req.GetRequestStream()) { s.Write(bytes, 0, bytes.Length); }
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        public static void PublishDropAsync(string roomCode, OfflineDropItem item, Action onDone = null)
        {
            if (string.IsNullOrEmpty(roomCode) || item == null) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var payload = new Dictionary<string, object>
                    {
                        { "drop_id", item.drop_id },
                        { "room_hash", SessionTelemetry.ComputeRoomHash(roomCode) },
                        { "file_name", item.file_name },
                        { "file_size_bytes", item.file_size_bytes },
                        { "share_url", item.share_url },
                        { "store_token", item.store_token ?? "" },
                        { "revoke_id", item.revoke_id ?? "" },
                        { "max_downloads", item.max_downloads },
                        { "expires_at_sec", item.expires_at_sec }
                    };
                    PostJsonSync("/offline/publish", payload);
                }
                catch { }
                if (onDone != null) { try { onDone(); } catch { } }
            });
        }

        public static List<OfflineDropItem> ListDropsSync(string roomCode, out long nowSec)
        {
            nowSec = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            var list = new List<OfflineDropItem>();
            if (string.IsNullOrEmpty(roomCode)) return list;
            try
            {
                string hash = SessionTelemetry.ComputeRoomHash(roomCode);
                var req = (HttpWebRequest)WebRequest.Create(BaseUrl + "/offline/list?room_hash=" + Uri.EscapeDataString(hash));
                req.Method = "GET";
                req.Headers["X-iMShare-Ingest"] = ApiKey;
                req.UserAgent = "iMShare-Offline/" + AppUpdaterService.CurrentVersion;
                req.Timeout = 3500;
                req.ReadWriteTimeout = 3500;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string json = sr.ReadToEnd();
                    var js = new JavaScriptSerializer();
                    var root = js.DeserializeObject(json) as Dictionary<string, object>;
                    if (root != null)
                    {
                        if (root.ContainsKey("now_sec"))
                        {
                            try { nowSec = Convert.ToInt64(root["now_sec"]); } catch { }
                        }
                        var arr = root.ContainsKey("drops") ? root["drops"] as object[] : null;
                        if (arr != null)
                        {
                            foreach (var obj in arr)
                            {
                                var d = obj as Dictionary<string, object>;
                                if (d == null) continue;
                                var item = new OfflineDropItem
                                {
                                    drop_id = d.ContainsKey("drop_id") ? Convert.ToString(d["drop_id"]) : "",
                                    room_hash = d.ContainsKey("room_hash") ? Convert.ToString(d["room_hash"]) : "",
                                    file_name = d.ContainsKey("file_name") ? Convert.ToString(d["file_name"]) : "File",
                                    file_size_bytes = d.ContainsKey("file_size_bytes") ? Convert.ToInt64(d["file_size_bytes"]) : 0,
                                    share_url = d.ContainsKey("share_url") ? Convert.ToString(d["share_url"]) : "",
                                    store_token = d.ContainsKey("store_token") ? Convert.ToString(d["store_token"]) : "",
                                    revoke_id = d.ContainsKey("revoke_id") ? Convert.ToString(d["revoke_id"]) : "",
                                    max_downloads = d.ContainsKey("max_downloads") ? Convert.ToInt32(d["max_downloads"]) : 1,
                                    downloads_used = d.ContainsKey("downloads_used") ? Convert.ToInt32(d["downloads_used"]) : 0,
                                    expires_at_sec = d.ContainsKey("expires_at_sec") ? Convert.ToInt64(d["expires_at_sec"]) : 0,
                                    created_at = d.ContainsKey("created_at") ? Convert.ToInt64(d["created_at"]) : 0
                                };
                                if (!string.IsNullOrEmpty(item.drop_id) && (!string.IsNullOrEmpty(item.store_token) || !string.IsNullOrEmpty(item.share_url)))
                                {
                                    list.Add(item);
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return list;
        }

        public static void MarkConsumedAsync(string dropId)
        {
            if (string.IsNullOrEmpty(dropId)) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { PostJsonSync("/offline/consumed", new Dictionary<string, object> { { "drop_id", dropId } }); }
                catch { }
            });
        }

        public static bool RevokeDropSync(string dropId, string revokeId, string crocBin)
        {
            bool remoteDeleted = false;
            if (!string.IsNullOrEmpty(revokeId) && !string.IsNullOrEmpty(crocBin) && File.Exists(crocBin))
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = crocBin,
                        Arguments = "--yes --no-update-check --revoke \"" + revokeId + "\"",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    CrocProcessManager.ApplyProxyEnvironment(psi, true);
                    using (var proc = Process.Start(psi))
                    {
                        if (proc != null)
                        {
                            proc.WaitForExit(8000);
                            remoteDeleted = (proc.ExitCode == 0);
                        }
                    }
                }
                catch { }
            }
            try
            {
                PostJsonSync("/offline/revoke", new Dictionary<string, object> { { "drop_id", dropId } });
                return true;
            }
            catch
            {
                return remoteDeleted;
            }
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
        private static FontFamily _cachedModernFont = null;

        public static FontFamily GetModernFontFamily()
        {
            if (_cachedModernFont != null) return _cachedModernFont;
            try
            {
                bool hasJakarta = false;
                var ifc = new System.Drawing.Text.InstalledFontCollection();
                foreach (var fam in ifc.Families)
                {
                    if (string.Equals(fam.Name, "Plus Jakarta Sans", StringComparison.OrdinalIgnoreCase))
                    {
                        hasJakarta = true;
                        break;
                    }
                }
                if (hasJakarta)
                {
                    _cachedModernFont = new FontFamily("Plus Jakarta Sans, Outfit, Segoe UI Variable Display, Segoe UI");
                    return _cachedModernFont;
                }

                string localFontDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iMShare", "fonts");
                string localTtf = Path.Combine(localFontDir, "PlusJakartaSans.ttf");
                if (File.Exists(localTtf) && new FileInfo(localTtf).Length > 20000)
                {
                    string uriDir = new Uri(localFontDir.TrimEnd('\\') + "\\").AbsoluteUri;
                    _cachedModernFont = new FontFamily(uriDir + "#Plus Jakarta Sans, Segoe UI Variable Display, Segoe UI");
                    return _cachedModernFont;
                }

                EnsureGoogleFontCachedAsync(localFontDir, localTtf);
            }
            catch { }
            _cachedModernFont = new FontFamily("Plus Jakarta Sans, Outfit, Segoe UI Variable Display, Segoe UI");
            return _cachedModernFont;
        }

        private static void EnsureGoogleFontCachedAsync(string fontDir, string fontFile)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (File.Exists(fontFile)) return;
                    if (!Directory.Exists(fontDir)) Directory.CreateDirectory(fontDir);
                    var req = (HttpWebRequest)WebRequest.Create("https://github.com/google/fonts/raw/main/ofl/plusjakartasans/PlusJakartaSans%5Bwght%5D.ttf");
                    req.UserAgent = "iMShare";
                    req.Timeout = 8000;
                    string tmp = fontFile + ".tmp";
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var rs = resp.GetResponseStream())
                    using (var fs = File.Create(tmp))
                    {
                        rs.CopyTo(fs);
                    }
                    if (File.Exists(tmp) && new FileInfo(tmp).Length > 20000)
                    {
                        if (File.Exists(fontFile)) File.Delete(fontFile);
                        File.Move(tmp, fontFile);
                    }
                }
                catch { }
            });
        }

        public static FrameworkElement CreateBrandMarkIcon(double size = 20)
        {
            var vb = new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var canvas = new Canvas { Width = 24, Height = 24 };
            var grad = new LinearGradientBrush(Color.FromRgb(0, 229, 255), Color.FromRgb(168, 85, 247), new Point(0, 0), new Point(1, 1));
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 12,3 L 18,9 M 12,3 L 6,9 M 12,3 L 12,15 M 5,16 C 5,18.8 7.2,21 10,21 H 14 C 16.8,21 19,18.8 19,16"),
                Stroke = grad,
                StrokeThickness = 2.3,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            });
            vb.Child = canvas;
            return vb;
        }

        public static Style CreatePillButtonStyle(Color baseColor, Color hoverColor, Color pressedColor, Color textColor, double radius = 10)
        {
            var style = new Style(typeof(Button));
            var template = new ControlTemplate(typeof(Button));

            var fefBorder = new FrameworkElementFactory(typeof(Border), "border");
            fefBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            fefBorder.SetValue(Border.BackgroundProperty, new SolidColorBrush(baseColor));
            byte borderAlpha = (byte)(baseColor.A > 0 ? Math.Min(36, (int)(baseColor.A * 0.65 + 8)) : 0);
            fefBorder.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(borderAlpha, 255, 255, 255)));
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
            style.Setters.Add(new Setter(Button.FontWeightProperty, FontWeights.SemiBold));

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

        public static FrameworkElement CreateDownloadIcon(Brush strokeBrush, double size = 16)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 12,4 L 12,15 M 7.5,10.5 L 12,15 L 16.5,10.5 M 5,19 L 19,19"),
                Stroke = strokeBrush,
                StrokeThickness = 2.1,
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

        public static FrameworkElement CreateUploadIcon(Brush strokeBrush, double size = 16)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 12,16 L 12,5 M 7.5,9.5 L 12,5 L 16.5,9.5 M 5,19 L 19,19"),
                Stroke = strokeBrush,
                StrokeThickness = 2.1,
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

        public static FrameworkElement CreateCopyIcon(Brush strokeBrush, double size = 15)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 9,9 H 19 V 20 H 9 Z M 5,15 H 4 C 3.4,15 3,14.6 3,14 V 4 C 3,3.4 3.4,3 4,3 H 14 C 14.6,3 15,3.4 15,4 V 5"),
                Stroke = strokeBrush,
                StrokeThickness = 1.9,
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

        public static FrameworkElement CreateClockIcon(Brush strokeBrush, double size = 16)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 12,2 A 10,10 0 1 1 11.99,2 Z M 12,6.5 L 12,12 L 16,14.2"),
                Stroke = strokeBrush,
                StrokeThickness = 1.9,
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

        public static FrameworkElement CreateQueueListIcon(Brush strokeBrush, double size = 16)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 8,6 H 21 M 8,12 H 21 M 8,18 H 21 M 3.5,6 H 4.2 M 3.5,12 H 4.2 M 3.5,18 H 4.2"),
                Stroke = strokeBrush,
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform
            };
            return path;
        }

        public static FrameworkElement CreateFolderIcon(Brush strokeBrush, double size = 15)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 3,6 C 3,4.9 3.9,4 5,4 H 9.5 L 11.5,6.5 H 19 C 20.1,6.5 21,7.4 21,8.5 V 18 C 21,19.1 20.1,20 19,20 H 5 C 3.9,20 3,19.1 3,18 Z"),
                Stroke = strokeBrush,
                StrokeThickness = 1.9,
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

        public static FrameworkElement CreateUploadCloudHeroIcon(double size = 84)
        {
            var vb = new Viewbox
            {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var canvas = new Canvas { Width = 96, Height = 84 };

            // Back tilted frosted document silhouettes
            var docLeft = new Border
            {
                Width = 28,
                Height = 36,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(40, 200, 220, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(95, 200, 220, 255)),
                BorderThickness = new Thickness(1.4),
                RenderTransform = new RotateTransform(-14, 14, 18)
            };
            Canvas.SetLeft(docLeft, 24);
            Canvas.SetTop(docLeft, 6);
            canvas.Children.Add(docLeft);

            var docRight = new Border
            {
                Width = 30,
                Height = 38,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(50, 200, 220, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 215, 230, 255)),
                BorderThickness = new Thickness(1.4),
                RenderTransform = new RotateTransform(14, 15, 19)
            };
            var docLines = new StackPanel { Margin = new Thickness(6, 9, 6, 0) };
            docLines.Children.Add(new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(Color.FromArgb(110, 220, 235, 255)), Margin = new Thickness(0, 0, 0, 4) });
            docLines.Children.Add(new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(Color.FromArgb(90, 220, 235, 255)), Margin = new Thickness(0, 0, 4, 4) });
            docLines.Children.Add(new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(Color.FromArgb(75, 220, 235, 255)), Margin = new Thickness(0, 0, 8, 0) });
            docRight.Child = docLines;
            Canvas.SetLeft(docRight, 42);
            Canvas.SetTop(docRight, 4);
            canvas.Children.Add(docRight);

            // Gradient Cloud + Arrow outline
            var neonGrad = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(0, 229, 255), 0.0),
                    new GradientStop(Color.FromRgb(168, 85, 247), 1.0)
                },
                new Point(0, 0.2), new Point(1, 0.8));

            var cloudPath = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 26,64 H 70 C 78.5,64 85,57.5 85,49.5 C 85,42.2 79.6,36.2 72.5,35.2 C 69.8,24.8 60.2,17.5 48.8,17.5 C 36.2,17.5 25.8,26.8 24.4,39.0 C 17.5,40.4 12.5,46.4 12.5,53.5 C 12.5,59.5 18.2,64 26,64 Z"),
                Fill = new SolidColorBrush(Color.FromArgb(195, 19, 24, 38)),
                Stroke = neonGrad,
                StrokeThickness = 3.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Effect = new DropShadowEffect { Color = Color.FromRgb(0, 210, 245), BlurRadius = 18, ShadowDepth = 0, Opacity = 0.55 }
            };
            canvas.Children.Add(cloudPath);

            var arrowPath = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 48,73 L 48,43 M 38,53 L 48,43 L 58,53"),
                Stroke = neonGrad,
                StrokeThickness = 3.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Effect = new DropShadowEffect { Color = Color.FromRgb(138, 92, 246), BlurRadius = 14, ShadowDepth = 0, Opacity = 0.7 }
            };
            canvas.Children.Add(arrowPath);

            vb.Child = canvas;
            return vb;
        }

        public static FrameworkElement CreateCloseIcon(Brush strokeBrush, double size = 12)
        {
            var vb = new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 6,6 L 18,18 M 18,6 L 6,18"),
                Stroke = strokeBrush,
                StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
            vb.Child = canvas;
            return vb;
        }

        public static FrameworkElement CreateChevronRightIcon(Brush strokeBrush, double size = 12)
        {
            var vb = new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 9,5.5 L 15.5,12 L 9,18.5"),
                Stroke = strokeBrush,
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            });
            vb.Child = canvas;
            return vb;
        }

        public static FrameworkElement CreateMaxIcon(Brush strokeBrush, double size = 12)
        {
            var vb = new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 6.5,5 H 17.5 C 18.3,5 19,5.7 19,6.5 V 17.5 C 19,18.3 18.3,19 17.5,19 H 6.5 C 5.7,19 5,18.3 5,17.5 V 6.5 C 5,5.7 5.7,5 6.5,5 Z"),
                Stroke = strokeBrush,
                StrokeThickness = 1.8,
                StrokeLineJoin = PenLineJoin.Round
            });
            vb.Child = canvas;
            return vb;
        }

        public static FrameworkElement CreateRestoreIcon(Brush strokeBrush, double size = 12)
        {
            var vb = new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 6,8.5 H 14.5 C 15.3,8.5 16,9.2 16,10 V 18.5 C 16,19.3 15.3,20 14.5,20 H 6 C 5.2,20 4.5,19.3 4.5,18.5 V 10 C 4.5,9.2 5.2,8.5 6,8.5 Z M 8.5,8.5 V 6.5 C 8.5,5.7 9.2,5 10,5 H 18.5 C 19.3,5 20,5.7 20,6.5 V 15 C 20,15.8 19.3,16.5 18.5,16.5 H 16"),
                Stroke = strokeBrush,
                StrokeThickness = 1.7,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            });
            vb.Child = canvas;
            return vb;
        }

        public static FrameworkElement CreateMinIcon(Brush strokeBrush, double size = 12)
        {
            var vb = new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 5,12 H 19"),
                Stroke = strokeBrush,
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
            vb.Child = canvas;
            return vb;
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

        public static FrameworkElement CreateUpdateRefreshIcon(Brush strokeBrush, double size = 14)
        {
            var vb = new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 20,12 A 8,8 0 1 1 17.65,6.35 M 20,4.5 V 9.5 H 15"),
                Stroke = strokeBrush,
                StrokeThickness = 2.1,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            });
            vb.Child = canvas;
            return vb;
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
            double padX = Math.Max(10, Math.Round(radius * 0.65));
            fefBorder.SetValue(Border.PaddingProperty, new Thickness(padX, 4, padX, 4));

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

        public static Style CreateFadeCaptionButtonStyle(Color barColor, Color hoverFillColor, Color pressFillColor, CornerRadius barRadius, CornerRadius hoverRadius)
        {
            try
            {
                string barHex = string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", barColor.A, barColor.R, barColor.G, barColor.B);
                string hoverHex = string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", hoverFillColor.A, hoverFillColor.R, hoverFillColor.G, hoverFillColor.B);
                string pressHex = string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", pressFillColor.A, pressFillColor.R, pressFillColor.G, pressFillColor.B);
                string barRadStr = string.Format("{0},{1},{2},{3}", barRadius.TopLeft, barRadius.TopRight, barRadius.BottomRight, barRadius.BottomLeft);
                string hovRadStr = string.Format("{0},{1},{2},{3}", hoverRadius.TopLeft, hoverRadius.TopRight, hoverRadius.BottomRight, hoverRadius.BottomLeft);
                string xaml = string.Format(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='{{x:Type Button}}'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='BorderThickness' Value='0'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
        <Setter.Value>
            <ControlTemplate TargetType='{{x:Type Button}}'>
                <Grid Background='Transparent' SnapsToDevicePixels='True'>
                    <Border x:Name='hoverBg' CornerRadius='{4}' Margin='2,2,2,1' Background='{1}' Opacity='0'/>
                    <Border x:Name='topBar' Height='4.5' VerticalAlignment='Top' CornerRadius='{3}' Background='{0}' Opacity='0.92'/>
                    <ContentPresenter x:Name='iconHost' HorizontalAlignment='Center' VerticalAlignment='Center' Margin='0,2,0,0' Opacity='0'/>
                </Grid>
                <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'>
                        <Trigger.EnterActions>
                            <BeginStoryboard>
                                <Storyboard>
                                    <DoubleAnimation Storyboard.TargetName='iconHost' Storyboard.TargetProperty='Opacity' To='1' Duration='0:0:0.14'/>
                                    <DoubleAnimation Storyboard.TargetName='hoverBg' Storyboard.TargetProperty='Opacity' To='1' Duration='0:0:0.14'/>
                                    <DoubleAnimation Storyboard.TargetName='topBar' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:0.14'/>
                                </Storyboard>
                            </BeginStoryboard>
                        </Trigger.EnterActions>
                        <Trigger.ExitActions>
                            <BeginStoryboard>
                                <Storyboard>
                                    <DoubleAnimation Storyboard.TargetName='iconHost' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:0.18'/>
                                    <DoubleAnimation Storyboard.TargetName='hoverBg' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:0.18'/>
                                    <DoubleAnimation Storyboard.TargetName='topBar' Storyboard.TargetProperty='Opacity' To='0.92' Duration='0:0:0.18'/>
                                </Storyboard>
                            </BeginStoryboard>
                        </Trigger.ExitActions>
                    </Trigger>
                    <Trigger Property='IsPressed' Value='True'>
                        <Setter TargetName='hoverBg' Property='Background' Value='{2}'/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>", barHex, hoverHex, pressHex, barRadStr, hovRadStr);
                return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
            }
            catch
            {
                return new Style(typeof(Button));
            }
        }

        public static Style CreateModernScrollBarStyle(Color? accentColor = null)
        {
            try
            {
                Color acc = accentColor ?? Color.FromRgb(0, 210, 245);
                string dragHex = string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", (byte)210, acc.R, acc.G, acc.B);
                string xaml = string.Format(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='{{x:Type ScrollBar}}'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='SnapsToDevicePixels' Value='True'/>
    <Setter Property='Width' Value='6'/>
    <Setter Property='MinWidth' Value='6'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'>
        <Setter.Value>
            <ControlTemplate TargetType='{{x:Type ScrollBar}}'>
                <Track x:Name='PART_Track' IsDirectionReversed='True'>
                    <Track.DecreaseRepeatButton>
                        <RepeatButton Command='ScrollBar.PageUpCommand' Focusable='False'>
                            <RepeatButton.Template>
                                <ControlTemplate TargetType='{{x:Type RepeatButton}}'>
                                    <Border Background='Transparent'/>
                                </ControlTemplate>
                            </RepeatButton.Template>
                        </RepeatButton>
                    </Track.DecreaseRepeatButton>
                    <Track.IncreaseRepeatButton>
                        <RepeatButton Command='ScrollBar.PageDownCommand' Focusable='False'>
                            <RepeatButton.Template>
                                <ControlTemplate TargetType='{{x:Type RepeatButton}}'>
                                    <Border Background='Transparent'/>
                                </ControlTemplate>
                            </RepeatButton.Template>
                        </RepeatButton>
                    </Track.IncreaseRepeatButton>
                    <Track.Thumb>
                        <Thumb>
                            <Thumb.Template>
                                <ControlTemplate TargetType='{{x:Type Thumb}}'>
                                    <Border x:Name='thumbBorder' CornerRadius='2.5' Background='#3EFFFFFF' Margin='1,2,1,2'/>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property='IsMouseOver' Value='True'>
                                            <Setter TargetName='thumbBorder' Property='Background' Value='#78FFFFFF'/>
                                            <Setter TargetName='thumbBorder' Property='Margin' Value='0,2,0,2'/>
                                        </Trigger>
                                        <Trigger Property='IsDragging' Value='True'>
                                            <Setter TargetName='thumbBorder' Property='Background' Value='{0}'/>
                                            <Setter TargetName='thumbBorder' Property='Margin' Value='0,2,0,2'/>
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
    <Style.Triggers>
        <Trigger Property='Orientation' Value='Horizontal'>
            <Setter Property='Width' Value='Auto'/>
            <Setter Property='MinWidth' Value='0'/>
            <Setter Property='Height' Value='6'/>
            <Setter Property='MinHeight' Value='6'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='{{x:Type ScrollBar}}'>
                        <Track x:Name='PART_Track' IsDirectionReversed='False'>
                            <Track.DecreaseRepeatButton>
                                <RepeatButton Command='ScrollBar.PageLeftCommand' Focusable='False'>
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType='{{x:Type RepeatButton}}'>
                                            <Border Background='Transparent'/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.DecreaseRepeatButton>
                            <Track.IncreaseRepeatButton>
                                <RepeatButton Command='ScrollBar.PageRightCommand' Focusable='False'>
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType='{{x:Type RepeatButton}}'>
                                            <Border Background='Transparent'/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.IncreaseRepeatButton>
                            <Track.Thumb>
                                <Thumb>
                                    <Thumb.Template>
                                        <ControlTemplate TargetType='{{x:Type Thumb}}'>
                                            <Border x:Name='thumbBorderH' CornerRadius='2.5' Background='#3EFFFFFF' Margin='2,1,2,1'/>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property='IsMouseOver' Value='True'>
                                                    <Setter TargetName='thumbBorderH' Property='Background' Value='#78FFFFFF'/>
                                                    <Setter TargetName='thumbBorderH' Property='Margin' Value='2,0,2,0'/>
                                                </Trigger>
                                                <Trigger Property='IsDragging' Value='True'>
                                                    <Setter TargetName='thumbBorderH' Property='Background' Value='{0}'/>
                                                    <Setter TargetName='thumbBorderH' Property='Margin' Value='2,0,2,0'/>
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
        </Trigger>
    </Style.Triggers>
</Style>", dragHex);
                return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
            }
            catch
            {
                return new Style(typeof(ScrollBar));
            }
        }

        public static Style CreateModernScrollViewerStyle(Color? accentColor = null)
        {
            try
            {
                var style = new Style(typeof(ScrollViewer));
                style.Setters.Add(new Setter(Control.OverridesDefaultStyleProperty, true));
                string tplXaml = @"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                 TargetType='{x:Type ScrollViewer}'>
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
                   Margin='3,2,0,2'/>
        <ScrollBar Grid.Column='0' Grid.Row='1' x:Name='PART_HorizontalScrollBar'
                   Orientation='Horizontal'
                   Value='{TemplateBinding HorizontalOffset}'
                   Maximum='{TemplateBinding ScrollableWidth}'
                   ViewportSize='{TemplateBinding ViewportWidth}'
                   Visibility='{TemplateBinding ComputedHorizontalScrollBarVisibility}'
                   Margin='0,3,0,0'/>
    </Grid>
</ControlTemplate>";
                var tpl = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(tplXaml);
                tpl.Resources.Add(typeof(ScrollBar), CreateModernScrollBarStyle(accentColor));
                style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
                return style;
            }
            catch
            {
                return new Style(typeof(ScrollViewer));
            }
        }

        public static Style CreateModernCheckBoxStyle(Color? accentColor = null)
        {
            try
            {
                Color acc = accentColor ?? Color.FromRgb(0, 196, 232);
                string onFill = string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", (byte)210, acc.R, acc.G, acc.B);
                string onBorder = string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", (byte)255, acc.R, acc.G, acc.B);
                string onHoverFill = string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", (byte)242, acc.R, acc.G, acc.B);
                string xaml = string.Format(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='{{x:Type CheckBox}}'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='SnapsToDevicePixels' Value='True'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='VerticalContentAlignment' Value='Center'/>
    <Setter Property='Template'>
        <Setter.Value>
            <ControlTemplate TargetType='{{x:Type CheckBox}}'>
                <Border Background='Transparent' SnapsToDevicePixels='True'>
                    <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
                        <Border x:Name='track' Width='36' Height='20' CornerRadius='10' Background='#18FFFFFF' BorderBrush='#48FFFFFF' BorderThickness='1' VerticalAlignment='Center'>
                            <Border x:Name='thumb' Width='14' Height='14' CornerRadius='7' Background='#D0DBE8' HorizontalAlignment='Left' VerticalAlignment='Center' Margin='2,0,0,0'/>
                        </Border>
                        <ContentPresenter x:Name='cp' Margin='10,0,0,0' VerticalAlignment='Center' RecognizesAccessKey='True'/>
                    </StackPanel>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property='Content' Value='{{x:Null}}'>
                        <Setter TargetName='cp' Property='Visibility' Value='Collapsed'/>
                    </Trigger>
                    <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='track' Property='Background' Value='#26FFFFFF'/>
                        <Setter TargetName='track' Property='BorderBrush' Value='#78FFFFFF'/>
                        <Setter TargetName='thumb' Property='Background' Value='#FFFFFF'/>
                    </Trigger>
                    <Trigger Property='IsChecked' Value='True'>
                        <Setter TargetName='track' Property='Background' Value='{0}'/>
                        <Setter TargetName='track' Property='BorderBrush' Value='{1}'/>
                        <Setter TargetName='thumb' Property='HorizontalAlignment' Value='Right'/>
                        <Setter TargetName='thumb' Property='Margin' Value='0,0,2,0'/>
                        <Setter TargetName='thumb' Property='Background' Value='#FFFFFF'/>
                    </Trigger>
                    <MultiTrigger>
                        <MultiTrigger.Conditions>
                            <Condition Property='IsChecked' Value='True'/>
                            <Condition Property='IsMouseOver' Value='True'/>
                        </MultiTrigger.Conditions>
                        <Setter TargetName='track' Property='Background' Value='{2}'/>
                    </MultiTrigger>
                    <Trigger Property='IsEnabled' Value='False'>
                        <Setter Property='Opacity' Value='0.45'/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>", onFill, onBorder, onHoverFill);
                return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
            }
            catch
            {
                return new Style(typeof(CheckBox));
            }
        }

        public static void ApplyModernControlResources(Window win, Color accentColor)
        {
            if (win == null) return;
            try
            {
                win.Resources[typeof(ScrollBar)] = CreateModernScrollBarStyle(accentColor);
                win.Resources[typeof(CheckBox)] = CreateModernCheckBoxStyle(accentColor);
            }
            catch { }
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
        private volatile bool _peerDownloadSenderOnline = false;
        private string _peerDownloadStoreToken = null;

        private Border _rootBorder;
        private Grid _mainGrid;
        private Button _tabDownload;
        private Button _tabUpload;
        private Button _btnAppUpdate;
        private AppUpdateInfo _pendingAppUpdate;
        private Button _btnSettings;
        private Button _btnMin;
        private Button _btnMax;
        private Button _btnClose;

        private Grid _viewContainer;

        // Upload View Controls
        private Grid _uploadGrid;
        private Border _activeUploadCard;
        private Border _queueHeaderBar;
        private System.Windows.Shapes.Rectangle _queueDashedRect;
        private Grid _emptyDropHero;
        private StackPanel _spUploadQueue;
        private Border _borderUploadThumb;
        private Image _imgUploadFileThumb;
        private Border _queueDropContainer;
        private ScaleTransform _queueDropScale;
        private Button _btnMergeUpload;
        private TextBlock _lblQueueHeader;
        private TextBlock _lblUploadCodeText;
        private QueueItemModel _currentActiveUploadItem = null;
        private readonly List<string> _activeUploadPaths = new List<string>();
        private readonly List<string> _originalActiveUploadPaths = new List<string>();
        private int _uploadSessionId = 0;
        private TextBlock _lblUploadFileName;
        private Button _btnCompressToggle;
        private Button _btnOfflineToggle;
        private Border _offlineOptionsBar;
        private Button _btnOfflineExpiry;
        private Button _btnOfflineDownloads;
        private Button _btnManageOfflineDrops;
        private Button _btnOfflineAvailable;
        private List<OfflineDropItem> _lastPeerOfflineDrops = new List<OfflineDropItem>();
        private long _lastPeerOfflineNowSec = 0;
        private string _lastPeerOfflineCode = null;
        private readonly Queue<OfflineDropItem> _offlineBatchQueue = new Queue<OfflineDropItem>();
        private string _activeOfflineDropId = null;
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
        private Button _btnClearUpload;
        private Button _btnRetryUpload;
        private Button _btnCancelActiveUpload;
        private Button _btnRetryDownload;
        private Button _btnCancelDownload;
        private Button _btnQuickSaveFriend;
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

        // Download View Controls
        private Grid _downloadGrid;
        private Border _recentSectionBorder;
        private StackPanel _spDownloadHistory;
        private Button _btnClearHistory;
        private Canvas _orbitCanvas;
        private TextBox _txtDownloadCode;
        private Button _btnStartDownload;
        private Border _pbDownloadTrack;
        private Border _pbDownloadFill;
        private StackPanel _spDownloadLiveInfo;
        private TextBlock _lblDownloadPercent;
        private TextBlock _lblDownloadSpeed;
        private TextBlock _lblDownloadETA;
        private TextBlock _lblDownloadDest;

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

        private int _uploadPercent = 0;
        private int _downloadPercent = 0;

        // Timers & Working State
        private DispatcherTimer _dotTimer;
        private DispatcherTimer _statusClearTimer;
        private string _statusBaseText = "";
        private int _dotCount = 0;
        private bool _isUploadWorking = false;
        private bool _isDownloadWorking = false;
        private string _activeDownloadCode = null;
        private readonly string _localSessionInstanceId = Guid.NewGuid().ToString("N");

        private string _explicitDownloadDir;
        private string _lastDownloadedTargetPath = null;
        private string _lastFailedDownloadCode = null;
        private readonly List<string> _lastFailedUploadPaths = new List<string>();
        private readonly Dictionary<string, Ellipse> _friendStatusDots = new Dictionary<string, Ellipse>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, StackPanel> _friendNodes = new Dictionary<string, StackPanel>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _onlineFriendCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _previousOnlineFriendCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _hasDoneInitialFriendPoll = false;
        private long _lastFriendPollTick = 0;
        private int _friendPollInFlight = 0;

        private readonly List<QueueItemModel> _uploadQueue = new List<QueueItemModel>();
        private readonly List<string> _tempFilesToDelete = new List<string>();

        public MainWindow(string startMode, List<string> initialFiles, string explicitDownloadDir = null)
        {
            _settingsService = new SettingsService();
            _initialFiles = initialFiles ?? new List<string>();
            _currentMode = string.Equals(startMode, "upload", StringComparison.OrdinalIgnoreCase) ? "upload" : "download";
            _explicitDownloadDir = explicitDownloadDir;

            PreviewKeyDown += MainWindow_PreviewKeyDown;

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
            FontFamily = UIStyles.GetModernFontFamily();
            UIStyles.ApplyModernControlResources(this, Color.FromRgb(0, 210, 245));
            TaskbarItemInfo = new System.Windows.Shell.TaskbarItemInfo();
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            Background = new SolidColorBrush(Color.FromRgb(21, 24, 34));
            Width = 760;
            Height = 640;
            MinWidth = 640;
            MinHeight = 550;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var chrome = new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 50,
                CornerRadius = new CornerRadius(12),
                GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = new Thickness(6),
                UseAeroCaptionButtons = false
            };
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, chrome);

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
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
                NativeMethods.ConfigureUnifiedWin11Frame(handle);
            };

            BuildModernWpfUI();

            _dotTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
            _dotTimer.Tick += DotTimer_Tick;

            _statusClearTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _statusClearTimer.Tick += StatusClearTimer_Tick;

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
                RefreshMyOfflineDropsCountAsync();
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
                CornerRadius = new CornerRadius(0),
                Background = new SolidColorBrush(Color.FromRgb(21, 24, 34)),
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0),
                ClipToBounds = true,
                AllowDrop = true
            };
            _rootBorder.DragEnter += Root_DragEnter;
            _rootBorder.DragOver += Root_DragOver;
            _rootBorder.Drop += Root_Drop;

            // Main Grid layered with whisper-soft Fluent atmospheric glow (zero cluttered lines)
            Grid rootLayerGrid = new Grid();

            Grid glowGrid = new Grid { IsHitTestVisible = false };
            var purpleGlow = new Ellipse
            {
                Width = 420,
                Height = 320,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(-80, 0, 0, -90),
                Fill = new RadialGradientBrush(Color.FromArgb(32, 138, 92, 246), Color.FromArgb(0, 138, 92, 246)),
                Effect = new BlurEffect { Radius = 80 },
                Opacity = 0.55
            };
            var tealGlow = new Ellipse
            {
                Width = 440,
                Height = 340,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -100, -80, 0),
                Fill = new RadialGradientBrush(Color.FromArgb(26, 0, 210, 245), Color.FromArgb(0, 0, 210, 245)),
                Effect = new BlurEffect { Radius = 90 },
                Opacity = 0.50
            };
            glowGrid.Children.Add(purpleGlow);
            glowGrid.Children.Add(tealGlow);
            rootLayerGrid.Children.Add(glowGrid);

            _mainGrid = new Grid();
            _mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(54) });
            _mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 3-Zone Windows 11 Native Header (Brand | Segmented Mode Tabs | Grouped Controls & Top-Edge Fade Captions)
            Grid titleBar = new Grid { Background = Brushes.Transparent, Margin = new Thickness(18, 0, 0, 0) };
            titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: Minimal Brand + Quiet Version Chip + Icon-Only GitHub Link
            StackPanel spTitleLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
            var brandMark = UIStyles.CreateBrandMarkIcon(20);
            brandMark.Margin = new Thickness(0, 0, 9, 0);
            TextBlock tbTitleBold = new TextBlock
            {
                Text = "iMShare",
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center
            };
            Border versionBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(8, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = AppUpdaterService.CurrentVersion,
                    Foreground = new SolidColorBrush(Color.FromRgb(160, 176, 204)),
                    FontSize = 10.5,
                    FontWeight = FontWeights.Medium
                }
            };
            Button btnGitHub = new Button
            {
                Content = UIStyles.CreateGitHubIcon(new SolidColorBrush(Color.FromRgb(185, 198, 222)), 14),
                Width = 26,
                Height = 26,
                Margin = new Thickness(6, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Open GitHub Repository",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(26, 255, 255, 255), Color.FromArgb(44, 255, 255, 255), Colors.White, 7)
            };
            btnGitHub.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo("https://github.com/iMAboud/iMShare-Beta") { UseShellExecute = true }); } catch { }
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(btnGitHub, true);
            spTitleLeft.Children.Add(brandMark);
            spTitleLeft.Children.Add(tbTitleBold);
            spTitleLeft.Children.Add(versionBadge);
            spTitleLeft.Children.Add(btnGitHub);
            titleBar.Children.Add(spTitleLeft);
            Grid.SetColumn(spTitleLeft, 0);

            // Center: Grouped Segmented Navigation Switcher (Download | Upload)
            Border navCapsule = new Border
            {
                Height = 36,
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(140, 12, 14, 20)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            StackPanel spNavTabs = new StackPanel { Orientation = Orientation.Horizontal };

            var spTabDl = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            spTabDl.Children.Add(UIStyles.CreateDownloadIcon(Brushes.White, 13.5));
            spTabDl.Children.Add(new TextBlock { Text = "Download", Margin = new Thickness(6, 0, 0, 0), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
            _tabDownload = new Button
            {
                Content = spTabDl,
                Height = 28,
                Padding = new Thickness(14, 0, 14, 0),
                Margin = new Thickness(0, 0, 2, 0),
                ToolTip = "Receive files"
            };
            _tabDownload.Click += (s, e) => { AppLogger.Log("Nav tab -> download"); SwitchMode("download"); };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_tabDownload, true);

            var spTabUp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            spTabUp.Children.Add(UIStyles.CreateUploadIcon(Brushes.White, 13.5));
            spTabUp.Children.Add(new TextBlock { Text = "Upload", Margin = new Thickness(6, 0, 0, 0), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
            _tabUpload = new Button
            {
                Content = spTabUp,
                Height = 28,
                Padding = new Thickness(14, 0, 14, 0),
                ToolTip = "Send files"
            };
            _tabUpload.Click += (s, e) => { AppLogger.Log("Nav tab -> upload"); SwitchMode("upload"); };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_tabUpload, true);

            spNavTabs.Children.Add(_tabDownload);
            spNavTabs.Children.Add(_tabUpload);
            navCapsule.Child = spNavTabs;
            titleBar.Children.Add(navCapsule);
            Grid.SetColumn(navCapsule, 1);

            // Right: Status + Conditional Update + Settings + Top-Edge Fade Caption Bars
            Grid gTitleRight = new Grid();
            gTitleRight.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gTitleRight.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel spTitleBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 6, 0)
            };

            _btnAppUpdate = new Button
            {
                Content = UIStyles.CreateUpdateRefreshIcon(new SolidColorBrush(Color.FromRgb(95, 240, 155)), 14),
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "Update Available",
                Visibility = Visibility.Collapsed,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(42, 34, 197, 94), Color.FromArgb(88, 34, 197, 94), Color.FromArgb(128, 34, 197, 94), Color.FromRgb(95, 240, 155), 14)
            };
            _btnAppUpdate.Click += (s, e) =>
            {
                if (_pendingAppUpdate == null) return;
                _btnAppUpdate.IsEnabled = false;
                _btnAppUpdate.ToolTip = "Updating to " + _pendingAppUpdate.Tag + "...";
                if (_lblTitleStatus != null) _lblTitleStatus.Text = "Updating...";
                AppUpdaterService.DownloadAndApplyUpdateAsync(
                    _pendingAppUpdate,
                    statusMsg => { Dispatcher.BeginInvoke(new Action(delegate { if (_lblTitleStatus != null) _lblTitleStatus.Text = statusMsg; })); },
                    pct => { Dispatcher.BeginInvoke(new Action(delegate { if (_lblTitleStatus != null) _lblTitleStatus.Text = string.Format("Updating {0}%", pct); if (_btnAppUpdate != null) _btnAppUpdate.ToolTip = string.Format("Updating ({0}%)...", pct); })); },
                    CleanupBeforeSelfUpdate,
                    errMsg =>
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (_btnAppUpdate != null)
                            {
                                _btnAppUpdate.IsEnabled = true;
                                _btnAppUpdate.ToolTip = "Update failed (" + errMsg + ") — click to retry " + _pendingAppUpdate.Tag;
                            }
                            if (_lblTitleStatus != null) _lblTitleStatus.Text = "Ready";
                        }));
                    }
                );
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_btnAppUpdate, true);

            _statusPillBorder = new Border
            {
                Height = 28,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                Padding = new Thickness(9, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel spStatusPill = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _statusDot = new Ellipse
            {
                Width = 7.5,
                Height = 7.5,
                Fill = new SolidColorBrush(Color.FromRgb(74, 222, 128)),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblTitleStatus = new TextBlock
            {
                Text = "Ready",
                Foreground = new SolidColorBrush(Color.FromRgb(226, 234, 248)),
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblStatusSignal = new TextBlock
            {
                Text = "ılı",
                Foreground = new SolidColorBrush(Color.FromArgb(180, 160, 175, 205)),
                FontSize = 11,
                Margin = new Thickness(6, 0, 0, 0),
                Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Center
            };
            spStatusPill.Children.Add(_statusDot);
            spStatusPill.Children.Add(_lblTitleStatus);
            spStatusPill.Children.Add(_lblStatusSignal);
            _statusPillBorder.Child = spStatusPill;

            _btnSettings = new Button
            {
                Content = UIStyles.CreateSettingsIcon(new SolidColorBrush(Color.FromRgb(215, 224, 240)), 15),
                Width = 30,
                Height = 28,
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Settings",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(28, 255, 255, 255), Color.FromArgb(46, 255, 255, 255), Colors.White, 7)
            };
            _btnSettings.Click += (s, e) =>
            {
                AppLogger.Log("Settings button clicked");
                OpenSettingsDialog();
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_btnSettings, true);

            _btnMin = new Button
            {
                Content = UIStyles.CreateMinIcon(Brushes.White, 11.5),
                Width = 34,
                Height = 28,
                ToolTip = "Minimize",
                Style = UIStyles.CreateFadeCaptionButtonStyle(
                    Color.FromArgb(220, 42, 118, 174),
                    Color.FromArgb(145, 37, 99, 175),
                    Color.FromArgb(200, 29, 78, 216),
                    new CornerRadius(0, 0, 0, 3),
                    new CornerRadius(6))
            };
            _btnMin.Click += (s, e) => { AppLogger.Log("Minimize button clicked"); WindowState = WindowState.Minimized; };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_btnMin, true);

            _btnMax = new Button
            {
                Content = UIStyles.CreateMaxIcon(Brushes.White, 11.5),
                Width = 34,
                Height = 28,
                ToolTip = "Maximize",
                Style = UIStyles.CreateFadeCaptionButtonStyle(
                    Color.FromArgb(220, 98, 76, 170),
                    Color.FromArgb(155, 110, 82, 200),
                    Color.FromArgb(210, 124, 58, 237),
                    new CornerRadius(0),
                    new CornerRadius(6))
            };
            _btnMax.Click += (s, e) => ToggleMaximize();
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_btnMax, true);

            _btnClose = new Button
            {
                Content = UIStyles.CreateCloseIcon(Brushes.White, 11.5),
                Width = 38,
                Height = 28,
                ToolTip = "Close",
                Style = UIStyles.CreateFadeCaptionButtonStyle(
                    Color.FromArgb(225, 162, 52, 72),
                    Color.FromRgb(196, 43, 40),
                    Color.FromRgb(165, 32, 30),
                    new CornerRadius(0, 0, 2, 0),
                    new CornerRadius(6, 10, 6, 6))
            };
            _btnClose.Click += (s, e) => { AppLogger.Log("Close button clicked"); Close(); };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_btnClose, true);

            spTitleBtns.Children.Add(_btnAppUpdate);
            spTitleBtns.Children.Add(_statusPillBorder);
            spTitleBtns.Children.Add(_btnSettings);

            StackPanel spCaptionCluster = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0)
            };
            spCaptionCluster.Children.Add(_btnMin);
            spCaptionCluster.Children.Add(_btnMax);
            spCaptionCluster.Children.Add(_btnClose);

            gTitleRight.Children.Add(spTitleBtns);
            Grid.SetColumn(spTitleBtns, 0);
            gTitleRight.Children.Add(spCaptionCluster);
            Grid.SetColumn(spCaptionCluster, 1);

            titleBar.Children.Add(gTitleRight);
            Grid.SetColumn(gTitleRight, 2);
            _mainGrid.Children.Add(titleBar);
            Grid.SetRow(titleBar, 0);

            _viewContainer = new Grid { Margin = new Thickness(18, 4, 18, 16) };

            BuildUploadWpfView();
            BuildDownloadWpfView();

            _viewContainer.Children.Add(_uploadGrid);
            _viewContainer.Children.Add(_downloadGrid);

            _mainGrid.Children.Add(_viewContainer);
            Grid.SetRow(_viewContainer, 1);

            rootLayerGrid.Children.Add(_mainGrid);
            _rootBorder.Child = rootLayerGrid;
            Content = _rootBorder;
        }

        private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_GETMINMAXINFO)
            {
                try
                {
                    var mmi = (NativeMethods.MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(NativeMethods.MINMAXINFO));
                    IntPtr monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                    if (monitor != IntPtr.Zero)
                    {
                        var mi = new NativeMethods.MONITORINFO();
                        mi.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
                        if (NativeMethods.GetMonitorInfo(monitor, ref mi))
                        {
                            NativeMethods.RECT rcWork = mi.rcWork;
                            NativeMethods.RECT rcMon = mi.rcMonitor;
                            mmi.ptMaxPosition.X = Math.Abs(rcWork.Left - rcMon.Left);
                            mmi.ptMaxPosition.Y = Math.Abs(rcWork.Top - rcMon.Top);
                            mmi.ptMaxSize.X = Math.Abs(rcWork.Right - rcWork.Left);
                            mmi.ptMaxSize.Y = Math.Abs(rcWork.Bottom - rcWork.Top);
                        }
                    }
                    Marshal.StructureToPtr(mmi, lParam, true);
                    handled = true;
                }
                catch { }
            }
            return IntPtr.Zero;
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

        private void OnWindowStateChanged()
        {
            if (_btnMax == null) return;
            if (WindowState == WindowState.Maximized)
            {
                _btnMax.Content = UIStyles.CreateRestoreIcon(Brushes.White, 11.5);
                _btnMax.ToolTip = "Restore";
                if (_mainGrid != null) _mainGrid.Margin = new Thickness(0);
            }
            else if (WindowState == WindowState.Normal)
            {
                _btnMax.Content = UIStyles.CreateMaxIcon(Brushes.White, 11.5);
                _btnMax.ToolTip = "Maximize";
                if (_mainGrid != null) _mainGrid.Margin = new Thickness(0);
            }
        }

        private void BuildUploadWpfView()
        {
            _uploadGrid = new Grid { Visibility = Visibility.Collapsed };

            Grid uploadMainGrid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
            uploadMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Minimal Grouped Top Bar
            uploadMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Offline Drop Options Bar (Hidden when OFF)
            uploadMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Active Transfer Card (Progressive: Collapsed when idle)
            uploadMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Queue Header (Collapsed when empty)
            uploadMainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Single Clean Drop/Queue Canvas

            // Minimal Grouped Action Strip: [Code + CopyIcon]   [Zip | Merge | Clear]
            Grid topActionBar = new Grid { Margin = new Thickness(0, 2, 0, 12) };
            topActionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topActionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topActionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: Quiet Share Code Capsule with ICON-ONLY Copy button (no extra text!)
            Border codeCapsule = new Border
            {
                Height = 32,
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel spCodeCapsule = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _lblUploadCodeText = new TextBlock
            {
                Text = _settingsService.Settings.code ?? "",
                Foreground = new SolidColorBrush(Color.FromRgb(125, 232, 255)),
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = Cursors.Hand,
                ToolTip = "Your code — click to copy"
            };
            _lblUploadCodeText.MouseLeftButtonDown += (s, e) => CopyUploadCodeQuick();

            _btnCopyUploadCode = new Button
            {
                Content = UIStyles.CreateCopyIcon(new SolidColorBrush(Color.FromRgb(220, 232, 248)), 14),
                Width = 26,
                Height = 26,
                ToolTip = "Copy Code",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(35, 0, 229, 255), Color.FromArgb(65, 0, 229, 255), Colors.White, 13)
            };
            _btnCopyUploadCode.Click += (s, e) => CopyUploadCodeQuick();
            spCodeCapsule.Children.Add(_lblUploadCodeText);
            spCodeCapsule.Children.Add(_btnCopyUploadCode);
            codeCapsule.Child = spCodeCapsule;

            _btnManageOfflineDrops = new Button
            {
                Content = "Drops (0)",
                Height = 32,
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(8, 0, 0, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "View and revoke your active offline uploads",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(28, 0, 210, 245), Color.FromArgb(58, 0, 210, 245), Color.FromArgb(90, 0, 210, 245), Color.FromRgb(145, 238, 255), 16)
            };
            _btnManageOfflineDrops.Click += (s, e) => OpenMyOfflineDropsModal();

            StackPanel spLeftCodeAndDrops = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            spLeftCodeAndDrops.Children.Add(codeCapsule);
            spLeftCodeAndDrops.Children.Add(_btnManageOfflineDrops);
            topActionBar.Children.Add(spLeftCodeAndDrops);
            Grid.SetColumn(spLeftCodeAndDrops, 0);

            _btnRetryUpload = new Button
            {
                Content = "↻ Retry",
                Height = 26,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                ToolTip = "Retry last failed upload",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(45, 250, 200, 80), Color.FromArgb(85, 250, 200, 80), Color.FromArgb(120, 250, 200, 80), Color.FromRgb(255, 225, 130), 13)
            };
            _btnRetryUpload.Click += (s, e) =>
            {
                if (_lastFailedUploadPaths.Count > 0)
                {
                    _btnRetryUpload.Visibility = Visibility.Collapsed;
                    AddPathsToUploadQueue(new List<string>(_lastFailedUploadPaths));
                }
            };
            topActionBar.Children.Add(_btnRetryUpload);
            Grid.SetColumn(_btnRetryUpload, 1);

            // Right: Single Grouped Utility Capsule ([Compress] [Merge] [Clear])
            Border toolsCapsule = new Border
            {
                Height = 32,
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(3),
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel spUploadActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _btnCompressToggle = new Button
            {
                Content = "Zip: OFF",
                Height = 25,
                Padding = new Thickness(10, 0, 10, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                ToolTip = "Compress files before sending"
            };
            _btnCompressToggle.Click += (s, e) => OnCompressToggleClick();
            UpdateCompressToggleVisual();
            spUploadActions.Children.Add(_btnCompressToggle);

            _btnOfflineToggle = new Button
            {
                Content = "Offline: OFF",
                Height = 25,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(3, 0, 0, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                ToolTip = "Offline Drop — upload now, shut down PC, friends download later"
            };
            _btnOfflineToggle.Click += (s, e) => OnOfflineToggleClick();
            spUploadActions.Children.Add(_btnOfflineToggle);

            _btnMergeUpload = new Button
            {
                Content = "Merge",
                Height = 25,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(3, 0, 0, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Visibility = Visibility.Collapsed,
                ToolTip = "Merge queued items into one batch",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 138, 92, 246), Color.FromArgb(85, 138, 92, 246), Color.FromArgb(125, 138, 92, 246), Color.FromRgb(215, 190, 255), 6)
            };
            _btnMergeUpload.Click += (s, e) => MergeAllQueueIntoOneTransfer();
            spUploadActions.Children.Add(_btnMergeUpload);

            _btnClearUpload = new Button
            {
                Content = UIStyles.CreateClearIcon(new SolidColorBrush(Color.FromRgb(235, 130, 130)), 14),
                Width = 26,
                Height = 25,
                Margin = new Thickness(3, 0, 0, 0),
                Visibility = Visibility.Collapsed,
                ToolTip = "Clear Upload",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 230, 70, 70), Color.FromArgb(110, 230, 70, 70), Color.FromArgb(160, 230, 70, 70), Colors.White, 6)
            };
            _btnClearUpload.Click += (s, e) => ClearUpload();
            spUploadActions.Children.Add(_btnClearUpload);

            toolsCapsule.Child = spUploadActions;
            topActionBar.Children.Add(toolsCapsule);
            Grid.SetColumn(toolsCapsule, 2);
            UpdateStatusPillTooltip();

            uploadMainGrid.Children.Add(topActionBar);
            Grid.SetRow(topActionBar, 0);

            // Progressive Offline Drop Options Bar (Hidden when Offline: OFF)
            _offlineOptionsBar = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(20, 0, 210, 245)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(46, 0, 210, 245)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 10),
                Visibility = Visibility.Collapsed
            };
            Grid gOfflineBar = new Grid();
            gOfflineBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gOfflineBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel spOffInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            spOffInfo.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = new SolidColorBrush(Color.FromRgb(0, 210, 245)),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            spOffInfo.Children.Add(new TextBlock
            {
                Text = "Offline Drop",
                Foreground = new SolidColorBrush(Color.FromRgb(220, 242, 255)),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            spOffInfo.Children.Add(new TextBlock
            {
                Text = "  •  Shut down PC after upload (Max 1 GiB)",
                Foreground = new SolidColorBrush(Color.FromRgb(140, 165, 195)),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            });
            gOfflineBar.Children.Add(spOffInfo);
            Grid.SetColumn(spOffInfo, 0);

            StackPanel spOffDropdowns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _btnOfflineExpiry = new Button
            {
                Content = "Expires: " + GetSafeOfflineExpiration() + " ▾",
                Height = 25,
                Padding = new Thickness(10, 0, 10, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                ToolTip = "Select how long the offline file stays available",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(26, 255, 255, 255), Color.FromArgb(48, 0, 210, 245), Color.FromArgb(75, 0, 210, 245), Color.FromRgb(225, 240, 255), 7)
            };
            _btnOfflineExpiry.Click += (s, e) => ShowOfflineExpiryMenu();
            spOffDropdowns.Children.Add(_btnOfflineExpiry);

            _btnOfflineDownloads = new Button
            {
                Content = "Downloads: " + GetSafeOfflineDownloads() + " ▾",
                Height = 25,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                ToolTip = "Select maximum number of downloads allowed",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(26, 255, 255, 255), Color.FromArgb(48, 0, 210, 245), Color.FromArgb(75, 0, 210, 245), Color.FromRgb(225, 240, 255), 7)
            };
            _btnOfflineDownloads.Click += (s, e) => ShowOfflineDownloadsMenu();
            spOffDropdowns.Children.Add(_btnOfflineDownloads);

            gOfflineBar.Children.Add(spOffDropdowns);
            Grid.SetColumn(spOffDropdowns, 1);
            _offlineOptionsBar.Child = gOfflineBar;
            uploadMainGrid.Children.Add(_offlineOptionsBar);
            Grid.SetRow(_offlineOptionsBar, 1);
            UpdateOfflineToggleVisual();

            // Progressive Active Transfer Card (Hidden until transferring or complete!)
            _activeUploadCard = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 0, 10),
                Visibility = Visibility.Collapsed
            };

            StackPanel spActive = new StackPanel();
            Grid gActiveTitles = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            gActiveTitles.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gActiveTitles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gActiveTitles.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gActiveTitles.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _borderUploadThumb = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(30, 0, 229, 255)),
                Margin = new Thickness(0, 0, 10, 0),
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
                Text = "",
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _lblUploadFileSize = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromRgb(105, 232, 175)),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };

            _btnCancelActiveUpload = new Button
            {
                Content = UIStyles.CreateCloseIcon(new SolidColorBrush(Color.FromRgb(235, 150, 150)), 10),
                Width = 24,
                Height = 24,
                Margin = new Thickness(8, 0, 0, 0),
                ToolTip = "Cancel active upload",
                VerticalAlignment = VerticalAlignment.Center,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(20, 255, 255, 255), Color.FromArgb(120, 230, 70, 70), Color.FromArgb(170, 230, 70, 70), Colors.White, 12)
            };
            _btnCancelActiveUpload.Click += (s, e) => ClearUpload();

            gActiveTitles.Children.Add(_borderUploadThumb);
            Grid.SetColumn(_borderUploadThumb, 0);
            gActiveTitles.Children.Add(_lblUploadFileName);
            Grid.SetColumn(_lblUploadFileName, 1);
            gActiveTitles.Children.Add(_lblUploadFileSize);
            Grid.SetColumn(_lblUploadFileSize, 2);
            gActiveTitles.Children.Add(_btnCancelActiveUpload);
            Grid.SetColumn(_btnCancelActiveUpload, 3);

            _pbUploadTrack = new Border
            {
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
                Height = 5,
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
                CornerRadius = new CornerRadius(3),
                Background = uploadFillGradient,
                Width = 0,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            _pbUploadTrack.Child = _pbUploadFill;

            Grid speedEtaGrid = new Grid();
            speedEtaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            speedEtaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            speedEtaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _lblUploadETA = new TextBlock { Text = "", Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 204)), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Left };
            _lblUploadPercent = new TextBlock { Text = "", Foreground = new SolidColorBrush(Color.FromRgb(125, 232, 255)), FontWeight = FontWeights.SemiBold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
            _lblUploadSpeed = new TextBlock { Text = "", Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 204)), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Right };

            speedEtaGrid.Children.Add(_lblUploadETA);
            Grid.SetColumn(_lblUploadETA, 0);
            speedEtaGrid.Children.Add(_lblUploadPercent);
            Grid.SetColumn(_lblUploadPercent, 1);
            speedEtaGrid.Children.Add(_lblUploadSpeed);
            Grid.SetColumn(_lblUploadSpeed, 2);

            _uploadSuccessCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(45, 52, 211, 153)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(95, 52, 211, 153)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 8, 0, 0),
                Visibility = Visibility.Collapsed,
                Opacity = 0,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _uploadSuccessScale = new ScaleTransform(1.0, 1.0);
            _uploadSuccessCard.RenderTransform = _uploadSuccessScale;

            StackPanel spUpSucc = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbUpSuccIcon = new TextBlock { Text = "✓  ", Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128)), FontWeight = FontWeights.Bold, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center };
            _lblUploadSuccessText = new TextBlock { Text = "Complete", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            spUpSucc.Children.Add(tbUpSuccIcon);
            spUpSucc.Children.Add(_lblUploadSuccessText);
            _uploadSuccessCard.Child = spUpSucc;

            spActive.Children.Add(gActiveTitles);
            spActive.Children.Add(_pbUploadTrack);
            spActive.Children.Add(speedEtaGrid);
            spActive.Children.Add(_uploadSuccessCard);
            _activeUploadCard.Child = spActive;

            uploadMainGrid.Children.Add(_activeUploadCard);
            Grid.SetRow(_activeUploadCard, 2);

            // Progressive Queue Header (Hidden when empty)
            _queueHeaderBar = new Border
            {
                Margin = new Thickness(4, 0, 4, 6),
                Visibility = Visibility.Collapsed
            };
            _lblQueueHeader = new TextBlock
            {
                Text = "Queued",
                Foreground = new SolidColorBrush(Color.FromRgb(178, 192, 216)),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            _queueHeaderBar.Child = _lblQueueHeader;
            uploadMainGrid.Children.Add(_queueHeaderBar);
            Grid.SetRow(_queueHeaderBar, 3);

            // Unified Minimalist Drop & Queue Surface (No double nested boxes!)
            SolidColorBrush dropBgNormal = new SolidColorBrush(Color.FromArgb(14, 255, 255, 255));
            SolidColorBrush dropBgHover = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
            _queueDropContainer = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = dropBgNormal,
                Padding = new Thickness(8),
                AllowDrop = true,
                Cursor = Cursors.Hand,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _queueDropScale = new ScaleTransform(1.0, 1.0);
            _queueDropContainer.RenderTransform = _queueDropScale;
            _queueDropContainer.DragEnter += Upload_DragEnter;
            _queueDropContainer.DragOver += Upload_DragOver;
            _queueDropContainer.DragLeave += Upload_DragLeave;
            _queueDropContainer.Drop += Upload_Drop;
            _queueDropContainer.MouseEnter += (s, e) => { _queueDropContainer.Background = dropBgHover; };
            _queueDropContainer.MouseLeave += (s, e) => { _queueDropContainer.Background = dropBgNormal; };
            _queueDropContainer.MouseLeftButtonUp += (s, e) =>
            {
                if (!IsClickedInsideButton(e.OriginalSource as DependencyObject, _queueDropContainer))
                {
                    OpenFilePickerForUpload();
                    e.Handled = true;
                }
            };

            var dropCm = new ContextMenu
            {
                Background = new SolidColorBrush(Color.FromArgb(248, 28, 30, 40)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4)
            };
            var miDropFiles = new MenuItem { Header = "Select Files...", Foreground = Brushes.White, FontSize = 12.5, Padding = new Thickness(10, 6, 10, 6) };
            miDropFiles.Click += (s, ev) => OpenFilePickerForUpload();
            var miDropFolder = new MenuItem { Header = "Select Folder...", Foreground = Brushes.White, FontSize = 12.5, Padding = new Thickness(10, 6, 10, 6) };
            miDropFolder.Click += (s, ev) => OpenFolderPickerForUpload();
            dropCm.Items.Add(miDropFiles);
            dropCm.Items.Add(miDropFolder);
            _queueDropContainer.ContextMenu = dropCm;

            Grid gQueueRoot = new Grid();

            // Subtle single gradient dashed outline (hidden automatically once items fill queue)
            var dashedBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(115, 0, 229, 255), 0.0),
                    new GradientStop(Color.FromArgb(115, 168, 85, 247), 1.0)
                },
                new Point(0, 0), new Point(1, 1));
            _queueDashedRect = new System.Windows.Shapes.Rectangle
            {
                RadiusX = 12,
                RadiusY = 12,
                Stroke = dashedBrush,
                StrokeThickness = 1.4,
                StrokeDashArray = new DoubleCollection { 5, 4 },
                IsHitTestVisible = false
            };
            gQueueRoot.Children.Add(_queueDashedRect);

            ScrollViewer svQueue = new ScrollViewer
            {
                Style = UIStyles.CreateModernScrollViewerStyle(),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(4)
            };
            _spUploadQueue = new StackPanel();
            svQueue.Content = _spUploadQueue;
            gQueueRoot.Children.Add(svQueue);

            _emptyDropHero = new Grid
            {
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel spHero = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            spHero.Children.Add(UIStyles.CreateUploadCloudHeroIcon(84));
            spHero.Children.Add(new TextBlock
            {
                Text = "Drop files or click to send",
                Foreground = Brushes.White,
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 0)
            });
            spHero.Children.Add(new TextBlock
            {
                Text = "Right-click for folder  •  Ctrl+V",
                Foreground = new SolidColorBrush(Color.FromRgb(145, 162, 190)),
                FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            });
            _emptyDropHero.Children.Add(spHero);
            gQueueRoot.Children.Add(_emptyDropHero);

            _queueDropContainer.Child = gQueueRoot;
            uploadMainGrid.Children.Add(_queueDropContainer);
            Grid.SetRow(_queueDropContainer, 4);

            _uploadGrid.Children.Add(uploadMainGrid);
            RefreshUploadQueueUI();
        }

        private void BuildDownloadWpfView()
        {
            _downloadGrid = new Grid { Visibility = Visibility.Visible };

            Grid hubMainGrid = new Grid();
            hubMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Compact Top Dest + Live Transfer Strip
            hubMainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Spatial Orbit Ring
            hubMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Progressive Progress + Recent Tray

            // --- ROW 0: COMPACT DESTINATION & LIVE SPEED BAR ---
            Grid dlTopStrip = new Grid { Margin = new Thickness(0, 2, 0, 0) };
            dlTopStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            dlTopStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dlTopStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border destPill = new Border
            {
                Height = 28,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255)),
                Padding = new Thickness(9, 0, 10, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel spDestRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var destIcon = UIStyles.CreateFolderIcon(new SolidColorBrush(Color.FromRgb(125, 215, 240)), 13);
            destIcon.Margin = new Thickness(0, 0, 6, 0);
            _lblDownloadDest = new TextBlock
            {
                Text = "Desktop",
                Foreground = new SolidColorBrush(Color.FromRgb(185, 200, 224)),
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            spDestRow.Children.Add(destIcon);
            spDestRow.Children.Add(_lblDownloadDest);
            destPill.Child = spDestRow;
            destPill.MouseLeftButtonDown += (s, e) =>
            {
                string destDir = ResolveActiveDownloadDirectory();
                OpenInExplorer(destDir, destDir);
            };
            dlTopStrip.Children.Add(destPill);
            Grid.SetColumn(destPill, 0);

            _spDownloadLiveInfo = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            _lblDownloadPercent = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromRgb(105, 232, 255)),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            _lblDownloadSpeed = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromRgb(190, 205, 225)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            _lblDownloadETA = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromRgb(160, 176, 200)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            _btnCancelDownload = new Button
            {
                Content = UIStyles.CreateCloseIcon(new SolidColorBrush(Color.FromRgb(235, 150, 150)), 9.5),
                Width = 22,
                Height = 22,
                Margin = new Thickness(8, 0, 0, 0),
                ToolTip = "Cancel download",
                VerticalAlignment = VerticalAlignment.Center,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(20, 255, 255, 255), Color.FromArgb(120, 230, 70, 70), Color.FromArgb(170, 230, 70, 70), Colors.White, 11)
            };
            _btnCancelDownload.Click += (s, e) => ClearDownload(false);

            _spDownloadLiveInfo.Children.Add(_lblDownloadPercent);
            _spDownloadLiveInfo.Children.Add(_lblDownloadSpeed);
            _spDownloadLiveInfo.Children.Add(_lblDownloadETA);
            _spDownloadLiveInfo.Children.Add(_btnCancelDownload);
            dlTopStrip.Children.Add(_spDownloadLiveInfo);
            Grid.SetColumn(_spDownloadLiveInfo, 2);

            StackPanel spDlTopCenter = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            _downloadSuccessCard = new Border
            {
                Height = 28,
                MaxWidth = 280,
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromArgb(48, 52, 211, 153)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 52, 211, 153)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 0, 11, 0),
                Margin = new Thickness(4, 0, 4, 0),
                Visibility = Visibility.Collapsed,
                Opacity = 0,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _downloadSuccessScale = new ScaleTransform(1.0, 1.0);
            _downloadSuccessCard.RenderTransform = _downloadSuccessScale;
            _downloadSuccessCard.MouseLeftButtonDown += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_lastDownloadedTargetPath))
                {
                    OpenInExplorer(_lastDownloadedTargetPath);
                    e.Handled = true;
                }
            };
            StackPanel spDlSucc = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            TextBlock tbDlSuccIcon = new TextBlock { Text = "✓  ", Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128)), FontWeight = FontWeights.Bold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            _lblDownloadSuccessText = new TextBlock { Text = "Complete", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            spDlSucc.Children.Add(tbDlSuccIcon);
            spDlSucc.Children.Add(_lblDownloadSuccessText);
            _downloadSuccessCard.Child = spDlSucc;

            _btnQuickSaveFriend = new Button
            {
                Content = "+ Friend",
                Height = 26,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(4, 0, 4, 0),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Visibility = Visibility.Collapsed,
                ToolTip = "Save sender code as friend",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 0, 210, 245), Color.FromArgb(80, 0, 210, 245), Color.FromArgb(120, 0, 210, 245), Color.FromRgb(140, 240, 255), 13)
            };
            _btnQuickSaveFriend.Click += (s, e) =>
            {
                string saveCode = _btnQuickSaveFriend.Tag as string;
                if (!string.IsNullOrEmpty(saveCode))
                {
                    _btnQuickSaveFriend.Visibility = Visibility.Collapsed;
                    OpenFriendModal(new FriendItem { download_code = saveCode });
                }
            };

            _btnRetryDownload = new Button
            {
                Content = "↻ Retry",
                Height = 26,
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(4, 0, 4, 0),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Visibility = Visibility.Collapsed,
                ToolTip = "Retry last failed receive",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(45, 250, 200, 80), Color.FromArgb(85, 250, 200, 80), Color.FromArgb(120, 250, 200, 80), Color.FromRgb(255, 225, 130), 13)
            };
            _btnRetryDownload.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_lastFailedDownloadCode))
                {
                    _btnRetryDownload.Visibility = Visibility.Collapsed;
                    StartDownloadWithCode(_lastFailedDownloadCode, false);
                }
            };

            _btnOfflineAvailable = new Button
            {
                Content = "📦 0 offline",
                Height = 26,
                Padding = new Thickness(11, 0, 11, 0),
                Margin = new Thickness(4, 0, 4, 0),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Visibility = Visibility.Collapsed,
                ToolTip = "Click to pick from friend's active offline uploads",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(35, 0, 210, 245), Color.FromArgb(75, 0, 210, 245), Color.FromArgb(115, 0, 210, 245), Color.FromRgb(150, 242, 255), 13)
            };
            _btnOfflineAvailable.Click += (s, e) => OpenOfflinePickerForPeer();

            spDlTopCenter.Children.Add(_downloadSuccessCard);
            spDlTopCenter.Children.Add(_btnQuickSaveFriend);
            spDlTopCenter.Children.Add(_btnRetryDownload);
            spDlTopCenter.Children.Add(_btnOfflineAvailable);
            dlTopStrip.Children.Add(spDlTopCenter);
            Grid.SetColumn(spDlTopCenter, 1);

            hubMainGrid.Children.Add(dlTopStrip);
            Grid.SetRow(dlTopStrip, 0);

            // --- ROW 1: ORBITAL WHEEL SECTION (Non-Overlapping Compact Center Hub) ---
            Grid orbitContainerGrid = new Grid();

            var orbitGlow = new Ellipse
            {
                Width = 300,
                Height = 300,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = new RadialGradientBrush(Color.FromArgb(30, 138, 92, 246), Colors.Transparent),
                Effect = new BlurEffect { Radius = 55 },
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

            StackPanel spCenterHub = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = true
            };

            TextBlock lblConnectPrompt = new TextBlock
            {
                Text = "Receive",
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 16.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };

            Border pillInputBorder = new Border
            {
                Width = 224,
                Height = 44,
                CornerRadius = new CornerRadius(22),
                Background = new SolidColorBrush(Color.FromArgb(225, 24, 27, 37)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 2, 5, 2)
            };

            Grid gPill = new Grid();
            gPill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gPill.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _lblDownloadPlaceholder = new TextBlock
            {
                Text = "Enter code...",
                Foreground = new SolidColorBrush(Color.FromArgb(120, 175, 190, 215)),
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Margin = new Thickness(2, 0, 0, 0)
            };

            _txtDownloadCode = new TextBox
            {
                Height = 32,
                FontSize = 13.5,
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
            };

            var btnGradient = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(138, 92, 246), 0.0),
                    new GradientStop(Color.FromRgb(0, 210, 245), 1.0)
                },
                new Point(0, 0), new Point(1, 1));

            _btnStartDownload = new Button
            {
                Content = UIStyles.CreateDownloadIcon(Brushes.White, 16),
                Width = 34,
                Height = 34,
                ToolTip = "Download",
                Style = UIStyles.CreateGradientButtonStyle(btnGradient, btnGradient, btnGradient, Colors.White, 17),
                Margin = new Thickness(4, 0, 0, 0)
            };
            _btnStartDownload.Click += (s, e) => StartDownload();

            gPill.Children.Add(_lblDownloadPlaceholder);
            Grid.SetColumn(_lblDownloadPlaceholder, 0);
            gPill.Children.Add(_txtDownloadCode);
            Grid.SetColumn(_txtDownloadCode, 0);
            gPill.Children.Add(_btnStartDownload);
            Grid.SetColumn(_btnStartDownload, 1);

            pillInputBorder.Child = gPill;
            spCenterHub.Children.Add(lblConnectPrompt);
            spCenterHub.Children.Add(pillInputBorder);
            UpdateDownloadDestLabel();

            orbitContainerGrid.Children.Add(spCenterHub);
            orbitContainerGrid.SizeChanged += (s, e) => UpdateOrbitLayout();

            hubMainGrid.Children.Add(orbitContainerGrid);
            Grid.SetRow(orbitContainerGrid, 1);

            // --- ROW 2: PROGRESSIVE PROGRESS & COLLAPSIBLE RECENT STRIP ---
            StackPanel spBottomTray = new StackPanel();

            _pbDownloadTrack = new Border
            {
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
                Height = 4,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ClipToBounds = true,
                Margin = new Thickness(4, 2, 4, 8),
                Visibility = Visibility.Collapsed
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
            spBottomTray.Children.Add(_pbDownloadTrack);

            _recentSectionBorder = new Border
            {
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 2, 0, 0)
            };
            Grid recentGrid = new Grid();
            recentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            recentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });

            Grid recentHeader = new Grid { Margin = new Thickness(2, 0, 2, 6) };
            recentHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            recentHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            recentHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel spRecentTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var recentClockIcon = UIStyles.CreateClockIcon(new SolidColorBrush(Color.FromRgb(165, 182, 210)), 14);
            recentClockIcon.Margin = new Thickness(0, 0, 7, 0);
            TextBlock lblRecentTitle = new TextBlock { Text = "Recent", Foreground = new SolidColorBrush(Color.FromRgb(210, 220, 236)), FontWeight = FontWeights.SemiBold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            spRecentTitle.Children.Add(recentClockIcon);
            spRecentTitle.Children.Add(lblRecentTitle);

            _btnClearHistory = new Button
            {
                Content = UIStyles.CreateClearIcon(new SolidColorBrush(Color.FromRgb(195, 208, 226)), 13),
                Width = 26,
                Height = 26,
                ToolTip = "Clear History",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(110, 239, 68, 68), Color.FromArgb(150, 239, 68, 68), Colors.White, 7)
            };
            _btnClearHistory.Click += (s, e) => ClearDownloadHistory();

            recentHeader.Children.Add(spRecentTitle);
            Grid.SetColumn(spRecentTitle, 0);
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

            _recentSectionBorder.Child = recentGrid;
            spBottomTray.Children.Add(_recentSectionBorder);

            hubMainGrid.Children.Add(spBottomTray);
            Grid.SetRow(spBottomTray, 2);

            _downloadGrid.Children.Add(hubMainGrid);
        }

        private bool IsSavedFriendCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code) || _settingsService == null || _settingsService.Settings == null || _settingsService.Settings.friends == null)
                return false;
            string norm = code.Trim();
            for (int i = 0; i < _settingsService.Settings.friends.Count; i++)
            {
                var f = _settingsService.Settings.friends[i];
                if (f != null && string.Equals((f.download_code ?? "").Trim(), norm, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void PlaySoftNotificationCue()
        {
            if (_settingsService == null || _settingsService.Settings == null || !_settingsService.Settings.play_notification_sound)
                return;
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
        }

        private static bool ShouldAutoZipBatch(List<string> paths)
        {
            if (paths == null || paths.Count == 0) return false;
            int fileCount = 0;
            var stack = new Stack<string>();
            for (int i = 0; i < paths.Count; i++)
            {
                string p = paths[i];
                if (File.Exists(p))
                {
                    fileCount++;
                    if (fileCount > 5) return true;
                }
                else if (Directory.Exists(p))
                {
                    stack.Push(p);
                }
            }
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                try
                {
                    foreach (var f in Directory.EnumerateFiles(dir))
                    {
                        fileCount++;
                        if (fileCount > 5) return true;
                    }
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                    {
                        stack.Push(sub);
                    }
                }
                catch { }
            }
            return false;
        }

        public void HandleForwardedCliLaunch(string startMode, string downloadTargetDir, List<string> files)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(downloadTargetDir) && Directory.Exists(downloadTargetDir))
                        {
                            _explicitDownloadDir = downloadTargetDir;
                            UpdateDownloadDestLabel();
                        }

                        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                        Activate();
                        Topmost = true;
                        Topmost = false;

                        if (files != null && files.Count > 0)
                        {
                            SwitchMode("upload");
                            AddPathsToUploadQueue(files);
                        }
                        else if (!string.IsNullOrEmpty(startMode))
                        {
                            SwitchMode(startMode);
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLogger.LogException("HandleForwardedCliLaunch", ex);
                    }
                }));
            }
            catch { }
        }

        public bool TryPasteFromClipboard()
        {
            if (_currentMode == "download")
            {
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        string clipText = (Clipboard.GetText() ?? "").Trim();
                        if (clipText.Length >= 6 && clipText.Length <= 512 && !clipText.Contains("\n") && !clipText.Contains("\r") && !clipText.Contains(" "))
                        {
                            if (_txtDownloadCode != null) _txtDownloadCode.Text = clipText;
                            SetDownloadStatus("Code pasted!", Color.FromRgb(0, 210, 245), "Press Enter to download", "📋", false);
                            ScheduleStatusReset(3);
                            return true;
                        }
                    }
                }
                catch { }
                return false;
            }

            if (_currentMode == "upload")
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
                            return true;
                        }
                    }

                    if (Clipboard.ContainsImage())
                    {
                        BitmapSource bmp = Clipboard.GetImage();
                        if (bmp != null)
                        {
                            string shotPath = Path.Combine(Path.GetTempPath(), "iMShare_Screenshot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                            using (var fs = File.Create(shotPath))
                            {
                                var encoder = new PngBitmapEncoder();
                                encoder.Frames.Add(BitmapFrame.Create(bmp));
                                encoder.Save(fs);
                            }
                            lock (_tempFilesToDelete) { _tempFilesToDelete.Add(shotPath); }
                            SetUploadStatus("Screenshot pasted!", Color.FromRgb(168, 85, 247));
                            AddPathsToUploadQueue(new List<string> { shotPath });
                            return true;
                        }
                    }

                    if (Clipboard.ContainsText())
                    {
                        string txt = Clipboard.GetText();
                        if (!string.IsNullOrWhiteSpace(txt))
                        {
                            string notePath = Path.Combine(Path.GetTempPath(), "iMShare_Snippet_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                            File.WriteAllText(notePath, txt, Encoding.UTF8);
                            lock (_tempFilesToDelete) { _tempFilesToDelete.Add(notePath); }
                            SetUploadStatus("Text snippet queued!", Color.FromRgb(168, 85, 247));
                            AddPathsToUploadQueue(new List<string> { notePath });
                            return true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.LogException("TryPasteFromClipboard", ex);
                }
            }
            return false;
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && e.Key == Key.Enter && _currentMode == "download")
            {
                StartDownload();
                e.Handled = true;
                return;
            }

            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && e.Key == Key.V)
            {
                if (Keyboard.FocusedElement is TextBoxBase || Keyboard.FocusedElement is PasswordBox) return;
                if (TryPasteFromClipboard())
                {
                    e.Handled = true;
                }
            }
        }

        public void SwitchMode(string mode)
        {
            _currentMode = string.Equals(mode, "upload", StringComparison.OrdinalIgnoreCase) ? "upload" : "download";
            var activeDlStyle = UIStyles.CreatePillButtonStyle(Color.FromArgb(52, 0, 180, 216), Color.FromArgb(72, 0, 180, 216), Color.FromArgb(95, 0, 180, 216), Colors.White, 14);
            var activeUpStyle = UIStyles.CreatePillButtonStyle(Color.FromArgb(55, 168, 85, 247), Color.FromArgb(78, 168, 85, 247), Color.FromArgb(100, 168, 85, 247), Colors.White, 14);
            var inactiveStyle = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(20, 255, 255, 255), Color.FromArgb(36, 255, 255, 255), Color.FromRgb(152, 168, 196), 14);

            if (_currentMode == "upload")
            {
                if (_downloadGrid != null) _downloadGrid.Visibility = Visibility.Collapsed;
                if (_uploadGrid != null) _uploadGrid.Visibility = Visibility.Visible;
                if (_tabUpload != null) _tabUpload.Style = activeUpStyle;
                if (_tabDownload != null) _tabDownload.Style = inactiveStyle;
                if (_lblUploadCodeText != null) _lblUploadCodeText.Text = _settingsService.Settings.code ?? "";

                RefreshUploadQueueUI();
                if (!_isUploadWorking && _uploadQueue.Count > 0)
                {
                    ProcessNextUpload();
                }
            }
            else
            {
                if (_uploadGrid != null) _uploadGrid.Visibility = Visibility.Collapsed;
                if (_downloadGrid != null) _downloadGrid.Visibility = Visibility.Visible;
                if (_tabDownload != null) _tabDownload.Style = activeDlStyle;
                if (_tabUpload != null) _tabUpload.Style = inactiveStyle;

                string saved = _settingsService.Settings.download_code ?? _settingsService.Settings.code;
                if (!string.IsNullOrEmpty(saved))
                {
                    if (_txtDownloadCode != null) _txtDownloadCode.Text = saved;
                    if (_lblDownloadPlaceholder != null) _lblDownloadPlaceholder.Visibility = Visibility.Collapsed;
                }

                UpdateDownloadDestLabel();
                LoadDownloadHistoryUI();
                LoadFriendsUI();
            }
        }

        #region Upload Logic
        private static bool IsClickedInsideButton(DependencyObject source, DependencyObject stopAt)
        {
            var cur = source;
            while (cur != null && cur != stopAt)
            {
                if (cur is System.Windows.Controls.Primitives.ButtonBase) return true;
                if (cur is Visual || cur is System.Windows.Media.Media3D.Visual3D)
                {
                    cur = VisualTreeHelper.GetParent(cur);
                }
                else
                {
                    cur = LogicalTreeHelper.GetParent(cur);
                }
            }
            return false;
        }

        private void OpenFilePickerForUpload()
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
            catch (Exception ex)
            {
                AppLogger.LogException("OpenFilePickerForUpload", ex);
            }
        }

        private void OpenFolderPickerForUpload()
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
            catch (Exception ex)
            {
                AppLogger.LogException("OpenFolderPickerForUpload", ex);
            }
        }

        private string ResolveActiveDownloadDirectory()
        {
            string chosen = null;
            if (!string.IsNullOrEmpty(_explicitDownloadDir))
            {
                chosen = _explicitDownloadDir.Trim().Trim('"');
            }
            else if (_settingsService.Settings.use_custom_download_dir && !string.IsNullOrEmpty(_settingsService.Settings.custom_download_dir))
            {
                chosen = _settingsService.Settings.custom_download_dir.Trim().Trim('"');
            }
            else
            {
                string cwd = "";
                try { cwd = Directory.GetCurrentDirectory(); } catch { }
                string baseTrimmed = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
                string sysTrimmed = "";
                try { sysTrimmed = Environment.SystemDirectory.TrimEnd('\\', '/'); } catch { }
                string cwdTrimmed = (cwd ?? "").TrimEnd('\\', '/');
                if (!string.IsNullOrEmpty(cwdTrimmed) && Directory.Exists(cwd) &&
                    !string.Equals(cwdTrimmed, baseTrimmed, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(cwdTrimmed, sysTrimmed, StringComparison.OrdinalIgnoreCase))
                {
                    chosen = cwd;
                }
                else
                {
                    chosen = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                }
            }

            if (!string.IsNullOrEmpty(chosen) && chosen.Length > 3)
            {
                chosen = chosen.TrimEnd('\\', '/');
            }
            return chosen;
        }

        private void UpdateDownloadDestLabel()
        {
            if (_lblDownloadDest == null) return;
            try
            {
                string dest = ResolveActiveDownloadDirectory();
                if (string.IsNullOrEmpty(dest))
                {
                    _lblDownloadDest.Text = "Default";
                    return;
                }
                string folderName = Path.GetFileName(dest.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(folderName)) folderName = dest;
                _lblDownloadDest.Text = folderName;
                _lblDownloadDest.ToolTip = "Saving to: " + dest + "\nClick to open folder";
            }
            catch { }
        }

        private static string FormatCrocOutArg(string dir)
        {
            string d = (dir ?? "").Trim().Trim('"');
            if (d.Length > 3) d = d.TrimEnd('\\', '/');
            if (d.Length == 3 && d[1] == ':' && d[2] == '\\') d = d + "\\";
            return d;
        }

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
                        FileSizeBytes = sz,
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
                        FileSizeBytes = totalSz,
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

        private void Root_DragEnter(object sender, DragEventArgs e)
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

        private void Root_DragOver(object sender, DragEventArgs e)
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

        private void Root_Drop(object sender, DragEventArgs e)
        {
            try
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files != null && files.Length > 0)
                    {
                        AppLogger.Log("Root_Drop: dropped " + files.Length + " item(s) in " + _currentMode + " view");
                        if (!string.Equals(_currentMode, "upload", StringComparison.OrdinalIgnoreCase))
                        {
                            SwitchMode("upload");
                        }
                        AddPathsToUploadQueue(files.ToList());
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogException("Root_Drop", ex);
            }
            e.Handled = true;
        }

        private void UpdateTaskbarProgress(bool active, int percent)
        {
            if (TaskbarItemInfo == null) return;
            try
            {
                if (!active || percent <= 0)
                {
                    TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
                    TaskbarItemInfo.ProgressValue = 0.0;
                }
                else
                {
                    TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Normal;
                    TaskbarItemInfo.ProgressValue = Math.Max(0.0, Math.Min(1.0, percent / 100.0));
                }
            }
            catch { }
        }

        private static void OpenInExplorer(string targetPath, string fallbackDir = null)
        {
            try
            {
                if (!string.IsNullOrEmpty(targetPath) && File.Exists(targetPath))
                {
                    Process.Start("explorer.exe", "/select,\"" + targetPath + "\"");
                }
                else if (!string.IsNullOrEmpty(targetPath) && Directory.Exists(targetPath))
                {
                    Process.Start("explorer.exe", "\"" + targetPath + "\"");
                }
                else if (!string.IsNullOrEmpty(fallbackDir) && Directory.Exists(fallbackDir))
                {
                    Process.Start("explorer.exe", "\"" + fallbackDir + "\"");
                }
            }
            catch { }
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

            bool hasQueue = _uploadQueue.Count > 0;
            bool hasAnyWork = _isUploadWorking || hasQueue;

            if (_lblQueueHeader != null)
            {
                long totalQueuedBytes = 0;
                for (int qi = 0; qi < _uploadQueue.Count; qi++) totalQueuedBytes += _uploadQueue[qi].FileSizeBytes;
                _lblQueueHeader.Text = hasQueue
                    ? ("Queued  •  " + _uploadQueue.Count + "  •  " + SettingsService.FormatFileSize(totalQueuedBytes))
                    : "Queued";
            }
            if (_queueHeaderBar != null)
            {
                _queueHeaderBar.Visibility = hasQueue ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_btnMergeUpload != null)
            {
                bool canMerge = _uploadQueue.Count >= 2 || (_isUploadWorking && _uploadQueue.Count >= 1);
                _btnMergeUpload.Visibility = canMerge ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_btnClearUpload != null)
            {
                _btnClearUpload.Visibility = hasAnyWork ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_queueDashedRect != null)
            {
                _queueDashedRect.Visibility = hasQueue ? Visibility.Collapsed : Visibility.Visible;
            }

            _spUploadQueue.Children.Clear();

            if (!hasQueue)
            {
                if (_emptyDropHero != null) _emptyDropHero.Visibility = Visibility.Visible;
                return;
            }
            if (_emptyDropHero != null) _emptyDropHero.Visibility = Visibility.Collapsed;

            for (int i = 0; i < _uploadQueue.Count; i++)
            {
                int itemIndex = i;
                var item = _uploadQueue[i];

                Border card = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                    Height = 48,
                    Margin = new Thickness(0, 0, 0, 6),
                    Padding = new Thickness(10, 0, 10, 0)
                };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border iconHolder = new Border
                {
                    Width = 26,
                    Height = 26,
                    CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush(Color.FromArgb(35, 0, 180, 216)),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                };

                Image img = new Image { Width = 17, Height = 17, Source = item.IconSource };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                if (img.Source != null) iconHolder.Child = img;
                else
                {
                    iconHolder.Child = new TextBlock
                    {
                        Text = "📦",
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }

                TextBlock tb = new TextBlock
                {
                    Text = item.DisplayName + " (" + item.FileSizeText + ")",
                    Foreground = new SolidColorBrush(Color.FromArgb(235, 238, 242, 252)),
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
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
                    FileSizeBytes = totalSz,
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
            if (_btnRetryUpload != null) _btnRetryUpload.Visibility = Visibility.Collapsed;
            if (_btnCancelActiveUpload != null) _btnCancelActiveUpload.Visibility = Visibility.Visible;
            if (_activeUploadCard != null) _activeUploadCard.Visibility = Visibility.Visible;
            if (_btnClearUpload != null) _btnClearUpload.Visibility = Visibility.Visible;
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
            _btnCompressToggle.Content = enabled ? "Zip: ON" : "Zip: OFF";
            if (enabled)
            {
                _btnCompressToggle.Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(65, 168, 85, 247), Color.FromArgb(105, 168, 85, 247), Color.FromArgb(145, 168, 85, 247), Colors.White, 6);
            }
            else
            {
                _btnCompressToggle.Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(24, 255, 255, 255), Color.FromArgb(42, 255, 255, 255), Color.FromRgb(185, 198, 222), 6);
            }
        }

        private string GetSafeOfflineExpiration()
        {
            string val = (_settingsService != null && _settingsService.Settings != null) ? _settingsService.Settings.offline_store_expiration : null;
            if (string.IsNullOrEmpty(val)) return "30d";
            return val.Trim();
        }

        private int GetSafeOfflineDownloads()
        {
            int val = (_settingsService != null && _settingsService.Settings != null) ? _settingsService.Settings.offline_store_downloads : 0;
            if (val <= 0 || val > 1000) return 1000;
            return val;
        }

        private void UpdateOfflineToggleVisual()
        {
            bool enabled = _settingsService != null && _settingsService.Settings != null && _settingsService.Settings.offline_store_enabled;
            if (_btnOfflineToggle != null)
            {
                _btnOfflineToggle.Content = enabled ? "Offline: ON" : "Offline: OFF";
                if (enabled)
                {
                    _btnOfflineToggle.Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(65, 0, 210, 245), Color.FromArgb(105, 0, 210, 245), Color.FromArgb(145, 0, 210, 245), Colors.White, 6);
                }
                else
                {
                    _btnOfflineToggle.Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(24, 255, 255, 255), Color.FromArgb(42, 255, 255, 255), Color.FromRgb(185, 198, 222), 6);
                }
            }
            if (_offlineOptionsBar != null)
            {
                _offlineOptionsBar.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_btnOfflineExpiry != null)
            {
                _btnOfflineExpiry.Content = "Expires: " + GetSafeOfflineExpiration() + " ▾";
            }
            if (_btnOfflineDownloads != null)
            {
                _btnOfflineDownloads.Content = "Downloads: " + GetSafeOfflineDownloads() + " ▾";
            }
        }

        private void OnOfflineToggleClick()
        {
            if (_settingsService == null || _settingsService.Settings == null) return;
            _settingsService.Settings.offline_store_enabled = !_settingsService.Settings.offline_store_enabled;
            if (string.IsNullOrEmpty(_settingsService.Settings.offline_store_expiration)) _settingsService.Settings.offline_store_expiration = "30d";
            if (_settingsService.Settings.offline_store_downloads <= 0 || _settingsService.Settings.offline_store_downloads > 1000) _settingsService.Settings.offline_store_downloads = 1000;
            _settingsService.SaveSettings();
            UpdateOfflineToggleVisual();
        }

        private ContextMenu CreateDarkDropdownMenu()
        {
            var menu = new ContextMenu
            {
                Background = new SolidColorBrush(Color.FromRgb(24, 30, 44)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 0, 210, 245)),
                BorderThickness = new Thickness(1),
                Foreground = Brushes.White,
                Padding = new Thickness(4),
                FontFamily = UIStyles.GetModernFontFamily()
            };
            try
            {
                var template = System.Windows.Markup.XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContextMenu'>" +
                    "<Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='10' Padding='4'>" +
                    "<StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>" +
                    "</Border></ControlTemplate>") as ControlTemplate;
                if (template != null) menu.Template = template;
            }
            catch { }
            return menu;
        }

        private MenuItem CreateDarkMenuItem(string label, bool isSelected, RoutedEventHandler onClick)
        {
            var item = new MenuItem
            {
                Header = (isSelected ? "✓  " : "    ") + label,
                Foreground = isSelected ? new SolidColorBrush(Color.FromRgb(125, 232, 255)) : new SolidColorBrush(Color.FromRgb(225, 234, 248)),
                Background = Brushes.Transparent,
                FontSize = 12,
                FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal,
                Padding = new Thickness(10, 6, 14, 6),
                Cursor = Cursors.Hand
            };
            try
            {
                var itemTpl = System.Windows.Markup.XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='MenuItem'>" +
                    "<Border x:Name='bd' Background='Transparent' CornerRadius='6' Padding='{TemplateBinding Padding}'>" +
                    "<ContentPresenter ContentSource='Header' VerticalAlignment='Center'/>" +
                    "</Border>" +
                    "<ControlTemplate.Triggers>" +
                    "<Trigger Property='IsHighlighted' Value='True'><Setter TargetName='bd' Property='Background' Value='#2600D2F5'/></Trigger>" +
                    "</ControlTemplate.Triggers></ControlTemplate>") as ControlTemplate;
                if (itemTpl != null) item.Template = itemTpl;
            }
            catch { }
            item.Click += onClick;
            return item;
        }

        private void ShowOfflineExpiryMenu()
        {
            if (_btnOfflineExpiry == null) return;
            var menu = CreateDarkDropdownMenu();
            string cur = GetSafeOfflineExpiration();
            string[] values = { "30d", "7d", "3d", "1d", "12h", "1h" };
            string[] labels = { "30 days (Max)", "7 days", "3 days", "24 hours", "12 hours", "1 hour" };
            for (int i = 0; i < values.Length; i++)
            {
                string v = values[i];
                menu.Items.Add(CreateDarkMenuItem(labels[i], string.Equals(cur, v, StringComparison.OrdinalIgnoreCase), (s, e) =>
                {
                    if (_settingsService != null && _settingsService.Settings != null)
                    {
                        _settingsService.Settings.offline_store_expiration = v;
                        _settingsService.SaveSettings();
                        UpdateOfflineToggleVisual();
                    }
                }));
            }
            menu.PlacementTarget = _btnOfflineExpiry;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void ShowOfflineDownloadsMenu()
        {
            if (_btnOfflineDownloads == null) return;
            var menu = CreateDarkDropdownMenu();
            int cur = GetSafeOfflineDownloads();
            int[] values = { 1000, 100, 10, 5, 1 };
            string[] labels = { "1000 downloads (Max)", "100 downloads", "10 downloads", "5 downloads", "1 download" };
            for (int i = 0; i < values.Length; i++)
            {
                int v = values[i];
                menu.Items.Add(CreateDarkMenuItem(labels[i], cur == v, (s, e) =>
                {
                    if (_settingsService != null && _settingsService.Settings != null)
                    {
                        _settingsService.Settings.offline_store_downloads = v;
                        _settingsService.SaveSettings();
                        UpdateOfflineToggleVisual();
                    }
                }));
            }
            menu.PlacementTarget = _btnOfflineDownloads;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void RefreshMyOfflineDropsCountAsync()
        {
            string myCode = (_settingsService != null && _settingsService.Settings != null) ? _settingsService.Settings.code : null;
            if (string.IsNullOrEmpty(myCode)) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                long nowSec;
                var drops = OfflineDropService.ListDropsSync(myCode, out nowSec);
                int count = drops != null ? drops.Count : 0;
                try
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_btnManageOfflineDrops != null)
                        {
                            _btnManageOfflineDrops.Content = "Drops (" + count + ")";
                            _btnManageOfflineDrops.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
                        }
                    }));
                }
                catch { }
            });
        }

        private void OpenMyOfflineDropsModal()
        {
            string myCode = (_settingsService != null && _settingsService.Settings != null) ? _settingsService.Settings.code : null;
            if (string.IsNullOrEmpty(myCode)) return;
            string crocBin = CrocInstallerService.FindCrocBinary();
            var dlg = new OfflineDropsDialog(myCode, crocBin, delegate { RefreshMyOfflineDropsCountAsync(); }) { Owner = this };
            dlg.ShowDialog();
            RefreshMyOfflineDropsCountAsync();
        }

        private void OpenOfflinePickerForPeer()
        {
            if (_lastPeerOfflineDrops == null || _lastPeerOfflineDrops.Count == 0) return;
            var dlg = new OfflinePickerDialog(_lastPeerOfflineCode ?? "", _lastPeerOfflineDrops, _lastPeerOfflineNowSec) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.SelectedDrops != null && dlg.SelectedDrops.Count > 0)
            {
                StartOfflineBatchDownload(dlg.SelectedDrops);
            }
        }

        private void StartOfflineBatchDownload(List<OfflineDropItem> drops)
        {
            if (drops == null || drops.Count == 0) return;
            _offlineBatchQueue.Clear();
            foreach (var d in drops)
            {
                if (d != null) _offlineBatchQueue.Enqueue(d);
            }
            StartNextQueuedOfflineDownload();
        }

        private void StartNextQueuedOfflineDownload()
        {
            if (_offlineBatchQueue.Count == 0) return;
            var next = _offlineBatchQueue.Dequeue();
            if (next == null) return;
            string tok = !string.IsNullOrEmpty(next.store_token) ? next.store_token : next.share_url;
            if (string.IsNullOrEmpty(tok))
            {
                StartNextQueuedOfflineDownload();
                return;
            }
            _activeOfflineDropId = next.drop_id;
            if (_txtDownloadCode != null && !string.IsNullOrEmpty(_lastPeerOfflineCode))
            {
                _txtDownloadCode.Text = _lastPeerOfflineCode;
            }
            StartDownloadWithCode(tok, false, next.drop_id, next.file_name);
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
            bool manualZip = _settingsService != null && _settingsService.Settings != null && _settingsService.Settings.compress_before_upload;
            bool offlineAutoZip = _settingsService != null && _settingsService.Settings != null && _settingsService.Settings.offline_store_enabled && rawPaths != null && (rawPaths.Count > 100 || rawPaths.Any(p => Directory.Exists(p)));
            bool smartAutoZip = !manualZip && _settingsService != null && _settingsService.Settings != null && _settingsService.Settings.auto_zip_large_batches && ShouldAutoZipBatch(rawPaths);
            if (skipCompression || (!manualZip && !smartAutoZip && !offlineAutoZip))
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
            SetUploadStatus(smartAutoZip ? "Smart-zipping batch..." : "Compressing... 0%", Color.FromRgb(168, 85, 247));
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
                int savedPct = totalBytes > 0 ? (int)Math.Round(((totalBytes - zippedBytes) * 100.0) / totalBytes) : 0;
                string savingsBadge = savedPct >= 1
                    ? string.Format("{0} -> {1} (-{2}%)", SettingsService.FormatFileSize(totalBytes), SettingsService.FormatFileSize(zippedBytes), savedPct)
                    : SettingsService.FormatFileSize(zippedBytes);
                string zippedSizeText = "(" + savingsBadge + ")";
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
                        if (_lblUploadSpeed != null) _lblUploadSpeed.Text = savingsBadge;
                        SetUploadProgress(100);
                        SetUploadStatus("Compressed (" + savingsBadge + ") — uploading...", Color.FromRgb(74, 222, 128));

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

            if (sig.type == "hello" || sig.type == "relay_update")
            {
                _peerDownloadSenderOnline = true;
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

        private static string BuildCrocArguments(RelayStrategy strategy, bool isSender, string code, List<string> paths, string targetDownloadDir, bool stripModernFlags, bool disableCrocCompression, bool renameIfExists = false)
        {
            var sb = new StringBuilder();
            string conflictFlag = (!isSender && renameIfExists && !stripModernFlags) ? "--rename " : "--overwrite ";
            sb.Append("--yes --ignore-stdin " + conflictFlag);
            if (!stripModernFlags)
            {
                sb.Append("--no-update-check ");
                sb.Append("--disable-clipboard ");
                if (isSender && disableCrocCompression)
                {
                    sb.Append("--no-compress ");
                }
            }

            if (!isSender && !string.IsNullOrEmpty(targetDownloadDir))
            {
                sb.Append("--out \"" + FormatCrocOutArg(targetDownloadDir) + "\" ");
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
                _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                {
                    type = "hello",
                    role = "sender",
                    crocVersion = CrocInstallerService.GetInstalledCrocVersion(),
                    relay = ""
                });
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
                bool offlineMode = _settingsService != null && _settingsService.Settings != null && _settingsService.Settings.offline_store_enabled;
                string offlineShareLink = null;
                int offlineDownloads = offlineMode ? GetSafeOfflineDownloads() : 1;
                string offlineExpiry = offlineMode ? GetSafeOfflineExpiration() : "2h";

                while (globalRetry < maxGlobalRetries && !_isUploadCancelled && mySessionId == _uploadSessionId && !transferSuccess)
                {
                    bool anyPort9009;
                    var strategies = offlineMode
                        ? new List<RelayStrategy>
                        {
                            new RelayStrategy("Offline Drop (HTTPS)", null)
                            {
                                UseStoreMode = true,
                                ClearProxyEnv = true
                            }
                        }
                        : CrocProcessManager.BuildTransferStrategies(_settingsService.Settings, true, null, out anyPort9009);
                    if (!offlineMode) trace.MarkRelayProbed(CrocProcessManager.GetRelayRttSnapshotJson());

                    if (!offlineMode && _peerUploadNeedsHttps)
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

                                var storeArgs = new StringBuilder(string.Format(
                                    "--yes --ignore-stdin --no-update-check send --store --store-downloads {0} --store-expiration {1} ",
                                    offlineDownloads,
                                    offlineExpiry));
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
                                string capturedUrl = null;
                                string capturedRevokeId = null;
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
                                        else if (plain.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && plain.IndexOf("/s/", StringComparison.OrdinalIgnoreCase) >= 0 && !plain.Contains(" "))
                                        {
                                            capturedUrl = plain;
                                        }
                                        else if (plain.IndexOf("--revoke", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            var mRev = Regex.Match(plain, @"--revoke\s+([^\s""']+)");
                                            if (mRev.Success) capturedRevokeId = mRev.Groups[1].Value;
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

                                    if (proc.ExitCode == 0 && (!string.IsNullOrEmpty(capturedToken) || !string.IsNullOrEmpty(capturedUrl)))
                                    {
                                        string shareVal = !string.IsNullOrEmpty(capturedToken) ? capturedToken : capturedUrl;
                                        _activeUploadStoreToken = shareVal;
                                        offlineShareLink = !string.IsNullOrEmpty(capturedUrl) ? capturedUrl : capturedToken;
                                        lock (_lastStoreTokens) { _lastStoreTokens[code] = shareVal; }
                                        AppendUploadLog("\n[Offline Drop Link]: " + offlineShareLink + "\n");
                                        if (!string.IsNullOrEmpty(capturedToken)) AppendUploadLog("[Offline Drop Token]: " + capturedToken + "\n");
                                        if (string.IsNullOrEmpty(capturedRevokeId) && !string.IsNullOrEmpty(capturedUrl))
                                        {
                                            capturedRevokeId = OfflineDropService.ExtractRevokeIdFromUrl(capturedUrl);
                                        }
                                        if (offlineMode)
                                        {
                                            long totalDropBytes = 0;
                                            foreach (var rf in regularFiles)
                                            {
                                                try { if (File.Exists(rf)) totalDropBytes += new FileInfo(rf).Length; } catch { }
                                            }
                                            string dropDisplayName = regularFiles.Count == 1
                                                ? Path.GetFileName(regularFiles[0])
                                                : (regularFiles.Count + " files");
                                            long nowEpoch = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                                            long expEpoch = nowEpoch + OfflineDropService.ParseDurationSeconds(offlineExpiry);
                                            string dropId = !string.IsNullOrEmpty(capturedRevokeId) ? capturedRevokeId : Guid.NewGuid().ToString("N");
                                            OfflineDropService.PublishDropAsync(code, new OfflineDropItem
                                            {
                                                drop_id = dropId,
                                                file_name = dropDisplayName,
                                                file_size_bytes = totalDropBytes,
                                                share_url = offlineShareLink,
                                                store_token = capturedToken ?? "",
                                                revoke_id = capturedRevokeId ?? "",
                                                max_downloads = offlineDownloads,
                                                expires_at_sec = expEpoch
                                            }, delegate { RefreshMyOfflineDropsCountAsync(); });
                                        }
                                        if (!offlineMode && _uploadSignalService != null)
                                        {
                                            _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                                            {
                                                type = "store_token",
                                                role = "sender",
                                                crocVersion = CrocInstallerService.GetInstalledCrocVersion(),
                                                storeToken = shareVal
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

                            string argsStr = BuildCrocArguments(strategy, true, code, paths, null, stripModern, disableCrocCompression, false);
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

                if (_uploadSignalService != null)
                {
                    _uploadSignalService.SendSignalAsync(new TransferSignalMessage
                    {
                        type = "bye",
                        role = "sender"
                    });
                }

                double upSec = Math.Max(0.1, trace.ElapsedMs / 1000.0);
                string upElapsedLabel = upSec >= 60.0
                    ? string.Format("{0:F0}m {1:F0}s", Math.Floor(upSec / 60.0), upSec % 60.0)
                    : string.Format("{0:F1}s", upSec);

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
                            string succSize = (_currentActiveUploadItem != null && !string.IsNullOrEmpty(_currentActiveUploadItem.FileSizeText)) ? _currentActiveUploadItem.FileSizeText : "";
                            var origUploadCopy = new List<string>(_originalActiveUploadPaths);
                            _currentActiveUploadItem = null;
                            _activeUploadPaths.Clear();
                            _originalActiveUploadPaths.Clear();
                            _dotTimer.Stop();
                            UpdateTaskbarProgress(false, 0);
                            if (_btnCancelActiveUpload != null) _btnCancelActiveUpload.Visibility = Visibility.Collapsed;

                            if (transferSuccess)
                            {
                                _lastFailedUploadPaths.Clear();
                                if (_btnRetryUpload != null) _btnRetryUpload.Visibility = Visibility.Collapsed;
                                SetUploadProgress(100);
                                bool isOfflineSuccess = offlineMode && !string.IsNullOrEmpty(offlineShareLink);
                                if (isOfflineSuccess)
                                {
                                    try { Clipboard.SetText(offlineShareLink); } catch { }
                                }
                                SetUploadStatus(isOfflineSuccess ? "Offline link copied!" : "Complete!", Color.FromRgb(74, 222, 128));
                                PlaySoftNotificationCue();
                                TriggerSuccessAnimation(
                                    _uploadSuccessCard,
                                    _uploadSuccessScale,
                                    (isOfflineSuccess ? "Offline link copied • " : "Sent " + succName + " • ") + upElapsedLabel,
                                    _lblUploadSuccessText,
                                    delegate
                                    {
                                        if (!_isUploadWorking && _uploadQueue.Count == 0 && _activeUploadCard != null)
                                        {
                                            _activeUploadCard.Visibility = Visibility.Collapsed;
                                        }
                                    });
                                if (_settingsService.Settings.show_toast_notifications)
                                {
                                    bool dupSize = !string.IsNullOrEmpty(succSize) && !string.IsNullOrEmpty(succName) && succName.Contains(succSize);
                                    string upToastDetail = isOfflineSuccess
                                        ? "Offline link copied • " + upElapsedLabel
                                        : ((!dupSize && !string.IsNullOrEmpty(succSize)) ? (succSize + " • " + upElapsedLabel) : upElapsedLabel);
                                    ShowDesktopToast(false, succName, upToastDetail, null);
                                }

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
                                if (_uploadQueue.Count == 0 && _activeUploadCard != null) _activeUploadCard.Visibility = Visibility.Collapsed;
                            }
                            else
                            {
                                _lastFailedUploadPaths.Clear();
                                _lastFailedUploadPaths.AddRange(origUploadCopy);
                                if (_btnRetryUpload != null && _lastFailedUploadPaths.Count > 0) _btnRetryUpload.Visibility = Visibility.Visible;
                                SetUploadStatus("Failed after retries.", Color.FromRgb(255, 107, 107));
                                if (_uploadQueue.Count == 0 && _activeUploadCard != null) _activeUploadCard.Visibility = Visibility.Collapsed;
                            }

                            if (_settingsService.Settings.active_transfer != null)
                            {
                                _settingsService.Settings.active_transfer.status = transferSuccess ? "completed" : (_isUploadCancelled ? "cancelled" : "failed");
                                _settingsService.SaveSettings();
                            }

                            RefreshUploadQueueUI();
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
            UpdateTaskbarProgress((_isUploadWorking || _isCompressingUpload || _uploadTransferActive) && _uploadPercent > 0 && _uploadPercent < 100, _uploadPercent);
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

                if (_uploadSignalService != null)
                {
                    _uploadSignalService.SendSignalAsync(new TransferSignalMessage { type = "bye", role = "sender" });
                }

                _lblUploadFileName.Text = "";
                _lblUploadFileSize.Text = "";
                UpdateUploadPreview(null, false);
                SetUploadProgress(0);
                UpdateTaskbarProgress(false, 0);
                _lblUploadSpeed.Text = "";
                _lblUploadETA.Text = "";
                _isUploadWorking = false;
                if (_btnRetryUpload != null) _btnRetryUpload.Visibility = Visibility.Collapsed;
                if (_btnCancelActiveUpload != null) _btnCancelActiveUpload.Visibility = Visibility.Collapsed;
                if (_activeUploadCard != null && _uploadQueue.Count == 0) _activeUploadCard.Visibility = Visibility.Collapsed;
                RefreshUploadQueueUI();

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

        private void ShowDesktopToast(bool isDownload, string itemName, string detailsText, string openTargetPath)
        {
            if (_settingsService != null && !_settingsService.Settings.show_toast_notifications) return;
            try
            {
                if (!Dispatcher.CheckAccess())
                {
                    Dispatcher.BeginInvoke(new Action(delegate { ShowDesktopToast(isDownload, itemName, detailsText, openTargetPath); }));
                    return;
                }
                TransferToastWindow.ShowToast(this, isDownload, itemName, detailsText, openTargetPath);
            }
            catch (Exception ex)
            {
                AppLogger.LogException("ShowDesktopToast", ex);
            }
        }

        private void TriggerSuccessAnimation(Border card, ScaleTransform scale, string message, TextBlock label = null, Action onFadeOutComplete = null)
        {
            if (card == null) return;
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(delegate { TriggerSuccessAnimation(card, scale, message, label, onFadeOutComplete); })); } catch { }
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

            // Auto-fade timer after 4.8 seconds
            var fadeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(4800) };
            fadeTimer.Tick += (s, e) =>
            {
                fadeTimer.Stop();
                var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(450));
                fadeOut.Completed += (s2, e2) =>
                {
                    card.Visibility = Visibility.Collapsed;
                    if (onFadeOutComplete != null)
                    {
                        try { onFadeOutComplete(); } catch { }
                    }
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
                if (_lblStatusSignal != null) _lblStatusSignal.Visibility = Visibility.Visible;
                if (!_dotTimer.IsEnabled) _dotTimer.Start();
            }
            else
            {
                _dotTimer.Stop();
                if (_lblStatusSignal != null)
                {
                    _lblStatusSignal.Text = "ılı";
                    _lblStatusSignal.Visibility = Visibility.Collapsed;
                }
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
            _offlineBatchQueue.Clear();
            string code = _txtDownloadCode != null ? _txtDownloadCode.Text.Trim() : "";
            StartDownloadWithCode(code, false, null, null);
        }

        private void StartDownloadWithCode(string code, bool isHotRestart, string knownOfflineDropId = null, string knownOfflineName = null)
        {
            try
            {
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

                bool isDirectStoreToken = code.StartsWith("croc-store-v1", StringComparison.OrdinalIgnoreCase)
                    || (code.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && code.IndexOf("/s/", StringComparison.OrdinalIgnoreCase) >= 0);

                if (_downloadSignalService != null && !isDirectStoreToken)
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
                    _peerDownloadSenderOnline = false;
                    _peerDownloadStoreToken = isDirectStoreToken ? code : null;
                    _activeOfflineDropId = knownOfflineDropId;
                }
                else if (isDirectStoreToken)
                {
                    _peerDownloadStoreToken = code;
                }
                if (!isDirectStoreToken && !isHotRestart && _btnOfflineAvailable != null)
                {
                    _btnOfflineAvailable.Visibility = Visibility.Collapsed;
                }
                _isDownloadWorking = true;
                if (!isDirectStoreToken)
                {
                    _settingsService.Settings.download_code = code;
                    _settingsService.SaveSettings();
                }

                if (_btnRetryDownload != null) _btnRetryDownload.Visibility = Visibility.Collapsed;
                if (_btnQuickSaveFriend != null) _btnQuickSaveFriend.Visibility = Visibility.Collapsed;
                if (_pbDownloadTrack != null) _pbDownloadTrack.Visibility = Visibility.Visible;
                if (_spDownloadLiveInfo != null) _spDownloadLiveInfo.Visibility = Visibility.Visible;
                if (_btnStartDownload != null)
                {
                    _btnStartDownload.Content = new TextBlock { Text = "•••", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
                }

                SetDownloadStatus(!string.IsNullOrEmpty(knownOfflineName) ? ("Downloading " + knownOfflineName + "...") : "Connecting to sender...", Color.FromRgb(0, 180, 216));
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

                List<OfflineDropItem> peerOfflineDrops = null;
                long peerOfflineNow = 0;
                ManualResetEventSlim offlineFetchDone = new ManualResetEventSlim(false);
                bool isDirectStoreArg = code.StartsWith("croc-store-v1", StringComparison.OrdinalIgnoreCase)
                    || (code.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && code.IndexOf("/s/", StringComparison.OrdinalIgnoreCase) >= 0);
                bool shouldCheckPeerOffline = !isDirectStoreArg && !isHotRestart;

                if (shouldCheckPeerOffline)
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { peerOfflineDrops = OfflineDropService.ListDropsSync(code, out peerOfflineNow); }
                        catch { peerOfflineDrops = new List<OfflineDropItem>(); }
                        finally { offlineFetchDone.Set(); }
                    });
                }
                else
                {
                    offlineFetchDone.Set();
                }

                // Wait up to 2500ms for sender's relay hello/replay from WebSocket before spawning croc
                for (int w = 0; w < 100; w++)
                {
                    if (_isDownloadCancelled || mySessionId != _downloadSessionId) break;
                    if (!string.IsNullOrEmpty(_peerDownloadRelay) || !string.IsNullOrEmpty(_peerDownloadStoreToken)) break;
                    Thread.Sleep(25);
                }

                if (shouldCheckPeerOffline && !_isDownloadCancelled && mySessionId == _downloadSessionId)
                {
                    offlineFetchDone.Wait(1200);
                    if (peerOfflineDrops != null && peerOfflineDrops.Count > 0)
                    {
                        _lastPeerOfflineDrops = peerOfflineDrops;
                        _lastPeerOfflineNowSec = peerOfflineNow;
                        _lastPeerOfflineCode = code;
                        int dropCount = peerOfflineDrops.Count;
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (_btnOfflineAvailable != null)
                            {
                                _btnOfflineAvailable.Content = "📦 " + dropCount + " offline";
                                _btnOfflineAvailable.Visibility = Visibility.Visible;
                            }
                        }));

                        // Online transfer ALWAYS takes priority if sender sent hello/relay or is recently active!
                        bool senderIsOnline = _peerDownloadSenderOnline
                            || !string.IsNullOrEmpty(_peerDownloadRelay)
                            || !string.IsNullOrEmpty(_peerDownloadStoreToken)
                            || TransferSignalService.IsSenderRecentlyActive(code);
                        if (!senderIsOnline)
                        {
                            if (dropCount == 1)
                            {
                                var single = peerOfflineDrops[0];
                                _peerDownloadStoreToken = !string.IsNullOrEmpty(single.store_token) ? single.store_token : single.share_url;
                                _activeOfflineDropId = single.drop_id;
                                SetDownloadStatus("Offline drop: " + single.file_name, Color.FromRgb(0, 210, 245));
                                AppendDownloadLog("\nSender offline — auto-fetching offline drop: " + single.file_name + "\n");
                            }
                            else
                            {
                                // Multiple offline files: let friend pick 1 or multiple, or connect live!
                                bool tryLiveInstead = false;
                                var pickerDone = new ManualResetEventSlim(false);
                                Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    try
                                    {
                                        if (mySessionId != _downloadSessionId) return;
                                        var dlg = new OfflinePickerDialog(_lastPeerOfflineCode ?? "", _lastPeerOfflineDrops, _lastPeerOfflineNowSec, true) { Owner = this };
                                        bool? res = dlg.ShowDialog();
                                        if (res == true && dlg.SelectedDrops != null && dlg.SelectedDrops.Count > 0)
                                        {
                                            _isDownloadWorking = false;
                                            _activeDownloadCode = null;
                                            _dotTimer.Stop();
                                            StartOfflineBatchDownload(dlg.SelectedDrops);
                                            return;
                                        }
                                        if (dlg.TryLiveRequested)
                                        {
                                            tryLiveInstead = true;
                                            return;
                                        }
                                        _isDownloadWorking = false;
                                        _activeDownloadCode = null;
                                        _dotTimer.Stop();
                                        if (_pbDownloadTrack != null) _pbDownloadTrack.Visibility = Visibility.Collapsed;
                                        if (_spDownloadLiveInfo != null) _spDownloadLiveInfo.Visibility = Visibility.Collapsed;
                                        if (_btnStartDownload != null)
                                        {
                                            _btnStartDownload.Content = UIStyles.CreateDownloadIcon(Brushes.White, 16);
                                            _btnStartDownload.IsEnabled = true;
                                        }
                                        SetDownloadStatus(dropCount + " offline files ready", Color.FromRgb(0, 210, 245));
                                    }
                                    finally
                                    {
                                        pickerDone.Set();
                                    }
                                }));
                                pickerDone.Wait();
                                if (!tryLiveInstead) return;
                            }
                        }
                    }
                }

                if (_peerDownloadSenderOnline && string.IsNullOrEmpty(_peerDownloadRelay) && string.IsNullOrEmpty(_peerDownloadStoreToken))
                {
                    for (int w = 0; w < 100; w++)
                    {
                        if (_isDownloadCancelled || mySessionId != _downloadSessionId) break;
                        if (!string.IsNullOrEmpty(_peerDownloadRelay) || !string.IsNullOrEmpty(_peerDownloadStoreToken)) break;
                        Thread.Sleep(25);
                    }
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
                string finalDownloadDir = null;

                while (globalRetry < maxGlobalRetries && !_isDownloadCancelled && mySessionId == _downloadSessionId && !transferSuccess)
                {
                    string targetDownloadDir = ResolveActiveDownloadDirectory();
                    if (!string.IsNullOrEmpty(targetDownloadDir))
                    {
                        try { Directory.CreateDirectory(targetDownloadDir); } catch { }
                    }
                    finalDownloadDir = targetDownloadDir ?? Directory.GetCurrentDirectory();

                    // 1. If sender provided an HTTPS Port-443 store token, receive directly via HTTPS!
                    if (!string.IsNullOrEmpty(_peerDownloadStoreToken))
                    {
                        string tokenToUse = _peerDownloadStoreToken;
                        SetDownloadStatus("Downloading via HTTPS relay...", Color.FromRgb(0, 180, 216));
                        AppendDownloadLog("\nReceiving via Encrypted HTTPS Relay (Port 443)...\n");

                        var storePsi = new ProcessStartInfo
                        {
                            FileName = crocBin,
                            Arguments = "--yes --ignore-stdin --overwrite --no-update-check --disable-clipboard " +
                                (!string.IsNullOrEmpty(targetDownloadDir) ? "--out \"" + FormatCrocOutArg(targetDownloadDir) + "\" " : "") +
                                "\"" + tokenToUse + "\"",
                            RedirectStandardOutput = true,
                            RedirectStandardError = true,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WorkingDirectory = (!string.IsNullOrEmpty(targetDownloadDir) && Directory.Exists(targetDownloadDir))
                                ? targetDownloadDir
                                : AppDomain.CurrentDomain.BaseDirectory
                        };
                        CrocProcessManager.ApplyProxyEnvironment(storePsi, true);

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
                                    if (!string.IsNullOrEmpty(_activeOfflineDropId))
                                    {
                                        OfflineDropService.MarkConsumedAsync(_activeOfflineDropId);
                                        _activeOfflineDropId = null;
                                    }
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
                        if (transferSuccess)
                        {
                            // done
                        }
                        else if ((code.StartsWith("croc-store-v1", StringComparison.OrdinalIgnoreCase)
                            || (code.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && code.IndexOf("/s/", StringComparison.OrdinalIgnoreCase) >= 0)))
                        {
                            AppendDownloadLog("\nOffline Drop link/token could not be downloaded (expired or invalid).\n");
                            break;
                        }
                        else
                        {
                            _peerDownloadStoreToken = null;
                            _activeOfflineDropId = null;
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

                            bool useRenameConflict = string.Equals(_settingsService.Settings.download_conflict_policy, "rename", StringComparison.OrdinalIgnoreCase);
                            string argsStr = BuildCrocArguments(strategy, false, code, null, targetDownloadDir, stripModern, false, useRenameConflict);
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
                double dlSec = Math.Max(0.1, trace.ElapsedMs / 1000.0);
                string dlElapsedLabel = dlSec >= 60.0
                    ? string.Format("{0:F0}m {1:F0}s", Math.Floor(dlSec / 60.0), dlSec % 60.0)
                    : string.Format("{0:F1}s", dlSec);
                string openTarget = !string.IsNullOrEmpty(downloadedPath) ? downloadedPath : finalDownloadDir;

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
                            UpdateTaskbarProgress(false, 0);

                            if (_btnStartDownload != null)
                            {
                                _btnStartDownload.Content = UIStyles.CreateDownloadIcon(Brushes.White, 16);
                                _btnStartDownload.IsEnabled = true;
                            }
                            if (_pbDownloadTrack != null) _pbDownloadTrack.Visibility = Visibility.Collapsed;
                            if (_spDownloadLiveInfo != null) _spDownloadLiveInfo.Visibility = Visibility.Collapsed;

                            if (_isDownloadCancelled)
                            {
                                return;
                            }

                            if (transferSuccess)
                            {
                                _lastDownloadedTargetPath = openTarget;
                                _lastFailedDownloadCode = null;
                                if (_btnRetryDownload != null) _btnRetryDownload.Visibility = Visibility.Collapsed;
                                if (_downloadSuccessCard != null) _downloadSuccessCard.Cursor = !string.IsNullOrEmpty(openTarget) ? Cursors.Hand : Cursors.Arrow;
                                SetDownloadProgress(100);
                                if (_pbDownloadTrack != null) _pbDownloadTrack.Visibility = Visibility.Collapsed;
                                SetDownloadStatus("Complete!", Color.FromRgb(74, 222, 128));
                                PlaySoftNotificationCue();
                                string dlBanner = !string.IsNullOrEmpty(openTarget)
                                    ? ("Received " + (downloadedName ?? "File") + " • " + dlElapsedLabel + " • Open")
                                    : ("Received " + (downloadedName ?? "File") + " • " + dlElapsedLabel);
                                bool offerSaveFriend = !IsSavedFriendCode(code);
                                if (_btnQuickSaveFriend != null)
                                {
                                    _btnQuickSaveFriend.Tag = code;
                                    _btnQuickSaveFriend.Visibility = offerSaveFriend ? Visibility.Visible : Visibility.Collapsed;
                                }
                                TriggerSuccessAnimation(_downloadSuccessCard, _downloadSuccessScale, dlBanner, _lblDownloadSuccessText, delegate
                                {
                                    if (_btnQuickSaveFriend != null) _btnQuickSaveFriend.Visibility = Visibility.Collapsed;
                                });
                                if (_settingsService.Settings.show_toast_notifications)
                                {
                                    string dlToastSize = (!string.IsNullOrEmpty(downloadedSize) && downloadedSize != "N/A") ? (downloadedSize + " • ") : "";
                                    string dlToastDetail = dlToastSize + dlElapsedLabel + (!string.IsNullOrEmpty(openTarget) ? " • Click to open" : "");
                                    ShowDesktopToast(true, downloadedName ?? "Downloaded File", dlToastDetail, openTarget);
                                }
                                if (_offlineBatchQueue.Count > 0)
                                {
                                    StartNextQueuedOfflineDownload();
                                }

                                var item = new DownloadHistoryItem
                                {
                                    queue_id = Guid.NewGuid().ToString(),
                                    filename = downloadedName ?? "Downloaded File",
                                    filesize = downloadedSize ?? "N/A",
                                    full_file_path = downloadedPath,
                                    completion_time = SettingsService.GetCurrentUnixTimestamp(),
                                    sender_code = code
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
                                _lastFailedDownloadCode = code;
                                if (_btnRetryDownload != null && !string.IsNullOrEmpty(code)) _btnRetryDownload.Visibility = Visibility.Visible;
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

                if (cleanLine.StartsWith("Total:", StringComparison.OrdinalIgnoreCase))
                {
                    dSize = cleanLine.Substring(6).Trim();
                }
                else if (cleanLine.StartsWith("Downloading ", StringComparison.OrdinalIgnoreCase) && cleanLine.IndexOf("%", StringComparison.Ordinal) < 0)
                {
                    dName = cleanLine.Substring(12).Trim();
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
            if (_pbDownloadTrack != null)
            {
                _pbDownloadTrack.Visibility = (_isDownloadWorking || (_downloadPercent > 0 && _downloadPercent < 100))
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
            UpdateDownloadFillWidth();
            UpdateTaskbarProgress(_isDownloadWorking && _downloadPercent > 0 && _downloadPercent < 100, _downloadPercent);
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
                if (_recentSectionBorder != null) _recentSectionBorder.Visibility = Visibility.Collapsed;
                return;
            }
            if (_recentSectionBorder != null) _recentSectionBorder.Visibility = Visibility.Visible;

            string defaultDownloadDir = ResolveActiveDownloadDirectory();

            foreach (var item in sorted)
            {
                DownloadHistoryItem capturedItem = item;
                string displayTitle = capturedItem.filename ?? "File";
                if (displayTitle.Equals("Receiving folder...", StringComparison.OrdinalIgnoreCase) || displayTitle.Equals("Received folder", StringComparison.OrdinalIgnoreCase))
                {
                    displayTitle = "Multiple files";
                }

                bool isMulti = displayTitle.EndsWith(" files", StringComparison.OrdinalIgnoreCase) || displayTitle.EndsWith(" items", StringComparison.OrdinalIgnoreCase) || displayTitle.Equals("Multiple files", StringComparison.OrdinalIgnoreCase);
                bool isDir = !string.IsNullOrEmpty(capturedItem.full_file_path) ? Directory.Exists(capturedItem.full_file_path) : (isMulti || (displayTitle != null && !displayTitle.Contains(".")));
                bool isFile = !string.IsNullOrEmpty(capturedItem.full_file_path) && File.Exists(capturedItem.full_file_path);
                bool exists = isDir || isFile || Directory.Exists(defaultDownloadDir);

                SolidColorBrush cardBg = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255));
                SolidColorBrush cardBgHover = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));

                Border card = new Border
                {
                    Height = 50,
                    MinWidth = 170,
                    MaxWidth = 250,
                    CornerRadius = new CornerRadius(10),
                    Background = cardBg,
                    Padding = new Thickness(9, 4, 7, 4),
                    Margin = new Thickness(0, 0, 8, 0),
                    Cursor = exists ? Cursors.Hand : Cursors.Arrow
                };
                card.MouseEnter += (s, ev) => { card.Background = cardBgHover; };
                card.MouseLeave += (s, ev) => { card.Background = cardBg; };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border iconHolder = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(7),
                    Background = new SolidColorBrush(Color.FromArgb(220, 20, 28, 44)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                string pathForIcon = (!string.IsNullOrEmpty(capturedItem.full_file_path) && (isFile || isDir)) ? capturedItem.full_file_path : displayTitle;
                ImageSource iconSrc = isMulti ? null : IconHelper.GetFileIcon(pathForIcon, isDir);

                if (iconSrc != null)
                {
                    Image img = new Image
                    {
                        Width = 20,
                        Height = 20,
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
                    Margin = new Thickness(7, 0, 4, 0)
                };

                TextBlock tbName = new TextBlock
                {
                    Text = displayTitle,
                    Foreground = exists ? Brushes.White : new SolidColorBrush(Color.FromArgb(160, 165, 175, 190)),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                TextBlock tbSub = new TextBlock
                {
                    Text = !string.IsNullOrEmpty(capturedItem.filesize) ? capturedItem.filesize : "Completed",
                    Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153)),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 11
                };

                spText.Children.Add(tbName);
                spText.Children.Add(tbSub);

                g.Children.Add(iconHolder);
                Grid.SetColumn(iconHolder, 0);
                g.Children.Add(spText);
                Grid.SetColumn(spText, 1);

                if (exists)
                {
                    Button btnOpenDir = new Button
                    {
                        Content = UIStyles.CreateFolderIcon(Brushes.White, 14),
                        Width = 28,
                        Height = 28,
                        ToolTip = "Open Containing Folder",
                        Cursor = Cursors.Hand,
                        VerticalAlignment = VerticalAlignment.Center,
                        Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(20, 255, 255, 255), Color.FromArgb(55, 0, 210, 245), Color.FromArgb(85, 0, 210, 245), Colors.White, 7)
                    };
                    btnOpenDir.Click += (s, ev) =>
                    {
                        OpenInExplorer(capturedItem.full_file_path, defaultDownloadDir);
                        ev.Handled = true;
                    };
                    g.Children.Add(btnOpenDir);
                    Grid.SetColumn(btnOpenDir, 2);

                    card.MouseLeftButtonDown += (s, e) =>
                    {
                        if (e.ClickCount == 2)
                        {
                            OpenInExplorer(capturedItem.full_file_path, defaultDownloadDir);
                        }
                    };
                }

                ContextMenu histCm = new ContextMenu();
                if (!string.IsNullOrEmpty(capturedItem.full_file_path) && (isFile || isDir))
                {
                    MenuItem miOpenFile = new MenuItem { Header = "Open File" };
                    miOpenFile.Click += (s, ev) =>
                    {
                        try { Process.Start(new ProcessStartInfo(capturedItem.full_file_path) { UseShellExecute = true }); } catch { }
                    };
                    histCm.Items.Add(miOpenFile);
                }
                if (exists)
                {
                    MenuItem miOpenFolder = new MenuItem { Header = "Open Containing Folder" };
                    miOpenFolder.Click += (s, ev) => OpenInExplorer(capturedItem.full_file_path, defaultDownloadDir);
                    histCm.Items.Add(miOpenFolder);

                    MenuItem miReupload = new MenuItem { Header = "Forward / Send Again" };
                    miReupload.Click += (s, ev) =>
                    {
                        SwitchMode("upload");
                        AddPathsToUploadQueue(new List<string> { capturedItem.full_file_path });
                    };
                    histCm.Items.Add(miReupload);
                }
                if (!string.IsNullOrEmpty(capturedItem.full_file_path))
                {
                    MenuItem miCopyPath = new MenuItem { Header = "Copy Path" };
                    miCopyPath.Click += (s, ev) => { try { Clipboard.SetText(capturedItem.full_file_path); } catch { } };
                    histCm.Items.Add(miCopyPath);
                }
                if (!string.IsNullOrEmpty(capturedItem.sender_code) && !IsSavedFriendCode(capturedItem.sender_code))
                {
                    MenuItem miSaveFriend = new MenuItem { Header = "Save Sender as Friend" };
                    miSaveFriend.Click += (s, ev) => OpenFriendModal(new FriendItem { download_code = capturedItem.sender_code });
                    histCm.Items.Add(miSaveFriend);
                }
                MenuItem miRemoveHist = new MenuItem { Header = "Remove from History" };
                miRemoveHist.Click += (s, ev) =>
                {
                    _settingsService.Settings.download_history.Remove(capturedItem);
                    _settingsService.SaveSettings();
                    LoadDownloadHistoryUI();
                };
                histCm.Items.Add(miRemoveHist);
                card.ContextMenu = histCm;

                card.Child = g;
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
            RefreshFriendOnlineStatesAsync();
        }

        private void RefreshFriendOnlineStatesAsync()
        {
            var friends = _settingsService.Settings.friends;
            if (friends == null || friends.Count == 0) return;
            long nowMs = AppLogger.GetMonotonicMs();
            if (nowMs - _lastFriendPollTick < 7500) return;
            if (Interlocked.CompareExchange(ref _friendPollInFlight, 1, 0) != 0) return;
            _lastFriendPollTick = nowMs;

            var targets = new List<KeyValuePair<string, string>>();
            foreach (var f in friends)
            {
                if (!string.IsNullOrEmpty(f.download_code))
                {
                    targets.Add(new KeyValuePair<string, string>(f.name ?? "Friend", f.download_code));
                }
            }
            if (targets.Count == 0)
            {
                Interlocked.Exchange(ref _friendPollInFlight, 0);
                return;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                var activeCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    int limit = Math.Min(targets.Count, 12);
                    using (var cde = new CountdownEvent(limit))
                    {
                        for (int i = 0; i < limit; i++)
                        {
                            string code = targets[i].Value;
                            ThreadPool.QueueUserWorkItem(delegate
                            {
                                try
                                {
                                    if (TransferSignalService.IsSenderRecentlyActive(code))
                                    {
                                        lock (activeCodes) { activeCodes.Add(code); }
                                    }
                                }
                                catch { }
                                finally
                                {
                                    try { cde.Signal(); } catch { }
                                }
                            });
                        }
                        cde.Wait(3000);
                    }
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _friendPollInFlight, 0);
                }

                try
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        bool newlyLiveFriend = false;
                        if (_hasDoneInitialFriendPoll)
                        {
                            foreach (string ac in activeCodes)
                            {
                                if (!_previousOnlineFriendCodes.Contains(ac)) { newlyLiveFriend = true; break; }
                            }
                        }
                        _hasDoneInitialFriendPoll = true;
                        _previousOnlineFriendCodes.Clear();
                        foreach (string ac in activeCodes) _previousOnlineFriendCodes.Add(ac);
                        _onlineFriendCodes.Clear();
                        foreach (string c in activeCodes) _onlineFriendCodes.Add(c);
                        if (newlyLiveFriend) PlaySoftNotificationCue();

                        foreach (var kv in _friendStatusDots)
                        {
                            bool isSending = activeCodes.Contains(kv.Key);
                            if (kv.Value != null)
                            {
                                kv.Value.Fill = new SolidColorBrush(isSending ? Color.FromRgb(74, 222, 128) : Color.FromRgb(100, 116, 139));
                            }
                            StackPanel nodeSp;
                            if (_friendNodes.TryGetValue(kv.Key, out nodeSp) && nodeSp != null)
                            {
                                string fname = nodeSp.Tag as string ?? "Friend";
                                nodeSp.ToolTip = fname + (isSending ? " • Sending now! Click to download" : " • Click to download");
                            }
                        }
                    }));
                }
                catch { }
            });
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
            _friendStatusDots.Clear();
            _friendNodes.Clear();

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
                nodeCircleSize = 66.0;
                spWidth = 88.0;
                fontSize = 13.5;
            }
            else if (totalNodes <= 5)
            {
                nodeCircleSize = 58.0;
                spWidth = 80.0;
                fontSize = 12.5;
            }
            else if (totalNodes <= 7)
            {
                nodeCircleSize = 50.0;
                spWidth = 72.0;
                fontSize = 12.0;
            }
            else
            {
                nodeCircleSize = 44.0;
                spWidth = 64.0;
                fontSize = 11.5;
            }

            double cx = w / 2.0;
            double cy = h / 2.0 - 8.0;

            // Ensure orbit satellites never collide with compact 212x74 center hub or outer bounds
            double maxFitX = (w / 2.0) - (spWidth / 2.0) - 10.0;
            double maxFitY = (h / 2.0) - (nodeCircleSize / 2.0) - 24.0;
            double maxAllowedRadius = Math.Min(maxFitX, maxFitY);
            double minCenterClearance = 114.0 + (nodeCircleSize / 2.0);
            if (maxAllowedRadius < minCenterClearance && totalNodes > 0)
            {
                nodeCircleSize = Math.Max(36.0, nodeCircleSize - 10.0);
                spWidth = Math.Max(56.0, spWidth - 10.0);
                fontSize = Math.Max(11.0, fontSize - 1.0);
                maxAllowedRadius = Math.Min((w / 2.0) - (spWidth / 2.0) - 8.0, (h / 2.0) - (nodeCircleSize / 2.0) - 22.0);
                minCenterClearance = 108.0 + (nodeCircleSize / 2.0);
            }
            double radius = Math.Max(Math.Min(minCenterClearance, maxAllowedRadius), Math.Min(185.0, maxAllowedRadius));

            // Whisper-subtle dashed orbital ring
            var orbitPath = new Ellipse
            {
                Width = radius * 2,
                Height = radius * 2,
                Stroke = new SolidColorBrush(Color.FromArgb(42, 200, 220, 255)),
                StrokeThickness = 1.0,
                StrokeDashArray = new DoubleCollection { 4, 4 },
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

            // Glowing status indicator dot (emerald when sender is active, slate gray when idle)
            bool isSendingNow = !string.IsNullOrEmpty(friend.download_code) && _onlineFriendCodes.Contains(friend.download_code);
            double dotSize = Math.Max(7.0, circleDiameter * 0.16);
            Ellipse statusDot = new Ellipse
            {
                Width = dotSize,
                Height = dotSize,
                Fill = new SolidColorBrush(isSendingNow ? Color.FromRgb(74, 222, 128) : Color.FromRgb(100, 116, 139)),
                Stroke = new SolidColorBrush(Color.FromArgb(255, 7, 9, 14)),
                StrokeThickness = 1.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 2, 2)
            };
            innerGrid.Children.Add(statusDot);

            sp.Tag = friend.name ?? "Friend";
            sp.ToolTip = (friend.name ?? "Friend") + (isSendingNow ? " • Sending now! Click to download" : " • Click to download");
            if (!string.IsNullOrEmpty(friend.download_code))
            {
                _friendStatusDots[friend.download_code] = statusDot;
                _friendNodes[friend.download_code] = sp;
            }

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
                    _txtDownloadCode.Text = friend.download_code;
                    StartDownload();
                }
            };

            ContextMenu cm = new ContextMenu();
            MenuItem miCopyCode = new MenuItem { Header = "Copy Code" };
            miCopyCode.Click += (s, ev) =>
            {
                try
                {
                    if (!string.IsNullOrEmpty(friend.download_code))
                    {
                        Clipboard.SetText(friend.download_code);
                        SetDownloadStatus("Copied!", Color.FromRgb(74, 222, 128), friend.name + "'s code copied", "✓", false);
                    }
                }
                catch { }
            };
            MenuItem miEdit = new MenuItem { Header = "Edit " + friend.name };
            miEdit.Click += (s, ev) => OpenFriendModal(friend);
            MenuItem miDelete = new MenuItem { Header = "Delete " + friend.name };
            miDelete.Click += (s, ev) =>
            {
                _settingsService.Settings.friends.Remove(friend);
                _settingsService.SaveSettings();
                LoadFriendsUI();
            };
            cm.Items.Add(miCopyCode);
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

        private void ClearDownload(bool clearCodeBox = true)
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

                if (clearCodeBox && _txtDownloadCode != null) _txtDownloadCode.Clear();
                if (_btnRetryDownload != null) _btnRetryDownload.Visibility = Visibility.Collapsed;
                if (_btnQuickSaveFriend != null) _btnQuickSaveFriend.Visibility = Visibility.Collapsed;
                SetDownloadProgress(0);
                UpdateTaskbarProgress(false, 0);
                if (_pbDownloadTrack != null) _pbDownloadTrack.Visibility = Visibility.Collapsed;
                if (_spDownloadLiveInfo != null) _spDownloadLiveInfo.Visibility = Visibility.Collapsed;
                if (_lblDownloadSpeed != null) _lblDownloadSpeed.Text = "";
                if (_lblDownloadETA != null) _lblDownloadETA.Text = "";
                if (_lblDownloadPercent != null) _lblDownloadPercent.Text = "";
                _isDownloadWorking = false;
                _activeDownloadCode = null;

                if (_btnStartDownload != null)
                {
                    _btnStartDownload.Content = UIStyles.CreateDownloadIcon(Brushes.White, 16);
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
                if (_lblStatusSignal != null) _lblStatusSignal.Visibility = Visibility.Visible;
                if (!_dotTimer.IsEnabled) _dotTimer.Start();
            }
            else
            {
                _dotTimer.Stop();
                if (_lblStatusSignal != null)
                {
                    _lblStatusSignal.Text = "ılı";
                    _lblStatusSignal.Visibility = Visibility.Collapsed;
                }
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
                    if (_lblUploadCodeText != null) _lblUploadCodeText.Text = dlg.ResultCode;
                    AppLogger.Log("First launch code set to: " + dlg.ResultCode);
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
                    if (_lblUploadCodeText != null) _lblUploadCodeText.Text = _settingsService.Settings.code ?? "";
                    UpdateDownloadDestLabel();
                    LoadDownloadHistoryUI();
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

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                AppLogger.Log("MainWindow OnClosing triggered (cleaning up timers & processes)...");
                if (_dotTimer != null) _dotTimer.Stop();
                if (_statusClearTimer != null) _statusClearTimer.Stop();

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
            FontFamily = UIStyles.GetModernFontFamily();
            UIStyles.ApplyModernControlResources(this, Color.FromRgb(0, 210, 245));

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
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
                Style = UIStyles.CreateRoundedTextBoxStyle(19),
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
        private Grid _gDir;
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
        private CheckBox _chkToastNotifications;
        private CheckBox _chkNotifySound;
        private CheckBox _chkAutoZipBatches;
        private CheckBox _chkRenameConflict;
        private TextBlock _lblRelayHealth;
        private Button _btnReprobeRelays;
        private TextBlock _lblRelaySummary;
        private RotateTransform _relayChevronRotate;
        private StackPanel _relayBody;
        private bool _isRelayExpanded = false;

        private StackPanel _spTransfersView;

        private Border CreateSectionCard(Thickness? margin = null)
        {
            return new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(14, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = margin ?? new Thickness(0, 0, 0, 10)
            };
        }

        private Border CreateDivider()
        {
            return new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255)),
                Margin = new Thickness(14, 0, 14, 0)
            };
        }

        private void SetStatusLine(TextBlock lbl, string text, Color? fg = null)
        {
            if (lbl == null) return;
            lbl.Text = text ?? "";
            lbl.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            if (fg.HasValue) lbl.Foreground = new SolidColorBrush(fg.Value);
        }

        private Border CreateToggleRow(string title, string subtitle, CheckBox toggle)
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5
            });
            if (!string.IsNullOrEmpty(subtitle))
            {
                left.Children.Add(new TextBlock
                {
                    Text = subtitle,
                    Foreground = new SolidColorBrush(Color.FromRgb(142, 154, 178)),
                    FontSize = 10.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 1.5, 0, 0)
                });
            }

            toggle.Content = null;
            toggle.VerticalAlignment = VerticalAlignment.Center;
            toggle.Margin = new Thickness(12, 0, 0, 0);

            row.Children.Add(left);
            Grid.SetColumn(left, 0);
            row.Children.Add(toggle);
            Grid.SetColumn(toggle, 1);

            Border wrap = new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(14, 10, 14, 10),
                Child = row
            };
            wrap.MouseLeftButtonUp += (s, e) =>
            {
                if (!toggle.IsMouseOver)
                {
                    toggle.IsChecked = !(toggle.IsChecked == true);
                }
            };
            return wrap;
        }

        private Border CreateActionRow(string title, string subtitleText, out TextBlock lblSub, out TextBlock lblStatus, Button actionBtn)
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5
            });

            lblSub = new TextBlock
            {
                Text = subtitleText ?? "",
                Foreground = new SolidColorBrush(Color.FromRgb(142, 154, 178)),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1.5, 0, 0)
            };
            left.Children.Add(lblSub);

            lblStatus = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromRgb(125, 225, 245)),
                FontSize = 10.5,
                Visibility = Visibility.Collapsed,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0)
            };
            left.Children.Add(lblStatus);

            actionBtn.VerticalAlignment = VerticalAlignment.Center;
            actionBtn.Margin = new Thickness(12, 0, 0, 0);

            row.Children.Add(left);
            Grid.SetColumn(left, 0);
            row.Children.Add(actionBtn);
            Grid.SetColumn(actionBtn, 1);

            return new Border
            {
                Padding = new Thickness(14, 10, 14, 10),
                Child = row
            };
        }

        public SettingsDialog(SettingsService settingsService, string mode = "download", Action onBeforeAppExit = null)
        {
            _settingsService = settingsService;
            _mode = (mode ?? "download").ToLowerInvariant();
            _onBeforeAppExit = onBeforeAppExit;
            bool isUpload = _mode == "upload";

            Color primaryColor = isUpload ? Color.FromRgb(168, 85, 247) : Color.FromRgb(0, 210, 245);
            Color hoverColor = isUpload ? Color.FromArgb(95, 168, 85, 247) : Color.FromArgb(95, 0, 210, 245);
            Color pressColor = isUpload ? Color.FromArgb(135, 168, 85, 247) : Color.FromArgb(135, 0, 210, 245);

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = 468;
            SizeToContent = SizeToContent.Height;
            MaxHeight = Math.Min(760, Math.Max(480, SystemParameters.WorkArea.Height - 36));
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = UIStyles.GetModernFontFamily();
            UIStyles.ApplyModernControlResources(this, primaryColor);

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);

            Border mainBorder = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromArgb(248, 20, 22, 31)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(12),
                Padding = new Thickness(18, 14, 18, 16),
                Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Opacity = 0.72, Color = Colors.Black }
            };
            mainBorder.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

            StackPanel sp = new StackPanel();

            // Compact Native Header
            Grid headerGrid = new Grid { Margin = new Thickness(2, 0, 0, 12) };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock lblTitle = new TextBlock
            {
                Text = "Settings",
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 15.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            Button btnCloseTop = new Button
            {
                Content = UIStyles.CreateCloseIcon(new SolidColorBrush(Color.FromRgb(185, 198, 220)), 11),
                Width = 28,
                Height = 28,
                ToolTip = "Close",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(26, 255, 255, 255), Color.FromArgb(45, 255, 255, 255), Colors.White, 7)
            };
            btnCloseTop.Click += (s, e) => { DialogResult = false; Close(); };

            headerGrid.Children.Add(lblTitle);
            Grid.SetColumn(lblTitle, 0);
            headerGrid.Children.Add(btnCloseTop);
            Grid.SetColumn(btnCloseTop, 1);
            sp.Children.Add(headerGrid);

            _spTransfersView = new StackPanel();

            // Section 1: Transfers
            Border transfersCard = CreateSectionCard();
            StackPanel spTransfers = new StackPanel();

            if (isUpload)
            {
                StackPanel spCode = new StackPanel { Margin = new Thickness(14, 11, 14, 11) };
                spCode.Children.Add(new TextBlock
                {
                    Text = "Transfer Code",
                    Foreground = Brushes.White,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12.5
                });
                spCode.Children.Add(new TextBlock
                {
                    Text = "Peers enter this code to download your files",
                    Foreground = new SolidColorBrush(Color.FromRgb(142, 154, 178)),
                    FontSize = 10.5,
                    Margin = new Thickness(0, 1.5, 0, 8)
                });

                _txtSecretCode = new TextBox
                {
                    Text = _settingsService.Settings.code ?? SettingsService.GenerateDefaultCode(),
                    Height = 32,
                    FontSize = 12.5,
                    Style = UIStyles.CreateRoundedTextBoxStyle(16)
                };
                _lblCodeError = new TextBlock
                {
                    Text = "",
                    Foreground = new SolidColorBrush(Color.FromRgb(255, 107, 107)),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Visibility = Visibility.Collapsed,
                    Margin = new Thickness(0, 4, 0, 0)
                };
                _txtSecretCode.TextChanged += (s, e) =>
                {
                    if (_txtSecretCode.Text.Contains(" "))
                    {
                        _txtSecretCode.Text = _txtSecretCode.Text.Replace(" ", "");
                        SetStatusLine(_lblCodeError, "No spaces allowed");
                        return;
                    }
                    SetStatusLine(_lblCodeError, (_txtSecretCode.Text.Length < 6) ? "Minimum 6 characters required" : "");
                };

                spCode.Children.Add(_txtSecretCode);
                spCode.Children.Add(_lblCodeError);
                spTransfers.Children.Add(spCode);
                spTransfers.Children.Add(CreateDivider());

                _chkAutoZipBatches = new CheckBox
                {
                    IsChecked = _settingsService.Settings.auto_zip_large_batches
                };
                spTransfers.Children.Add(CreateToggleRow(
                    "Auto-zip Multi-File Batches",
                    "Compress batches over 5 files before sending",
                    _chkAutoZipBatches));
            }
            else
            {
                _chkCustomDir = new CheckBox
                {
                    IsChecked = _settingsService.Settings.use_custom_download_dir
                };
                spTransfers.Children.Add(CreateToggleRow(
                    "Custom Download Folder",
                    "Override default Downloads and context path",
                    _chkCustomDir));

                _gDir = new Grid
                {
                    Margin = new Thickness(14, 0, 14, 11),
                    Opacity = (_chkCustomDir.IsChecked == true) ? 1.0 : 0.6
                };
                _gDir.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                _gDir.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                _txtDir = new TextBox
                {
                    Text = _settingsService.Settings.custom_download_dir ?? "",
                    IsReadOnly = true,
                    Height = 29,
                    FontSize = 11.5,
                    ToolTip = "Custom download destination path",
                    Style = UIStyles.CreateRoundedTextBoxStyle(7),
                    Margin = new Thickness(0, 0, 6, 0)
                };
                _btnBrowse = new Button
                {
                    Content = "Browse",
                    Height = 29,
                    MinWidth = 70,
                    Padding = new Thickness(12, 0, 12, 0),
                    FontSize = 11,
                    Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(24, 255, 255, 255), Color.FromArgb(44, 255, 255, 255), Color.FromArgb(65, 255, 255, 255), Colors.White, 7)
                };
                _btnBrowse.Click += (s, e) =>
                {
                    var fbd = new System.Windows.Forms.FolderBrowserDialog { Description = "Select Download Directory" };
                    if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        _txtDir.Text = fbd.SelectedPath;
                        _chkCustomDir.IsChecked = true;
                    }
                };
                _chkCustomDir.Checked += (s, e) => { if (_gDir != null) _gDir.Opacity = 1.0; };
                _chkCustomDir.Unchecked += (s, e) => { if (_gDir != null) _gDir.Opacity = 0.6; };

                _gDir.Children.Add(_txtDir);
                Grid.SetColumn(_txtDir, 0);
                _gDir.Children.Add(_btnBrowse);
                Grid.SetColumn(_btnBrowse, 1);

                spTransfers.Children.Add(_gDir);
                spTransfers.Children.Add(CreateDivider());

                _chkRenameConflict = new CheckBox
                {
                    IsChecked = string.Equals(_settingsService.Settings.download_conflict_policy, "rename", StringComparison.OrdinalIgnoreCase)
                };
                spTransfers.Children.Add(CreateToggleRow(
                    "Rename Existing Files",
                    "Keep both copies instead of overwriting",
                    _chkRenameConflict));
            }
            transfersCard.Child = spTransfers;
            _spTransfersView.Children.Add(transfersCard);

            // Section 2: Custom Relay & Health (Collapsed by Default)
            Border relayCard = CreateSectionCard();
            StackPanel spRelayRoot = new StackPanel();

            string currentRelayHost = (_settingsService.Settings.custom_relay_server ?? "").Trim();
            Border relayHeader = new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(14, 10, 14, 10),
                CornerRadius = new CornerRadius(10),
                Cursor = Cursors.Hand
            };
            relayHeader.MouseEnter += (s, e) => relayHeader.Background = new SolidColorBrush(Color.FromArgb(12, 255, 255, 255));
            relayHeader.MouseLeave += (s, e) => relayHeader.Background = Brushes.Transparent;

            Grid gRelayHeader = new Grid();
            gRelayHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gRelayHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel spRelayHdrText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            spRelayHdrText.Children.Add(new TextBlock
            {
                Text = "Custom Relay & Health",
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5
            });
            _lblRelaySummary = new TextBlock
            {
                Text = string.IsNullOrEmpty(currentRelayHost) ? "Default public relays (auto)" : ("Custom: " + currentRelayHost),
                Foreground = new SolidColorBrush(Color.FromRgb(142, 154, 178)),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1.5, 0, 0)
            };
            spRelayHdrText.Children.Add(_lblRelaySummary);

            FrameworkElement chevronIcon = UIStyles.CreateChevronRightIcon(new SolidColorBrush(Color.FromRgb(170, 184, 210)), 11);
            _relayChevronRotate = new RotateTransform(0);
            chevronIcon.RenderTransformOrigin = new Point(0.5, 0.5);
            chevronIcon.RenderTransform = _relayChevronRotate;
            chevronIcon.VerticalAlignment = VerticalAlignment.Center;
            chevronIcon.Margin = new Thickness(10, 0, 2, 0);

            gRelayHeader.Children.Add(spRelayHdrText);
            Grid.SetColumn(spRelayHdrText, 0);
            gRelayHeader.Children.Add(chevronIcon);
            Grid.SetColumn(chevronIcon, 1);
            relayHeader.Child = gRelayHeader;

            _relayBody = new StackPanel { Visibility = Visibility.Collapsed };
            _relayBody.Children.Add(CreateDivider());

            StackPanel spRelayInner = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };

            Grid gRelay1 = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            gRelay1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            gRelay1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock lblHost = new TextBlock { Text = "Host:Port", Foreground = new SolidColorBrush(Color.FromRgb(152, 166, 192)), VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
            _txtRelayHost = new TextBox { Text = _settingsService.Settings.custom_relay_server ?? "", Height = 28, FontSize = 11.5, Style = UIStyles.CreateRoundedTextBoxStyle(7) };
            _txtRelayHost.TextChanged += (s, e) =>
            {
                string val = (_txtRelayHost.Text ?? "").Trim();
                _lblRelaySummary.Text = string.IsNullOrEmpty(val) ? "Default public relays (auto)" : ("Custom: " + val);
            };
            gRelay1.Children.Add(lblHost);
            Grid.SetColumn(lblHost, 0);
            gRelay1.Children.Add(_txtRelayHost);
            Grid.SetColumn(_txtRelayHost, 1);

            Grid gRelay2 = new Grid();
            gRelay2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            gRelay2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock lblPass = new TextBlock { Text = "Password", Foreground = new SolidColorBrush(Color.FromRgb(152, 166, 192)), VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
            _txtRelayPass = new TextBox { Text = _settingsService.Settings.custom_relay_password ?? "", Height = 28, FontSize = 11.5, Style = UIStyles.CreateRoundedTextBoxStyle(7) };
            gRelay2.Children.Add(lblPass);
            Grid.SetColumn(lblPass, 0);
            gRelay2.Children.Add(_txtRelayPass);
            Grid.SetColumn(_txtRelayPass, 1);

            Grid gHealthBar = new Grid { Margin = new Thickness(0, 10, 0, 6) };
            gHealthBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gHealthBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock lblHealthTitle = new TextBlock
            {
                Text = "Public Relay Health",
                Foreground = new SolidColorBrush(Color.FromRgb(198, 212, 232)),
                FontWeight = FontWeights.SemiBold,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            _btnReprobeRelays = new Button
            {
                Content = "Re-probe",
                Height = 24,
                MinWidth = 68,
                Padding = new Thickness(10, 0, 10, 0),
                FontSize = 10.5,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(24, 255, 255, 255), Color.FromArgb(44, 255, 255, 255), Color.FromArgb(65, 255, 255, 255), Colors.White, 6)
            };
            _btnReprobeRelays.Click += (s, e) =>
            {
                _btnReprobeRelays.IsEnabled = false;
                _lblRelayHealth.Text = "Probing public relays...";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { CrocProcessManager.ReprobeRelaysNow(); } catch { }
                    try
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            _btnReprobeRelays.IsEnabled = true;
                            _lblRelayHealth.Text = CrocProcessManager.GetFormattedRelayHealth();
                        }));
                    }
                    catch { }
                });
            };
            gHealthBar.Children.Add(lblHealthTitle);
            Grid.SetColumn(lblHealthTitle, 0);
            gHealthBar.Children.Add(_btnReprobeRelays);
            Grid.SetColumn(_btnReprobeRelays, 1);

            _lblRelayHealth = new TextBlock
            {
                Text = CrocProcessManager.GetFormattedRelayHealth(),
                Foreground = new SolidColorBrush(Color.FromRgb(148, 220, 190)),
                FontFamily = new FontFamily("Consolas, Courier New"),
                FontSize = 10,
                TextWrapping = TextWrapping.Wrap
            };
            Border healthBox = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromArgb(55, 0, 0, 0)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 7, 9, 7),
                Child = _lblRelayHealth
            };

            spRelayInner.Children.Add(gRelay1);
            spRelayInner.Children.Add(gRelay2);
            spRelayInner.Children.Add(gHealthBar);
            spRelayInner.Children.Add(healthBox);
            _relayBody.Children.Add(spRelayInner);

            relayHeader.MouseLeftButtonUp += (s, e) =>
            {
                _isRelayExpanded = !_isRelayExpanded;
                _relayBody.Visibility = _isRelayExpanded ? Visibility.Visible : Visibility.Collapsed;
                _relayChevronRotate.Angle = _isRelayExpanded ? 90 : 0;
            };

            spRelayRoot.Children.Add(relayHeader);
            spRelayRoot.Children.Add(_relayBody);
            relayCard.Child = spRelayRoot;
            _spTransfersView.Children.Add(relayCard);

            // Section 3: Updates & Diagnostics
            Border systemCard = CreateSectionCard(new Thickness(0));
            StackPanel spSystem = new StackPanel();

            _btnUpdateCroc = new Button
            {
                Content = "Update",
                Height = 28,
                MinWidth = 74,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(24, 255, 255, 255), Color.FromArgb(44, 255, 255, 255), Color.FromArgb(65, 255, 255, 255), Colors.White, 7)
            };
            spSystem.Children.Add(CreateActionRow(
                "Core Engine",
                "Version: " + CrocInstallerService.GetInstalledCrocVersion(),
                out _lblCrocVersion,
                out _lblCrocStatus,
                _btnUpdateCroc));

            _btnUpdateCroc.Click += (s, e) =>
            {
                _btnUpdateCroc.IsEnabled = false;
                SetStatusLine(_lblCrocStatus, "Checking latest release...", primaryColor);

                CrocInstallerService.EnsureCrocInstalledAsync(
                    msg => { Dispatcher.Invoke(new Action(delegate { SetStatusLine(_lblCrocStatus, msg, primaryColor); })); },
                    ok =>
                    {
                        Dispatcher.Invoke(new Action(delegate
                        {
                            _btnUpdateCroc.IsEnabled = true;
                            _lblCrocVersion.Text = "Version: " + CrocInstallerService.GetInstalledCrocVersion();
                            SetStatusLine(_lblCrocStatus, ok ? "Engine up to date!" : "Update failed.", ok ? Color.FromRgb(74, 222, 128) : Color.FromRgb(255, 107, 107));
                        }));
                    }
                );
            };

            spSystem.Children.Add(CreateDivider());

            _btnUpdateApp = new Button
            {
                Content = "Update",
                Height = 28,
                MinWidth = 74,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(36, 34, 197, 94), Color.FromArgb(68, 34, 197, 94), Color.FromArgb(100, 34, 197, 94), Color.FromRgb(95, 232, 145), 7)
            };
            spSystem.Children.Add(CreateActionRow(
                "iMShare App",
                "Build: " + AppUpdaterService.CurrentVersion,
                out _lblAppVersion,
                out _lblAppUpdateStatus,
                _btnUpdateApp));

            _btnUpdateApp.Click += (s, e) =>
            {
                _btnUpdateApp.IsEnabled = false;
                SetStatusLine(_lblAppUpdateStatus, "Checking iMShare-Beta releases...", Color.FromRgb(74, 222, 128));

                AppUpdaterService.CheckForUpdateAsync(info =>
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (info == null || !string.IsNullOrEmpty(info.ErrorMessage))
                        {
                            _btnUpdateApp.IsEnabled = true;
                            SetStatusLine(_lblAppUpdateStatus, info != null ? info.ErrorMessage : "Check failed.", Color.FromRgb(255, 107, 107));
                            return;
                        }

                        if (!info.IsUpdateAvailable)
                        {
                            _btnUpdateApp.IsEnabled = true;
                            SetStatusLine(_lblAppUpdateStatus, "Up to date (" + info.Tag + ")", Color.FromRgb(74, 222, 128));
                            return;
                        }

                        SetStatusLine(_lblAppUpdateStatus, "Downloading " + info.Tag + "...", Color.FromRgb(74, 222, 128));
                        AppUpdaterService.DownloadAndApplyUpdateAsync(
                            info,
                            msg => { Dispatcher.BeginInvoke(new Action(delegate { SetStatusLine(_lblAppUpdateStatus, msg); })); },
                            pct => { Dispatcher.BeginInvoke(new Action(delegate { SetStatusLine(_lblAppUpdateStatus, string.Format("Downloading {0} ({1}%)...", info.Tag, pct)); })); },
                            _onBeforeAppExit,
                            err =>
                            {
                                Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    _btnUpdateApp.IsEnabled = true;
                                    SetStatusLine(_lblAppUpdateStatus, "Failed: " + err, Color.FromRgb(255, 107, 107));
                                }));
                            }
                        );
                    }));
                });
            };

            spSystem.Children.Add(CreateDivider());

            _chkToastNotifications = new CheckBox
            {
                IsChecked = _settingsService.Settings.show_toast_notifications
            };
            spSystem.Children.Add(CreateToggleRow(
                "Toast Notifications",
                "Show floating popup when uploads or downloads finish",
                _chkToastNotifications));

            spSystem.Children.Add(CreateDivider());

            _chkNotifySound = new CheckBox
            {
                IsChecked = _settingsService.Settings.play_notification_sound
            };
            spSystem.Children.Add(CreateToggleRow(
                "Notification Sounds",
                "Play soft cue when peer goes live or finishes",
                _chkNotifySound));

            spSystem.Children.Add(CreateDivider());

            _chkAutoTelemetry = new CheckBox
            {
                IsChecked = _settingsService.Settings.auto_upload_diagnostics
            };
            spSystem.Children.Add(CreateToggleRow(
                "Auto-upload Diagnostics",
                "Send anonymized transfer logs (Beta)",
                _chkAutoTelemetry));

            spSystem.Children.Add(CreateDivider());

            Button btnOpenLogs = new Button
            {
                Content = "View",
                Height = 28,
                MinWidth = 74,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(24, 255, 255, 255), Color.FromArgb(44, 255, 255, 255), Color.FromArgb(65, 255, 255, 255), Colors.White, 7)
            };
            btnOpenLogs.Click += (s, e) =>
            {
                var dlg = new DebugLogDialog { Owner = this };
                dlg.ShowDialog();
            };
            TextBlock lblLogsSubDummy, lblLogsStatusDummy;
            spSystem.Children.Add(CreateActionRow(
                "Process Logs",
                "Inspect real-time croc output & errors",
                out lblLogsSubDummy,
                out lblLogsStatusDummy,
                btnOpenLogs));

            systemCard.Child = spSystem;
            _spTransfersView.Children.Add(systemCard);

            ScrollViewer svSettings = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = Math.Max(340, SystemParameters.WorkArea.Height - 175),
                Margin = new Thickness(0, 0, 0, 14),
                Style = UIStyles.CreateModernScrollViewerStyle(primaryColor),
                Content = _spTransfersView
            };
            sp.Children.Add(svSettings);

            // Clean Footer Actions
            StackPanel spBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button btnCancel = new Button
            {
                Content = "Cancel",
                Width = 84,
                Height = 32,
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(20, 255, 255, 255), Color.FromArgb(38, 255, 255, 255), Color.FromArgb(56, 255, 255, 255), Color.FromRgb(220, 228, 240), 8)
            };
            btnCancel.Click += (s, e) => { DialogResult = false; Close(); };

            Button btnSave = new Button
            {
                Content = "Save",
                Width = 92,
                Height = 32,
                FontSize = 12,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(52, primaryColor.R, primaryColor.G, primaryColor.B), hoverColor, pressColor, Colors.White, 8)
            };
            btnSave.Click += (s, e) =>
            {
                if (isUpload && _txtSecretCode != null)
                {
                    string codeVal = _txtSecretCode.Text.Trim();
                    if (codeVal.Length < 6)
                    {
                        SetStatusLine(_lblCodeError, "Minimum 6 characters required");
                        return;
                    }
                    _settingsService.Settings.code = codeVal;
                }

                if (!isUpload && _chkCustomDir != null)
                {
                    _settingsService.Settings.use_custom_download_dir = _chkCustomDir.IsChecked == true;
                    _settingsService.Settings.custom_download_dir = string.IsNullOrEmpty(_txtDir.Text.Trim()) ? null : _txtDir.Text.Trim();
                }

                if (!isUpload && _chkRenameConflict != null)
                {
                    _settingsService.Settings.download_conflict_policy = (_chkRenameConflict.IsChecked == true) ? "rename" : "overwrite";
                }

                _settingsService.Settings.custom_relay_server = string.IsNullOrEmpty(_txtRelayHost.Text.Trim()) ? null : _txtRelayHost.Text.Trim();
                _settingsService.Settings.custom_relay_password = string.IsNullOrEmpty(_txtRelayPass.Text.Trim()) ? null : _txtRelayPass.Text.Trim();

                if (_chkToastNotifications != null)
                {
                    _settingsService.Settings.show_toast_notifications = _chkToastNotifications.IsChecked == true;
                }

                if (_chkNotifySound != null)
                {
                    _settingsService.Settings.play_notification_sound = _chkNotifySound.IsChecked == true;
                }

                if (isUpload && _chkAutoZipBatches != null)
                {
                    _settingsService.Settings.auto_zip_large_batches = _chkAutoZipBatches.IsChecked == true;
                }

                if (_chkAutoTelemetry != null)
                {
                    _settingsService.Settings.auto_upload_diagnostics = _chkAutoTelemetry.IsChecked == true;
                }

                AppLogger.Log("SettingsDialog: Saved settings (UploadCode: " + _settingsService.Settings.code + ", CustomDir: " + _settingsService.Settings.custom_download_dir + ", Conflict: " + _settingsService.Settings.download_conflict_policy + ", Toast: " + _settingsService.Settings.show_toast_notifications + ", Relay: " + _settingsService.Settings.custom_relay_server + ")");
                DialogResult = true;
                Close();
            };
            UIStyles.AttachHoverGlow(btnSave, primaryColor, 6, 16, 0.3, 0.75);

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
            FontFamily = UIStyles.GetModernFontFamily();
            UIStyles.ApplyModernControlResources(this, Color.FromRgb(0, 210, 245));

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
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
            FontFamily = UIStyles.GetModernFontFamily();
            UIStyles.ApplyModernControlResources(this, Color.FromRgb(0, 210, 245));

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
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
            _txtCode = new TextBox { Text = existing != null ? existing.download_code : "", Height = 32, FontSize = 12.5, Style = UIStyles.CreateRoundedTextBoxStyle(16), Margin = new Thickness(0, 0, 0, 4) };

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

    public class TransferToastWindow : Window
    {
        private static readonly List<TransferToastWindow> _activeToasts = new List<TransferToastWindow>();
        private readonly TranslateTransform _slideTransform = new TranslateTransform(28, 0);
        private DispatcherTimer _autoCloseTimer;
        private bool _isClosing = false;

        public static void ShowToast(Window owner, bool isDownload, string title, string subtitle, string openTargetPath)
        {
            var toast = new TransferToastWindow(owner, isDownload, title, subtitle, openTargetPath);
            toast.Show();
        }

        private static void RepositionToasts()
        {
            Rect workArea = SystemParameters.WorkArea;
            double bottomY = workArea.Bottom - 14;
            for (int i = _activeToasts.Count - 1; i >= 0; i--)
            {
                var t = _activeToasts[i];
                if (t._isClosing) continue;
                double h = t.ActualHeight > 0 ? t.ActualHeight : 88;
                t.Left = workArea.Right - t.Width - 10;
                t.Top = bottomY - h;
                bottomY = t.Top + 6;
            }
        }

        public TransferToastWindow(Window owner, bool isDownload, string itemTitle, string details, string openTargetPath)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Width = 374;
            SizeToContent = SizeToContent.Height;
            FontFamily = UIStyles.GetModernFontFamily();

            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);

            Color accent = isDownload ? Color.FromRgb(56, 214, 145) : Color.FromRgb(168, 118, 255);
            Color glowTint = isDownload ? Color.FromArgb(46, 34, 197, 94) : Color.FromArgb(46, 168, 85, 247);
            Color badgeFill = isDownload ? Color.FromArgb(38, 34, 197, 94) : Color.FromArgb(38, 168, 85, 247);
            Color badgeBorder = isDownload ? Color.FromArgb(95, 74, 222, 128) : Color.FromArgb(95, 192, 132, 252);

            Border card = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromArgb(245, 21, 24, 34)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(14),
                Cursor = Cursors.Hand,
                Opacity = 0,
                RenderTransform = _slideTransform,
                ClipToBounds = true,
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.72, Color = Colors.Black }
            };

            Grid cardLayer = new Grid();
            cardLayer.Children.Add(new Border
            {
                Background = new RadialGradientBrush(glowTint, Colors.Transparent)
                {
                    GradientOrigin = new Point(0.12, 0.2),
                    Center = new Point(0.12, 0.2),
                    RadiusX = 0.75,
                    RadiusY = 0.95
                },
                IsHitTestVisible = false
            });

            Grid contentGrid = new Grid { Margin = new Thickness(13, 12, 11, 12) };
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border iconBadge = new Border
            {
                Width = 38,
                Height = 38,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(badgeFill),
                BorderBrush = new SolidColorBrush(badgeBorder),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = isDownload
                    ? UIStyles.CreateDownloadIcon(new SolidColorBrush(accent), 17)
                    : UIStyles.CreateUploadIcon(new SolidColorBrush(accent), 17)
            };

            StackPanel spText = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 8, 0)
            };
            spText.Children.Add(new TextBlock
            {
                Text = isDownload ? "iMShare • Received" : "iMShare • Uploaded",
                Foreground = new SolidColorBrush(accent),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            });
            spText.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(itemTitle) ? (isDownload ? "File received" : "File sent") : itemTitle,
                Foreground = Brushes.White,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1.5, 0, 1.5)
            });
            if (!string.IsNullOrEmpty(details))
            {
                spText.Children.Add(new TextBlock
                {
                    Text = details,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 189)),
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }

            Button btnClose = new Button
            {
                Content = UIStyles.CreateCloseIcon(new SolidColorBrush(Color.FromRgb(170, 184, 208)), 10),
                Width = 24,
                Height = 24,
                VerticalAlignment = VerticalAlignment.Top,
                ToolTip = "Dismiss",
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(30, 255, 255, 255), Color.FromArgb(50, 255, 255, 255), Colors.White, 6)
            };
            btnClose.Click += (s, e) =>
            {
                e.Handled = true;
                DismissAnimated(card);
            };

            contentGrid.Children.Add(iconBadge);
            Grid.SetColumn(iconBadge, 0);
            contentGrid.Children.Add(spText);
            Grid.SetColumn(spText, 1);
            contentGrid.Children.Add(btnClose);
            Grid.SetColumn(btnClose, 2);

            cardLayer.Children.Add(contentGrid);
            card.Child = cardLayer;
            Content = card;

            card.MouseLeftButtonUp += (s, e) =>
            {
                if (btnClose.IsMouseOver) return;
                try
                {
                    if (isDownload && !string.IsNullOrEmpty(openTargetPath))
                    {
                        if (File.Exists(openTargetPath))
                        {
                            Process.Start("explorer.exe", "/select,\"" + openTargetPath + "\"");
                        }
                        else if (Directory.Exists(openTargetPath))
                        {
                            Process.Start("explorer.exe", "\"" + openTargetPath + "\"");
                        }
                    }
                    else if (owner != null)
                    {
                        if (owner.WindowState == WindowState.Minimized) owner.WindowState = WindowState.Normal;
                        owner.Activate();
                    }
                }
                catch { }
                DismissAnimated(card);
            };

            _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(4800) };
            _autoCloseTimer.Tick += (s, e) =>
            {
                _autoCloseTimer.Stop();
                DismissAnimated(card);
            };

            card.MouseEnter += (s, e) => { if (_autoCloseTimer != null) _autoCloseTimer.Stop(); };
            card.MouseLeave += (s, e) =>
            {
                if (!_isClosing && _autoCloseTimer != null)
                {
                    _autoCloseTimer.Interval = TimeSpan.FromMilliseconds(1800);
                    _autoCloseTimer.Start();
                }
            };

            Loaded += (s, e) =>
            {
                _activeToasts.Add(this);
                RepositionToasts();

                var slideIn = new DoubleAnimation(28, 0, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200));
                _slideTransform.BeginAnimation(TranslateTransform.XProperty, slideIn);
                card.BeginAnimation(UIElement.OpacityProperty, fadeIn);
                _autoCloseTimer.Start();
            };

            Closed += (s, e) =>
            {
                _activeToasts.Remove(this);
                RepositionToasts();
            };
        }

        private void DismissAnimated(Border card)
        {
            if (_isClosing) return;
            _isClosing = true;
            if (_autoCloseTimer != null) _autoCloseTimer.Stop();

            var slideOut = new DoubleAnimation(0, 26, TimeSpan.FromMilliseconds(190))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            var fadeOut = new DoubleAnimation(card.Opacity, 0, TimeSpan.FromMilliseconds(190));
            fadeOut.Completed += (s, e) =>
            {
                try { Close(); } catch { }
            };
            _slideTransform.BeginAnimation(TranslateTransform.XProperty, slideOut);
            card.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }
    }

    public class OfflineDropsDialog : Window
    {
        private readonly string _roomCode;
        private readonly string _crocBin;
        private readonly Action _onChanged;
        private StackPanel _spList;
        private TextBlock _lblEmpty;

        public OfflineDropsDialog(string roomCode, string crocBin, Action onChanged)
        {
            _roomCode = roomCode;
            _crocBin = crocBin;
            _onChanged = onChanged;

            Title = "Active Offline Drops";
            Width = 520;
            Height = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromRgb(21, 24, 34));
            FontFamily = UIStyles.GetModernFontFamily();
            UIStyles.ApplyModernControlResources(this, Color.FromRgb(0, 210, 245));
            SourceInitialized += (s, e) => NativeMethods.ConfigureUnifiedWin11Frame(new WindowInteropHelper(this).Handle);

            var root = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(21, 24, 34)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(65, 0, 210, 245)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 16, 18, 16)
            };
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            header.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            header.Children.Add(new TextBlock
            {
                Text = "My Active Offline Drops",
                Foreground = Brushes.White,
                FontSize = 15.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            var btnClose = new Button
            {
                Content = UIStyles.CreateCloseIcon(Brushes.White, 11),
                Width = 28,
                Height = 28,
                HorizontalAlignment = HorizontalAlignment.Right,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(20, 255, 255, 255), Color.FromArgb(120, 230, 70, 70), Color.FromArgb(160, 230, 70, 70), Colors.White, 14)
            };
            btnClose.Click += (s, e) => Close();
            header.Children.Add(btnClose);
            grid.Children.Add(header);
            Grid.SetRow(header, 0);

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _spList = new StackPanel();
            _lblEmpty = new TextBlock
            {
                Text = "Loading active offline drops...",
                Foreground = new SolidColorBrush(Color.FromRgb(150, 168, 196)),
                FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 40, 0, 0)
            };
            _spList.Children.Add(_lblEmpty);
            scroll.Content = _spList;
            grid.Children.Add(scroll);
            Grid.SetRow(scroll, 1);

            var btnDone = new Button
            {
                Content = "Done",
                Height = 32,
                Width = 96,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(45, 0, 210, 245), Color.FromArgb(85, 0, 210, 245), Color.FromArgb(120, 0, 210, 245), Colors.White, 16)
            };
            btnDone.Click += (s, e) => Close();
            grid.Children.Add(btnDone);
            Grid.SetRow(btnDone, 2);

            root.Child = grid;
            Content = root;
            Loaded += (s, e) => LoadDropsAsync();
        }

        private void LoadDropsAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                long nowSec;
                var drops = OfflineDropService.ListDropsSync(_roomCode, out nowSec);
                Dispatcher.BeginInvoke(new Action(delegate { RenderDrops(drops, nowSec); }));
            });
        }

        private void RenderDrops(List<OfflineDropItem> drops, long nowSec)
        {
            _spList.Children.Clear();
            if (drops == null || drops.Count == 0)
            {
                _lblEmpty.Text = "No active offline uploads.";
                _spList.Children.Add(_lblEmpty);
                return;
            }
            foreach (var d in drops)
            {
                var item = d;
                var card = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(12, 10, 12, 10),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock
                {
                    Text = item.file_name,
                    Foreground = Brushes.White,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                info.Children.Add(new TextBlock
                {
                    Text = SettingsService.FormatFileSize(item.file_size_bytes) + "  •  " + item.RemainingDownloads + "/" + item.max_downloads + " downloads left  •  " + item.FormatRemainingTime(nowSec),
                    Foreground = new SolidColorBrush(Color.FromRgb(155, 175, 205)),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                row.Children.Add(info);
                Grid.SetColumn(info, 0);

                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                var btnCopy = new Button
                {
                    Content = "Copy",
                    Height = 26,
                    Padding = new Thickness(10, 0, 10, 0),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(30, 0, 210, 245), Color.FromArgb(65, 0, 210, 245), Color.FromArgb(95, 0, 210, 245), Color.FromRgb(165, 240, 255), 13)
                };
                btnCopy.Click += (s, e) =>
                {
                    try { Clipboard.SetText(item.share_url); btnCopy.Content = "Copied"; } catch { }
                };
                actions.Children.Add(btnCopy);

                var btnRevoke = new Button
                {
                    Content = "Revoke",
                    Height = 26,
                    Padding = new Thickness(10, 0, 10, 0),
                    Margin = new Thickness(6, 0, 0, 0),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(45, 230, 70, 70), Color.FromArgb(95, 230, 70, 70), Color.FromArgb(145, 230, 70, 70), Color.FromRgb(255, 195, 195), 13)
                };
                btnRevoke.Click += (s, e) =>
                {
                    btnRevoke.IsEnabled = false;
                    btnRevoke.Content = "...";
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        OfflineDropService.RevokeDropSync(item.drop_id, item.revoke_id, _crocBin);
                        if (_onChanged != null) { try { _onChanged(); } catch { } }
                        LoadDropsAsync();
                    });
                };
                actions.Children.Add(btnRevoke);

                row.Children.Add(actions);
                Grid.SetColumn(actions, 1);
                card.Child = row;
                _spList.Children.Add(card);
            }
        }
    }

    public class OfflinePickerDialog : Window
    {
        public List<OfflineDropItem> SelectedDrops { get; private set; }
        public bool TryLiveRequested { get; private set; }
        private readonly List<CheckBox> _checks = new List<CheckBox>();
        private Button _btnDownload;

        public OfflinePickerDialog(string friendCode, List<OfflineDropItem> drops, long nowSec, bool showConnectLive = false)
        {
            SelectedDrops = new List<OfflineDropItem>();
            Title = "Offline Files Available";
            Width = 500;
            Height = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromRgb(21, 24, 34));
            FontFamily = UIStyles.GetModernFontFamily();
            UIStyles.ApplyModernControlResources(this, Color.FromRgb(0, 210, 245));
            SourceInitialized += (s, e) => NativeMethods.ConfigureUnifiedWin11Frame(new WindowInteropHelper(this).Handle);

            var root = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(21, 24, 34)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(65, 0, 210, 245)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 16, 18, 16)
            };
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            header.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            var spTitle = new StackPanel();
            spTitle.Children.Add(new TextBlock
            {
                Text = "Offline Files from " + (string.IsNullOrEmpty(friendCode) ? "Friend" : friendCode),
                Foreground = Brushes.White,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold
            });
            spTitle.Children.Add(new TextBlock
            {
                Text = "Pick one or multiple files to download now",
                Foreground = new SolidColorBrush(Color.FromRgb(150, 170, 200)),
                FontSize = 11.5,
                Margin = new Thickness(0, 2, 0, 0)
            });
            header.Children.Add(spTitle);
            var btnClose = new Button
            {
                Content = UIStyles.CreateCloseIcon(Brushes.White, 11),
                Width = 28,
                Height = 28,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(20, 255, 255, 255), Color.FromArgb(120, 230, 70, 70), Color.FromArgb(160, 230, 70, 70), Colors.White, 14)
            };
            btnClose.Click += (s, e) => { DialogResult = false; Close(); };
            header.Children.Add(btnClose);
            grid.Children.Add(header);
            Grid.SetRow(header, 0);

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var spList = new StackPanel();
            if (drops != null)
            {
                foreach (var d in drops)
                {
                    var item = d;
                    var card = new Border
                    {
                        CornerRadius = new CornerRadius(10),
                        Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(12, 9, 12, 9),
                        Margin = new Thickness(0, 0, 0, 8),
                        Cursor = Cursors.Hand
                    };
                    var row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var chk = new CheckBox
                    {
                        IsChecked = true,
                        Tag = item,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 10, 0)
                    };
                    chk.Checked += (s, e) => UpdateBtnCount();
                    chk.Unchecked += (s, e) => UpdateBtnCount();
                    _checks.Add(chk);
                    row.Children.Add(chk);
                    Grid.SetColumn(chk, 0);

                    var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    info.Children.Add(new TextBlock
                    {
                        Text = item.file_name,
                        Foreground = Brushes.White,
                        FontSize = 13,
                        FontWeight = FontWeights.SemiBold,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    info.Children.Add(new TextBlock
                    {
                        Text = SettingsService.FormatFileSize(item.file_size_bytes) + "  •  " + item.RemainingDownloads + " downloads left  •  " + item.FormatRemainingTime(nowSec),
                        Foreground = new SolidColorBrush(Color.FromRgb(155, 175, 205)),
                        FontSize = 11.5,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                    row.Children.Add(info);
                    Grid.SetColumn(info, 1);

                    card.MouseLeftButtonDown += (s, e) =>
                    {
                        if (e.OriginalSource == chk) return;
                        chk.IsChecked = !(chk.IsChecked == true);
                    };
                    card.Child = row;
                    spList.Children.Add(card);
                }
            }
            scroll.Content = spList;
            grid.Children.Add(scroll);
            Grid.SetRow(scroll, 1);

            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            if (showConnectLive)
            {
                var btnLive = new Button
                {
                    Content = "Connect Live",
                    Height = 32,
                    Padding = new Thickness(14, 0, 14, 0),
                    Margin = new Thickness(0, 0, 8, 0),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(40, 138, 92, 246), Color.FromArgb(75, 138, 92, 246), Color.FromArgb(110, 138, 92, 246), Color.FromRgb(210, 190, 255), 16)
                };
                btnLive.Click += (s, e) => { TryLiveRequested = true; DialogResult = false; Close(); };
                footer.Children.Add(btnLive);
            }
            var btnCancel = new Button
            {
                Content = "Cancel",
                Height = 32,
                Padding = new Thickness(16, 0, 16, 0),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(24, 255, 255, 255), Color.FromArgb(45, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromRgb(210, 222, 240), 16)
            };
            btnCancel.Click += (s, e) => { DialogResult = false; Close(); };
            footer.Children.Add(btnCancel);

            _btnDownload = new Button
            {
                Content = "Download Selected",
                Height = 32,
                Padding = new Thickness(18, 0, 18, 0),
                Margin = new Thickness(8, 0, 0, 0),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Style = UIStyles.CreatePillButtonStyle(Color.FromArgb(65, 0, 210, 245), Color.FromArgb(105, 0, 210, 245), Color.FromArgb(145, 0, 210, 245), Colors.White, 16)
            };
            _btnDownload.Click += (s, e) =>
            {
                SelectedDrops.Clear();
                foreach (var c in _checks)
                {
                    if (c.IsChecked == true && c.Tag is OfflineDropItem) SelectedDrops.Add((OfflineDropItem)c.Tag);
                }
                DialogResult = SelectedDrops.Count > 0;
                Close();
            };
            footer.Children.Add(_btnDownload);
            UpdateBtnCount();

            grid.Children.Add(footer);
            Grid.SetRow(footer, 2);

            root.Child = grid;
            Content = root;
        }

        private void UpdateBtnCount()
        {
            if (_btnDownload == null) return;
            int cnt = 0;
            foreach (var c in _checks) { if (c.IsChecked == true) cnt++; }
            _btnDownload.Content = cnt > 0 ? ("Download Selected (" + cnt + ")") : "Select files";
            _btnDownload.IsEnabled = cnt > 0;
        }
    }
    #endregion
}
