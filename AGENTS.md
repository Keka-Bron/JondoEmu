# JondoEmu

## Local Unity server development

For quick iterations, add `-p:EnableSingleFileAnalyzer=false` when invoking
`dotnet build`, `dotnet run` or `dotnet publish` directly for `Jondo.Unity.Server`.
Put it before `--` so the SDK receives it, not the server. For example:

```sh
dotnet build Jondo.Unity.Server -p:EnableSingleFileAnalyzer=false
dotnet run --project Jondo.Unity.Server -p:EnableSingleFileAnalyzer=false -- --headless
```

The Linux `run.sh`, `beta-run.sh` and `december-run.sh` scripts already pass
the flag. Keep the selected [protocol profile](docs/protocol-targets.md) and
its data root unchanged.

This skips expensive single-file compatibility analysis, not single-file
packaging or tests. Omit the flag for final verification, CI and release
publishes. Allow restore and compilation so the checks actually run.
See [running the server](docs/server-desktop.md#running) and the nearest
component's `AGENTS.md` for additional instructions.
