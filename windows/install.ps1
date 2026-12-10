# Installs Goodbye Wave for the current Windows user. Safe to run again at any time, on any PC.
# Double-click Install.cmd, or run:
#   powershell -NoProfile -ExecutionPolicy Bypass -File "<this folder>\install.ps1"

$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
$dst = Join-Path $env:LOCALAPPDATA 'GoodbyeWave'
$startupDir = [Environment]::GetFolderPath('Startup')
$lnkPath = Join-Path $startupDir 'Goodbye Wave.lnk'
$statusPath = Join-Path $dst 'status.txt'
$logPath = Join-Path $dst 'wave.log'
$listener = Join-Path $dst 'listener.ps1'
$code = @('Win32.cs', 'Snap.cs', 'Choreo.cs', 'Stage.cs', 'Listener.cs')
$files = @('listener.ps1', 'uninstall.ps1', 'wave_sheet.png', 'wave_meta.json') + $code

try { Start-Transcript -LiteralPath (Join-Path $src 'install_log.txt') -Force | Out-Null } catch { }

function Say([string]$text, [string]$color = 'Gray') { Write-Host $text -ForegroundColor $color }

function Read-Status {
    if (-not (Test-Path -LiteralPath $statusPath)) { return $null }
    $s = Get-Content -LiteralPath $statusPath -Raw -ErrorAction SilentlyContinue
    if ($s) { return $s.Trim() }
    return $null
}

function Wait-Status([int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 400
        $s = Read-Status
        if ($s -and (($s -like 'ready*') -or ($s -like 'error*'))) { return $s }
    }
    return $null
}

$ok = $false
try {
    Say ''
    Say 'Installing Goodbye Wave' 'Cyan'
    Say ('  user ' + $env:USERNAME + ', PowerShell ' + $PSVersionTable.PSVersion + ', ' + [Environment]::OSVersion.VersionString)

    # 0. files that came from a download are marked as unsafe by Windows; these are fine
    Get-ChildItem -LiteralPath $src -File | Unblock-File -ErrorAction SilentlyContinue

    # 1. stop a copy that is already running
    $running = @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -like '*GoodbyeWave*listener.ps1*' })
    foreach ($p in $running) { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
    if ($running.Count -gt 0) {
        Start-Sleep -Milliseconds 700
        Say '  stopped the copy that was already running'
    }

    # 2. copy the files into your profile
    New-Item -ItemType Directory -Force -Path $dst | Out-Null
    foreach ($f in $files) {
        $from = Join-Path $src $f
        if (-not (Test-Path -LiteralPath $from)) { throw "Missing file: $from" }
        Copy-Item -LiteralPath $from -Destination (Join-Path $dst $f) -Force
    }
    foreach ($old in 'native.cs', 'listener.log', 'wave.ps1', 'wave.html') {
        Remove-Item -LiteralPath (Join-Path $dst $old) -Force -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath $statusPath -Force -ErrorAction SilentlyContinue
    Say "  files copied to $dst"

    # 3. compile the code here, so a problem shows up now instead of silently at sign-in
    Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml
    $refs = @(
        [System.Windows.Window].Assembly.Location,
        [System.Windows.Media.Visual].Assembly.Location,
        [System.Windows.DependencyObject].Assembly.Location,
        [System.Xaml.XamlType].Assembly.Location
    )
    Add-Type -Path ($code | ForEach-Object { Join-Path $dst $_ }) -ReferencedAssemblies $refs -IgnoreWarnings
    Say '  code compiled OK'

    # 4. remove leftovers from earlier versions
    $oldFiles = @(
        (Join-Path ([Environment]::GetFolderPath('Programs')) 'Shut Down Now.lnk'),
        (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Shut Down Now.lnk'),
        (Join-Path $env:LOCALAPPDATA 'ShutdownTaDa\tada.hta')
    )
    foreach ($o in $oldFiles) {
        if (Test-Path -LiteralPath $o) {
            Remove-Item -LiteralPath $o -Force
            Say "  removed old $o"
        }
    }

    # 5. start hidden at every sign-in (classic console host, so no Windows Terminal window appears).
    #    The shortcut keeps it minimised and hidden; a sign-in task opens it a few seconds after
    #    sign-in, because Windows holds Startup-folder apps back for a long time after login.
    $shell = New-Object -ComObject WScript.Shell
    $lnk = $shell.CreateShortcut($lnkPath)
    $lnk.TargetPath = Join-Path $env:WINDIR 'System32\conhost.exe'
    $lnk.Arguments = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $listener + '"'
    $lnk.WorkingDirectory = $dst
    $lnk.WindowStyle = 7
    $lnk.Description = 'Goodbye Wave: Ctrl+Alt+Q brushes your windows away, closes your apps and shuts down'
    $lnk.IconLocation = (Join-Path $env:WINDIR 'System32\shell32.dll') + ',27'
    $lnk.Save()
    Say '  backup start-up entry added (Startup folder)'

    $taskName = 'Goodbye Wave'
    function Register-WaveTask([bool]$viaExplorer) {
        $me = $env:USERDOMAIN + '\' + $env:USERNAME
        if ($viaExplorer) {
            $action = New-ScheduledTaskAction -Execute (Join-Path $env:WINDIR 'explorer.exe') -Argument ('"' + $lnkPath + '"')
        } else {
            $action = New-ScheduledTaskAction -Execute $lnkPath
        }
        $trigger = New-ScheduledTaskTrigger -AtLogOn -User $me
        if ($viaExplorer) { $trigger.Delay = 'PT5S' } else { $trigger.Delay = 'PT1S' }
        $principal = New-ScheduledTaskPrincipal -UserId $me -LogonType Interactive -RunLevel Limited
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero)
        Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description 'Starts Goodbye Wave right after you sign in (Ctrl+Alt+Q brushes your windows away, closes apps, shuts down).' -Force | Out-Null
    }

    # 6. start it now through the sign-in task itself, which also proves the task works
    $status = $null
    $taskMode = $null
    try {
        Register-WaveTask $false
        Start-ScheduledTask -TaskName $taskName
        $status = Wait-Status 20
        if ($status) { $taskMode = 'direct' }
    } catch {
        Say ('  sign-in task (direct) failed: ' + $_.Exception.Message) 'Yellow'
    }
    if (-not $status) {
        try {
            Register-WaveTask $true
            Start-ScheduledTask -TaskName $taskName
            $status = Wait-Status 20
            if ($status) { $taskMode = 'explorer' }
        } catch {
            Say ('  sign-in task (explorer) failed: ' + $_.Exception.Message) 'Yellow'
        }
    }
    if ($taskMode) {
        Say ('  sign-in task added and tested (' + $taskMode + '): ready within seconds of signing in')
    } else {
        try { Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction Stop } catch { }
        Say '  the sign-in task could not start it, so it will rely on the Startup folder (slower after sign-in)' 'Yellow'
        Start-Process -FilePath (Join-Path $env:WINDIR 'explorer.exe') -ArgumentList ('"' + $lnkPath + '"')
        $status = Wait-Status 25
    }
    if (-not $status) {
        Say '  starting it directly instead...'
        Start-Process -FilePath (Join-Path $env:WINDIR 'System32\conhost.exe') -ArgumentList ('powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $listener + '"') -WindowStyle Minimized
        $status = Wait-Status 30
    }
    if (-not $status) { throw "The listener did not report in. See $logPath" }
    if ($status -like 'error*') { throw "The listener could not start: $status" }
    Say "  listener running ($status)"

    # 7. if an old Windows shortcut still holds Ctrl+Alt+Q, restart the taskbar once to release it
    if ($status -like '*real=False*') {
        Say '  Ctrl+Alt+Q is still held by an old Windows shortcut. Restarting the taskbar for a second to free it...' 'Yellow'
        Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
        $deadline = (Get-Date).AddSeconds(20)
        do {
            Start-Sleep -Seconds 1
            $s = Read-Status
            if ($s) { $status = $s }
        } while (($status -like '*real=False*') -and ((Get-Date) -lt $deadline))
        Start-Sleep -Seconds 2
        if (-not (Get-Process -Name explorer -ErrorAction SilentlyContinue)) { Start-Process -FilePath (Join-Path $env:WINDIR 'explorer.exe') }
    }

    # 8. play the test version right now by pressing the TEST keys for you (nothing closes, everything comes back)
    if ($status -like '*test=True*') {
        Say '  Playing the test version now. Your windows will fly away and come straight back...' 'Cyan'
        Start-Sleep -Milliseconds 800
        $mark = @(Get-Content -LiteralPath $logPath -ErrorAction SilentlyContinue).Count
        [GoodbyeWave.TestKeys]::PressTestCombo()
        $deadline = (Get-Date).AddSeconds(25)
        $seen = ''
        do {
            Start-Sleep -Milliseconds 500
            $seen = (@(Get-Content -LiteralPath $logPath -ErrorAction SilentlyContinue) | Select-Object -Skip $mark) -join "`n"
        } while (($seen -notmatch 'done: ') -and ((Get-Date) -lt $deadline))
        if ($seen -match 'done: test finished') {
            Say '  Test played and everything was put back: the keys are working.' 'Green'
        } elseif ($seen -match 'test key pressed') {
            Say '  The test started but did not finish normally. The details are saved for Claude to check.' 'Yellow'
        } else {
            Say '  The test keys were not received. The details are saved for Claude to check.' 'Yellow'
        }
        ($seen -split "`r?`n") | Where-Object { $_ } | Select-Object -Last 12 | ForEach-Object { Say ('    ' + $_) }
    }

    Say ''
    if ($status -like '*real=True*') {
        $ok = $true
        Say 'Goodbye Wave is installed and running.' 'Green'
        Say '  Ctrl+Alt+Q         your windows fly into a deck, the hand brushes them away, every app closes, the PC shuts down'
        Say '                     (pending updates are not installed on this shutdown)'
        Say '  Ctrl+Alt+Shift+Q   test: the same show, then everything comes back, no shutdown'
        Say '  Esc                cancels a real run until the windows start moving'
        Say '  It starts by itself every time you sign in, a few seconds after the desktop appears.'
        Say ('  To remove it: double-click Uninstall.cmd, or run powershell -NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $dst 'uninstall.ps1') + '"')
    } else {
        Say "  Ctrl+Alt+Q is taken by another program ($status). Tell Claude to pick a different combination." 'Red'
    }
} catch {
    Say ''
    Say ('INSTALL FAILED: ' + $_.Exception.Message) 'Red'
    Say $_.InvocationInfo.PositionMessage 'Red'
    $tail = @(Get-Content -LiteralPath $logPath -Tail 15 -ErrorAction SilentlyContinue)
    if ($tail.Count -gt 0) { Say '  last listener log lines:'; $tail | ForEach-Object { Say ('    ' + $_) } }
} finally {
    try { Stop-Transcript | Out-Null } catch { }
}
