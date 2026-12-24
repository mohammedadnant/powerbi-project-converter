# Power BI Project Converter v0.9.0-preview

Free MIT-licensed Windows x64 community preview. Convert local PBIX to PBIP and PBIP to PBIX using Power BI Desktop native Save As. Supports a WPF GUI, CLI, folder batches, recursive discovery, unchanged-file skipping, source protection, unique outputs, private staging and recoverable publication.

- Extract the ZIP, then launch `gui/PowerBIProjectConverter.exe`; CLI is in `cli/`. Keep each executable with its runtime files.
- Verify the ZIP against `SHA256SUMS.txt`.
- Requires installed Power BI Desktop and an interactive Windows session. Close existing Desktop windows first.
- Unsigned preview; Windows may show SmartScreen warnings. Tested on one English Microsoft Store Desktop build. Both directions and limited batch/reopening tests reported successful, but full compatibility is not guaranteed.
- Incomplete or unknown dialogs may stop a batch safely. No full semantic/data equivalence or cache-removal guarantee. Verify outputs and use copies first.

See README and validation summary. Feedback and reproducible synthetic bug reports are welcome. Not affiliated with Microsoft.
