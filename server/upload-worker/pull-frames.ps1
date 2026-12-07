# Copies frames from the upload bucket to a folder on this PC, then removes them from the bucket.
# A file is removed from the bucket only after it has downloaded in full and its size matches the listing.
# Needs the owner key: set $env:SUBSTRATE_OWNER_KEY, or keep it in owner-key.local.txt next to this script (git ignores it).
#   .\pull-frames.ps1                      # move everything into .\pulled-frames
#   .\pull-frames.ps1 -KeepRemote          # copy only, leave the bucket alone (14-day expiry still applies)
#   .\pull-frames.ps1 -Out D:\frames       # somewhere else
param(
    [string]$Out = (Join-Path $PSScriptRoot 'pulled-frames'),
    [string]$Worker = 'https://substrate-upload.lukewwhited.workers.dev',
    [switch]$KeepRemote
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

$copied = 0; $skipped = 0; $removed = 0; $failed = 0
$cursor = $null
do {
    $url = "$Worker/v1/owner/list"
    if ($cursor) { $url += '?cursor=' + [uri]::EscapeDataString($cursor) }
    $page = Invoke-RestMethod -Uri $url -Headers $auth
    foreach ($obj in $page.objects) {
        $key2 = [string]$obj.key
        # Refuse anything that could land outside the output folder.
        if ($key2 -match '\.\.' -or $key2.StartsWith('/') -or $key2 -notmatch '^[A-Za-z0-9._/-]+$') {
            Write-Warning "Skipping odd key: $key2"; $failed++; continue
        }
        $target = [IO.Path]::GetFullPath((Join-Path $root ($key2 -replace '/', [IO.Path]::DirectorySeparatorChar)))
        if (-not $target.StartsWith($root + [IO.Path]::DirectorySeparatorChar)) { Write-Warning "Skipping: $key2"; $failed++; continue }

        $have = (Test-Path $target) -and ((Get-Item $target).Length -eq [long]$obj.size)
        if (-not $have) {
            New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
            $get = "$Worker/v1/owner/object?key=" + [uri]::EscapeDataString($key2)
            try { Invoke-WebRequest -Uri $get -Headers $auth -OutFile $target -UseBasicParsing }
            catch { Write-Warning "Download failed: $key2 ($($_.Exception.Message))"; $failed++; continue }
            if ((Get-Item $target).Length -ne [long]$obj.size) {
                Write-Warning "Size mismatch, kept in bucket: $key2"; Remove-Item $target -Force; $failed++; continue
            }
            $copied++
        } else { $skipped++ }

        if (-not $KeepRemote) {
            $del = "$Worker/v1/owner/object?key=" + [uri]::EscapeDataString($key2)
            try { Invoke-RestMethod -Uri $del -Method Delete -Headers $auth | Out-Null; $removed++ }
            catch { Write-Warning "Could not remove from bucket: $key2" }
        }
    }
    $cursor = $page.cursor
} while ($cursor)

Write-Host "Copied $copied, already here $skipped, removed from bucket $removed, problems $failed."
Write-Host "Folder: $root"
