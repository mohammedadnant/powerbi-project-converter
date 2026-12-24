# Validation and compatibility — v1.0.0

First stable community release within a limited validated scope, approved by the maintainer on December 24, 2026. Unsigned Windows x64 package. See the [v1.0.0 validation summary](test-results/v1.0.0.md) and [historical preview evidence](test-results/v0.9.0-preview.md). Synthetic automated tests do not exercise real Power BI Desktop.

## Supported scope and acceptance gate

- Local conventional PBIX and PBIP projects, Windows 11 x64, English Microsoft Store Desktop 2.161.602.0; native Save As formats available.
- Representative forward, reverse and round-trip conversions, sample output reopening and a small supported batch were reported successful by the maintainer on the unchanged conversion engine.
- Preserve originals, publish unique validated output, fail closed on unsafe or incomplete dialogs.
- Build both applications, pass all regression checks, verify executable versions and publish a self-contained ZIP with checksum. Verify outputs locally before relying on them.

The maintainer narrowed the initial release scope from the full matrix below. This does not imply that the previously untested scenarios passed. CI is not live Desktop testing. Structural checks do not establish semantic, visual or data equivalence.

## Reusable native acceptance checklist for future coverage

Use synthetic or authorized copies in an isolated interactive Windows session. Record Desktop build, installation type and language privately; never upload actual reports, caches, manifests, personal paths or raw logs. Verify source fingerprints and reopen converted outputs to check report/model/data behavior. Do not initiate refresh without authorization.

- Forward, reverse and round-trip conversion; compare with manual native Save As.
- Import, thin/live, DirectQuery, composite, legacy/enhanced PBIR, TMDL/TMSL, cached and uncached projects, large reports and protected/unsupported files.
- Small and recursive batches, duplicate names, collisions, skip/retry, interrupted publication, cancellation, disk space and Unicode/spaces; unsupported cloud placeholders and unsafe links.
- Unknown, credential, protected, overwrite and unsaved-change dialogs must block; verify only positively recognized optional dialogs can be dismissed.
- GUI and CLI parity, display scaling, exit codes, private staging cleanup, original preservation and no unrelated process closure.
- Extract release ZIP on clean Windows; verify checksum and executable launch.

## Expanded compatibility goals

Record native results separately from synthetic tests, including failures and NOT TESTED. Before claiming broader compatibility, complete the supported 100-file corpus benchmark (target at least 95% success, all failures explicit), broader Desktop/format coverage, output reopening/comparison, zero source modifications or unrelated window closures and owner approval. These are future coverage goals, not completed v1.0.0 tests. UIA timeout and cancellation are cooperative.

Known limitation: incomplete legacy accessibility information may stop a batch safely. Do not relax protected-control or ambiguous-dialog checks to force conversion.
