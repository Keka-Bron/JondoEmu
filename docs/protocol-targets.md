# Build-time protocol targets

December's creation model now preserves the optional draconic lineage (`llk.gfop`, tag 2).
Native proof: `CharacterCreation.m_lineageId` passes through `dgb`/`dgg` offset 48,
then `ers.hlt`/`gtw` calls `llk.ctlw` (RVA `0x87D7B0`). Raw tag 3 remains unprojected.
The legacy and November profiles explicitly omit the new nullable semantic member.
`AssetImport` also retains `breedlineages`: the dragon is a sub-entity on hook 15,
index 0, bones 9894, with the selected lineage's skin and indexed color. Creation
stores this choice in `CharacterLineages`; existing characters without a choice
use the first catalogue lineage. December's `kwe` snapshot supplies the six lineages
after character selection and before loading-complete. The native spell window's
`lzi` request changes the persisted selection outside fights and refreshes the owner's
appearance and map audience. Native consumers `eud.zsa`/`lxp` and `gl.ncy` confirm
the snapshot's selected ID, experience, optional bonus and level; `ggx.bksn` confirms
the selection request. Lineage experience is not yet tracked: these older saves
receive level one and zero experience independently of character level.
Level administration sends typed level-up and weight events.
Dungeon ordering prefers explicitly authored post-boss content before name heuristics,
so December indoor maps without corridor destinations cannot move Kardorim to room 4.
The asset importer now includes lineage spells and recursive spell dependencies,
while keeping only the base/variant pairs in the spell bar catalogue. See
[the client playtest and remaining Bellaphone limitations](3.8.2.5-playtest.md).

The default server build uses the Game `3.6.10.10` and Connection `3.6.10.11`
profiles. To build against the `3.8.1.2` beta protocol, run:

```sh
dotnet build Jondo.Unity.Server -p:JondoProtocolTarget=3.8.1.2
```

This is one MSBuild property for both wire projects. It selects checked-in
schema and binding pairs and defines `JONDO_PROTOCOL_3_8_1_2` for the few C# paths
and model shapes that differ. Each binary contains only the selected active
protocol. `GameCodec.JondoVersion` reports the compiled profile. The beta build uses
`host-artifacts` by default and suffixes its project directories with
`.protocol-3.8.1.2`, so it can share an `--artifacts-path` with the default build.

**Outbound porting rule:** Run the same gameplay handler and send its output on both targets.
Use the selected codec when a message is mapped; otherwise let the existing writer send its
packet on beta as well. An unported writer or incomplete field mapping is not a reason to
disable an interaction. Gate only the specific message or field for a confirmed protocol change,
such as beta's client-side zaap pricing.

Incoming aliases identify different requests between builds. The beta server skips requests
without a typed handler rather than routing their aliases to default-client handlers. The
November profile has no binding for the tag-storage and configuration events,
so the typed entry sequence omits them. The 3.8 clients keep the inventory's sorting boxes to themselves,
as filters by item type in the character's options (`FilteredBoxInfo`), and ask the server nothing about them. The
sub-entity binding point category is projected as an integer wire value;
the named category stays unset until a target value table is reviewed.
Both targets use the same typed SQLite rows for general shortcuts.

To run against the corresponding client catalogues, see [November beta assets](beta-assets.md).

## December client: 3.8.2.5

```sh
dotnet build Jondo.Unity.Server -p:JondoProtocolTarget=3.8.2.5
dotnet msbuild Jondo.Unity.Server/Jondo.Unity.Server.csproj -t:RunTestsBeforePublish -p:JondoProtocolTarget=3.8.2.5
```

The December profile selects both wire projects for client **3.8.2.5**. Remap calls this build
`08-12-2026`. Its `GameAssembly.so` and `global-metadata.dat` match the corresponding entries in
the [Linux 3.8.2.5 release manifest](https://cytrus.cdn.ankama.com/dofus/releases/dofus3/linux/6.0_3.8.2.5.manifest)
(SHA-1 `7ca078399a2c6ab7cce97e031264eebdfe491451` and `e85abbd728fc74ba344f04bf356be8a5af549cf0`).
Builds use the checked-in `Profiles/3.8.2.5/` inputs and have their own artifact directories.
To stage assets from an installed December client, run once from the repository root with Python 3.11+:

```sh
mkdir -p host-artifacts/december-data
python3 -m venv host-artifacts/asset-venv
host-artifacts/asset-venv/bin/python -m pip install -r AssetImport/requirements.txt
host-artifacts/asset-venv/bin/python AssetImport/import-beta.py --profile 3.8.2.5 --client ../client/08-12-2026
```

The importer checks the client version, build date, map coverage and SQLite integrity. It stages
December maps, items, sets, recipes, monsters, spells, quests, achievements, character appearances and Spanish
translations on the shipped world seed; see [what it covers](beta-assets.md#coverage).
The report is `host-artifacts/december-data/3.8.2.5/december-assets.json`. To refresh without replacing
existing saves, stage to a new `--output` directory and set `JONDO_EMULATOR_ROOT` to that directory.

Start the server with `./Jondo.Unity.Server/december-run.sh --headless`. It uses the staged root
`host-artifacts/december-data/3.8.2.5` by default, publishes to `host-artifacts/december-server/3.8.2.5`,
and forwards its arguments to the server. It honors `JONDO_CLIENT_EXECUTABLE` and otherwise picks up
`../client/08-12-2026/Dofus.x64` if installed. A headless run does not require the client.

To refresh Game from a Game-only Remap publication, run from JondoEmu:

```sh
python3 Jondo.Unity.Protocol.Game.Wire/Import/import-game.py --bindings-only \
  --schema Jondo.Unity.Protocol.Game.Wire/Schemas/game-3.6.10.10.proto \
  --mapping ../remap/out/11-08-2026/reports/mapping.json \
  --bindings Jondo.Unity.Protocol.Game.Wire/Mappings/game-3.6.10.10.json
python3 Jondo.Unity.Protocol.Game.Wire/Import/retarget-remap.py --remap ../remap --build 18-11-2026 --scope game
python3 Jondo.Unity.Protocol.Game.Wire/Import/retarget-remap.py --remap ../remap --build 08-12-2026 --scope game
```

The importer joins maintained bindings by reviewed message and field identity, retaining C# member and
oneof case names. Review corrections to existing C# member assignments explicitly before refreshing.
Omit `--scope game` to retarget both protocols when both exports are published. `Import/retarget-policy.json`
lists the local bindings and field exceptions for each transition. The retargeter validates manifest
stage completion and SHA-256 before writing. The December Game report
used for the initial import was `cd6e922510888caeca248cf0a9f15cfbb6335d6d4e2559668b759abe553f3d5b`; Connection is
`eb8389ac34ed28e171b411a5a9b1ad450fe2828422219e24ea45600f2f44dda9`.
December has 1,579 typed Game message bindings plus four envelope roles and 171 Game enums.
Unprojected wire fields remain available for raw inspection.

Two December bindings are maintained as field supplements from what the 3.8.2.5 client reads and draws:
`FightMark.MarkDataId` (`gfwi`, the row of the client's marks data that draws every mark except the prison
glyph) and `FightMarkedCell.Color` (`gfvs`). A new import has to keep them.

### Messages without a name yet: `raw.json`

Hundreds of messages are still written and read by the handlers in the letters and field numbers of
3.6.10.10 (`Op.Jiv`, `Pb.New().Var(3, ...)`). They work on 3.8.2.5 through one more per-version file,
`Profiles/3.8.2.5/raw.json`: for each message of 3.6.10.10, its letters in this client and the new
number of every field. `RawMessages` is its only reader. `ConnectionProtocol.Push`/`Answer` and
`NetworkEnvelope.BuildGameNodePacket` translate what goes out, and `GameNodeProxy` translates a request no
typed handler took before the raw handlers see it. No handler knows about it, and a version without the
file (3.6.10.10 itself) goes through untouched.

```json
"kfz": {"to": "kgu", "fields": {"1": 2, "2": 1, "4": "4 14=13,16=15,18=17,19=18,22=21"}}
```

A field is told as its new number, followed when needed by the letters (3.6.10.10) of the message it
carries, `map` before them when it is a map of them, or the values of an enum that moved. A message the file
lacks is not sent, and a field it lacks is dropped; the log says each of them once, as `[Game Node]
Dictionary: ...`, which is the list of what is left to find.

The table was read out of the two clients, not out of traffic: both register the messages they listen
to in one method and in the same order, which pairs 812 events by position, and their classes and real methods
keep the source's order, so the methods that use a message pair the requests and, by the order they touch
them in, the fields. Where both named dictionaries already speak, theirs is the word:
`RawMessagesTests.It_agrees_with_the_named_messages` compares the three files.

Run `JONDO_REMAP_CHECKOUT=../remap python3 -m unittest discover Jondo.Unity.Protocol.Game.Wire/Import`
to rebuild both profiles in a temporary directory and compare their Game bindings and schemas.
The test also compares Connection when both modern manifests register its mapping stage.

### Alliance, conquest and recycling bindings

[AllianceDispatch](../Jondo.Unity.Server/Network/AllianceDispatch.cs) claims 44 requests on each profile:
32 core operations, five defence requests, three prism actions, soul release and three nugget operations.
All require an authenticated character in the world. The listener is silent; application changes go to
managers. Application pages use a timestamp cursor (default eight rows), while directory pages use a
row offset (default 40). Facts carry ranks, including a present graphics block, and insider sheets carry
social-member details. Each recipient encodes its own events without a UID.

- The August combined editor (`0x6094ea0` → `0x5ebd4f0` → `0x5275ca0`) writes **tag text to field 2**
  and **name to field 4** of `mcy`. The named request corrects the reversed raw reader.
- `AllianceDirectory.OnEditApplication` (`0x5fcaac0`) constructs `mba`. The client sets the application
  and alliance on `lzx` (`0x525fbd0`) and clears both on `mag` (`0x524fee0`). Explicit queries return the
  pending application when present. World entry remains silent when none exists.
- Missing notice rights send a typed error only to the editor. The published MOTD/bulletin bindings are
  `mdf.gens`/`mco.geli` in August, `mdm.ghkt`/`mdw.ghmk` in November and `mgp.gjcr`/`mgf.gjbr` in December.
  All use `SocialNoticeError` at field 1 (August receivers `0x524d060`/`0x5273d60`).
  See [field omissions](populated-unmapped-fields.md#alliance-management).

The three Game profiles gained 44 requests, 31 events, three common records and four enums.
Tags below are local to each profile.

| Profile | `SocialFight` defenders / attackers | Beneficiary character ID / quantity | Recycling items / owned / unowned subareas |
| --- | --- | --- | --- |
| 3.6.10.10 | `lgz` 1 / 2 | `meg` 2 / 3 | `kga` 1 / 4 / 6 |
| 3.8.1.2 | `lhs` 4 / 1 | `mfb` 2 / 1 | `kgh` 5 / 4 / 2 |
| 3.8.2.5 | `lpr` 2 / 5 | `mhw` 2 / 1 | `kfu` 4 / 5 / 2 |

The default client passes tag 1 into the second list (`0x497ac10`), where `0x514c980` checks for
the collector. The corrected `SocialFight` labels agree with the legacy defence writer. Distribution
uses the repeated beneficiaries at tag 1 (`0x527bef0`); the recycling opening preserves the three
collections read at `0x4e06c20` alongside the two percentages. `RecycleResultEvent` carries quantities.
December translates preset moves `hkw` → `hmc`, removals `hli` → `hku`, and the optional attack
value on collector dialogue `ion` tag 6 → `iop` tag 3, including explicit zero.

**Alliance defence.** Opening the tab sends the requester a snapshot. All connected members receive
fight changes, even after a silent close. The defended entity comes first: collector names are two
base-36 IDs separated by a comma (breed `-5`); prisms use `3451` (breed `-2`). Each fighter selects
the character-look case and leaves its nested complement unset. Join, leave and replace match the
displayed kind, map and fight ID. On a full team the named defender leaves before the replacement joins.
August `AllianceFightUi.PrepareOneFightData` (`0x6099120`) adds a timer only for phase 1. Jondo keeps
its historical transition from `JoiningPhase` (deadline in milliseconds) to `PositioningPhase` (zero)
when combat begins. The timer check alone does not distinguish the two non-countdown phases.

**Prisms and conquest.** Incremental updates reuse the [world-list construction policy](populated-unmapped-fields.md#prism-list-construction-policy).
Owners see the remaining count, including zero, and an inventory item even with an empty crystal slot;
outsiders see neither. The owner's update precedes the one-slot `AlliancePrism` window (18 in August,
17 on both modern profiles). Destruction removes the map actor before the world-list entry. Release
restores life before return travel. `KothEndEvent` names the winner to fighters in the zone.

**Nuggets.** Pot close is silent. The requester gets the balance after distribution or a rejected total.
Failed deposits return their shares to the pot; only online recipients of successful deposits get the
bank notice. Both recycling benches use workshop slot events and send quantities, alliance first in
`RecycleResultEvent`, followed by notice 1706 with a pot or 1707 without. The shared move route owns
the correlated acknowledgement on profiles that carry it.

See [defence and delivery tests](../Jondo.Unity.Tests/World/CollectorPrismPresenceTests.cs),
[conquest flows](../Jondo.Unity.Tests/World/ConquestTests.cs) and [recycling flows](../Jondo.Unity.Tests/Economy/RecyclingTests.cs).

### Tax collectors

[TaxCollectorDispatch](../Jondo.Unity.Server/Network/TaxCollectorDispatch.cs) claims twelve requests on all three
profiles, including refusals and silent preset close. Attack (`hkc`) has no target field: the session's
map selects the collector. Collection (`kbu`) requires its UID on that map. Talking uses the map actor ID.
Placement and exchange closure publish the same typed collector snapshot used by the alliance sheet.
Equipment and spell updates go to the editor; preset changes go to online alliance members.

| Profile | Preset list / entry | Characteristics | Ordered spells | Preset UID |
| --- | --- | --- | --- | --- |
| 3.6.10.10 | `hlb` / `lfd` | 1 | 2 | 3 |
| 3.8.1.2 | `hkn` / `lhq` | 1 | 2 | 3 |
| 3.8.2.5 | `hlb` / `lfm` | 3 | 1 | 2 |

The August collection receiver (`0x526f090`) reads the caller name, ID and pods at `0x526f644`,
`0x526f638` and `0x526f630`. These come from the placer and the loot taken before removal. The
harvester supplies `UserName`. `CollectorName` retains the historical UID: the client passes tag 3
to two calls (`0x526f406`, `0x526f499`), which alone does not establish a display-name format.
The [attack notification omission](populated-unmapped-fields.md#tax-collector-attack) is separate from
the UID-bearing state update that follows it. The alliance defence list follows the rules above.
See [collector message tests](../Jondo.Unity.Server.Tests/TaxCollectorMessagesTests.cs) and
[session flows](../Jondo.Unity.Tests/World/TaxCollectorRequestTests.cs).

### Guild raids

[GuildRaidDispatch](../Jondo.Unity.Server/Network/GuildRaidDispatch.cs) claims all 24 requests on each
profile. [RaidEntryMessages](../Jondo.Unity.Server/Network/RaidEntryMessages.cs) shares the same typed
cards, running snapshots and state cases across world entry, requests and broadcasts. Purchase and
join use the mapped optional group (August tags 3 and 2 respectively); the board treats zero or
absence as the first group. Note edits, unblock and group moves only announce successful changes.

The reviewed `RaidUnblockRequest` mappings bind `ParticipantKey` to tag 1 and `RaidUuid` to tag 2
on `3.6.10.10` (`ida`). Both `3.8.1.2` (`icr`) and `3.8.2.5` (`hxw`) reverse those tags. The handler
uses the named fields directly; `GuildRaidBoard.Unblock` checks captaincy and the block list.

The invitation popup goes only to the invitee. On launch, participants receive `RunningRaidJoinedEvent`
before the running board update so the tracking panel opens. Participants and authorized viewers
receive tracking changes. Running and player stop requests are silent; ladder stop returns an empty
correlated response. Session subscriptions end on world exit. Ladder listeners get the changed raid's
ranking with their own guild's entry after completion.

Only `PlayerRaidShowAndListenRequest` receives the player snapshot (`hxm`). The August client installs
a constitution raid from `hzy` (`0x51ac2d0`) and clears its current raid on `hwv` (`0x51ac1d0`).
Jondo sends these events to player listeners on purchase/join and departure/completion respectively;
accepted invitations carry the player's raid in the answer. Claim replies carry the result, and the next
player snapshot includes the persisted claims. Native refresh timing remains unverified.

Following the [omission policy](populated-unmapped-fields.md#after-selection-omission-policy), outbound
construction omits the former start UUID (`hxp` 1), timeout count (`icq` 2), inviter card (`ibo` 4)
and claimed IDs (`hyj` 2). August properties 193993, 194442, 194354 and 194041 were indeterminate
with incomplete caller coverage. This does not establish that they are decoys.

### Guilds and halls

[GuildDispatch](../Jondo.Unity.Server/Network/GuildDispatch.cs) owns 50 requests across the three
profiles, including refusals. Each recipient encodes its own events. Hall selection reloads the room
before notifying the guild. Theme changes send the refresh followed by staging only to members in
rooms of the chosen hall. Rank rights, recruitment lists, mission preferences and all 16 journal cases
are read from the canonical storage format independently of the selected codec.

`GuildCardEvent` (`jie`) and `GuildWeeklyActivityUpdatedEvent` (`jex`) have no UID. Each member sees
their own token count. The reroll requester receives `GuildMissionRerollResponse` (`jed`) with the
original signed UID and old UUID. Other members receive a mission update before the balance event.
Mission listener start/stop return empty, correlated responses. Application listening retains the
captured roster refresh on true and silence on false. Application lists honor count and offset;
the August receiver (`0x518ff10`) references the entries and total, with no usage witness for tags 1/2.

Two local semantic corrections follow `jondo-11-08-2026` client code:

- `GuildMembersUI.ToggleWarnWhenMemberIsOnline` (`0x60275b0`) forwards the checkbox value to
  `ffr.beex` (`0x51713c0`): true sends `jha` (start), false `jhf` (stop).
- The shop receiver (`0x5185ae0`) passes the list's integer to `GuildShopUi.OnGuildShopList`
  (`0x6046c30`), which sets `m_lastActiveAccountCount`. `ActiveAccountCount` drives pricing;
  `GuildKamasUpdatedEvent` carries the balance separately.

`3.6.10.10` acknowledges boost purchases with a boolean `GuildShopBuyBoostEvent`. Modern profiles
use `GuildShopBuyBoostResponse` with the boost ID and request UID. The current purchase checks produce
success or error; restricted (with date) and missing-right cases are also bound.

### Parties

All three profiles dispatch the 14 party requests through [PartyHandler](../Jondo.Unity.Server/Handlers/PartyHandler.cs).
Invitations resolve character names, including companions; account searches and missing targets
are consumed without an invitation. The first invitation sends a roster and then a pending guest.
On acceptance only the joining player gets a full roster. Lobby and dungeon formation send the
roster to everyone. Dungeon kicks use matchmaking ballots. [Invitation field omissions](populated-unmapped-fields.md#party-invitations)
apply to all three profiles.

Leader autofollow starts enabled by default. Joining members receive the leader's current
permission after the roster, and the client opts in with `PartyFollowLeaderRequest`. Only
leader follow/unfollow answers carry signed request UIDs. Position updates follow movement
broadcasts; a zaap interrupts active walks before departure.

Tracking a named member is independent of walking. `PartyFollowStatusUpdateEvent` updates
the party arrow and `CompassUpdateEvent` with a `Party` complement adds or removes that
member's marker. Both are events without UIDs. Multiple markers can coexist and update on
map changes, including zaap travel. Items and NPCs use the same event with no complement.

| Reviewed identity | 3.6.10.10 | 3.8.1.2 | 3.8.2.5 |
|---|---|---|---|
| PartyFollowStatusUpdateEvent | `ikf` | `inc` | `imj` |
| CompassUpdateEvent | `lsd` | `luc` | `lvr` |
| CompassUpdateEvent.PartyMember | `lsd.lsc.lsa` | `luc.lub.ltz` | `lvr.lvq.lvo` |
| CompassType | `lrw` | `ltw` | `lvl` |

### Matchmaking, lobby and ladder codec contracts

| Stable contract | 3.6.10.10 | 3.8.1.2 | 3.8.2.5 |
|---|---|---|---|
| Search accepted / started `EstimatedWaitSeconds` | Optional, including explicit zero | Omitted; reads as null | Omitted; reads as null |
| Random search level slices | 1–10 | 1–10 | 1–7 |
| Lobby creation `AddGroupMembers` | Absent | Boolean | Boolean |
| Lobby creation response | Result and `LobbyUid` | Result, nullable `Announcement` and `ExcludedMemberIds` | Same as 3.8.1.2 |

The two newer profiles also support `LobbyWriteResult.FullWithPartyMembers` and `Unknown23`.
Slice numbers identify choices, not level limits. [Dungeon search](../Jondo.Unity.Server/Handlers/MatchmakingHandler.cs)
keeps the existing inferred 20-level bands. The seven 3.8.2.5 ranges still need client evidence:
random search cannot currently select an optimum above 140 on that profile. Classic search can.
An empty or unknown selection never expands to all dungeons.

Only the stop caller gets a `DungeonMatchmakingStopSearchResponse` (`kje` on 3.6.10.10),
with the signed request UID. The canonical client (`fgr.beqf`) uses the failure branch of
`DungeonMatchmakingResultEvent` to set its search state from `ContinueSearch`. Refusal and
timeout therefore send that flag per seeker and resend the active search only to requeued
players. For a party cancellation before an offer, peers receive a failure with `false`;
this is server policy, as no separate unsolicited stop event is mapped.

Vote time remaining is in seconds for surrender and milliseconds for kick. Both result
enums have only three values. A surrender attempt during combat returns `NotFavorable`
privately without opening a vote. If the kick target leaves, the remaining members receive
`Expired` without imposing a new kick cooldown. Only a favorable kick triggers expulsion.

The [lobby handler](../Jondo.Unity.Server/Handlers/LobbyHandler.cs) subscribes the session when
it requests the board. Closing the board or leaving the world ends the subscription. On
3.6.10.10 `fgk.gkq` sends `jop` and returns; no gameplay consumer was found for the empty
`jns` used by the legacy writer. No profile maps a close response, so close sends no reply.
Members and applicants still hear changes to their own listing after closing the board.

**Server policy:** posting with pending applications requires `ClearApplications`. On modern
profiles, `AddGroupMembers` lets the party leader include current members in join order, after
the owner. Offline players, players below the minimum level and players already committed to
another listing or application are reported in `ExcludedMemberIds`. Pending invitations do not
count. If the eligible party fills the listing, creation fails with `FullWithPartyMembers`
before any applications are cleared. These eligibility rules are local policy; the canonical
client predates the party option.

All three profiles use the [typed ladder handler](../Jondo.Unity.Server/Handlers/LadderHandler.cs).
On 3.6.10.10, the client (`egd.xkq`, `egd.xkr`) substitutes a name search for the list
and always asks for the player's rank separately. Thus achievements use `irj` → `irc`
for the list and `irg` → `iri` for the personal rank; Dreams use `iql` → `iqj` and
`iqq` → `iqr`, respectively. World-event rewards are requester-only events without a UID;
instance lists are correlated responses.

The client reads `LadderCharacter.CharacterNumber` as a signed 32-bit value (`bo.mop`).
Only the outgoing entry uses the low 32 bits of the local ID, matching the old varint
reader. Ranking, filtering and personal-rank lookup use the full character ID.

### Property and exchange requests

All three Game profiles bind the 17 formerly schema-only estate, haven-bag, trade and NPC sale requests,
including `ExchangeObject` sale lines and the two reviewed `RealEstateOrder` values. Haven-bag sharing
now dispatches through the actor's session and sends `HavenBagPermissionsUpdateEvent` with the stored
permission bits. Furniture upload start and placements also use typed requests and still accept late pieces.
Guild-chest transfers send each viewer the change to their own tab. NPC sales send per-stack inventory
and sale notices followed by one purse and weight update for the batch. The token-shop catalogue
still uses a legacy writer.

Haven-bag entry, exit, guest kick, room and theme changes, and house-list teleport now use the
session's Game codec for map changes, context resets and notices. Price history is a correlated
`MarketPriceHistoryResponse`, including for empty queries.

All three profiles dispatch trade invitations, haven-bag invitations and editor handshakes.
The two `Intercambio/` captures fix the trade request and pods-window fields; the editor capture
distinguishes the empty start and finish events. The August invitation handlers `fhk.bfbp`
(`0x529a060`) and `fhk.bfbq` (`0x52a6b20`) consume the host and countdown, and guest and
answer, respectively. The reviewed reports distinguish the offer to the guest from the guest's
answer to the host: November uses `jcp` / `jda`, December `jcs` / `jbi`. The profile publish
gates check both directions, the editor start/finish events, and the trade invitation and window.

All three Game profiles now handle all 22 audited property/exchange requests. The estate agent opens the first page;
search and pagination send the filtered list as an event. `erh.Enable` (`0x4fca630`) registers the
`izy` listener; `erh.bbsj` (`0x4fc9e90`) passes each row to `cd.mpq` and publishes the page counts.
Guild-house sharing sends the guild update/removal, then the owner's rights, the street's plaque and
the owner's list. `eqx.bboe` (`0x4fa6540`) consumes the optional guild and rights alongside the
house and instance IDs. November sends `jbq` for listings and `jax` / `jkk` / `jkj` for rights,
guild updates and removals; December uses `jay` and `jam` / `jky` / `jkx`. Each estate row carries
the advertised copy's instance ID and 64-bit price. These notifications are events without request UIDs.

August `ChoiceSelectedRequest` carries a position. Both modern profiles instead submit a selection ID and selected option IDs (`ChoiceSelectedByIdRequest`), or send `ChoiceSelectionCancelRequest`. Preset reset replies carry success and the request UID,
but no reviewed preset card. Cosmetic inventory additions carry UIDs only. Marketplace repricing (`keb`)
carries a list of lots in 3.8.2.5, each with its listing ID, quantity and new price
(`ExchangeObjectsModifyPricedRequest`); earlier clients send one lot per request.

### Game chat and status

All three profiles bind channel links (items with effects and monster groups), whisper targets
(name or account tag), the whisper sender copy, and player status requests, changes and errors.
Channel chat and status updates use the owning session. Absent and present-empty links remain
distinct; shared monster groups are resolved on the speaker's map. `ChatErrorEvent.Error` distinguishes
`ReceiverNotFound` from `InteriorMonologue`. `CommunityChannelEvent` is type-only. There is no
reviewed recipient-side whisper event.

### Social and staff

[SocialDispatch](../Jondo.Unity.Server/Network/SocialDispatch.cs) handles 20 requests on all three
profiles, including refusals and empty inputs. The friend login-warning setting is accepted after
authentication; the other actions require a character in the world.

- Contacts, Whois and whispers share player lookup. Whois sends the game date before the identity
  and uses `Verbose` for `DisplayInChat`. Whisper refusals hide whether a target blocked the sender.
  The [recipient copy](legacy-protobuf-audit.md#social-and-staff) still needs independent verification.
- Player cards and tabs echo the signed request UID. Background updates are private events. The
  card's alliance carries UID, name and emblem. See [field omissions](populated-unmapped-fields.md#social-and-staff).
- Entity marks precede ping notifications for the sender and same-map party members. PvP changes
  refresh the sheet. Emotes go to the map, smileys respect fights, and mood clears are private.
- The console prints `ConsoleMessage.Content` as an event, then sends `ConsoleEnd.Success` with
  the signed command UID, including on refusal. The command flag, echoed line and print kind remain unmapped.

The import policy preserves Jondo's August stack-move request and December lineage, bulk-price and
Haven Bag bindings across report refreshes. The December raw dictionary is maintained separately.

The modern paddock response and choice selection/cancel bindings now come directly from the
reports. `DelayedActionFinishedEvent` carries only the character ID on every profile; the
start event still carries the action kind. The updated preset bindings distinguish removing
equipment, creation errors, and missing equipment when applying a preset.

### The client mod

`JondoFix` is one code base too. The classes of the client it touches have scrambled names that change with
every version, so the mod's code uses normal names and `JondoFix/Clients/<client>.cs` says what each one is
called in that client: aliases for the classes, constants for the hooked methods and extension methods for the
members. `JondoFix.csproj` compiles the file of the client in `DofusClientDir` (or of `-p:JondoClientVersion`);
the others are left out. The DLL of the usual client stands beside the project, another's in
`JondoFix/Clients/<client>/`. What only one client needs goes in its own file as well, such as the chat
library's check in 3.6.10.11, which 3.8.2.5 no longer has.

Version 3.8.2.5 can be played without the mod, with the address of the emulator in the client's own settings. Only
the chat service (friends and the launcher's contacts) needs it: that connection is always TLS and the client
checks the certificate against the machine's.

Heroes and Headhunters are built for a client the same way, with `-p:JondoProtocolTarget=<version>`: Heroes has
`HeroesMod.December.cs` for 3.8.2.5, and Headhunters names nothing scrambled, so its source serves both. Every client
mod (`JondoClientMod` in its project) carries its client's number in the assembly metadata `JondoClient`, which
`ClientModTarget` reads: the server and the launcher refuse a DLL of another client.

### In a release

The Release workflow builds this target too and the launcher installs it beside the emulator
([Choosing the version of the game](launcher.md#choosing-the-version-of-the-game)). It fetches the
client's tables, maps and texts from Ankama's CDN with the launcher's `--prepare-client-data 3.8.2.5 <dir>`,
stages the data as above and packs both with `.github/scripts/New-JondoVersion.ps1`. The report's
`changed` list names the files of `datos/` that differ from the emulator's: only those and the server go in
the zip, and `manifest-experimental-<platform>.json` has the hash of every file.

To offer another version, add its row to `GameVersion` and package it under its key in the workflow.

## Verification and publish

### Comparing 3.6.10.11 with 3.8.2.5

From the repository root:

```sh
python Jondo.Unity.Protocol.Game.Wire/Import/compare-profiles.py --output ../profile-comparison-3.6.10.11-3.8.2.5
python Jondo.Unity.Protocol.Game.Wire/Import/test_compare_profiles.py
```

This compares the maintained Remap-derived profiles by stable semantic identity.
It exports messages/envelopes, field tags/types/presence, oneof branches, enum values,
unprojected fields and construction policies as JSON and TSV. Original Any identities
are retained separately from flattened C# aliases. Input SHA-256 hashes make the report
reproducible. It writes reports only; it does not retarget production bindings or
route requests to handlers.

The legacy Game reference is the canonical `3.6.10.10` profile shared by `3.6.10.11`.
Before reporting, the tool checks every canonical message field's number, type and
repetition against `datos/protocolo_3.6.10.11.proto`, plus the canonical enum tables.
The historical raw `.10` dump contains getter-only `HasX` properties that shifted
field associations; it is not used as a comparison source. The maintained schema
also supplies optional presence absent from the raw `.11` extraction.

Current reviewed coverage is 996 common Game message types plus four envelope roles,
37 Connection message types and 103 enums across both protocols. Twelve old Game
bindings have no corresponding maintained December binding; two Game bindings exist
only in December. Missing bindings do not prove removal from the client. Raw schemas
also contain many types with no reviewed semantic name in either profile.

`Import/reviewed-type-identities.json` separately records reviewed type identities
that cannot construct a stable request. It links legacy repricing `kch` to December
`keb`, whose price, quantity and listing fields are unresolved. Such a row is marked
`reviewed_type_only`; it must never enable a handler or synthesize missing fields.

### Native review of the 97 initial structural candidates

Six pairs now have maintained semantic models and bindings in both the canonical
legacy profile and December. Native consumer bodies were checked in the Windows
3.6.10.11 and 3.8.2.5 clients, including the field reads and named UI/inventory calls.

| Stable type | 3.6.10.11 | 3.8.2.5 | Reviewed projection |
|---|---|---|---|
| `EquipmentViewContentEvent` | `iuf` | `iuw` | Inventory objects and kamas shown by `WatchEquipmentUI.UpdateDisplay` |
| `InventoryObjectsModifiedEvent` | `iuy` | `iwt` | Objects enumerated into `Inventory.ModifyItem` |
| `ContactRemovedEvent` | `kpi` | `krx` | Success and nullable account tag; outer field tags swap |
| `GuildBulletinEvent` | `jjf` | `jkl` | First social notice, sanitized and cached as the guild bulletin |
| `GuildHouseUpdateEvent` | `jjp` | `jky` | House used to update or append a guild house |
| `GuildContributionResultEvent` | `jle` | `jmr` | Contributed kamas and remaining contributions; counter moves to tag 3 |

These are Jondo semantic type names. The contribution's result enum and the
bulletin's second notice remain raw-only. No value meanings are inferred from enum
ordinals. `ReviewedCandidateMappingsTests` supplies independent payload bytes for
both profiles, presence/oneof checks, and raw retention checks. The December publish
filter includes these tests. No gameplay handler is added by a correspondence alone.

`Import/reviewed-candidate-bindings.json` records the field bridges and native
consumer evidence. `retarget-remap.py` reapplies these additions to December after
the manifest-verified Remap import, using the maintained canonical bindings; it
does not guess November aliases. Missing or conflicting anchors fail import.

`Import/review-candidates.py` audits a frozen candidate report against the client
indices and extraction metadata. All 97 initial candidates were checked; 91 still
lack sufficient semantic evidence. Consumer-domain agreement is supporting context,
not confirmation, and a divergence may reflect a changed service rather than a
proven removal. The remaining candidates do not enter production bindings.

### Live client checks on 2026-12-12

The December guild journal's validation action was captured sending `jjc`, UID `-1`,
with the exact edited bulletin text in field 1 (`fxop`). Its maintained legacy
counterpart is `jik.ftnd`. `GuildBulletinSetRequest.Content` binds only that reviewed
field; field 2 remains raw in both profiles. The explicit bridge is also kept in
`reviewed-candidate-bindings.json`, in addition to the six original native reviews.
`ReviewedCandidateMappingsTests` includes the independent captured request bytes.

The server routes channel chat and commands through the semantic request, and emits
typed chat, command notices and kamas updates. General chat is restricted to the
speaker's map and fight and retains the contact blocking filter. `ChatRoutingTests`
checks delivery and entry eligibility. The guild bulletin update uses the new
request and event, retaining rank permissions and persisted author/time. It is also
sent on login and on the general guild tab. Cosmetic preview and outfit selection
requests now have typed routes; the other cosmetic actions still need migration.

Unbound declarations are grouped separately by graph structure using reviewed types
as anchors. Aliases and field numbers never establish identity. Even a unique
structural candidate is marked unusable as a semantic binding until reviewed; empty
messages with identical shapes remain ambiguous. Refresh reviewed source exports
through `retarget-remap.py`, as described above, rather than importing these candidates.

```sh
dotnet msbuild Jondo.Unity.Server/Jondo.Unity.Server.csproj \
  -t:RunTestsBeforePublish -p:JondoProtocolTarget=3.8.1.2

dotnet publish Jondo.Unity.Server -c Release \
  -p:JondoProtocolTarget=3.8.1.2 -p:SkipRootDeploy=true
```

The November publish gate runs the Connection tests and focused Game and server
tests against the selected bindings, including the database-backed `TutorialFlowTests`.
With the world database installed, these drive character creation and first selection,
quest acceptance, optional movement confirmation, exit rewards and destination reload
through the selected Game codec and production dispatcher. The default publish gate still runs all
four suites, including the general suite and legacy wire fixtures.
`SkipRootDeploy=true` leaves the published server in its distinct artifacts
directory instead of copying it over a root deployment.

## Maintaining the checked-in inputs

The source of truth for November is `Profiles/3.8.1.2/` in each wire project:
`game.proto` and `game.json` in `Jondo.Unity.Protocol.Game.Wire`, and
`connection.proto` and `connection.json` in `Jondo.Unity.Protocol.Connection.Wire`.
Edit the `.proto` for wire structure (tags, types, oneofs and presence). Edit
the matching `.json` for reviewed bindings to Jondo's C# models. Leave fields
with unresolved meanings raw-only. Run the November test gate above: the build
compiles the schemas and checks the bindings against the descriptors and stable
types. No external mapping checkout is needed.

The refreshed August export (`4215531d55268a10bee5879c1de57e01d75c1d5afc1a4a5c8a21dbaf81aa0ea9`)
covers 987 messages and 96 enums; the November export (`c4ab59bd88709f8c97a35955fa1ba84307937d598181593de03e7bc020ed8792`)
covers 978 and 95, respectively, excluding the four envelope roles. Both include the correlated
character rename, outfit editing and cosmetic inventory contracts. `OutfitCreationResponse`
has a separate outfit UUID only in August. Keep optional-field presence and the three
[local response roles](game-protocol.md#local-binding-conventions) when maintaining these bindings.

The interaction binding refresh used the manifest-verified `reports/mapping.json`
exports from Remap builds `11-08-2026` and `18-11-2026`. It adds 190 Game
messages to the default profile, 188 to beta, and nine enums to each. The two Zaap
pricing messages are default-only. In beta, `TeleportDestination` has no mapped
cost and `InteractiveUseEndedEvent` has no mapped payload fields. `ExchangeType`
has profile-specific values; its `UnknownN` names describe slots in the selected
wire profile. These bindings are available to the codec and diagnostics; requests
without typed handlers still follow the existing profile routing policy.

Both Game profiles bind `TeleportRequest.DestinationType`, `TeleportDestination.Type`
and `TeleportDestinationsEvent.Type` to `TeleporterType`. The window type and each
destination's tab are independent. Neither profile sends the finished skill in
`InteractiveUseEndedEvent`; see [the omission policy](populated-unmapped-fields.md#interactive-use-ended-interactiveuseendedevent--iwi-tag-3).

Both targets support document open/close, quest links, guarded books, notice questions
and replies, and puzzle text, placement and obstacle updates. See [interactive dispatch](interactives.md#5-using-an-element-iwo).

The November Connection export also binds `SelectServerErrorReason.ServerNotAllowed`
to wire value `4`. The default profile has no corresponding enum member. The beta
Connection character breed is the breed's own id, with no table: the server list draws its portraits from it.

`Jondo.Unity.Protocol.Game.Wire/Storage/shortcut.proto` and `shortcut.json` are
a frozen pair for reading existing shortcut saves. Do not retarget them when
changing a wire profile. The default target reads the original August wire type;
the November target generates its legacy reader from this pair. Both must decode
the same historical bytes when upgrading a world that skipped earlier releases.

### Profession interactions

Both profiles run the same harvest and settlement path, including level-up, gather objectives,
protector encounters and raid salt. The gatherer receives inventory and profession events;
the salt pool's raid state update goes only to that raid's participants and watchers.

Both profiles use typed requests and events for craft selection, ingredient moves, count,
settlement, rune application, focused grinding and two-player commissions. The grinder takes
an effect ID and reports each broken UID's rune yields and min/max bonus. Impossible craft
has no result complement; a rune can explicitly report `NoChange`. August solo additions
carry an explicit zero FM power; grinder and commission additions omit it. Both profiles reply
to direct rune requests with an empty `ExchangeObjectMoveAndSetReadyResponse` and the request UID
(August `kdb`, beta `kgc`; see [field omission policy](populated-unmapped-fields.md#direct-smithmagic-rune-response)).
Beta also omits the unbound storage-tags refresh.

Beta's draconic runes have their own fuse request (`koz`), which carries the choice made in the
client's window: power, offence (source element) or defence (source and target elements). The server
rewrites the lines and adds effect 4180, which closes the item to every later rune. At a commission
the rune is only proposed: the customer gets `kpa` (draconic) or `kor` (transcendence) with a proposal
ID and answers with `kox`; `kot` closes the question on either side. A proposal is dropped as soon as
the item or the rune leaves the table. Beta also waits for an `ExchangeObjectMoveResponse` (`kfk`)
before it fills a slot it has just freed. The other profiles do not carry any of these messages, and
`SendIfCarriedAsync` skips the answer there.

A choice window can ask for several choices at once (`AllowsSeveral`): 3 in `kum.gdfx` for
beta and `ktf.gbro` for November. August has no such member.

### Interaction bindings and remaining producers

Both profiles use mapped events for the house sale and code windows, per-viewer door updates,
storage contents and single-stack moves, guild chest tabs and listeners, marketplace buyer and
seller windows, guild/alliance founding windows, and the tax collector board. House purchases
and kicks have separate typed requests. A house sale settles only for the instance in the open
offer. The marketplace broadcasts the click to the map instance and sends the window and inventory
only to the shopper. Beta omits its unbound storage-tags refresh here too.

Both profiles send typed click replies with the house interior map ID, lottery prize UID,
paddock ID and neutral prism recycling shares. The collector recycling window uses
`ExchangeRecycleStartedEvent` with preloaded loot and both subarea lists. Only the default build opens public bins:
`Trashbin` was removed in 3.8.
Both profiles route the six bulk item-transfer requests (all, matching kinds, or selected UIDs,
in either direction) through the requesting session. An accepted trade has first choice of the
buttons it supports, then an open chest or bin, then the account bank. Selected deposits transfer
whole stacks by UID. The inspected default client sender (`emq.zsv`, RVA `0x4e035c0`) fills only
`kdd` field 1; the server does not interpret unmapped field 2 as quantities. Single-item moves
and dialog closes likewise select the open window by session state on both targets. Trade readiness uses
the mapped character ID. Bank kamas updates and guild chest tab-to-tab moves retain legacy paths.

All three profiles run the 16 breeding-window requests through the in-world session dispatcher.
Window snapshots, ride transfers and rewards, gauge changes, mating previews and results, and
the watched paddock's timer updates use the recipient's codec. Insert, return, move, rename,
clone and both gauge toggles echo the signed request UID.

On `3.6.10.10` (also `3.6.10.11`), opening the tab pushes the list and selected paddock; selection
pushes another numbered snapshot. On `3.8.1.2` and `3.8.2.5`, opening the tab sends the list;
selecting a paddock returns the snapshot with the **select request's UID**. Remap's `snapshot_kind(selected,…)`
in `stable-remapper/prolog/runtime/paddocks.pl` distinguishes the modern response from the default event.
The modern response (`hrv` / `htw`) owns the reviewed `PaddockSelectedData` and `PaddockSelectionError`
oneof and has no paddock-number member. Modern window snapshots wrap the stable rides in `StableContent`;
fuel simulations project gauge values, with the per-item units-used map on the default profile only.
Until the modern reports name the selection response itself, their build-scoped `supplement` entries
provide its reviewed response identity and two branch roles for the same join as other messages.

Both profiles now browse, quote, list, reprice, withdraw and buy lots in the requesting player's
open marketplace. Offer changes go to subscribers to that item at the same marketplace; only the
buyer gets the purchase receipt, and the connected seller gets the bank notice and sales history.
Both profiles send typed offer lists, seller quotes and purchase receipts. The three captured
[fields unused by the marketplace handlers](populated-unmapped-fields.md#marketplace-offer-list-seller-quote-and-purchase-receipt) are omitted.
The separate historical price chart request still uses its default-only legacy path.

The dream well now sends `InfiniteDreamHubEvent` with the owner's saved band, or an empty hub for
a new player. Tower room moves and portal stagings, anomaly clocks, hunt windows, raid enigma
updates and shared gates use mapped events on both targets. The legendary fissure model sends a
typed answer with the hunt type and result, followed on success by the hunt snapshot. Opening
the planning table does not migrate the separate requests to start, flag, dig or abandon a hunt.

| Event | Default | Beta | Fields used by the producer |
|---|---|---|---|
| JobLevelUpEvent | `isz` | `itj` | Job description and new level |
| JobCrafterDirectoryOpenEvent | `kfj` | `ity` | Job IDs |
| QuestObjectiveValidatedEvent | `ieb` | `ifb` | Quest ID and objective ID (distinct from an objective progress update) |
| PartyLeaderPositionEvent | `ikv` | `imz` | Extended map coordinates and cell; leader ID deliberately omitted |
| PartyFollowLeaderEnabledEvent | `imk` | `ima` | Enabled; zaap travel switches followers off before departure |

Zaap pricing is gone in 3.8: `ZaapPriceRequest`, `ZaapPriceEvent` and the destination's wire
`Cost` are default-only by design, and the 3.8.2.5 client has no price anywhere (its destination
model lost the cost slot and its autopilot the price cache). `GameVersion.FreeTravel` makes every
trip from a travel window free on both 3.8 builds. On 3.8.2.5 the autopilot's zaap shortcut and the
world map send `TeleportRequest { Zaap, source Unknown5, map }` with no window open;
`GameVersion.ZaapsFromAnywhere` accepts it for a known zaap. The source is `SourceType`, tag 1 on
3.6.10.10 and tag 2 on 3.8.2.5; 3.8.1.2 ignores it. These are not missing beta mappings.

Remaining producer work is distinct from those bindings:

- The artisan directory opens with the map's jobs. Settings changes and subscription toggles
  send typed acknowledgements to the artisan and live updates to readers of the selected job.
  Entries leave legendary crafting disabled pending a per-character quest unlock.
- Quest prop and inventory puzzle clicks send mapped deletion and remainder events through
  `Equipment.TakeAsync`; `BonusItemHandler.PlaceAsync` sends the mapped item in its bonus slot.
- Dream doors, fountains, property, storage and special-service clicks use the same dispatcher
  on both profiles. Remaining raw output from these handlers goes through `raw.json` on 3.8.2.5 and is
  sent as-is on 3.8.1.2, which has no such file.

### Inventory and shortcuts

Both targets route item use (single, multiple and on another character), pet feeding, destruction,
equipment movement and shortcut edits through typed requests. Clearing a slot sends a removal;
a spell shortcut with spell ID zero is the weapon, not a removal. General shortcuts are read and
written as typed `CharacterItemShortcuts` rows on both targets. Variant
activation replaces each affected spell slot before confirming the selected spell with `Effective = true`.

### Character presets

Both Game profiles route all 13 character-preset actions through the same handlers and send
correlated responses. The default bindings use the reviewed August bootstrap (SHA-256
`030a558e055b45b0f3b07da88e8fe9c1eaf8854ce02e56b503d44a3ea3476b25`); the beta bindings
use the November `reports/mapping.json` export (SHA-256
`c4ab59bd88709f8c97a35955fa1ba84307937d598181593de03e7bc020ed8792`).

On beta, outfit linking (`iiw` → `ihv`) returns `PresetLook`, and equip (`iia` → `ihf`)
selects `PresetUseResultEnum.Ok` after the gameplay updates. Discard (`ijg` → `igw`) keeps
the `CharacterPresetResetRequest` → `CharacterPresetSetResponse` pairing. The beta publish
gate exercises these contracts in the typed preset and outfit-link flows.

### Travel, XP, achievements, guidebook, quest tracking and gifts

The strict Game exports including achievement startup are `9365bb4c40597e31a0f38e99cc8dae958fb41df0d8a7d50c57267a788ed40450`
(default) and `05b83bcc79e0e0f8b61f6213606a0f732bc4f0e75cdff148c9bb490f826f5093` (beta).
Both profiles bind all 22 requests. Portal use, dungeon exit, hunt dig/abandon/legendary,
XP limit, achievement details/category/rewards, suggestions, lock toggle, and quest tracking use typed dispatch.
Suggestion events keep locked and unlocked activities distinct. A whole-quest unfollow uses objective `-1`.
Inventory selection retains the default inventory and tag-storage refresh; beta refreshes for an open craft workshop only.
NPC purchases use typed requests and session events on both profiles. A purchase requires a positive quantity;
an omitted scalar decodes as zero. Shop catalogue and NPC sell requests still use legacy paths.

The in-world achievement window requests are independent. Almost-finished details (`mfe` → `mgb`, beta `mgo` → `mgp`)
send an event. Pioneer ranks (`mfp` → `mfx`, beta `mgh` → `mhc`) return a response with the original signed UID.
Flag placement/removal and single/all gift claims execute on both profiles. The session sends the flag result
before the updated hunt on success, and one acknowledgement per gift before any active player's bag and weight
updates. See the [field omission decisions](populated-unmapped-fields.md#hunt-flag-and-gift-acknowledgements).
