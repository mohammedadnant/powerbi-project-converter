# Release readiness — v1.0.0

Date: 2026-12-24. **Owner-approved first stable community release with a limited tested scope.** The wider acceptance matrix is not complete and no production-wide certification is implied.

| Review item | Outcome |
|---|---|
| R01 Narrow dialog signatures | Implemented; synthetic regression coverage |
| R02 Legacy protected-state detection | Implemented; incomplete accessibility safely blocks |
| R03 Private local staging | Implemented; user-only permissions |
| R04 Output validation | Implemented; structural validation only |
| R05 Disk space/cancellation | Implemented; synthetic failure tests |
| R06 Path and collision handling | Implemented; unsupported placeholders rejected |
| R07 Publication journal/recovery | Implemented; synthetic recovery tests |

The previously reviewed implementation passed 236 automated checks and both Windows builds. Native forward, reverse, round-trip, sample reopening and small supported batch evidence is documented in the [v1.0.0 validation summary](test-results/v1.0.0.md). The conversion engine is unchanged; version metadata, GUI version label, CLI validation wording and packaging/docs are updated. A previous incomplete legacy dialog remains a known compatibility limitation.

Release scope: conventional local projects in the tested Windows 11 English Microsoft Store Desktop environment. Require a successful new Windows CI build and release package with executable version verification and SHA-256 checksum. CI does not exercise live Desktop. Unsigned portable release; no installer, security SLA or semantic/data equivalence guarantee. Verify outputs before use.

The maintainer approved narrowing the original full acceptance gate on December 24, 2026. Wider native formats/install types, failure/dialog testing, 100-file benchmark and comprehensive output comparison remain future expansion goals. Do not claim them as passed.
