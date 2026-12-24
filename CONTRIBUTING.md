# Contributing

Thanks for helping improve Power BI Project Converter. This is a preview project with strict safety rules; read [AGENTS.md](AGENTS.md), [specs/SDD.md](specs/SDD.md) and [SECURITY.md](SECURITY.md) before changing code.

## Hard rules

- **Native Save As only.** Do not parse the PBIX binary/ZIP format, synthesize PBIR/TMDL/TMSL in place of Power BI Desktop, use global keyboard/mouse simulation, force-kill Power BI Desktop or bypass sign-in/protection/security prompts.
- **Source staging is mandatory.** Never open the original user file directly in Desktop; keep staging private/local with user-only ACLs and never auto-delete anything outside app-owned staging.
- **Fail closed.** Unknown, ambiguous, partial, credential/security, overwrite/delete/unsaved-change/permission/license/error dialogs must block. Do not broaden dialog keyword matching or add content-action clicks.
- **GUI/CLI parity.** Both front ends wrap the shared `Engine`; keep validation, manifest, status/codes and exit codes consistent. Keep the CLI contract stable (`capabilities` contract v1; JSON Lines; exit `0/2/3/4`).
- **No cloud, AI, telemetry or network calls.** All processing stays local.
- **No customer data.** Never commit real PBIX/PBIP files, caches (`*.abf`), manifests (`history.json`), generated outputs, secrets, screenshots with sensitive/personal paths, or large binaries. Use synthetic fixtures; `*.pbix`, `*.abf`, `.pbi-converter/`, `artifacts/`, `bin/`, `obj/` are gitignored.
- **No unsupported compatibility/data claims.** Structural PBIP validation is not semantic/data equivalence. Never claim unrun tests passed. Record `NOT TESTED`/`BLOCKED` with reasons.
- **Keep scope tight.** `main` stays unchanged until owner review; work on feature/release branches and open a PR to `main`. Do not merge release branches, make the repo public or publish stable releases without explicit owner approval.

## Branch and PR flow

1. Fork/branch from the current release/integration branch, for example `fix/<short-name>` or `feature/<short-name>`.
2. Keep commits focused and messages imperative (`fix: ...`, `feat: ...`, `docs: ...`, `test: ...`).
3. Ensure CI is green on `windows-latest` for your head commit.
4. Open a PR describing behavior changes, safety impact (R01-R07 if applicable), tests actually run (automated vs native Desktop) and anything not tested.
5. Do not push directly to `main`; do not merge the release PR without owner approval.

## Build and test locally (Windows, .NET 10 SDK)

```powershell
dotnet build src/Converter.Cli -c Release
dotnet build src/Converter.Gui -c Release
dotnet run --project tests/Converter.Tests -c Release
```

Expected baseline: `236 checks passed.` with exit code `0`, and both Release builds with `0 Warning(s)`/`0 Error(s)`. The suite uses synthetic fixtures, a fake Desktop adapter and pure MSAA node snapshots; it does not install or exercise live Power BI Desktop. A green run is not proof of live Desktop compatibility.

Publish self-contained packages:

```powershell
dotnet publish src/Converter.Gui -c Release -r win-x64 --self-contained true -o artifacts/gui
dotnet publish src/Converter.Cli -c Release -r win-x64 --self-contained true -o artifacts/cli
.\artifacts\cli\pbix-converter.exe capabilities
```

## Adding tests

- Add regression coverage for every bug fix or behavior change.
- Prefer pure Core/ProjectFiles/DialogPolicy/LegacyAccessibility tests with temporary directories under `%TEMP%`, cleaned up in `finally`/`TestContext.Cleanup`; never leave `work-*` staging folders behind.
- Keep tests deterministic and dependency-free (no xUnit/NUnit packages, no network, no Desktop automation in the automated suite).
- For manifest tests use `Engine` internal test seam and fake `INativeDesktop`; for MSAA tests use `LegacyAccessibleNode` fakes; do not require real Windows dialogs.
- If touching discovery/validation/path safety, test both success and explicit failure codes.

## Native Desktop testing (manual)

Use only synthetic or authorized copies on an isolated Windows machine with installed English Power BI Desktop:

1. Capture Desktop version/install type, Windows version/build, UI language, converter commit and branch.
2. Close all Desktop windows. Run forward and reverse conversions to external directories; verify source raw hashes unchanged, output published, manifest status/code, staging cleaned, Desktop closed, no unrelated processes/windows touched.
3. Reopen outputs in Desktop and compare report/model/data behavior with a manual Save As reference where feasible; record what was compared and what was not.
4. Exercise blocked dialogs, cancellation, manifest recovery, duplicate names, paths with spaces/Unicode/long names, links/placeholders if available. Stop for credentials/protected content/destructive actions/unsupported scenarios requiring human intervention.
5. Update [docs/test-results](docs/test-results/) table (`Test ID | Scenario | Expected result | Actual result | Status | Duration | Evidence | Remarks`) with exact commands/versions/durations and honest `NOT TESTED`/`BLOCKED` reasons. Never include sensitive paths or real report content in committed evidence.

## Documentation

Update `README.md`, `docs/gui-cli.md`, `docs/validation.md`, `specs/SDD.md`, `CHANGELOG.md`, `docs/release-readiness.md` and test results when behavior, codes, validation scope, dialog policy, staging, packaging or known limitations change. Keep GUI and CLI text/capabilities consistent.

## License

By contributing, you agree your contributions are licensed under the repository's MIT License (see [LICENSE](LICENSE)). Do not copy code from unlicensed or incompatible projects.
