<#
.SYNOPSIS
  Compares the ship-mining ore signatures in scunpacked-data's resources.json with the app's
  ores.json, and rewrites ores.json only when -Apply is given.

.DESCRIPTION
  Downloads resources/resources.json from the scunpacked-data repository (public JSON, no key,
  nothing about you is sent), keeps the ship-mining rocks (Kind "mineable", keys
  MineableRock_Asteroid<Tier>_<Ore> and MineableRock_Surface<Tier>_<Ore>, templates excluded),
  takes one signature per ore and prints the differences against the current file.

  Default: print the diff only. Nothing is written.
  -Apply:  also write the new list to -OutFile, in the same shape as before
           ({"maxRocks":N,"ores":[{"name":..,"signature":..}, ...]}, sorted by signature,
           maxRocks kept from the current file). Rebuild and run the tests afterwards.

  Stops with an error (and writes nothing) when the download fails, the file is not the
  expected shape, no ship-mining ore is found, or one ore has two different signatures.

  resources.json does not state a game version. The script says so; check the date of the
  latest commit in the scunpacked-data repository to see which patch the data came from.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\Update-Ores.ps1
  Downloads and prints the diff against src\Mining.Core\Data\ores.json.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\Update-Ores.ps1 -SourceFile C:\temp\resources.json
  Uses a copy downloaded earlier instead of downloading again.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\Update-Ores.ps1 -Apply
  Downloads, prints the diff and overwrites ores.json when anything changed.
#>
[CmdletBinding()]
param(
    [string]$OutFile,
    [string]$SourceUrl = 'https://raw.githubusercontent.com/StarCitizenWiki/scunpacked-data/master/resources/resources.json',
    [string]$SourceFile,
    [string]$SaveDownloadTo,
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 leaves $PSScriptRoot empty inside param defaults, so the default is set here.
if (-not $OutFile) { $OutFile = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Mining.Core\Data\ores.json' }

function Stop-Script([string]$Message) {
    Write-Host "Update-Ores: $Message" -ForegroundColor Red
    exit 1
}

# 1. The source JSON: a local copy, or one download.
if ($SourceFile) {
    if (-not (Test-Path -LiteralPath $SourceFile)) { Stop-Script "source file not found: $SourceFile" }
    $raw = [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath $SourceFile).Path)
    Write-Host "Source: $SourceFile"
} else {
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        $response = Invoke-WebRequest -Uri $SourceUrl -UseBasicParsing -TimeoutSec 60
        $raw = $response.Content
        if ($raw -is [byte[]]) { $raw = [System.Text.Encoding]::UTF8.GetString($raw) }
    } catch {
        Stop-Script "could not download $SourceUrl ($($_.Exception.Message)). The file may have moved in the scunpacked-data repository; ores.json was not changed."
    }
    Write-Host "Source: $SourceUrl ($($raw.Length) characters)"
    if ($SaveDownloadTo) {
        [System.IO.File]::WriteAllText($SaveDownloadTo, $raw, (New-Object System.Text.UTF8Encoding $false))
        Write-Host "Saved the download to $SaveDownloadTo"
    }
}

try {
    $records = $raw | ConvertFrom-Json
} catch {
    Stop-Script "the source is not JSON ($($_.Exception.Message)); ores.json was not changed."
}
if ($records -isnot [array] -or $records.Count -eq 0) {
    Stop-Script "expected a JSON array of resource records; got something else. The format may have changed; ores.json was not changed."
}

# 2. Ship-mining ores: one signature per ore name.
$pattern = '^MineableRock_(Asteroid|Surface)(Legendary|Epic|Rare|Uncommon|Common)_([A-Za-z]+)(_.*)?$'
$found = @{}
foreach ($r in $records) {
    if ($r.Kind -ne 'mineable' -or -not $r.Key) { continue }
    $m = [regex]::Match([string]$r.Key, $pattern)
    if (-not $m.Success) { continue }
    $name = $m.Groups[3].Value
    if ($name -eq 'TEMPLATE') { continue }
    $sig = [int]$r.Signature
    if ($sig -le 0) { continue }
    if ($found.ContainsKey($name) -and $found[$name] -ne $sig) {
        Stop-Script "$name has two signatures in the source ($($found[$name]) and $sig, key $($r.Key)); ores.json was not changed."
    }
    $found[$name] = $sig
}
if ($found.Count -eq 0) {
    Stop-Script "no ship-mining ore (MineableRock_Asteroid*/Surface*) found; the format may have changed. ores.json was not changed."
}
$new = $found.GetEnumerator() | Sort-Object @{ Expression = { $_.Value } }, @{ Expression = { $_.Key } } |
    ForEach-Object { [pscustomobject]@{ name = $_.Key; signature = $_.Value } }

# 3. The current file.
$maxRocks = 12
$current = @()
if (Test-Path -LiteralPath $OutFile) {
    $cur = [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath $OutFile).Path) | ConvertFrom-Json
    if ($cur.maxRocks) { $maxRocks = [int]$cur.maxRocks }
    $current = @($cur.ores)
} else {
    Write-Host "No current file at $OutFile; everything counts as added."
}

# 4. The diff.
$curMap = @{}
foreach ($o in $current) { $curMap[[string]$o.name] = [int]$o.signature }
$newMap = @{}
foreach ($o in $new) { $newMap[$o.name] = $o.signature }

$changes = New-Object System.Collections.Generic.List[string]
foreach ($o in $new) {
    if (-not $curMap.ContainsKey($o.name)) { $changes.Add("  + $($o.name) $($o.signature) (new)") }
    elseif ($curMap[$o.name] -ne $o.signature) { $changes.Add("  ~ $($o.name) $($curMap[$o.name]) -> $($o.signature)") }
}
foreach ($o in $current) {
    if (-not $newMap.ContainsKey([string]$o.name)) { $changes.Add("  - $($o.name) $($o.signature) (not in the source)") }
}
$orderSame = (($current | ForEach-Object { $_.name }) -join ',') -eq (($new | ForEach-Object { $_.name }) -join ',')

$version = $null
foreach ($field in 'GameVersion', 'Version', 'version', 'gameVersion') {
    if ($records[0].PSObject.Properties.Name -contains $field) { $version = $records[0].$field; break }
}
Write-Host ("Game version of the data: " + $(if ($version) { $version } else { 'not stated in resources.json (check the date of the latest scunpacked-data commit)' }))
Write-Host "Ship-mining ores in the source: $($new.Count); in $(Split-Path $OutFile -Leaf): $($current.Count)"
if ($changes.Count -eq 0) {
    Write-Host ("No differences: every ore and signature is unchanged" + $(if ($orderSame) { '.' } else { ' (order differs only).' }))
} else {
    Write-Host "Differences ($($changes.Count)):"
    $changes | ForEach-Object { Write-Host $_ }
}

if (-not $Apply) {
    Write-Host 'Diff only: nothing was written. Run again with -Apply to overwrite the file.'
    exit 0
}
if ($changes.Count -eq 0 -and $orderSame) {
    Write-Host 'Nothing to write.'
    exit 0
}

# 5. Write, in the same shape and style as the hand-written file (LF, no BOM).
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('{')
$lines.Add("  `"maxRocks`": $maxRocks,")
$lines.Add('  "ores": [')
for ($i = 0; $i -lt $new.Count; $i++) {
    $comma = if ($i -lt $new.Count - 1) { ',' } else { '' }
    $lines.Add("    { `"name`": `"$($new[$i].name)`", `"signature`": $($new[$i].signature) }$comma")
}
$lines.Add('  ]')
$lines.Add('}')
[System.IO.File]::WriteAllText($OutFile, (($lines -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding $false))
Write-Host "Wrote $($new.Count) ores to $OutFile. Rebuild and run the tests (dotnet test MiningOverlay.sln)."
