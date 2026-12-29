# Remaining raw Game protobuf work

[Legacy dispatch](../Jondo.Unity.Server/Network/GameNodeProxy.cs#L177-L341) has **61 explicit aliases**:
53 call handlers and eight have empty branches. This inventory also covers raw Game packets produced
outside dispatch. It excludes the diagnostic `Silenced` list, test harnesses and unused packet builders.
Remove a task when its last live path is verified.

Aliases and tags below use [3.6.10.10](../Jondo.Unity.Protocol.Game.Wire/Mappings/game-3.6.10.10.json)
(also 3.6.10.11). Client RVAs are from `jondo-11-08-2026` only. Check both modern profiles independently:

| Profile | What to check |
| --- | --- |
| [3.8.1.2](../Jondo.Unity.Protocol.Game.Wire/Profiles/3.8.1.2/game.json) | [DispatchPacketAsync](../Jondo.Unity.Server/Network/GameNodeProxy.cs#L411-L445) stops after typed dispatch. There is no raw dictionary; raw pushes reached through other routes still use legacy bytes. |
| [3.8.2.5](../Jondo.Unity.Protocol.Game.Wire/Profiles/3.8.2.5/game.json) | [RawMessages](../Jondo.Unity.Protocol.Game.Wire/RawMessages.cs) translates unclaimed requests and raw replies. The [dictionary](../Jondo.Unity.Protocol.Game.Wire/Profiles/3.8.2.5/raw.json) covers all 61 request aliases. It drops unknown fields. |

For each migration, exercise the production dispatcher with the selected codec, including refusals and
empty inputs. Check populated fields against independent bytes or client evidence, following the
[omission policy](populated-unmapped-fields.md#after-selection-omission-policy). Verify recipients and
send order. Responses echo the signed request UID, including zero and negative values; events have no UID.
Check that neither success nor refusal falls through to the raw router.

## Legacy requests

**57 of 61** aliases have semantic request bindings on all three profiles. They still need typed
dispatch, and some bindings lack fields. `hom` lacks a November binding; `mdm jlh jii` lack bindings on all three.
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

All 52 active requests below and the four related silent branches have bindings on all three profiles.
See [wire coverage](protocol-targets.md#alliance-conquest-and-recycling-bindings) for the team labels,
distribution records and recycling lists. The checkboxes track server migration and gameplay verification.

- [ ] [Founding and membership](../Jondo.Unity.Server/Handlers/AllianceHandler.cs): `mdk mcg mcz mcy mac mcc mcf mbr mbu`. Cover potion and combined edits, sheet, invitations, expulsion and leave. Replace raw membership, emblem, emote and member changes outside the entry snapshot.
- [ ] [Applications and recruitment](../Jondo.Unity.Server/Handlers/AllianceHandler.cs): `mah mai mae mau maf mas lzy mck mba mde`. Keep manager notifications separate from applicant results. `mba`/`mag` are mapped as application request/no information; verify the current directory-open interpretation, page counts, recruitment settings and card views.
- [ ] [Ranks, rights and notices](../Jondo.Unity.Server/Handlers/AllianceHandler.cs#L571-L912): `mbg mbj mbd mbk mbn mbl mbo mcs mdg`. Migrate inputs and member changes. Identify and bind the refusal packets `mdf mco` before replacing their writers; test lower-rank restrictions.
- [ ] Route [connection warnings and AvA](../Jondo.Unity.Server/Handlers/AllianceHandler.cs#L1330-L1366) `mdj mda mes` per character, including refusal inside a war zone.
- [ ] [Tax collector interaction](../Jondo.Unity.Server/Handlers/TaxCollectorHandler.cs): `hkc kbu`. Check target context versus collector UID, collection with and without loot, placement, dialogue, attack, removal and owner/absence notices. Include alliance broadcasts during fight settlement.
- [ ] [Collector equipment](../Jondo.Unity.Server/Handlers/TaxCollectorEquipmentHandler.cs): `hkt ker hle hjx hke hjy hko hli hkw`. Route consultation, editing, spells and presets. `TaxCollectorPreset` (`lfd`) still lacks bindings for characteristics, spells and preset ID. Trace slot and bag changes through exchange moves, including stack counts, weight and other viewers.
- [ ] [Alliance defence](../Jondo.Unity.Server/Handlers/AllianceFights.cs): `meq mer mea med`. Replace raw list `mdu` and member broadcasts `meh mdx met meu mdv`. Verify fight key, phase, team, swap target and the defended entity's look and name. Check that the displayed defence can be joined.
- [ ] [Prisms](../Jondo.Unity.Server/Handlers/PrismHandler.cs): `iez ifd iey`. Route attack, destination lookup and crystal opening. Convert dialogue, crystal moves, incremental owner/outsider updates and destruction.
- [ ] [Conquest](../Jondo.Unity.Server/Handlers/ConquestHandler.cs) `kug`: route release and convert `mdz` to fighters. Check return travel, role-item notices and alliance announcements.
- [ ] [Nugget pot](../Jondo.Unity.Server/Handlers/RecycleHandler.cs#L305-L366): `mdw meb`. Consume `AllianceNuggetsDistributionRequest.Beneficiaries`. Test view/distribute rights, rejected totals and failed deposits. Verify `mec` goes to the requester and bank notices to online recipients.
- [ ] [Recycling](../Jondo.Unity.Server/Handlers/RecycleHandler.cs#L132-L266): use `ExchangeRecycleStartedEvent` for collector `kga` with preloaded inventory and both subarea lists. Convert `kfb kex kfs` slot changes, `kgh` split and notices for both benches, including [workshop callbacks](../Jondo.Unity.Server/Handlers/WorkshopHandler.cs#L262-L322). Extend [raw fixtures](../Jondo.Unity.Tests/Economy/RecyclingTests.cs) to exercise dispatch.

### Guild raids

[GuildRaidDispatch](../Jondo.Unity.Server/Network/GuildRaidDispatch.cs) handles all 24 operations.
See [delivery rules and evidence](protocol-targets.md#guild-raids).

- [ ] Check the weekly rewards screen refresh after claiming.

### Calendar

- [ ] Convert the [calendar week request](../Jondo.Unity.Server/Handlers/CalendarHandler.cs) `mdm`, previously missing from the count.

### Empty legacy branches

- [ ] Explicitly consume or retire the [spouse and status-share requests](../Jondo.Unity.Server/Network/GameNodeProxy.cs#L208-L216) `hom kon`, and guild close/tab `jlh jii`. Verify that they produce no extra replies; the mapped `Share` value is currently ignored.
- [ ] Preserve the current silence for pot close `mdt`, collector preset listener stop `hkl`, fight-list close `mdy` and alliance application listening `mab`. Check subscriptions separately from replies: closing the fight list currently leaves member broadcasts enabled.

## Raw writers outside legacy dispatch

The 18 audited server events now use the recipient's Game codec. [Weight changes](../Jondo.Unity.Server/Network/GameSession.cs)
trigger restriction updates after delivery, and [invisible quest items](../Jondo.Unity.Server/Managers/InvisibleItems.cs)
are filtered before encoding. Simulated and headless clients use [ClientGameProtocol](../Jondo.Unity.Server/Bots/ClientGameProtocol.cs)
for automated Game traffic. [Headless test routes](../Jondo.Unity.Server/Network/ControlApiHeadless.cs)
retain explicit raw injection and original payload inspection.

## Client captures still needed

- [ ] **Fight resume:** Compare the player's challenge targets and private spell modifiers before disconnecting and after [reconnecting mid-fight](../Jondo.Unity.Server/Handlers/FightHandler.cs#L2827). Verify whether either needs explicit replay. Neither gap is confirmed.

- [ ] **Ankla:** on **each** of 3.8.1.2 and 3.8.2.5, record the displayed offer, a non-first selection and a separate cancellation. Match selection and option IDs to the destination, observe arrival before consumption, and verify cancel keeps both map and item. [TravelItemAreaTests](../Jondo.Unity.Tests/World/TravelItemTests.cs#L255-L305) injects the pending choice and replies; it cannot establish what the client displayed or sent.
