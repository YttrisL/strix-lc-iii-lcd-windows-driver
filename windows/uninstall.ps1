<#
  Removes the startup task and the installed program files.
  Your config and log in C:\ProgramData\strix-lcd are kept unless you pass -RemoveData.
  Run from an ELEVATED PowerShell:   .\uninstall.ps1
#>
[CmdletBinding()]
param(
  [string]$Destination = (Join-Path $env:ProgramFiles 'strix-lcd'),
  [switch]$RemoveData
)

$ErrorActionPreference = 'Stop'
$taskName = 'StrixLcd'

$principalCheck = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principalCheck.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
  throw 'Run this script from an elevated PowerShell.'
}

if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
  Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
  Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
  Write-Host "Task '$taskName' removed."
}

Get-Process -Name 'strix-lcd', 'strix-lcd-cli' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

if (Test-Path $Destination) {
  Remove-Item $Destination -Recurse -Force
  Write-Host "Removed $Destination"
}

$data = Join-Path $env:ProgramData 'strix-lcd'
if ($RemoveData -and (Test-Path $data)) {
  Remove-Item $data -Recurse -Force
  Write-Host "Removed $data"
} elseif (Test-Path $data) {
  Write-Host "Kept $data (config and log). Pass -RemoveData to delete it."
}
