<#
.SYNOPSIS  Per-user installer for OPOKA (no administrator rights needed).
.DESCRIPTION Copies OPOKA.exe to %LOCALAPPDATA%\Programs\OPOKA, adds a Start menu shortcut and an
             entry in Settings › Apps (HKCU uninstall key). Run it from the folder containing OPOKA.exe.
#>
param(
  [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\OPOKA'),
  [switch]$NoStartMenu,   # for testing
  [switch]$NoRegister     # for testing
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'OPOKA.exe'
if (-not (Test-Path $src)) { throw "OPOKA.exe not found next to this script ($PSScriptRoot)." }
if (Get-Process OPOKA -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $InstallDir 'OPOKA.exe') }) { throw 'Close OPOKA before installing.' }

New-Item -ItemType Directory -Force $InstallDir | Out-Null
Copy-Item $src $InstallDir -Force
Copy-Item (Join-Path $PSScriptRoot 'Uninstall-OPOKA.ps1') $InstallDir -Force
$exe = Join-Path $InstallDir 'OPOKA.exe'
$version = (Get-Item $exe).VersionInfo.ProductVersion

if (-not $NoStartMenu) {
  $lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'OPOKA.lnk'
  $sh = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
  $sh.TargetPath = $exe; $sh.WorkingDirectory = $InstallDir; $sh.IconLocation = "$exe,0"; $sh.Description = 'OPOKA — Windows Performance & Customization Suite'
  $sh.Save()
}
if (-not $NoRegister) {
  $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\OPOKA'
  New-Item $key -Force | Out-Null
  $uninstall = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $InstallDir 'Uninstall-OPOKA.ps1')`""
  @{ DisplayName = 'OPOKA'; DisplayVersion = $version; Publisher = 'OPOKA'; DisplayIcon = $exe; InstallLocation = $InstallDir
     UninstallString = $uninstall; NoModify = 1; NoRepair = 1; EstimatedSize = [int]((Get-Item $exe).Length / 1KB) }.GetEnumerator() |
    ForEach-Object { New-ItemProperty $key -Name $_.Key -Value $_.Value -PropertyType ($(if ($_.Value -is [int]) {'DWord'} else {'String'})) -Force | Out-Null }
}
Write-Host "OPOKA $version installed to $InstallDir"
