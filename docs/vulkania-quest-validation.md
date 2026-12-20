# Vulkania quest validation

## Native runs on 20 December 2026

The starting register contained 29 of the 60 quests in category 29. The first six completions brought it to 35/60. Five shell quests and ten investigation quests brought it to 50/60. The final ten runs bring it to 60/60. The World Quests category stays at 145/145.

A separate, muted launcher and game client used a private local server, test character and database. QA travel moved the character between maps. Dialogue choices, combat spell casts and reward claims went through the client. The test tools assisted with positioning, turns and combat stats. No quest completion, reward or kill count was assigned by a test command. The runs measure objective credit and payouts. They do not measure encounter difficulty.

| Quest | What the client did | Level at hand-in | XP gained | Kamas gained | Items received |
| --- | --- | ---: | ---: | ---: | --- |
| 927 · Kilukru pour amateur | At level 92, defeated 15 Krokilles crues novices (3165) and reported to Elmouth Arde. | 92 | 272,697 | 0 | 1 Kolanton (13218), 1 Lantamaï scarf (13219) |
| 929 · Kilukru pour expert | Defeated 15 Krokilles crues vénérables (3167) in the crater, then reported to Elmouth Arde. | 185 | 1,501,843 | 0 | 1 Kolanton (13218), 1 Lantamaï scarf (13219) |
| 933 · Gare aux krokilles vénérables | Collected five of each blood sample (13309–13313) in combat and handed all 25 to Elmouth Arde. | 185 | 1,501,843 | 0 | 1 Kolanton (13218), 1 Lantamaï scarf (13219) |
| 738 · Le Safari des âmes hygdales | Delivered souls 3183 and 3187, then 3184–3186. The first hand-in paid nothing and kept 739 unavailable. | 183 | 5,323,499 | 47,920 | — |
| 739 · Le Safari des âmes andalires | Left the conversation after 738, returned, accepted the next hunt and delivered souls 3188–3192. | 184 | 9,667,007 | 101,920 | — |
| 740 · Le Safari des âmes nésiques | Delivered souls 3193–3197 using the reply without shards. All five stones left the inventory. | 184 | 11,002,011 | 175,920 | — |

The table shows character XP, currency and inventory changes across each turn-in. Fight loot and achievement claims are excluded. The quest XP uses the level at hand-in, the catalogue step ratios and the server's 5% character bonus. The amount displayed by a level 200 guide can differ.

### Clan tasks

The test character obtained the passport (724) and joined Lantamaï (935). The flag interaction used the server's normal element handler through the test harness. Elmouth Arde offered both expert hunts from the task list on map 76286989. A lost fight did not credit the objective. Before reporting, the client had both turn-ins available, 15 kills, five of each sample and no Kolantons. The first reply left the second task active. The second consumed the samples and brought the balance to two Kolantons. The first runs at level 183 paid 1,460,428 XP apiece and exposed the missing scarf. The character was then set to level 92 to play 927 in the novice crater. The reply granted the Lantamaï scarf and no Kohrog scarf.

The table reports the corrected expert hand-ins. The private server loaded the updated dialogues. Its running binary predated the repeatability change, so the QA character forgot just 929 and 933 before accepting both again at level 185. For the replay the harness prepared monster groups in the crater and forest. The client fought all 15 raw Krokilles and collected all 25 samples again. Each hand-in increased both the Kolanton count (3 → 4 → 5) and the Lantamaï scarf count (1 → 2 → 3). The Kohrog scarf count stayed at zero. The rebuilt server's integration tests check immediate reacceptance without a reset. The server-wide competition and changing clans were outside this run.

[Independent check of kills and scarf](https://guidedofus.com/v2/kilukru-pour-touristeamateurspecialisteexpert) · [Crater hunt guide](https://www.dofuspourlesnoobs.com/kilukru-pour-touristeamateurspeacutecialisteexpert.html) · [Blood sample guide](https://www.dofuspourlesnoobs.com/gare-aux-krokilles-juveacutenilesnovicesmaturesveacuteneacuterables.html) · [Vulkania activities](https://www.dofuspourlesnoobs.com/vulkania.html)

### Nevark and the Dokille

The character completed prerequisites 742 and 746 with 30 prepared tongues, then replayed 737 for 1,059,581 XP and 13,920 kamas. These previously recorded quests add no coverage. The [Safari guide](https://www.dofuspourlesnoobs.com/le-safari-des-acircmes.html) allows acquiring filled stones through trade. QA supplied one filled stone per required monster. The client accepted and delivered each tier to Nevark on map 76288008. Wild archmonster spawning, capture and marketplace transactions were outside this run.

Quest 740 unlocked achievement 980, Trophée de chasse. Claiming it in the rewards window granted one Dokille (10907), 4,231,542 XP and 43,980 kamas. The Dokille count changed from zero to one. The bonus for turning in twenty shards was tested separately in the dialogue handler.

### Thomas Coque and the passport stamp

The character spoke to Thomas in the village, accepted the level-appropriate hunt, clicked shells on the beaches, traded complete sets and single shells, and claimed the result in the client. The expert attempt ran for fifteen real minutes. A restart of the private server and client preserved all 86 finds, the two open quests, and the original start time. Thomas refused early settlement before and after the restart. His next greeting after payment refused another entry. Only the private test clock was advanced for the three subsequent cooldowns and collection deadlines. The level was set separately before each run.

| Quest | Level | Cards handed in | XP gained | Extra resources |
| --- | ---: | ---: | ---: | --- |
| 727 · Touriste | 44 | 43 | 89,808 | None |
| 728 · Amateur | 84 | 80 | 348,417 | 12429 |
| 729 · Spécialiste | 129 | 120 | 954,789 | 12430, 12446 |
| 730 · Expert and 726 · Cueillette estivale | 185 | 204 | 5,149,176 combined | 12431 × 2, 12447 |

A later zero-point attempt paid nothing. The ticket still blocked the next attempt until the simulated cooldown elapsed. All four successful turn-ins left kamas unchanged, consumed all cards and removed the discarded footwear. The 204-point hand-in completed both journal entries. The stamp did not pay again in later runs. The measured XP excludes fights. Tests exercise scores either side of the thresholds, the four level brackets, the shared twenty-hour ticket and repeat settlement.

[Collection guide](https://www.dofuspourlesnoobs.com/cueillette-de-coquillages-pour-touristeamateurspeacutecialisteexpert.html) · [Passport stamp](https://www.dofuspourlesnoobs.com/cueillette-estivale.html) · [Reward thresholds](https://dofus.jeuxonline.info/article/14643/quetes-vulkania)

The client catalogue and map placements identify 81 distinct sites on 11 maps. Rates are provisional. The implementation uses equal weights for the five finds, a separate 5% ambush chance, two minutes for regrowth and a draw from five families of Krokille materials in the accepted bracket. The exact live-server probabilities, rare extras and complete loot pool still need confirmation.

### Régisse's investigation and the medal

The client ran this sequence at level 186. Only the previously registered prerequisites 723, 725 and 741 were set with the test administrator command. The character had already completed 724 and 742, and earned 726 during the expert hunt above. Each row below measures the final dialogue payout. The investigator kept the five samples until using the analyser.

| ID | Quest and client check | XP gained | Result |
| --- | --- | ---: | --- |
| 755 | [Souvenirs perdus](https://www.dofuspourlesnoobs.com/souvenirs-perdus.html). Asked Matt, read the poster, interviewed Dina and Jeanne, returned the code to Otto. | 2,828,130 | Sample 12516 |
| 752 | [La Technique des plaques](https://www.dofuspourlesnoobs.com/la-technique-des-plaques.html). Read six graves, tried a wrong answer and repeated the six epitaphs without revisiting the cemetery. | 2,828,130 | Sample 12517 |
| 753 | [Savez-vous boucher les trous ?](https://www.dofuspourlesnoobs.com/savez-vous-boucher-les-trous.html). The tree refused a bare-handed click. Equipped the gloves in the inventory and collected three gums and the pumice stone. | 2,828,130 | Sample 12518 |
| 754 | [Ça manque de sel !](https://www.dofuspourlesnoobs.com/ccedila-manque-de-sel.html). Gathered three salts. Discovered the broken mill, consulted Stok, Stak and Juju, repaired it and ground the three crystals. | 2,828,130 | Sample 12519 |
| 751 | [L'Amère Liselle a perdu son Chacha](https://www.dofuspourlesnoobs.com/lamegravere-liselle-a-perdu-son-chacha.html). Interviewed both witnesses, inspected the cage and basket, fought the tourist mice, swapped the captured mouse for Dekster and brought him back. | 2,828,130 | Sample 12515 |
| 747 | [Investigation](https://www.dofuspourlesnoobs.com/une-enquecircte-alambiqueacutee---investigation.html). Each sample credited its own objective. Régisse accepted all five. | 5,656,262 | All five retained for analysis |
| 748 | [Identification](https://www.dofuspourlesnoobs.com/une-enquecircte-alambiqueacutee---identification.html). Spoke to Régisse inside, used the alambic, showed the result. | 707,032 | Five samples consumed, one answer (12534) |
| 749 | [Confrontation](https://www.dofuspourlesnoobs.com/une-enquecircte-alambiqueacutee---confrontation.html). Questioned Liselle about the ADC result, then reported her alibi. | 1,414,065 | Answer retained |
| 750 | [Résolution](https://www.dofuspourlesnoobs.com/une-enquecircte-alambiqueacutee---reacutesolution.html). Chose Seb, heard the confession, identified him to Régisse. | 1,414,065 | Answer removed |
| 756 | [Ce n'est qu'un au revoir](https://www.dofuspourlesnoobs.com/ce-nest-quun-au-revoir.html). Returned for the medal. | 707,032 | One Médaille du Parfait Vacancier (12490) |

The first run of 753 exposed two reversed forest names. The test character turned in the materials, reset the unfinished quest before the sample, then collected all four again with the corrected bindings. The second run credited Espartiate (4762), Etraktopel (4761), Strates Igraphies (4763) and pumice (4764) in that order. The mouse fight in 751 yielded one captured mouse (12510). All ten quest payouts left kamas unchanged.

QA travel was used between locations. Separate native clicks verified the hut door in both directions and all three pirogue round trips at 100 kamas each way. Some NPC cells are inferred from walkable cells. The paid transport choices are covered. Fare evasion, fighting the operators, the exact dialogue order on unobserved branches and the seasonal expiry of the medal remain unverified. Only the Liselle to Seb branch was played in the client. Integration tests exercise all five ADC results and both ways to report the investigation.

## Server checks outside the played count

- Both clan leaders accept expert tasks. Level boundaries 50/51, 100/101 and 150/151 select the matching crater tier. Fourteen kills or four samples of one type leave the reward unpaid.
- Nevark accepts partial deliveries. The last tier supports saves with five previously delivered souls. With all twenty shards the bonus is five giant stones (9690), one Ga Pa rune (1557) and one Ga Pme rune (1558).

## Lair and blood samples

The level 186–188 character approached from the expert side. A sign for another bracket refused entry. The player crossed the expert passage and fought two groups of five Krokilles before choosing a pair with Malikila. The first normal encounter ended in defeat. The repeat run cleared the approach again and defeated both bosses on the same turn. The other three runs used successive days on the private clock to cross the shared 07:00 reset. The table separates quest XP from combat XP.

| Quest | Victory or exchange | Quest XP | Reward |
| --- | --- | ---: | --- |
| 731 | Cortek, normal pair | 1,235,545 | Attitude 51 |
| 923 | Grozilla and Grasmera | 1,213,165 | 4 Dragouf tokens |
| 924 | Cortek, sleepwalking pair | 132,446 | Attitude 65 |
| 921 | Sleepwalking pair | 112,070 | 1 Kroliméa token |
| 922 | Exhausted pair | 563,062 | 4 Kroliméa tokens |
| 732 | Tired pair | 1,068,875 | 1 Dragouf token |
| 1566 | 40 Sérums de Krokille and 2 Sangs de Dragon handed to the assistant | 5,814,392 | 78,168 kamas and 100 Orichors |

The test account has administrator attitudes by default. The native run verifies both quest completions and XP. Separate integration tests on characters without those attitudes verify that each pair teaches the correct attitude once and that mixed pairs, losses and separate kills give no credit. The four entrance brackets have server tests. Only the expert path was played. These runs assume an open seasonal lair. The server-wide heart collection and cooperative tile puzzle remain outside this implementation.

[Boss guide](https://www.dofuspourlesnoobs.com/grozilla-et-grasmera.html) · [Crater and cooperative puzzle](https://dofus.jeuxonline.info/article/14677/antre-grozilla-grasmera-cratere-minus) · [Attitude](https://www.dofuspourlesnoobs.com/ecirctre-un-heacuteros--question-dattitude.html) · [Habitude](https://www.dofuspourlesnoobs.com/devenir-un-heacuteros--question-dhabitude.html) · [Prise de sang](https://www.dofuspourlesnoobs.com/prise-de-sang.html)

## Tarad Bay, the wager and the delivery

- [Le Secret de la baie Tarad](https://www.dofuspourlesnoobs.com/le-secret-de-la-baie-tarad.html) (757). The character found the broken heart, questioned the three witnesses, bought a black stone and offered it to Avotte. Clicking the bowl gave the key. After reading the papers, the player deciphered the message with Matt, searched the plate, used the flare on its designated map and fled the confrontation. Régisse took the broken heart and paid 75,000 kamas. Step 1383 paid 5,814,392 XP. The scroll alternative was not played. An integration test covers the optional victory against all three smugglers, a loss, a partial group and the dialogue escape. The trio (3170, 3169, 3171) is inferred from the guide and the [Vulkania quest family](https://dofusdb.com/d2/familles-de-monstres/monstres-de-quete-de-vulkania).
- [Les Bons Comptes font les bons amis](https://www.dofuspourlesnoobs.com/les-bons-comptes-font-les-bons-amis.html) (758). The player questioned seven NPCs and supplied the stone, figurine and relic bought in the village. Bo rejected Juju, Pikie and Cortek. On retry Pikie (62), Nevark (146) and Seb (7) made 215. The reward was 2,459,934 XP, 195,420 kamas and one Boulet Bronzé. The three weight sets come from client notes 375693, 375697 and 375701. The weekly rotation and mapping to card items are inferred. Tests enumerate every subset for all three sheets.
- [Des Kœurs du tonnerre !](https://www.dofuspourlesnoobs.com/des-koeurs-du-tonnerre.html) (936, [second walkthrough](https://www.dofuserie.com/quetes/des-koeurs-du-tonnerre/)). At level 188 the player accepted from Régisse and used the password to collect the crate. The first harbour victory dropped the message but waited on Matt's objective. After fixing the branch check, the player won again and read the message. Loopine, the three prison doors, Rose's picnic, the hidden mine and the crate led to Nitrô. His defeat dropped the plans and another crate. Five successful group fights gave ten Skorilles (1, 1, 4, 3, 1). The player abandoned a separate encounter with Draguisla Bonita, which paid nothing.
- The mercenary took 50 kamas and accepted the same card on the return visit. The table sent element 515316. After correcting that binding, the click consumed the parcel, advanced the objective and also exited the cellar. The final binding suppresses the incidental teleport on delivery. A server test checks this for both employers. Thélène gave the fuse. Régisse inspected the three parts, then Hanniboul took the plans, ten Skorilles, the Boulet Bronzé and the fuse. Step 1552 paid 5,894,543 XP, 157,924 kamas and one Puissant Parchemin de Sagesse (805) at level 189. The extra crate and agency message remained in the bag. Only the Régisse route was played end to end.

After a server restart and client reconnection, all ten completions were still present. The character retained 5 tokens of each kind, 100 Orichors and the wisdom scroll. No second payment occurred.

The register measures one completed route per quest. It does not certify every dialogue branch, combat mechanic or seasonal world state. The weekly card dialogue was reordered after the run to mention the third card only after the third choice.
