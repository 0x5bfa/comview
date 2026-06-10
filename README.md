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

The local manifest generated under `artifacts\winget-local` points to the zip on
`http://localhost:8765`. To install from that manifest, serve the artifacts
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

## License

ComView links against OleViewDotNet and is distributed as GPL-3.0-or-later.
