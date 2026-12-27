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
