#Requires -Version 5.1
# Builds Napkin.exe and installs it per-user (no admin):
#   exe        -> %LOCALAPPDATA%\Programs\Napkin\Napkin.exe
#   Start menu -> Napkin
#   autostart  -> HKCU Run key (on by default for a fresh install; toggle from the tray menu)
# Notes and settings live in %APPDATA%\Napkin and are never touched by (un)install.
# Also cleans up the app's previous incarnations (Scratchpad.exe, the PowerShell script).
param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'

$appDir  = Join-Path $env:LOCALAPPDATA 'Programs\Napkin'
$exe     = Join-Path $appDir 'Napkin.exe'
$built   = Join-Path $PSScriptRoot 'bin\Napkin.exe'
$menuDir = [Environment]::GetFolderPath('Programs')
$menuLnk = Join-Path $menuDir 'Napkin.lnk'
$runKey  = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function Stop-Running {
    foreach ($p in @(Get-Process Napkin, Scratchpad -ErrorAction SilentlyContinue)) {
        # Ask each running copy to save and exit cleanly (its own exe understands --quit), then force it.
        try { Start-Process $p.Path -ArgumentList '--quit' -Wait } catch { }
        try { if (-not $p.HasExited) { $p.WaitForExit(5000) | Out-Null } } catch { }
        if (-not $p.HasExited) { $p | Stop-Process -Force }
    }
    Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
        Where-Object CommandLine -match 'Scratchpad\.ps1' |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
}

function Remove-OldVersions {
    $startup = [Environment]::GetFolderPath('Startup')
    Get-ChildItem $startup -Filter '*.lnk' -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like '*LaunchPad*' -or $_.Name -eq 'Scratchpad.lnk' } |
        ForEach-Object { Remove-Item $_.FullName -Force; Write-Host "Removed old launcher: $($_.Name)" }
    Remove-ItemProperty $runKey -Name Scratchpad -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $menuDir 'Scratchpad.lnk') -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $env:LOCALAPPDATA 'Programs\Scratchpad') -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $env:LOCALAPPDATA 'Scratchpad') -Recurse -Force -ErrorAction SilentlyContinue # old logs
}

if ($Uninstall) {
    Stop-Running
    Remove-OldVersions
    Remove-ItemProperty $runKey -Name Napkin -ErrorAction SilentlyContinue
    Remove-Item $menuLnk -Force -ErrorAction SilentlyContinue
    Remove-Item $appDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "Uninstalled. Notes and settings are kept in $env:APPDATA\Napkin"
    return
}

& (Join-Path $PSScriptRoot 'build.ps1')

$wasAutostarting = $null -ne (Get-ItemProperty $runKey -ErrorAction SilentlyContinue).Scratchpad
$freshInstall = -not (Test-Path $exe)
Stop-Running
Remove-OldVersions

New-Item -ItemType Directory -Force $appDir | Out-Null
Copy-Item $built $exe -Force

$sh  = New-Object -ComObject WScript.Shell
$lnk = $sh.CreateShortcut($menuLnk)
$lnk.TargetPath       = $exe
$lnk.WorkingDirectory = $appDir
$lnk.Description      = 'Napkin: a floating notepad'
$lnk.Save()

if ($freshInstall -or $wasAutostarting) { Set-ItemProperty $runKey -Name Napkin -Value "`"$exe`"" }

Start-Process $exe
Write-Host "Installed $exe"
