# Security policy

## Supported versions

| Version | Status | Notes |
|---|---|---|
| `1.0.0` | Current community release, best-effort | Unsigned; no security SLA or enterprise support commitment. |
| `0.9.0-preview` | Historical, superseded | Upgrade to the current release. |
| Older/unreleased commits | Not supported | Use the latest published release. |

Power BI Project Converter is a local, offline Windows utility. It does not operate a server, telemetry endpoint, cloud service or update channel. Security fixes and disclosures are handled through the repository's private vulnerability reporting / maintainer contact on GitHub.

## Reporting a vulnerability

- Prefer GitHub's private vulnerability reporting / Security Advisory for the repository, or contact the maintainer privately. Do not open a public issue containing exploit details, personal data, customer report content, credentials, tokens, local file paths from real reports, or retained staging/manifest contents.
- Include: version/commit, Windows version/build, Power BI Desktop version/install type, affected component (GUI/CLI/Core/Windows adapter), minimal reproduction with synthetic data, expected vs actual safety behavior, and impact.
- Do not attach real PBIX/PBIP files, caches, manifests, `history.json`, screenshots with proprietary data, or logs containing sensitive paths/names. Use sanitized synthetic fixtures.
- Never test against systems, accounts or reports you are not authorized to use. Do not attempt to bypass Power BI Desktop prompts, credentials, protection, or Windows security controls.

## Security model and safeguards

- **Local only:** no network calls, telemetry, cloud/AI integration, update checker or auto-upload. Reports, staging copies, outputs and manifests remain local.
- **Native Save As only:** no PBIX binary/ZIP parsing, no global keyboard/mouse simulation, no process force-kill, no protection/credential bypass. Power BI Desktop is driven through UI Automation and a scoped MSAA fallback only inside the positively owned dialog.
- **Fail-closed dialog policy:** only the exact optional email sign-in prompt and Q&A retirement announcement signatures can be dismissed via approved decline controls. Credential/security, overwrite, unsaved-change, delete/discard, permission, license, error/warning, ambiguous, partial and unknown dialogs stop the batch. Legacy MSAA protected state counts as credential; unavailable/incomplete trees fail closed. No title-bar close fallback.
- **Source integrity:** inputs are staged and hashed before conversion; source fingerprint is verified after prepare and after conversion. Source files are not opened directly in Desktop.
- **Private staging:** `%LOCALAPPDATA%\PowerBIProjectConverter\staging\work-<guid>` has inheritance disabled and a current-user FullControl ACL. Cleanup only removes app-owned direct `work-<32hex>` children, never follows reparse children and never deletes destination/user files. Failed runs retain staging for manual review; paths are reported and listed in the manifest `StagingPath`.
- **Path safety:** reparse points (symlinks, junctions, mount points) and cloud placeholder/offline recall attributes are rejected (`REPARSE_POINT_NOT_SUPPORTED`, `CLOUD_PLACEHOLDER_NOT_SUPPORTED`) in discovery, traversal, staging and validation. PBIP report/model references must be relative, contained and immediate siblings; absolute/external/ambiguous references fail.
- **Output protection:** outputs are published only after completion and validation, using unique folders and no overwrite; failed verification rolls back the newly published directory; two-phase manifest journaling and `_MANIFEST_NOT_SAVED` avoid falsely reporting failed persistence as success.
- **Disk-space/cancellation:** preflight checks free space before destination side effects; copy/hash are chunked and cancellable; partial copies are removed on failure/cancel.
- **Unsigned binaries:** executables are not code-signed. Verify `SHA256SUMS.txt` from the release source and download only from the project's GitHub releases/CI artifacts. SmartScreen warnings are expected.
- **Sensitive data:** PBIX/PBIP files and outputs may contain cached data, data-source details or business content; `history.json` stores local paths, hashes and report names. Treat staging, outputs, manifests and logs as sensitive; do not commit or share them. Cached data is not stripped.
- **Excluded by design:** protected/encrypted report bypass, credential capture, security prompt automation, Report Server, non-English UI support, background/service execution, installer/code signing/auto-update.

## Known limitations and residual risk

- Live native validation is limited; a legacy dialog with incomplete MSAA information blocks safely (`LEGACY_ACCESSIBILITY_INCOMPLETE`) rather than risking an unsafe action. One real fixture hit this during native testing - see [docs/test-results/v1.0.0.md](docs/test-results/v1.0.0.md).
- Opening a report can cause Power BI Desktop to refresh live data sources. Use authorized synthetic copies and review data-source behavior.
- UIA calls can block inside Windows/Power BI; timeouts are not hard deadlines and cancellation is cooperative until the blocked dialog is resolved manually.
- Structural PBIP validation is not full TOM/schema validation and proves neither semantic nor data equivalence.
- Local administrators/owners can access files on the machine and `%LOCALAPPDATA%`; staging ACL isolation is against other standard users, not a defense against the logged-in user, malware or administrative compromise. Use disk encryption/appropriate host security.
- OneDrive/SharePoint/network folders and cloud placeholders are not fully supported; avoid syncing sensitive staging/output/manifests unintentionally.
- The stable release has limited validated compatibility; consult the published limitations and verify converted outputs before use.
