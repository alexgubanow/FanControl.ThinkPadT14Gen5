<#
.SYNOPSIS
Builds, installs and tests the plugin on this laptop, and enables fan control only if everything passes.
.DESCRIPTION
Takes about 2 minutes and needs administrator rights. Closes FanControl and starts it again at the end.
The result is also saved to verify.log.
.PARAMETER FanControlDir
Your FanControl folder.
#>
param([string]$FanControlDir = "${env:ProgramFiles(x86)}\FanControl")
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$user = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $user.IsInRole('Administrators')) { throw 'Run as administrator.' }

$enableFile = "$FanControlDir\Plugins\T14Fan.enable-control"
$passed = $false

Get-Process FanControl -ErrorAction SilentlyContinue | Stop-Process -Force
for ($i = 0; $i -lt 40 -and (Get-Process FanControl, T14FanWatchdog -ErrorAction SilentlyContinue); $i++) {
    Start-Sleep -Milliseconds 500 # the watchdog hands the fan back before it exits
}

try {
    # Read-only until the new build has passed.
    if (Test-Path $enableFile) { Remove-Item $enableFile }
    & .\build.ps1 -Install -FanControlDir $FanControlDir

    Write-Host "`nTesting. The fan will get loud for a few seconds.`n"
    & .\dist\T14FanVerify.exe | Tee-Object verify.log
    $passed = $LASTEXITCODE -eq 0
    if ($passed) { New-Item $enableFile -ItemType File | Out-Null }
}
finally {
    if ($passed) { Write-Host "`nFan control is ON. FanControl will use the curve you have selected." -ForegroundColor Green }
    else { Write-Host "`nFan control is OFF (read-only)." -ForegroundColor Red }
    Start-Process "$FanControlDir\FanControl.exe"
}
