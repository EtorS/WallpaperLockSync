<#
.SYNOPSIS
    Builds WallpaperLockSync.exe and WallpaperLockSync-Setup.exe using the built-in Windows .NET Framework compiler.
.DESCRIPTION
    Zero external SDKs required. Compiles AnyCPU binaries targeting Windows 10 (1809+) and Windows 11.
#>
[CmdletBinding()]
param(
    [string]$OutDir = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $root "dist"
}
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$wm = "C:\Windows\System32\WinMetadata"
$csc = Join-Path $fw "csc.exe"

if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}
foreach ($md in @("Windows.Foundation.winmd", "Windows.Storage.winmd", "Windows.System.winmd")) {
    $p = Join-Path $wm $md
    if (-not (Test-Path $p)) {
        throw "Required Windows metadata not found: $p (Windows 10/11 required)"
    }
}

$icon = Join-Path $root "assets\app.ico"
$appExe = Join-Path $OutDir "WallpaperLockSync.exe"
$setupExe = Join-Path $OutDir "WallpaperLockSync-Setup.exe"

Write-Host "Building WallpaperLockSync.exe..."
& $csc `
    /nologo `
    /target:winexe `
    /optimize+ `
    /platform:anycpu `
    /warnaserror- `
    /win32icon:"$icon" `
    /out:"$appExe" `
    /r:"$fw\System.dll" `
    /r:"$fw\System.Drawing.dll" `
    /r:"$fw\System.Windows.Forms.dll" `
    /r:"$fw\System.Runtime.dll" `
    /r:"$fw\System.Runtime.InteropServices.WindowsRuntime.dll" `
    /r:"$fw\System.Threading.Tasks.dll" `
    /r:"$wm\Windows.Foundation.winmd" `
    /r:"$wm\Windows.Storage.winmd" `
    /r:"$wm\Windows.System.winmd" `
    "$root\src\WallpaperLockSync.cs"

if ($LASTEXITCODE -ne 0) {
    throw "WallpaperLockSync.exe compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Building WallpaperLockSync-Setup.exe (embedding WallpaperLockSync.exe)..."
& $csc `
    /nologo `
    /target:winexe `
    /optimize+ `
    /platform:anycpu `
    /warnaserror- `
    /win32icon:"$icon" `
    /resource:"$appExe,WallpaperLockSync.exe" `
    /out:"$setupExe" `
    /r:"$fw\System.dll" `
    /r:"$fw\System.Drawing.dll" `
    /r:"$fw\System.Windows.Forms.dll" `
    "$root\src\Setup.cs"

if ($LASTEXITCODE -ne 0) {
    throw "WallpaperLockSync-Setup.exe compilation failed with exit code $LASTEXITCODE"
}

# Generate SHA256SUMS.txt
$hashes = @()
foreach ($file in @($appExe, $setupExe)) {
    $h = (Get-FileHash -Path $file -Algorithm SHA256).Hash.ToLowerInvariant()
    $hashes += "$h  $(Split-Path -Leaf $file)"
}
$hashes | Set-Content -Path (Join-Path $OutDir "SHA256SUMS.txt") -Encoding Ascii

Get-ChildItem $OutDir | Select-Object Name, Length | Format-Table -AutoSize
Write-Host "Build completed successfully."
