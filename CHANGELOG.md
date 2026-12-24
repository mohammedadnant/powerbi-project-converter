# Changelog

All notable changes to Power BI Project Converter are documented here. Versions use `MAJOR.MINOR.PATCH[-preview]`. Packages are unsigned; see each release's compatibility limitations.

## [1.0.0] - 2026-12-24

First stable community release, with an explicitly limited supported scope approved by the maintainer. Conversion engine and safety behavior are unchanged from the tested preview.

- Version metadata, GUI version badge and CLI validation description updated.
- Public README, quick start, security policy, release notes and compatibility documentation aligned to v1.0.0.
- Windows CI rebuilds and runs the 236-check synthetic regression suite; packaging verifies executable version and generates a SHA-256 checksum.
- Stable GitHub release replaces the preview as the recommended download; the earlier release remains historical.
- Native compatibility evidence carries forward from the unchanged conversion engine. The full Desktop matrix, legacy-dialog compatibility issue and 100-file benchmark remain open. See [v1.0.0 validation](docs/test-results/v1.0.0.md).
- Unsigned Windows x64 portable package; no guarantee of semantic/data equivalence or broad compatibility.

## [0.9.0-preview] - 2026-12-24

First public preview version. This release hardens the existing preview implementation (R01-R07), adds a regression suite, packaging and documentation. It is still an unsigned preview with limited native Desktop validation.

### Security and reliability fixes

- **R01 - Positive dialog signatures.** Replaced broad keyword-based dialog dismissal with two exact positive signatures: the optional email sign-in prompt (exact title, both purpose sentences, enabled email field, enabled `Cancel`/`Close`) and the Q&A retirement announcement (both markers + exact `Close Dialog`). Unknown, generic marketing/what's-new/trial, partial or ambiguous dialogs now fail closed. Credential/security/overwrite/unsaved-change/permission/error prompts fail closed before signature matching; help hyperlinks such as "Forgot password?" are not misclassified. Removed the title-bar `WindowPattern.Close` fallback; only approved decline controls from a matched signature are invoked.
- **R02 - Legacy MSAA protected-state handling.** Legacy IE-hosted Desktop dialogs are read only inside the positively owned dialog. `STATE_SYSTEM_PROTECTED` marks controls as password even when hidden; unavailable/incomplete trees, traversal errors and excessive depth/node counts fail closed with `LEGACY_ACCESSIBILITY_UNAVAILABLE`/`LEGACY_ACCESSIBILITY_INCOMPLETE`. MSAA actions are limited to an exact, unambiguous, enabled, visible allow-listed push button in the owned tree.
- **R03 - Private local staging.** Staging moved from `destination/.pbi-converter` to `%LOCALAPPDATA%\PowerBIProjectConverter\staging\work-<guid>` with a protected current-user-only ACL (inheritance disabled, verified). Failed/blocked runs retain staging and report the path in GUI log, CLI stderr and manifest `StagingPath`. Automatic cleanup only removes direct app-owned `work-<32hex>` directories and never follows reparse children. Added sensitive-data and OneDrive/SharePoint/network-folder guidance.
- **R04 - Output validation before success.** Success now requires native serialization completion, stable output, graceful Desktop close, source fingerprint verification and post-publish structural validation. Added structural validation for PBIP report/model references and containment, legacy and enhanced PBIR (`report.json`, `definition/report.json`, `version.json`, `pages/pages.json`, page files), TMSL `model.bim`, TMDL `definition.pbism`/`database.tmdl`/`model.tmdl` anchors, strict UTF-8/non-empty `.tmdl` files, all project JSON, and reference errors. PBIX remains checked as a stable non-empty native file with no binary parsing. Validation is explicitly structural, not semantic/data equivalence.
- **R05 - Disk space, cancellation and timeouts.** Added disk-space preflight (`2 * largest item + 64 MiB` staging; `2 * total + 64 MiB` destination; combined on the same volume) with distinct error codes before destination side effects. Copy and hashing now use cancellable 1 MiB chunks with partial-copy cleanup; preflight cancellation returns cancelled entries without side effects. Timeout/blocked codes clarified; Desktop is still never force-killed.
- **R06 - Path safety.** Junctions, symlinks and other reparse points (`REPARSE_POINT_NOT_SUPPORTED`) and OneDrive/SharePoint Files On-Demand/offline placeholders (`CLOUD_PLACEHOLDER_NOT_SUPPORTED`) are rejected explicitly in discovery, traversal, staging and validation rather than silently skipped. Duplicate names across subfolders are each converted; existing outputs are never overwritten. Unsupported scenarios are documented.
- **R07 - Manifest durability and pending recovery.** Atomic manifest writes (temp + replace, temp cleanup on failure), `INVALID_MANIFEST` handling, two-phase `PUBLISH_PENDING` journal before publish, rollback of newly published output if post-publish validation/cancellation fails, and adoption of a validated pending output on retry (`RECOVERED_FROM_PENDING` / `..._STAGING_RETAINED`) without relaunching Desktop or duplicating output. Final manifest persistence failure preserves the valid output and on-disk pending journal and never marks the item successful; failed persistence is reported with `_MANIFEST_NOT_SAVED`. Skip applies only to prior `Completed`/`Skipped` entries with matching source/output fingerprints and still-valid output.

### Added

- Expanded executable regression suite: `236` checks covering discovery, forward/reverse, skip, overwrite/collision, cancellation during copy/hash, disk-space preflight, paths with spaces/Unicode/long names/duplicates/junctions, private ACL/staging cleanup/cross-volume publish, manifest pending/recovery/tamper/publish failure, legacy and enhanced PBIR and TMDL/TMSL validation, dialog policy positives/negatives, and MSAA tree/protected/incomplete/ambiguous/depth/role cases.
- GUI preview version badge `PREVIEW · v0.9.0-preview`, staging/sensitive-data/unsupported-path wording, disk-space safety, engine error codes in notices, and retained staging path logging.
- CLI capabilities `validation` string updated to `preview; structural PBIP validation; limited live Desktop validation`; retained staging paths printed to stderr; JSON Lines contract/exit codes unchanged.
- Automated dialog policy, validation and MSAA safety documentation; SECURITY, CONTRIBUTING, release readiness, validation checklist, test results, quick-start and third-party notices.
- Release packaging: self-contained `win-x64` GUI and CLI folder deployment in `PowerBIProjectConverter-v0.9.0-preview-win-x64.zip` with MIT license, third-party notices, quick-start and `SHA256SUMS.txt`.

### Changed

- Core/staging/validation logic moved into new `src/Converter.Core/ProjectFiles.cs`; `Engine` now coordinates preflight, two-phase publish/manifest journal, recovery, rollback and cleanup reporting.
- Test project targets `net10.0-windows` with `UseWPF=true` to exercise Windows adapter pure logic in addition to Core.
- Windows CI builds GUI and CLI, runs regression tests and publishes the preview build artifact.
- Version metadata centralized as `0.9.0-preview` (`Directory.Build.props`); assembly/file version `0.9.0.0`.
- Documentation refreshed for the preview: README business use cases/features/installation/limitations, GUI/CLI guide, validation checklist, SDD decisions and release readiness/test reports.

### Known limitations (unchanged or newly observed)

- Native validation is limited to one Microsoft Store Power BI Desktop version (2.161.602.0), Windows 11, English UI. Both directions, round-trip, sample reopening and a small supported batch were reported successful. An incomplete legacy dialog tree can still block a conversion safely.
- Not verified: MSI install, other Desktop versions/locales, legacy PBIR/TMSL native conversion, thin/live/DirectQuery/composite models, protected reports, very large files, real cloud placeholders, full live dialog matrix, native cancellation/exit code 2/4 flows, manifest crash/disk-full native runs, comprehensive semantic/data comparison across report types, GUI 125%/150% scaling and the 100-file benchmark. See [docs/test-results/v0.9.0-preview.md](docs/test-results/v0.9.0-preview.md).
- Unsigned binaries (SmartScreen warnings possible), no installer, auto-update, stable channel, cache removal, protection bypass or data-equivalence guarantee. Interactive foreground Desktop may take focus while converting; no true background/headless mode.

## Earlier unreleased commits

- `ec3aa5b` - style: fit GUI setup and options on the first screen
- `8bd94f0` - feat: redesign WPF GUI with themed production layout
- `85f4203` - fix: dismiss legacy Desktop dialogs and flush project before close
- `1faa035` - fix: recognize email sign-in and Q&A announcement dialogs
- `f8b7d6c` - fix: dismiss optional sign-in and informational Desktop dialogs
- `03042b9` - fix: support Microsoft Store Power BI Desktop automation
- `95a21ce` - feat: implement bidirectional native converter preview with GUI and CLI
