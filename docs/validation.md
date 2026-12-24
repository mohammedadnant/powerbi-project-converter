# Validation and compatibility

This is an unsigned, limited community preview. See the [public validation summary](test-results/v0.9.0-preview.md) for verified scope and remaining limitations. Automated synthetic tests do not exercise real Power BI Desktop.

## Reusable native acceptance checklist
Use synthetic or authorized copies in an isolated interactive Windows session. Record Desktop build, installation type and language privately; never upload actual reports, caches, manifests, personal paths or raw logs. Verify source fingerprints and reopen converted outputs to check report/model/data behavior. Do not initiate refresh without authorization.

- Forward, reverse and round-trip conversion; compare with manual native Save As.
- Import, thin/live, DirectQuery, composite, legacy/enhanced PBIR, TMDL/TMSL, cached and uncached projects, large reports and protected/unsupported files.
- Small and recursive batches, duplicate names, collisions, skip/retry, interrupted publication, cancellation, disk space and paths containing Unicode/spaces; unsupported cloud placeholders and unsafe links.
- Unknown, credential, protected, overwrite and unsaved-change dialogs must block; verify only positively recognized optional dialogs can be dismissed.
- GUI and CLI parity, display scaling, exit codes, private staging cleanup, original preservation and no unrelated process closure.
- Extract release ZIP on clean Windows; verify checksum and executable launch.

## Stable release criteria
Record native results separately from synthetic tests, including failures and NOT TESTED. Require a supported 100-file corpus benchmark (target at least 95% success, all failures explicit), broader supported Desktop/format coverage, output reopening/comparison, zero source modifications or unrelated window closures and owner approval. Never claim full semantic/data equivalence from structural checks alone. UIA timeout and cancellation are cooperative. A preview can ship with documented limitations after owner approval.

Known preview blocker: incomplete legacy accessibility information may stop a batch safely. Do not relax protected-control or ambiguous-dialog checks to force conversion.
