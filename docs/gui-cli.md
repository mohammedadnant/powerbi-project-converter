# GUI and CLI guide (v0.9.0-preview)

How the two Windows executables are built, packaged and used. Status: **unsigned preview** (`0.9.0-preview`) - not production ready, no installer, no signed package, no stable release. See [validation](validation.md), [test results](test-results/v0.9.0-preview.md) and [release readiness](release-readiness.md) for what has and has not been verified against real Power BI Desktop.

Both executables wrap the same engine (`Converter.Core.Engine`) and the same Windows automation adapter (`Converter.Windows.NativeDesktop`), so conversion behaviour, safety checks, validation, manifest handling and exit codes are identical. They differ only in how they are driven: a WPF window or a JSON-lines console contract.

## What gets built

| Project | Executable | Kind | Published to |
|---|---|---|---|
| `src/Converter.Gui` | `PowerBIProjectConverter.exe` | WPF `WinExe` (`net10.0-windows`) | `artifacts/gui/` |
| `src/Converter.Cli` | `pbix-converter.exe` | Console `Exe` (`net10.0-windows`, WPF referenced for UI Automation) | `artifacts/cli/` |

Shared libraries:

- `src/Converter.Core` - engine, discovery, path safety, private staging, disk-space preflight, validation, publication, manifest journal and disk-aware coordination (`net10.0`, no Windows dependency).
- `src/Converter.Windows` - Windows UI Automation adapter with scoped MSAA fallback for legacy IE-hosted Desktop dialogs; drives the installed Power BI Desktop only through its native Save As dialog (`net10.0-windows`, WPF referenced for UIA).

Version metadata lives in `Directory.Build.props`: package/display version `0.9.0-preview`, assembly/file version `0.9.0.0`.

Publishes are **self-contained `win-x64` folder deployments** (the .NET runtime is copied next to the exe; not a single-file bundle). No third-party runtime packages are required. Power BI Desktop is not redistributed - the installed Desktop is used.

## Prerequisites

- Windows x64.
- Interactive (not service/session 0) Windows desktop with an English Power BI Desktop installed - either the standard MSI or the Microsoft Store package - and both native Save As formats available.
- .NET 10 SDK only when building/publishing (`dotnet --version` 10.x).
- Close **all** Power BI Desktop windows before starting. Do not interact with Desktop while a conversion runs. Native Save As may take window focus; run conversions when the desktop can be left idle or use a separate interactive session/VM.

## Build, test and publish

From the repository root:

```powershell
dotnet build src/Converter.Gui -c Release
dotnet build src/Converter.Cli -c Release
dotnet run --project tests/Converter.Tests -c Release
dotnet publish src/Converter.Gui -c Release -r win-x64 --self-contained true -o artifacts/gui
dotnet publish src/Converter.Cli -c Release -r win-x64 --self-contained true -o artifacts/cli
```

Notes:

- The automated suite (`236` checks in `v0.9.0-preview`) uses synthetic fixtures, a fake Desktop adapter and pure MSAA tree/state tests. A green run proves compilation and core logic only; it does **not** prove live Desktop conversion.
- The publish output is what you ship/run: `artifacts\gui\PowerBIProjectConverter.exe` and `artifacts\cli\pbix-converter.exe`. `artifacts/` is gitignored.
- Smoke-check the CLI after publishing:

```powershell
.\artifacts\cli\pbix-converter.exe capabilities
```

Expected (single JSON line, exit code `0`):

```json
{"contractVersion":1,"directions":["PbixToPbip","PbipToPbix"],"platform":"Windows","desktopRequired":true,"validation":"preview; structural PBIP validation; limited live Desktop validation"}
```

### CI pipeline

`.github/workflows/ci.yml` runs on `windows-latest` for pushes to `main`, pull requests and manual dispatch:

1. Build `src/Converter.Gui` and `src/Converter.Cli` in `Release`.
2. Run `dotnet run --project tests/Converter.Tests -c Release` (automated regression suite; no Power BI Desktop installed in CI).
3. Publish both projects self-contained for `win-x64` into `artifacts/gui` and `artifacts/cli`.
4. Run `./artifacts/cli/pbix-converter.exe capabilities` as a smoke check.
5. Upload the `artifacts/` folder as workflow artifact `PowerBIProjectConverter-v0.9.0-preview-win-x64-ci`.

CI never exercises live Power BI Desktop automation. The release zip and `SHA256SUMS.txt` are built and checksum-verified separately from the release commit; see [release readiness](release-readiness.md).

## GUI process - `PowerBIProjectConverter.exe`

Run the published exe directly, or from source with `dotnet run --project src/Converter.Gui`. The window is titled **Power BI Project Converter** with a `PREVIEW · v0.9.0-preview` header badge. The interface wraps the same `Engine` as the CLI: a compact header, conversion setup card, options card, safety and workflow cards, activity card with a dark log console, and a fixed action bar. The setup, options, safety and workflow cards fit at the default window size without page scrolling; the activity card (and its log console) sits below the first screen and scrolls into view when a conversion starts or when the page is scrolled.

1. **Conversion direction** - segmented choices `PBIX -> PBIP` (default) or `PBIP -> PBIX`. Changing the direction updates the source hint, placeholder and file-picker filter.
2. **Source** - type or paste a PBIX/PBIP file or folder. `File...` opens a picker filtered to `*.pbix` or `*.pbip` matching the chosen direction; `Folder...` picks a directory (batch mode).
3. **Destination folder (outside source folder)** - type or paste, or `Browse...`. Outputs are never overwritten; each converted item is published into its own unique folder under the destination. Staging stays local under `%LOCALAPPDATA%\PowerBIProjectConverter\staging`.
4. **Options**
   - `Include subfolders` toggle - on by default (recursive discovery; junctions, symlinks and cloud placeholders are rejected, not traversed).
   - `Skip unchanged, validated conversions` toggle - on by default (reuse a prior output only when source and output fingerprints still match and the output still validates).
   - `Timeout per file` - numeric field (`1`-`120`, default `15`); non-digit typing and pastes are rejected.
5. **Before you start** - the safety card reminds you to close every Power BI Desktop window, not to interact with Desktop or sign in while running, that output and local staging may contain sensitive report or cached data, and that unknown/security prompts stop the batch without force-closing Desktop. The **How it works** card summarizes copy -> native Save As -> validated publish.
6. **Start conversion**
   - Inputs are validated first; missing source, missing destination or an out-of-range timeout opens a `Check your settings` notice with a specific message and does nothing; focus moves to the field to fix.
   - File count is discovered; filesystem/path errors show a `Cannot use these settings` notice with the engine error code (for example `REPARSE_POINT_NOT_SUPPORTED`, `CLOUD_PLACEHOLDER_NOT_SUPPORTED`, `INSUFFICIENT_DISK_SPACE`, `DESTINATION_MUST_BE_OUTSIDE_SOURCE_FOLDER`). If zero files match, a `No matching files` notice explains why.
   - Otherwise a `Confirm conversion` dialog states the count, selected direction, that Desktop may open live sources, and that local staging copies and converted output can contain sensitive report or cached data. Choose `Start conversion` to proceed or `Cancel`/Esc/close to abort; nothing is created or launched on cancel.
   - While running: conversion setup and options are locked, `Start conversion` is disabled, `Cancel` is enabled, footer and activity status show running, the view scrolls to the `Activity` card, progress and percentage advance, and the log console appends one colored line per event - `i/n <file>: <Stage> <Code>` (without a trailing space when `Code` is empty). Stages include `Checking source`, `Converting`, adapter stages such as `Opening staged copy`, `Opening native Save As`, `Choosing output format`, `Waiting for native serialization`, `Saving native project` and `Closing owned Desktop`, and a final per-item status such as `Completed`, `Skipped`, `Failed`, `Blocked`, `Cancelled` or `Pending`.
7. **Cancel** - requests cooperative cancellation, disables `Cancel`, logs `Cancellation requested; resolve any blocked Desktop window manually.`, and switches the status to `Cancelling`. Cancellation is not instant: a UI Automation call blocked inside Windows/Power BI can hold the worker until the dialog is resolved by hand. Cancellation during copy, hashing and disk-space preflight is checked between 1 MiB chunks/steps.
8. **Closing the window while running** is refused with a `Conversion in progress` notice; cancel first and wait for the worker to return.
9. **After a run** - the `Activity` header shows the final status (`Completed`, `Completed with issues`, `Cancelled` or `Stopped`), the progress bar reflects completed/skipped items, and the footer shows the final state with a short hint. After any run where the destination exists, `Open destination` appears in the `Activity` header and opens that folder in File Explorer. A successful run logs `Finished: X completed, Y skipped. Exit Z. See destination/.pbi-converter/history.json.`; retained staging paths are logged with `Retained staging for manual review: <path>`. Engine failures log `Stopped: <error code>`.

Failures stop the batch and preserve the owned staging folder (under `%LOCALAPPDATA%\PowerBIProjectConverter\staging\work-<guid>`) for manual inspection. Nothing is auto-deleted unless the converter's own staging cleanup succeeds after a successful publish; if that cleanup fails the item is marked `OK_STAGING_RETAINED` and the path is reported.

## CLI process - `pbix-converter.exe`

Run the published exe directly, or from source. Source form needs `--` so the arguments reach the app:

```powershell
.\artifacts\cli\pbix-converter.exe capabilities
.\artifacts\cli\pbix-converter.exe convert request.json --accept

dotnet run --project src/Converter.Cli -- capabilities
dotnet run --project src/Converter.Cli -- convert request.json --accept
```

Argument contract (strict):

| Invocation | Behaviour |
|---|---|
| `pbix-converter capabilities` | Prints one JSON line describing the contract (see smoke check above) and exits `0`. |
| `pbix-converter convert request.json --accept` | Runs a conversion. Exactly three arguments; `--accept` is mandatory and acknowledges the close-Desktop / data-handling warnings. |
| anything else | Usage and warnings on **stderr**, exit `3`. |

### `request.json`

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

| Field | Type | Default if omitted | Notes |
|---|---|---|---|
| `Source` | string | required | PBIX/PBIP file or folder. |
| `Destination` | string | required | Must be outside the source folder (or source file's folder). |
| `Direction` | enum | required | `PbixToPbip` or `PbipToPbix`. Anything else is rejected. |
| `Recursive` | bool | `false` | Same discovery as the GUI checkbox; the GUI checkbox defaults to checked, raw JSON defaults to `false` - set it explicitly for batch folders. |
| `SkipValid` | bool | `true` | Skip items with a prior `Completed`/`Skipped` manifest entry whose source hash, output hash and validated output still match. Also enables adopting a validated `Pending` output left by a failed final manifest write. |
| `TimeoutMinutes` | int | `15` | Must be `1`-`120`. |

### Output contract

**stdout is JSON Lines only** (one JSON object per line); usage/help text and retained-staging notices go to stderr.

- Progress:

```json
{"type":"progress","data":{"Index":1,"Total":3,"File":"Report.pbix","Stage":"Checking source","Code":""}}
```

  `Index` is 1-based, `Total` is the discovered item count, `File` is the file name, `Stage` is the pipeline stage or final item status, `Code` is a diagnostic code or empty.

- Summary (last line on a completed run):

```json
{"type":"summary","ExitCode":0,"counts":{"Completed":2,"Skipped":1}}
```

  The emitted object contains `type`, `ExitCode` and `counts` - a map from status name to count. Only statuses that occurred are present.

- After the summary, one `stderr` line is emitted for each entry with a retained staging folder:

```text
Retained staging for manual review (LEGACY_ACCESSIBILITY_INCOMPLETE_STAGING_RETAINED): C:\Users\<user>\AppData\Local\PowerBIProjectConverter\staging\work-<guid>
```

- Error (no summary after this):

```json
{"type":"error","code":"CANCELLED"}
```

  `code` is a diagnostic code such as a `BlockedException` message, `CANCELLED`, an `IOException` uppercase code, or an exception type name (for example `ArgumentException`, `JsonException`, `OperationCanceledException` mapping to `CANCELLED`).

### Exit codes

| Code | Meaning |
|---|---|
| `0` | Every item `Completed` or `Skipped` (valid skips). |
| `2` | Partial: at least one `Completed`/`Skipped` and at least one other status. |
| `3` | Preflight or failure: invalid arguments/request, zero inputs discovered, or an error before completion. |
| `4` | Cancelled (`Ctrl+C`). |

`Ctrl+C` sets cooperative cancellation; the same caveat as the GUI applies - a blocked UI Automation call must be resolved manually before the worker returns.

## Shared conversion pipeline

Both exes call `new Engine(new NativeDesktop()).Run(request, progress, token)`. Per destination, the engine does the following:

1. **Discover** matching inputs for the direction (`SOURCE_NOT_FOUND`, `WRONG_SOURCE_EXTENSION`, `DESTINATION_MUST_BE_OUTSIDE_SOURCE_FOLDER`). Maybe-non-existent paths are still checked segment-by-segment for reparse/cloud attributes (`REPARSE_POINT_NOT_SUPPORTED`, `CLOUD_PLACEHOLDER_NOT_SUPPORTED`). During directory traversal, any link/placeholder anywhere in the visited tree fails discovery rather than silently omitting a branch. Duplicate file names in different subfolders are returned independently and later published into unique folders. Zero inputs returns an empty result (exit `3`).
2. **Disk-space preflight** - before creating the destination or touching any manifest, estimates `2 * largest input + 64 MiB` for private staging and `2 * total input + 64 MiB` for destination (2x allows for report/model expansion and cross-volume publish temp copies). On the same volume the requirements are combined. Failure codes: `INSUFFICIENT_DISK_SPACE`, `INSUFFICIENT_DISK_SPACE_STAGING`, `INSUFFICIENT_DISK_SPACE_DESTINATION`, `DISK_SPACE_CHECK_FAILED`. Cancellation during preflight returns cancelled entries without side effects.
3. **Prepare destination** - create destination and `.pbi-converter`, check link safety, take an exclusive cross-process lock (`DESTINATION_LOCKED` if held).
4. **Load manifest** - `destination/.pbi-converter/history.json`; missing is empty, unreadable/malformed fails with `INVALID_MANIFEST`.
5. **Preflight Desktop** - fail closed if not interactive, a session mutex/instance is already active, any Desktop process is running, Desktop cannot be found, or the adapter is otherwise unusable (`SESSION_ALREADY_ACQUIRED`, `CONVERTER_ALREADY_RUNNING`, `CLOSE_POWER_BI_DESKTOP_MANUALLY`, `DESKTOP_INSTALL_NOT_FOUND`, `INTERACTIVE_WINDOWS_REQUIRED`).
6. **For each input sequentially**
   - `Checking source`: compute the item fingerprint (`SHA-256` over each member's relative path + NUL + content, in ordinal-sorted order). If `SkipValid` is on, look for the last prior `Completed`/`Skipped` entry with the same source, direction and input hash whose output is inside this destination (not in `.pbi-converter`) and whose current `ValidateOutput` fingerprint still equals the recorded `OutputHash`. On match: `Skipped` with code `UNCHANGED` (and re-persist the manifest). A manifest write failure here leaves the item unsaved and marks `_MANIFEST_NOT_SAVED`.
   - **Adopt pending output:** if no valid completed entry matches but a prior `Pending` entry for the same source/direction/input hash has an output inside the destination whose fingerprint still matches its recorded `OutputHash`, the engine cleans up the recorded staging path when owned and marks the item `Completed` with code `RECOVERED_FROM_PENDING` (or `RECOVERED_FROM_PENDING_STAGING_RETAINED`) without relaunching Desktop or creating a duplicate.
   - **Stage:** create private `%LOCALAPPDATA%\PowerBIProjectConverter\staging\work-<guid>` and copy the input into `work-<guid>\input` in 1 MiB chunks with cancellation checks. Re-fingerprint the copy; mismatch fails with `SOURCE_CHANGED_DURING_COPY`. Partial copies are deleted.
   - `Converting`: open the staged copy in a positively identified owned Desktop process/window and drive the native Save As dialog with exact UI Automation control names to `work-<guid>\output\<name>.pbip|.pbix`. After the first save is confirmed by two matching stable output fingerprints, the adapter invokes Desktop's own `Save` once more in place (`Saving native project`) to flush pending dirty state, validates the output again, and asks the owned window to close gracefully (`Closing owned Desktop`). Unknown, ambiguous, partial or unapproved dialogs fail closed; Desktop is closed gracefully, never force-killed. Per-file timeout applies.
   - **Validate and verify source:** validate output structure and fingerprint; re-fingerprint the original input and fail with `SOURCE_CHANGED` if it changed during the run.
   - **Journal publication:** compute a unique destination folder (`UniqueFolder`) and persist a `Pending` entry with code `PUBLISH_PENDING`, planned output path and output hash, and staging path **before** moving anything into the destination. If this manifest write fails, publication does not happen and staging is retained.
   - **Publish:** same-volume directory move to the unique folder; cross-volume publishes copy into `destination/.pbi-converter/publish-<guid>`, verify copied output fingerprint, then rename to the unique folder. Existing folders are never overwritten; a name collision gets `-2`, `-3`, and so on. Verify the published output fingerprint again; any validation/hash/cancel failure rolls the published directory back (`OUTPUT_COLLISION`, `PUBLISH_VERIFICATION_FAILED`, `PUBLISH_COPY_INCOMPLETE`, `OUTPUT_NAME_EXHAUSTED`).
   - **Cleanup and commit:** attempt to delete only the app-owned direct `work-<32 hex>` staging folder (never following reparse children). Replace the in-memory `Pending` entry with `Completed` (`OK`) or `OK_STAGING_RETAINED` when cleanup failed, passing the staging path if retained, then atomically persist the manifest. If this final manifest write fails, the valid published output is left in place and the on-disk journal remains `Pending` (`PUBLISH_PENDING`) so the next run can adopt it; the item is reported as `MANIFEST_WRITE_FAILED`/`_MANIFEST_NOT_SAVED` rather than successful.
7. **On failure/block/cancel** the batch stops fail-closed (remaining items become `Pending`/`BATCH_STOPPED` or `Cancelled`/`CANCELLED`), staging is retained for manual inspection, and the failure entry is persisted (or suffixed `_MANIFEST_NOT_SAVED` if persistence fails). Rerunning retries failed items and skips still-valid completed ones.

### Path safety

- `UnsafePathCode`: NTFS reparse points (symlinks, junctions, mount points) -> `REPARSE_POINT_NOT_SUPPORTED`; cloud recall/offline attributes (`FILE_ATTRIBUTE_RECALL_ON_OPEN`, `FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS`, `Offline`, i.e. OneDrive/SharePoint Files On-Demand placeholders) -> `CLOUD_PLACEHOLDER_NOT_SUPPORTED`.
- `NoLinks` walks every path segment (even when the leaf does not exist) and rejects such segments.
- The staging root and work items are also link-checked; application output is never written through a link.
- Spaces, Unicode and long paths are handled by the underlying Win32/.NET APIs; see test results for the specific synthetic/live coverage.
- Unsupported scenarios are documented and rejected, not silently omitted.

### Manifest (`destination/.pbi-converter/history.json`)

JSON array of entries with: `Source`, `Direction`, `InputHash`, `Output`, `OutputHash`, `Status`, `Code`, `DesktopVersion`, `At`, and optional `StagingPath` (omitted when null). `InputHash`/`OutputHash` are the engine's relative-path+content fingerprints, not raw single-file SHA-256. Manifest writes use a unique temporary file then atomic replace; temp files are cleaned on failure. The manifest contains local file paths and hashes and may describe sensitive report names - keep it local, do not commit or publish it (covered by `.gitignore` via `.pbi-converter/` and `*.pbix`).

### Status and code values you may see

- Status: `Completed`, `Skipped`, `Failed`, `Blocked`, `Cancelled`, `Pending`.
- Codes: `OK`, `OK_STAGING_RETAINED`, `UNCHANGED`, `PUBLISH_PENDING`, `RECOVERED_FROM_PENDING`, `RECOVERED_FROM_PENDING_STAGING_RETAINED`, `BATCH_STOPPED`, `CANCELLED`, `SOURCE_CHANGED`, `SOURCE_CHANGED_DURING_COPY`, `INVALID_MANIFEST`, `DESTINATION_LOCKED`, `MANIFEST_WRITE_FAILED`, `INSUFFICIENT_DISK_SPACE`, `INSUFFICIENT_DISK_SPACE_STAGING`, `INSUFFICIENT_DISK_SPACE_DESTINATION`, `DISK_SPACE_CHECK_FAILED`, `REPARSE_POINT_NOT_SUPPORTED`, `CLOUD_PLACEHOLDER_NOT_SUPPORTED`, `STAGING_PERMISSIONS_FAILED`, `OUTPUT_COLLISION`, `PUBLISH_VERIFICATION_FAILED`, `PUBLISH_COPY_INCOMPLETE`, `OUTPUT_NAME_EXHAUSTED`, `EMPTY_OR_MISSING_SOURCE`, and a `BlockedException` code / exception type. Failure codes on a retained staging folder are suffixed `_STAGING_RETAINED`; a failed manifest persistence appends `_MANIFEST_NOT_SAVED`.

### Output validation scope (structural only)

For a `.pbix`, validation copies and fingerprints the native output, requiring a stable non-empty file; there is **no ZIP or binary parsing**.

For a `.pbip` project (and for reverse-input PBIP projects), `ProjectFiles.Members`/`ValidateOutput`:

- Parses the top-level `.pbip` as JSON with a non-empty `artifacts` array; each artifact must have an object `report` with string `path` resolving to an immediate sibling directory under the project root. Absolute paths, `..`/path escapes, missing siblings and links are rejected (`UNSUPPORTED_PROJECT_REFERENCE`, `ABSOLUTE_PROJECT_REFERENCE`).
- **Report definition:** requires `definition.pbir` (JSON object) with a `datasetReference` object (`REPORT_DEFINITION_MISSING`, `INVALID_REPORT_DEFINITION`, `MODEL_REFERENCE_MISSING`). Validation accepts legacy PBIR (`report.json` JSON object; `INVALID_LEGACY_PBIR`/`REPORT_DEFINITION_MISSING`) and/or enhanced PBIR (`definition/report.json`, `definition/version.json`, `definition/pages/pages.json` with string `pageOrder`, each page directory containing a valid `page.json`; `ENHANCED_PBIR_INCOMPLETE`, `ENHANCED_PBIR_PAGE_MISSING`, `INVALID_ENHANCED_PBIR`, `INVALID_ENHANCED_PBIR_PAGE`).
- **Model reference:** `datasetReference` must contain exactly one of `byPath` or `byConnection` (neither/both -> `UNSUPPORTED_MODEL_REFERENCE`/`AMBIGUOUS_MODEL_REFERENCE`). `byPath.path` must be relative to the report directory, remain inside the project root and resolve to an immediate sibling model directory containing `definition.pbism` (JSON object). `byConnection` is accepted only when non-empty (live-connected reports are subject to Desktop behavior); no local model is validated in that case.
- **Semantic model:** model directory must contain `definition.pbism`, plus at least one of `model.bim` (TMSL JSON object containing an object `model`; `INVALID_TMSL_MODEL`) or `definition/model.tmdl` (TMDL). TMDL requires `definition/database.tmdl`; every `.tmdl` file under the model must be non-empty strict UTF-8 with no NUL characters; `model.tmdl` must begin with the `model` keyword and `database.tmdl` with the `database` keyword (`MODEL_DEFINITION_MISSING`, `INVALID_MODEL_DEFINITION`, `TMDL_STRUCTURE_INVALID`).
- Every `.json` file in the validated project set must parse (`INVALID_PROJECT_JSON`), and every visited directory is link-checked.
- Validation is **structural only**. It is not full TOM/schema validation, does not prove semantic/visual/data equivalence, does not evaluate DAX/M or refresh model data. Verify converted reports in Power BI Desktop before relying on them.

### Optional Desktop dialogs and fail-closed policy

While opening, saving, or closing a staged file the adapter watches owned Power BI Desktop windows, including while a modal dialog disables the main window, and allows a short bounded settle window for newly created dialogs whose content is still loading. Only **two positive signatures** are approved for dismissal:

1. **Optional email sign-in prompt** - normalized title must be exactly `enter your email address`; non-hyperlink content must contain both purpose sentences (`Power BI Desktop and the Power BI service work better together` and `Sign in to enhance your collaboration and access organizational content`); an enabled email edit field must exist (name starting with `email` or AutomationId `i0116`); and an enabled `Cancel` or `Close` button must be present. Only `cancel`/`close` may be invoked. Credentials are never typed and `Sign in` is never clicked.
2. **Q&A retirement announcement** - content must contain both markers `Q&A visuals are going away` and `Q&A will be retired`, plus an enabled button whose normalized name is exactly `Close Dialog`. Only `close dialog` may be invoked; `Remove Q&A visuals` is never clicked.

Before signature matching, classification blocks if any control reports `IsPassword`, or if non-hyperlink title/control text matches credential/security terms (`CREDENTIAL_PROMPT_BLOCKED`) or decision/destructive terms such as overwrite, replace, delete, discard, unsaved changes, save changes, repair, license, permission, error, warning, failed (`CONFIRMATION_PROMPT_BLOCKED`). Help hyperlinks such as "Forgot password?" are excluded from risk text. Generic marketing/welcome/trial/update keywords no longer make a dialog dismissible. Unknown, ambiguous or partially loaded dialogs block with `UNEXPECTED_DESKTOP_DIALOG` (after the settle window). Dismissal activates only the allow-listed decline button from the matched signature; the old title-bar `WindowPattern.Close` fallback was removed. A dismissal succeeds only when the dialog closes (or, for the known persistent WebView2 dialog-host window, when its dialog content clears; that host is ignored only while it has no visible named content besides its known wrapper panes and is classified normally whenever it hosts a dialog).

For legacy IE-hosted HTML dialogs that expose only unnamed panes to UI Automation, `LegacyHtmlAccessibility` reads the `Internet Explorer_Server` host inside the positively owned dialog through Microsoft Active Accessibility (MSAA), scoped to that dialog handle:

- No legacy host -> UIA classification proceeds normally.
- Complete traversal -> controls are appended to the UIA controls and classified by the same `DialogPolicy`.
- Protected state (`STATE_SYSTEM_PROTECTED`) marks a control as password/credential even if hidden or offscreen -> `CREDENTIAL_PROMPT_BLOCKED`.
- Multiple legacy hosts, traversal errors, unavailable state/role data, missing child count, depth > 8 or more than 400 nodes -> `LEGACY_ACCESSIBILITY_INCOMPLETE`; missing client/unavailable MSAA -> `LEGACY_ACCESSIBILITY_UNAVAILABLE`. Both fail closed; the adapter never assumes legacy controls are safe when password status is unavailable.
- Actions are limited to an exact, enabled, visible allow-listed push button (Q&A `Close Dialog` preferred where applicable); ambiguous matches -> `AMBIGUOUS_DIALOG_CONTROL`; invocation is only sent to the parent of the matched node in the owned dialog tree.

Codes you may see (batch stops, `Blocked`, staging retained):

| Code | Trigger |
|---|---|
| `CREDENTIAL_PROMPT_BLOCKED` | `IsPassword`/MSAA protected state, visible password field, or title/text mentions password, credential, verify identity, authenticate, certificate, encryption, protected file, Windows Security, etc. |
| `CONFIRMATION_PROMPT_BLOCKED` | Overwrite/replace, delete/discard, unsaved changes, save changes, corrupt/repair, license/activation/payment, access permission, error/warning/failure text. |
| `UNEXPECTED_DESKTOP_DIALOG` | Dialog matches neither positive signature and no risk/settle path applies. |
| `LEGACY_ACCESSIBILITY_UNAVAILABLE` / `LEGACY_ACCESSIBILITY_INCOMPLETE` | Legacy IE-hosted dialog exists but MSAA client/tree/state information is unavailable or incomplete; fail closed. |
| `AMBIGUOUS_DIALOG_CONTROL` / `AMBIGUOUS_DIALOG_FIELD` / `AMBIGUOUS_UI_CONTROL` / `AMBIGUOUS_SAVE_DIALOG` | More than one distinct matching control/dialog; fail closed. |
| `DIALOG_NOT_DISMISSED` | Approved dialog still visible after the decline control was invoked. |
| `DIALOG_DISMISS_LIMIT` | More than 12 dismissals in one file run, or 8 unexpected-window rounds in one check. |
| `PROJECT_SAVE_NOT_FOUND`, `PROJECT_SAVE_NOT_CONFIRMED` | The in-place native `Save` used to flush pending project state could not be found, activated or confirmed while the output remained stable. |
| `OUTPUT_INVALID`, `OUTPUT_STILL_CHANGING`, `OUTPUT_NAME_MISMATCH`, `AMBIGUOUS_OUTPUT_LOCATION` | Saved output failed validation, did not stabilize within the per-file timeout, or was written to an unexpected location. |
| `DESKTOP_CLOSE_TIMEOUT`, `DESKTOP_CLOSE_NOT_AVAILABLE`, `DESKTOP_EXITED`, `DESKTOP_OWNERSHIP_UNCERTAIN` | Desktop did not exit after graceful close, could not be asked to close, exited unexpectedly, or ownership was uncertain. Never force-killed. |

If a dismissed prompt causes Desktop to exit or a required sign-in blocks saving, the run still stops (`DESKTOP_EXITED` / `DESKTOP_NOT_READY` / `SAVE_AS_NOT_FOUND`). Dialog policy is covered by synthetic `DialogPolicy` snapshots and MSAA tree tests. Live validation observed the legacy email sign-in prompt and Q&A announcement dismissed in an earlier build, and the current build completed minimal fixtures; the full dialog matrix, other Desktop versions and non-English locales remain **not tested**. See [validation](validation.md) and [test results](test-results/v0.9.0-preview.md).

## Safety and scope reminders

- Never interact with Power BI Desktop while a conversion is running.
- Opening files may load cached data or query live data sources. Staging, output and `history.json` may contain sensitive data.
- No cache stripping, no protection bypass, no credential/security-prompt automation, no telemetry, no cloud or AI calls.
- Source files are not modified; the engine verifies source fingerprints before and after.
- Validation is structural only for PBIP (not full TOM/schema semantics or data equivalence); PBIX output is checked for a stable non-empty file and Desktop save completion, with no binary parsing.
- Live Desktop validation is limited (see [test results](test-results/v0.9.0-preview.md)); the CI artifact is built and smoke-checked, not proven compatible with your reports. Use synthetic or authorized copies first.
