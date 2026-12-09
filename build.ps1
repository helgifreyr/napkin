#Requires -Version 5.1
# Builds bin\Scratchpad.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# No SDK or runtime install needed.
$ErrorActionPreference = 'Stop'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc (.NET Framework 4.x is required)" }

$srcDir  = Join-Path $PSScriptRoot 'src'
$binDir  = Join-Path $PSScriptRoot 'bin'
$exe     = Join-Path $binDir 'Scratchpad.exe'
$ico     = Join-Path $binDir 'Scratchpad.ico'
$sources = (Get-ChildItem $srcDir -Filter *.cs).FullName
New-Item -ItemType Directory -Force $binDir | Out-Null

$cscArgs = @(
    '/nologo', '/target:winexe', '/optimize+', '/codepage:65001', '/warnaserror-',
    "/win32manifest:$srcDir\app.manifest",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll',
    "/out:$exe"
)

function Invoke-Csc([string[]]$extra) {
    # Filter out the "only supports up to C# 5" banner csc prints on every run.
    & $csc @cscArgs @extra @sources | Where-Object { $_ -and $_ -notmatch 'C# 5|go.microsoft.com|^This compiler' }
    if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
}

# Pass 1 builds the exe so it can render its own icon; pass 2 embeds that icon.
Invoke-Csc @()
Start-Process $exe -ArgumentList '--export-icon', "`"$ico`"" -Wait
Invoke-Csc @("/win32icon:$ico")

Write-Host "Built $exe"
