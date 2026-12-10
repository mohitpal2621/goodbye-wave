# Goodbye Wave - background listener (starts hidden at sign-in)
#   Ctrl+Alt+Q        your windows gather into a deck, the hand brushes them away one by one,
#                     every app closes and the PC powers off (pending updates are NOT installed)
#   Ctrl+Alt+Shift+Q  test run: the same show, then everything is put back, no shutdown
#   Esc               cancels a real run until the cards start moving, ends a test run early

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$logPath = Join-Path $here 'wave.log'

function Write-Log([string]$message) {
    $line = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss.fff') + '  ' + $message + [Environment]::NewLine
    try { [System.IO.File]::AppendAllText($logPath, $line) } catch { }
    try {
        $pub = Join-Path $env:PUBLIC 'ShutdownTaDa'
        if (Test-Path -LiteralPath $pub) { [System.IO.File]::AppendAllText((Join-Path $pub 'wave_log.txt'), $line) }
    } catch { }
}

try {
    Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml
    if (-not ('GoodbyeWave.Listener' -as [type])) {
        $refs = @(
            [System.Windows.Window].Assembly.Location,
            [System.Windows.Media.Visual].Assembly.Location,
            [System.Windows.DependencyObject].Assembly.Location,
            [System.Xaml.XamlType].Assembly.Location
        )
        $files = @('Win32.cs', 'Snap.cs', 'Choreo.cs', 'Stage.cs', 'Listener.cs') | ForEach-Object { Join-Path $here $_ }
        Add-Type -Path $files -ReferencedAssemblies $refs -IgnoreWarnings
    }
    [GoodbyeWave.Console2]::Hide()
} catch {
    Write-Log ('could not load: ' + $_.Exception.Message)
    try { Set-Content -LiteralPath (Join-Path $here 'status.txt') -Value ('error: ' + $_.Exception.Message) } catch { }
    exit 1
}

exit ([GoodbyeWave.Listener]::Run($here))
