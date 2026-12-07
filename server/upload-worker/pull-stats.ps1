# Copies the mining stats summaries from the stats bucket to a folder on this PC (pulled-stats, which git ignores).
# Summaries already here (same size) are skipped. The bucket is left alone. It also saves the user counts as users.json.
# Needs the owner key: set $env:SUBSTRATE_OWNER_KEY, or keep it in owner-key.local.txt next to this script (git ignores it).
#   .\pull-stats.ps1                       # everything new into .\pulled-stats
#   .\pull-stats.ps1 -Out D:\stats         # somewhere else
# Then: node summarize-stats.mjs
param(
    [string]$Out = (Join-Path $PSScriptRoot 'pulled-stats'),
    [string]$Worker = 'https://substrate-upload.lukewwhited.workers.dev'
)
$ErrorActionPreference = 'Stop'

$key = $env:SUBSTRATE_OWNER_KEY
if (-not $key -and (Test-Path (Join-Path $PSScriptRoot 'owner-key.local.txt'))) {
    $key = (Get-Content (Join-Path $PSScriptRoot 'owner-key.local.txt') -Raw).Trim()
}
if (-not $key) { throw 'No owner key. Set SUBSTRATE_OWNER_KEY or create owner-key.local.txt.' }
$auth = @{ Authorization = "Bearer $key" }
$root = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force -Path $root | Out-Null

$copied = 0; $skipped = 0; $failed = 0
$cursor = $null
do {
    $url = "$Worker/v1/owner/stats/list"
    if ($cursor) { $url += '?cursor=' + [uri]::EscapeDataString($cursor) }
    $page = Invoke-RestMethod -Uri $url -Headers $auth
    foreach ($obj in $page.objects) {
        $name = [string]$obj.key
        # Only keys the Worker makes, so nothing can land outside the output folder.
        if ($name -notmatch '^stats/\d{4}-\d{2}-\d{2}/[0-9a-f]{16}-\d{1,16}\.json$') {
            Write-Warning "Skipping odd key: $name"; $failed++; continue
        }
        $target = [IO.Path]::GetFullPath((Join-Path $root ($name -replace '/', [IO.Path]::DirectorySeparatorChar)))
        if ((Test-Path $target) -and ((Get-Item $target).Length -eq [long]$obj.size)) { $skipped++; continue }

        New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
        $get = "$Worker/v1/owner/stats/object?key=" + [uri]::EscapeDataString($name)
        try { Invoke-WebRequest -Uri $get -Headers $auth -OutFile $target -UseBasicParsing }
        catch { Write-Warning "Download failed: $name ($($_.Exception.Message))"; $failed++; continue }
        if ((Get-Item $target).Length -ne [long]$obj.size) {
            Write-Warning "Size mismatch, try again later: $name"; Remove-Item $target -Force; $failed++; continue
        }
        $copied++
    }
    $cursor = $page.cursor
} while ($cursor)

try {
    Invoke-WebRequest -Uri "$Worker/v1/owner/stats/users" -Headers $auth -OutFile (Join-Path $root 'users.json') -UseBasicParsing
}
catch { Write-Warning "User counts not fetched: $($_.Exception.Message)" }

Write-Host "Copied $copied, already here $skipped, problems $failed."
Write-Host "Folder: $root"
