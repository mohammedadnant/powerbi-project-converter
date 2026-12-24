# Power BI Project Converter - SDD (implementation baseline, v1.0.0)

Owner: Mohammed Adnan | Date: 2026-12-24 | License: MIT
Repository: `powerbi-project-converter` | Target release: `v1.0.0` (unsigned first stable community release, limited validated scope).

On December 24, 2026, the owner approved v1.0.0 as a narrowly scoped stable community release. The previously documented full native compatibility matrix and 100-file benchmark are retained as expansion goals, not claimed as completed. The conversion engine is unchanged from the validated preview; R01–R07 safety decisions remain mandatory.

## Scope

A lightweight standalone Windows application for local PBIX <-> PBIP conversion using the installed Power BI Desktop native Save As. Supports single file/folder, optional recursion, sequential batch, progress, cooperative cancellation, retry/adoption, safe output, JSON manifest, WPF GUI and CLI. No cloud connection, PBIX binary parsing, LLM, database, telemetry or redistribution of Desktop. No guaranteed support for arbitrary Desktop versions, languages, protected reports, exotic project layouts or headless/non-interactive sessions. Supported UI is English; standard Windows Save As dialog is used. Fail closed on unknown, ambiguous or partially loaded UI states. Power BI Desktop may load cached data or query live sources when opening a file. Conversion is not a guarantee of equivalent data or business behavior. See [Microsoft PBIP overview](https://learn.microsoft.com/en-us/power-bi/developer/projects/projects-overview).

## Architecture

C#/.NET 10 LTS (`net10.0-windows` for GUI/CLI/Windows adapter, `net10.0` for Core), WPF, Windows UI Automation + scoped MSAA fallback, System.Text.Json, no third-party runtime NuGet packages. Self-contained `win-x64` folder publish bundles the .NET runtime.

- `src/Converter.Core` - request/result model, engine pipeline, discovery, path safety, private staging, disk-space preflight, structural validation, publication, manifest journal, pure `DialogPolicy`. Test seams are internal (`InternalsVisibleTo`).
- `src/Converter.Windows` - `NativeDesktop` UIA adapter and `LegacyHtmlAccessibility` MSAA tree reader; powershell-free, no global input simulation, no force kill.
- `src/Converter.Gui` - WPF front end wrapping `Engine`.
- `src/Converter.Cli` - JSON Lines console front end wrapping the same `Engine`.
- `tests/Converter.Tests` - dependency-free executable console test harness (`PASS`/`FAIL` checks, exit code), synthetic fixtures, fake adapter and pure MSAA node tests.

The native serializer controls actual TMDL/PBIR/TMSL. The CLI is an optional reusable boundary for other tooling; no V2 dependency is required. Version metadata is centralized in `Directory.Build.props` (`1.0.0`, assembly/file `1.0.0.0`).

## Requirements and acceptance

| ID | Requirement / acceptance | Implementation status |
|---|---|---|
| CV-01 | Select PBIX or PBIP file/folder, recurse optionally, direction explicitly selected; do not traverse junctions or symlinks. | Implemented; reparse/junction/link and cloud placeholder paths fail explicitly in discovery and traversal rather than being skipped. |
| CV-02 | Select dedicated destination outside source project; preview planned files, no overwrite, each output stored in a separate unique project directory. | Implemented; `UniqueFolder` suffixing, `Dest` containment checks. GUI shows count/direction/confirmation; CLI consumes JSON request. |
| CV-03 | Copy source PBIX or supported self-contained PBIP project into isolated staging; PBIP relative report/model references must be inside source project parent, including conventional sibling directories. Reject unknown/external filesystem references; live-connected report references allowed subject to Desktop. No input writes; verify source fingerprint before and after. | Implemented; staging is private local `%LOCALAPPDATA%\PowerBIProjectConverter\staging\work-<guid>`; PBIP members validated and staged; fingerprints compared after copy and after conversion. |
| CV-04 | Interactive Windows and installed Desktop (standard MSI or Microsoft Store package) required; one job at a time via session mutex. Require all existing Desktop sessions closed before starting; never terminate any unrelated process. | Implemented; named session mutex + `CLOSE_POWER_BI_DESKTOP_MANUALLY`; MSI discovery then Store package/alias discovery; `NoOtherDesktopProcess` ownership check. |
| CV-05 | Open staged file with positively identified owned process/window; use UIA exact named controls and selection, not global keyboard/mouse, fixed menu positions or blind clicks. Unknown/ambiguous dialogs fail closed; no credentials/security prompt automation. | Implemented and hardened (R01/R02) - see decisions below. |
| CV-06 | Native Save As to unique staging output, choose format explicitly, verify chosen format; validate expected output, PBIP report/model structure and reference containment; PBIX check nonempty stable file and Desktop save completion, no binary parsing. | Implemented; structural validation covers legacy/enhanced PBIR, TMDL/TMSL anchors, all project JSON and reference containment (R04). PBIX remains non-empty/stable-only. |
| CV-07 | Wait for output and save dialog to close, close owned Desktop gracefully only if no blocking dialog; do not kill processes. If blocked/cancelled, stop queue and preserve staging for explicit local cleanup. | Implemented; owned-window close, timeout codes, retained staging with reported path and cleanup guidance. |
| CV-08 | Publish only after successful validation and source hash check, using directory move to new destination. Do not overwrite. Staging remains local, may contain business data; warn and restrict to user-controlled directory; no automatic upload or cache stripping. | Implemented; staging is private local ACL-protected; same-volume move and cross-volume verified copy+rename; warnings in GUI/CLI; cleanup only app-owned staging. |
| CV-09 | Durable JSON manifest after each item, direction, input/output fingerprints, Desktop version, status, diagnostic code; resume by rerunning and skip only if prior successful output and source fingerprints still match. Retry failed items by rerun; no silent omission. | Implemented with atomic temp+replace, `PUBLISH_PENDING` journal, adoption of validated pending output, `_MANIFEST_NOT_SAVED` and `StagingPath` (R07). |
| CV-10 | GUI and CLI share engine. CLI JSON lines events and exit code 0 complete/valid skips, 2 partial, 3 preflight/failure, 4 cancelled. No arbitrary scripts. | Implemented; capabilities contract v1. |
| CV-11 | Explicit warning before use: close Desktop, do not interact while conversion runs, data/labels may be present, no sign-in or protection bypass. Output and staging remain local; no telemetry. | Implemented in GUI confirmation/safety cards and CLI `--accept`/usage; docs updated. |
| CV-12 | Automated fixture tests for discovery, path safety, manifest skip, collision, output validation, original fingerprints, fake adapter pipeline and failure. Windows CI builds and publishes the release artifact. Real Desktop end-to-end evidence is separate and required for the claimed supported scope. | Implemented: 236 automated checks across Core/Paths/Spaces/Validation/Manifest/DialogPolicy/LegacyAccessibility; CI builds, tests, publishes and smoke-checks capabilities on `main`. |
| CV-13 | Disk-space preflight; cooperatively cancellable copy/hash/validation; clear blocked-operation reporting; no force kill. | Implemented R05; 1 MiB chunk token checks, partial file cleanup, `INSUFFICIENT_DISK_SPACE*` codes. |
| CV-14 | Release packaging and docs: version `1.0.0`, self-contained win-x64 GUI/CLI zip, `SHA256SUMS.txt`, MIT license, runtime notices, quick-start, test results, release readiness. | Implemented in release work; see `docs/release-readiness.md` and `docs/test-results/v1.0.0.md`. |

## Approved implementation decisions (R01-R07)

### R01 - Positive dialog signatures
- `DialogPolicy` replaced broad keyword-based dismissals with two exact positive signatures:
  - optional email sign-in: normalized title exactly `enter your email address`, both purpose-sentence markers in non-hyperlink content, an enabled email edit field (name prefix `email` or AutomationId `i0116`), and an enabled `Cancel`/`Close` button; preferred decline controls are `cancel`, `close`;
  - Q&A retirement announcement: both markers `q&a visuals are going away` and `q&a will be retired`, plus an enabled exact `Close Dialog` button; preferred control is `close dialog`.
- Risk checks run before signatures: `IsPassword` -> `CREDENTIAL_PROMPT_BLOCKED`; credential/security terms -> same; decision/destructive/overwrite/unsaved-change/permission/license/error/warning terms -> `CONFIRMATION_PROMPT_BLOCKED`. Hyperlink names are excluded from risk text and from email purpose markers (so "Forgot password?" help links do not cause false credential blocks).
- Generic marketing/welcome/trial/update keywords no longer dismiss anything; unmatched or partially loaded dialogs fail as `UNEXPECTED_DESKTOP_DIALOG` after a bounded settle window.
- Dismissal activates only the allow-listed decline controls for the matched signature. The title-bar `WindowPattern.Close` fallback was removed. Per-file dismissal cap remains 12.

### R02 - Legacy MSAA safety
- `LegacyHtmlAccessibility.ReadDialog` returns `NoLegacyHost`, `Complete`, `Unavailable` or `Incomplete` plus controls, reading only the `Internet Explorer_Server` host under the positively owned top-level dialog handle.
- Traversal checks `STATE_SYSTEM_PROTECTED` and marks protected nodes `IsPassword=true` even if hidden/offscreen; `STATE_SYSTEM_UNAVAILABLE` counts as disabled. Unavailable client/tree/role/state data, missing child count, errors, multiple hosts, depth > 8 or > 400 nodes yield `LEGACY_ACCESSIBILITY_INCOMPLETE`/`LEGACY_ACCESSIBILITY_UNAVAILABLE` and block fail-closed.
- MSAA actions are scoped: exact visible enabled allow-listed push button, unambiguous, invoked on the matched node's parent in the owned tree; ambiguous -> `AMBIGUOUS_DIALOG_CONTROL`; protected state -> `CREDENTIAL_PROMPT_BLOCKED`.
- Real observation: one 2.6 MB fixture hit `LEGACY_ACCESSIBILITY_INCOMPLETE` on the release build and stopped with retained staging; this is the intended fail-closed behavior but remains a known unsupported compatibility scenario for v1.0.0.

### R03 - Private local staging and cleanup
- Staging root: `%LocalAppData%\PowerBIProjectConverter\staging`; each item gets `work-<32 hex>`. ACL is protected (inheritance disabled) with only the current user FullControl; verification requires `AreAccessRulesProtected`; failure -> `STAGING_PERMISSIONS_FAILED`.
- Staging is never under the destination. Failed/blocked/cancelled items retain their work folder; the path is recorded in optional manifest `StagingPath` and reported by GUI log and CLI stderr with manual-review instructions. Users delete only that `work-<guid>` after closing any owned Desktop window.
- `TryDeleteOwnedStaging` only deletes a direct `work-<32hex>` child of the staging root; it never follows reparse children and never deletes destination/user files. `TryDeleteNewDirectory` is limited to app-owned rollback of a newly published directory.
- Documentation warns that staging/output/manifest can contain sensitive PBIX/PBIP/cache data; OneDrive/SharePoint/network folders are documented as unsupported for placeholders and only fully local files should be used; the converter performs no upload.

### R04 - Output validation and completion semantics
- Conversion reports success only after: native Save As output exists with two stable matching fingerprints, the native in-place Save flush completes, the owned Desktop has closed gracefully, source fingerprint is re-verified, and `ValidateOutput` passes on the published output.
- Structural PBIP validation (`ProjectFiles.Members`/`ValidateOutput`): top-level `.pbip` artifacts/report path as immediate sibling under project root; report has legacy `report.json` and/or enhanced `definition/report.json` + `version.json` + `pages/pages.json` (`pageOrder` and per-page `page.json`); `definition.pbir` root object with `datasetReference` containing exactly `byPath` or `byConnection`; `byPath.path` relative, contained and resolving to an immediate sibling model with `definition.pbism`; model has `model.bim` (TMSL JSON with `model` object) and/or TMDL `definition/model.tmdl` + `definition/database.tmdl` with strict UTF-8, non-empty `.tmdl` files and `model`/`database` declaration anchors; every project `.json` must parse; every visited directory is link-checked. All checks are structural only - not TOM/schema semantic validation and not proof of visual/data equivalence.
- PBIX output validation remains stable non-empty file + save completion; no ZIP/binary parsing.
- Error codes distinguish missing report/model definitions, invalid PBIR/TMSL/TMDL, unsupported/absolute/ambiguous references, invalid project JSON, etc.

### R05 - Disk space, cancellation, timeouts
- Preflight computes `staging = 2 * largest item + 64 MiB`, `destination = 2 * total + 64 MiB`; same volume requires the sum, different volumes check each root's `AvailableFreeSpace`; codes `INSUFFICIENT_DISK_SPACE`, `..._STAGING`, `..._DESTINATION`, `DISK_SPACE_CHECK_FAILED`. Cancellation during size scan/preflight returns cancelled entries before creating the destination or touching the manifest.
- Copy and hash loops use a rented 1 MiB buffer and check the cancellation token before/after chunks; incomplete partial copies are deleted. Validation/progress checks are cooperative; a synchronous UIA call blocked inside Windows/Power BI cannot be preempted and must be resolved manually (documented).
- Timeouts remain per file (`1`-`120` minutes); adapter reports distinct codes (`SAVE_AS_NOT_FOUND`, `OUTPUT_STILL_CHANGING`, `PROJECT_SAVE_NOT_CONFIRMED`, `DESKTOP_CLOSE_TIMEOUT`, etc.). Desktop is never force-killed.

### R06 - Path safety, collisions and unsupported scenarios
- `UnsafePathCode` rejects reparse points (`REPARSE_POINT_NOT_SUPPORTED`) and recall/offline cloud-placeholder attributes (`CLOUD_PLACEHOLDER_NOT_SUPPORTED`); `NoLinks` checks every existing segment even when the leaf is absent.
- Directory `Tree` throws on unsafe descendants rather than skipping them; discovery rejects unsafe paths; duplicate file names across subfolders are each discovered and published to unique folders; existing destination items are never overwritten (`UniqueFolder` `-2`, `-3`, ...; `OUTPUT_COLLISION` guards race). Paths containing spaces are supported; Unicode/long paths and link/placeholder handling are covered by synthetic tests with real cloud placeholders/symlinks documented as unsupported.
- Discovery order: missing source -> `SOURCE_NOT_FOUND`, single-file wrong extension -> `WRONG_SOURCE_EXTENSION`, then destination-inside-source -> `DESTINATION_MUST_BE_OUTSIDE_SOURCE_FOLDER`.

### R07 - Manifest durability and recovery
- Manifest writes go to a unique temp file then atomic `File.Move(..., overwrite: true)`; temp files are removed on failure; malformed manifest -> `INVALID_MANIFEST`.
- Two-phase journal: before publishing, persist `Pending`/`PUBLISH_PENDING` with planned output path, output hash and staging path; after publish, re-validate the published output (on failure/cancel rollback the new published directory via `TryRollbackPublished`), clean owned staging, then atomically persist final `Completed`/`OK` or `OK_STAGING_RETAINED`.
- If final manifest persistence fails after a successful publish, the valid published output stays and the on-disk entry remains `Pending`; retry with `SkipValid` adopts the validated output when source/output fingerprints still match (`RECOVERED_FROM_PENDING`/`_STAGING_RETAINED`) without re-running Desktop or duplicating output. Persist failure in a failure path marks the reported code `_MANIFEST_NOT_SAVED`; no incomplete/failed item is recorded as `Completed`/`Skipped`. Skip only applies to prior `Completed`/`Skipped` entries whose source/output fingerprints and current output validation still match.

## Release gates

### v1.0.0 limited release gate (owner-approved)

Release as stable for the narrow tested scope: local conventional PBIX/PBIP projects, interactive Windows 11 x64, English Microsoft Store Power BI Desktop 2.161.602.0, native Save As, representative import-model forward/reverse/round-trip conversions, small supported batch, output reopening and source preservation. Require passing regression tests and a rebuilt, version-verified ZIP with SHA-256 checksum. Native evidence carries forward from the unchanged preview engine; this does not constitute a fresh native test of the versioned binaries. Do not claim any untested model type, Desktop build, locale, protection scenario or semantic/data equivalence. A blocked legacy dialog must remain fail-closed.

### Expanded compatibility acceptance (future releases)

Retain broader native matrix: import, thin/live, DirectQuery, composite, legacy/enhanced PBIR, PBIP with/without cache, protected/unsupported, large files, duplicate names, cancellation, dialog matrix and interrupted save. Compare both directions against manual Save As; reopen outputs in Desktop and verify model/report and required data availability. Batch 100 supported fixtures; target >=95% success, all failures explicit, zero original changes/unrelated window closures. These goals are not met or waived as evidence of wider compatibility. Never fall back to unsafe global automation, PBIX parsing or process killing.

## Scope decisions and exclusions

Deliberately excluded: full TOM/schema semantic validation, semantic/data-equivalence claims, cache-stripped export, protection bypass, credential capture, PBIX ZIP/binary parsing, installer/MSI, code signing, automatic updates, background/service execution, non-English UI support, Report Server, real cloud-placeholder support, and unattended security-prompt handling. Structural PBIP validation only; manual Desktop verification required. Distribute a portable self-contained unsigned Windows release. Public distribution excludes personal testing files, screenshots, logs and machine-specific evidence; keep a sanitized validation summary and synthetic automated tests.
