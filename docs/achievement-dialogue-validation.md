# Achievement dialogue checks

These runs used a Dofus Unity 3.6.10.11 client on isolated local worlds. The driver read the game UI and clicked the NPCs and their replies. Travel to the first NPC was accelerated. The test saves started at level 200 with the listed prerequisites. The target achievements and marks were absent. All earned and claimed IDs were checked again in the saved database.

## Order oaths

[Mot d’Ordre](https://www.dofuspourlesnoobs.com/mot-dordre.html), [Ordre du jour](https://www.dofuspourlesnoobs.com/ordre-du-jour.html), [Mettre en Ordre](https://www.dofuspourlesnoobs.com/mettre-en-ordre.html), [Dans l’Ordre des choses](https://www.dofuspourlesnoobs.com/dans-lordre-des-choses.html) and [Vos désirs font désordre](https://www.dofuspourlesnoobs.com/vos-desirsfont-desordre.html) all end at the ruler of the character’s city. The [video description by SkalleSGR](https://www.youtube.com/watch?v=DWYJ6gaW4Rk) specifies the repeat oath. The character-level gates follow the catalogue, including [level 190 for the fifth oath](https://teckium.fr/succes-dofus-3/succes/1396-vos-desirs-font-desordre/).

| City and order | Native reply → line | Results after collecting rewards |
|---|---|---|
| Bonta, Cœur Vaillant | 25750 → 21457 | 1392–1396, each once |
| Bonta, Esprit Salvateur | 25751 → 21458 | 1392–1396, each once |
| Bonta, Œil Attentif | 25752 → 21459 | 1392–1396, each once |
| Brâkmar, Cœur Saignant | 65178 → 48904 | 1392–1396, each once |
| Brâkmar, Esprit Malsain | 65180 → 48905 | 1392–1396, each once |
| Brâkmar, Œil Putride | 65181 → 48906 | 1392–1396, each once |

For each row, a separate save had the five apprenticeships already finished. Talking without making an oath earned nothing. Only one oath appeared at a time, starting with the earliest missing one. This catch-up order is inferred. Reopening the dialogue after the fifth showed no oath. The other city offered none. The delivery checks covered the reward window, XP and kamas. Jondo offers the entire ornament catalogue by design, so visibility of the wings cannot demonstrate a new unlock.

`OrderOathTests` also progress through the five apprenticeships one at a time, including the level just below each threshold, the other ruler, repeated checks and repeat claims.

## Divine audiences

Each save started with the prerequisite quests and achievements already complete. In game, the herald took the character to the private audience. Each gift required a final confirmation before the achievement appeared. The three columns of rewards were checked on separate saves, along with the five title claims.

| Dimension and guide | Achievement / title ID | Blessing for 30 fights | Kamas | Consumable → effect for 15 fights |
|---|---|---|---:|---|
| [Enutrosor](https://www.dofuspourlesnoobs.com/enutrosor.html) | 1077 / 156 | 15353, +50 prospecting | 100,000 | 15355 → 15354 |
| [Srambad](https://www.dofuspourlesnoobs.com/srambad.html) | 1107 / 157 | 15579, +10% critical hits | 100,000 | 15580 → 15581 |
| [Xélorium](https://www.dofuspourlesnoobs.com/xeacutelorium.html) | 1147 / 162 | 15963, +100 wisdom | 100,000 | 15965 → 15966 |
| [Ecaflipus](https://www.dofuspourlesnoobs.com/ecaflipus.html) | 1427 / 203 | 17665, +30 critical damage | 100,000 | 17667 → 17666 |
| [Osavora](https://www.dofuspourlesnoobs.com/quetes-d-osavora.html) | 8860 / 485 | 31992, +2 summons | 100,000 | 31994 → 31993 |

Cross-checks include [JeuxOnline](https://dofus.jeuxonline.info/article/14144/quetes-enutrosor), [Guide Dofus](https://guidedofus.com/v2/xelorium) and [Teckium](https://teckium.fr/succes-dofus-3/succes/8860-les-terrains-de-chasse/). The 3.6 item data supply the effects and durations where a guide leaves a question mark. The links between the native replies, spawn cells and landing cells are inferred.

On a second set of visits with one missing achievement per dimension, none of the five audiences was granted. Sram and Ecaflip used the native refusal replies 22600 and 27312.

The five payments increased the balance by 500,000 kamas before claiming the achievement rewards. The five consumables were used through the test driver's item-use request. Each use put its effect in slot 21, replacing the previous one. Direct blessings occupied slot 22. With Enutrof's blessing active, Sram offered the two other choices. Winning an Incarnam fight reduced the remaining count from 30 to 29. We checked the recorded durations without playing all 15 or 30 fights. Atroskulda gave emote 141 and returned the character to Ecaflipus. Repeating the audience did not pay again.

`DivineAudienceTests` checks each missing prerequisite separately, the invitation, the three choices, the single grant, the title and the final conversation with Atroskulda.
