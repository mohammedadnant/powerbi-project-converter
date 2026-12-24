# Power BI Project Converter

**Convert PBIX to PBIP and PBIP to PBIX — one report or an entire folder at a time.**

[![Release](https://img.shields.io/github/v/release/mohammedadnant/powerbi-project-converter?include_prereleases&label=preview)](https://github.com/mohammedadnant/powerbi-project-converter/releases)
[![Downloads](https://img.shields.io/github/downloads/mohammedadnant/powerbi-project-converter/total?label=downloads)](https://github.com/mohammedadnant/powerbi-project-converter/releases)
[![Windows build](https://github.com/mohammedadnant/powerbi-project-converter/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/mohammedadnant/powerbi-project-converter/actions/workflows/ci.yml)
[![MIT License](https://img.shields.io/badge/license-MIT-green)](LICENSE)
![Windows x64](https://img.shields.io/badge/platform-Windows%20x64-blue)

Free, open-source Windows utility for Power BI developers, BI teams and consultants. Automate Power BI Desktop's native **Save As** workflow instead of manually converting reports one by one.

## ⬇️ Download

**[Download Power BI Project Converter v0.9.0-preview (Windows ZIP)](https://github.com/mohammedadnant/powerbi-project-converter/releases/download/v0.9.0-preview/PowerBIProjectConverter-v0.9.0-preview-win-x64.zip)**

[Release notes](https://github.com/mohammedadnant/powerbi-project-converter/releases/tag/v0.9.0-preview) · [SHA-256 checksum](https://github.com/mohammedadnant/powerbi-project-converter/releases/download/v0.9.0-preview/SHA256SUMS.txt) · [All releases](https://github.com/mohammedadnant/powerbi-project-converter/releases)

The portable package includes the Windows GUI, command-line utility and .NET runtime. No separate .NET installation, installer, subscription or AI service is required. Power BI Desktop must already be installed.

> **Community preview:** This is an unsigned preview, not a production-ready release. Compatibility testing is limited. Use authorized copies first and verify the converted reports in Power BI Desktop.

## How it works

```mermaid
flowchart LR
    A["PBIX<br/>Power BI report file"] <-->|Native Save As| B["Power BI Project Converter<br/>Installed Power BI Desktop"]
    B <-->|Native Save As| C["PBIP<br/>Report and model project folders"]
```

The converter works on staged copies of local reports, asks Power BI Desktop to perform the conversion, checks the resulting files, and publishes them to a separate destination. It does not reverse-engineer PBIX files or generate its own report/model serialization.

## Why use it?

| Use case | How the converter helps |
| --- | --- |
| **Git and Azure DevOps adoption** | Move legacy PBIX libraries into text-based PBIP projects for version control. |
| **Code reviews and pull requests** | Review changes to report and model definitions instead of opaque binary files. |
| **AI-assisted development** | Work with readable report and model definitions using your chosen coding tools, such as Codex. AI is not built into or required by the converter. |
| **SharePoint / OneDrive modernization** | Convert locally available copies of older report libraries into projects. |
| **Consulting and client handover** | Provide source projects or PBIX deliverables depending on customer requirements. |
| **Historical version comparison** | Convert archived versions into readable project structures for comparison. |
| **Portfolio normalization and backup** | Convert batches of existing reports to a consistent project format. |
| **Developer onboarding** | Help new team members explore report and semantic model definitions. |

## Key features

- **Bidirectional conversion:** PBIX → PBIP and PBIP → PBIX.
- **Bulk processing:** Select a single file or an entire folder, including subfolders.
- **Original file protection:** Work on copies and check source fingerprints before and after conversion.
- **No automatic overwriting:** Publish outputs into unique folders.
- **Skip unchanged files:** Avoid repeating previously validated conversions.
- **Safe processing:** Private local staging, disk-space checks, progress reporting and cooperative cancellation.
- **Recovery and history:** Retry interrupted runs and retain diagnostic information when conversion stops.
- **GUI and CLI:** Use the Windows application or integrate the command line into your local workflows.
- **Local conversion:** No application telemetry, AI service or cloud backend. Power BI Desktop itself may connect to configured data sources.

## Quick start

1. Download the Windows ZIP and its SHA-256 checksum from the [release page](https://github.com/mohammedadnant/powerbi-project-converter/releases/tag/v0.9.0-preview).
2. Verify the checksum and extract the entire ZIP into a local folder.
3. Close all Power BI Desktop windows, then launch `gui/PowerBIProjectConverter.exe`.
4. Choose a conversion direction, a source file or folder, and a separate destination folder. Select batch options if needed.
5. Click **Start conversion** and review the progress and output. Reopen converted reports in Power BI Desktop to verify them.

Keep the executable together with its accompanying runtime files. Do not interact with Power BI Desktop while conversion runs.

To verify the downloaded ZIP, run this in PowerShell in the download folder and compare the displayed hash with `SHA256SUMS.txt`:

```powershell
Get-FileHash .\PowerBIProjectConverter-v0.9.0-preview-win-x64.zip -Algorithm SHA256
Get-Content .\SHA256SUMS.txt
```

## System requirements

- Windows x64 with an interactive desktop session.
- Power BI Desktop installed, using English UI with both native Save As formats available. Discovery supports standard MSI and Microsoft Store installations; native preview testing has been limited to a Microsoft Store build.
- Enough local disk space for staged files and output.
- .NET 10 SDK **only if building from source**.

The preview executables are unsigned. Windows SmartScreen may display a warning. Verify the downloaded package and obtain it only from the official repository releases.

## Command line

The CLI uses the same conversion engine as the GUI. It supports a JSON request, structured progress events and exit codes.

```powershell
.\cli\pbix-converter.exe capabilities
.\cli\pbix-converter.exe convert request.json --accept
```

Example `request.json`:

```json
{
  "Source": "C:\\Reports",
  "Destination": "D:\\Converted",
  "Direction": "PbixToPbip",
  "Recursive": true,
  "SkipValid": true,
  "TimeoutMinutes": 15
}
```

Use `PbipToPbix` for the reverse direction. See the [GUI and CLI guide](docs/gui-cli.md) for the complete CLI contract, status codes, output layout, retry and recovery instructions.

## Preview limitations and data safety

- Native testing covered a limited set of reports on Windows 11 with English Microsoft Store Power BI Desktop 2.161.602.0. Forward, reverse, round-trip, sample reopening and small batch tests were reported successful. The broader Desktop/format matrix and 100-file benchmark remain pending.
- Incomplete, unknown, credential, security or unsaved-change dialogs stop conversion rather than being bypassed. A legacy accessibility dialog has been observed to block a report safely.
- Structural output checks do **not** guarantee semantic, visual or data equivalence. Verify reports and model connections after conversion. Protected reports, non-English UI, other Desktop builds and several model types remain unverified or unsupported.
- Cached data, connection details and business content may remain in PBIP/PBIX outputs. Never commit sensitive data, caches, local history manifests or retained staging files to public Git repositories.
- Use fully available local files. Cloud placeholders, junctions and symlinks are rejected. Power BI Desktop may query configured data sources when opening reports.
- Interactive foreground operation only; no headless service, installer, signing or automatic updates.

For detailed limitations and safe staging cleanup, see [validation and compatibility](docs/validation.md), the [public validation summary](docs/test-results/v0.9.0-preview.md) and the [GUI and CLI guide](docs/gui-cli.md).

## Build from source

Requires .NET 10 SDK on Windows.

```powershell
dotnet build src/Converter.Gui -c Release
dotnet build src/Converter.Cli -c Release
dotnet run --project tests/Converter.Tests -c Release
```

The preview's regression suite contains 236 automated checks using synthetic fixtures and a fake Desktop adapter. CI builds and packages both applications; it does not run live Power BI Desktop automation.

## Documentation

| Resource | Details |
| --- | --- |
| [Quick start](docs/quickstart.md) | Installation and first conversion |
| [GUI and CLI guide](docs/gui-cli.md) | Usage, CLI contract and troubleshooting |
| [Validation and compatibility](docs/validation.md) | Supported scope and acceptance checklist |
| [Validation summary](docs/test-results/v0.9.0-preview.md) | Verified and unverified scenarios |
| [Software design](specs/SDD.md) | Architecture and implementation decisions |
| [Release readiness](docs/release-readiness.md) | Preview scope and stable release gates |
| [Changelog](CHANGELOG.md) | Release changes |
| [Security policy](SECURITY.md) | Responsible vulnerability reporting |
| [Contributing](CONTRIBUTING.md) | Guidelines for community contributions |

## Feedback and contributions

Found a bug or have a feature suggestion? [Open an issue](https://github.com/mohammedadnant/powerbi-project-converter/issues/new). Include the Desktop version, conversion direction and a sanitized reproduction. Do not attach customer reports, credentials, personal paths, raw logs or sensitive data.

Contributions are welcome. If this utility saves you time, consider starring the repository and sharing it with the Power BI community.

## Author and license

**Mohammed Adnan (taik18)** — Microsoft MVP, Data Platform.

Released under the [MIT License](LICENSE). See [third-party notices](THIRD-PARTY-NOTICES.md) for bundled runtime components.

Power BI and Power BI Desktop are trademarks of Microsoft Corporation. This independent community project is not affiliated with, endorsed by or sponsored by Microsoft.
