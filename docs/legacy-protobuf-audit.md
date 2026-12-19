# Remaining raw Game protobuf work

At `3139a886`, [legacy dispatch](../Jondo.Unity.Server/Network/GameNodeProxy.cs#L177-L614) has **154 explicit aliases**:
146 call handlers and eight have empty branches. This inventory also covers raw Game packets produced
outside dispatch. It excludes the diagnostic `Silenced` list, test harnesses and unused packet builders.
Remove a task when its last live path is verified.

Aliases and tags below use [3.6.10.10](../Jondo.Unity.Protocol.Game.Wire/Mappings/game-3.6.10.10.json)
(also 3.6.10.11). Client RVAs are from `jondo-11-08-2026` only. Check both modern profiles independently:

| Profile | What to check |
| --- | --- |
| [3.8.1.2](../Jondo.Unity.Protocol.Game.Wire/Profiles/3.8.1.2/game.json) | [DispatchPacketAsync](../Jondo.Unity.Server/Network/GameNodeProxy.cs#L655-L671) stops after typed dispatch. There is no raw dictionary; raw pushes reached through other routes still use legacy bytes. |
| [3.8.2.5](../Jondo.Unity.Protocol.Game.Wire/Profiles/3.8.2.5/game.json) | [RawMessages](../Jondo.Unity.Protocol.Game.Wire/RawMessages.cs) translates unclaimed requests and raw replies. The [dictionary](../Jondo.Unity.Protocol.Game.Wire/Profiles/3.8.2.5/raw.json) covers 153 of the 154 request aliases, missing `hzq`. It drops unknown fields. |

For each migration, exercise the production dispatcher with the selected codec, including refusals and
empty inputs. Check populated fields against independent bytes or client evidence, following the
[omission policy](populated-unmapped-fields.md#after-selection-omission-policy). Verify recipients and
send order. Responses echo the signed request UID, including zero and negative values; events have no UID.
Check that neither success nor refusal falls through to the raw router.

## Legacy requests

**Bold request aliases** have semantic request bindings on all three profiles (27 of 154). They still
need typed dispatch, and some bindings lack fields. Other request aliases need identification and binding.
Output aliases describe current server behavior where the client contract is still in question.

### Social and staff

- [ ] [Contacts](../Jondo.Unity.Server/Handlers/FriendsHandler.cs): blocked list `kny`, add **`koq`**, remove `kog`, block/unblock `kok kqd`, ignore/unignore `kpa kpl`, connection warnings **`koe`**. Preserve account tags, success/refusal cases and login notices only to opted-in mutual friends. Replace the `kny` fallback fixture in [GameNodeDispatchTests](../Jondo.Unity.Tests/Sessions/GameNodeDispatchTests.cs#L21-L44) when migrating it.
- [ ] [Whispers](../Jondo.Unity.Server/Handlers/PrivateMessageHandler.cs): **`ktb`** binds name and account-tag targets plus links; the raw reader uses only text and name. Verify recipient traffic independently: the server reuses the sender's `kth` copy with reversed identity. Bind `ktl` reason tag 1 (client use at `0x5dffc70`); `ChatErrorEvent` is type-only. Test mute, self, offline, block/ignore and private mode.
- [ ] [Player cards](../Jondo.Unity.Server/Handlers/PlayerCardHandler.cs): `kxh lag kxs kye`. Resolve why `lad` is a response only for positive UIDs and a push otherwise. Check both card entry points, `kzl` tab cases, displayed jobs and private `kxr` background updates.
- [ ] [Whois](../Jondo.Unity.Server/Handlers/WhoisHandler.cs) `lqw`: keep date `lqq` before identity `lqe`.
- [ ] [Entity ping](../Jondo.Unity.Server/Handlers/EntityPingHandler.cs) `ijg`: send `ijq` then `ijf` to the sender and same-map party members only.
- [ ] [Alignment](../Jondo.Unity.Server/Handlers/AlignmentHandler.cs) **`hnu`**: empty means off. Test denied changes and the sheet refresh. Convert side-change rank `hod`, kamas and notices, including [war settlement](../Jondo.Unity.Server/Handlers/AlignmentWar.cs) and [mod notices](../Jondo.Unity.Server/Mods/AlignmentWorld.cs).
- [ ] [Emotes](../Jondo.Unity.Server/Handlers/EmoteHandler.cs) **`khl`**, `hov hor`: preserve automatic play, throttling and empty mood clears. Replace [raw sends](../Jondo.Unity.Server/Managers/Emotes.cs#L105-L142) for map play `khh`, map/fight smiley `hoc` and private mood `hns`.
- [ ] [Staff console](../Jondo.Unity.Server/Handlers/StaffConsoleHandler.cs) `mfb`: verify the line and flag, role checks and private output. The server answers twice with the same UID. Check the envelope for printed text `mez` (`0x4b56900`) separately from completion `mew` (`0x4b584f0`, request context). December `mio` translates text and kind only, dropping the echoed line. Test denial, help, unknown command and success without timeout.

### Guilds and halls

- [ ] [Founding and membership](../Jondo.Unity.Server/Handlers/GuildHandler.cs): **`jjg jhn jiz`**, `jhv jhz jho jjn`. Convert creation results, potion changes, direct join, leave/expulsion, invitations (`jiq` is `GuildInvitedEvent`) and answers. Include join/leave notifications, emote changes and member deltas for other sessions.
- [ ] [Window and directory](../Jondo.Unity.Server/Handlers/GuildHandler.cs#L474-L549): `jlk jml jhp jfv jfw jjm`, **`jcc jiy`**. Preserve chest tabs `ivl`, the profile tab `jci`, card reply `jie` and empty replies `jfs jfr`. Only a set `jml` flag requests a roster. Test the opening sequence separately from closing.
- [ ] [Applications](../Jondo.Unity.Server/Handlers/GuildHandler.cs#L1689-L1839): `jlx jlt jlv jlw jmo jlu`. Separate the applicant's pending entry, withdrawal and decision from reviewers' lists and updates.
- [ ] [Ranks and administration](../Jondo.Unity.Server/Handlers/GuildHandler.cs): `jcs jct jck jcv jcn jcu jgv jjd jik jjj jim`. Check rank ordering, rights, assignment, notices, notes and logs. Convert raw member updates `jgz`, including the byte array passed to [GuildPresenceService](../Jondo.Unity.Server/Network/GuildPresenceService.cs).
- [ ] **Connection warning polarity:** [dispatch](../Jondo.Unity.Server/Network/GameNodeProxy.cs#L416-L419) enables **`jha`** and disables **`jhf`**; bindings call them Stop and Start respectively. Verify actual toggle traffic. [GuildWindowTests](../Jondo.Unity.Tests/World/GuildWindowTests.cs#L409-L428) calls the boolean setter directly; [dispatch tests](../Jondo.Unity.Tests/Sessions/GameNodeDispatchTests.cs#L29-L43) use Start as unhandled. Replace both assumptions with packet-level checks.
- [ ] [Week, tiers, preferences and rewards](../Jondo.Unity.Server/Handlers/GuildHandler.cs#L557-L801): `jfp`, **`jet`**, `jey jgr jgg jga jfy`. Preserve present-empty `jgs` preferences and distinct category and rank lists. Resolve `jex` as both a save reply and a [per-member week update](../Jondo.Unity.Server/Handlers/GuildMissionWatcher.cs#L308-L325); preserve each member's token count.
- [ ] [Missions](../Jondo.Unity.Server/Handlers/GuildHandler.cs#L809-L892): `jeu jej jeq`. Distinguish the `jed` reroll reply from notifications to others. Convert [watcher](../Jondo.Unity.Server/Handlers/GuildMissionWatcher.cs) progress, reward notices and weight changes.
- [ ] [Shop, oracles and contributions](../Jondo.Unity.Server/Handlers/GuildHandler.cs#L1530-L1668): `jki jkw jky`, **`jlb`**. Reconcile `ContributionCount` with the fixed single contribution and the bot's empty request. Verify prices, balances and guild versus contributor updates.
- [ ] [Hall and theme](../Jondo.Unity.Server/Handlers/GuildHallHandler.cs) `jjz jjw`: distinguish guild-wide `jjv` from theme and staging `jqf hpm` for members in the hall.

### Alliances, conquest and recycling

- [ ] [Founding and membership](../Jondo.Unity.Server/Handlers/AllianceHandler.cs): **`mdk`**, `mcg mcz mcy mac mcc mcf mbr mbu`. Cover potion and combined edits, sheet, invitations, expulsion and leave. Replace raw membership, emblem, emote and member changes outside the entry snapshot.
- [ ] [Applications and recruitment](../Jondo.Unity.Server/Handlers/AllianceHandler.cs): `mah mai mae mau maf mas lzy mck mba mde`. Keep manager notifications separate from applicant results. Check the empty directory-open event, page counts, recruitment settings and card views.
- [ ] [Ranks, rights and notices](../Jondo.Unity.Server/Handlers/AllianceHandler.cs#L571-L912): `mbg mbj mbd mbk mbn mbl mbo mcs mdg`. Migrate inputs, member changes and refusal packets `mdf mco`; test lower-rank restrictions.
- [ ] Route [connection warnings and AvA](../Jondo.Unity.Server/Handlers/AllianceHandler.cs#L1330-L1366) `mdj mda mes` per character, including refusal inside a war zone.
- [ ] [Tax collector interaction](../Jondo.Unity.Server/Handlers/TaxCollectorHandler.cs): **`hkc kbu`**. Check target context versus collector UID, collection with and without loot, placement, dialogue, attack, removal and owner/absence notices. Include alliance broadcasts during fight settlement.
- [ ] [Collector equipment](../Jondo.Unity.Server/Handlers/TaxCollectorEquipmentHandler.cs): `hkt ker hle hjx hke hjy hko hli hkw`. Bind consultation, editing, spells and presets. Trace slot and bag changes through exchange moves, including stack counts, weight and other viewers.
- [ ] [Alliance defence](../Jondo.Unity.Server/Handlers/AllianceFights.cs): **`meq mer mea med`**. Replace raw list `mdu` and member broadcasts `meh mdx met meu mdv`. Verify fight key, phase, team, swap target and the defended entity's look and name. [FightLine](../Jondo.Unity.Server/Network/TaxCollectorProtocol.cs#L474-L548) writes defenders first at tag 1; [SocialFight](../Jondo.Unity.Protocol.Game.Wire/Mappings/game-3.6.10.10.json#L9392-L9399) calls tag 1 `Attackers`. The default client puts tag 1 in the second list (`0x497ac10`), where `0x514c980` checks for the collector. Resolve the labels with asymmetric teams and verify that the displayed defence can be joined.
- [ ] [Prisms](../Jondo.Unity.Server/Handlers/PrismHandler.cs): **`iez ifd`**, `iey`. Route attack, destination lookup and crystal opening. Convert dialogue, crystal moves, incremental owner/outsider updates and destruction.
- [ ] [Conquest](../Jondo.Unity.Server/Handlers/ConquestHandler.cs) `kug`: cover release and return, role-item notices, alliance announcements and `mdz` to fighters.
- [ ] [Nugget pot](../Jondo.Unity.Server/Handlers/RecycleHandler.cs#L305-L366): `mdw`, **`meb`**. The distribution record is empty; bind the used tag 1 list (`0x527bef0`), including `meg` character ID and quantity (tags 2/3). Test view/distribute rights, rejected totals and failed deposits. Verify `mec` goes to the requester and bank notices to online recipients.
- [ ] [Recycling](../Jondo.Unity.Server/Handlers/RecycleHandler.cs#L132-L266): bind collector `kga` preloaded inventory and owned/unowned subareas (tags 1/4/6, all used at `0x4e06c20`). The two shares alone lose these lists. Convert `kfb kex kfs` slot changes, `kgh` split and notices for both benches, including [workshop callbacks](../Jondo.Unity.Server/Handlers/WorkshopHandler.cs#L262-L322). Extend [raw fixtures](../Jondo.Unity.Tests/Economy/RecyclingTests.cs) to exercise dispatch.

### Guild raids

- [ ] [Board and staging](../Jondo.Unity.Server/Handlers/GuildRaidHandler.cs#L68-L265): `hzc idm hzi hym hxu hzk hyb ida ibr hzd` and [group move](../Jondo.Unity.Server/Handlers/GuildRaidHandler.cs#L608-L614) `hyt`. Check UUIDs, captain and exclusion targets, purchase balance, prompts, refusal and timeout. Note edits, unblock and group moves update the board without a direct reply.
- [ ] [Running raids](../Jondo.Unity.Server/Handlers/GuildRaidHandler.cs#L340-L436): `iaz hvw icm ibz ibf iaj`. Check viewer authorization, finish/restart, leave, captain changes and watcher events. Stop `hvw` removes the listener without replying.
- [ ] [Player raids and claims](../Jondo.Unity.Server/Handlers/GuildRaidHandler.cs#L456-L480): `hvx icn ibw`. Verify `hxm` as a query response versus a push [at completion](../Jondo.Unity.Server/Handlers/GuildRaidHandler.cs#L365-L375) and after successful `hyj`. The player-list stop `icn` currently returns without action or reply. Verify whether updates should stop.
- [ ] [Invitations](../Jondo.Unity.Server/Handlers/GuildRaidHandler.cs#L483-L515): `hwg iag`. Keep `ibc` and `hzb` correlated to their respective senders and `ibo` private to the invitee.
- [ ] [Raid ladder](../Jondo.Unity.Server/Handlers/GuildRaidHandler.cs#L517-L530): `hzq ibl`. Identify the missing December ladder-open request; verify `hwu` and the empty stop **response** `hwb`.

### Empty legacy branches

- [ ] Explicitly consume or retire the [spouse and status-share requests](../Jondo.Unity.Server/Network/GameNodeProxy.cs#L230-L238) `hom`, **`kon`**, and guild close/tab `jlh jii`. Verify that they produce no extra replies; the mapped `Share` value is currently ignored.
- [ ] Preserve the current silence for pot close **`mdt`**, collector editor close `hkl`, fight-list close **`mdy`** and alliance application listening `mab`. Check subscriptions separately from replies: closing the fight list currently leaves member broadcasts enabled.

## Raw writers outside legacy dispatch

All 18 server event types below now have semantic bindings for the fields these writers use on all
three profiles. The remaining work is to convert the live paths and verify their behavior.

- [ ] **Item feedback:** replace `lqn` in [item use](../Jondo.Unity.Server/Handlers/ItemUseHandler.cs), equipment, use on another character, bonuses, mutations, spell items, scrolls, recovery and XP. Convert `ktz` regeneration starts in [recovery](../Jondo.Unity.Server/Handlers/RecoveryItemHandler.cs), scroll and XP paths. Preserve refusal versus success and ordering relative to consumption.
- [ ] **Alterations and weight:** convert [alteration](../Jondo.Unity.Server/Handlers/AlterationHandler.cs) `lzs` to `AlterationAddedEvent`, plus `lzo` expiration, `ium` removal and loss notices. Send [overload](../Jondo.Unity.Server/Handlers/OverloadRestriction.cs) `kur` as `CharacterRestrictionsEvent` with the full restriction list; test both crossing directions after weight changes and before walking.
- [ ] **NPCs and quests:** convert [NPC](../Jondo.Unity.Server/Handlers/NpcHandler.cs) actor removal `kmu`, [barter open](../Jondo.Unity.Server/Handlers/NpcBarterHandler.cs) `kbn`, kamas `ivf` and notices `lqn`. Include [quest rewards](../Jondo.Unity.Server/Managers/Quests.cs), [wanted turn-ins](../Jondo.Unity.Server/Handlers/WantedHandler.cs) and [mod transfers](../Jondo.Unity.Server/Mods/CharacterWorld.Quests.cs) with separate giver/receiver inventory changes.
- [ ] **Map transitions:** [TeleportAsync](../Jondo.Unity.Server/Handlers/WorldMoveHandler.cs#L442-L510) still sends `jsd jru lqu` for NPC travel and conquest release. Preserve previous-map departure and destination ordering. Convert refusal notices from [jail](../Jondo.Unity.Server/Managers/Jail.cs) and [raid access](../Jondo.Unity.Server/Managers/GuildRaidManager.cs).
- [ ] **Interactions:** convert [time explosives](../Jondo.Unity.Server/Handlers/TimeExplosivesHandler.cs#L140-L149) `iwm` with viewer-specific skills and [season staging](../Jondo.Unity.Server/Handlers/OsavoraSeasonHandler.cs) `hpm` for affected players outside fights.
- [ ] **Housing:** replace [house](../Jondo.Unity.Server/Handlers/HouseHandler.cs) sale, displaced storage, eviction and chest-payment notices, including the [storage send helper](../Jondo.Unity.Server/Handlers/StorageHandler.cs#L305-L308).
- [ ] **Lottery refusal:** convert [both refusal paths](../Jondo.Unity.Server/Handlers/LotteryHandler.cs) to `HavenBagLotteryResultEvent` with `HavenBagDailyLotteryAlreadyUsed` and no prize. Check [already-used](../Jondo.Unity.Tests/World/ServerSettingsTests.cs#L95) separately from the generic error and prize-only success.
- [ ] **Fight callbacks:** convert [soul stone grants](../Jondo.Unity.Server/Handlers/SoulCaptureHandler.cs) and notices, [capture net](../Jondo.Unity.Server/Managers/RideCapture.cs) deletion versus quantity, and [quest win/sacrifice text](../Jondo.Unity.Server/Handlers/FightHandler.cs#L14365-L14369). Check only the affected player's inventory changes.
- [ ] **Operator actions:** send [grant weight](../Jondo.Unity.Server/Network/ControlApi.cs#L321-L325) and [restart notices](../Jondo.Unity.Server/ServerRestart.cs) through each recipient's codec.
- [ ] **Simulated clients:** replace [hard-coded Game envelopes and raw reads](../Jondo.Unity.Server/Bots/SimulatedPlayer.cs#L402-L438) for login, selection, map sync, movement, fights, arena/duels, gear, trade, crafting, quest actions, guardian dialogue and social/war actions. Use `kti` and `ktm` for [incoming chat and greetings](../Jondo.Unity.Server/Bots/SimulatedPlayer.Social.cs#L118-L188): `kqp` is queue status and `kqn` is absent from the schema. Convert the [kamas update](../Jondo.Unity.Server/Bots/SimulatedPlayer.Gear.cs#L480-L481). Keep deliberate raw packet injection separate from automated actions.

## Client captures still needed

- [ ] **Ankla:** on **each** of 3.8.1.2 and 3.8.2.5, record the displayed offer, a non-first selection and a separate cancellation. Match selection and option IDs to the destination, observe arrival before consumption, and verify cancel keeps both map and item. [TravelItemAreaTests](../Jondo.Unity.Tests/World/TravelItemTests.cs#L255-L305) injects the pending choice and replies; it cannot establish what the client displayed or sent.
