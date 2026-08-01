# revit_automation

Revit 2024 add-ins used to build and audit the KLFW-240DV-3GCBD chiller family.

## Add-ins

| Add-in | Entry point | Purpose |
| --- | --- | --- |
| `CodexGoldenReferenceAudit` | `GoldenReferenceAuditor.cs` (`CodexGoldenReferenceAudit.App`) | On Revit idle, opens the Golden Reference family read-only and writes a full audit (structure, geometry, parameters, connectors, flex/transform tests) to `GoldenReference_Audit/`. All test transactions are rolled back — the source file is never modified. |
| `CodexKuenLing` | `KuenLingChillerBuilder.cs` (`Codex.KuenLing.AutoRunApplication` / `BuildKuenLingChiller`) | Builds the KLFW-240DV-3GCBD chiller family from the submittal PDF, runs flex and transform tests, and writes the resulting `.rfa` plus a report to `Deliverables/`. |

## Requirements

- Revit 2024 (`RevitAPI.dll` / `RevitAPIUI.dll`)
- Revit 2024 default Mechanical Equipment family template and `Default_M_CHT.rte` project template

## Installing

Each `.addin` manifest points at an absolute `<Assembly>` path. Copy the matching `.addin` file into Revit's add-ins folder (e.g. `%APPDATA%\Autodesk\Revit\Addins\2024\`) and update the path if your checkout lives somewhere other than the one baked into the manifest.

## Output

- `GoldenReferenceAuditor` writes to `GoldenReference_Audit/` (markdown report + CSVs).
- `KuenLingChillerBuilder` writes to `Deliverables/KLFW-240DV-3GCBD_.../` (the built `.rfa`, `automation.log`, and the final report).

## qa_history

Captured error logs from earlier automation runs, kept for reference while debugging regressions.
