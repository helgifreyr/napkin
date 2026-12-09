#Requires -Version 5.1
# Creates (or removes) a Startup shortcut that launches Scratchpad.ps1 at logon
# with no console window. Run again after moving the repo.
param([switch]$Uninstall)

$startup  = [Environment]::GetFolderPath('Startup')
$lnkPath  = Join-Path $startup 'Scratchpad.lnk'
$script   = Join-Path $PSScriptRoot 'Scratchpad.ps1'

# Clean up the old VBScript-based launcher if it's still around.
Get-ChildItem $startup -Filter '*LaunchPad*.lnk' -ErrorAction SilentlyContinue | ForEach-Object {
    Remove-Item $_.FullName -Force
    Write-Host "Removed old launcher: $($_.Name)"
}

if ($Uninstall) {
    if (Test-Path $lnkPath) { Remove-Item $lnkPath -Force; Write-Host "Removed $lnkPath" }
    return
}

# conhost --headless runs PowerShell without ever creating a visible console,
# which is what the old VBS wrapper was for.
$ps  = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$sh  = New-Object -ComObject WScript.Shell
$lnk = $sh.CreateShortcut($lnkPath)
$lnk.TargetPath       = Join-Path $env:SystemRoot 'System32\conhost.exe'
$lnk.Arguments        = "--headless `"$ps`" -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$script`""
$lnk.WorkingDirectory = $PSScriptRoot
$lnk.WindowStyle      = 7   # minimized
$lnk.Description      = 'Floating scratchpad (Ctrl+Shift+Space)'
$lnk.Save()
Write-Host "Installed $lnkPath"
