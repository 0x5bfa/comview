# ComView

ComView is an AI-friendly CLI for inspecting COM registration data through
OleViewDotNet.

The default output is console-oriented. Add `--json` to produce stable JSON for
automation and agent workflows.

## Build

```powershell
git submodule update --init --recursive
dotnet build -c Release
```

## Usage

```powershell
comview
comview --json
comview classes --filter shell --limit 20
comview classes --filter shell --json --limit 5
comview class 00021401-0000-0000-c000-000000000046 --json
comview interface 00000000-0000-0000-c000-000000000046 --json
comview save .\com.db
comview --db .\com.db --json
comview gui
```

## Packaging

```powershell
.\scripts\package.ps1
winget validate .\manifests\winget\0x5BFA.ComView\0.1.0
winget validate .\artifacts\winget-local\0x5BFA.ComView\0.1.0
```

The primary release asset is `artifacts\comview-<version>-win-x64.msix`.
The MSIX manifest declares an app execution alias for `comview.exe`, so users
can run `comview` after installation through the Windows app execution alias
path.

For local MSIX testing without a real code-signing certificate, create a
self-signed certificate and sign the package:

```powershell
.\scripts\package.ps1 -CreateTestCertificate
Add-AppxPackage -Register .\artifacts\comview-0.1.0-win-x64-msix\AppxManifest.xml
comview --version
Get-AppxPackage 0x5BFA.ComView | Remove-AppxPackage
```

The self-signed `.cer` is exported under `artifacts`. Trust it only on machines
where you explicitly want to sideload the test-signed MSIX. Public winget
submission requires a production code-signing certificate trusted by Windows.

The local manifest generated under `artifacts\winget-local` points to the MSIX
on `http://localhost:8765`. To install from that manifest, serve the artifacts
directory first:

```powershell
winget settings --enable LocalManifestFiles
python -m http.server 8765 -d .\artifacts
winget install --manifest .\artifacts\winget-local\0x5BFA.ComView\0.1.0
```

`LocalManifestFiles` is a winget admin setting. It must be enabled before local
manifest installs are accepted.

The manifest under `manifests\winget` is the GitHub Releases form intended for
`microsoft/winget-pkgs`.

Before public winget submission, regenerate the MSIX with that production
certificate and update `InstallerSha256` and `SignatureSha256` from:

```powershell
.\scripts\package.ps1 -CertificateThumbprint <thumbprint> -Publisher "<certificate subject>"
winget hash --msix --file .\artifacts\comview-0.1.0-win-x64.msix
```

## License

ComView links against OleViewDotNet and is distributed as GPL-3.0-or-later.
