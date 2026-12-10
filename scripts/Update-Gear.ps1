<#
.SYNOPSIS
  Rebuilds src\Mining.Core\Data\mining-gear.json (laser heads, modules, gadgets, mining ships) from the installed
  Star Citizen's own game files.

.DESCRIPTION
  1. Reads the game build from build_manifest.id in the game folder (LIVE by default).
  2. Extracts the game database (Data\Game2.dcb) and the English strings (Data\Localization\english\global.ini)
     out of Data.p4k with unp4k, into a work folder of its own (nothing is written in the game folder).
  3. Turns the database into XML with unforge (about 2 GB, a minute or so).
  4. Runs scripts\gear\make_gear_table.py on it, which writes the gear table.

  Steps 2 and 3 are skipped when the work folder for that build already has their output.
  unp4k and unforge come from https://github.com/dolkensp/unp4k/releases (unp4k-win-x64 and unforge-win-x64);
  unzip them anywhere under -ToolsFolder.

  The figures belong to Cloud Imperium Games. Rebuild and run the tests afterwards.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\Update-Gear.ps1

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\Update-Gear.ps1 -GameFolder "D:\Games\StarCitizen\PTU" -Python C:\venv\Scripts\python.exe
#>
[CmdletBinding()]
param(
    [string]$GameFolder,
    [string]$ToolsFolder = 'C:\SCTools',
    [string]$WorkFolder,
    [string]$Python = 'python',
    [string]$OutFile
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (-not $OutFile) { $OutFile = Join-Path $repo 'src\Mining.Core\Data\mining-gear.json' }

function Stop-Script([string]$Message) {
    Write-Host "Update-Gear: $Message" -ForegroundColor Red
    exit 1
}

# The game folder: the one given, else the usual LIVE installs.
if (-not $GameFolder) {
    $GameFolder = @(
        'C:\Program Files\Roberts Space Industries\StarCitizen\LIVE',
        'D:\Roberts Space Industries\StarCitizen\LIVE',
        'D:\Program Files\Roberts Space Industries\StarCitizen\LIVE',
        'E:\Roberts Space Industries\StarCitizen\LIVE'
    ) | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'Data.p4k') } | Select-Object -First 1
    if (-not $GameFolder) { Stop-Script 'no Star Citizen install found; pass -GameFolder' }
}
$p4k = Join-Path $GameFolder 'Data.p4k'
if (-not (Test-Path -LiteralPath $p4k)) { Stop-Script "no Data.p4k in $GameFolder" }

$manifest = Join-Path $GameFolder 'build_manifest.id'
if (-not (Test-Path -LiteralPath $manifest)) { Stop-Script "no build_manifest.id in $GameFolder" }
$build = (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).Data.Version
if (-not $build) { Stop-Script 'build_manifest.id names no version' }
Write-Host "Game: $GameFolder, build $build"

$unp4k = Get-ChildItem -LiteralPath $ToolsFolder -Recurse -Filter 'unp4k.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
$unforge = Get-ChildItem -LiteralPath $ToolsFolder -Recurse -Filter 'unforge.cli.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $unp4k -or -not $unforge) { Stop-Script "unp4k.exe and unforge.cli.exe not found under $ToolsFolder (https://github.com/dolkensp/unp4k/releases)" }

if (-not $WorkFolder) { $WorkFolder = Join-Path $ToolsFolder "extract-$build" }
New-Item -ItemType Directory -Force -Path $WorkFolder | Out-Null
$dcb = Join-Path $WorkFolder 'Data\Game2.dcb'
$strings = Join-Path $WorkFolder 'Data\Localization\english\global.ini'
$records = Join-Path $WorkFolder 'Data\libs\foundry\records'

# unp4k writes into the folder it runs in.
Push-Location $WorkFolder
try {
    if (-not (Test-Path -LiteralPath $dcb)) {
        Write-Host 'Extracting the game database...'
        & $unp4k.FullName $p4k '*.dcb' | Out-Null
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dcb)) { Stop-Script 'unp4k did not extract Data\Game2.dcb' }
    }
    if (-not (Test-Path -LiteralPath $strings)) {
        Write-Host 'Extracting the English strings...'
        & $unp4k.FullName $p4k '*english/global.ini' | Out-Null
        if (-not (Test-Path -LiteralPath $strings)) { & $unp4k.FullName $p4k 'global.ini' | Out-Null }
        if (-not (Test-Path -LiteralPath $strings)) { Stop-Script 'unp4k did not extract the English global.ini' }
    }
} finally {
    Pop-Location
}

if (-not (Test-Path -LiteralPath (Join-Path $records 'entities\scitem\ships\weapons'))) {
    Write-Host 'Converting the game database to XML (about 2 GB)...'
    & $unforge.FullName $dcb | Out-Null
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $records)) { Stop-Script 'unforge did not write libs\foundry\records' }
}

& $Python -I (Join-Path $PSScriptRoot 'gear\make_gear_table.py') --records $records --strings $strings --build $build --out $OutFile
if ($LASTEXITCODE -ne 0) { Stop-Script 'the gear table was not written' }
Write-Host "Done. Rebuild and run the tests; git diff $OutFile shows what changed."
