# DOFUS Unity — Discord bug reports (14 Dec 2026)

This is a focused contribution based on upstream `main`, without any PTS account,
database, native client binary, temporary QA ports, test access keys or private
runtime configuration. Production/PTS game processes were never replaced.

## Corrections

- **Party HP display:** emit updated native group member sheets after combat
  damage, healing and deaths, using current fighter HP/max HP rather than the
  pre-combat value; outside combat use the character's current resting HP.
  This fixes the party portrait life bar staying at full health.
- **Real equipped pet visibility:** when a pet is actually equipped in inventory
  slot 8 and there is no cosmetic pet override, compose a companion subentity.
  Respect hidden pet appearances. Refresh the actor look after completing
  movement, when the client may lose that subentity.
- **Equipment sets:** requesting preset information is read-only. Browsing
  another saved set must not silently overwrite its equipment with the
  currently worn set. Explicit save/use routes retain their semantics.
- **Astrub silver Dofus:** after earning the four prerequisites to achievement
  1679, talking to NPC Rathrosk (4443) in the council room [4,-19] sets a
  durable, specific criterion for the final objective 5379. The standard
  achievement claim is still used to receive the silver Dofus (item 19629).
  Rathrosk is visible for this eligible final conversation.
- **Pandala → Aerdala:** restore both directions of the two neighboring
  Village/Aerdala transition edges at x=19 and x=20; original targets in
  the captured map scrolls do not exist in current MapPositions.

## Validation in isolated QA

- Builds: compiled the server successfully on the pinned clean upstream PR
  branch; focused xUnit/QA suite results are kept outside the repository.
- Native private DOFUS client, normal-role QA character, separate SQLite
  databases, separate Windows desktop, no foreground stealing:
  * Wore a real pet; its subentity appeared beside the player.
  * Fed a pet with 3 enriched croquettes through the real wire endpoint;
    its experience/level increased and the croquettes were consumed. The
    *existing* feeding implementation passed; this did not require a separate
    production feeding patch.
  * On [8,-18], killed two enemies, ended the turn and returned to the world
    without reconnecting. The reported intermittent freeze **did not
    reproduce** with this two-enemy case; it is not claimed as fixed.
  * Tested Pandala Village -> Aerdala using the native map-change protocol.
    A physical staircase click was not independently confirmed.
  * All four prerequisite Astrub achievements and real NPC talk: server logged
    "earns 1679"; native chat displayed the unlocked achievement. The silver
    Dofus is obtained by separately claiming the achievement, not by an
    immediate NPC item grant. Full GUI reward-claim replay remains to do.
- Automated tests cover the saved-set switch/read-only retrieval, pet
  appearance precedence, Pandala borders, pet growth and silver achievement
  criterion/reward one-time claim.

## Not in this PR

This contribution does not declare global combat freeze resolution or any
upstream parity percentage. Intermittent combat bugs and every native client
animation/interaction require additional reproduction.
## Additional player reports, same day

### Astrub house near the zaap ("My house" plus "abandoned / for sale")
The original house snapshot included each owned instance **and** the next free
instance of a multi-instance building. A character who had already bought a
copy consequently saw "Ma maison" alongside "Maison abandonnée – En vente".
`MapHouseMessages.OnMap(mapId, viewerAccountId)` now suppresses unowned
copies in an owner's own map snapshot; genuine houses another owner has put
up for sale remain listed. The menu intentionally still permits buying a
separate free copy of that building (or a genuine third-party sale), as the
existing multiplayer house-flow test requires; only the misleading map
plaque/tooltip presentation is filtered for the owner.

**Native DOFUS verification:** normal role QA account, separate desktop, map
191105026 [5,-18], purchased one "Petite maison de cité d'Astrub" via the
native two-stage confirmation at **1,500,000 Kamas**. Character wallet
5,000,000 -> 3,500,000 Kamas; SQLite `Houses` contained exactly
`(191105026, 514829, instance 1, account 1, price 0)`. Hovering that
door displayed **"Ma maison" only**, with no abandoned/sale caption. The
other unowned door on that street still correctly displayed its sale text.
Captures: `native-own/play-proofs/house-bought-confirmed.jpg`,
`house-rightdoor-hover.jpg`, `house-leftdoor-hover.jpg` (QA only).

### Level 10/20/30 group finder entering level-200 dungeons
The matchmaker originally checked only `Dungeon.MinLevel`, which can be
much lower than the listed `Dungeon.OptimalLevel`. The eligibility filter
now additionally caps the dungeon's optimal level to the lowest party member
level +20 (at most 200), both on search and on ready-check acceptance.
Tests cover level 10, 20, 30, 100, 200, dungeons suitable for these levels
and a mistakenly low-minimum level-200 dungeon. It does not prevent a level
200 character from explicitly searching low-level dungeons.

**The actual selected-bracket bug was found and corrected separately.**
The client's DOFUS 3.6 schema defines random search as `kke.f2` (`kkb`),
whose nested `f2` contains **repeated `kjz` level-tier enums (0..10)**.
Our original implementation discarded the entire nested payload and
searched **every auto-group dungeon**, even when players had selected only
low tiers. It now parses both packed and unpacked tier values and selects
only dungeons within the requested tiers. The server's candidate list
therefore does not include level-200 dungeons when only tiers 1/2/3 are
specified, even for a high-level character. Empty/invalid tier selections
return `EmptySlice` rather than silently expanding to all dungeons.

The exact UI tier-to-level mapping is inferred as ten successive 20-level
bands (1..20 through 181..200); this mapping must still be compared with a
native group-finder UI capture before declaring pixel-/behavior-perfect
official parity. The first historical random search packet `kke.f2 = {}`
did not include selected tiers, and cannot establish what the client sends
for every selection.

### Missing portal and ladder interactions
The game client has the source elements, but the authored teleport routes
were absent. Authored native interactive skill 184, type -1, on:
- Dimension Obscure [3,7], element 521353 (gfx 68677), -> [3,4],
  map 121637890, cell 282.
- Its [3,4] matching portal 521354 -> [3,7], map 121637892, cell 282.
- Sanctuaire des Dragoeufs [-4,24], element 517271 (gfx 51819),
  -> the neighboring map layer 84411392, cell 217.

All three transitions were activated on an isolated **native DOFUS client
connected to a private test server**, not merely mocked API responses.
The native client exposed skill instances 531353, 531354 and 527271, and
the authoritative player's map changed to each expected destination with
no reconnect. Test trace `new-1214/native-portal-ladder-results.log`,
and game screenshot `native-own/play-proofs/dragoeuf-ladder-after-qa.jpg`.

**Destination caution:** the three destinations were inferred using
map layers, matching graphics and walkable cells. They work mechanically
and are recorded as inferred, not as verified official routes. Full
Ankama-comparable player-path validation remains necessary.

### Regression results
Clean branch `fixes/discord-bugreports-20261214` from current upstream
`main`: **54/54** focused House / Matchmaking / Teleport tests passed,
0 failures, TRX saved outside the repository under
`D:\DofusInfinite\Maintenance\QA\bugreports-20261214-0618\pr-clean-test-root\results\additional-reports-4.trx`.
Prior focused bug reports: 38/38 pass; pet look: 7/7 pass.

All client, server, database and test credentials used here are in the
QA-only directories. No PTS launcher, production database or player client
was modified for these tests.

Additional focused regression run after the packet decoder correction:
**52 / 52** Matchmaking / House / Teleport tests passed, 0 failures, log
`new-1214/random-bracket-restoration-tests.log`, result file
`pr-clean-test-root/results/random-bracket-restoration.trx`
(only isolated QA work directories; these files are not committed).

The random-search selections are now read from the real 3.6.10.10
`kke.kkb` schema. The `kjz` enum uses IDs 0..10; treating 0 as an empty
default and 1..10 as successive 20-level brackets is an inferred mapping
pending comparison with a captured native client selecting each checkbox.
The test verifies tiers 1/2/3 exclude optimum-200 dungeons even when their
minimum-level field is misleading. Do not claim the full UI behavior
was replayed on a real 4-player matchmaking session.

### Expedition boss name lookup performance (release-gate finding)

During the full PTS build, the expedition initialization repeatedly called a
translation lookup using `Translations.Key (TEXT) = Monsters.NameId (INTEGER)`.
SQLite could not use the translation primary-key index and performed a full scan
of approximately **339,175 translations per monster lookup**. The lookup now
casts `Monsters.NameId` to TEXT so SQLite uses
`sqlite_autoindex_Translations_1 (Key=?)`, preserving the names returned by
the original query. An automated SQL query-plan regression test prevents a
future accidental table scan. The fix improves PTS startup and complete test
execution without changing players' progress or the database schema.
