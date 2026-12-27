# Ivory season replay on 3.6

Set `IvoryUntil` in `config/events.json` to an ISO 8601 timestamp with a UTC offset. The replay stays closed when the setting is absent, null or in the past.

Speak to Joris at the dragons, then again at the portal in [-2,-2]. Have him examine all four column sites. After the plan is complete, each victory grants one light per defeated group member, excluding dungeon bosses. Summons do not count. A single additional roll per eligible victory can give ten extra lights in the same region.

| Column | Outdoor subareas | Dungeon subarea | Boss excluded |
| --- | --- | --- | --- |
| Amakna [10,21] | 4, 103 | 528 Donjon des Forgerons | 252 |
| Moon [32,12] | 166 | 700 Village Kanniboul | 2960 |
| Wabbit [24,-12] | 164 | 537 Château du Wa Wabbit | 180 |
| Otomaï [-49,9] | 453 | 460 Grotte Hesque | 1027 |

Return to each site with 120 lights of its type and speak to Joris. When all four columns are lit, return to the portal. The 3.6 client lacks the later light items and column interactions, so the server keeps per-character counters and reports progress through notices. This implementation excludes the special expeditions and the exchange of surplus lights.

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/saison-ivoire.html) describes the outdoor areas, dungeon eligibility and boss exclusion. [Dofuserie](https://www.dofuserie.com/saison-ivoire-lumieres-de-la-source/) also describes a rare ten-light bonus. Neither source gives a numeric probability. The replay uses an estimated 1% by default. Set `IvoryBonusPercent` from 0 to 100 to adjust it. Zero disables the bonus. The four dungeon subareas were identified by joining entrances and room maps in the 3.6 world database.

## Reproducing the dungeon check

Use an isolated event profile with all sites examined, zero counters, and `IvoryBonusPercent` set to 100. In the 3.6 client test the character was level 200 with increased stats and went straight to each room. Check the saved Iv counters in Amakna, Moon, Wabbit, Otomaï order after each victory.

| Room | Starting monster templates | Expected counters |
| --- | --- | --- |
| 157548544 | 4151, 211, 214, 212 | 0, 14, 0, 0 |
| 87295489 | 153, 119, 155, 118 | 14, 14, 0, 0 |
| 116392448 | 65, 68, 97, 96 | 14, 14, 14, 0 |
| 5243139 | 1064, 1022, 1060, 1065 | 14, 14, 14, 14 |
| 87296515 | 252, 118, 153, 155 | 27, 14, 14, 14 |

The Wabbit group summoned two additional fighters. The last room included boss 252. Neither summons nor the boss increased the count. The forced roll verifies the size and frequency limit of the bonus within a victory. It does not measure the official probability.
