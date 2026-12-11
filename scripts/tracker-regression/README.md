# Tracker regression

Requires .NET 10, the existing tested PKHeX.Core / AutoMod DLLs, and an extracted NoaDex 1.1.1 master-vault fixture directory. The fixtures are read only; all generated data and the JSON report go into a fresh OS temporary directory. No server, Switch, or HOME connection is used.

Run from the repository root:

```powershell
dotnet run --project scripts/tracker-regression/TrackerRegression.csproj -p:AssemblyDirectory=C:/build/published -- C:/fixtures/master_vault
```

Without arguments, DLLs are read from `android/Generated` and fixtures from the existing local `work/noadex-rollout/NoaDex-1.1.1-Windows-x64/data/master_vault`. No dependencies are upgraded or downloaded by this project. The DLLs and private fixture directory are not committed.

The test compiles the shared Engine source, exercises fresh/cached exports, then parses the exported bytes and verifies origin, format, shiny state, tracker, and legality. Nonzero exit status indicates a failed check. Scope and the latest observed results are recorded in `docs/home-tracker-routing.md`.
