# Sidimote quest restoration: validation report

Client version: 3.6.10.11. Local native-client walkthroughs, 6-7 December 2026.

The following results were recorded on the Dofus Infinite branch before
porting the changes to upstream main. Entries below are chronological;
see the final reconciliation for the complete 24/24 result. Travel shortcuts,
a boosted QA character and inferred content are disclosed in the individual
entries. This is completion coverage, not a claim of exact official parity.
The proposed README tally adds 19 to the upstream baseline of 5/24.

| Quest | Native-client validation |
| --- | --- |
| 1871 - La bete interieure | Complete: acceptance, ten collected resources, transformations, encounter, payment and final report. |
| 1874 - Le trou du culte | Complete: six clues, four pages, native cave entrance, cultist victory, page drop, follower escort, final report and both rewards. |
| 1882 - Les goules a zero | Complete: acceptance, all four ten-kill counters, final report and both reward items. |
| 1872 - Allumer le feu | Complete in native client: all six bones (including Meulou fight and loot), Hyrini handover, six separate tomb interactions, final Cronan dialogue and three of reward item 440. |
| 1858 - Le mort dort | Complete: all 11 objectives, ceremony victory, native tavern purchase, prison dialogues, mechanism and final report. Reward item 13491 increased by five. |
| 1859 - Faire le mort | Complete in native client: brewed three Erazal potions from the actual recipe (beer, clover and Draugr jaw), used disguise after both fights, found the cemetery clue, defeated the Bitter Ghost and Vampire Omaniac, all skeleton NPC dialogues, and five of reward item 429. |
| 1870 - Le casse-bonbon | Complete after deploying the source quest content: Liwi offer, full Walter and Gradibus dialogues, real guard pair 4911+4912 victory, native dragoturkey 4913 hair x1, three consumed balloons, sentinel 4914 fight and victory mark, final reports and four reward items (+1 of 1610, 1614, 1611 and 2316). |
| 1860 - Les souvenirs | Complete: all 12 native objectives, cafe return, Drenba/Irene reports, document item exchange and five of reward item 2301. |
| 1861 - Les morts vivants | Complete: all 13 native objectives, laboratory interactive elements, actual Maciens and Nelween combat victories, three later samples, final NPC reports and three of reward item 2321. |
| 1862 - L'entree des artistes | Complete: all 17 objectives, three native clue props, two south trail props, Bwork ambush combat, discovered rooms and lever, cultist dialogues, ritual victory against three Sectarians and three Shushu Rav, final Inspector Gad Jayte report, reward item 13737 x1. |

| 1863 - Champallucination | In progress: real native mushroom gathering, stew, hallucination dialogue chain, acceptance, and 20 Fungus remains from actual combat. Three persisted objectives (12403-12405). Handover blocked by a double debit; corrected, but no final completion or reward claimed. |

## Quest 1882: observed cumulative progress

Eight consecutive victories against native monster groups advanced the four
persisted counters as follows (capped at ten for each objective).

| Victory | 4878 | 4879 | 4880 | 4881 |
| --- | ---: | ---: | ---: | ---: |
| 1 | 1 | 2 | 1 | 2 |
| 2 | 4 | 2 | 4 | 4 |
| 3 | 5 | 3 | 4 | 7 |
| 4 | 5 | 5 | 6 | 10 |
| 5 | 7 | 9 | 6 | 10 |
| 6 | 8 | 9 | 8 | 10 |
| 7 | 9 | 9 | 9 | 10 |
| 8 | 10 | 10 | 10 | 10 |

The final native replies 33441 and 33440 completed the quest. Each of its
reward items (19072 and 19073) increased by exactly three. A subsequent
read-only journal check confirmed that the quest remained completed.
No quest flags or reward items were granted by the test harness.

## Regression coverage and limits

The 59 filtered server regressions passed after the cultist visibility
correction. During the native walkthrough, the first-arrival visibility
problem was reproduced and the quest was completed after exiting and
re-entering the cave. The revised condition was then deployed and tested
with the automated first-arrival regression. A fresh native walkthrough
of that first entrance is still desirable.

The bone-to-tomb mapping in quest 1872 remains **inferred** from the client
geometry and quest guide. All six interactions were performed and the quest
completed in the real client on 6 December 2026. Compare against an official
packet capture before claiming exact parity. The **fork-only** tally in our
README adds verified native completions without changing the upstream tally.

## Brakmar cemetery and prison: native validation

The ceremony encounter and all eleven objectives of quest 1858 were
completed through the real client. Beer 2044 was bought from the tavern
merchant for 20 kamas and consumed in the prison handover. The mechanism
interaction advanced objective 12365, and the final Karl Groucho reply
32870 completed the journal and awarded five of item 13491. Quest 1859
was then accepted; the militant replies 32880, 32879 and 32878 gave one
formula 18837 and completed objective 12367.

Native movement reproduced two disconnected cage landings, westbound
216663046/487 and eastbound 216530950/201. Saved visitor recovery returned
the character from cells 473 and 243 to the corresponding main walkways.
After deployment, both native crossings were observed in the server log:
216530950 -> 216663046 landed on 333 facing 4, and 216663046 -> 216530950
landed on 465 facing 0. These cells were inferred from connected client
geometry and confirmed locally; they are not official packet captures.
Recovery is scoped to the documented cells on the same map, and excludes
characters subject to an actual jail sentence. No quest flags or items
were granted by the QA harness.

The full server build with the first prison correction passed 7,811 tests
(6,582 general, 36 connection, 232 game and 961 server). The subsequent
eastbound data-only correction added eight regression cases; 17 targeted
tests passed, including the cemetery quests and exact arrival recovery.
Both corrections were deployed and tested on the primary local server.


## 6 December 2026: native completion and rewards (latest session)

The QA client was the isolated character Tebesvalidation (character 13825569,
account 188940906). Its virtual input receiver rejected foreground ownership
(focused=False) and never used the user's mouse or keyboard. The client
performed actual dialogue replies, fights, gathering and inventory consumption.
The persisted CharacterQuests journal and CharacterItems inventory were
checked **read-only** before and after each chain. No direct quest-state writes,
item grants or forced-quest completion occurred.

- **1860 (Les souvenirs):** resumed at 12386 after the camp, walked fifteen
  native map transitions to the cafe, completed objective 12386, Drenba
  replies 32921/32920 (12387), then Irene replies
  32927/32926/32925/32923/32924 (12388). The journal became finished
  and the balance of item **2301 increased by five**.
- **1861 (Les morts vivants):** accepted at Penny Sanfleur (3875) after
  re-entering the cafe to refresh dynamic NPC visibility. Cleared room
  interactives 12390-12392, an actual Maciens group fight (12393),
  potions (12394), the real Nelween boss fight (12395), notes (12396),
  sample report (12397), the three regional sample clicks (12398-12400)
  and final handoff (12401). The journal became finished and **three
  additional item 2321** were received. The tiny first- and third-room
  prop hitboxes required calibrated native clicks. The first fight needed
  a controlled restart of **only the dedicated QA client** after an AFK
  turn loop; victory was checked in the real game, not simulated.
- **1872 (Allumer le feu):** resumed with five of the six special bones.
  The real Meulou group on map **155718656** was defeated, giving item
  **18868** and completing objective 12524. Dialogue with Hyrini
  completed 12525; all six tomb interactives on map 171704840
  (cells **187, 191, 348, 513, 496, 312**) individually completed
  12526-12531 and consumed their required bones. Hyrini reply 33577
  completed 12532, and Cronan reply 33563 closed the journal. The
  balance of item **440 increased by three**.

On quests 1861 and 1872, movement between validated objective locations
sometimes used the real client's moderator chat travel command for QA speed.
Consequently, this proves the **objective, combat and reward chain**, not
a complete unassisted journey across every intermediate map. The associated
native scripts and full event log are in the local Maintenance/QA folder
outside the version-controlled repository. These are fork QA results; they
do not modify the upstream maintainers' reported validation counts.


## 6 December 2026: primary server candy balloon hotfix and verified replay

Native QA of quest **1870** exposed that the **primary server's content**
was older than the contribution-branch source: Walter completed the
hair handover without giving any balloons, and the dragoturkey dropped
**two** quest hairs instead of one. This was a deployment mismatch, not a
reason to fake inventory or mark objectives complete.

A targeted, reversible hotfix synchronized **17 exact quest-content
entries** from the source into the active, **single primary server**:
ten NPC dialogue reply records, four obsolete reply-only objective
bindings removed, the sentinel fight's persistent victory mark and
criterion, one duplicate dragoturkey drop removed and the third
sentinel's missing post-balloon opening restored. Four content files
were backed up at Maintenance/Backups/sidimote-1870-pre-hotfix-20261206,
and the final opening had its own additional backup. Other content
entries and every normal player's saved state were preserved.
The built-in content reload command applied both batches live
(1,689 ms and 1,146 ms), without stopping the main server.

For a fresh native replay, **only** the dedicated QA character's
unfinished quest 1870 was forgotten with the normal administrative
quest command. One leftover quest hair from the old double-drop
was removed from the offline QA-only item stack, with the exact
original row saved in a dedicated JSON backup. The real quest
was then accepted again and followed from Liwi to Walter, Gradibus,
the fight against the two guards, the dragoturkey, each of the
three balloon sentinels, the victorious final sentinel fight,
Gradibus' balloon handover and Walter's concluding report.

The client actually awarded **exactly one hair (18856)**,
the three balloons were earned and consumed at the correct moments,
the final fight set its victory mark and the quest was persisted
as finished. All four final reward item balances
(1610, 1614, 1611, 2316) increased **by exactly one**.

All input used the dedicated native QA client through its virtual
background receiver, which rejects input if it owns the foreground.
QA travel shortcuts were used between quest locations; this verifies
the actual objective/combat/reward chain, not every connecting map.
The primary server's live content was reloaded without forcing an
application rebuild or creating a second server.


## 6 December 2026 (later): native completion of 1859 and 1862

**1859 / Faire le mort.** The QA character originally had only objective 12367
done and the formula 18837. In the actual Dofus client, an Alchemist station
(skill 23) was opened with the character's level-200 profession. Crafting the
Nas Orazal / Erazal brew (18836) used the genuine recipe: one Atolmond beer
(16837), five five-leaf clovers (395) and one Draugr Chafer jaw (13097).
The first native craft erroneously placed three jaws on the bench and correctly
returned the game's 'invalid recipe' message. Removing the two excess jaws
made it craft normally. Two additional brews were crafted via the **French
localized recipe search 'Erazal'** and the native recipe-list selection; the
ingredients and every finished brew were counted in the persisted inventory.

The client consumed one potion, generated disguise item 18838 and unlocked
Clictus's real dialogue. A cemetery interactive click (map 171442694,
element 510458) completed 12369, then an actual native victory against the
Bitter Ghost (4892) completed 12370. The disguise was correctly lost after
the fight. A second actually crafted potion restored it for Clictus (12371),
Clikeur (12372) and Clikorn (12373). An actual vampire (4893) fight completed
12374. The third crafted potion restored the disguise once more for Clikorn
(12375) and Clikea (12376). The final reply 32901 closed quest 1859 in the
persistent journal and gave **exactly five item 429**. The test harness did
not write quest progress or bypass either fight.

**1862 / L'entree des artistes.** Actual client acceptance, the three
interactive clues (12535-12537), first report, both south route elements
(12540), live four-Bwork victory (12541), report to the mercenary (12542),
all three discovery maps (12543, 12547, 12570), the inspector report (12552),
tower lever (12571), sectarian introduction (12601), real six-enemy ritual
victory (12572), and final Inspector Gad Jayte dialogue (12573) were
confirmed with persistent objective IDs. The game's real Shushu shield
mechanic required killing the three Shushu Rav before the protected
Sectarians. Only the QA client's virtual input strategy was adjusted.
The character received **one item 13737**. AFK-turn stalls required a
controlled restart of the QA client only; the game and server remained on
their primary instances.

All client input used the background QA pointer (focused=False), never the
user's hardware mouse or keyboard. Travel between quest scenes sometimes
used an authorized moderator teleport, so these results prove the complete
objective and reward chains, not an uninterrupted journey through all
intermediate map passages.


## 7 December 2026: Champallucination restoration and native regression

The QA character Tebesvalidation held exactly 20 real Fungus remains (18812)
and objectives 12403, 12404 and 12405 were persisted. The first handover
reply 32965 was absent because it incorrectly required its own objective
12406 to be complete. After changing the prerequisite to 12405 and hot
reloading the primary server, the real client offered the reply. Selecting
it consumed the 20 remains without completing 12406: the dialogue took
items before the native delivery objective could consume them. Six delivery
choices were corrected to leave consumption solely to the quest engine.
Seven bindings for existing native delivery or talk objectives now specify
order instead of a second completion mechanism. The remaining authored
researcher dialogues, ten Agrypnite gathering sites, Luis Gore encounter,
well interaction and village NPCs were preserved. The final research reply
requires all eleven investigation and delivery objectives and the actual
Luis Gore victory mark. The targeted and broader quest/NPC-dialogue
regression suite passed 426/426. Primary server content was hot-reloaded;
no duplicate server, no user foreground input. The unfinished quest does
not increment the README totals; its final reward (9267 x10) is still
unverified in the native client.


## 7 December 2026: Entretien avec une Vampyre (1875)

Authored the eleven-objective chain using native identifiers: Vanelle's
prerequisite quest, four distinct resident interview marks, the spy and
blood rose, five-room Manor, Anerice's rose exchange, Hinu's garlic,
sanctuary and church, the Count's actual five-enemy encounter, victory-gated
escort and final handover. New NPC cells are inferred from walkable native
map geometry, not an official packet capture. The objective and reward
links use the client catalogue. Six targeted regression tests passed; the
426-test quest/dialogue suite passed before the final two targeted gate
corrections. In the actual background client, quest acceptance, all four
resident dialogues, the spy (12577/12578), the real rose in inventory and
first-room entry (12579) are persisted. The QA character lacked a Manor key
and keyring, so only the admission used a moderator travel shortcut. Four
consecutive native dungeon victories proved the room progression to Anerice.
The remaining boss combat was completed after a reconnect of the isolated
QA client (no foreground input). All five Manor rooms had actual victories,
and the native exit awarded objective 12580. Anerice accepted and consumed
the blood rose (12581), Hinu gave garlic, the real skeleton passage opened
the sanctuary (12582), the old vampire dialogue advanced 12583, the real
church passage advanced 12584, the Count's interior dialogue advanced
12585, and the exterior passage opened the scripted fight against the Count
and four ghouls. The actual combat victory supplied the native escort item
18887. The first capture reply erroneously gave another copy; this was
corrected by requiring the already-earned item and removing the redundant
grant. The native capture reply completed 12586. The real final Vanelle
dialogue consumed one escort item, closed quest 1875 and increased reward
item 19069 from zero to three. A duplicate created before the correction
remains on the QA character; no direct inventory cleanup or fabricated
progress was performed. The corrected capture grant has a regression
assertion; the full fresh chain after the final correction has not yet been
replayed. The completed objective and reward chain is counted once in the
fork's provisional totals; normal key/keyring admission was not tested.
Native proof: 2026-12-07 01:19:53, persisted completion (0, '', 1,
1796602793), reward delta +3, follower delta -1.

## 7 December 2026: Champallucination (1863) completed

The previously consumed remains were recovered through real victories
against eligible Fungus monsters, with recovery loot limited to the native
maps, the outstanding handover objective and a maximum of 20 held remains.
No administrative item grants or quest completion were used. The repaired
handover consumed all 20 and persisted objective 12406. Six native researcher
dialogues and all five resource deliveries were completed, including an
actual solo victory against Luis Gore. The renewable Agrypnite sites now
use a 600-second cooldown with a tested boundary and retain the inventory
caps. Four ordinary and one grilled resources were first gathered in the
real client. After the full test suite and a controlled primary server
restart, two more ordinary and one more grilled were collected from
previously used sites. The restart resets transient harvest state; live
regrowth at exactly 600 seconds was not independently timed. Some other
site hitboxes were not successfully clicked. The final researcher gave
the required Salsepareille, the well consumed it and advanced 12419,
followed by Avatar and Disciple dialogues (12420/12421).
All 19 objectives were validated; at 2026-12-07 01:55:12 the journal
persisted completion (0, '', 1, 1796604912), with reward delta +10 of
item 9267. QA travel used moderator teleportation between maps, including
miniature-village admission; the Rikiki Wand entrance was not tested.
The actual quest interactions, combat, item consumption and final reward
were performed in the isolated background native client. Full publish
regression: 6632 general + 36 connection + 232 game + 961 server tests,
7861 passed, zero failures. Primary server deployed successfully from
verified staged binary with a backup. This quest is counted once in the
fork's provisional totals.

## 7 December 2026: Le bapt?me du feu (1864), partial native validation

Restored all 12 objective bindings and the native quest starter, fishing
rod exchange, Tybaitin, volcano furnace and sword transformations. New
NPC cells and dialogue graph are inferred from native data and Dofus
pour les noobs (https://www.dofuspourlesnoobs.com/le-bapteme-du-feu.html).
The fishing result is deterministic for now; the official unsuccessful
rolls and respawn rate have not been measured. Native client proof: the
quest was accepted at 02:01:33, two real Agrypnites were harvested during
1864, surrendered for the fishing rod, the first water spot yielded the
actual inert sword, and Tybaitin and the furnace map advanced objectives
12422 through 12429. The two previously harvested sites were still on
cooldown before 600 seconds. The native furnace fight exposed an engine
ordering bug: 8865 removes state 56, resolves fixed self-damage, then
restores state 56, but the queued hit saw the restored immunity. Fixed
only fixed self-hits with an explicit earlier removal of invulnerability
in the same spell and no shield at the point of resolution; external
hits still respect immunity. The native spell-chain regression confirms
600 self-damage at melee, zero at a distant end turn and continued
immunity to ordinary attacks. Quest/dialogue suite: 436 passed; targeted
combat regression: 16 passed. The first client furnace attempt did not
win. Final weapon and reward 9263 x10 not yet validated; no count change.


### 1864 — full native-client completion (2026-12-07 02:20:20)

- Deployed the tested furnace engine fix on the primary server; first launcher restart failed and rolled back safely, second deployment succeeded, SHA256 6CEC053987FB31F17CE12E03366A7A972B7384977008711C4E7EF6ABD838E7D6.
- Entire publication suite: 7865 passed (6636 general, 36 connection, 232 game protocol, 961 server); no failures.
- Native combat: quest objective 12430 advanced after the actual furnace victory, using proximity-triggered self-damage, without a damage command. Inert sword consumed, reanimated sword received.
- Travel to 180486656 and real interactive 510920: objectives 12431 and 12432; reanimated sword consumed, flame sword 18853 received.
- NPC 3895, reply 33033: objective 12433 closed the quest, journal (0, "", 1, 1796606420). Reward template 9263 quantity increased from 1 to 11; flame sword retained.
- Earlier objectives 12422 through 12429 were completed in the same journal before the engine repair. QA used moderator map travel shortcuts, and the current fishing success is deterministic rather than the measured official random retry behavior. Thus the complete objective/reward chain is validated, not perfect travel or RNG parity.
- Evidence: Maintenance/QA/live-dungeon-results.jsonl, native-furnace-victory and native-completion-reward.
- Fork tally: Sidimote 16/24; global 724/1976 (provisional upstream baseline).

### 1865 and 1866 - restored candidate (2026-12-07)

- 1865: native client accepted the quest from 3895; objectives 12434–12437 persisted. Absolum gave sacred stalk 18987 (0 to 1), and the priest consumed it (1 to 0). Evidence: Maintenance/QA/live-dungeon-results.jsonl, 02:31:11. Travel to the chapel was a QA teleport shortcut.
- Remaining 1865 bindings: three consecutive personal mushroom interactions, random consequence (native fungus ambush, Pandrista 7041 or Bwork-zone travel), blessing 18905, Avatar 4900 fight and sword 18853 consumption, final report and catalogue reward 9269 x1. Equal odds, ambush composition, teleport landing and inferred dialogue/spawn wiring are reconstructions, not measured official parity.
- 1866: all seven catalogue objectives authored, including four actual dungeon interactive elements, native Ougah boss victory and post-boss exit, Surru final report and reward 9277 x10. End-to-end native verification still pending.
- Regression: 413 quest tests passed after the first-stage correction; 18 targeted binding/quest tests passed after the complete candidate. The README tally remains unchanged until actual quest completion and rewards are verified.

### 1865 - full native-client completion (2026-12-07 02:49:43)

- Full publication suite: 7870 passed (6641 general, 36 connection, 232 game protocol, 961 server); no failures. Primary server deployed SHA256 B1BE0F38C1503AEF20E0F2981B68ADE1F8159CF9624BADA03D077EBFC3981E4B, with backup and controlled isolated-client restart.
- Objectives 12434–12437 were completed before the deployment (same persisted quest run). Native interactive 510498 completed 12438–12440. Two actual fungus ambush victories and Pandrista 7041 (0 to 1) were observed. One map refresh was necessary before the third interaction; random Trool travel did not roll in this run.
- Priest reply 33036 granted blessing 18905, then the native miniature village passage 510884 accepted equipped Rikiki 15990. Rikiki was supplied via an authorized QA-only nonquest equipment grant; the role was restored. Other travel used QA moderator teleports.
- Equipped the quest's earned flame sword 18853, accepted avatar dialogue 33038 and fight 33037. Actual server combat #1003 ended in victory at 02:49:40. Spell 8862 removed summoned enemies and the avatar's resistance was overcome by real combat; sword count 1 to 0.
- Disciple reply 33040 completed objective 12444 and quest journal (0, "", 1, 1796608182). Catalogue reward 9269 increased 16 to 17. Evidence: Maintenance/QA/live-dungeon-results.jsonl and emulator_console.log.
- The full objective and reward chain is validated in the native client. RNG probabilities, exact ambush composition, third random branch and group combat parity are not claimed. Sidimote 17/24, global 725/1976 (provisional upstream baseline).

### 1866 - full native-client completion (2026-12-07 02:55:01)

- On the same green 7870-test build, accepted the quest from Surru 3897 via all ten native dialogue replies 33050 to 33041. Entered the Temple of Ougah with Ernesto Rouste 1036, reply 4580; dungeon key 9247 decreased from 3 to 2.
- Interacted with all four native quest props in their respective rooms, objectives 12607–12610: 510921, 510872, 510873 and 510874.
- Won all eleven configured dungeon encounters via native combat and real automatic room transitions, without teleporting between rooms: 182327297, 182326273, 182325249, 182324225, 182323201, 182323203, 182322177, 182322179, 182190081, 182191105, 182192129. Boss Ougah 1159 defeated, actual exit room 182193153 reached and objectives 12611 and 12612 persisted.
- Used QA moderator travel from the exit room to the exterior report map 181146624; the native exit-to-exterior interaction itself was not tested. Surru replies 33052 and 33051 completed objective 12613 and quest journal (0, "", 1, 1796608500). Actual item reward 9277 increased from 7 to 17.
- Evidence: Maintenance/QA/live-dungeon-results.jsonl; native-dungeon-entry, four native-dungeon-prop rows, eleven native-room-victory rows, native-ougah-victory, native-completion-reward.
- Sidimote 18/24, global 726/1976 (provisional upstream baseline). Tests used the isolated boosted QA character with no foreground or system pointer input; normal player difficulty and multi-character parity are not claimed.


### 1878 - Division par deux: native-client completion (2026-12-07 03:22:53)

- Native acceptance through Chourave, dialogues 33278 and 33277, followed by all objectives 12635-12650. The failed ambush, convoy NPC, costume handover, captain and complete Magik Riktus meeting were played through the live client. The arrival NPC visibility criterion was corrected to allow its spawn before arrival objective processing; dialogue remains gated on arrival.
- Quest journal (0, "", 1, 1796610173) persisted and actual item reward 1614 (Bombe de Graboule) increased from 22 to 27. The parent quest 1877 naturally registered objective 12631.
- The parent 1877 is not yet complete: all five interviews, four native combat victories yielding exactly 15 signed documents, the actual document handover and the nine ordinary material exchanges were completed. Ordinary material shortages were supplied to the isolated boosted QA account; no quest items or quest flags were granted. Quest 1879 was accepted natively but Hel Munster's default interaction opens his store rather than the quest dialogue. Quests 1877, 1879, 1880 and 1881 are not yet counted as native completions.
- Source restoration covers five quests 1877-1881, with 57 objective bindings, authored dialogue and NPC placements (inferred from catalogue and guides), and a scripted convoy fight. Targeted integration and binding tests: 15 passed. Evidence: Maintenance/QA/live-dungeon-results.jsonl. QA teleport was used between maps; the actual client was controlled only with its isolated background-input bridge.
- Sidimote 19/24, global 727/1976, provisional baseline as explained above. No claim of full official parity or completion of all five quests.


### Magik Riktus: additional native-client completions (7 December 2026)

- Quest 1877: acceptance, all 20 objectives, persisted journal [0, '', 1, 1796612310] and reward template 1610 verified in the client at 2026-12-07T03:58:31; inventory 20 -> 25.
- Quest 1879: acceptance, all 5 objectives, persisted journal [0, '', 1, 1796612140] and reward template 1611 verified in the client at 2026-12-07T03:55:40; inventory 21 -> 26.
- Quest 1880: acceptance, all 8 objectives, persisted journal [0, '', 1, 1796612309] and reward template 2316 verified in the client at 2026-12-07T03:58:30; inventory 16 -> 21.
- Quest 1881: acceptance, all 8 objectives, persisted journal [0, '', 1, 1796612433] and reward template 2286 verified in the client at 2026-12-07T04:00:34; inventory 20 -> 23.
- Hel Munster interaction and three shadowed dialogue criteria fixed in 9c676a7. Native QA used an isolated boosted character and map teleport for travel; ordinary resource shortages were supplied as previously documented. No administrative quest completion or quest reward grants.
- Sidimote 23/24; overall 731/1976, provisional additive baseline. Only the individually evidenced completions above were added.
- The 9c676a7 executable passed all 7,872 publication-gate tests (6,643 general, 36 connection, 232 game protocol, 961 server). Convoy victory initially failed to credit the journal because the outdoor fight was incorrectly marked dungeon-only. e4cf197 uses the exact roleplay map, all two monsters and solo victory, and removes the duplicate authored item grant (native drop 19066). All 13 targeted regression tests passed including wrong-map, incomplete group, defeat, actual loot and both quest completions. A second live victory credited 12667, the document was consumed, and both quests paid their rewards.
- Quest 1881: key 19041 consumed (2 -> 1); all five dungeon rooms fought through in order (181665792, 181666816, 181667840, 181668864, 181669888), Choudini 4860 defeated, automatic transition to 181670912, and all closing dialogues completed through the real client. No teleport between dungeon rooms.
- Evidence: Maintenance/QA/live-dungeon-results.jsonl. The client was controlled by the background QA bridge with no physical input. The first restart attempt failed and was rolled back; the successful retry confirmed background focus and the main server executable hash.

### 1873 - Un salaire germinable: full native-client completion (2026-12-07 04:17:03)

- Native acceptance from Gobovette and all 12 objectives verified: 12534, 12544-12546, 12548-12550, 12555-12559. Actual resource handovers consumed 30 bauxite and 60 silver (30/60 -> 0/0). Ordinary ore was supplied to the isolated boosted QA character; no quest items or completion flags were granted.
- The thirsty goblin follower was acquired and escorted; four beers were actually purchased from Mamee Talika (20 kamas each), then consumed through four native replies (4 -> 0). The drunken follower was acquired and handed over. The brave goblin was escorted to the sewer; native Pwouerk 4920 battle ended in victory and objective 12556 persisted. Final escorts and negotiations completed through NPC dialogues.
- Quest journal (0, '', 1, 1796613423); reward template 13746 increased 0 -> 5. Evidence: Maintenance/QA/live-dungeon-results.jsonl. Native client controlled in background; travel shortened by QA teleports, so ordinary walking route and unboosted difficulty are not claimed.
- Source commit 7a9250d restores 12 bindings, six dialogue trees, four actor placements and one encounter. Targeted integration test passed (1/1). Map/actor placements and dialogue links are reconstructed rather than verified against live official server packets.
- Independent native-client coverage rises to 21/24 distinct Sidimote IDs. The displayed upstream-plus-fork estimate stays 23/24 pending the three remaining IDs, because the upstream five IDs were not identified.

### 1876 - La proliferation a cru: full native-client completion (2026-12-07 04:23:00)

- Accepted from Amy Kolog (3893) through the native client. Six distinct props produced six samples (18826); native outdoor fights produced six fungus pieces (18827), using the original 15% loot definitions. Both stacks were consumed for the temperature apparatus (18863). Three temperature readings, four cryogenic ingredients, the patch interaction, and victory over both 4884 and 4885 completed the investigation.
- All 18 objectives persisted, including the final dialogues. Quest journal (0, '', 1, 1796613780); reward 9279 increased 12 -> 22. Evidence: Maintenance/QA/live-dungeon-results.jsonl.
- The four ordinary ingredients were supplied as needed to the isolated boosted QA account; quest items were earned through real clicks, loot and dialogue. Travel was shortened by moderator teleports; exact official NPC placements and dialogue links remain reconstructed, not packet-verified.
- Source commit f166c62 adds 18 bindings, three dialogue trees, three actor placements and two targeted regression tests; these and the wage integration test all passed (3/3).
- Independent Sidimote coverage is now 22/24 distinct quests. The prior 23/24 aggregate estimate stays provisional until the remaining 1883 and 1884 are individually proven.

### 1883 - Au pied du mur: full native-client completion (2026-12-07T04:39:09)

- Accepted and played all 24 objectives through the native game client: 12673 and 12680-12702. Escort acquisition, tower passages, statues, remains, book, cloak, miner conversation, five candies consumed, bag collected and used to obtain the note, prison conversation, tavern investigation and final dialogue were verified.
- Current native prison NPC 6385 (Penih Tencier), map 216531208, replaces the historical template 697. Actual investigation payments and item consumption were observed. Quest journal [0, '', 1, 1796614749]; Bandeau troue d'Eau (13742) inventory 0 -> 5. The final transaction included the last 1,000-kama payment and the quest's 35,980-kama award; net balance 2731534 -> 2766514.
- Quest 1884 was accepted naturally from the closing conversation. Its first objective 12674 was verified, but a conditional floor passage went to the ordinary room instead of the ritual room. The old remains interaction also teleported the player because the map content misidentified the bones as an exit; the player re-entered and completed the investigation.
- Commit eea7646 restores the 1883/1884 chains (38 total bindings), dialogue, spawns, scripted encounters and conditional passage data. It separates the remains from the real room exit and makes walking and clicking use the same destination resolver. The initial focused nine tests passed. The full publication gate exposed redundant bindings for native discovery/fight objectives; those are being corrected to order-only bindings, without removing objective prerequisites. Final ritual completion and deployment of the new binary are not yet claimed.
- Evidence: Maintenance/QA/live-dungeon-results.jsonl. Native client background input only. Boosted isolated QA account, ordinary materials supplied as needed, and map teleport travel shortcuts; no quest items, quest flags or quest rewards granted administratively. NPC placements/dialogue links reconstructed from catalogue and guides; exact official parity not claimed.
- 23/24 distinct Sidimote quest IDs now independently verified; global tally remains 731/1976. Only 1884 remains.

### 1884 - Rituel oblige: full native-client completion (2026-12-07T05:05:19)

- Accepted naturally after quest 1883. The 14 objectives 12674 and 12703-12715 persisted through native interactions and two real quest fights against monsters 4937 and 4938.
- Quest journal [0, '', 1, 1796616319]; reward template 13740 increased 1 -> 6.
- The shared conditional portal resolver and corrected tower exits were deployed only after the corrected full publication gate was green. The redundant bindings on eight native objectives were replaced with order-only rows in 7f622e6; ten targeted tests including the global binding-invariant test passed. The native run was resumed from the persisted quest journal.
- The full publication gate passed 7,878 tests with no failures. The live client verified the corrected ordinary-room exit and conditional ritual-room passage. Commit 8f098ee repaired the exhausted duplicate book interaction by validating the subsequent sewer arrival (4 targeted tests passed); f8a8b2d corrected Falcone availability. The native tavern payment of 1,000 kamas and both victories were observed. These last two content-only fixes were hot-reloaded after the full binary gate; the exact visual placement of Falcone remains to be checked.
- Evidence: Maintenance/QA/live-dungeon-results.jsonl, Maintenance/Tests/gisgoul-corrected-publish.log and live client logs. Background virtual input only; boosted isolated QA character, map travel shortcuts, reconstructed dialogue links and unmeasured placements. This is completion coverage, not packet-verified official parity.

### Sidimote final reconciliation

All 24 distinct catalogue quest IDs have persisted completion on Tebesvalidation:
1858=1796590304, 1859=1796596947, 1860=1796592110, 1861=1796592691, 1862=1796594986, 1863=1796604912, 1864=1796606420, 1865=1796608182, 1866=1796608500, 1870=1796593909, 1871=1796583078, 1872=1796592765, 1873=1796613423, 1874=1796585310, 1875=1796602793, 1876=1796613780, 1877=1796612310, 1878=1796610173, 1879=1796612140, 1880=1796612309, 1881=1796612433, 1882=1796587170, 1883=1796614749, 1884=1796616319.
The previous 23/24 provisional aggregate is now 24/24 with no double counting of the unidentified upstream five-quest baseline. Overall quest coverage 732/1976 (37.0% rounded); other areas unchanged.

## Upstream integration validation (2026-12-07)

Ported onto JondoEmu main at `5efc61810830300c0d56269717039e576c7b441b`. The server and test projects built successfully. All 324 selected automated tests passed (quest suite, VolcanoFurnaceTests, InteractiveGiftShareTests and BrakmarPrisonArrivalTests), with zero failures and zero skips. The original 24 native-client completions were recorded on Dofus Infinite, not replayed end-to-end on this port. The main server was not changed.
