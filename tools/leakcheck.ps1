# Sandbox resource check: starts DeskVault in %TEMP%\DeskVault_LeakCheck (never the real desktop or profile) with
# --leakcheck, which opens and closes the dashboard on every page, the quick preview, the dry-run and license windows,
# switches the theme, goes through the five style presets, an accent and the stand-in wallpaper's colour, N rounds,
# logging GDI / USER objects, handles, managed memory and the closed windows and
# page view models still alive after a full collection. Prints those log lines, then removes the sandbox.
param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\DeskVault.App\bin\Debug\net8.0-windows\DeskVault.exe'),
    [int]$Rounds = 30,
    [int]$TimeoutSeconds = 600,
    [string]$Sandbox = (Join-Path $env:TEMP 'DeskVault_LeakCheck'),
    [switch]$Keep
)
$ErrorActionPreference = 'Stop'
if (Test-Path $Sandbox) { Remove-Item -Recurse -Force $Sandbox }
$desk = Join-Path $Sandbox 'Desktop'
New-Item -ItemType Directory -Force -Path $desk, (Join-Path $Sandbox 'Downloads'), (Join-Path $Sandbox 'PublicDesktop') | Out-Null
foreach ($name in 'quote.pdf', 'meeting-notes.txt', 'firmware_v2.bin') { Set-Content -LiteralPath (Join-Path $desk $name) -Value 'sample' -Encoding UTF8 }

$env:DESKVAULT_HOME = Join-Path $Sandbox 'home'
$env:DESKVAULT_DESKTOP = $desk
$env:DESKVAULT_DOWNLOADS = Join-Path $Sandbox 'Downloads'
$env:DESKVAULT_PUBLIC_DESKTOP = Join-Path $Sandbox 'PublicDesktop'
$env:DOTNET_ROLL_FORWARD = 'LatestMajor'

$p = Start-Process -FilePath $Exe -ArgumentList @('--leakcheck', $Rounds) -PassThru
if (-not $p.WaitForExit($TimeoutSeconds * 1000)) {
    Stop-Process -Id $p.Id -Force
    Write-Output "TIMEOUT after $TimeoutSeconds s"
}
else {
    Write-Output "ExitCode: $($p.ExitCode)"
}
$log = Get-ChildItem (Join-Path $env:DESKVAULT_HOME 'logs') -Filter *.log -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
if ($log) {
    Get-Content $log.FullName -Encoding UTF8 | Where-Object { $_ -match 'leakcheck|\[ERR' }
}
if (-not $Keep) { Remove-Item -Recurse -Force $Sandbox -ErrorAction SilentlyContinue }
