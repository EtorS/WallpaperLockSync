using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Storage;
using Windows.System.UserProfile;

[assembly: AssemblyTitle("WallpaperLockSync")]
[assembly: AssemblyDescription("Automatically syncs the Windows 10/11 Lock Screen with your Desktop Wallpaper.")]
[assembly: AssemblyProduct("WallpaperLockSync")]
[assembly: AssemblyCopyright("Copyright (c) 2026 EtorS")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace WallpaperLockSync
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint monitorIndex);
        uint GetMonitorDevicePathCount();
        RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
    }

    [ComImport]
    [Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
    internal class DesktopWallpaperCom
    {
    }

    internal static class NativeMethods
    {
        [DllImport("user32.dll")]
        internal static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        internal static extern IntPtr SetProcessDpiAwarenessContext(IntPtr dpiContext);

        internal static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        internal static void EnableHiDpi()
        {
            try
            {
                SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }
    }

    internal sealed class AppOptions
    {
        public bool Once;
        public bool Silent;
        public bool Install;
        public bool Uninstall;
        public bool Quiet;
        public bool Help;
        public int MonitorIndex = -1; // -1 = automatic (unified or primary monitor)

        public static AppOptions Parse(string[] args)
        {
            AppOptions opt = new AppOptions();
            if (args == null) return opt;

            for (int i = 0; i < args.Length; i++)
            {
                string a = (args[i] ?? "").Trim();
                if (string.Equals(a, "--once", StringComparison.OrdinalIgnoreCase))
                    opt.Once = true;
                else if (string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(a, "--no-tray", StringComparison.OrdinalIgnoreCase))
                    opt.Silent = true;
                else if (string.Equals(a, "--install", StringComparison.OrdinalIgnoreCase))
                    opt.Install = true;
                else if (string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase))
                    opt.Uninstall = true;
                else if (string.Equals(a, "--quiet", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(a, "/quiet", StringComparison.OrdinalIgnoreCase))
                    opt.Quiet = true;
                else if (string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(a, "/?", StringComparison.OrdinalIgnoreCase))
                    opt.Help = true;
                else if (string.Equals(a, "--monitor", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    int idx;
                    if (int.TryParse(args[i + 1], out idx) && idx >= 0)
                    {
                        opt.MonitorIndex = idx;
                        i++;
                    }
                }
            }
            return opt;
        }
    }

    internal sealed class SettingChangeWindow : NativeWindow, IDisposable
    {
        private const int WM_SETTINGCHANGE = 0x001A;
        private const int SPI_SETDESKWALLPAPER = 0x0014;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        private readonly Action<string> _onChange;

        public SettingChangeWindow(Action<string> onChange)
        {
            _onChange = onChange;
            CreateParams cp = new CreateParams();
            cp.Caption = "WallpaperLockSyncMsgWindow";
            cp.ExStyle = WS_EX_TOOLWINDOW;
            cp.X = 0;
            cp.Y = 0;
            cp.Width = 0;
            cp.Height = 0;
            // Top-level invisible window (NOT HWND_MESSAGE) so it receives WM_SETTINGCHANGE broadcasts.
            CreateHandle(cp);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_SETTINGCHANGE)
            {
                int wp = m.WParam.ToInt32();
                string section = m.LParam != IntPtr.Zero ? Marshal.PtrToStringUni(m.LParam) : null;
                if (wp == SPI_SETDESKWALLPAPER ||
                    string.IsNullOrEmpty(section) ||
                    string.Equals(section, "WindowsThemeElement", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(section, "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                {
                    _onChange("WM_SETTINGCHANGE(wParam=" + wp + ", section=" + (section ?? "<null>") + ")");
                }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }
    }

    internal static class InstallHelper
    {
        internal const string AppName = "WallpaperLockSync";
        internal const string AppVersion = "1.0.0";
        internal const string RepoUrl = "https://github.com/EtorS/WallpaperLockSync";
        internal const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WallpaperLockSync";
        internal const string MutexName = @"Local\WallpaperLockSync_SingleInstance";
        internal const string ExitEventName = @"Local\WallpaperLockSync_ExitSignal";

        internal static string GetInstallDir()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppName);
        }

        internal static string GetInstalledExePath()
        {
            return Path.Combine(GetInstallDir(), AppName + ".exe");
        }

        internal static string GetStartMenuShortcutPath()
        {
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            return Path.Combine(programs, AppName + ".lnk");
        }

        internal static bool IsAutostartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        internal static void SetAutostart(bool enabled, string exePath, bool silent, int monitorIndex)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (key == null) return;
                if (enabled)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.Append('"').Append(exePath).Append('"');
                    if (silent) sb.Append(" --silent");
                    if (monitorIndex >= 0) sb.Append(" --monitor ").Append(monitorIndex);
                    key.SetValue(AppName, sb.ToString(), RegistryValueKind.String);
                }
                else
                {
                    if (key.GetValue(AppName) != null)
                    {
                        key.DeleteValue(AppName, false);
                    }
                }
            }
        }

        internal static void RegisterUninstallEntry(string installDir, string exePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath))
                {
                    if (key == null) return;
                    key.SetValue("DisplayName", AppName, RegistryValueKind.String);
                    key.SetValue("DisplayVersion", AppVersion, RegistryValueKind.String);
                    key.SetValue("Publisher", "EtorS", RegistryValueKind.String);
                    key.SetValue("URLInfoAbout", RepoUrl, RegistryValueKind.String);
                    key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
                    key.SetValue("DisplayIcon", exePath, RegistryValueKind.String);
                    key.SetValue("UninstallString", "\"" + exePath + "\" --uninstall", RegistryValueKind.String);
                    key.SetValue("QuietUninstallString", "\"" + exePath + "\" --uninstall --quiet", RegistryValueKind.String);
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    key.SetValue("EstimatedSize", 128, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        internal static void RemoveUninstallEntry()
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, false);
            }
            catch { }
        }

        internal static void CreateStartMenuShortcut(string exePath, bool silent, int monitorIndex)
        {
            try
            {
                string lnkPath = GetStartMenuShortcutPath();
                string args = "";
                if (silent) args += "--silent ";
                if (monitorIndex >= 0) args += "--monitor " + monitorIndex + " ";
                args = args.Trim();

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                try
                {
                    object shortcut = shellType.InvokeMember(
                        "CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                    Type scType = shortcut.GetType();
                    scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
                    scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { args });
                    scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(exePath) });
                    scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { exePath + ",0" });
                    scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "Sync Windows Lock Screen with Desktop Wallpaper" });
                    scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                }
                finally
                {
                    try { Marshal.ReleaseComObject(shell); } catch { }
                }
            }
            catch { }
        }

        internal static void RemoveStartMenuShortcut()
        {
            try
            {
                string lnkPath = GetStartMenuShortcutPath();
                if (File.Exists(lnkPath)) File.Delete(lnkPath);
            }
            catch { }
        }

        internal static void StopOtherInstances()
        {
            // Ask running instance to exit gracefully so its tray icon disappears cleanly.
            try
            {
                EventWaitHandle ev = EventWaitHandle.OpenExisting(ExitEventName);
                try
                {
                    ev.Set();
                }
                finally
                {
                    ev.Dispose();
                }
                Thread.Sleep(600);
            }
            catch { }

            int myPid = Process.GetCurrentProcess().Id;
            Process[] procs = Process.GetProcessesByName(AppName);
            foreach (Process p in procs)
            {
                try
                {
                    if (p.Id == myPid) continue;
                    if (!p.WaitForExit(1500))
                    {
                        p.Kill();
                        p.WaitForExit(1500);
                    }
                }
                catch { }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }
        }

        internal static int RunSelfInstall(AppOptions options)
        {
            try
            {
                string installDir = GetInstallDir();
                string targetExe = GetInstalledExePath();
                string currentExe = Application.ExecutablePath;

                StopOtherInstances();
                Directory.CreateDirectory(installDir);

                if (!string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(targetExe), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(currentExe, targetExe, true);
                }

                SetAutostart(true, targetExe, options.Silent, options.MonitorIndex);
                RegisterUninstallEntry(installDir, targetExe);
                CreateStartMenuShortcut(targetExe, options.Silent, options.MonitorIndex);

                StringBuilder launchArgs = new StringBuilder();
                if (options.Silent) launchArgs.Append("--silent ");
                if (options.MonitorIndex >= 0) launchArgs.Append("--monitor ").Append(options.MonitorIndex);

                ProcessStartInfo psi = new ProcessStartInfo(targetExe, launchArgs.ToString().Trim());
                psi.UseShellExecute = true;
                Process.Start(psi);

                if (!options.Quiet)
                {
                    MessageBox.Show(
                        "WallpaperLockSync has been installed and started.\n\n" +
                        "Install location: " + installDir + "\n" +
                        "Autostart: Enabled (Windows logon)\n\n" +
                        "Your lock screen will now automatically stay in sync with your desktop wallpaper.",
                        "WallpaperLockSync Installed",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (!options.Quiet)
                {
                    MessageBox.Show("Installation failed:\n" + ex.Message, "WallpaperLockSync", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return 1;
            }
        }

        internal static int RunSelfUninstall(AppOptions options)
        {
            if (!options.Quiet)
            {
                DialogResult res = MessageBox.Show(
                    "Uninstall WallpaperLockSync and stop syncing your lock screen with your desktop wallpaper?",
                    "Uninstall WallpaperLockSync",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (res != DialogResult.Yes) return 0;
            }

            try
            {
                StopOtherInstances();
                SetAutostart(false, "", false, -1);
                RemoveStartMenuShortcut();
                RemoveUninstallEntry();

                string installDir = GetInstallDir();
                if (Directory.Exists(installDir))
                {
                    // Schedule delayed folder removal after this process exits (handles self-deletion cleanly).
                    string cmd = "/C ping 127.0.0.1 -n 3 > nul & rmdir /S /Q \"" + installDir + "\"";
                    ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", cmd);
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    Process.Start(psi);
                }

                if (!options.Quiet)
                {
                    MessageBox.Show(
                        "WallpaperLockSync has been uninstalled.",
                        "WallpaperLockSync",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (!options.Quiet)
                {
                    MessageBox.Show("Uninstall failed:\n" + ex.Message, "WallpaperLockSync", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return 1;
            }
        }
    }

    internal sealed class SyncAppContext : ApplicationContext
    {
        private readonly string _appDir;
        private readonly string _logPath;
        private readonly string _themesDir;
        private readonly AppOptions _options;
        private readonly SettingChangeWindow _msgWindow;
        private readonly Control _invoker;
        private readonly FileSystemWatcher _watcher;
        private readonly System.Windows.Forms.Timer _debounceTimer;
        private readonly System.Windows.Forms.Timer _fallbackTimer;
        private readonly EventWaitHandle _exitEvent;
        private readonly RegisteredWaitHandle _exitWaitReg;

        private NotifyIcon _trayIcon;
        private ToolStripMenuItem _statusItem;
        private ToolStripMenuItem _pauseItem;
        private ToolStripMenuItem _autostartItem;

        private readonly object _syncLock = new object();
        private readonly object _logLock = new object();
        private bool _isSyncing;
        private bool _pendingResync;
        private bool _isPaused;
        private string _lastSyncedSignature;
        private string _pendingReason;

        public SyncAppContext(string appDir, AppOptions options, bool watchMode)
        {
            _appDir = appDir;
            _options = options;
            _logPath = Path.Combine(appDir, "sync.log");
            _themesDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Windows", "Themes");

            if (!watchMode)
            {
                return;
            }

            Log("Started WallpaperLockSync v" + InstallHelper.AppVersion +
                " (PID=" + Process.GetCurrentProcess().Id +
                ", Silent=" + _options.Silent +
                ", Monitor=" + _options.MonitorIndex + ")");

            _invoker = new Control();
            IntPtr _ = _invoker.Handle; // Create handle on UI thread for BeginInvoke

            _debounceTimer = new System.Windows.Forms.Timer();
            _debounceTimer.Interval = 600;
            _debounceTimer.Tick += OnDebounceTick;

            _fallbackTimer = new System.Windows.Forms.Timer();
            _fallbackTimer.Interval = 5000;
            _fallbackTimer.Tick += OnFallbackTick;

            _msgWindow = new SettingChangeWindow(ScheduleSync);
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            if (Directory.Exists(_themesDir))
            {
                try
                {
                    _watcher = new FileSystemWatcher(_themesDir, "TranscodedWallpaper");
                    _watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime;
                    _watcher.Changed += OnThemeFileChanged;
                    _watcher.Created += OnThemeFileChanged;
                    _watcher.Renamed += OnThemeFileRenamed;
                    _watcher.EnableRaisingEvents = true;
                }
                catch (Exception ex)
                {
                    Log("FileSystemWatcher init warning: " + ex.Message);
                }
            }

            // Allow installer/uninstaller to request a clean exit (removes tray icon without ghosting)
            try
            {
                _exitEvent = new EventWaitHandle(false, EventResetMode.ManualReset, InstallHelper.ExitEventName);
                _exitWaitReg = ThreadPool.RegisterWaitForSingleObject(_exitEvent, OnExternalExitSignal, null, -1, true);
            }
            catch { }

            if (!_options.Silent)
            {
                SetupTrayIcon();
            }

            InitializeAndSyncStartup();
            _fallbackTimer.Start();
        }

        private void SetupTrayIcon()
        {
            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem headerItem = new ToolStripMenuItem("WallpaperLockSync v" + InstallHelper.AppVersion);
            headerItem.Enabled = false;
            menu.Items.Add(headerItem);

            _statusItem = new ToolStripMenuItem("Status: Checking...");
            _statusItem.Enabled = false;
            menu.Items.Add(_statusItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem syncNowItem = new ToolStripMenuItem("Sync Now");
            syncNowItem.Click += delegate
            {
                _lastSyncedSignature = null;
                TriggerSyncAsync("Tray-SyncNow", 0);
            };
            menu.Items.Add(syncNowItem);

            _pauseItem = new ToolStripMenuItem("Pause Sync");
            _pauseItem.Click += delegate
            {
                _isPaused = !_isPaused;
                _pauseItem.Text = _isPaused ? "Resume Sync" : "Pause Sync";
                if (_isPaused)
                {
                    UpdateTrayStatus("Paused", null);
                    Log("Sync paused by user.");
                }
                else
                {
                    Log("Sync resumed by user.");
                    TriggerSyncAsync("Tray-Resume", 0);
                }
            };
            menu.Items.Add(_pauseItem);

            _autostartItem = new ToolStripMenuItem("Start with Windows");
            _autostartItem.CheckOnClick = false;
            _autostartItem.Checked = InstallHelper.IsAutostartEnabled();
            _autostartItem.Click += delegate
            {
                bool next = !InstallHelper.IsAutostartEnabled();
                try
                {
                    InstallHelper.SetAutostart(next, Application.ExecutablePath, _options.Silent, _options.MonitorIndex);
                    _autostartItem.Checked = next;
                    Log("Autostart " + (next ? "enabled" : "disabled") + " via tray.");
                }
                catch (Exception ex)
                {
                    Log("Autostart toggle failed: " + ex.Message);
                }
            };
            menu.Items.Add(_autostartItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem openLogItem = new ToolStripMenuItem("Open Log");
            openLogItem.Click += delegate
            {
                try
                {
                    if (!File.Exists(_logPath)) File.WriteAllText(_logPath, "");
                    Process.Start(new ProcessStartInfo(_logPath) { UseShellExecute = true });
                }
                catch { }
            };
            menu.Items.Add(openLogItem);

            ToolStripMenuItem githubItem = new ToolStripMenuItem("Project Page (GitHub)");
            githubItem.Click += delegate
            {
                try { Process.Start(new ProcessStartInfo(InstallHelper.RepoUrl) { UseShellExecute = true }); } catch { }
            };
            menu.Items.Add(githubItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += delegate { ExitThread(); };
            menu.Items.Add(exitItem);

            menu.Opening += delegate
            {
                if (_autostartItem != null)
                {
                    _autostartItem.Checked = InstallHelper.IsAutostartEnabled();
                }
            };

            Icon icon = null;
            try
            {
                icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = icon ?? SystemIcons.Application;
            _trayIcon.Text = "WallpaperLockSync";
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += delegate
            {
                _lastSyncedSignature = null;
                TriggerSyncAsync("Tray-DoubleClick", 0);
            };
            _trayIcon.Visible = true;
        }

        private void UpdateTrayStatus(string statusText, string filePath)
        {
            if (_trayIcon == null || _invoker == null || _invoker.IsDisposed) return;

            Action update = delegate
            {
                if (_statusItem != null)
                {
                    string display = statusText;
                    if (!string.IsNullOrEmpty(filePath))
                    {
                        string name = Path.GetFileName(filePath);
                        if (name.Length > 34) name = name.Substring(0, 31) + "...";
                        display = statusText + ": " + name;
                    }
                    _statusItem.Text = display;
                }

                if (_trayIcon != null)
                {
                    string tip = "WallpaperLockSync";
                    if (!string.IsNullOrEmpty(filePath))
                    {
                        tip = "WallpaperLockSync - " + Path.GetFileName(filePath);
                    }
                    else if (!string.IsNullOrEmpty(statusText))
                    {
                        tip = "WallpaperLockSync (" + statusText + ")";
                    }
                    if (tip.Length > 63) tip = tip.Substring(0, 60) + "...";
                    _trayIcon.Text = tip;
                }
            };

            try
            {
                if (_invoker.InvokeRequired) _invoker.BeginInvoke(update);
                else update();
            }
            catch { }
        }

        private void OnExternalExitSignal(object state, bool timedOut)
        {
            if (timedOut) return;
            Log("Received external exit signal; shutting down cleanly.");
            try
            {
                if (_invoker != null && !_invoker.IsDisposed)
                {
                    _invoker.BeginInvoke(new Action(ExitThread));
                }
                else
                {
                    ExitThread();
                }
            }
            catch { }
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.Desktop || e.Category == UserPreferenceCategory.General)
            {
                ScheduleSync("UserPreferenceChanged(" + e.Category + ")");
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.SessionLogon)
            {
                ScheduleSync("SessionSwitch(" + e.Reason + ")");
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                ScheduleSync("PowerMode(Resume)");
            }
        }

        private void OnThemeFileChanged(object sender, FileSystemEventArgs e)
        {
            ScheduleSync("FileSystemWatcher(" + e.ChangeType + ")");
        }

        private void OnThemeFileRenamed(object sender, RenamedEventArgs e)
        {
            ScheduleSync("FileSystemWatcher(Renamed)");
        }

        private void ScheduleSync(string reason)
        {
            if (_isPaused || _invoker == null || _invoker.IsDisposed)
            {
                return;
            }

            try
            {
                if (_invoker.InvokeRequired)
                {
                    _invoker.BeginInvoke(new Action<string>(RestartDebounce), reason);
                }
                else
                {
                    RestartDebounce(reason);
                }
            }
            catch (Exception ex)
            {
                Log("ScheduleSync error: " + ex.Message);
            }
        }

        private void RestartDebounce(string reason)
        {
            _pendingReason = reason;
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        private void OnDebounceTick(object sender, EventArgs e)
        {
            _debounceTimer.Stop();
            if (_isPaused) return;
            string reason = _pendingReason ?? "Debounce";
            _pendingReason = null;
            TriggerSyncAsync(reason, 0);
        }

        private void OnFallbackTick(object sender, EventArgs e)
        {
            if (_isPaused) return;
            string sourcePath;
            string signature = ComputeCurrentSignature(out sourcePath);
            if (!string.IsNullOrEmpty(signature) && !string.Equals(signature, _lastSyncedSignature, StringComparison.Ordinal))
            {
                TriggerSyncAsync("FallbackPoll", 0);
            }
        }

        private void InitializeAndSyncStartup()
        {
            Task.Run(async () =>
            {
                try
                {
                    if (IsLockScreenPolicyBlocked())
                    {
                        Log("Warning: Lock screen changes are blocked by Group Policy (NoChangingLockScreen=1).");
                        UpdateTrayStatus("Blocked by Policy", null);
                        return;
                    }

                    string sourcePath;
                    string signature = ComputeCurrentSignature(out sourcePath);
                    if (string.IsNullOrEmpty(sourcePath))
                    {
                        Log("Startup: no active image wallpaper detected (solid color or unavailable).");
                        UpdateTrayStatus("Solid color / None", null);
                        return;
                    }

                    string currentLock = GetCurrentLockScreenPath();
                    if (!string.IsNullOrEmpty(currentLock) &&
                        string.Equals(NormalizePath(currentLock), NormalizePath(sourcePath), StringComparison.OrdinalIgnoreCase) &&
                        !IsSpotlightLockScreenEnabled())
                    {
                        _lastSyncedSignature = signature;
                        Log("Startup: lockscreen already matches desktop wallpaper (" + sourcePath + ").");
                        UpdateTrayStatus("Synced", sourcePath);
                        return;
                    }

                    Log("Startup: syncing lockscreen (" + (currentLock ?? "<unknown>") + " -> " + sourcePath + ")...");
                    await SyncNowAsync("Startup");
                }
                catch (Exception ex)
                {
                    Log("Startup check error: " + ex.Message);
                }
            });
        }

        private void TriggerSyncAsync(string reason, int delayMs)
        {
            Task.Run(async () =>
            {
                if (delayMs > 0)
                {
                    await Task.Delay(delayMs);
                }
                await SyncNowAsync(reason);
            });
        }

        public async Task<bool> SyncNowAsync(string reason)
        {
            if (IsLockScreenPolicyBlocked())
            {
                Log("Skipped [" + reason + "]: blocked by Group Policy (NoChangingLockScreen=1).");
                UpdateTrayStatus("Blocked by Policy", null);
                return false;
            }

            lock (_syncLock)
            {
                if (_isSyncing)
                {
                    _pendingResync = true;
                    return false;
                }
                _isSyncing = true;
            }

            try
            {
                bool updated = false;
                while (true)
                {
                    string sourcePath;
                    string signature = ComputeCurrentSignature(out sourcePath);

                    if (string.IsNullOrEmpty(sourcePath))
                    {
                        UpdateTrayStatus("Solid color / None", null);
                    }
                    else if (!string.Equals(signature, _lastSyncedSignature, StringComparison.Ordinal))
                    {
                        bool ok = await ApplyLockScreenWithRetryAsync(sourcePath, reason);
                        if (ok)
                        {
                            _lastSyncedSignature = signature;
                            updated = true;
                            UpdateTrayStatus("Synced", sourcePath);
                        }
                        else
                        {
                            UpdateTrayStatus("Sync failed (see log)", null);
                        }
                    }

                    lock (_syncLock)
                    {
                        if (_pendingResync)
                        {
                            _pendingResync = false;
                            reason = "PendingResync";
                            continue;
                        }
                        _isSyncing = false;
                        break;
                    }
                }
                return updated;
            }
            catch (Exception ex)
            {
                Log("SyncNowAsync error: " + ex.Message);
                lock (_syncLock)
                {
                    _isSyncing = false;
                    _pendingResync = false;
                }
                return false;
            }
        }

        private static Task<T> AwaitOp<T>(IAsyncOperation<T> op)
        {
            TaskCompletionSource<T> tcs = new TaskCompletionSource<T>();
            op.Completed = delegate(IAsyncOperation<T> asyncInfo, AsyncStatus status)
            {
                if (status == AsyncStatus.Completed)
                {
                    try { tcs.TrySetResult(asyncInfo.GetResults()); }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                }
                else if (status == AsyncStatus.Canceled)
                {
                    tcs.TrySetCanceled();
                }
                else
                {
                    tcs.TrySetException(asyncInfo.ErrorCode ?? new Exception("WinRT IAsyncOperation failed: " + status));
                }
            };
            return tcs.Task;
        }

        private static Task AwaitAction(IAsyncAction action)
        {
            TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
            action.Completed = delegate(IAsyncAction asyncInfo, AsyncStatus status)
            {
                if (status == AsyncStatus.Completed)
                {
                    tcs.TrySetResult(true);
                }
                else if (status == AsyncStatus.Canceled)
                {
                    tcs.TrySetCanceled();
                }
                else
                {
                    tcs.TrySetException(asyncInfo.ErrorCode ?? new Exception("WinRT IAsyncAction failed: " + status));
                }
            };
            return tcs.Task;
        }

        private async Task<bool> ApplyLockScreenWithRetryAsync(string sourcePath, string reason)
        {
            EnsurePictureLockScreenMode();

            for (int attempt = 1; attempt <= 2; attempt++)
            {
                bool failed = false;
                try
                {
                    string targetPath = PrepareTargetFile(sourcePath);
                    StorageFile file = await AwaitOp(StorageFile.GetFileFromPathAsync(targetPath));
                    await AwaitAction(LockScreen.SetImageFileAsync(file));
                    Log("Synced lockscreen [" + reason + "]: " + sourcePath +
                        (string.Equals(targetPath, sourcePath, StringComparison.OrdinalIgnoreCase) ? "" : " (via cache " + targetPath + ")"));
                    return true;
                }
                catch (Exception ex)
                {
                    Log("Attempt " + attempt + " failed for " + sourcePath + ": " + ex.Message);
                    failed = true;
                }

                if (failed && attempt == 1)
                {
                    await Task.Delay(600);
                    try
                    {
                        string cached = CopyToLocalCache(sourcePath);
                        if (!string.IsNullOrEmpty(cached))
                        {
                            StorageFile file = await AwaitOp(StorageFile.GetFileFromPathAsync(cached));
                            await AwaitAction(LockScreen.SetImageFileAsync(file));
                            Log("Synced lockscreen via fallback copy [" + reason + "]: " + sourcePath + " -> " + cached);
                            return true;
                        }
                    }
                    catch (Exception ex2)
                    {
                        Log("Fallback copy attempt failed: " + ex2.Message);
                    }
                }
            }
            return false;
        }

        private static bool IsLockScreenPolicyBlocked()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\Personalization", false))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("NoChangingLockScreen");
                        if (v is int && (int)v == 1) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool IsSpotlightLockScreenEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", false))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("RotatingLockScreenEnabled");
                        if (v is int && (int)v == 1) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private void EnsurePictureLockScreenMode()
        {
            // On fresh Windows 10/11 installs, Lock Screen defaults to Windows Spotlight (RotatingLockScreenEnabled=1),
            // which overrides static lock screen images unless switched to Picture mode (0).
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", true))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("RotatingLockScreenEnabled");
                        if (v is int && (int)v != 0)
                        {
                            key.SetValue("RotatingLockScreenEnabled", 0, RegistryValueKind.DWord);
                            Log("Disabled Windows Spotlight on Lock Screen so synced picture is displayed.");
                        }
                    }
                }
            }
            catch { }
        }

        private string PrepareTargetFile(string sourcePath)
        {
            string ext = Path.GetExtension(sourcePath);
            if (!string.IsNullOrEmpty(ext) && IsSupportedImageExtension(ext))
            {
                return sourcePath;
            }
            return CopyToLocalCache(sourcePath);
        }

        private string CopyToLocalCache(string sourcePath)
        {
            string ext = DetectImageExtension(sourcePath);
            string cachePath = Path.Combine(_appDir, "cached_lockscreen" + ext);
            using (FileStream src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (FileStream dst = new FileStream(cachePath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.CopyTo(dst);
            }
            return cachePath;
        }

        private static bool IsSupportedImageExtension(string ext)
        {
            switch (ext.ToLowerInvariant())
            {
                case ".jpg":
                case ".jpeg":
                case ".png":
                case ".bmp":
                case ".webp":
                case ".gif":
                case ".tif":
                case ".tiff":
                case ".jfif":
                    return true;
                default:
                    return false;
            }
        }

        private static string DetectImageExtension(string path)
        {
            try
            {
                byte[] header = new byte[12];
                int read;
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    read = fs.Read(header, 0, header.Length);
                }
                if (read >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47)
                    return ".png";
                if (read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
                    return ".jpg";
                if (read >= 2 && header[0] == 0x42 && header[1] == 0x4D)
                    return ".bmp";
                if (read >= 6 && header[0] == 0x47 && header[1] == 0x49 && header[2] == 0x46)
                    return ".gif";
                if (read >= 12 && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46 &&
                    header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50)
                    return ".webp";
            }
            catch { }

            string ext = Path.GetExtension(path);
            if (!string.IsNullOrEmpty(ext) && IsSupportedImageExtension(ext))
                return ext.ToLowerInvariant();
            return ".jpg";
        }

        private string ComputeCurrentSignature(out string resolvedPath)
        {
            resolvedPath = ResolveCurrentWallpaperPath();
            if (string.IsNullOrEmpty(resolvedPath) || !File.Exists(resolvedPath))
            {
                resolvedPath = null;
                return null;
            }

            try
            {
                FileInfo fi = new FileInfo(resolvedPath);
                return NormalizePath(resolvedPath).ToLowerInvariant() + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
            }
            catch
            {
                return NormalizePath(resolvedPath).ToLowerInvariant();
            }
        }

        private string ResolveCurrentWallpaperPath()
        {
            // 1. Try IDesktopWallpaper COM interface (accurate for Picture, Slideshow, Spotlight, multi-monitor)
            string comPath = TryGetWallpaperViaCom(_options != null ? _options.MonitorIndex : -1);
            if (!string.IsNullOrEmpty(comPath) && File.Exists(comPath))
            {
                return comPath;
            }

            string regWallpaper = null;
            byte[] transcodedCache = null;
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
            {
                if (key != null)
                {
                    regWallpaper = key.GetValue("WallPaper") as string;
                    transcodedCache = key.GetValue("TranscodedImageCache") as byte[];
                }
            }

            // 2. Try HKCU\Control Panel\Desktop\WallPaper
            if (!string.IsNullOrEmpty(regWallpaper) &&
                !regWallpaper.EndsWith("TranscodedWallpaper", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(regWallpaper))
            {
                return regWallpaper;
            }

            // 3. Try decoding HKCU\Control Panel\Desktop\TranscodedImageCache (UTF-16LE starting at offset 24)
            if (transcodedCache != null && transcodedCache.Length > 26)
            {
                string decoded = Encoding.Unicode.GetString(transcodedCache, 24, transcodedCache.Length - 24);
                int nullIdx = decoded.IndexOf('\0');
                if (nullIdx >= 0)
                {
                    decoded = decoded.Substring(0, nullIdx);
                }
                if (!string.IsNullOrEmpty(decoded) && File.Exists(decoded))
                {
                    return decoded;
                }
            }

            // Check Solid Color mode (BackgroundType == 1) with empty wallpaper path
            using (RegistryKey wpKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers"))
            {
                if (wpKey != null)
                {
                    object bgType = wpKey.GetValue("BackgroundType");
                    if (bgType is int && (int)bgType == 1 && string.IsNullOrEmpty(regWallpaper))
                    {
                        return null;
                    }
                }
            }

            // 4. Fallback to %APPDATA%\Microsoft\Windows\Themes\TranscodedWallpaper
            string transcodedFile = Path.Combine(_themesDir, "TranscodedWallpaper");
            if (File.Exists(transcodedFile))
            {
                return transcodedFile;
            }

            return null;
        }

        private static string TryGetWallpaperViaCom(int requestedMonitorIndex)
        {
            IDesktopWallpaper com = null;
            try
            {
                com = (IDesktopWallpaper)new DesktopWallpaperCom();
                uint count = com.GetMonitorDevicePathCount();

                // If caller explicitly selected a monitor index, honor it first.
                if (requestedMonitorIndex >= 0 && (uint)requestedMonitorIndex < count)
                {
                    string monId = com.GetMonitorDevicePathAt((uint)requestedMonitorIndex);
                    if (!string.IsNullOrEmpty(monId))
                    {
                        try
                        {
                            string p = com.GetWallpaper(monId);
                            if (!string.IsNullOrEmpty(p)) return p;
                        }
                        catch { }
                    }
                }

                // Unified wallpaper across all monitors
                try
                {
                    string unified = com.GetWallpaper(null);
                    if (!string.IsNullOrEmpty(unified)) return unified;
                }
                catch { }

                // Multi-monitor with distinct wallpapers: prefer primary monitor (rect.Left == 0 && rect.Top == 0)
                string fallback = null;
                for (uint i = 0; i < count; i++)
                {
                    string monId = com.GetMonitorDevicePathAt(i);
                    if (string.IsNullOrEmpty(monId)) continue;
                    string p = null;
                    try { p = com.GetWallpaper(monId); } catch { }
                    if (string.IsNullOrEmpty(p)) continue;

                    if (fallback == null) fallback = p;
                    try
                    {
                        RECT r = com.GetMonitorRECT(monId);
                        if (r.Left == 0 && r.Top == 0) return p;
                    }
                    catch { }
                }
                return fallback;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (com != null)
                {
                    try { Marshal.ReleaseComObject(com); } catch { }
                }
            }
        }

        private static string GetCurrentLockScreenPath()
        {
            try
            {
                Uri uri = LockScreen.OriginalImageFile;
                return uri != null ? uri.LocalPath : null;
            }
            catch
            {
                return null;
            }
        }

        private static string NormalizePath(string path)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch
            {
                return path;
            }
        }

        private void Log(string message)
        {
            lock (_logLock)
            {
                try
                {
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine;
                    if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 65536)
                    {
                        string[] lines = File.ReadAllLines(_logPath);
                        int keep = Math.Min(100, lines.Length);
                        string[] tail = new string[keep];
                        Array.Copy(lines, lines.Length - keep, tail, 0, keep);
                        File.WriteAllLines(_logPath, tail);
                    }
                    File.AppendAllText(_logPath, line, Encoding.UTF8);
                }
                catch { }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;

                if (_exitWaitReg != null) { try { _exitWaitReg.Unregister(null); } catch { } }
                if (_exitEvent != null) { try { _exitEvent.Dispose(); } catch { } }
                if (_trayIcon != null)
                {
                    try { _trayIcon.Visible = false; } catch { }
                    _trayIcon.Dispose();
                }
                if (_fallbackTimer != null) _fallbackTimer.Dispose();
                if (_debounceTimer != null) _debounceTimer.Dispose();
                if (_watcher != null) _watcher.Dispose();
                if (_msgWindow != null) _msgWindow.Dispose();
                if (_invoker != null) _invoker.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            NativeMethods.EnableHiDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            AppOptions options = AppOptions.Parse(args);

            if (options.Help)
            {
                MessageBox.Show(
                    "WallpaperLockSync v" + InstallHelper.AppVersion + "\n" +
                    "Automatically syncs your Windows 10/11 Lock Screen with your Desktop Wallpaper.\n\n" +
                    "Usage:\n" +
                    "  WallpaperLockSync.exe                Run in background with tray icon\n" +
                    "  WallpaperLockSync.exe --silent       Run in background without tray icon\n" +
                    "  WallpaperLockSync.exe --once         Sync once and exit\n" +
                    "  WallpaperLockSync.exe --monitor <N>  Use monitor index N (multi-monitor)\n" +
                    "  WallpaperLockSync.exe --install      Install for current user & enable autostart\n" +
                    "  WallpaperLockSync.exe --uninstall    Uninstall & remove autostart\n",
                    "WallpaperLockSync",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return 0;
            }

            if (options.Uninstall)
            {
                return InstallHelper.RunSelfUninstall(options);
            }

            if (options.Install)
            {
                return InstallHelper.RunSelfInstall(options);
            }

            string appDir = InstallHelper.GetInstallDir();
            Directory.CreateDirectory(appDir);

            if (options.Once)
            {
                using (SyncAppContext ctx = new SyncAppContext(appDir, options, false))
                {
                    bool ok = ctx.SyncNowAsync("CLI-Once").GetAwaiter().GetResult();
                    return ok ? 0 : 1;
                }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, InstallHelper.MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                using (SyncAppContext ctx = new SyncAppContext(appDir, options, true))
                {
                    Application.Run(ctx);
                }
            }
            return 0;
        }
    }
}
