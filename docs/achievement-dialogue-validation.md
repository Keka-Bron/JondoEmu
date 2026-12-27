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

In the Queen of Thieves exit room, the Queen keeps her normal dialogue before, during and after the invitation. Sram stands on another cell and disappears after the audience. The client test opened both dialogues separately and collected the kamas and achievement once.

`DivineAudienceTests` checks each missing prerequisite separately, the invitation, the three choices, the single grant, the title and the final conversation with Atroskulda.

## Skeunk's Hideout

The [Dofus pour les noobs walkthrough](https://www.dofuspourlesnoobs.com/repaire-de-skeunk.html) and the [JeuxOnline guide](https://dofus.jeuxonline.info/article/13860/repaire-skeunk) describe the brooches, the Famished Doll and both exchanges. [Guide Dofus](https://guidedofus.com/v2/repaire-de-skeunk) gives the party sizes and sister levels. For five to seven players, the order in which the extra Koalaks join the team is inferred. The [Kaliptus Dofus guide](https://www.dofuspourlesnoobs.com/dofus-kaliptus.html) and [Dofuserie](https://www.dofuserie.com/dofus/dofus-kaliptus/) give the prospecting range. [Teckium](https://teckium.fr/succes-dofus-3/succes/9056-haleine-fraiche/) identifies the achievement.

A solo Crâ used a key at Kakolak. A first loss to a lethal doll produced no brooch. Kakolak allowed the character to resume. The five subsequent fights ended in victory and moved the character to the next room.

| Room | Opponents seen in the solo fight | Brooch added |
|---|---|---|
| 107481088 | Diamantine, level 480 | 7938 |
| 107482112 | Émeraude, level 240, with two dolls | 7936 |
| 107483136 | Rubise, level 480 | 7937 |
| 107484160 | Saphira, level 360, with a Famished Doll | 7935 |
| 107485184 | Skeunk and the Famished Doll, level 120, with all four sisters at level 60 | None |

The character had extra vitality and elemental characteristics. Movement and spells were driven through the client and the local test driver. The Famished Doll ate summons (710) and burst (711) in both rooms. This run checked opponents, drops and progression. It did not measure combat balance. Automated tests cover the eight party sizes.

In room 107486208 the character held 11 of each type of boomerang and kept one of each. Diamantine taught spell 364. Skeunk took all four brooches, granted item 8072, unlocked 9056 and sent the character back to 63310595. Claiming the achievement gave XP. Returning without brooches offered only the exit. The two NPCs' positions, exact links between the native replies and the check of the character's dungeon victory counter are inferred.

The first run gave the standard maximum roll for NPC gifts. After switching this exchange to the normal item roll, four exchanges on a prepared save with four sets of brooches yielded **26, 10, 16 and 14** prospecting, with one achievement claim. The already learnt spell could not be bought again, even with 11 boomerangs of each type. Separate saves covered no dungeon victory, a missing brooch and one stack of nine boomerangs. These invalid trades took nothing.

## Forgelave and Sylvestre

- **Forgelave (1656)**. After the two prerequisite achievements, click the anvil at the end of the stone bridge and question Volkaragnar about the Fratrie. The last reply completes the achievement. See [Dofus pour les noobs](https://www.dofuspourlesnoobs.com/quecirctes-du-dofus-forgelave.html) and [Dofuserie](https://www.dofuserie.com/dofus/dofus-forgelave/).
- **En attendant le printemps (7761)**. After the two required achievements and Flovoraison, follow Silvosse, talk to him again and finish the seed sequence. The completed objective survives the removal of the quest item. See [Dofus pour les noobs](https://www.dofuspourlesnoobs.com/qui-nous-protege-du-protecteur-p2.html) and [Teckium](https://teckium.fr/succes-dofus-3/succes/7761-en-attendant-le-printemps/). The clearing is identified from [the earlier visit with Ofsi](https://www.dofuspourlesnoobs.com/par-l-heritage-qui-vous-lie.html). The cells and automatic return to the forest are inferred. The planting scene uses the client's dialogue without an additional tree animation.

Two separate saves covered the positive and negative paths in the Unity client. Prerequisites were staged and travel to the bridge and forest used test shortcuts. The eligible character had no pine cone in the bag. The anvil, conversations, visit to Albuera, returns and claims ran in game. Both achievements stayed locked until their final replies. Claiming delivered one item each (19398 and 29136), with no second offer. The save without achievements 1654 and 5222 had neither offer. Both inventories were checked again after logout.

## Dremoan's Germ

[Dofus pour les noobs](https://www.dofuspourlesnoobs.com/on-recherche-dremoan.html) and [Dofuserie](https://www.dofuserie.com/quetes/on-recherche-dremoan/) describe the zombie and the Germ. Spell 2415 has three possible rows. Each turns a zombie into a Germ (2971), with a different grade. The planner used to ignore all three as unlikely and looked only for summons on Dremoan's own side.

In the ninth year at Skale's school, Dremoan used to leave the character's summons in state 74 without planting the seed. The first fight ended in defeat. On the same saved assignment after the change, Dremoan targeted the Crâ's transformed Cawotte with 2415, the Germ appeared and Dremoan became vulnerable. The player withdrew, killed Dremoan and returned the form to Skale. The tests also exercise Dremoan's own zombies, including a monster without a summoner, and reject a target that lacks the state.

## Bizutage and Skale's training

[Bizutage](https://www.dofuspourlesnoobs.com/bizutage.html) asks for six different recruits. [L’école fantastique](https://www.dofuspourlesnoobs.com/leacutecole-fantastique.html), [the first year](https://www.dofuspourlesnoobs.com/formation-des-premiegraveres-anneacutees.html) and [the tenth](https://www.dofuspourlesnoobs.com/formation-des-dixiegravemes-anneacutees.html) distinguish the recruit's card from the form returned to Skale. [Guide Dofus](https://guidedofus.com/v2/lecole-fantastique) also describes a weekly draw. The client lists the same bounty monsters as sources for cards 14938–14943. Skale's line 16487 explicitly allows a different year the same week.

The exact historical draw is unknown. All ten years share a reproducible weekly pick at the Paris reset. A formation already under way keeps its recruit, including on reconnect. An older save retains its original assignment. The year determines the ally's grade and the previously captured prisoners determine the opponent. The winning participant receives the surviving ally's card once. Cuerbax's evaluations use their existing rooms and rosters.

The test used a level 200 Crâ with boosted stats and one preselected captured bounty per year. Only the local server's clock advanced between weeks. The first recruit survived a reconnect. The player won each of the ten years and turned in each form. After eight wins there were five distinct cards. Dremoan's fight gave the sixth card and unlocked Bizutage on the ninth win. A repeat card did not produce a second copy.

For the last year [the Hyperscampe](https://www.dofuspourlesnoobs.com/on-recherche-l-hyperscampe.html) defeated the solo character. On a clone, we changed the initial bounty prerequisite to [the Ice Knight](https://www.dofuspourlesnoobs.com/on-recherche-le-chevalier-de-glace.html) while retaining the same assigned recruit and all ten quests' progress. Losing that recruit ended the first attempt without a win or report. The next attempt won and Skale accepted the sheet. The save contains all ten completed years (1446–1455), six cards in quantities of one and one claim each for Bizutage (1030) and Formation pratique (1031). Tests exercise all 60 year/recruit combinations. The in-game runs cover one win per year.

## Rivet and flat healing

The glyph of [the Hyperscampe](https://www.dofuspourlesnoobs.com/on-recherche-l-hyperscampe.html) uses effect 407. [DofusDB's Rivet](https://dofusdb.com/sorts/rivet) and the two levels of spell 3196 agree on 100 and 200 HP. Unlike the elemental healing spells, these amounts do not scale with characteristics or +heals. They still use the common healing path for missing life, incurable targets, reactions and combat messages.

On the first attempt, the server logged effect 407 as unknown. In a second fight the character ended the turn on the blue glyph with 39,314 HP and gained exactly 200 HP to reach 39,514 before the next blow. The boss remained invulnerable to a lone player. This checks the glyph heal, not a group victory. The focused tests cover the two printed amounts and the cap when only 35 HP are missing.

## Prospecting and loot

The character sheet, group details, mod character view and loot roll now use the same Chance and Prospecting bonuses. This includes equipment and temporary alterations. The calculation combines all Chance before dividing by ten. The existing drop curve and exclusions are unchanged. [JeuxOnline](https://dofus.jeuxonline.info/article/2084/prospection) describes the Chance conversion. [Dofus pour les noobs](https://www.dofuspourlesnoobs.com/butin-et-prospection.html) flags its old drop formula as outdated.

The client showed **247** with 9 invested Chance, 43 scrolled, 28 from gear, 14 direct Prospecting and a timed 125 bonus. The test used the bonus from the supplied Temporis VIII catalogue in an outdoor fight, as described in the [event guide](https://www.gamosaurus.com/jeux/dofus/dofus-temporis-8-bonus-journalier-ou-aller-aujourdhui-osatopia-2). Classic servers do not need that catalogue. With the bonus removed the same equipment gave **122**. A local trace at the point of distribution recorded 247 (×1.602016) and 122 (×1.058620) in two victories. The trace is absent from the shipped code. Removing the effect via the test command refreshed the sheet at fight end. A separate timed expiry took the open sheet from 247 to 122 without a fight or reconnect.

## Eternal Gardens manuscript

[Dofus pour les noobs](https://www.dofuspourlesnoobs.com/sanctuaire-des-jardins-eternels.html) explains that each page must be read. The [first page](https://dofusdb.com/objets/premiere-page-du-manuscrit) and [Exploration achievement](https://dofusdb.com/succes/sanctuaire-des-jardins-eternels-exploration) agree with the five items in this client. Books 34304–34308 open documents 745–749. The five server-only objectives now remember those readings separately. Receiving a page, reading a page twice or opening the complete book does not add another objective.

Before the change, five successful reads granted nothing. On the fixed server the test character bought the raid from the guild shop, entered and collected four pages at [22,9], [12,20], [19,15] and [9,14]. Five reads out of order, including a duplicate, left four marks and no achievement. The corridor was still locked. On a clone with the four access prerequisites prepared, a second raid furnished the fifth page at [16,12]. Reading it granted 9043 and one complete manuscript (34309) was claimed and opened. A further read of the fifth page gave nothing extra. Both runs used the one-player test setting and travel shortcuts. This checks the achievement, not the guardian fights. The code tests cover level 189 versus 190 and all five possible last pages.

## Gigalodon salt

The [Dofus pour les noobs raid guide](https://www.dofuspourlesnoobs.com/gouffre-du-gigalodon.html) and [Zeminal's floor guide](https://zeminal.tech/types-de-raid/2/guide) both describe the condition as the **visible raid balance** reaching 100. Salt spent on light has left the pool. Check the same snapshot used for the panel after harvesting or a fight, credit the members of that raid, and leave outside guild spectators alone. Achievement 9054 keeps the client's level 190 requirement and grants title 573. A copy of a crystal across a map edge shares its harvest and respawn with the original. The 34 images correspond to 23 deposits. Four approach paths were missing walkable cells present in the client. A fifth crystal, at [2,6], is surrounded by water. Only that deposit allows the extra reach from its nearest three bank cells.

A one-player test raid with the five floors accessible reached 18 by harvesting, then 19 after a win in the dark. Another fight ended in defeat and left 19. A second raid with lighting held up started at zero. The test character used all 23 sites with natural regrowth and reached 99 without a grant. At 100 the claim appeared and the character collected the title. At 101 there was still one completion and no personal stack of 32464. After narrowing the reach exception to the one bank, a third run started at 95 and used in-client clicks on the five previously inaccessible crystals. The fifth click earned the achievement. Travel between sites was assisted. Multi-member attribution, spending, a loot jump over 100 and level 189 versus 190 are covered by code tests.

## Emerald season

[Operator settings, sources, six scrolls and client checks](emerald-replay.md) for Aerafal's auspices. The replay is off by default. Local account gifts supply the six scrolls. The four confirmed offers at the village Zaap take the coins earned by the achievements.
