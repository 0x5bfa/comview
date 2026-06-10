param(
    [string]$Configuration = "Release",
    [string]$Version,
    [string]$LocalInstallerBaseUrl = "http://localhost:8765",
    [string]$PackageIdentityName = "0x5BFA.ComView",
    [string]$Publisher = "CN=0x5BFA",
    [string]$CertificateThumbprint,
    [switch]$CreateTestCertificate,
    [switch]$SkipZip
)

$ErrorActionPreference = "Stop"

$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$project = Join-Path $root "src\ComView\ComView.csproj"

function ConvertTo-MsixVersion {
    param([Parameter(Mandatory)][string]$Value)

    $baseVersion = ($Value -split '[-+]')[0]
    $parts = @($baseVersion -split '\.')
    if ($parts.Count -gt 4) {
        throw "MSIX package versions can have at most four numeric parts: $Value"
    }

    while ($parts.Count -lt 4) {
        $parts += "0"
    }

    foreach ($part in $parts) {
        if ($part -notmatch '^\d+$') {
            throw "MSIX package version parts must be numeric: $Value"
        }

        $number = [int]$part
        if ($number -lt 0 -or $number -gt 65535) {
            throw "MSIX package version part is out of range 0-65535: $Value"
        }
    }

    $parts -join "."
}

function Get-WindowsSdkTool {
    param([Parameter(Mandatory)][string]$Name)

    $sdkRoot = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    $tool = Get-ChildItem -LiteralPath $sdkRoot -Recurse -Filter $Name -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } |
        Sort-Object {
            $versionPart = $_.FullName.Substring($sdkRoot.Length).TrimStart('\').Split('\')[0]
            try { [version]$versionPart } catch { [version]"0.0.0.0" }
        } -Descending |
        Select-Object -First 1

    if (-not $tool) {
        throw "$Name was not found under $sdkRoot. Install the Windows SDK."
    }

    $tool.FullName
}

function Copy-PackageFiles {
    param([Parameter(Mandatory)][string]$Destination)

    if (Test-Path -LiteralPath $Destination) {
        Remove-Item -LiteralPath $Destination -Recurse -Force
    }

    New-Item -ItemType Directory -Path $Destination | Out-Null

    Get-ChildItem -LiteralPath $output -Force |
        Where-Object { $_.Extension -ne ".pdb" } |
        ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $Destination -Recurse -Force
        }

    Copy-Item -LiteralPath (Join-Path $root "third_party\oleviewdotnet\LICENSE") -Destination (Join-Path $Destination "GPL-3.0.txt") -Force
}

function New-PackageLogo {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][int]$Size,
        [int]$FontSize = 18
    )

    Add-Type -AssemblyName System.Drawing

    $bitmap = New-Object System.Drawing.Bitmap $Size, $Size
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.Clear([System.Drawing.Color]::FromArgb(32, 32, 32))

    $brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(235, 235, 235))
    $font = New-Object System.Drawing.Font "Segoe UI", $FontSize, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
    $format = New-Object System.Drawing.StringFormat
    $format.Alignment = [System.Drawing.StringAlignment]::Center
    $format.LineAlignment = [System.Drawing.StringAlignment]::Center
    $rect = New-Object System.Drawing.RectangleF 0, 0, $Size, $Size

    $graphics.DrawString("CV", $font, $brush, $rect, $format)
    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)

    $format.Dispose()
    $font.Dispose()
    $brush.Dispose()
    $graphics.Dispose()
    $bitmap.Dispose()
}

function New-PackageAssets {
    param([Parameter(Mandatory)][string]$AssetsDirectory)

    New-Item -ItemType Directory -Path $AssetsDirectory -Force | Out-Null
    New-PackageLogo -Path (Join-Path $AssetsDirectory "Square44x44Logo.png") -Size 44 -FontSize 16
    New-PackageLogo -Path (Join-Path $AssetsDirectory "Square150x150Logo.png") -Size 150 -FontSize 52
    New-PackageLogo -Path (Join-Path $AssetsDirectory "StoreLogo.png") -Size 50 -FontSize 18
}

function New-AppxManifest {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$IdentityName,
        [Parameter(Mandatory)][string]$IdentityPublisher,
        [Parameter(Mandatory)][string]$IdentityVersion
    )

    $escapedName = [System.Security.SecurityElement]::Escape($IdentityName)
    $escapedPublisher = [System.Security.SecurityElement]::Escape($IdentityPublisher)

@"
<?xml version="1.0" encoding="utf-8"?>
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:uap5="http://schemas.microsoft.com/appx/manifest/uap/windows10/5"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
  IgnorableNamespaces="uap uap5 rescap">

  <Identity Name="$escapedName"
            Publisher="$escapedPublisher"
            Version="$IdentityVersion"
            ProcessorArchitecture="x64" />

  <Properties>
    <DisplayName>ComView</DisplayName>
    <PublisherDisplayName>0x5BFA</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
    <Description>AI-friendly CLI for OleViewDotNet COM registry inspection.</Description>
  </Properties>

  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.17763.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>

  <Resources>
    <Resource Language="en-us" />
  </Resources>

  <Applications>
    <Application Id="ComView" Executable="comview.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements
        DisplayName="ComView"
        Description="AI-friendly CLI for OleViewDotNet COM registry inspection."
        BackgroundColor="transparent"
        Square44x44Logo="Assets\Square44x44Logo.png"
        Square150x150Logo="Assets\Square150x150Logo.png" />
      <Extensions>
        <uap5:Extension Category="windows.appExecutionAlias">
          <uap5:AppExecutionAlias>
            <uap5:ExecutionAlias Alias="comview.exe" />
          </uap5:AppExecutionAlias>
        </uap5:Extension>
      </Extensions>
    </Application>
  </Applications>

  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
"@ | Set-Content -LiteralPath $Path -Encoding utf8
}

function Get-WingetMsixHash {
    param([Parameter(Mandatory)][string]$Path)

    $hashOutput = winget hash --msix --file $Path
    $installerSha256 = $null
    $signatureSha256 = $null

    foreach ($line in $hashOutput) {
        if ($line -match '^\s*InstallerSha256:\s*([0-9A-Fa-f]{64})\s*$') {
            $installerSha256 = $matches[1].ToUpperInvariant()
        } elseif ($line -match '^\s*SignatureSha256:\s*([0-9A-Fa-f]{64})\s*$') {
            $signatureSha256 = $matches[1].ToUpperInvariant()
        } elseif (-not $installerSha256 -and $line -match '^\s*([0-9A-Fa-f]{64})\s*$') {
            $installerSha256 = $matches[1].ToUpperInvariant()
        }
    }

    if (-not $installerSha256) {
        $installerSha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant()
    }

    [pscustomobject]@{
        InstallerSha256 = $installerSha256
        SignatureSha256 = $signatureSha256
    }
}

function New-TestCertificate {
    param([Parameter(Mandatory)][string]$Subject)

    $certificate = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject $Subject `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -KeyAlgorithm RSA `
        -KeyLength 2048 `
        -KeyUsage DigitalSignature `
        -NotAfter (Get-Date).AddYears(3)

    $certificatePath = Join-Path $artifacts "$assetName-test.cer"
    Export-Certificate -Cert $certificate -FilePath $certificatePath | Out-Null
    $script:TestCertificatePath = $certificatePath

    $certificate.Thumbprint
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$projectXml = Get-Content -LiteralPath $project
    $Version = $projectXml.Project.PropertyGroup.Version
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "Could not determine package version."
}

$assetName = "comview-$Version-win-x64"
$msixVersion = ConvertTo-MsixVersion $Version
$artifacts = Join-Path $root "artifacts"
$stage = Join-Path $artifacts $assetName
$zip = Join-Path $artifacts "$assetName.zip"
$msixLayout = Join-Path $artifacts "$assetName-msix"
$msix = Join-Path $artifacts "$assetName.msix"
$output = Join-Path $root "src\ComView\bin\$Configuration"

dotnet build (Join-Path $root "ComView.slnx") -c $Configuration

if (-not $SkipZip) {
    Copy-PackageFiles -Destination $stage

    if (Test-Path -LiteralPath $zip) {
        Remove-Item -LiteralPath $zip -Force
    }

    Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip -Force
    $zipSha256 = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToUpperInvariant()
} else {
    $zip = $null
    $zipSha256 = $null
}

Copy-PackageFiles -Destination $msixLayout
New-PackageAssets -AssetsDirectory (Join-Path $msixLayout "Assets")
New-AppxManifest -Path (Join-Path $msixLayout "AppxManifest.xml") -IdentityName $PackageIdentityName -IdentityPublisher $Publisher -IdentityVersion $msixVersion

if (Test-Path -LiteralPath $msix) {
    Remove-Item -LiteralPath $msix -Force
}

$makeappx = Get-WindowsSdkTool "makeappx.exe"
& $makeappx pack /d $msixLayout /p $msix /o /nv
if ($LASTEXITCODE -ne 0) {
    throw "makeappx failed with exit code $LASTEXITCODE."
}

if ($CreateTestCertificate) {
    $CertificateThumbprint = New-TestCertificate -Subject $Publisher
}

if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
    $signtool = Get-WindowsSdkTool "signtool.exe"
    & $signtool sign /fd SHA256 /sha1 $CertificateThumbprint /v $msix
    if ($LASTEXITCODE -ne 0) {
        throw "signtool failed with exit code $LASTEXITCODE."
    }
}

$msixHash = Get-WingetMsixHash -Path $msix
$msixSha256 = $msixHash.InstallerSha256
$signatureSha256 = $msixHash.SignatureSha256

$localManifestDir = Join-Path $artifacts "winget-local\0x5BFA.ComView\$Version"
if (Test-Path -LiteralPath $localManifestDir) {
    Remove-Item -LiteralPath $localManifestDir -Recurse -Force
}
New-Item -ItemType Directory -Path $localManifestDir | Out-Null

$msixUri = "$($LocalInstallerBaseUrl.TrimEnd('/'))/$assetName.msix"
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

$installerManifest = @(
    "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.1.12.0.schema.json",
    "PackageIdentifier: 0x5BFA.ComView",
    "PackageVersion: $Version",
    "Platform:",
    "- Windows.Desktop",
    "MinimumOSVersion: 10.0.17763.0",
    "InstallerType: msix",
    "Scope: user",
    "InstallModes:",
    "- silent",
    "UpgradeBehavior: install",
    "Commands:",
    "- comview",
    "ReleaseDate: $releaseDate",
    "Installers:",
    "- Architecture: x64",
    "  InstallerUrl: $msixUri",
    "  InstallerSha256: $msixSha256"
)

if (-not [string]::IsNullOrWhiteSpace($signatureSha256)) {
    $installerManifest += "  SignatureSha256: $signatureSha256"
}

$installerManifest += @(
    "ManifestType: installer",
    "ManifestVersion: 1.12.0"
)

$installerManifest | Set-Content -LiteralPath (Join-Path $localManifestDir "0x5BFA.ComView.installer.yaml") -Encoding utf8

[pscustomobject]@{
    Version = $Version
    MsixVersion = $msixVersion
    Msix = $msix
    MsixSha256 = $msixSha256
    SignatureSha256 = $signatureSha256
    Zip = $zip
    ZipSha256 = $zipSha256
    LocalWingetManifest = $localManifestDir
    LocalInstallerUrl = $msixUri
    Signed = -not [string]::IsNullOrWhiteSpace($CertificateThumbprint)
    TestCertificate = $script:TestCertificatePath
}
