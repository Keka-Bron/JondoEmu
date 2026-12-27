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
