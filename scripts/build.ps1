param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$Installer
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$frontendRoot = Join-Path $projectRoot 'src\Wynil.Frontend'
$livelyRoot = Join-Path $projectRoot 'lively-package'
$publishRoot = Join-Path $projectRoot 'artifacts\publish\win-x64'
$version = ([xml](Get-Content -Raw -LiteralPath (Join-Path $projectRoot 'Directory.Build.props'))).Project.PropertyGroup.Version

# ErrorActionPreference does not cover native programs: without this, failed tests would still be packaged.
function Invoke-Step([string]$Name, [scriptblock]$Command) {
    Write-Host "== $Name" -ForegroundColor Cyan
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$Name failed with exit code $LASTEXITCODE." }
}

Push-Location $frontendRoot
try {
    Invoke-Step 'Install frontend packages' { npm ci }
    Invoke-Step 'Test frontend' { npm test }
    Invoke-Step 'Build frontend' { npm run build }
} finally { Pop-Location }

$livelyFiles = 'LivelyInfo.json', 'README.md', 'configure-lively.ps1', 'wynil-token.js'
Get-ChildItem -LiteralPath $livelyRoot -Force | Where-Object { $_.Name -notin $livelyFiles } | Remove-Item -Recurse -Force
Copy-Item -Path (Join-Path $frontendRoot 'dist\*') -Destination $livelyRoot -Recurse -Force

Invoke-Step 'Test solution' { dotnet test (Join-Path $projectRoot 'Wynil.sln') -c $Configuration }

# Start clean so that files dropped from the project do not end up in the installer.
if (Test-Path -LiteralPath $publishRoot) { Remove-Item -LiteralPath $publishRoot -Recurse -Force }
Invoke-Step 'Publish' {
    dotnet publish (Join-Path $projectRoot 'src\Wynil.App\Wynil.App.csproj') `
        -c $Configuration -r win-x64 --self-contained true `
        -p:PublishSingleFile=false -p:PublishReadyToRun=true -o $publishRoot
}

if ($Installer) {
    $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
    if (-not $iscc) {
        $iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    }
    if (-not $iscc) { throw 'Inno Setup 6 was not found. Install it, then run this script again with -Installer.' }
    Invoke-Step 'Build installer' { & $iscc "/DAppVersion=$version" (Join-Path $projectRoot 'installer\Wynil.iss') }
}
