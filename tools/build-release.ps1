param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '0.1.0',
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$releaseRoot = Join-Path $projectRoot 'dist\releases'
$packageName = "EdgeMeter-$Version-$Runtime"
$packagePath = Join-Path $releaseRoot $packageName
$archivePath = Join-Path $releaseRoot "$packageName.zip"
$checksumPath = Join-Path $releaseRoot "$packageName.sha256"

# Never reuse a populated output directory: old runtime files must not enter a release.
if ((Test-Path -LiteralPath $packagePath) -or (Test-Path -LiteralPath $archivePath) -or (Test-Path -LiteralPath $checksumPath)) {
    throw "Release output already exists. Choose a new version or remove the previous output: $packageName"
}

New-Item -ItemType Directory -Path $packagePath -Force | Out-Null
dotnet publish (Join-Path $projectRoot 'EdgeMeter.csproj') `
    --configuration Release --runtime $Runtime --self-contained true `
    --output $packagePath --nologo `
    "-p:Version=$Version" '-p:DebugType=None' '-p:DebugSymbols=false'
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed: $LASTEXITCODE" }

foreach ($file in @('README.md', 'ユーザーガイド.md', '起動.cmd')) {
    Copy-Item -LiteralPath (Join-Path $projectRoot $file) -Destination $packagePath
}

# Include the top-level folder so extracting the ZIP does not scatter DLLs.
Compress-Archive -LiteralPath $packagePath -DestinationPath $archivePath -CompressionLevel Optimal
$checksum = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
"$checksum  $packageName.zip" | Set-Content -LiteralPath $checksumPath -Encoding ascii

Write-Output "Archive: $archivePath"
Write-Output "SHA256: $checksum"
