<#
.SYNOPSIS
Runs the tests and builds everything into dist\.
.PARAMETER Install
Also copies the plugin and watchdog into FanControl. Needs administrator rights, with FanControl closed.
.PARAMETER FanControlDir
Your FanControl folder. FanControl.Plugins.dll is taken from there.
#>
param(
    [switch]$Install,
    [string]$FanControlDir = "${env:ProgramFiles(x86)}\FanControl"
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Invoke-Dotnet {
    & dotnet.exe @args
    if ($LASTEXITCODE) { throw "dotnet $args failed" }
}

if ($Install) {
    $user = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $user.IsInRole('Administrators')) { throw 'Run as administrator to install.' }
    if (Get-Process FanControl, T14FanWatchdog -ErrorAction SilentlyContinue) { throw 'Close FanControl first (tray icon, Exit).' }
}

Invoke-Dotnet run --project test
Invoke-Dotnet build plugin -c Release "-p:FanControlDir=$FanControlDir"
Invoke-Dotnet build watchdog -c Release
Invoke-Dotnet build verify -c Release

New-Item dist -ItemType Directory -Force | Out-Null
Copy-Item -Destination dist -Path @(
    'plugin\bin\Release\netstandard2.0\FanControl.ThinkPadT14Gen5.dll'
    'watchdog\bin\Release\net48\T14FanWatchdog.exe'
    'verify\bin\Release\net48\T14FanVerify.exe'
)

if ($Install) {
    $plugins = "$FanControlDir\Plugins"
    New-Item $plugins -ItemType Directory -Force | Out-Null
    Copy-Item dist\FanControl.ThinkPadT14Gen5.dll, dist\T14FanWatchdog.exe $plugins -Force
    Write-Host "Installed to $plugins"
}
