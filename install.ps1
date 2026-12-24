<#
.SYNOPSIS
    One-line installer for WallpaperLockSync (per-user, no administrator privileges required).
.EXAMPLE
    irm https://raw.githubusercontent.com/EtorS/WallpaperLockSync/main/install.ps1 | iex
.EXAMPLE
    & ([scriptblock]::Create((irm https://raw.githubusercontent.com/EtorS/WallpaperLockSync/main/install.ps1))) -Silent
#>
[CmdletBinding()]
param(
    [switch]$Silent,
    [int]$Monitor = -1,
    [string]$Version = "latest"
)

$ErrorActionPreference = "Stop"
$repo = "EtorS/WallpaperLockSync"

if ($Version -eq "latest") {
    $url = "https://github.com/$repo/releases/latest/download/WallpaperLockSync.exe"
} else {
    $url = "https://github.com/$repo/releases/download/$Version/WallpaperLockSync.exe"
}

$tmpExe = Join-Path $env:TEMP "WallpaperLockSync-download.exe"
Write-Host "Downloading WallpaperLockSync ($Version) from GitHub..." -ForegroundColor Cyan
Invoke-WebRequest -Uri $url -OutFile $tmpExe -UseBasicParsing

$installArgs = @("--install", "--quiet")
if ($Silent) { $installArgs += "--silent" }
if ($Monitor -ge 0) { $installArgs += @("--monitor", "$Monitor") }

Write-Host "Installing to $env:LOCALAPPDATA\WallpaperLockSync and enabling Windows autostart..." -ForegroundColor Cyan
$proc = Start-Process -FilePath $tmpExe -ArgumentList $installArgs -Wait -PassThru
Remove-Item -Path $tmpExe -Force -ErrorAction SilentlyContinue

if ($proc.ExitCode -ne 0) {
    throw "Installation failed with exit code $($proc.ExitCode)"
}

Write-Host "WallpaperLockSync installed and running!" -ForegroundColor Green
Write-Host "Your lock screen will now automatically stay in sync with your desktop wallpaper."
