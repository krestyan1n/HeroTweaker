param(
    [string]$Configuration = 'Release',
    [string]$Version = '',
    [string]$PublishDirectory = '',
    [switch]$SkipAppBuild
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$installerProject = Join-Path $projectRoot 'HeroTweaker.Installer\HeroTweaker.Installer.csproj'
$appProject = Join-Path $projectRoot 'HeroTweaker.csproj'
$artifactRoot = Join-Path $projectRoot 'artifacts\installer'
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.dotnet-cli'
$env:NUGET_PACKAGES = Join-Path $projectRoot '.nuget-packages'

if (-not (Test-Path -LiteralPath $installerProject -PathType Leaf)) {
    throw "Installer project not found: $installerProject"
}
if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$projectXml = Get-Content -LiteralPath $appProject -Raw -Encoding UTF8
    $versionProperty = $projectXml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1
    if ($null -eq $versionProperty) { throw "Version property was not found in $appProject" }
    $Version = [string]$versionProperty.Version
}
if ($Version -notmatch '^\d+\.\d+\.\d+([.-][0-9A-Za-z.-]+)?$') {
    throw "Invalid installer version: $Version"
}

if ([string]::IsNullOrWhiteSpace($PublishDirectory)) {
    $PublishDirectory = Join-Path $projectRoot 'artifacts\release\publish\win-x64'
}

New-Item -ItemType Directory -Force -Path $artifactRoot | Out-Null
New-Item -ItemType Directory -Force -Path $env:DOTNET_CLI_HOME, $env:NUGET_PACKAGES | Out-Null

if (-not $SkipAppBuild) {
    $publishScript = Join-Path $PSScriptRoot 'Publish-Release.ps1'
    if (-not (Test-Path -LiteralPath $publishScript -PathType Leaf)) {
        throw "Publish script not found: $publishScript"
    }
    $publishArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $publishScript, '-Configuration', $Configuration)
    if (-not [string]::IsNullOrWhiteSpace($Version)) { $publishArgs += @('-Version', $Version) }
    & powershell.exe @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "Publish-Release.ps1 failed with exit code $LASTEXITCODE" }
    $PublishDirectory = Join-Path $projectRoot 'artifacts\release\publish\win-x64'
}

if (-not (Test-Path -LiteralPath $PublishDirectory -PathType Container)) {
    throw "Publish directory not found: $PublishDirectory"
}
$PublishDirectory = (Resolve-Path -LiteralPath $PublishDirectory).Path
$appExe = Join-Path $PublishDirectory 'HeroTweaker.exe'
$uiIndex = Join-Path $PublishDirectory 'ui-dist\index.html'
if (-not (Test-Path -LiteralPath $appExe -PathType Leaf)) {
    throw "Published HeroTweaker.exe was not found in $PublishDirectory"
}
if (-not (Test-Path -LiteralPath $uiIndex -PathType Leaf)) {
    throw "Published Web UI was not found: $uiIndex"
}

$artifactFull = (Resolve-Path -LiteralPath $artifactRoot).Path
function Assert-InsideArtifacts([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($artifactFull, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to modify a path outside artifacts\installer: $full"
    }
    return $full
}

$payloadDirectory = Assert-InsideArtifacts (Join-Path $artifactRoot 'payload')
$payloadZip = Join-Path $payloadDirectory 'payload.zip'
$metadataPath = Join-Path $payloadDirectory 'payload.meta.json'
$uninstallerOut = Assert-InsideArtifacts (Join-Path $artifactRoot 'uninstaller')
$installerOut = Assert-InsideArtifacts (Join-Path $artifactRoot 'installer-build')
$installerProjectDir = Split-Path -Parent $installerProject

foreach ($path in @($payloadDirectory, $uninstallerOut, $installerOut)) {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
}
New-Item -ItemType Directory -Force -Path $payloadDirectory | Out-Null

Write-Host "Packaging payload from: $PublishDirectory"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($PublishDirectory, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

$payloadFiles = @(Get-ChildItem -LiteralPath $PublishDirectory -Recurse -File)
$payloadFileCount = $payloadFiles.Count
$uncompressedBytes = [long](($payloadFiles | Measure-Object -Property Length -Sum).Sum)
$payloadCompressedBytes = (Get-Item -LiteralPath $payloadZip).Length
$payloadHash = (Get-FileHash -LiteralPath $payloadZip -Algorithm SHA256).Hash.ToLowerInvariant()
$metadata = [ordered]@{
    version = $Version
    payloadSha256 = $payloadHash
    fileCount = $payloadFileCount
    uncompressedBytes = $uncompressedBytes
    executableName = 'HeroTweaker.exe'
    builtAtUtc = [DateTime]::UtcNow.ToString('o')
}
$metadataJson = $metadata | ConvertTo-Json -Depth 4
[IO.File]::WriteAllText($metadataPath, $metadataJson, [Text.UTF8Encoding]::new($false))
Write-Host "Payload: $payloadFileCount files, $([math]::Round($payloadCompressedBytes / 1MB, 1)) MB compressed, SHA-256 $payloadHash"
$publishedAppVersion = (Get-Item -LiteralPath $appExe).VersionInfo.FileVersion
Write-Host "Published HeroTweaker.exe version: $publishedAppVersion"
if ($publishedAppVersion -and ($publishedAppVersion -notlike "$Version*")) {
    Write-Warning "Published application version ($publishedAppVersion) differs from installer version ($Version)."
}

function Reset-InstallerBuildOutputs {
    foreach ($name in @('bin', 'obj')) {
        $path = Join-Path $installerProjectDir $name
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
    }
}

function Invoke-DotnetBuild([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }
}

Write-Host "Building uninstaller (net48 WPF)..."
Reset-InstallerBuildOutputs
$uninstallerArgs = @(
    'build', $installerProject,
    '-c', $Configuration,
    '-p:UninstallerOnly=true',
    "-p:InstallerVersion=$Version",
    '--nologo',
    '-o', $uninstallerOut
)
Invoke-DotnetBuild $uninstallerArgs
$uninstallerExe = Join-Path $uninstallerOut 'HeroTweaker.Uninstall.exe'
if (-not (Test-Path -LiteralPath $uninstallerExe -PathType Leaf)) {
    throw "Uninstaller executable was not produced: $uninstallerExe"
}
Write-Host "Uninstaller built: $uninstallerExe ($([math]::Round((Get-Item -LiteralPath $uninstallerExe).Length / 1KB, 1)) KB)"

$setupBaseName = "HeroTweaker-$Version-win-x64-setup"
Write-Host "Building installer with embedded payload..."
Reset-InstallerBuildOutputs
$installerArgs = @(
    'build', $installerProject,
    '-c', $Configuration,
    "-p:InstallerVersion=$Version",
    "-p:AssemblyName=$setupBaseName",
    "-p:PayloadZip=$payloadZip",
    "-p:PayloadMetadata=$metadataPath",
    "-p:UninstallerExe=$uninstallerExe",
    '--nologo',
    '-o', $installerOut
)
Invoke-DotnetBuild $installerArgs
$builtInstallerExe = Join-Path $installerOut "$setupBaseName.exe"
if (-not (Test-Path -LiteralPath $builtInstallerExe -PathType Leaf)) {
    throw "Installer executable was not produced: $builtInstallerExe"
}

$setupPath = Join-Path $artifactFull "$setupBaseName.exe"
Copy-Item -LiteralPath $builtInstallerExe -Destination $setupPath -Force
$setupHash = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
$setupHashPath = "$setupPath.sha256"
Set-Content -LiteralPath $setupHashPath -Value "$setupHash  $setupBaseName.exe" -Encoding ascii

$releaseDirectory = Join-Path $projectRoot 'artifacts\release'
New-Item -ItemType Directory -Force -Path $releaseDirectory | Out-Null
$portableArchiveName = "HeroTweaker-$Version-win-x64-portable.zip"
$portableArchivePath = Join-Path $releaseDirectory $portableArchiveName
if (Test-Path -LiteralPath $portableArchivePath) { Remove-Item -LiteralPath $portableArchivePath -Force }
if (Test-Path -LiteralPath "$portableArchivePath.sha256") { Remove-Item -LiteralPath "$portableArchivePath.sha256" -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($PublishDirectory, $portableArchivePath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$portableHash = (Get-FileHash -LiteralPath $portableArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
$portableHashPath = "$portableArchivePath.sha256"
Set-Content -LiteralPath $portableHashPath -Value "$portableHash  $portableArchiveName" -Encoding ascii

Write-Host ""
Write-Host "Installer package: $setupPath"
Write-Host "Size: $([math]::Round((Get-Item -LiteralPath $setupPath).Length / 1MB, 1)) MB"
Write-Host "SHA-256: $setupHash"
Write-Host "Hash file: $setupHashPath"
Write-Host ""
Write-Host "Portable release: $portableArchivePath"
Write-Host "Size: $([math]::Round((Get-Item -LiteralPath $portableArchivePath).Length / 1MB, 1)) MB"
Write-Host "SHA-256: $portableHash"
Write-Host "Hash file: $portableHashPath"
