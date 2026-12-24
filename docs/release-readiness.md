# Release readiness — v0.9.0-preview

Date: 2026-12-24. **GO for a limited, unsigned community preview with stated limitations; NO-GO for stable/production release.** Limited native testing and documented limitations support community preview distribution.

| Review item | Outcome |
|---|---|
| R01 Narrow dialog signatures | Implemented; synthetic regression coverage |
| R02 Legacy protected-state detection | Implemented; incomplete accessibility safely blocks |
| R03 Private local staging | Implemented; user-only permissions |
| R04 Output validation | Implemented; structural validation only |
| R05 Disk space/cancellation | Implemented; synthetic failure tests |
| R06 Path and collision handling | Implemented; unsupported placeholders rejected |
| R07 Publication journal/recovery | Implemented; synthetic recovery tests |

236 automated checks passed in Windows CI; no build warnings/errors. Native forward, reverse and round-trip conversions are documented in the [public validation summary](test-results/v0.9.0-preview.md). Maintainer-reported sample reopening and small supported batch tests succeeded; comprehensive performance and semantic equivalence are not established. A prior incomplete legacy dialog remains a known compatibility limitation.

Distribute a portable self-contained Windows x64 ZIP, license/runtime notices, quick-start, and SHA-256 checksum. Unsigned preview; no installer or production guarantee. Verify exact published assets and CI before distribution. Do not commit report files, caches, manifests or private test evidence.

Stable release requires wider native format/install matrix, native failure and dialog testing, the 100-file benchmark, comprehensive output comparison and owner approval.
