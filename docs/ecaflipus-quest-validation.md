# Ecaflipus quest validation

The project records a quest once across all playthroughs. [The original 23](https://github.com/Keka-Bron/JondoEmu/commit/4d07beda) and [Se piquer au jeu](https://github.com/Keka-Bron/JondoEmu/commit/5b113eea) cover all 24 Ecaflipus quests in the played-row manifest. The README still showed 23. The independent replay of 1713 confirms the missing entry. Replaying a previous entry adds nothing to the count.

## Isolated client replay

The test character used a separate local server and an unfocused native client with enhanced equipment. Dialogues, inventory actions, interactions and battles used client input. QA travel shortened journeys. Some discovery objectives used arrival from an adjacent map through the test travel command, including Pizzareta, Chester's search locations and the temple interior. These runs do not establish that every map border works. A stalled end-turn button occasionally required the test server's end-turn action. No quest, objective, fight result or payout was granted manually.

The table reports changes from the checkpoint immediately before the final hand-in. Combat drops and XP are excluded. The common reward formula sometimes pays one XP below the guide's displayed value. This patch leaves that shared formula in place.

| Quest and reference | XP | Kamas | Orichor | Other reward |
|---|---:|---:|---:|---|
| 1689 [Puce de Luxe](https://www.dofuspourlesnoobs.com/puce-de-luxe.html) | 1,298,594 | 14,280 | 15 | 5 Palpes de Pikbul |
| 1690 [Le jeu du Chaminou](https://www.dofuspourlesnoobs.com/le-jeu-du-chaminou.html) | 2,282,027 | 28,780 | 30 | 5 Colliers de Chakichan |
| 1691 [Le conquérant](https://www.dofuspourlesnoobs.com/le-conqueacuterant.html) | 2,624,999 | 43,980 | 50 | 5 Piques du Soldat |
| 1692 [Ça saute aux œufs](https://www.dofuspourlesnoobs.com/ccedila-saute-aux-oeufs.html) | 1,298,594 | 14,280 | 15 | 5 Pattes de Pupuce |
| 1693 [Chacun cherche son chacha](https://www.dofuspourlesnoobs.com/chacun-cherche-son-chacha.html) | 2,624,999 | 43,980 | 50 | |
| 1694 [Question de réputation](https://www.dofuspourlesnoobs.com/question-de-reacuteputation.html) | 2,624,999 | 43,980 | 50 | |
| 1695 [Matou vu](https://www.dofuspourlesnoobs.com/matou-vu.html) | 2,624,999 | 43,980 | 50 | |
| 1697 [Où est Charblie ?](https://www.dofuspourlesnoobs.com/ougrave-est-charblie.html) | 2,282,027 | 28,780 | 30 | 5 Colliers de Chakichan |
| 1699 [Sanctuaire de famille](https://www.dofuspourlesnoobs.com/sanctuaire-de-famille.html) | 2,282,027 | 28,780 | 30 | 5 Poils de Chacrebleu |
| 1700 [Dimensions absurdes](https://www.dofuspourlesnoobs.com/dimensions-absurdes.html) | 2,624,999 | 43,980 | 50 | 5 Plumes du Cavalier |
| 1701 [Une parodie de jeustice](https://www.dofuspourlesnoobs.com/une-parodie-de-jeustice.html) | 2,624,999 | 43,980 | 50 | 5 Sceaux du Roi Joueur |
| 1702 [De l'autre côté du Chaloeil](https://www.dofuspourlesnoobs.com/de-lautre-cocircteacute-du-chaloeil.html) | 5,249,999 | 87,960 | 50 | 3 Ceintures de la Dame |
| 1703 [Acides animés](https://www.dofuspourlesnoobs.com/acides-animeacutes.html) | 1,298,594 | 14,280 | 15 | 5 Peaux de Gériatique |
| 1704 [Faut pas pousser](https://www.dofuspourlesnoobs.com/faut-pas-pousser.html) | 1,298,594 | 14,280 | 15 | 5 × Œil de Morcac |
| 1705 [Testé et approuvé](https://www.dofuspourlesnoobs.com/testeacute-et-approuveacute.html) | 2,597,190 | 28,560 | 15 | 3 Épines de Grath |
| 1706 [La chance aux chanceux](https://www.dofuspourlesnoobs.com/la-chance-aux-chanceux.html) | 2,282,027 | 28,780 | 30 | 5 Queues de Chasquatch |
| 1707 [Karkass mania](https://www.dofuspourlesnoobs.com/karkass-mania.html) | 2,624,999 | 43,980 | 50 | 1 Biscuit de chance |
| 1708 [De mauvais poil](https://www.dofuspourlesnoobs.com/de-mauvais-poil.html) | 2,282,027 | 28,780 | 30 | 5 Poils de Chacrebleu |
| 1709 [L'As du Volans](https://www.dofuspourlesnoobs.com/las-du-volans.html) | 2,282,027 | 28,780 | 30 | 5 Queues de Chasquatch |
| 1710 [En rouge et noir](https://www.dofuspourlesnoobs.com/en-rouge-et-noir.html) | 4,564,055 | 57,560 | 30 | 3 Dents de Chakaroze |
| 1711 [Tu peux te brosser](https://www.dofuspourlesnoobs.com/tu-peux-te-brosser.html) | 2,282,027 | 28,780 | 30 | 5 Oreilles de Chargus |
| 1713 [Se piquer au jeu](https://www.dofuspourlesnoobs.com/se-piquer-au-jeu.html) | 2,624,999 | 43,980 | 50 | 1 Biscuit de chance |

## What changed

- **Chester's room**. The client entered the [Défi du Chaloeil](https://www.dofuspourlesnoobs.com/defi-du-chaloeil.html) with a QA key. The last wave arrived on turn 21 and the fight ended on turn 38. After the character used the cat's-mouth door and spoke to Chester, Ecalice was missing. Her visibility checked 10664, an objective of Martin Gal's already completed quest. It now checks Chester's answer (10662) and the pending hand-in (10663). The return door and a second entry through the mouth were played on the same save before collecting the reward.

- **Ecalice**. The courtroom lacked an exit after the fight. The character heard the witnesses, confessed, defeated the four guards, fled with Ecalice and recruited her outside. The saved inventory showed one follower (17571) before entering the temple through the door and zero on arrival. The final conversation then paid the reward. QA travel shortened the outdoor escort. The exact escape cell is inferred. A server test covers retrying the fight after the confession. See also [Guide Dofus](https://guidedofus.com/v2/une-parodie-de-jeustice?p=28639).

- **Charblie**. The client completed all 41 objectives, including six uses of the bait from the inventory. Discovery checks used QA travel from adjacent maps.
- **Fizik and Chadoc**. Both routes relied on a blank reply (27558). The existing client answers 27679 and 27305 now carry the respective objectives. The character won the rescue battle, paid 1,000 kamas for resin, picked both flowers and used both whistles. QA supplied one ordinary meat and the key to Ush's Plateau.
- **Domino**. After beating Ush, the character returned through the sanctuary door and asked Domino about Chagun before interviewing the cats. Previously the first interview also credited contacting Domino. Her Chagun replies now require the introduction in 1699. The original introduction was played before reassigning these two replies. The client completed all four fishing interactions and returned to Ush via the keeper.

- **Gobbowl fan**. The first visits advanced the journal but removing the actor as soon as the player talked to him made the client time out while displaying the story. The fan now remains until the next arrival. Sites three and four were replayed on new walkable cells. The fifth and sixth conversations displayed normally with the revised visibility rules. The last greeting initially selected the reward text too early. The extra visit and the post-fight greeting have separate tests. The client registered the fight with the admirer, the follow-up conversations, removal of follower 17560 and the reward.

- **Sanctuary**. After visiting the five locations, the door originally led to an empty room, leaving 10615 pending. The corrected door admitted the character to the guardian's room. The first map snapshot preceded entry credit, so the guardian originally appeared only on re-entry. His visibility now follows the previous objective. The client replay used re-entry. A test covers visibility before and after the entry credit. Victory over 4343 opened the way through the connecting room to Domino and the final hand-in at the outpost. The transition between rooms after victory is inferred from the two versions of the map graph.
- **Martin Gal**. Nine clovers were picked and thirteen paws dropped in battle. The ingredient dialogue was previously hidden by a later greeting. After showing both items the character chose to give them, fought the disciple (4360) alone and collected from Martin. The catalogue defines two show objectives and both stacks remained in the bag. The other ending, beating Martin (4361) and collecting from the disciple, was checked in the server tests. Each branch requires one victory. See also [Dofusérie](https://www.dofuserie.com/quetes/la-chance-aux-chanceux/).

The [Pounicheur dungeon](https://www.dofuspourlesnoobs.com/miausoleacutee-du-pounicheur.html) was entered with an ordinary key supplied for QA. The fight ended in victory. The server credited 10609 on entering the exit room after defeating the boss. The client map lists only the exit (503204) there. The skeleton inspection in the guide remains represented by arrival. The final reward matched all four amounts.

- **Gélik, Taï and Kull**. [JeuxOnline](https://dofus.jeuxonline.info/article/13281/quetes-ecaflipus) lists the eight enemies for each encounter. The client identifies the unique sources of quest drops 17601, 17602 and 17605. The monster grades remain inferred. Each fight was declined and reopened. Losing Gélik ended the encounter and left the rescue pending. The next attempt won.
- **Sandals**. The client has a Gériatique NPC for the nest. Searching it once gave item 17600, cleaning it with Léon advanced the next objective and returning it to Gélik removed it. The played rows now follow the nest and its reply in place of the inferred second fight.
- **Channen**. The two parts of the report were delivered after visiting Channen at [3,2]. [Dofusérie](https://www.dofuserie.com/quetes/le-jeu-du-chaminou/) also places her there. The exact cells for her and the nest are inferred. The two former fight bindings on the requests for reinforcements were retired after replay. Their dialogue choices remain available.
- **Zeurg**. The temple-specific dialogue hid the global branch. The client initially offered only 198 and 36223. With the fix, 27414 led through to 27410. The mouse fight, return to Qiu, village portal, bell ball, two flea enemies and the adventurer all followed. One ordinary Herbe à chacha was supplied to the QA character. The client represents the rock encounter with a nearby monster group. The route used the server's village portal after visiting the tracking room.
- **Parasite**. The gnawed map dropped in battle and was used from the inventory. All three samples were collected. Eight viscera and the mutant larva were exchanged for the vial. Using it completed the treatment. Talking to Fizik again after the reward left XP, kamas and item counts unchanged. Cross-checked with [Guide Dofus](https://guidedofus.com/v2/se-piquer-au-jeu) and [Dofusérie](https://www.dofuserie.com/quetes/se-piquer-au-jeu/).

The regression cases are in [EcaflipusTests](../Jondo.Unity.Tests/Quests/EcaflipusTests.cs). The played-row manifest protects the relevant dialogue, placement, combat and objective bindings.
