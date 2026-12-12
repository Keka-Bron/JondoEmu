# Wanted Notices native validation

The catalogue contains 82 quests. The ordinary capture and delivery handlers cover 81. The Count Harebourg notice (630) uses the dungeon exit and a final conversation with Baron d’Ouillard.

## Restored behaviour

- Wanted captives are granted by the quest capture handler. They are excluded from ordinary loot. Hand-ins remove the equipped captive and any old duplicate that stayed in the bag.
- Ordinary monster groups can appear on five public Otomai’s Ark maps, letting Armada the Invincible spawn there.
- Atcham’s designated contact is the Colonel’s Krosmoglob. The separate Astrub jailer entry belongs to Fouduglen.
- The Count Harebourg notice credits the dungeon exit after the boss victory. The native run confirmed the victory, exit to map 112204547, and the final reward paid by the Baron.

- Flasho is handed in at Baka Laive’s map in the Buried Village militia. Its quest marker points to a different map without either listed jailer.

- The monster AI evaluates summon replacement spells against their actual target and preserves their scripted state trade-off. In a native Dremoan fight, a revived Zombie was transformed and Dremoan became vulnerable.

- The Shushu starts its shield-release spell when its AP and a free destination allow it. The native run observed the spell twice before the capture and Amakna hand-in.

## Completed in the native client

The private 3.6.10.11 client used a boosted level-200 QA character, prepared alignment prerequisites for Bonta and QA travel between maps. Frigost access was prepared in the QA fixture. Fuji Givrefoux’s capture and hand-in occurred in separate native QA sessions. The recorded runs used the quest poster, a real encounter with its wanted criminal, a capture and the jailer’s actual dialogue. The quest journal and inventory deltas verified completion and payment. The 1682, 1686 and 1687 captures are recorded in the battle journal. The earlier 1682 run also reproduced the duplicate captive, and its hand-in removed both copies for one payment.

| Quest | Wanted criminal | Jailer ID | Reward |
| --- | --- | --- | --- |
| 550 | Fuji Givrefoux | 1281 | 4 Ice Kamas and 1,560 Avitons |
| 551 | Dremoan | 1281 | 4 Ice Kamas, 1,680 Avitons |
| 552 | Flasho | 1281 | 4 Ice Kamas and 1,860 Avitons |
| 553 | Viti Glourson | 1281 | 4 Ice Kamas and 1,860 Avitons |
| 630 | Count Harebourg | 1999 | 5 Ice Kamas, 2,040 Avitons |
| 1289 | Glourdorak | 1999 | 5 Ice Kamas, 2,040 Avitons |
| 1290 | Mekamouth | 1999 | 5 Ice Kamas, 2,040 Avitons |
| 1291 | le Psikopompe | 1999 | 5 Ice Kamas, 2,040 Avitons |
| 1292 | le Chevalier de Glace | 1999 | 5 Ice Kamas, 2,040 Avitons |
| 1293 | Culbutœuf | 1999 | 5 Ice Kamas, 2,040 Avitons |
| 1519 | Aigripoil | 2358 | 1,320 Avitons |
| 1563 | Gein | 2358 | 2,040 Avitons |
| 1605 | Hin | 2358 | 1,560 Avitons |
| 1714 | Atcham | 2358 | 2,040 Avitons |
| 1762 | Takomako | 3338 | 2,040 Avitons |
| 1856 | le Shushu Debruk'Sayl | 2185 | 1,680 Avitons |
| 1928 | Crasper | 3064 | 17 Alitons |
| 1565 | Pantèroz | 2358 | 1,080 Avitons |
| 1606 | Sicogne | 2358 | 2,040 Avitons |
| 1622 | Tyranne la Terrible | 2185 | 480 Avitons; reopening the dialogue offered no second payout |
| 1623 | Naganita | 2185 | 720 Avitons |
| 1624 | Nenufor Tilotus | 2185 | 960 Avitons |
| 1625 | Fojumo | 2185 | 1,200 Avitons |
| 1626 | Anatak Diskedor | 2185 | 1,440 Avitons |
| 1627 | le Guerrier du K.O | 2185 | 1,680 Avitons |
| 1628 | le Grand Kongoku | 2185 | 2,040 Avitons |
| 1680 | Sam Sagaz | 3064 | 2 Alitons |
| 1681 | Maître Boulet | 3064 | 3 Alitons |
| 1682 | Roub' Ignolles | 3064 | 4 Alitons |
| 1683 | Bouss Baybe | 3064 | 5 Alitons |
| 1684 | Nono le Wobot | 3064 | 6 Alitons |
| 1685 | Armada l'Invincible | 3064 | 7 Alitons |
| 1686 | Dragodingo | 3064 | 8 Alitons |
| 1687 | Degolas | 3064 | 9 Alitons |
| 1688 | le Prince Marchand | 3064 | 10 Alitons |
| 1761 | Buldalazred | 3338 | 2,040 Avitons |
| 1767 | le Homard Medali | 3338 | 2,040 Avitons |
| 1834 | le Khepricorne | 3605 | 2,040 Avitons |
| 1857 | Predagob | 2185 | 1,860 Avitons |
| 1922 | Gobrechaun | 3064 | 11 Alitons |
| 1923 | la Vashkiwi | 3064 | 12 Alitons |
| 1924 | Jérart Dupaindur | 3064 | 13 Alitons |
| 1926 | Mogligli | 3064 | 15 Alitons |
| 1927 | Glandaf l'Aigri | 3064 | 16 Alitons |
| 1929 | Carter le Pillard | 3064 | 18 Alitons |
| 1930 | le Sans Visage | 3064 | 19 Alitons |
| 1932 | Darma | 3064 | 14 Alitons |
| 1933 | le Fantôme Braïdeur | 3064 | 20 Alitons |
| 2524 | Ganos | 2358 | 2,040 Avitons |

Glourdorak (1289) used Gloursofulgur in the two-client native retest. Ending the marked character's turn beside Glourdorak lifted his invulnerability. The other character defeated him during that opening, and the jailer paid the reward after delivery.

The project can identify 82 distinct Wanted Notices so far. The table records the native hand-ins and rewards documented during this restoration. The previous README reported 35 without identifying every quest. The existing played-quest locks and commit `ea6e60c` identify 33 previous IDs. The counter uses the union of identifiable previous IDs and completed native runs to avoid counting an unidentified older run twice.
