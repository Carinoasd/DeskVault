# Builds, tests and publishes the portable DeskVault.exe (self-contained, no .NET runtime required).
#   powershell -ExecutionPolicy Bypass -File .\publish.ps1
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$Output = (Join-Path $PSScriptRoot "publish\$Runtime")
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

Write-Host "==> dotnet build ($Configuration)" -ForegroundColor Cyan
dotnet build DeskVault.sln -c $Configuration
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

Write-Host "==> dotnet test ($Configuration)" -ForegroundColor Cyan
dotnet test DeskVault.sln -c $Configuration --no-build
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }

Write-Host "==> dotnet publish -r $Runtime --self-contained" -ForegroundColor Cyan
dotnet publish src\DeskVault.App\DeskVault.App.csproj -c $Configuration -r $Runtime --self-contained true -o $Output
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }

$exe = Join-Path $Output 'DeskVault.exe'
if (-not (Test-Path $exe)) { throw "DeskVault.exe not found in $Output" }
$size = [Math]::Round((Get-Item $exe).Length / 1MB, 1)
# Published next to the exe (attach it to the GitHub release): the in-app updater cross-checks it with the
# asset digest and the release notes before installing anything.
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash
Set-Content -Path (Join-Path $Output 'SHA256SUMS.txt') -Value "$hash  DeskVault.exe" -Encoding ascii
Write-Host "==> Done: $exe ($size MB)" -ForegroundColor Green
Write-Host "==> SHA-256: $hash (SHA256SUMS.txt)" -ForegroundColor Green
