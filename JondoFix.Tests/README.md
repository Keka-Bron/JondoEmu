# Bellaphone rendering regressions

Run the production `BellauraRefresh.cs` against small stand-ins for Unity, Harmony
and the native client. No installed game, database or credentials are required:

```sh
dotnet run --project JondoFix.Tests/JondoFix.Tests.csproj -c Release
```

The 16 scenarios cover stationary shape changes using replacement snapshots,
replacement buff IDs, coalescing, reverted changes, natural redraws, independent
casters, removed halos, scene resets and their scope, unrelated classes, status
and base-shape changes, unchanged snapshots, invalid native contexts, the 64-context
limit, empty buff IDs and turning local mode off.

These stand-ins do not exercise IL2CPP marshalling. After building the December
mod against an installed client, also inspect the **actual compiled assemblies**:

```powershell
pwsh -NoProfile -File JondoFix.Tests/Verify-NativeBindings.ps1 `
  -DofusClientDirectory 'D:\Dofus-3.8.2.5'
```

Pass `-ModDll` to inspect another compiled JondoFix DLL. The check verifies the
native list reader's signature, requires the production binding to call `wip`
without a native by-ref output, and checks the list count guard. It rejects the
withdrawn `win(..., out EntityHaloInfo)` binding: this client's generated wrapper
reserves an IntPtr temporary for a larger native value-type output.

The player's successful native replay is recorded in
[the December playtest status](../docs/3.8.2.5-playtest.md). Neither these stand-ins
nor the assembly check replace tests of drawing, expiration, death, combat
reconnection or overlapping sources in the real client.
