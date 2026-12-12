$ErrorActionPreference = 'Stop'
$tokenPath = Join-Path $env:LOCALAPPDATA 'Wynil\browser-token.txt'
if (-not (Test-Path -LiteralPath $tokenPath)) { throw 'Run the Wynil companion once before configuring the Lively package.' }
$token = (Get-Content -Raw -LiteralPath $tokenPath).Trim()
if ($token -notmatch '^[a-f0-9]{64}$') { throw 'The local companion token is invalid.' }
# A separate file, ignored by git: LivelyInfo.json is tracked and must never contain the token.
Set-Content -LiteralPath (Join-Path $PSScriptRoot 'wynil-token.js') -Value "window.wynilToken = '$token';" -Encoding ASCII
Write-Host 'Configured for this Windows account. Import the lively-package folder into Lively, and do not share wynil-token.js.'
