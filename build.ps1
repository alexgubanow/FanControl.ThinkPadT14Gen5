# Tests, then builds the plugin and watchdog into dist\. With -Install, also copies them into FanControl.
param([switch]$Install, [string]$FanControlDir = "${env:ProgramFiles(x86)}\FanControl")
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Dotnet { & dotnet.exe @args; if ($LASTEXITCODE) { throw "dotnet $($args[0]) failed" } }

Dotnet run --project test
Dotnet build plugin -c Release "-p:FanControlDir=$FanControlDir"
Dotnet build watchdog -c Release

New-Item -ItemType Directory -Force dist | Out-Null
Copy-Item plugin\bin\Release\netstandard2.0\FanControl.ThinkPadT14Gen5.dll, watchdog\bin\Release\net48\T14FanWatchdog.exe dist

if ($Install) {
    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')
    if (-not $admin) { throw 'Run as administrator to install.' }
    if (Get-Process FanControl, T14FanWatchdog -ErrorAction SilentlyContinue) { throw 'Close FanControl first (tray icon, Exit).' }
    New-Item -ItemType Directory -Force "$FanControlDir\Plugins" | Out-Null
    Copy-Item dist\FanControl.ThinkPadT14Gen5.dll, dist\T14FanWatchdog.exe "$FanControlDir\Plugins" -Force
    Write-Host "Installed to $FanControlDir\Plugins"
}
