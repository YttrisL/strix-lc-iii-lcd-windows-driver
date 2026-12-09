<#
  Installs strix-lcd as a headless background task that starts at every boot, as SYSTEM.

  Run from an ELEVATED PowerShell, after .\build.ps1:   .\install.ps1

  Why SYSTEM: reading the CPU temperature (PawnIO driver) needs administrator rights. Running as SYSTEM
  works whichever account you log in with, including a standard account that elevates through a
  separate admin account, and it needs no UAC prompt and no logon.

  Layout:
    C:\Program Files\strix-lcd\          strix-lcd.exe, strix-lcd-cli.exe, AMDFamily17.bin (admin-writable only,
                                         because they run as SYSTEM)
    C:\ProgramData\strix-lcd\config.json your config: any user may edit it, changes apply within 1 s
    C:\ProgramData\strix-lcd\strix-lcd.log
#>
[CmdletBinding()]
param([string]$Destination = (Join-Path $env:ProgramFiles 'strix-lcd'))

$ErrorActionPreference = 'Stop'
$taskName = 'StrixLcd'
$data = Join-Path $env:ProgramData 'strix-lcd'

$principalCheck = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principalCheck.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
  throw 'Run this script from an elevated PowerShell.'
}

$bin = Join-Path $PSScriptRoot 'bin'
foreach ($exe in 'strix-lcd.exe', 'strix-lcd-cli.exe') {
  if (-not (Test-Path (Join-Path $bin $exe))) { throw "$exe not found in $bin. Run .\build.ps1 first." }
}

# Stop whatever is running (a previous install, or a copy started by hand) so the files can be replaced.
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
  Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
}
Get-Process -Name 'strix-lcd', 'strix-lcd-cli' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

# Program files: only administrators may write here, since the task runs as SYSTEM.
New-Item -ItemType Directory -Force $Destination | Out-Null
Copy-Item (Join-Path $bin 'strix-lcd.exe'), (Join-Path $bin 'strix-lcd-cli.exe') $Destination -Force
$module = Join-Path $bin 'AMDFamily17.bin'
if (Test-Path $module) { Copy-Item $module $Destination -Force }

# Shared data folder: SYSTEM and administrators full control, everyone else read-only ...
New-Item -ItemType Directory -Force $data | Out-Null
icacls $data /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
if ($LASTEXITCODE -ne 0) { throw "icacls failed on $data" }

# ... except the config file, which any user may edit (it is only read as data by the daemon).
$config = Join-Path $data 'config.json'
$seed = Join-Path $PSScriptRoot 'config.json'
if (-not (Test-Path $config) -and (Test-Path $seed)) {
  Copy-Item $seed $config # first install: start from windows\config.json; an existing config is never overwritten
}
if (-not (Test-Path $config)) {
  $sample = @'
{
  "mode": "monitor",
  "sensors": [{ "label": "CPU", "source": "cpu" }, { "label": "GPU", "source": "gpu" }],
  "style": { "titleColor": "#ffffff", "titleFont": 1, "valueColor": "#ffffff", "valueFont": 0 },
  "background": 2,
  "brightness": 30,
  "rotation": 0
}
'@
  [IO.File]::WriteAllText($config, $sample, (New-Object Text.UTF8Encoding($false)))
}
icacls $config /grant '*S-1-5-32-545:(RX,W)' | Out-Null
if ($LASTEXITCODE -ne 0) { throw "icacls failed on $config" }

$action = New-ScheduledTaskAction -Execute (Join-Path $Destination 'strix-lcd.exe') -Argument '--headless'
$trigger = New-ScheduledTaskTrigger -AtStartup
$principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet `
  -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
  -ExecutionTimeLimit ([TimeSpan]::Zero) `
  -MultipleInstances IgnoreNew -StartWhenAvailable `
  -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)

Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal `
  -Settings $settings -Description 'ASUS ROG Strix LC III LCD daemon (strix-lcd)' -Force | Out-Null
Start-ScheduledTask -TaskName $taskName

Write-Host "Installed to $Destination, task '$taskName' registered (SYSTEM, at startup) and started."
Write-Host "Config: $config   (edit it with any editor; applies within 1 s)"
Write-Host "Log:    $(Join-Path $data 'strix-lcd.log')"

Start-Sleep -Seconds 4
$log = Join-Path $data 'strix-lcd.log'
if (Test-Path $log) {
  Write-Host ''
  Write-Host '--- last log lines ---'
  Get-Content $log -Tail 8
}
if (-not (Test-Path (Join-Path $Destination 'AMDFamily17.bin'))) {
  Write-Host ''
  Write-Host "Note: AMDFamily17.bin (PawnIO module) is not in $Destination, so the CPU temperature shows '--'."
}
