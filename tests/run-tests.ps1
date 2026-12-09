#Requires -Version 5.1
# Compiles and runs the engine tests with the .NET Framework compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out = Join-Path ([IO.Path]::GetTempPath()) 'napkin-tests.exe'
$src = Join-Path $PSScriptRoot '..\src\Vim.cs'
& $csc /nologo /codepage:65001 "/out:$out" (Join-Path $PSScriptRoot 'VimTests.cs') $src |
    Where-Object { $_ -and $_ -notmatch 'C# 5|go.microsoft.com|^This compiler' }
if ($LASTEXITCODE -ne 0) { throw "csc failed" }
& $out
$code = $LASTEXITCODE
Remove-Item $out -ErrorAction SilentlyContinue
exit $code
