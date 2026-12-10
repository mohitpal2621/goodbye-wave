# Removes Goodbye Wave for the current Windows user.
# Double-click Uninstall.cmd, or run:
#   powershell -NoProfile -ExecutionPolicy Bypass -File "%LOCALAPPDATA%\GoodbyeWave\uninstall.ps1"

$ErrorActionPreference = 'Continue'
$dst = Join-Path $env:LOCALAPPDATA 'GoodbyeWave'

Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
    Where-Object { $_.CommandLine -like '*GoodbyeWave*listener.ps1*' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 600

try { Unregister-ScheduledTask -TaskName 'Goodbye Wave' -Confirm:$false -ErrorAction Stop } catch { }
Remove-Item -LiteralPath (Join-Path ([Environment]::GetFolderPath('Startup')) 'Goodbye Wave.lnk') -Force -ErrorAction SilentlyContinue
Set-Location -LiteralPath $env:TEMP
Remove-Item -LiteralPath $dst -Recurse -Force -ErrorAction SilentlyContinue

Write-Host 'Goodbye Wave removed. Ctrl+Alt+Q no longer shuts down the PC.' -ForegroundColor Green
