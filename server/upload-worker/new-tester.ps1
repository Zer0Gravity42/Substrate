# Makes an invite code for one tester and stores only its SHA-256 in the CODES namespace.
# The code is printed once (and appended to codes.local.txt, which git ignores). Send it to the tester yourself.
#   .\new-tester.ps1 -Tester alex                 # new code, 300 files a day
#   .\new-tester.ps1 -Tester alex -DailyFiles 600
#   .\new-tester.ps1 -Tester alex -Disable -Code <their code>   # switch a code off
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9-]{2,24}$')][string]$Tester,
    [int]$DailyFiles = 300,
    [switch]$Disable,
    [string]$Code
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if (-not $Code) {
    $bytes = New-Object byte[] 18
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $Code = ([Convert]::ToBase64String($bytes) -replace '[+/=]', '').Substring(0, 20)
}
$sha = [System.Security.Cryptography.SHA256]::Create()
$hash = -join ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Code)) | ForEach-Object { $_.ToString('x2') })

$record = @{ tester = $Tester; enabled = -not $Disable; dailyFiles = $DailyFiles } | ConvertTo-Json -Compress
$file = New-TemporaryFile
Set-Content -Path $file -Value $record -Encoding ascii -NoNewline
npx wrangler kv key put --binding CODES "code:$hash" --path $file --remote
Remove-Item $file

if ($Disable) { Write-Host "Code for $Tester switched off." }
else {
    Add-Content -Path codes.local.txt -Value "$(Get-Date -Format s)  $Tester  $Code"
    Write-Host "Invite code for ${Tester}: $Code"
}
