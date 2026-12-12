<#
.SYNOPSIS
    Builds the app in Release and makes the release assets: the app zip and checksums.txt.

.DESCRIPTION
    Builds src/Mining.App (which also builds Mining.Updater.exe beside it) into a clean folder with the given
    version stamped in, checks that the folder has the app, the updater and the models folder, then writes:

        <OutDir>\Substrate-<version>-win-x64.zip   the app folder's contents at the zip's top level
        <OutDir>\checksums.txt                         "<sha256>  <file name>" (sha256sum format)

    The models folder is git-ignored, so the build copies it only when models\ exists in the repository root.
    Without it the script stops, because the app needs the models at run time (-AllowMissingModels skips the check).

    Works in Windows PowerShell 5.1 and PowerShell 7. Run it from anywhere; paths are taken from the repository.

.EXAMPLE
    pwsh scripts/Package-Release.ps1 -Version 1.2.0
.EXAMPLE
    powershell -File scripts\Package-Release.ps1 -Version 1.3.0-beta.1 -OutDir C:\temp\release
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Version,

    [string] $OutDir,

    [switch] $AllowMissingModels
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# SemVer X.Y.Z with an optional -prerelease (a leading v, as in the tag, is dropped).
$Version = $Version.Trim() -replace '^[vV]', ''
if ($Version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$') {
    throw "Version '$Version' is not X.Y.Z or X.Y.Z-prerelease."
}

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $OutDir) { $OutDir = Join-Path $repo 'dist' }
$OutDir = [System.IO.Path]::GetFullPath($OutDir)
$stage = Join-Path $repo "artifacts\package\Substrate-$Version-win-x64"
$zipName = "Substrate-$Version-win-x64.zip"
$zipPath = Join-Path $OutDir $zipName
$sumsPath = Join-Path $OutDir 'checksums.txt'

if (-not $AllowMissingModels -and -not (Test-Path (Join-Path $repo 'models'))) {
    throw "models\ is missing in $repo. The app needs it at run time; put the models there first (or pass -AllowMissingModels)."
}

Write-Host "Building Mining.App $Version (Release) into $stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
& dotnet build (Join-Path $repo 'src\Mining.App\Mining.App.csproj') -c Release -o $stage "-p:Version=$Version" -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)." }

foreach ($needed in 'Mining.App.exe', 'Mining.Updater.exe', 'Mining.Updater.dll', 'Mining.Updater.runtimeconfig.json') {
    if (-not (Test-Path (Join-Path $stage $needed))) { throw "The build output has no $needed." }
}
$models = Join-Path $stage 'models'
if (-not $AllowMissingModels) {
    if (-not (Test-Path $models) -or -not (Get-ChildItem $models -Recurse -File | Select-Object -First 1)) {
        throw "The build output has no models folder (or it is empty): $models"
    }
    # The refinery terminal reader reads its fields with the line model: without it a new player gets no refinery reading.
    if (-not (Test-Path (Join-Path $models 'textline'))) { throw "The build output has no models\textline (the line model): $models" }
}

# Debug symbols stay out of the zip (smaller download).
Get-ChildItem $stage -Recurse -Filter '*.pdb' | Remove-Item -Force

New-Item -ItemType Directory -Force $OutDir | Out-Null
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
# Entry by entry with '/' separators (Windows PowerShell 5.1's CreateFromDirectory writes '\', which is not standard).
$zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    $prefix = $stage.TrimEnd('\') + '\'
    foreach ($file in Get-ChildItem $stage -Recurse -File | Sort-Object FullName) {
        $entry = $file.FullName.Substring($prefix.Length).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entry, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally {
    $zip.Dispose()
}

$hash = (Get-FileHash -Algorithm SHA256 $zipPath).Hash.ToLowerInvariant()
# sha256sum format, LF line ends, no BOM: what the app's checksum check reads.
[System.IO.File]::WriteAllText($sumsPath, "$hash  $zipName`n", (New-Object System.Text.UTF8Encoding($false)))

$size = (Get-Item $zipPath).Length
$files = (Get-ChildItem $stage -Recurse -File).Count
Write-Host ("Made {0} ({1:N1} MB, {2} files) and checksums.txt in {3}" -f $zipName, ($size / 1MB), $files, $OutDir)
Write-Host "sha256 $hash"
