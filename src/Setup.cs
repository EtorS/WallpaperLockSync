using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("WallpaperLockSync Setup")]
[assembly: AssemblyDescription("Per-user installer for WallpaperLockSync (Windows 10/11)")]
[assembly: AssemblyProduct("WallpaperLockSync")]
[assembly: AssemblyCopyright("Copyright (c) 2026 EtorS")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace WallpaperLockSyncSetup
{
    internal static class NativeMethods
    {
        [DllImport("user32.dll")]
        internal static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        internal static extern IntPtr SetProcessDpiAwarenessContext(IntPtr dpiContext);

        internal static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        internal static void EnableHiDpi()
        {
            try { SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); }
            catch { try { SetProcessDPIAware(); } catch { } }
        }
    }

    internal static class InstallerCore
    {
        internal const string AppName = "WallpaperLockSync";
        internal const string AppVersion = "1.0.0";
        internal const string RepoUrl = "https://github.com/EtorS/WallpaperLockSync";
        internal const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WallpaperLockSync";
        internal const string ExitEventName = @"Local\WallpaperLockSync_ExitSignal";

        internal static string InstallDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppName);
            }
        }

        internal static string TargetExe
        {
            get { return Path.Combine(InstallDir, AppName + ".exe"); }
        }

        internal static string StartMenuShortcut
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    AppName + ".lnk");
            }
        }

        internal static bool IsInstalled()
        {
            return File.Exists(TargetExe);
        }

        internal static void StopRunningApp()
        {
            try
            {
                EventWaitHandle ev = EventWaitHandle.OpenExisting(ExitEventName);
                try { ev.Set(); }
                finally { ev.Dispose(); }
                Thread.Sleep(600);
            }
            catch { }

            Process[] procs = Process.GetProcessesByName(AppName);
            foreach (Process p in procs)
            {
                try
                {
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

        internal static void Install(bool autostart, bool createShortcut, bool silentTray, bool launchNow)
        {
            StopRunningApp();
            Directory.CreateDirectory(InstallDir);

            using (Stream res = Assembly.GetExecutingAssembly().GetManifestResourceStream("WallpaperLockSync.exe"))
            {
                if (res == null)
                    throw new InvalidOperationException("Embedded WallpaperLockSync.exe payload not found.");

                using (FileStream fs = new FileStream(TargetExe, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    res.CopyTo(fs);
                }
            }

            string runArgs = silentTray ? " --silent" : "";

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (key != null)
                {
                    if (autostart)
                        key.SetValue(AppName, "\"" + TargetExe + "\"" + runArgs, RegistryValueKind.String);
                    else if (key.GetValue(AppName) != null)
                        key.DeleteValue(AppName, false);
                }
            }

            if (createShortcut)
                CreateShortcut(TargetExe, silentTray ? "--silent" : "");
            else if (File.Exists(StartMenuShortcut))
                try { File.Delete(StartMenuShortcut); } catch { }

            using (RegistryKey ukey = Registry.CurrentUser.CreateSubKey(UninstallKeyPath))
            {
                if (ukey != null)
                {
                    ukey.SetValue("DisplayName", AppName, RegistryValueKind.String);
                    ukey.SetValue("DisplayVersion", AppVersion, RegistryValueKind.String);
                    ukey.SetValue("Publisher", "EtorS", RegistryValueKind.String);
                    ukey.SetValue("URLInfoAbout", RepoUrl, RegistryValueKind.String);
                    ukey.SetValue("InstallLocation", InstallDir, RegistryValueKind.String);
                    ukey.SetValue("DisplayIcon", TargetExe, RegistryValueKind.String);
                    ukey.SetValue("UninstallString", "\"" + TargetExe + "\" --uninstall", RegistryValueKind.String);
                    ukey.SetValue("QuietUninstallString", "\"" + TargetExe + "\" --uninstall --quiet", RegistryValueKind.String);
                    ukey.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    ukey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    ukey.SetValue("EstimatedSize", 128, RegistryValueKind.DWord);
                }
            }

            if (launchNow)
            {
                ProcessStartInfo psi = new ProcessStartInfo(TargetExe, silentTray ? "--silent" : "");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
        }

        internal static void Uninstall()
        {
            StopRunningApp();

            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
            {
                if (key != null && key.GetValue(AppName) != null)
                    key.DeleteValue(AppName, false);
            }

            try { if (File.Exists(StartMenuShortcut)) File.Delete(StartMenuShortcut); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, false); } catch { }

            if (Directory.Exists(InstallDir))
            {
                try { Directory.Delete(InstallDir, true); }
                catch { }
            }
        }

        private static void CreateShortcut(string exePath, string args)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                try
                {
                    object sc = shellType.InvokeMember(
                        "CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { StartMenuShortcut });
                    Type scType = sc.GetType();
                    scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { exePath });
                    scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { args });
                    scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(exePath) });
                    scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { exePath + ",0" });
                    scType.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "Sync Windows Lock Screen with Desktop Wallpaper" });
                    scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                }
                finally
                {
                    try { Marshal.ReleaseComObject(shell); } catch { }
                }
            }
            catch { }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly CheckBox _chkAutostart;
        private readonly CheckBox _chkShortcut;
        private readonly CheckBox _chkSilent;
        private readonly Button _btnInstall;
        private readonly Button _btnUninstall;
        private readonly Button _btnClose;
        private readonly Label _lblStatus;

        public SetupForm()
        {
            Text = "WallpaperLockSync Setup";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(460, 320);
            BackColor = Color.FromArgb(248, 250, 252);
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            // Header panel
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 82;
            header.BackColor = Color.White;
            Controls.Add(header);

            PictureBox pic = new PictureBox();
            pic.Size = new Size(48, 48);
            pic.Location = new Point(20, 17);
            pic.SizeMode = PictureBoxSizeMode.Zoom;
            try
            {
                Icon ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ico != null) pic.Image = ico.ToBitmap();
            }
            catch { }
            header.Controls.Add(pic);

            Label lblTitle = new Label();
            lblTitle.Text = "WallpaperLockSync  v" + InstallerCore.AppVersion;
            lblTitle.Font = new Font("Segoe UI Semibold", 13f, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(15, 23, 42);
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(82, 16);
            header.Controls.Add(lblTitle);

            Label lblSub = new Label();
            lblSub.Text = "Automatically keeps your Windows 10/11 lock screen synced with your wallpaper.";
            lblSub.Font = new Font("Segoe UI", 8.75f);
            lblSub.ForeColor = Color.FromArgb(71, 85, 105);
            lblSub.Size = new Size(360, 36);
            lblSub.Location = new Point(82, 42);
            header.Controls.Add(lblSub);

            Panel sepTop = new Panel();
            sepTop.Dock = DockStyle.Bottom;
            sepTop.Height = 1;
            sepTop.BackColor = Color.FromArgb(226, 232, 240);
            header.Controls.Add(sepTop);

            // Body options
            Label lblDest = new Label();
            lblDest.Text = "Install location (per-user, no admin required):\n" + InstallerCore.InstallDir;
            lblDest.ForeColor = Color.FromArgb(51, 65, 85);
            lblDest.Font = new Font("Segoe UI", 8.5f);
            lblDest.Location = new Point(22, 98);
            lblDest.Size = new Size(416, 36);
            Controls.Add(lblDest);

            _chkAutostart = new CheckBox();
            _chkAutostart.Text = "Start automatically with Windows";
            _chkAutostart.Checked = true;
            _chkAutostart.AutoSize = true;
            _chkAutostart.Location = new Point(24, 144);
            Controls.Add(_chkAutostart);

            _chkShortcut = new CheckBox();
            _chkShortcut.Text = "Create Start Menu shortcut";
            _chkShortcut.Checked = true;
            _chkShortcut.AutoSize = true;
            _chkShortcut.Location = new Point(24, 172);
            Controls.Add(_chkShortcut);

            _chkSilent = new CheckBox();
            _chkSilent.Text = "Run silently in background (hide system tray icon)";
            _chkSilent.Checked = false;
            _chkSilent.AutoSize = true;
            _chkSilent.Location = new Point(24, 200);
            Controls.Add(_chkSilent);

            _lblStatus = new Label();
            _lblStatus.Location = new Point(24, 232);
            _lblStatus.Size = new Size(412, 24);
            _lblStatus.Font = new Font("Segoe UI", 8.5f, FontStyle.Italic);
            _lblStatus.ForeColor = Color.FromArgb(15, 118, 110);
            Controls.Add(_lblStatus);

            // Footer buttons
            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = 56;
            footer.BackColor = Color.White;
            Controls.Add(footer);

            Panel sepBot = new Panel();
            sepBot.Dock = DockStyle.Top;
            sepBot.Height = 1;
            sepBot.BackColor = Color.FromArgb(226, 232, 240);
            footer.Controls.Add(sepBot);

            _btnUninstall = new Button();
            _btnUninstall.Text = "Uninstall";
            _btnUninstall.Size = new Size(92, 32);
            _btnUninstall.Location = new Point(20, 12);
            _btnUninstall.FlatStyle = FlatStyle.System;
            _btnUninstall.Click += OnUninstallClick;
            footer.Controls.Add(_btnUninstall);

            _btnInstall = new Button();
            _btnInstall.Text = "Install";
            _btnInstall.Size = new Size(100, 32);
            _btnInstall.Location = new Point(246, 12);
            _btnInstall.FlatStyle = FlatStyle.System;
            _btnInstall.Click += OnInstallClick;
            footer.Controls.Add(_btnInstall);

            _btnClose = new Button();
            _btnClose.Text = "Cancel";
            _btnClose.Size = new Size(86, 32);
            _btnClose.Location = new Point(354, 12);
            _btnClose.FlatStyle = FlatStyle.System;
            _btnClose.Click += delegate { Close(); };
            footer.Controls.Add(_btnClose);

            AcceptButton = _btnInstall;
            CancelButton = _btnClose;

            RefreshInstalledState();
        }

        private void RefreshInstalledState()
        {
            bool installed = InstallerCore.IsInstalled();
            _btnUninstall.Visible = installed;
            _btnInstall.Text = installed ? "Update" : "Install";
            _lblStatus.Text = installed
                ? "Already installed — click Update to reinstall or Uninstall to remove."
                : "Ready to install. Windows 10 & Windows 11 supported.";
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            _btnInstall.Enabled = false;
            _btnUninstall.Enabled = false;
            try
            {
                InstallerCore.Install(_chkAutostart.Checked, _chkShortcut.Checked, _chkSilent.Checked, true);
                MessageBox.Show(
                    "WallpaperLockSync has been installed and is now running!\n\n" +
                    "Change your desktop wallpaper anytime and your lock screen will automatically follow.",
                    "Installation Complete",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Installation failed:\n" + ex.Message, "Setup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _btnInstall.Enabled = true;
                _btnUninstall.Enabled = true;
            }
        }

        private void OnUninstallClick(object sender, EventArgs e)
        {
            DialogResult r = MessageBox.Show(
                "Remove WallpaperLockSync and disable automatic lock screen syncing?",
                "Confirm Uninstall",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;

            try
            {
                InstallerCore.Uninstall();
                MessageBox.Show("WallpaperLockSync has been uninstalled.", "Uninstall Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshInstalledState();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Uninstall failed:\n" + ex.Message, "Setup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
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

            bool quiet = false;
            bool silentTray = false;
            bool uninstall = false;

            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "--quiet", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "/quiet", StringComparison.OrdinalIgnoreCase))
                        quiet = true;
                    else if (string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(a, "--no-tray", StringComparison.OrdinalIgnoreCase))
                        silentTray = true;
                    else if (string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase))
                        uninstall = true;
                }
            }

            if (quiet)
            {
                try
                {
                    if (uninstall)
                        InstallerCore.Uninstall();
                    else
                        InstallerCore.Install(true, true, silentTray, true);
                    return 0;
                }
                catch
                {
                    return 1;
                }
            }

            Application.Run(new SetupForm());
            return 0;
        }
    }
}
