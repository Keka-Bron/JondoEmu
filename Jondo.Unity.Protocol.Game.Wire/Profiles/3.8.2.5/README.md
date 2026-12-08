# Client 3.8.2.5: selection-screen bootstrap

This is an experimental, build-time profile. It is not a full playable-client migration.
Build it separately from the default deployment:

```powershell
dotnet build Jondo.Unity.Server -p:JondoProtocolTarget=3.8.2.5
```

Outputs are isolated below `host-artifacts/` with `.protocol-3.8.2.5` project names.
The source checkout's deployed server, default client and player databases are not replaced.

## Supported scope

The Connection profile binds all 37 messages and eight domain enums. Selection,
redirect, correlation IDs and authentication failures use the reviewed release schema.
`IdentificationError.BanEndDate` preserves absent versus present-empty strings.

The Game profile binds the release envelope, ticket identification, ticket acceptance,
session-ready acknowledgement, and the selection-screen character projection. That
projection carries actual account/server-owned IDs, names, levels, breeds, genders
and recursive looks. It deliberately has separate semantic models from the world,
party and social character unions; unsupported character contexts fail conversion.

The production welcome path sends ticket acceptance, the selection list and session
readiness. Queue, gift, capability/settings, creation/deletion, world entry and combat
traffic are not yet migrated. Automatic fight resumption is disabled on this target;
existing saved fights are not abandoned by opening selection. The target does not
yet decode the request used to enter the world.

No live-client validation has been performed. The stock Windows client still needs
its redirect/mod integration reviewed and built against its own generated assemblies.
Do not install the 3.6 client DLLs into it as a claimed compatible set.

## Reviewed native evidence

Inputs came from client `3.8.2.5`, build `2026-12-08T14:51:35+00:00`, Unity
`6000.3.16f1`, with Cpp2IL `2022.1.0-pre-release.21`. Schemas were reconstructed
from its dumped protocol DLLs. Real oneofs were recovered from case enums,
discriminant properties and backing fields; scalar presence from presence accessors.
Unbound fields remain declared and raw-only.

| Native location | Binding established |
|---|---|
| `haq.Encode`, `haq.bnmt` | `hfn`: response tag 1, request tag 2, event tag 3; request/response UID tag 1, Any tag 2; event Any tag 1 |
| `erw.ymm` | Ticket request `ksq`: language `gcyu` tag 1; ticket `gcyw` tag 3; repeated bool tag 2 remains raw-only |
| `eqp.Enable`, `eqp.xsz`, `eqp.xtb`, `ggj.bkpi` | Ticket acknowledgement `ksr` and session-ready event `ktd`; UI notification after acceptance |
| `esi.yoj`, `esi.yol`, `esj.ypn`, `esj.ypp` | Selection list `kyd` and its `loi -> log -> loe -> lob` basic-character path |
| `esj.ypp`, `BasicCharacterWrapper` constructor | ID, name, optional level, appearance, breed and gender used by the selection screen |
| `ys.rxd`, `Core.Rendering.Look.EntityLook` | `lrq` appearance arrays and recursive `lrx` sub-entities; binding index tag 1 and raw category tag 2 |

For `lrq`, skins are tag 1, indexed colors tag 3, bones tag 4, sub-entities tag 5,
scales tag 6 and look type tag 7. The native reader passes each tag-1 value to its
`Int16` skin adder, while each tag-3 value is split into its high-byte color index
and low 24-bit RGB color. These paths are verified separately in the release tests.

The original dumps, full audit and ISIL evidence remain outside the repository in
`extractions/client-3.8.2.5/audit-3.8.1.2-to-3.8.2.5/` beside this checkout. Checked-in
schemas and mappings are self-contained and do not require those local files to build.
CLR metadata alone does not distinguish every native numeric encoding or packed option;
live captures and client-side validation remain necessary before broad compatibility claims.

## Verification

```powershell
dotnet test Jondo.Unity.Protocol.Connection.Tests -p:JondoProtocolTarget=3.8.2.5
dotnet test Jondo.Unity.Protocol.Game.Tests -p:JondoProtocolTarget=3.8.2.5 --filter "FullyQualifiedName~Release3825ProtocolTests|FullyQualifiedName~EnvelopeGeneratorTests|FullyQualifiedName~ShortcutStorageTests"
dotnet test Jondo.Unity.Server.Tests -p:JondoProtocolTarget=3.8.2.5 --filter "FullyQualifiedName~ConnectionTests|FullyQualifiedName~Release3825SelectionTests"
```

These tests exercise independent protobuf bytes, strict kind/presence handling, the
shared envelope generator, persisted shortcut compatibility, connection transport
and account/server isolation of the production selection bootstrap. Tests for older
wire aliases are not release-client fixtures. Publishing still uses the existing
test gate; this bootstrap is intended for development builds.
