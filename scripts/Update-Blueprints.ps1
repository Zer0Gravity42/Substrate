<#
.SYNOPSIS
  Rebuilds src\Mining.Core\Data\blueprints.json (the crafting blueprints, their ingredients and quality curves, and which
  blueprints a mission reward gives) from the game's own files, already extracted.

.DESCRIPTION
  Reads the extract folder made for the gear table (scripts\Update-Gear.ps1 extracts Data\libs\foundry\records and
  Data\Localization\english\global.ini out of Data.p4k): the default is C:\SCTools\extract-<build>. Runs
  scripts\blueprints\make_blueprints.py on it. Nothing is written in the game folder.

  Default: prints a summary (counts, kinds, no-known-source) and writes nothing.
  -Apply:  writes the data file. Rebuild and run the tests afterwards.

  Stops with an error (and writes nothing) when the extract is missing or the game files have a shape the script does not
  know. The figures belong to Cloud Imperium Games.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\Update-Blueprints.ps1 -Build 4.10.201

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\Update-Blueprints.ps1 -Build 4.10.201 -Apply
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Build,
    [string]$ExtractFolder,
    [string]$Python = 'python',
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (-not $ExtractFolder) { $ExtractFolder = "C:\SCTools\extract-$Build" }
$records = Join-Path $ExtractFolder 'Data\libs\foundry\records'
$strings = Join-Path $ExtractFolder 'Data\Localization\english\global.ini'
$script = Join-Path $repo 'scripts\blueprints\make_blueprints.py'
$out = Join-Path $repo 'src\Mining.Core\Data\blueprints.json'

foreach ($p in @($records, $strings, $script)) {
    if (-not (Test-Path $p)) { Write-Host "Update-Blueprints: not found: $p" -ForegroundColor Red; exit 1 }
}

$pyArgs = @('-I', $script, '--records', $records, '--strings', $strings, '--build', $Build, '--out', $out)
if (-not $Apply) { $pyArgs += '--dry-run' }
& $Python @pyArgs
if ($LASTEXITCODE -ne 0) { Write-Host 'Update-Blueprints: the generator stopped; nothing was written.' -ForegroundColor Red; exit $LASTEXITCODE }
if (-not $Apply) { Write-Host 'Dry run only. Run again with -Apply to write src\Mining.Core\Data\blueprints.json.' }
