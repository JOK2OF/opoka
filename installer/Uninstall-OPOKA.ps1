<#
.SYNOPSIS Removes OPOKA installed by Install-OPOKA.ps1.
.DESCRIPTION Removes the program, Start menu shortcut and uninstall entry. Your OPOKA data
             (%APPDATA%\OPOKA: history, presets, benchmarks, logs) is kept unless -RemoveData is given.
             Restore any OPOKA changes from Backup & Restore BEFORE uninstalling if you want them undone.
#>
param([switch]$RemoveData, [string]$InstallDir = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
Get-Process OPOKA -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$InstallDir*" } | Stop-Process -Force
Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'OPOKA.lnk') -ErrorAction SilentlyContinue
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\OPOKA' -Recurse -ErrorAction SilentlyContinue
if ($RemoveData) { Remove-Item (Join-Path $env:APPDATA 'OPOKA') -Recurse -Force -ErrorAction SilentlyContinue }
# The script lives inside the install folder: delete it from a detached process after we exit.
Start-Process cmd.exe -ArgumentList "/c timeout /t 2 >nul & rmdir /s /q `"$InstallDir`"" -WindowStyle Hidden
Write-Host 'OPOKA removed.'
