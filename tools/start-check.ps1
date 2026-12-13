# Startet die gebaute App wie ein User und prüft, dass sie wirklich läuft: Fenster da, Einstellungen lassen sich öffnen,
# Prozess lebt weiter und das Log enthält keine unbehandelte Ausnahme. Das Log zählt, weil die App solche Ausnahmen
# absichtlich abfängt und weiterläuft (App.xaml.cs) – „Prozess lebt“ allein würde einen Fehler beim Start verdecken.
# Für CI-Runner und Test-VMs gedacht: beendet die App danach. Ohne Bluetooth muss sie offen bleiben und das anzeigen.
#
#   ./tools/start-check.ps1 -App "…\Momentum4Control.exe"
param([Parameter(Mandatory)][string]$App)

$ErrorActionPreference = 'Stop'
if (Get-Process Momentum4Control -ErrorAction SilentlyContinue) { throw 'Momentum4Control is already running; the check needs its own instance.' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$logs = Join-Path $env:LOCALAPPDATA 'Momentum4Control\logs'
$started = Get-Date
$process = Start-Process $App -PassThru
$null = $process.Handle # hält ExitCode lesbar

function Find-Button([string]$Pattern) {
    $type = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]
    $window = $type::RootElement.FindFirst($scope::Children, [System.Windows.Automation.PropertyCondition]::new($type::ProcessIdProperty, $process.Id))
    if (-not $window) { return $null }
    $buttons = $window.FindAll($scope::Descendants, [System.Windows.Automation.PropertyCondition]::new($type::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))
    $buttons | Where-Object { $_.Current.Name -match $Pattern } | Select-Object -First 1
}

function Wait-Button([string]$Pattern, [string]$What) {
    $deadline = (Get-Date).AddSeconds(45)
    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) { throw "The app ended during start (exit code $($process.ExitCode))." }
        $button = Find-Button $Pattern
        if ($button) { return $button }
        Start-Sleep -Milliseconds 300
    }
    throw "$What did not appear."
}

try {
    $settings = Wait-Button '^(Settings|Einstellungen)$' 'The main window'
    $settings.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-Button '^(Check now|Jetzt prüfen)$' 'The settings page'
    Start-Sleep 5
    if ($process.HasExited) { throw "The app ended after start (exit code $($process.ExitCode))." }
} finally {
    if (-not $process.HasExited) { $process.Kill(); $process.WaitForExit() }
    $recent = @(Get-ChildItem $logs -Filter *.log -ErrorAction SilentlyContinue | Where-Object LastWriteTime -ge $started)
    $recent | ForEach-Object { Write-Host "--- $($_.Name)"; Get-Content $_.FullName -Tail 40 }
}

if (-not $recent) { throw "The app wrote no log to $logs." }
$unhandled = $recent | Select-String -SimpleMatch 'Unbehandelte Ausnahme'
if ($unhandled) { throw "The app reported an unhandled exception: $($unhandled[0].Line)" }
Write-Host 'The app starts, opens its settings and keeps running.'
