param(
    [string]$Configuration = "Release",
    [string]$Version,
    [string]$LocalInstallerBaseUrl = "http://localhost:8765"
)

$ErrorActionPreference = "Stop"

$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$project = Join-Path $root "src\ComView\ComView.csproj"

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$projectXml = Get-Content -LiteralPath $project
    $Version = $projectXml.Project.PropertyGroup.Version
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "Could not determine package version."
}

$assetName = "comview-$Version-win-x64"
$artifacts = Join-Path $root "artifacts"
$stage = Join-Path $artifacts $assetName
$zip = Join-Path $artifacts "$assetName.zip"
$output = Join-Path $root "src\ComView\bin\$Configuration"

dotnet build (Join-Path $root "ComView.slnx") -c $Configuration

if (Test-Path -LiteralPath $stage) {
    Remove-Item -LiteralPath $stage -Recurse -Force
}

New-Item -ItemType Directory -Path $stage | Out-Null

Get-ChildItem -LiteralPath $output -Force |
    Where-Object { $_.Extension -ne ".pdb" } |
    ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $stage -Recurse -Force
    }

Copy-Item -LiteralPath (Join-Path $root "third_party\oleviewdotnet\LICENSE") -Destination (Join-Path $stage "GPL-3.0.txt") -Force

if (Test-Path -LiteralPath $zip) {
    Remove-Item -LiteralPath $zip -Force
}

Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip -Force
$sha256 = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToUpperInvariant()

$localManifestDir = Join-Path $artifacts "winget-local\0x5BFA.ComView\$Version"
if (Test-Path -LiteralPath $localManifestDir) {
    Remove-Item -LiteralPath $localManifestDir -Recurse -Force
}
New-Item -ItemType Directory -Path $localManifestDir | Out-Null

$zipUri = "$($LocalInstallerBaseUrl.TrimEnd('/'))/$assetName.zip"
$releaseDate = Get-Date -Format "yyyy-MM-dd"

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.1.12.0.schema.json
PackageIdentifier: 0x5BFA.ComView
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: 1.12.0
"@ | Set-Content -LiteralPath (Join-Path $localManifestDir "0x5BFA.ComView.yaml") -Encoding utf8

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.1.12.0.schema.json
PackageIdentifier: 0x5BFA.ComView
PackageVersion: $Version
PackageLocale: en-US
Publisher: 0x5BFA
PublisherUrl: https://github.com/0x5bfa
Author: 0x5BFA
PackageName: ComView
PackageUrl: https://github.com/0x5bfa/comview
License: GPL-3.0-or-later
LicenseUrl: https://github.com/0x5bfa/comview/blob/v$Version/LICENSE
ShortDescription: AI-friendly CLI for OleViewDotNet COM registry inspection.
Description: ComView exposes OleViewDotNet COM registry inspection through console tables and stable JSON output for automation.
Moniker: comview
Tags:
- com
- ole
- oleview
- windows
- cli
- json
- security
ReleaseNotesUrl: https://github.com/0x5bfa/comview/releases/tag/v$Version
ManifestType: defaultLocale
ManifestVersion: 1.12.0
"@ | Set-Content -LiteralPath (Join-Path $localManifestDir "0x5BFA.ComView.locale.en-US.yaml") -Encoding utf8

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.1.12.0.schema.json
PackageIdentifier: 0x5BFA.ComView
PackageVersion: $Version
InstallerType: zip
NestedInstallerType: portable
Commands:
- comview
ReleaseDate: $releaseDate
Installers:
- Architecture: x64
  InstallerUrl: $zipUri
  InstallerSha256: $sha256
  NestedInstallerFiles:
  - RelativeFilePath: comview.exe
    PortableCommandAlias: comview
ManifestType: installer
ManifestVersion: 1.12.0
"@ | Set-Content -LiteralPath (Join-Path $localManifestDir "0x5BFA.ComView.installer.yaml") -Encoding utf8

[pscustomobject]@{
    Version = $Version
    Zip = $zip
    Sha256 = $sha256
    LocalWingetManifest = $localManifestDir
    LocalInstallerUrl = $zipUri
}
