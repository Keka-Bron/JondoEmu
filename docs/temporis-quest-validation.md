# Temporis quest validation

The Dofus 3.6 catalogue contains 1,976 unique quest IDs in 43 categories. The existing table recorded 1,966 completions in 42 categories. The two test worlds together recorded all ten remaining IDs, exactly the contents of category 47. This brings recorded client completions to **10/10 Temporis** and **1,976/1,976 overall**. The other 1,966 results come from the existing project reports. They were not replayed for this change.

## Scope of the runs

The Unity 3.6.10.11 client ran on isolated Windows test worlds. The last save in each database was checked for completed quest rows. The [sanitized result](validation/temporis/quest-completions.json) includes the season, quest IDs and final choices without account details. [Ankama’s FAQ](https://support.ankama.com/hc/fr/articles/18047800581009--DOFUS-Temporis-VIII-Osatopia-2) describes the temporary format. The two historical editions reuse NPC and item IDs and require separate installations.

| Edition | Quest and guide | Step | Client check |
|---|---|---:|---|
| VII | [2462 · Altéré Go !](https://teckium.fr/quetes-dofus/quete/2462-altere-go/) | 3118 | Replayed all four adoptions. Checked the matching deed and creature, removal of the other choices and completion with Ganymède. |
| VIII | [2490 · Bienvenue en Osatopia](https://www.dofuspourlesnoobs.com/bienvenue-en-osatopia.html) | 3147 | Gathered ingredients, crafted five treats and played the capture and departure sequence. |
| VIII | [2456 · L’opportunité d’un jour](https://www.dofuspourlesnoobs.com/l-opportunite-d-un-jour.html) | 3112 | Traded captures, paid five Osatons once and checked the 24-hour bonus across a reconnect. The test calendar selected the prospection reward. |
| VIII | [2491 · Astrub sous toutes ses couleurs](https://www.dofuspourlesnoobs.com/astrub-sous-toutes-ses-couleurs.html) | 3148 | Completed the Astrub route and checked arena progression. |
| VIII | [2492 · Au royaume des manigances](https://www.dofuspourlesnoobs.com/au-royaume-des-manigances.html) | 3149 | Retried a lost fight, checked wrong and correct passwords, then reported to Emmie. |
| VIII | [2496 · Le paradis des bestiologues](https://www.dofuspourlesnoobs.com/le-paradis-des-bestiologues.html) | 3153 | Reached the academy and completed the fight and dialogue sequence in Bonta. |
| VIII | [2497 · Au nom du progrès](https://www.dofuspourlesnoobs.com/au-nom-du-progres.html) | 3154 | Completed the Sufokia route including the palace arrival. |
| VIII | [2495 · L’enfer des Altérés](https://www.dofuspourlesnoobs.com/l-enfer-des-alteres.html) | 3152 | Tested the scripted defeat and quest progression in Brâkmar. |
| VIII | [2493 · Rien n’est tout noir, ni tout blanc](https://www.dofuspourlesnoobs.com/rien-n-est-tout-noir-ni-tout-blanc.html) | 3150 | Completed the Pandala encounters, took Ehne’s route and deferred entry to the League. |
| VIII | [2494 · En ligue et contre tous](https://www.dofuspourlesnoobs.com/en-ligue-et-contre-tous.html) | 3151 | Checked access after three and four guardians, retried the champion, then verified the three titles independently. |

## Leaving the guided tutorial

The original [VII guide](https://www.millenium.org/guide/392071.html) places adoption before Ganymède. The [VIII guide](https://www.dofuspourlesnoobs.com/bienvenue-en-osatopia.html) places the starter choice in the temple before the descent to Incarnam. The guided Unity tutorial uses different rooms. Its skip button sends the player to the Dofusarium (241443329), past both early encounters. Both seasonal imports also offer the pending adoption there. This placement is inferred from the Unity route. No classic tutorial data changes.

Two new level-one Crâ characters used the skip button on separate worlds. In VII, one Manchouette and its deed were issued. Talking to Ganymède completed 2462 while starting 1631. Revisiting all three rooms exposed no repeat adoption. In VIII, the Envoy, Profèche and four choices appeared in order. Equipping Tapipou from inventory put it in slot one. On revisiting Darm's room, Flambourou offered only the exit reply. Profèche outside the temple advanced 2490 to the ingredient request. The test driver moved the characters between maps for the return visits and the trip to Incarnam.

## Repeatable Osaton exchange

The three prospecting days were replayed on separate copies of the same VIII character. The previous day's completion was present. Each copy started with ten Osatons and no active prospecting reward. The operator supplied the day for the test. The tests used the actual NPC replies, collected a day-long alteration, and spoke to Sophrie again with enough currency to check a second payment was impossible. These extra runs still count as one quest.

| Configured alteration | Incarnam | Kardorim's Crypt |
|---|---:|---:|
| 29 | 333 | 333 |
| 30 | 358 | 208 |
| 31 | 208 | 408 |

The starting value was 208. The client sheet on arrival and a temporary local trace during loot distribution agreed at each of the six victories. Only the roleplay map determines eligibility, even if a fight takes place on a separate map. The trace is absent from the source. An unsupported calendar entry left all ten Osatons available. The [operator notes](../AssetImport/Osatopia/README.md) explain the difference between the guide and the archive for alteration 29.

## Assistance and limits

The test driver interacted with the client, accelerated travel and turn changes, and sent combat actions through the server’s test handler. The introduction had earlier progress. A separate prerequisite (2149) was staged. The character received gear, levels and healing between encounters. The last fights needed boosted stats, reaching 42,100 HP in the champion rematch. Encounter retries after fixes reopened the relevant objective. The four VII adoptions used repeated runs on the same test character.

The League finale was first completed with Spiritia. Separate copies restored the last decision with no final title to try Osamodas and both Draconiros replies. Each run awarded exactly one expected title and returned the character to the dimension. The initial route and its alternatives count once.

The completion count does not establish historical difficulty, exact XP or parity of the entire event. Some NPC positions and routes are inferred. The operator must configure the game days for rewards 29–31. The complete historical calendar is unknown. The playable roster, the class spells, the team interface and the harder repeat League are incomplete. See the [installation notes and boundaries](../AssetImport/Osatopia/README.md).
