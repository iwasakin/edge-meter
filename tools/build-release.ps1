#requires -Version 7.0
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '0.1.1',
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [switch]$FrameworkDependent
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$releaseRoot = Join-Path $projectRoot 'dist\releases'
$packageName = "EdgeMeter-$Version-$Runtime"
if ($FrameworkDependent) { $packageName += '-framework-dependent' }
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }
$packagePath = Join-Path $releaseRoot $packageName
$appPath = Join-Path $packagePath 'app'
$docsPath = Join-Path $packagePath 'docs'
$archivePath = Join-Path $releaseRoot "$packageName.zip"
$checksumPath = Join-Path $releaseRoot "$packageName.sha256"

# Never reuse a populated output directory: old runtime files must not enter a release.
if ((Test-Path -LiteralPath $packagePath) -or (Test-Path -LiteralPath $archivePath) -or (Test-Path -LiteralPath $checksumPath)) {
    throw "Release output already exists. Choose a new version or remove the previous output: $packageName"
}

New-Item -ItemType Directory -Path $appPath, $docsPath -Force | Out-Null
dotnet publish (Join-Path $projectRoot 'EdgeMeter.csproj') `
    --configuration Release --runtime $Runtime --self-contained $selfContained `
    --output $appPath --nologo `
    "-p:Version=$Version" '-p:DebugType=None' '-p:DebugSymbols=false'
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed: $LASTEXITCODE" }

# Generate the native .NET apphost at the package root with the managed entry
# point bound to app/EdgeMeter.dll. Environment.ProcessPath remains the root EXE,
# so Windows startup registration keeps using the same user-facing entry point.
dotnet msbuild (Join-Path $projectRoot 'EdgeMeter.csproj') -nologo `
    -target:CreatePackagedAppHost -property:Configuration=Release `
    "-property:RuntimeIdentifier=$Runtime" "-property:PackageDirectory=$packagePath"
if ($LASTEXITCODE -ne 0) { throw "Packaged apphost creation failed: $LASTEXITCODE" }
Remove-Item -LiteralPath (Join-Path $appPath 'EdgeMeter.exe')

# Centralize the framework's satellite assemblies and register their new paths
# in the dependency manifest so normal .NET culture fallback continues to work.
if (-not $FrameworkDependent) {
    $languagePath = Join-Path $appPath 'languages'
    New-Item -ItemType Directory -Path $languagePath | Out-Null
    $appPrefix = [IO.Path]::GetFullPath($appPath).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $resources = @{}
    foreach ($directory in Get-ChildItem -LiteralPath $appPath -Directory) {
        $satellites = @(Get-ChildItem -LiteralPath $directory.FullName -File -Filter '*.resources.dll')
        if ($satellites.Count -eq 0) { continue }
        [void][Globalization.CultureInfo]::GetCultureInfo($directory.Name)
        $destination = [IO.Path]::GetFullPath((Join-Path $languagePath $directory.Name))
        if (-not $directory.FullName.StartsWith($appPrefix, [StringComparison]::OrdinalIgnoreCase) -or
            -not $destination.StartsWith($appPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Language file paths must stay inside the package app directory.'
        }
        foreach ($satellite in $satellites) {
            $resources["languages/$($directory.Name)/$($satellite.Name)"] = @{ locale = $directory.Name }
        }
        Move-Item -LiteralPath $directory.FullName -Destination $destination
    }
    if ($resources.Count -eq 0) { throw 'No language resources found in the published application.' }
    $depsPath = Join-Path $appPath 'EdgeMeter.deps.json'
    $dependencies = Get-Content -LiteralPath $depsPath -Raw | ConvertFrom-Json -AsHashtable
    $desktopTargets = 0
    foreach ($target in $dependencies.targets.Values) {
        $desktopKey = @($target.Keys | Where-Object { $_.StartsWith('runtimepack.Microsoft.WindowsDesktop.App.Runtime.') })
        if ($desktopKey.Count -eq 0) { continue }
        if ($desktopKey.Count -ne 1) { throw 'Expected exactly one Windows Desktop runtime entry.' }
        $target[$desktopKey[0]]['resources'] = $resources
        $desktopTargets++
    }
    if ($desktopTargets -eq 0) { throw 'Windows Desktop runtime was not found in the dependency manifest.' }
    $dependencies | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $depsPath -Encoding utf8NoBOM
}

foreach ($file in @('README.md', 'ユーザーガイド.md')) {
    Copy-Item -LiteralPath (Join-Path $projectRoot $file) -Destination $docsPath
}

# Include the top-level folder so extracting the ZIP does not scatter DLLs.
Compress-Archive -LiteralPath $packagePath -DestinationPath $archivePath -CompressionLevel Optimal
$checksum = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
"$checksum  $packageName.zip" | Set-Content -LiteralPath $checksumPath -Encoding ascii

Write-Output "Archive: $archivePath"
Write-Output "SHA256: $checksum"
