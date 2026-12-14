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
up for sale remain listed. The owner menu no longer offers an unrelated free
copy as "Acheter" but still allows buying a real third-party sale.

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
200 character from explicitly searching low-level dungeons. The existing
client's *random-search* `kke.f2` is empty in the measured capture, so an
independent UI level bracket on a **level-200 character** may not be
transmitted: that particular client-side scenario is still awaiting a packet
capture and should not be represented as definitively fixed.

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
