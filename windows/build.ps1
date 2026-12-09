<#
  Builds the Windows daemon with the C# compiler that ships inside Windows (.NET Framework 4.x):
  no SDK, no NuGet, no downloads. The result runs on any Windows 10/11 without installing a runtime.

    windows\bin\strix-lcd.exe      tray app (what runs at logon)
    windows\bin\strix-lcd-cli.exe  console: foreground run, --diagnose, --selftest
#>
[CmdletBinding()]
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'

$csc = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "C# compiler not found: $csc" }

$bin = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force $bin | Out-Null

$sources = Get-ChildItem (Join-Path $PSScriptRoot 'src') -Filter *.cs | ForEach-Object FullName
$tests = Join-Path $PSScriptRoot 'tests\SelfTest.cs'

$manifest = Join-Path $PSScriptRoot 'app.manifest'
$common = @(
  '/nologo', '/optimize+', '/platform:x64', '/debug:pdbonly', '/warn:4',
  "/win32manifest:$manifest",
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Web.Extensions.dll', '/r:System.ServiceProcess.dll', '/r:System.Management.dll',
  '/r:System.Drawing.dll'
)

Write-Host 'Building strix-lcd.exe (tray)...'
& $csc @common '/target:winexe' "/out:$bin\strix-lcd.exe" '/r:System.Windows.Forms.dll' '/r:System.Drawing.dll' $sources
if ($LASTEXITCODE -ne 0) { throw 'strix-lcd.exe failed to build' }

Write-Host 'Building strix-lcd-cli.exe (console)...'
$cliSources = $sources | Where-Object { $_ -notmatch 'Tray\.cs$' }
& $csc @common '/target:exe' '/define:CONSOLE_APP;WITH_TESTS' "/out:$bin\strix-lcd-cli.exe" $cliSources $tests
if ($LASTEXITCODE -ne 0) { throw 'strix-lcd-cli.exe failed to build' }

# The config travels with the executables, so copying bin\ alone is enough to try it.
$config = Join-Path $PSScriptRoot 'config.json'
if (Test-Path $config) { Copy-Item $config (Join-Path $bin 'config.json') -Force }

Write-Host "Built: $bin"

if (-not $SkipTests) {
  Write-Host ''
  & "$bin\strix-lcd-cli.exe" --selftest
  if ($LASTEXITCODE -ne 0) { throw 'self-test failed' }
}
