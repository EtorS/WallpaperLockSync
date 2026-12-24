<p align="center">
  <img src="assets/icon.png" alt="WallpaperLockSync Logo" width="110" />
</p>

<h1 align="center">WallpaperLockSync</h1>

<p align="center">
  <strong>Automatically keep your Windows 10 / 11 Lock Screen in sync with your Desktop Wallpaper.</strong>
</p>

<p align="center">
  <a href="https://github.com/EtorS/WallpaperLockSync/releases/latest">
    <img src="https://img.shields.io/github/v/release/EtorS/WallpaperLockSync?style=flat-square&color=10b981" alt="Latest Release" />
  </a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0ea5e9?style=flat-square" alt="Windows 10 | 11" />
  <img src="https://img.shields.io/badge/dependencies-none%20(~65%20KB)-6366f1?style=flat-square" alt="Zero Dependencies" />
  <a href="LICENSE">
    <img src="https://img.shields.io/github/license/EtorS/WallpaperLockSync?style=flat-square" alt="MIT License" />
  </a>
</p>

---

Windows lets you change your desktop wallpaper in one click, yet leaves your lock screen stuck on an old image. **WallpaperLockSync** is a tiny (~65 KB), native Windows utility that watches for desktop wallpaper changes in real time and mirrors them to your lock screen automatically — with zero external runtimes and no administrator privileges required.

## ✨ Features

- **Instant sync** — detects wallpaper changes in under a second from Windows Settings, File Explorer (*Set as desktop background*), Photos app, browsers, slideshows, Windows Spotlight, and third-party wallpaper switchers.
- **Universal Windows 10 & 11 support** — AnyCPU binary targeting built-in `.NET Framework 4.x` + native WinRT APIs (`Windows.System.UserProfile.LockScreen`). Works on Home, Pro, and Enterprise (x64, x86, ARM64) with **zero dependencies**.
- **No admin rights needed** — per-user installation into `%LOCALAPPDATA%\WallpaperLockSync` with standard Windows *Settings → Apps* uninstall support.
- **Smart edge-case handling:**
  - Automatically switches Lock Screen out of *Windows Spotlight* mode on fresh Windows installs so your synced image actually appears.
  - Multi-monitor aware: uses unified wallpaper, primary monitor, or a specific `--monitor <N>`.
  - Handles extensionless files (e.g., `TranscodedWallpaper`) via magic-byte detection (PNG/JPEG/BMP/WebP/GIF) and cloud-synced folders (OneDrive, Dropbox, Google Drive) with retry + local cache fallback.
  - Gracefully skips Solid Color backgrounds and detects corporate Group Policy locks (`NoChangingLockScreen`).
- **Unobtrusive UX** — clean system tray icon with *Sync Now*, *Pause/Resume*, *Start with Windows* toggle, and *Open Log*, or fully headless mode via `--silent`.

---

## 🚀 Installation

### Option 1 — Windows Installer (Recommended)

1. Download **`WallpaperLockSync-Setup.exe`** from the [**Latest Release**](https://github.com/EtorS/WallpaperLockSync/releases/latest).
2. Double-click to install (per-user, no UAC prompt).
3. Choose whether to start with Windows, add a Start Menu shortcut, or run silently without a tray icon.

### Option 2 — PowerShell One-Liner

```powershell
irm https://raw.githubusercontent.com/EtorS/WallpaperLockSync/main/install.ps1 | iex
```

To install in completely silent mode (no system tray icon):

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/EtorS/WallpaperLockSync/main/install.ps1))) -Silent
```

### Option 3 — Portable Executable

Download **`WallpaperLockSync.exe`** from the [**Latest Release**](https://github.com/EtorS/WallpaperLockSync/releases/latest) and run it from any folder.

---

## ⚙️ Command-Line Options

### `WallpaperLockSync.exe`

| Flag | Description |
| :--- | :--- |
| *(none)* | Run in background with system tray icon |
| `--silent` / `--no-tray` | Run completely headless in background (no tray icon) |
| `--once` | Sync the current desktop wallpaper to the lock screen once and exit |
| `--monitor <N>` | Mirror the wallpaper of monitor index `N` (0-based) on multi-monitor setups |
| `--install` | Install to `%LOCALAPPDATA%\WallpaperLockSync`, enable autostart, register in Installed Apps, and launch |
| `--uninstall` | Stop running instance, remove autostart, Start Menu shortcut, Installed Apps entry, and files |
| `--quiet` | Suppress confirmation/status message boxes during `--install` or `--uninstall` |
| `--help` / `-h` | Display usage dialog |

### `WallpaperLockSync-Setup.exe`

| Flag | Description |
| :--- | :--- |
| *(none)* | Launch interactive GUI installer / updater / uninstaller |
| `/S` / `--quiet` | Unattended install (autostart + Start Menu shortcut + launch) |
| `/S --silent` | Unattended install configured for headless mode (no tray icon) |
| `/S --uninstall` | Unattended uninstall |

---

## 🖥️ System Tray Menu

Right-clicking the tray icon provides quick controls:

- **Status** — displays the currently synced wallpaper filename (or `Paused` / `Blocked by Policy`)
- **Sync Now** *(also double-click tray icon)* — forces an immediate lock screen sync
- **Pause Sync / Resume Sync** — temporarily pauses syncing without closing the app
- **Start with Windows** — toggles `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\WallpaperLockSync`
- **Open Log** — opens `%LOCALAPPDATA%\WallpaperLockSync\sync.log` (auto-trimmed at 64 KB)
- **Exit** — stops the background process cleanly

---

## 🔧 How It Works

```
Desktop Wallpaper Change
  ├── WM_SETTINGCHANGE (SPI_SETDESKWALLPAPER / WindowsThemeElement)
  ├── SystemEvents.UserPreferenceChanged / SessionUnlock / PowerResume
  ├── FileSystemWatcher (%APPDATA%\Microsoft\Windows\Themes\TranscodedWallpaper)
  └── 5s safety signature check (path + mtime + size)
           │
           ▼  (600 ms debounce + single-flight lock)
Resolve Active Wallpaper Path
  1. IDesktopWallpaper COM (unified → primary monitor → fallback)
  2. HKCU\Control Panel\Desktop\WallPaper
  3. HKCU\Control Panel\Desktop\TranscodedImageCache (UTF-16LE @ offset 24)
  4. %APPDATA%\Microsoft\Windows\Themes\TranscodedWallpaper (magic-byte extension detection)
           │
           ▼
Apply via Native WinRT API
  Windows.Storage.StorageFile.GetFileFromPathAsync
  Windows.System.UserProfile.LockScreen.SetImageFileAsync
```

---

## 🛠️ Building from Source

No Visual Studio or external SDK is required — `build.ps1` compiles directly using the built-in Windows `.NET Framework 4.x` C# compiler (`csc.exe`) and Windows system metadata (`C:\Windows\System32\WinMetadata\*.winmd`):

```powershell
git clone https://github.com/EtorS/WallpaperLockSync.git
cd WallpaperLockSync
.\build.ps1
```

Compiled outputs are placed in `dist/`:
- `dist\WallpaperLockSync.exe`
- `dist\WallpaperLockSync-Setup.exe`
- `dist\SHA256SUMS.txt`

---

## 🗑️ Uninstalling

- **Windows Settings:** *Settings → Apps → Installed apps → WallpaperLockSync → Uninstall*
- **Setup GUI:** Re-run `WallpaperLockSync-Setup.exe` and click **Uninstall**
- **Command line:**
  ```powershell
  & "$env:LOCALAPPDATA\WallpaperLockSync\WallpaperLockSync.exe" --uninstall
  ```

---

## ❓ Troubleshooting

- **Windows SmartScreen warning on first run:** Because the open-source binary is not code-signed with an EV certificate, Windows SmartScreen may show *"Windows protected your PC"*. Click **More info → Run anyway**, verify the file against `SHA256SUMS.txt`, or compile from source in 2 seconds with `.\build.ps1`.
- **Lock screen still doesn't change:** Open `sync.log` from the tray menu. On corporate/managed devices, Group Policy (`HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization\NoChangingLockScreen = 1`) prevents any user-level app from modifying the lock screen.

---

## 📄 License

Distributed under the [MIT License](LICENSE).
