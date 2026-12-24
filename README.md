# Power BI Project Converter

**Preview release `v0.9.0-preview`** — a free, MIT-licensed, local Windows utility for bidirectional **PBIX <-> PBIP** conversion through the installed Power BI Desktop's native **Save As**. Not affiliated with Microsoft.

> **Preview status:** unsigned self-contained Windows x64 build. Live Power BI Desktop validation is limited to the matrix recorded in [docs/test-results/v0.9.0-preview.md](docs/test-results/v0.9.0-preview.md). It is not production-ready and makes no guarantee of compatibility with arbitrary reports, Power BI Desktop versions or locales. See [Limitations](#limitations).

## Why use it

Eight practical business use cases:

1. **Move SharePoint/OneDrive report archives into Git** — convert PBIX files into inspectable PBIP project folders with text report and model definitions.
2. **Code review and pull-request diffs** — compare branch changes to report pages, bookmarks, TMDL model definitions and metadata instead of opaque binary files.
3. **AI-assisted development with local tooling** — make report/model definitions readable to the local tools you choose. The converter itself makes no AI or cloud calls; Power BI Desktop may access configured sources.
4. **Consulting and client handover** — deliver a reproducible source project alongside the report, with model and report definitions in open formats.
5. **Historical version comparison and audit** — retain readable snapshots of report layout and model definitions over time.
6. **Stakeholder delivery and round-trip** — package a PBIP project back into a single PBIX file for colleagues who need a conventional report file.
7. **Portfolio normalization and backup** — convert a folder of PBIX reports into consistent project folders for archival or onboarding.
8. **Developer onboarding and documentation** — let new team members study real report/model structure in source form without relying on screenshots.

## Features

- **Bidirectional conversion:** `PBIX -> PBIP` and `PBIP -> PBIX` for a single file or a folder tree.
- **Native serialization only:** conversion is performed by Power BI Desktop's own Save As. The converter never parses the PBIX binary format, never synthesizes PBIR/TMDL/TMSL itself and never uses global keyboard/mouse simulation.
- **Source protection:** every input is copied to a private local staging folder first; the source is fingerprinted before and after conversion and is never opened directly.
- **Fail-closed dialog policy:** only two positively identified optional Desktop dialogs may be dismissed (the email sign-in prompt and the Q&A retirement announcement) using explicitly approved decline controls. Credential, security, overwrite, unsaved-change, permission, error and unknown dialogs stop the batch. Legacy IE-hosted dialogs are read through scoped MSAA with protected-state detection.
- **Structural output validation:** validates PBIP references and containment, legacy and enhanced PBIR anchors, TMDL/TMSL structures and all project JSON. PBIX output is checked for native save completion and a stable non-empty file (no binary parsing).
- **Safe publication:** outputs are published to unique folders, never overwritten, and support same-volume moves as well as verified cross-volume copies.
- **Crash-tolerant manifest:** `history.json` is written atomically with a `Pending` publish journal. Failed manifest persistence never marks incomplete output as successful; retry adopts an already validated pending output instead of creating duplicates.
- **Safe re-runs:** unchanged, validated outputs are skipped (`UNCHANGED`); failed or blocked items stop the batch and retain staging for inspection.
- **Private staging with cleanup:** `%LOCALAPPDATA%\PowerBIProjectConverter\staging\work-<guid>` has a user-only protected ACL. Only app-owned staging folders are cleaned, and only after successful publish.
- **Disk-space preflight and cooperative cancellation:** checks free space before touching the destination; copies and hashes in 1 MiB chunks with cancellation.
- **Path and cloud-file safety:** junctions, symlinks and OneDrive/SharePoint Files On-Demand placeholders are rejected instead of silently skipped or traversed.
- **GUI and CLI parity:** both executables wrap the same engine and adapter. The WPF GUI provides setup, options, safety guidance, progress and activity log; the CLI exposes a versioned JSON Lines contract and stable exit codes.
- **No application telemetry, cloud service or AI:** conversion is local; Power BI Desktop may connect to configured data sources. Choose private local output folders and verify the output.

## Installation

Download the preview package `PowerBIProjectConverter-v0.9.0-preview-win-x64.zip` from [GitHub Releases](https://github.com/mohammedadnant/powerbi-project-converter/releases/tag/v0.9.0-preview), then verify `SHA256SUMS.txt` and extract it to a local folder, for example `C:\Tools\PowerBIProjectConverter-v0.9.0-preview-win-x64`.

The package is a **self-contained `win-x64` folder deployment** (the .NET 10 runtime is included; no separate .NET install is required):

```text
gui\PowerBIProjectConverter.exe   WPF desktop app
cli\pbix-converter.exe            CLI
LICENSE                           MIT license
THIRD-PARTY-NOTICES.md            bundled .NET runtime notices
QUICKSTART.md                     short first-run guide
README.md                         this document
```

**Requirements:**

- Windows x64 with an interactive desktop session (not a service or session 0).
- An installed English Power BI Desktop — standard MSI or Microsoft Store package — with both native Save As formats available. Power BI Desktop is not redistributed; it must already be installed and licensed by you.
- Close all Power BI Desktop windows before running a conversion and avoid interacting with Desktop while it runs.
- .NET 10 SDK is needed only for building from source.

**Unsigned preview / SmartScreen:** the executables are not code-signed. Windows SmartScreen may warn that the publisher is unknown. Only run binaries obtained from the project's release source and verify `SHA256SUMS.txt`. No MSI installer, code signing, auto-update or stable release channel exists yet.

## Usage

### GUI

Run `gui\PowerBIProjectConverter.exe` (or `dotnet run --project src/Converter.Gui` from source).

1. Choose **PBIX -> PBIP** or **PBIP -> PBIX**.
2. Pick the source file or folder and a destination folder outside the source folder.
3. Set options: **Include subfolders** (default on), **Skip unchanged, validated conversions** (default on) and **Timeout per file** (`1`-`120` minutes, default `15`).
4. Read the safety card, then select **Start conversion**.
5. Confirm the count, direction and data-handling warning. Nothing is created or launched if you cancel.
6. While running, setup is locked, progress and the activity log update per file, and **Cancel** requests cooperative cancellation. Do not interact with Power BI Desktop during the run.
7. On completion, **Open destination** opens the destination folder; `destination\.pbi-converter\history.json` records the run.

The GUI requires focus while Power BI Desktop performs its native Save As. It is not a headless background service; run it when the machine can be left idle, or use a separate interactive Windows session/VM.

### CLI

```powershell
.\cli\pbix-converter.exe capabilities
.\cli\pbix-converter.exe convert request.json --accept
```

Example `request.json` (contract v1):

```json
{"Source":"C:\\Reports","Destination":"D:\\Converted","Direction":"PbixToPbip","Recursive":true,"SkipValid":true,"TimeoutMinutes":15}
```

- `Direction`: `PbixToPbip` or `PbipToPbix`.
- `Recursive`: defaults to `false` in raw JSON (the GUI checkbox defaults to on).
- `SkipValid`: defaults to `true`; skips only a prior `Completed`/`Skipped` entry whose source and output fingerprints still match and whose output still validates.
- `TimeoutMinutes`: `1`-`120`.

`stdout` is JSON Lines only (`progress`, then `summary`; or `error`). Help and retained-staging notices go to `stderr`. Exit codes: `0` all completed/skipped, `2` partial, `3` preflight/failure/blocked, `4` cancelled. See [docs/gui-cli.md](docs/gui-cli.md) for the complete contract, status/code values, dialog policy and validation scope.

## Data handling and staging

- Conversion input is copied to `%LOCALAPPDATA%\PowerBIProjectConverter\staging\work-<guid>\input`; output is serialized into the same private work folder and then published to the destination. Staging is **not** created in the destination.
- The staging root is protected with a user-only ACL (inheritance disabled). A failed or blocked run keeps the work folder for manual inspection and reports its path in the GUI log, CLI `stderr`, and manifest `StagingPath`. Close any owned Power BI Desktop window manually, inspect the retained folder, and delete only that `work-<guid>` folder when you no longer need it.
- Only the converter's own direct `work-<32 hex>` staging children are auto-deleted; symlinks inside them are never followed and unrelated files are never removed.
- **Sensitive data:** PBIX/PBIP files and converted outputs may contain cached data, connection details or business content. Local staging copies, published outputs and `history.json` (which stores local paths and hashes) should be treated as sensitive. Keep them local; do not commit reports, caches or manifests to Git.
- **OneDrive/SharePoint/network folders:** use only fully available local files. Files On-Demand/cloud placeholders and reparse points (junctions/symlinks) are rejected with `CLOUD_PLACEHOLDER_NOT_SUPPORTED` or `REPARSE_POINT_NOT_SUPPORTED`; copy files to a local non-synced folder first if needed. Staging always stays in local `%LOCALAPPDATA%`, so synced destination folders see only published output copies. Avoid cloud-synced staging or destination paths if automatic upload is a concern; the converter itself performs no upload.
- Opening PBIX/PBIP in Power BI Desktop may refresh or query live data sources. Use synthetic or authorized copies first.

## Limitations

- **Preview scope:** limited native testing on Microsoft Store Power BI Desktop 2.161.602.0, Windows 11, English UI. Both directions, round-trip conversion, sample output reopening and a small supported batch were reported successful. One legacy-dialog fixture blocked safely with `LEGACY_ACCESSIBILITY_INCOMPLETE_STAGING_RETAINED`; see [validation summary](docs/test-results/v0.9.0-preview.md).
- **Not tested / not supported:** legacy PBIR and TMSL native conversion, thin/live/DirectQuery/composite models, protected/password-encrypted reports, very large files, non-English Desktop UI, other Desktop versions/install types, real OneDrive Files On-Demand placeholders, 100-file benchmark, full semantic/data equivalence across report types, 125%/150% GUI scaling, and 100%/full dialog matrix. Unsupported fixtures stop safely rather than being silently skipped.
- **Structural validation only:** validation proves reference containment and basic PBIR/TMDL/TMSL/JSON structure — not full TOM/schema validity and not semantic, visual or data equivalence. Verify converted reports in Power BI Desktop before relying on them.
- **PBIX output:** no binary/ZIP parsing. A successful PBIX output is confirmed by Desktop save completion, stable file fingerprint, non-empty content and source integrity; it is not parsed.
- **Cached data is not removed:** outputs can contain cached data or connection details. There is no protection bypass, sensitivity-label handling, cache stripping or credential automation.
- **Interactive foreground UI:** Power BI Desktop's native Save As may take focus and open modal dialogs. The converter never force-kills Desktop; a blocked or ambiguous dialog stops the batch and requires manual resolution.
- **Unsupported layouts/files:** PBIP projects must use conventional sibling report/model directories with contained relative references (`byPath`); external/absolute references and exotic layouts are rejected. Network paths, reparse points and cloud placeholders are rejected. Paths with spaces were validated natively; Unicode and long paths are covered by automated tests only.
- **No installer, signing, auto-update or stable channel:** portable unsigned zip only. No Microsoft affiliation or endorsement.

## Build and test

From the repository root (requires .NET 10 SDK on Windows):

```powershell
dotnet build src/Converter.Cli -c Release
dotnet build src/Converter.Gui -c Release
dotnet run --project tests/Converter.Tests -c Release
dotnet publish src/Converter.Gui -c Release -r win-x64 --self-contained true -o artifacts/gui
dotnet publish src/Converter.Cli -c Release -r win-x64 --self-contained true -o artifacts/cli
```

The automated suite (`236` checks in this release) uses synthetic fixtures, a fake Desktop adapter and pure MSAA tree/state tests. It does not exercise live Power BI Desktop. CI (`.github/workflows/ci.yml`) builds both apps in Release, runs the automated suite, publishes self-contained `win-x64` outputs and smoke-checks `capabilities`.

## Documentation

- [GUI and CLI guide](docs/gui-cli.md)
- [Validation checklist and release gates](docs/validation.md)
- [Test results for v0.9.0-preview](docs/test-results/v0.9.0-preview.md)
- [Release readiness assessment](docs/release-readiness.md)
- [Software design description](specs/SDD.md)
- [Changelog](CHANGELOG.md)
- [Security policy](SECURITY.md)
- [Contributing](CONTRIBUTING.md)
- [Quick start](docs/quickstart.md)

## License

MIT — see [LICENSE](LICENSE). Third-party notices for the bundled .NET runtime are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Power BI and Power BI Desktop are trademarks of Microsoft Corporation; this project is not affiliated with, endorsed by or sponsored by Microsoft.
