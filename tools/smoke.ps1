# Launches DeskVault inside an isolated sandbox (%TEMP%\DeskVault_Smoke) and captures every window to PNG.
# The real desktop, profile data and native desktop icons are never touched:
#   DESKVAULT_HOME / DESKVAULT_DESKTOP / DESKVAULT_DOWNLOADS point into the sandbox.
param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\DeskVault.App\bin\Debug\net8.0-windows\DeskVault.exe'),
    [string]$Lang = 'zh-TW',
    [string]$Theme = 'Light',
    [string[]]$ExtraArgs = @(),
    [int]$TimeoutSeconds = 90,
    [switch]$Fresh,
    # Use a neutral path (e.g. C:\DVSandbox) for screenshots meant for publishing.
    [string]$Sandbox = (Join-Path $env:TEMP 'DeskVault_Smoke')
)

$sandbox = $Sandbox
if ($Fresh -and (Test-Path $sandbox)) { Remove-Item -Recurse -Force $sandbox }
$desk = Join-Path $sandbox 'Desktop'
$downloads = Join-Path $sandbox 'Downloads'
$capture = Join-Path $sandbox "capture_$Lang`_$Theme"
New-Item -ItemType Directory -Force -Path $desk, $downloads, $capture | Out-Null
Get-ChildItem $capture -Filter *.png -ErrorAction SilentlyContinue | Remove-Item -Force

# Sample desktop content (all inside the sandbox).
$samples = @{
    'PuTTY.url' = "[InternetShortcut]`r`nURL=https://www.chiark.greenend.org.uk/~sgtatham/putty/"
    'WinSCP.url' = "[InternetShortcut]`r`nURL=https://winscp.net/"
    'Rufus.url' = "[InternetShortcut]`r`nURL=https://rufus.ie/"
    'Visual Studio Code.url' = "[InternetShortcut]`r`nURL=https://code.visualstudio.com/"
    '微信.url' = "[InternetShortcut]`r`nURL=https://weixin.qq.com/"
    'office-server.rdp' = "full address:s:10.0.0.5"
    '會議紀錄.txt' = 'notes'
    'Snipaste_2024-01-01_10-00-00.png' = 'png'
    '報價單.pdf' = 'pdf'
    'firmware_v2.bin' = 'bin'
}
foreach ($k in $samples.Keys) {
    $p = Join-Path $desk $k
    if (-not (Test-Path $p)) { Set-Content -LiteralPath $p -Value $samples[$k] -Encoding UTF8 }
}
New-Item -ItemType Directory -Force -Path (Join-Path $desk '專案資料') | Out-Null
foreach ($old in 'Snipaste_2024-01-01_10-00-00.png', '報價單.pdf', 'firmware_v2.bin') {
    $f = Get-Item -LiteralPath (Join-Path $desk $old) -ErrorAction SilentlyContinue
    if ($f) { $f.CreationTime = (Get-Date).AddDays(-20); $f.LastWriteTime = (Get-Date).AddDays(-20) }
}

$env:DESKVAULT_HOME = Join-Path $sandbox 'home'
$env:DESKVAULT_DESKTOP = $desk
$env:DESKVAULT_DOWNLOADS = $downloads
$env:DESKVAULT_PUBLIC_DESKTOP = Join-Path $sandbox 'PublicDesktop'
New-Item -ItemType Directory -Force -Path $env:DESKVAULT_PUBLIC_DESKTOP | Out-Null
$env:DOTNET_ROLL_FORWARD = 'LatestMajor'

$args = @('--capture', $capture, '--lang', $Lang, '--theme', $Theme) + $ExtraArgs
$p = Start-Process -FilePath $Exe -ArgumentList $args -PassThru
if (-not $p.WaitForExit($TimeoutSeconds * 1000)) {
    Stop-Process -Id $p.Id -Force
    Write-Output "TIMEOUT: DeskVault did not exit within $TimeoutSeconds s"
}
else {
    Write-Output "ExitCode: $($p.ExitCode)"
}
Get-ChildItem $capture -Filter *.png | ForEach-Object { Write-Output $_.FullName }
$log = Get-ChildItem (Join-Path $env:DESKVAULT_HOME 'logs') -Filter *.log -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
if ($log) { Write-Output '--- log tail ---'; Get-Content $log.FullName -Tail 30 -Encoding UTF8 }
