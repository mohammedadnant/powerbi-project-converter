# Quick start - Power BI Project Converter v0.9.0-preview

Unsigned preview build for Windows x64. Read `README.md` and `docs/test-results` in the repository for full limitations before using real reports.

## Before you start

1. Verify the package: compare the zip's SHA-256 with `SHA256SUMS.txt` (`Get-FileHash -Algorithm SHA256 <file>`).
2. Extract the zip to a local folder, for example `C:\Tools\PowerBIProjectConverter-v0.9.0-preview-win-x64`.
3. Install/update English Power BI Desktop (standard MSI or Microsoft Store package) and make sure both native Save As formats work manually.
4. **Close every Power BI Desktop window.** Do not use Power BI Desktop while a conversion is running; native Save As may briefly take window focus.
5. Use synthetic or authorized copies first. Opening reports may query live data sources. Staging, output and `history.json` may contain sensitive cached data - keep them local and out of Git.

## GUI (first conversion)

1. Run `gui\PowerBIProjectConverter.exe`. If SmartScreen warns about an unknown publisher, confirm you trust the extracted package (binaries are unsigned).
2. Choose direction `PBIX -> PBIP` (or reverse).
3. Select a source file/folder and a destination folder **outside** the source folder.
4. Keep `Include subfolders` and `Skip unchanged, validated conversions` on unless you need otherwise; set `Timeout per file` (`1`-`120` minutes, default `15`).
5. Select `Start conversion`, review the confirmation (count, direction, data warning), then `Start conversion`.
6. Watch the Activity card and log. On success, click `Open destination`. Output is in a unique folder such as `<Destination>\<ReportName>\<ReportName>.pbip` (or `.pbix`). History is `<Destination>\.pbi-converter\history.json`.

If the run is blocked:

- Read the error code in the dialog/log or Activity line.
- Resolve the owned Power BI Desktop window manually (close it only when safe; the converter never force-kills it).
- If a staging folder was retained, its path is logged: `%LOCALAPPDATA%\PowerBIProjectConverter\staging\work-<guid>`. Inspect it and delete only that `work-<guid>` folder when no longer needed. Never delete `.pbi-converter\history.json` while a conversion is active.

## CLI (first conversion)

```powershell
.\cli\pbix-converter.exe capabilities

@'
{
  "Source": "C:\\Reports\\Sample.pbix",
  "Destination": "D:\\Converted",
  "Direction": "PbixToPbip",
  "Recursive": true,
  "SkipValid": true,
  "TimeoutMinutes": 15
}
'@ | Set-Content .\request.json -Encoding UTF8

.\cli\pbix-converter.exe convert .\request.json --accept
```

- `stdout`: JSON Lines `progress` events and a final `summary` (or `error`).
- `stderr`: usage/help, retained-staging paths, warnings.
- Exit codes: `0` all completed/skipped; `2` partial; `3` preflight/failure/blocked/cancelled request error; `4` cancelled (`Ctrl+C`).
- Rerun the same request: unchanged, still-valid outputs are skipped with `UNCHANGED`.

## Supported/unsupported highlights

- Supported paths: local files/folders, spaces in names, single file and recursive folder batch, conventional sibling PBIP report/model layout with relative `byPath` references, or non-empty `byConnection` live-connected reports subject to Desktop.
- Rejected/unsupported: junctions/symlinks/reparse points, OneDrive/SharePoint Files On-Demand placeholders/offline files, destination inside source, absolute/external PBIP references, protected/credential prompts, unknown/unapproved dialogs, non-English Desktop UI, Report Server/other Desktop variants, background/service sessions.
- Validation is structural only (PBIP references/PBIR/TMDL/TMSL/JSON anchors; PBIX stable non-empty file). It does not prove semantic or data equivalence; reopen and verify outputs in Power BI Desktop.
- No cache stripping, no protection bypass, no installer, no code signing, no auto-update, no telemetry/cloud/AI/network calls.
- Live validation is limited; one 2.6 MB sample fixture blocked fail-closed on an incomplete legacy MSAA dialog tree on this build. See `README.md` and repository test results before relying on this preview.
