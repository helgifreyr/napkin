#Requires -Version 5.1
# Builds Scratchpad.exe and installs it per-user (no admin):
#   exe        -> %LOCALAPPDATA%\Programs\Scratchpad\Scratchpad.exe
#   Start menu -> Scratchpad
#   autostart  -> HKCU Run key (on by default for a fresh install; toggle from the tray menu)
# Notes and settings live in %APPDATA%\Scratchpad and are never touched by (un)install.
param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'

$appDir  = Join-Path $env:LOCALAPPDATA 'Programs\Scratchpad'
$exe     = Join-Path $appDir 'Scratchpad.exe'
$built   = Join-Path $PSScriptRoot 'bin\Scratchpad.exe'
$menuLnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Scratchpad.lnk'
$runKey  = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function Stop-Scratchpad {
    $procs = @(Get-Process Scratchpad -ErrorAction SilentlyContinue)
    if ($procs) {
        # Ask it to save and exit cleanly, then force it if it doesn't.
        $signaller = @($built, $exe) | Where-Object { Test-Path $_ } | Select-Object -First 1
        if ($signaller) { Start-Process $signaller -ArgumentList '--quit' -Wait }
        $procs | Wait-Process -Timeout 5 -ErrorAction SilentlyContinue
        $procs | Where-Object { -not $_.HasExited } | Stop-Process -Force
    }
    # The old PowerShell-based version
    Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
        Where-Object CommandLine -match 'Scratchpad\.ps1' |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
}

function Remove-LegacyLaunchers {
    $startup = [Environment]::GetFolderPath('Startup')
    Get-ChildItem $startup -Filter '*.lnk' -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like '*LaunchPad*' -or $_.Name -eq 'Scratchpad.lnk' } |
        ForEach-Object { Remove-Item $_.FullName -Force; Write-Host "Removed old launcher: $($_.Name)" }
}

if ($Uninstall) {
    Stop-Scratchpad
    Remove-LegacyLaunchers
    Remove-ItemProperty $runKey -Name Scratchpad -ErrorAction SilentlyContinue
    Remove-Item $menuLnk -Force -ErrorAction SilentlyContinue
    Remove-Item $appDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "Uninstalled. Notes and settings are kept in $env:APPDATA\Scratchpad"
    return
}

& (Join-Path $PSScriptRoot 'build.ps1')

$freshInstall = -not (Test-Path $exe)
Stop-Scratchpad
Remove-LegacyLaunchers

New-Item -ItemType Directory -Force $appDir | Out-Null
Copy-Item $built $exe -Force

$sh  = New-Object -ComObject WScript.Shell
$lnk = $sh.CreateShortcut($menuLnk)
$lnk.TargetPath       = $exe
$lnk.WorkingDirectory = $appDir
$lnk.Description      = 'Floating scratchpad'
$lnk.Save()

if ($freshInstall) { Set-ItemProperty $runKey -Name Scratchpad -Value "`"$exe`"" }

Start-Process $exe
Write-Host "Installed $exe"
