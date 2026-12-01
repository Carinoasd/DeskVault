<#
.SYNOPSIS
    Fills the winget manifest templates for one DeskVault release.
.DESCRIPTION
    Writes manifests\c\Carinoasd\DeskVault\<version>\ (the layout of microsoft/winget-pkgs) under -OutDir.
    The SHA-256 must be the one of the DeskVault.exe attached to the GitHub release: pass it with -Sha256 (from the
    release's SHA256SUMS.txt or its notes), or -FromRelease to read SHA256SUMS.txt from the release itself.
    The release date is the day the GitHub release was published (UTC) with -FromRelease, else today, unless
    -ReleaseDate is given.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\packaging\winget\New-WingetManifest.ps1 -Version 1.2.0 -FromRelease
#>
param(
    [Parameter(Mandatory)] [string]$Version,
    [string]$Sha256,
    [switch]$FromRelease,
    [string]$ReleaseDate,
    [string]$OutDir
)
$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 leaves $PSScriptRoot empty in param() defaults when started with -File.
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $OutDir) { $OutDir = Join-Path $here 'out' }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.1.0: $Version" }

if ($FromRelease) {
    $url = "https://github.com/Carinoasd/DeskVault/releases/download/v$Version/SHA256SUMS.txt"
    $response = Invoke-WebRequest -UseBasicParsing -Uri $url
    $text = if ($response.Content -is [byte[]]) { [Text.Encoding]::ASCII.GetString($response.Content) } else { [string]$response.Content }
    $line = ($text -split "`n") | Where-Object { $_ -match '\bDeskVault\.exe\s*$' } | Select-Object -First 1
    if (-not $line) { throw "SHA256SUMS.txt of v$Version does not list DeskVault.exe" }
    $Sha256 = ($line.Trim() -split '\s+')[0]
    if (-not $ReleaseDate) {
        $release = Invoke-RestMethod -UseBasicParsing -Uri "https://api.github.com/repos/Carinoasd/DeskVault/releases/tags/v$Version"
        $ReleaseDate = ([DateTimeOffset]$release.published_at).UtcDateTime.ToString('yyyy-MM-dd')
    }
}
if (-not $ReleaseDate) { $ReleaseDate = Get-Date -Format 'yyyy-MM-dd' }
if ($ReleaseDate -notmatch '^\d{4}-\d{2}-\d{2}$') { throw "ReleaseDate must look like 2026-11-29: $ReleaseDate" }
if ($Sha256 -notmatch '^[0-9A-Fa-f]{64}$') { throw 'Pass -Sha256 <64 hex characters> or -FromRelease.' }

$target = Join-Path $OutDir "manifests\c\Carinoasd\DeskVault\$Version"
New-Item -ItemType Directory -Force -Path $target | Out-Null
$utf8 = New-Object Text.UTF8Encoding $false
Get-ChildItem (Join-Path $here 'templates') -Filter '*.yaml' | ForEach-Object {
    $yaml = [IO.File]::ReadAllText($_.FullName)
    $yaml = $yaml.Replace('{{VERSION}}', $Version).Replace('{{SHA256}}', $Sha256.ToUpperInvariant()).Replace('{{RELEASE_DATE}}', $ReleaseDate)
    if ($yaml -match '\{\{') { throw "Unfilled placeholder in $($_.Name)" }
    [IO.File]::WriteAllText((Join-Path $target $_.Name), $yaml, $utf8)
}
Write-Host "Manifests: $target"
Write-Host "Validate:  winget validate --manifest `"$target`""
Write-Host "Try it:    winget install --manifest `"$target`""
