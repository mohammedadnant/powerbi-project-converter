# Power BI Project Converter v1.0.0

First stable community release — free and MIT licensed. Convert local PBIX ↔ PBIP with installed Power BI Desktop's native Save As. Supports Windows GUI, CLI, folder batches, recursive discovery, skip unchanged, staged source protection, unique output and recoverable publication.

## What's new
- Promoted the reviewed conversion engine to v1.0.0 with unchanged safety behavior.
- Updated GUI version, assembly metadata, CLI validation description and community documentation.
- Windows x64 portable ZIP includes GUI/CLI, runtime, license and guides.

## Getting started
Download the ZIP and SHA256SUMS.txt, verify the checksum, extract the entire folder and launch `gui/PowerBIProjectConverter.exe`. Close all existing Power BI Desktop windows first. Power BI Desktop must already be installed. Keep the executable with its accompanying runtime files.

## Compatibility and safety
Limited native validation on Windows 11 x64, English Microsoft Store Power BI Desktop 2.161.602.0; both directions, round trip, sample reopening and small supported batches were reported successful on the unchanged engine. An incomplete legacy dialog may safely block conversion. Broader format/build coverage and the 100-file benchmark remain open. Structural validation is not proof of semantic/data equivalence. Use authorized copies and verify converted reports. Unsigned package; Windows may show SmartScreen warnings.

See the README and validation documentation for details. Feedback and synthetic bug reproductions are welcome. Independent community project; not affiliated with Microsoft.
