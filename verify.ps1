# One command: build, install, test on this laptop (about 2 minutes), and enable fan control only if all tests pass.
# Run as administrator. Closes FanControl and starts it again at the end.
param([string]$FanControlDir = "${env:ProgramFiles(x86)}\FanControl")
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')
if (-not $admin) { throw 'Run as administrator.' }

$enable = "$FanControlDir\Plugins\T14Fan.enable-control"
if (Test-Path $enable) { Remove-Item $enable }

Get-Process FanControl -ErrorAction SilentlyContinue | Stop-Process -Force
for ($i = 0; $i -lt 40 -and (Get-Process FanControl, T14FanWatchdog -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }

& .\build.ps1 -Install -FanControlDir $FanControlDir
& dotnet.exe build verify -c Release
if ($LASTEXITCODE) { throw 'building the test failed' }
Copy-Item verify\bin\Release\net48\T14FanVerify.exe dist

Write-Host "`nTesting. The fan will get loud for a few seconds.`n"
& .\dist\T14FanVerify.exe | Tee-Object verify.log
$passed = $LASTEXITCODE -eq 0

if ($passed) {
    New-Item $enable -ItemType File | Out-Null
    Write-Host "`nFan control is now ENABLED. FanControl will use the curve you have selected." -ForegroundColor Green
} else {
    Write-Host "`nFan control stays OFF (read-only)." -ForegroundColor Red
}
Start-Process "$FanControlDir\FanControl.exe"
