# Remaining raw Game protobuf work

[Legacy dispatch](../Jondo.Unity.Server/Network/GameNodeProxy.cs#L178-L212) has **four explicit aliases**:
one calls a handler and three have empty branches. This inventory also covers raw Game packets produced
outside dispatch. It excludes the diagnostic `Silenced` list, test harnesses and unused packet builders.
Remove a task when its last live path is verified.

Aliases and tags below use [3.6.10.10](../Jondo.Unity.Protocol.Game.Wire/Mappings/game-3.6.10.10.json)
(also 3.6.10.11). Client RVAs are from `jondo-11-08-2026` only. Check both modern profiles independently:

| Profile | What to check |
| --- | --- |
| [3.8.1.2](../Jondo.Unity.Protocol.Game.Wire/Profiles/3.8.1.2/game.json) | [DispatchPacketAsync](../Jondo.Unity.Server/Network/GameNodeProxy.cs#L278-L316) stops after typed dispatch. There is no raw dictionary; raw pushes reached through other routes still use legacy bytes. |
| [3.8.2.5](../Jondo.Unity.Protocol.Game.Wire/Profiles/3.8.2.5/game.json) | [RawMessages](../Jondo.Unity.Protocol.Game.Wire/RawMessages.cs) translates unclaimed requests and raw replies. The [dictionary](../Jondo.Unity.Protocol.Game.Wire/Profiles/3.8.2.5/raw.json) covers all four remaining request aliases. It drops unknown fields. |

For each migration, exercise the production dispatcher with the selected codec, including refusals and
empty inputs. Check populated fields against independent bytes or client evidence, following the
[omission policy](populated-unmapped-fields.md#after-selection-omission-policy). Verify recipients and
send order. Responses echo the signed request UID, including zero and negative values; events have no UID.
Check that neither success nor refusal falls through to the raw router.

## Legacy requests

Only `kon` has a semantic request binding on all three profiles. `mdm jlh jii` lack bindings on all three.
Output aliases describe current server behavior where the client contract is still in question.

### Social and staff

All 20 requests now go through [SocialDispatch](../Jondo.Unity.Server/Network/SocialDispatch.cs).
They are excluded from the legacy counts above. See [delivery rules](protocol-targets.md#social-and-staff).

- [ ] Verify [recipient-side whispers](../Jondo.Unity.Server/Handlers/PrivateMessageHandler.cs) independently. Only the sender's `ChatPrivateCopyMessageEvent` (`kth`) is confirmed. Jondo still delivers a typed copy with reversed identity to the recipient.

### Guilds and halls

[GuildDispatch](../Jondo.Unity.Server/Network/GuildDispatch.cs) handles all 44 former legacy operations
and the six earlier typed requests. See [delivery rules and evidence](protocol-targets.md#guilds-and-halls).
The silent close/tab aliases are tracked separately below, as are the raid operations.

- [ ] Confirm peer card replacement after reroll and application paging with live clients. The server
  sends a fresh `GuildMissionUpdatedEvent` to peers and leaves unverified `jmf` tags 1 and 2 unset.
- [ ] Verify native batch contributions before accepting counts above one. The client copies the count
  at `0x516f1d0`; Jondo accepts one or the historical empty request and refuses others before charging.

### Alliances, conquest and recycling

[AllianceDispatch](../Jondo.Unity.Server/Network/AllianceDispatch.cs) handles 44 requests on all three profiles,
including the silent fight-list and pot closes. [TaxCollectorDispatch](../Jondo.Unity.Server/Network/TaxCollectorDispatch.cs)
handles [collector interaction, equipment and presets](protocol-targets.md#tax-collectors). Both recycling benches
use the typed exchange routes. See [delivery rules and wire evidence](protocol-targets.md#alliance-conquest-and-recycling-bindings).

- [ ] Confirm in the native client that the defence tab renders both entity names and looks, permits joining
  the displayed fight and stops its countdown after placement. The session tests exercise the emitted key,
  replacement and departure; they cannot establish what the UI draws.

### Guild raids

[GuildRaidDispatch](../Jondo.Unity.Server/Network/GuildRaidDispatch.cs) handles all 24 operations.
See [delivery rules and evidence](protocol-targets.md#guild-raids).

- [ ] Check the weekly rewards screen refresh after claiming.

### Calendar

- [ ] Convert the [calendar week request](../Jondo.Unity.Server/Handlers/CalendarHandler.cs) `mdm`, previously missing from the count.

### Empty legacy branches

- [ ] Explicitly consume or retire the status-share request `kon` and guild close/tab `jlh jii`. Verify that they produce no extra replies; the mapped `Share` value is currently ignored.

## Raw writers outside legacy dispatch

The 18 audited server events now use the recipient's Game codec. [Weight changes](../Jondo.Unity.Server/Network/GameSession.cs)
trigger restriction updates after delivery, and [invisible quest items](../Jondo.Unity.Server/Managers/InvisibleItems.cs)
are filtered before encoding. Simulated and headless clients use [ClientGameProtocol](../Jondo.Unity.Server/Bots/ClientGameProtocol.cs)
for automated Game traffic. [Headless test routes](../Jondo.Unity.Server/Network/ControlApiHeadless.cs)
retain explicit raw injection and original payload inspection.

## Client captures still needed

- [ ] **Fight resume:** Compare the player's challenge targets and private spell modifiers before disconnecting and after [reconnecting mid-fight](../Jondo.Unity.Server/Handlers/FightHandler.cs#L2827). Verify whether either needs explicit replay. Neither gap is confirmed.

- [ ] **Ankla:** on **each** of 3.8.1.2 and 3.8.2.5, record the displayed offer, a non-first selection and a separate cancellation. Match selection and option IDs to the destination, observe arrival before consumption, and verify cancel keeps both map and item. [TravelItemAreaTests](../Jondo.Unity.Tests/World/TravelItemTests.cs#L255-L305) injects the pending choice and replies; it cannot establish what the client displayed or sent.
