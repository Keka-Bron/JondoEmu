# Non-default fields outside semantic mappings

Evidence snapshot: **10 November 2026**. Game profile **3.6.10.10**, using the
**11-08-2026** wire identities. Client patches 3.6.10.10 and 3.6.10.11 share this
Game profile. Tags, aliases and native evidence below belong to that build.
Mapping status updated **11 November 2026**; capture/population evidence retains
its original snapshot date. Welcome-settings omission policy and native-use finding
updated **12 November 2026**. Guild-hall selection boolean classification and
installed customization-field coverage updated **13 November 2026**.
Quest-journal construction policy updated **16 November 2026**.
Prism-list construction policy updated **16 November 2026**.
Wardrobe construction policy updated **17 November 2026**.
Guild-roster/startup-social construction policy updated **17 November 2026**.

This inventory records fields with **proven non-default population** and an
unused, unresolved or incomplete semantic-mapping status. Each entry has a
capture, JondoEmu documentation or JondoEmu code source. Population means a
nonzero number, a true boolean, non-empty text, or a populated collection/message
containing non-default data.

**Capture** means the checked-in reconstruction or a cited measurement of
official-server traffic. **Code** means a JondoEmu construction path; its condition
is stated explicitly and does not claim an official-server observation or a send
on every login. Values seen in one capture are observations, not initialization
constants for every account.

**Outbound construction policy:** indeterminate fields are treated as unused.
The after-selection fields and welcome-settings extra listed below are omitted,
without a raw compatibility send. Native audit outcomes are retained as evidence
provenance, not as a requirement to keep sending those values. Raw parsing still
preserves historical data for inspection.

## Social and staff

The former August player-card writer populated `kzu` tags 2 and 4 as account and character IDs.
Both have indeterminate native use. The equipment writer also sent an empty second characteristics
message (`kyu` tag 4). `EquipmentViewData` at `0x6134370` reads the mapped characteristics at
tag 3; no consumer was confirmed for tag 4. The typed builder always supplies tag 3, even offline.

Whois omits the former account ID (`lqe` tag 9). The console omits the echoed command and print kind
(`mez` tags 1 and 3). All three profiles use the reviewed fields without a compatibility write.

## Lobby applications

**Code (3.6.10.10):** The old lobby writer populated three extra identifiers. Native
inspection found no gameplay use of these properties, but caller coverage was incomplete.
They are indeterminate and omitted on all three profiles under the outbound construction policy.

| Message | Formerly populated value | Typed delivery |
|---|---|---|
| `LobbyAnswerApplicationResponse` (`jpe.fuls`, tag 2) | Applicant UID echoed from the request | Result and original signed request UID to the owner |
| `LobbyApplicationReceivedEvent` (`jpq.fumx`, tag 2) | Lobby UID | Applicant information to the owner |
| `LobbyClearApplicantResult` (`jpb.jpa.joz.fuld`, tag 1) | Cleared character ID | Cleared flag and player UID |

On 3.6.10.10 the `jpb` response selects tag 2 for the cleared collection, including
an empty success. Tag 1 is the error enum, used for `NotOwned` when the requester
has no listing. The old writer put the collection in the error field.

## Infinite Dreams ladder

**Code (3.6.10.10):** The former `LadderProtocol.DreamLine` wrote `iqn.fqsi` (tag 1)
as true for the dream owner. Native inspection of property 195745 found no gameplay
use, but caller coverage was incomplete, so the result is indeterminate. All three
profiles omit this unmapped boolean from `LadderInfiniteDreamsEntry`. The server
still stores it and [ranks the dreamer first on ties](../Jondo.Unity.Server/Managers/Ladders.cs).

## Infinite Dreams entry and exit acknowledgements

The client does not use the following fields. All three profiles bind
`InfiniteDreamEnterResponse` and `InfiniteDreamExitResponse` as responses with
no semantic fields. Send an empty payload to the requester with the original
signed UID, including zero. The wire schemas retain the fields for raw inspection.

| Profile | Entry / resume (tag: field, type) | Exit (tag: field, type) |
|---|---|---|
| 3.6.10.10 | `ixa` — 1: `fruh` enum, 2: `frui` enum | `iyb` — 1: `fryt` bool |
| 3.8.1.2 | `izj` — 1: `fusd` enum, 2: `fuse` bool | `jau` — 1: `fuyo` bool |
| 3.8.2.5 | `iza` — 1: `fwbq` enum | `ixm` — 1: `fvvg` bool |

**Population evidence (3.6.10.10 only):** The [captured sequence](../Jondo.Unity.Server/Handlers/DreamHandler.cs#L18-L30)
has an empty `ixa` and `iyb` with tag 1 set to true (`08 01`). The former
`DreamProtocol.BuildLeft` reproduced that boolean for both owner and guest exits.
Only the exit body changes; the acknowledgement still follows the interface clear.
The entry fields are listed for completeness, not as evidence of non-default values.

## Hunt flag and gift acknowledgements

Independent client analysis confirmed that both supported Game profiles (`3.6.10.10`, also used by
`3.6.10.11`, and `3.8.1.2`) ignore the following fields. Both servers therefore omit them when
constructing these events. The tag numbers below are August tags only.

| Event (August / beta) | Previously populated by the August writer | Typed delivery on both profiles |
|---|---|---|
| `TreasureHuntFlagAnswerEvent` (`hhq` / `hhh`) | Step index (tag 2) and hunt type (tag 3), when nonzero | Send only `Result` for placement and removal. A successful change is followed by the updated hunt; a refusal sends only the result. |
| `GameActionItemConsumedEvent` (`jwj` / `jwc`) | Boolean at tag 3, true on grant and omitted on refusal | Send only `ActionId`, once per attempted gift. Refusal grants nothing. A successful grant to the active character follows the acknowledgement with the bag update and weight. |

The omission applies to the acknowledgements only: hunt type and index still select the change, and
gift ownership and destination checks still determine whether the item is granted.

## Direct smithmagic rune response

August [smithmagic captures](interactives.md#103-smithmagic) show boolean tag **2** set to
`true` on `ExchangeObjectMoveAndSetReadyResponse` (`kdb`). This field is unused and is
omitted. Both August (`kdb`) and beta (`kgc`) send an empty typed response with the
direct rune request's UID. The craft result is a separate event; applying a slotted
rune via Ready does not send this response.

## After-selection omission policy

The following fields are **unused for outbound construction**, by the project's
11 November 2026 decision to treat indeterminate values as unused:

| Owner | Omitted field | Construction |
|---|---|---|
| OrnamentSelectedEvent / `hif` | Tag **1**, int32; captured **135** | Empty typed event; shared legacy ornament writer also emits no value. |
| ConfigurationEvent / `krj` | Tag **1**, message; captured `{1:30, 2:5, 3:300}` | Construct only the mapped guild configuration. |
| GuildActivityConfiguration / `krh.krg.krf` | Tag **7**, message | Construct only the six mapped activity settings. |
| CharacterColors / `lvs` | Tag **2**, int32 | Supply unlocked/total slots and palettes only. |
| ColorPalette / `lvd` | Tag **1**, repeated int32 | Supply the mapped tag-2 RGB/inheritance values only. |
| OutfitLookUpdatedEvent / `lxc` | Tag **3**, EntityLook | Supply the owned identifier and mapped tag-2 look only. |

`OutfitAuraChangedEvent` / `lym` tag **1** left this list on 18 November 2026: it is
mapped as `AuraEmoteId` and carries the character's main aura, absent for none. Seen in
game, the client reads it as the aura «Activer automatiquement mon aura de face» shows:
with the value omitted, facing the screen never showed one.

`InitialPresentationMessages` and the relevant send/build sites link to this section.
After-selection construction reads no manifest rows, copies no captured extras and
has no legacy-send callback. Its whole `afterCharacter` block is excluded before
reference payload construction, including unknown future aliases. The ignored
quest-objective updates, title-selection error and recorded cosmetic inventory do
not schedule initial sends either.

The renewed August-build MCP audit classified properties **204601, 192571, 201227,
201206, 204297, 204236 and 204465** as indeterminate: no use witness with incomplete
native caller coverage. That is the recorded native finding; **unused/omit** is the
explicit outbound policy applied to it. No new semantic names or bindings were
invented for these fields. Unmigrated feature evidence below remains historical
documentation rather than a requirement to add compatibility paths.

## Tax collector attack

The old August `hld` writer put the collector UUID in string tag **2**. MCP classified property
**192889** as indeterminate (no use witness, incomplete native caller coverage). Following the
[omission policy](#after-selection-omission-policy), `TaxCollectorAttackedEvent` sends coordinates
and both name IDs only. The next `TaxCollectorStateUpdateEvent` identifies the collector by UID.

## Welcome-settings omission policy

`ConnectionProtocol.SendWelcomeAsync` constructs `ServerSettingsEvent` directly
through the owning session's codec: arena leave-ban time **30**, `Classical` server
type, free autopilot enabled, mono-account disabled, community **0**, and the
session's launch language. Community is not a subscription or character-limit marker.

The former `BuildHoy` wrote **200** to unmapped int32 tag **7** unconditionally.
The **12 November 2026** decision explicitly omits this field from welcome settings,
extending the indeterminate-field outbound omission policy to this send. Direct
construction does not preserve that historical value or assign it a semantic name.

MCP bootstrap and native classification were rechecked against **jondo-11-08-2026**:
tag 7 / `fnaz`, property **193271**, backing field **263162** remains **indeterminate**.
No usage witness was found, with incomplete native caller coverage. Omission is an
outbound policy decision, not proof that the field is globally unused. Real-client
welcome/selection acceptance remains to be checked.

## 1. Populated but unused in the inspected client flow

### Marketplace offer list, seller quote and purchase receipt

The equipment-market capture (E) cited in [MarketplaceHandler](../Jondo.Unity.Server/Handlers/MarketplaceHandler.cs)
contains three non-default int32 fields that the inspected August marketplace handlers do not consume:

| Owner and field (August property ID) | Capture evidence | What the client forwards to the UI |
|---|---|---|
| `BidExchangerObject` / `kbt.kbs.kbr`, tag **8** (`199721`); path `kbt.3[*] → 8` | E 205: **9** in each ring offer, also present as the outer item type. | The offer-list loops at `0x4e146f0`, `0x4e25880` and `0x4e266a0` read each row's offer UID, item GID, effects and lot prices. None reads the nested type. Keep the mapped outer type. |
| `ExchangeBidPriceForSellerEvent` / `kcq`, tag **3** (`199807`) | E 243: **853**, the ring being priced. | `0x4e1d470` and `0x4e28c60` forward the average and minimum lot prices only. |
| `ExchangeBidHouseBuyResultEvent` / `kcx`, tag **2** (`199842`) | E 219: **3316**, the purchased offer. | `0x4e169d0` and `0x4e1cab0` forward only the mapped `Bought` flag. |

Both profiles send the typed events and omit these extras, with no raw fallback or remap blocker.
`code.identify_decoys` reported **indeterminate** for all three on `jondo-11-08-2026` because native
caller coverage is incomplete. The non-use finding is specific to the inspected marketplace flows.

### Interactive use ended: `InteractiveUseEndedEvent` / `iwi`, tag 3

The default-profile `BuildInteractiveUseEnded` and `BuildGatherFinished` writers used
to put the finished skill ID (for example, **114** for a passage) in int32 tag **3**
(`frru`). The client does not use this field. All use-ended sends now use the typed event:
the default event carries only `ElementId` (tag **1**), and the beta event has no
mapped payload fields. `InteractiveUsedEvent`, which starts the use, still carries `SkillId`.

### Fight entry: `UpdateLifePointsEvent` / `kuq`, tags 1–4

**Live client observation (11-08-2026 build):** During fight preparation, Frida
observed the same `kuq` instance at decoder return and handler entry. Its four
int32 values were `1: 3059`, `2: 445` (presence bit set), `3: 0`, `4: 5228`.
Only tag 2 has explicit presence; the decoded zero for tag 3 does not establish
that it was sent on the wire.

**Client use:** The main-thread handler `ees.wvf` (`GameAssembly.so` RVA
`0x4c1bf90`) loaded the character service from `this` and cleared `esi` without
reading or forwarding the message argument in `rsi`. The trace confirmed its call
to the HP regeneration-stop routine `eet.xbg` at `0x4c1bf9c` and its `true`
return. The event triggers that routine; none of the four payload values is used
by this handler. All four fields remain unmapped: native caller coverage is
incomplete, so use elsewhere in the client remains indeterminate.

**Outbound decision:** Fight entry sends an empty `UpdateLifePointsEvent`
(`kuq` in `3.6.10.10`, `kvo` in `3.8.1.2`) between server time and known zaaps.
The event itself still stops roleplay regeneration. The payload values are omitted
under the outbound policy, with no raw fallback. The live audit above applies to
the August build; the same construction policy applies to both profiles.

### Koliseo registration and friendly duel results

Typed delivery omits these four fields on all three profiles. The capture tags below
belong to `3.6.10.10`.

| Event | Capture evidence | Typed construction |
|---|---|---|
| `ArenaRegistrationStatusEvent` / `lsx` | [Queue status](../Jondo.Unity.Tests/Combat/PvpTests.cs#L206-L215) carries the arena type in tag **4**: **1** while searching and **2** on departure in separate captures. | [Queue notifications](../Jondo.Unity.Server/Network/ArenaMessages.cs#L34-L36) supply only `Registered` and `Step`. |
| `PlayerFightFriendlyAnsweredEvent` / `hpv` | The [captured results](../Jondo.Unity.Tests/Combat/PvpTests.cs#L48-L57) carry the challenger ID in tag **1** and the challenged player ID in tag **4**. Tag **3** is true on acceptance and absent on refusal. | [Both participants receive only `FightId`](../Jondo.Unity.Server/Handlers/ChallengeDuelHandler.cs#L35-L46) for either outcome. |

**Client use (`jondo-11-08-2026`):** Decompilation and P-code show that all four `lsx`
handlers (`0x515a530`, `0x515d970`, `0x515feb0`, `0x51609f0`) read `Registered`
(tag **1**) and read `Step` (tag **3**) only when `Registered` is false. Otherwise
they use step zero. They forward only the registration flag and resulting step.

The `hqc` offer handler (`0x4ed2c70`) stores the pending fight ID. All three `hpv`
handlers (`0x4ed65b0`, `0x4edb1f0`, `0x4edcf70`) read only `FightId` (tag **2**)
and dispatch a parameterless notification when it matches the stored ID. Neither
event's handlers forward the original message.

No direct callers of the four getters were found. `code.identify_decoys` reported
**indeterminate** for all four fields because native caller coverage is incomplete.
The non-use finding applies only to these inspected flows; native use on `3.8.1.2`
and `3.8.2.5` remains unverified.

### Gift description: `jtg.jtf.jte`, tag 6

Stable owner: **GameActionItemContent**. Wire type: `string`. From
**GameActionItemListEvent** / `jtg`, the payload path is
`3[*] → 1 → 6`: gift group, content, description-like string.

- **Historical capture:** the removed `afterConfirm` gift list contained non-empty
  tag-6 strings, including the second and third gift groups. The block is retired
  rather than retained as a production source.
- **Historical code:** `GiftHandler.BuildList` wrote `gift.Description` through
  `StrIfNotEmpty(6, ...)`. That raw builder is removed. `GiftMessages` now supplies
  only titles, item previews and redemption IDs from current account gifts;
  descriptions remain stored but are omitted from semantic sends.
- **Client finding:** the registered gift receiver consumes content title and
  item previews, plus group redemption IDs. It constructs a `GameActionObject`
  holding those values rather than retaining the original content message. The
  inspected conversion/UI paths do not consume the tag-6 description.
- **Decision:** this field is explicitly excluded from client-used semantic
  remapping. Its exact semantic name need not be invented. The finding is bounded
  to the inspected gift flow, not a global decoy classification.

The non-empty historical text does not reopen this field as a semantic-remap gap
or require a compatibility member in newly constructed messages.

### Guild-hall selection boolean: `jqj`, tag 1

**Unused by client for Jondo's outbound construction**, by the **13 November 2026**
decision. Omit this boolean from new semantic sends; it is not an outstanding
field-remapping task. Preserve the selected-empty guild-hall selection branch.

- **Wire path:** `MapComplementaryInformationEvent` / `jss`, tag **4** →
  `MapComplementaryGuildInformation` / `jry`, branch **3** → `jqj.fupf`, boolean
  tag **1**, property **198365** in the August build.
- **Historical code population:** the removed `GuildProtocol.BuildHallVisit` wrote tag 1 as **true** when
  `own == false && mayChoose == true`; false is omitted. `mayChoose` is the local
  builder's label, not an established semantic field name.
- **Client finding:** the inspected map handler **158876 / `0x4cfbb70`** sets
  guild-hall state **3** from the selected branch without reading the boolean.
  `MapInfoUI.OnClickBtnGuildHall` **139141 / `0x6366640`** enables "Choose guild hall"
  from that state, independently of the boolean. No gameplay/UI use was found;
  the references found are generated protobuf operations and accessors.
- **Evidence boundary:** native classification remains **indeterminate**, with
  incomplete native-call coverage. "Unused" is Jondo's explicit handling decision
  based on the inspected client flow, not proof of global non-use. No boolean
  meaning, polarity or cross-version field correspondence is inferred.

The sibling `jrn` payload's three rendering fields are now mapped in Jondo; see
[guild-hall customization correspondence](game-protocol.md#upstream-guild-hall-customization-mapping).

## 2. Populated scalar payloads with type-only recognition

These message identities are named, but the listed payload fields are not
semantically mapped. Recognizing a message type does not establish consumption
or meaning of its scalar.

| Message / wire identity | Field | Non-default population evidence | Client-use finding |
|---|---|---|---|
| OrnamentSelectedEvent / `hif` | Tag **1**, int32 | **Documented capture measurement:** **135** in the retired entry reconstruction. The typed event encodes to an empty payload. | **Unused/omit** under the [after-selection policy](#after-selection-omission-policy). Native finding: no positive business consumer; indeterminate caller coverage. |
| CommunityChannelEvent / `hou` | Tag **1**, int32 | **Documented capture measurement:** **2** in the retired entry reconstruction; the 15 November emulator reply carried **1**. | **Omitted** at both entry and request-driven owner sends. Renewed MCP classification remains indeterminate, with no use witness and incomplete native caller coverage. |
| TitleSelectionErrorEvent / `hii` | Tag **1**, enum | **Documented capture measurement:** numeric value **2** in the retired entry reconstruction. | A registered handler exists, but inspection did not establish a message-rooted load of this enum into logging/gameplay state. |
| TitleSelectedEvent / `hid` | Tag **1**, int32 | **Historical code:** the retired `BuildTitleUpdated` wrote a nonzero title ID unless `Wardrobe.None` (0). The 15 November emulator capture carried **77**. This is local producer/traffic evidence, not an official-server capture value. | **Omitted** under the [wardrobe construction policy](#wardrobe-construction-policy). Renewed MCP review remains indeterminate, with no positive business-use witness. |

The later reviewed exports bind this field as `TitleSelectionErrorEvent.Reason`
(`TinselSelectError`: Undefined, Invalid, Already) on both Game profiles.
For `hou`, neither acknowledgement semantics nor a `community` field mapping is
established. Incomplete native-call coverage prevents a global non-use conclusion
for these scalar payloads.

Map entry and the `hos`-driven owner reply construct `CommunityChannelEvent()` directly
and omit tag 1. This is an explicit type-only outbound policy; the native-use finding
remains indeterminate and no field name or acknowledgement meaning is inferred.

**Handling:** apply the omission policy above rather than retaining ornament
values in compatibility sends; the aura is mapped (`AuraEmoteId`, see above). `hii` value 2 is not successful initialization
state; no title-selection error is generated at initial entry. Do not introduce
scalar names solely from the surrounding message name or builder parameter.

## 3. Non-default data with unresolved client-use or field semantics

| Owner / field | Non-default population evidence | Current finding |
|---|---|---|
| ServerSettingsEvent / `hoy`, tag **7**, int32 | **Historical code:** the removed `BuildHoy` wrote **200** unconditionally. | **Omitted** under the [welcome-settings policy](#welcome-settings-omission-policy). Native finding remains indeterminate; this is not an active remap task or a client-unused classification. |
| SocialEmblem / `lld`, tag **4**, int32, in alliance identity | **Code:** `AllianceProtocol.Block` writes stored `AllianceStore.Alliance.EmblemBackgroundShape` when nonzero for legacy prism and conquest writers. This is conditional code evidence, not an official-capture population claim. | The August contract represents tags 1/2/3/5; tag 4 remains unmapped. Renewed MCP classification is indeterminate with incomplete native caller coverage. Typed [alliance management](#alliance-management), collectors and map actors omit it. |
| QuestFinished / `idr.idq.idp`, tag **1**, int32; root path `3[*] → 1` | **Historical code:** the removed `QuestProtocol.BuildJournal` wrote **1** for each finished quest. Its capture description recorded the same shape; historical payload fixtures are retained in [`QuestStateContractTests`](../Jondo.Unity.Protocol.Game.Tests/QuestStateContractTests.cs). | **Omitted** under the [quest-journal construction policy](#quest-journal-construction-policy). Native finding remains indeterminate; the count-like interpretation is not a reviewed binding. |
| ConfigurationEvent / `krj`, tag **1**, message | **Documented capture measurement:** the retired entry reconstruction contained the non-empty message `{1: 30, 2: 5, 3: 300}`. | **Unused/omit** under the [after-selection policy](#after-selection-omission-policy). Native finding remains indeterminate. The sibling guild configuration at tag 2 is constructed from server policy. |
| InfiniteDreamMonster / `izg.izf.ize`, tag **3**, int32; root path `3[*] → 3` | **Historical code:** the retired bestiary writer populated it from the fighter's level. | Omitted from the typed snapshot. The inspected native conversion did not establish its individual use/meaning. |

The separate root scalar `izg.17` is resolved: the reviewed exports bind `InfiniteDreamStateEvent.Life` (November `jaq.19`), populated from `sueno.Arena`.

The quest investigation found no positive native-use witness for QuestFinished
tag 1 / `fowh`; its count-like interpretation remains a historical lead. Other
quest extras also remain raw-only: QuestsEvent optional int64 tag 2 / `fown`,
QuestActive int32 tag 1 / `fpal`, and QuestActiveDetails int32 tag 3 / `fpah`.
These are historical native findings, not grounds to infer semantics from wire shape.

For configuration, the mapped guild settings at root tag 2 have positive client
use. The independently populated outer tag-1 branch and extra nested guild-activity
tag 7 are **unused/omitted** under the after-selection policy.

Outfit tag 4 / `gdxi` and cosmetic-inventory tags 1/2 / `gdnx`/`gdny` had
indeterminate native findings in the historical audit. These findings do not
require compatibility members in new construction. Mapped optional title,
ornament, aura and skin values still distinguish absence from present zero.

These population/compatibility records document historical evidence and the
explicit outbound construction policies above. They do not designate outstanding
remap tasks.

**Handling:** the after-selection fields are omitted under the explicit policy above;
no compatibility path is introduced for them. Other rows retain historical producer
and native findings for their feature scopes. Builder labels such as `Arena` and
`Level` do not independently prove protocol semantics.

### Delayed action finish: `DelayedActionFinishedEvent.DelayedActionType`

**Population (historical server code):** When a travel item triggered a delayed use,
`TravelItemHandler.SendDelayedUseAsync` sent `ObjectUse` on both the start and the finish
in the August and November profiles (`247d6bf3`). In August this wrote the non-default
value **1** to `hpq.fnds` (tag **2**). This is evidence from Jondo's writer, not an
official-server capture. December previously skipped the notification pair.

| Game profile | Finish event | Mapped `CharacterId` | Unmapped enum fields on the finish |
|---|---|---|---|
| 3.6.10.10 / .11 | `hpq` | `fndr`, tag 1 | `fnds`, tag 2 (formerly `DelayedActionType`) |
| 3.8.1.2 | `hpx` | `fpss`, tag 2 | `fpsr`, tag 1 (formerly `DelayedActionType`) |
| 3.8.2.5 | `hqh` | `fraq`, tag 4 | `fran` and `frao`, tags 1 and 2; neither was bound as `DelayedActionType` |

**Finding and decision:** The reviewed exports bind only `CharacterId` on the finish.
For August, `code.identify_decoys` classified `fnds` (property **193342**) as
**indeterminate**: no client-use witness was found, and native caller coverage was incomplete.
The field remains available to raw decoders. On all three profiles,
[travel item use](../Jondo.Unity.Server/Handlers/TravelItemHandler.cs) sends the action kind
on `DelayedActionEvent` (start) and only the character ID on `DelayedActionFinishedEvent`.

### Party invitations

The `Grupos` invitation and refusal captures and former party writers populated four
fields outside the reviewed contracts:

| August message | Tag | Property | Former value |
|---|---:|---:|---|
| `PartyInvitationEvent` (`ijz`) | 1 | 195096 | Guest character ID |
| `PartyInvitationEvent` (`ijz`) | 3 | 195098 | Capacity (8) |
| `PartyInvitationDetailsEvent` (`ilb`) | 4 | 195212 | Inviter ID |
| `PartyInvitationCancelledForGuestEvent` (`ilo`) | 2 | 195280 | Inviter or cancelling player ID |

August `code.identify_decoys` found no use witness with incomplete native caller coverage:
all four fields are **indeterminate**. The typed sends omit them on all three profiles.
The invitation still identifies its sender, details include the inviter's name, and the
separate cancellation event for party members identifies both guest and canceller.

### Party leader position: `PartyLeaderPositionEvent` / `ikv`, tag 1

**Population:** On Game `3.6.10.10`, the former `PartyFollowProtocol.BuildLeaderPosition`
writer sent the leader’s character ID in int64 tag **1** (`fpwf`). The default-build
captures retained in [`PartyFollowTests`](../Jondo.Unity.Tests/Network/PartyFollowTests.cs) include it.

**Finding and decision:** Remap’s `code.identify_decoys` on `jondo-11-08-2026` classified
property **195170** (backing field **265998**) as **indeterminate**: it found no client-use
witness, and native caller coverage was incomplete. Leave tag 1 unmapped and omit it from
semantic sends; the reviewed fields are coordinates (tag 3) and cell ID (tag 4). This is not
a confirmed decoy, and the classification does not extend to `3.8.1.2`.

### Fight placement: announcement and join summary

**Code evidence:** Before the participant placement board was migrated, its
[raw builders](../Jondo.Unity.Server/Network/FightProtocol.cs) populated the
following fields on Game profile `3.6.10.10` (also used by `3.6.10.11`):

| Owner / field | Historical Jondo write | August property ID |
|---|---|---|
| FightStartingEvent / `kam`, tag **3**, int64 | `BuildFightAnnounced` wrote `fight.DefenderLeaderId` on every placement announcement. For a monster fight, this was the group's contextual ID. | `199577` |
| FightJoinEvent / `kaa`, tag **2**, bool | `BuildDuelSummary` wrote `true` for duels. `BuildFightSummary` omitted the tag for timed placement. | `199527` |
| FightJoinEvent / `kaa`, tag **3**, bool | Both `BuildDuelSummary` and `BuildFightSummary` wrote `true`. | `199528` |

**Current policy:** The typed participant board omits all three fields. The
`jondo-11-08-2026` native audit found no use witness for any of them, but caller
coverage was incomplete. Their client use is **indeterminate**; the audit does
not establish that omitting the historical values is harmless.

### Fight join refusal

**Capture and code:** In the August dungeon party-search capture, frame 856,
`FightChallengeJoinRefuseEvent` (`jxs`) carries the named fighter's ID in tag 1
(`int64`, property `199219`) and the party restriction reason in tag 2 (16).
`FightJoinProtocol.BuildJoinRefused` wrote both. The typed path sends only the
reviewed `TeamLimitedByMainCharacter` reason to the requester. Omitting the ID
changes outbound behavior: `jondo-11-08-2026` found no native use witness, but
caller coverage is incomplete, so client use is indeterminate. These tag and
property numbers are not evidence for the beta profile.

### Spectator fight details

The retired August `BuildFightDetails` wrote the fight ID into `jqy` tag **1**
(property **198418**). The inspected handler `Core.fhs.bffv` (`0x52ce370`)
reads the two fighter lists, not that scalar. The August MCP audit found no use
witness, with incomplete caller coverage. The typed reply omits the scalar and
retains the request UID in the response envelope.

### Spectator board

The typed spectator announcement omits the defender ID (`kam` tag **3**) under
the same policy as participant placement. The legacy spectator turn snapshot
wrote the announced round into `jzc` tag **8** (property **199394**). The August
native audit found no use witness and incomplete caller coverage. The typed
board omits that scalar and still sends the current round in the separate
`FightNewRoundEvent`. Neither omission uses a raw fallback.

### Participant reconnect board

The reconnect announcement likewise omits `kam` tag **3**. Its ordinary
`FightJoinEvent` keeps both mapped true flags (`kaa` tags **1** and **4**), with
no countdown, and omits the historical `true` in tag **3** under the placement
policy above. Reconnect uses the same turn snapshot as spectating (omits `jzc`
tag **8**, with a separate round event). Its trailing turn-ready notification
uses the empty typed `FightIsTurnReadyEvent` described below. No raw fallback.

### Combat startup, turn confirmation, and fight endings

The typed opening sequence omits `SequenceStartEvent` / `jto` tag **1** (the former
author ID, property **198700**) and `SequenceEndEvent` / `jwi` tag **3** (the former
sequence kind, property **199065**). It retains the reviewed start kind and the
end's action and author IDs. `FightIsTurnReadyEvent` / `jxh` omits the former fighter
ID (tag **2**, property **199176**) and sends the empty notification. The August
MCP audit reported **indeterminate** use with incomplete caller coverage for all
three fields. The shared typed turn announcement omits `jzc` tag **8** under the
same policy as the spectator snapshot. These are not findings of global non-use.

The typed sequence for declining reentry makes the same `jto` and `jwi`
omissions. It retains the character-death start kind, the death action and
updated timeline, and the closing action and author IDs. If the departure ends
the ongoing fight, the confirmation uses the same empty `FightIsTurnReadyEvent`
as other fight endings, including in-fight surrender and forced defeats.

### Live casts, effects and settlement

The August writer populated these unmapped fields. `code.identify_decoys` classified
client use as **indeterminate** on `jondo-11-08-2026` because caller coverage was incomplete.

- `SpellCastCount` tag 3 (property 198950): cast interval.
- `FightRemovableEffect` tag 11 (property 202689): parent buff ID.
- `GameMapMovementEvent` tag 2 (property 198553): fighter facing.
- `FightActionTackled` tag 1 (property 198913): tackler IDs.
- `EntitySpawnCharacter` tag 2 (property 198639): the summoned double's level.
- `FightExperienceData` tags 8 and 9 (properties 203314 and 203315): both set to `1` in the XP result block.
- `FightPvpData` tags 2, 3 and 5 (properties 203320, 203321 and 203323): the PvP result writer supplied the honour grade, grade floor and current honour, respectively.

## Quest-journal construction policy

The **16 November 2026** journal/followed/marks migration applies the existing
indeterminate-field omission rule. `QuestMessages` constructs the mapped quest
IDs, step IDs and objective pending flags from current character state. Objective
declaration order is retained; dialog parameters are empty and completion messages
remain absent, matching the former journal builder's inputs.

- `QuestFinished` tag **1** / `fowh`, property **194504**, is omitted. The retired
  writer's constant **1** is historical population evidence, not an established
  count field. Its recorded native finding remains **indeterminate**, with no
  positive business-use witness; this migration does not claim global non-use.
- `QuestsEvent` tag **2** / `fown`, `QuestActive` tag **1** / `fpal`, and
  `QuestActiveDetails` tag **3** / `fpah` remain unset. The retired journal writer
  did not populate them. No new names or compatibility fields are introduced.
- Finished IDs are supplied as `QuestFinished` entries. The mapped
  `ReinitializedDoneQuestsId` list remains empty under the existing server policy.
  Standard protobuf encoding omits an empty packed list instead of reproducing
  the old writer's explicit `22 00`; an empty journal event is still sent.

The maintained contracts and these unmapped fields were rechecked through MCP for
**jondo-11-08-2026**. This is direct construction under the documented policy, not
a lossless reproduction of the legacy finished-entry bytes. Independent fixtures
separate historical raw retention from intentional semantic omissions and empty
packed-list normalization. Real-client journal/tracker acceptance remains pending.

## Spell-book construction policy

The `SpellsEvent` / `hms` conversion explicitly omits the unmapped root boolean at
tag **2** (`fmsf`, property node **193043**) under the user's decision. The former
`ConnectionProtocol.BuildSpellList` populated it unconditionally with `Var(2, 1)`;
this is historical local-producer evidence. Bounded August native analysis found no
positive business-use witness and reported incomplete native caller coverage. Its
status remains **indeterminate**, rather than proven unused. The historical
damage-preview hypothesis is not an established semantic meaning.

`SpellItem` / `hmw` also has an unmapped boolean at tag **2** (`fmsq`, property node
**193054**). It has a positive native-use witness through `Core.bf.nra` at RVA
**`0x497a280`**. The former spell-list writer never populated it, so current direct
construction retains its default **false**; no true-valued capability is claimed.
Both findings are build-local to **jondo-11-08-2026**, verified through MCP bootstrap,
field references and decoy classification. `SpellMessages` constructs only the
reviewed human/mutant lists, IDs, grades and opaque `SpellType` variants.

## Map snapshot construction policy

Direct roleplay map snapshots and typed actor appearances/refreshes—including
standalone collector/prism placement, restoration and conquest redraws—construct
only the reviewed semantic fields. In particular:

- `SocialEmblem` / `lld` tag **4**, property **203185**, remains indeterminate:
  renewed `jondo-11-08-2026` MCP classification found no positive business-use witness
  and reported incomplete native caller coverage. The source column's historical
  `EmblemBackgroundShape` label is not a new semantic name. Direct map actors omit
  this field; tag **2** remains the reviewed background shape supplied by the existing
  `EmblemSymbolColor` column, independently of that omitted slot.
- `MapComplementaryHavenBagInformation` / `jqd` tag **3**, property **198342**, also
  remains indeterminate under the same MCP check. The legacy `HavenBagInfo` writer
  populated it from `Merkasako.Rooms`. Direct map snapshots omit it. Tag **4**,
  property **198343**, has the same indeterminate classification and was not populated
  by that writer; no type-only child or gameplay value is invented for it.
- The haven-bag values are **room ID at tag 1** and **theme at tag 2**, as the legacy
  writer had them: with the theme at tag 1, the 3.6.10.11 client's haven bag menu
  ticked the room numbered by the theme and no theme. Direct snapshots supply the
  actual theme and current owner's room. Owner ID/name/level retain their own presence,
  including an absent character-basic complement.

These are explicit outbound omission/construction decisions for the migrated map
path, not proven-unused native classifications or claims of lossless legacy-byte
reproduction. They follow the handoff's omission rule for indeterminate values;
population alone does not reopen a field-remapping task. The direct world prism list
also follows this emblem policy. Alliance defence, incremental prism, equipment/crystal
and haven-bag feature serializers remain separate migration work.

## Prism-list construction policy

`PrismHandler.OnWorldEntryAsync` constructs `PrismListEvent` / `ife` directly from
current prism/alliance stores through `PrismMessages`, using the owning session's
codec. It deliberately omits `PrismLocalizedInformation` / `lhm` tag **5** (`gbbt`,
property **202746**, backing field **277721**) under the indeterminate-field policy.

- **Historical local population:** `PrismProtocol.Information` writes the alliance's
  UUID at tag 5 for world lists and other prism information. This is producer evidence,
  not a semantic name or proof that the client consumes this duplicate string.
- **Native review:** the **16 November 2026** `jondo-11-08-2026` MCP bootstrap confirms
  that tag 5 remains unmapped. `code.identify_decoys` found no business-use witness and
  reported incomplete native caller coverage; its classification is **indeterminate**.
- **Construction decision:** omit the localized tag-5 string, with no raw fallback.
  Retain the reviewed alliance UID under `PrismInformation.alliance_information`.
  Nested alliance emblems use reviewed tag 2 and omit indeterminate tag 4 under the
  map snapshot policy above. This is an omission decision, not globally proven non-use
  or a claim of lossless legacy-byte reproduction.

Foreign views omit both owner-only crystal fields. Own views retain optional zero
remaining crystals and a present crystal → inventory → empty item when no crystal is
equipped; those nested wrappers are not omitted with the duplicate UUID. Equipped
crystals use semantic item effects and checked int32 synthetic item UIDs. Other
unmapped list/crystal fields were not populated by the retired world-list path and
remain unset; no gameplay meaning is inferred for them.

## Wardrobe construction policy

The **17 November 2026** wardrobe/cosmetic migration constructs `hhy`, `lwt`, `lyt`,
`lym`, `hid`, `hif` and `lxc` directly at the owning entry/announcement send sites.
It follows the existing indeterminate-field omission rule and corrects one source
assignment using the reviewed August contract:

- `Outfit` / `lzc` tag **11** is **`head_id`**, property **204662**, backing field
  **280676**, offset **92**. The former writer's `outfit.Number` was a server sorting
  ordinal, not a head identifier. Direct outfits supply the live character head or
  saved head, falling back to the character head when the saved head is nonpositive.
  The typed window, draft, equip and creation messages share this semantic outfit factory.
  `Number` continues to determine store/list ordering only.
- MCP bootstrap for **jondo-11-08-2026** reconfirmed the head mapping. Native
  conversion `Core.lk.biw` at **`0x622fc60`** loads `lzc.feol` into its outfit state;
  P-code records the offset-92 load at **`0x622ff2a`**. This corroborates client use
  and does not establish a separate ordinal field.
- `TitleSelectedEvent` / `hid` tag **1** (`flzt`, property **192563**, backing field
  **262071**) remains unmapped. Renewed `code.identify_decoys` found no use witness
  and reported incomplete native caller coverage: **indeterminate**, not proven
  global non-use. Send an empty semantic notification under the omission rule,
  including when a title is worn. The mapped outfit title and actor title option
  remain populated from actual character state.
- Send `lym` with the main aura ID when present and `hif` empty. Supply only
  the owned identifier plus mapped look for `lxc`. `Outfit` tag 4
  and cosmetic inventory tags 1/2 were not populated by the retired list builders
  and remain unset. No new semantic fields or bindings are introduced.

Outfits retain worn-first/store order, the current-outfit copy, UTC-formatted stored
creation date at `LastModified`, body/idle fallback, plain RGB palette values,
recursive appearance looks, hidden slots and garment templates. Zero source aura,
title and ornament values remain absent optional fields; optional skin values are
not invented. Missing palette data stays absent. No lossless reproduction of the
historical ordinal/title-scalar bytes is claimed.

Cosmetics retain account unlock/collection order, effects and minimum quantity one,
with checked int32 item UIDs. Empty lists are still replacements. Storage read
errors retain each store's existing log-and-partial/empty policy; propagated source,
codec and own-send failures stop subsequent delivery. Targeted real-client wardrobe
and cosmetic acceptance and a fresh traffic capture remain pending.

## Guild-roster and startup-social construction policy

The **17 November 2026** migration constructs `jgu`, `hou`, `kqg` and `koj` directly,
with no raw projection/fallback. The **11-08-2026** export supplies the `GuildMember`
bindings for achievement points, history (weekly/total guildatons), mood smiley,
haven-bag sharing and notes. Present-empty history/note/status wrappers are retained.
The historical guild-member tag **3** constant **3** remains indeterminate and is
omitted. Tag **4** (`MoodSmileyId`) has no roster source and stays at the protobuf
default. Note tag 3 stays unset too.

Direct rosters also correct the legacy writer's social-field assignments using the
reviewed `SocialMember` contract: actual **account at tag 4**, **gender at tag 9**,
**join date at tag 10**, and actual offline/roleplay/fight **state at tag 3**.
This deliberately does not reproduce the reversed date/account or offline-as-gender
bytes. Incremental guild updates/cards remain separate legacy consumers.

Community tag **1** remains unmapped (property **193247**, backing **263124**).
Renewed classification found no business witness and incomplete caller coverage;
omit it in the request-driven notification as at entry, without inferring an
acknowledgement meaning or claiming global non-use.

Friend and acquaintance lists use the same export's semantic contracts. The
source's populated fields are supplied directly. Bound fields without a source
value are absent or default; the remaining unmapped fields stay raw-only. Targeted
real-client acceptance and a new capture remain pending.

## Alliance management

Core requests and broadcasts share the world-entry projections. August field numbers below
are historical evidence, not instructions to apply those numbers to other profiles.

- `SocialEmblem` uses the background shape in tag 2 (historical `EmblemSymbolColor` column).
  The combined editor sender `0x5275ca0` populates tags 1/2/3/5. New alliances initialize the
  unbound tag 4 slot to zero; editing an existing emblem preserves that stored slot.
- The old recruiter notification `mbq` wrote the inviter name at tag 2. Property 204926 was
  indeterminate with incomplete native caller coverage. Send only the recruited name and
  invitation state. The invitee still receives the recruiter name in `mbs`.
- Member updates follow the same `SocialMember` contract as the insider sheet: account at
  tag 4, enrollment at tag 10, no invented hours-since-last-connection from achievement points
  at tag 1. The old optional tag 5 constant `-1` is omitted. The outer AvA role still uses `-1`
  when absent. Directory facts use the rank case instead of the social-member case.

## Keeping the inventory reproducible

The capture-derived entry reconstruction has been deleted with its loader.
Measurements retained above are documented historical capture evidence, rather
than links to a current runtime or test fixture. In that reconstruction, the outer
`payload.n = 2` was not another field of the named protocol payload. Paths in this
document start inside the message body. Repeated-entry markers such as `[*]` mean
each element, not a wire tag.

For each addition, record a non-default value or an explicit conditional
construction path, link the population source, and cite the client-use finding
separately. Preserve whether the evidence is a checked-in capture reconstruction,
a documented capture measurement, or local code. Do not turn a code-derived value
into an official-server capture claim.

Stable projection and raw wire parsing have different retention guarantees; see
[`game-protocol.md`](game-protocol.md#using-the-codec). Recording one of these cases
does not itself change replay, construction, omission policy or protocol bindings.
