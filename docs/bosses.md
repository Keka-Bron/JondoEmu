# Monster and boss mechanics

How the fight engine runs what the monsters' spells say — a boss's invulnerability and what lifts
it, the glyph that kills whoever stands in line, the confusion that turns a player's aim. None of it
is written per boss: it is the monsters' own spell data, the same rows the class spells are made of,
run by the one effect engine (`EffectEngine`, `FightHandler`).

Sources: the client's data in `bases/world.db` (`SpellLevels.EffectsJson`, `StatesCriterion`,
`MonsterTemplates`), the client's own texts in `Translations`, the captures, and the
dofuspourlesnoobs guide for what each boss is meant to do. Where a reading is inferred and not
measured, it says so below.

## The behaviour spell

Every monster grade names a `startingSpellId` — a `SpellLevels.Id`, its **behaviour spell**. 157 of
the 209 bosses have one; it is where a boss keeps what makes him one. Conde Kontatrás's Carrillón
(3642) makes him invulnerable for the whole fight, lays the time glyph at each of his turn starts,
confuses every player at theirs and alternates his odd and even turns.

It is cast when the fight begins (and when a monster joins one: a dream wave, a monster's summon),
announced like any cast. It is not an attitude: its triggered rows are **armed** (below), for good.

## Armed rows

A monster spell's row that waits on a trigger (`triggers` other than `I`) is armed at the cast on
**every fighter its mask and zone name**, and goes off on that fighter alone when the trigger happens
to him — the model of the game's own triggered buffs. The guide on Klim puts it plainly:
Carcassetagne "is applied to Klime and every monster: at the start of each of THEIR turns". Its
conditions (states, life, the attacker `O`, the telefragged `T`…) are read when it goes off; its
side, kind and zone when it is armed. A row's `delay` holds the trigger back ("not before turn 3"),
it does not delay what the row does. Rows armed by the behaviour spell with no duration last the
whole fight; others their duration, or to the next round.

The class spells keep the hooks their captures measured. The line is drawn at the spell:
`PlayerSpells` is every class spell and everything it chains, lays or summons; the rest are the
monsters'. So no class capture changes.

## Triggers

Fired now: `I`, `TB`, `TE`, `X` (death, with the killer as `O`), `DBE`, `DM`, `DR`, `D`, `DN DE DF DW
DA` (damage by element), `DBA` (by an ally), `DCAC` (melee), `DI` (by a summon), `CDN CDE CDF CDW CDA`
and `CDM` (the bearer deals damage), `H` / `CH` (healed / heals), `EON<n>` / `EOFF<n>` (a state goes on
/ comes off, including by expiry and by its caster's death), `EACT<n>` (with `EON<n>`: nothing here
puts a state on without it being in force), `P` (pushed), `TP` (teleported), `M`
(moved), `PD` (collision, pushed), `PPD` / `PMD` (somebody pushed into him), `APA` / `MPA` (AP / MP
lost), `TR<spell>` (a life threshold reached), `EK:<mask>` (someone the mask names died),
`EC:<op><n>:<mask>` (the count of what the mask names came true), `CTT<counter><op><n>` (a counter
came to a value), `CTD<counter>` (a counter went down), `CCMPARR`, `Y`.

A hit on an **invulnerable** fighter still fires `D`, its element, `DM`/`DR` — Kontatrás is
invulnerable all fight and it is being hit that lifts it. Not `DBE`, which the Influencia capture
shows untouched.

Not fired yet: `DTB`, `DTE` (as triggers), `DS`, `DG`, `DT`, `DV`, `VE`, `CI`, `MS`, `MA`, `R`,
`SREF`, `CMPARR`, `CDS`, `CC`, `DIS`, `CT`, `CDBE`, `XDM`, `CDCAC`, `DCCBE`, `LPU`.

Meanings that are **inferred**, not measured: `PMD` taken as the same collision as `PPD` (Obsidiantre's
lift is written on it and the guide lifts him by pushing into him); `DCAC` read as melee; `CTD`
read as the counter going down (the 3.8 client's trigger parser names `CTD` beside `CTT`; its one
row, the Matriz Turquesa's 33090, is answered by rows that set its state by the counter's value, and
only a "take one" moves that counter).

## Effects

Besides everything the classes use:

| Effect | What it does |
|---|---|
| 952 | Switches a state off while its row lives — how 15 bosses lose their invulnerability |
| 793, 1018, 1019 | Sub-casts: the candidate casts (793); the trigger's source casts at the candidate (1018) or at itself (1019) |
| delayed sub-casts, 950, 951 | wait their delay and happen when their round comes |
| 1099, 784, 1100, 1104-1106, 1101 | Teleports; onto an occupied cell they **swap** (telefrag), unless one is Indesplazable |
| 2872 | Life threshold: the blow stops at #1 % of the maximum and fires `TR<spell>` |
| 780, 1034, 147 | The last ally to fall comes back as the caster's summon, Zombi (state 74) |
| 402, 1165 | End-of-turn glyph; glyph |
| 2018 | Dispels the caster's glyphs (of the named spell) |
| 2023, 1026 | Sets the caster's runes / glyphs off now |
| 132 | Dispels every dispellable row |
| 140 | The bearer's next turn is lost |
| 1021, 1022, 1023 | Forced push, pull, swap: the Indesplazable too |
| 1036, 1045 | A spell's cooldown cut / set |
| 275-279, 85-89 | Damage: % of the caster's missing / current life |
| 1063-1066 | Fixed damage |
| 1067-1071 | Damage: % of the target's life |
| 1123-1128 | Damage: % of the blow that set it off |
| 1131-1140 | Damage: #2 per #1 AP / MP the target spent |
| 4040 | Prison glyph: a mark that fires nothing, drawn as a prison glyph in the colour (3.6) or mark id (3.8) of its value (the Jail Manager 31992, Ruptura Ébano 33148) |
| 4074, 2048 | Preview mark (fires nothing; drawn only by a protocol with a preview kind) and its dispel, of the die's spell (Gardien de la Source 33103, Huracán Esmeralda 33105) |
| 2118 | Dispels the glyphs on the aimed cell, of the die's spell; not traps, runes, walls or previews (Amalgalma 32954) |
| 4075, 4076 | Gives back / takes off the board the zone's cells: nobody walks, is put or teleported there (Titan's previews 33303/33304, Ruptura Ébano) |
| 2191, 2193 | The caster's body takes / gives back the zone's cells besides his own: a blow aimed at any of them is a blow on him, once, they block walks and sight, and the client is told cell by cell (FightActionCreateHitbox / RemoveHitbox). A 2960 whose one target is the caster casts its child at every one of its fixed cells, wherever he stands: the Cólera de la Protectora's eight cells round 261 (32972), the Flor Maldita's (32006), Gigalodoom's (32015) |
| 4080 | Teleports the caster to the aimed cell, facing the die's side (the Dard's Túnel 33279-33281) |
| 2187 | The caster walks up to the target with the MP it holds, spending them (Dragoprismas, Posesombra 32945, 31280) |
| 1044 | Immunity to the die's spell: its rows no longer name the bearer (Matriz Turquesa 33090, Defensa de los Reyes 9048) |
| 2848, 2849 | ± #1 % of the bearer's own MP on each of his turns (characteristic 135) |
| 2834-2841 | ± #1 % of the bearer's own strength, agility, intelligence, chance (127, 126, 129, 128), in blows and heals |
| 4041 | #1 % of all the damage he deals, multiplying last (197; Carbosaurios 32795) |
| 2804, 2868, 2871 | Already rows on their characteristics: ranged damage dealt (120, read by the blow); size (140, read by nothing here; 2871 now counts as a minus) |

Glyphs laid by spells are shown to the client with the format measured on the classes' glyphs, in
the colour their row carries (Kontatrás's is 0, black); they last their caster's turns and go when he
dies. A monster's aura (1091) gives while one stands in it: leaving it takes its spell's rows away.

## Masks

`T` — telefragged by this spell ("se generan cuando dos entidades intercambian posiciones debido a
los efectos de teletransportación de un hechizo", the Xelor's sheet). `W` — a teleport of this spell
found no cell to land on: **inferred**, the reading that makes the guide true on Kontatrás ("if a
required symmetric cell does not exist, the fight ends with all characters dead"). `U` — the fighter
this cast summoned or revived, applied once it is on the board. `H` — enemy characters, as `L`.
The kind letters `m`/`M` do not include the caster.

## Other rules

- A spell level's `StatesCriterion` (`HS=56`, `HS!56`, `&`, `|`, brackets) is honoured by the monsters.
- A monster's spell runs its rows in the order they are written, blows included: "952, then the
  blow, then 406" lands its blow on a boss made vulnerable by the 952.
- Monsters respect their spells' initial cooldowns and "needs a free cell", and cast their mechanics
  spells (states, glyphs, teleports) once a turn.
- A monster's summons play their own turns.
- When a monster dies, the rows it put on others and the rows it armed go.
- A Pacifista deals no damage.
- **Osavora's seasons** (`Managers.OsavoraFights`): a fight of Osabana (subarea 1040) gives its scene
  the week's season -- states 6245 Naissance, 6246 Chasse, 6247 Repos -- and its first monster stands
  for the scene and casts «Temporada de …» (31050-31052) on everybody. The monsters' starting spells
  cast «[!] Initial Saison» (30992): its server rows give them the three states and then 31553, a
  spell the client lacks, which here takes off those the scene does not carry -- what its client
  rows say the spell does. Then their own rows: +1 MP in the Naissance, +20 % final damage in the
  Chasse, +20 % vitality in the Repos (31293), and each fifth blow taken the season's reaction.
- **Gargandias** (`Managers.Gargandias`, `Handlers.GargandiasHandler`): his temple's door in Osabana
  (539214) leads to the Offering Room, whose altar (NPC 7752) takes the season's offering -- 31666,
  31623 or 31523, 1, 2, then 3 of it, five tries an Osavora week -- and gives the alteration 777; the
  grate (539273) takes it and leads to the Graogarm Room, where the fight against 8062 begins on the
  arena 237241609, four people at most; the titan's NPC (7751) waits there with the way out. Open
  from Friday 19:00 to Monday 8:00 in Paris (world event 250, 3660 minutes). INFERRED: the altar's
  tree, the rooms' chaining and the cells; his phases are his starting spell's (31097).
- **Zuhul's altar** (`Managers.ZuhulAltar`, `Handlers.ZuhulAltarHandler`): on the summit of his
  terrace (243139584) the element 542525 offers the client's choice 112, «Elige uno o varios
  fortalecimientos:». The reinforcements picked, alterations 907-912 (one fight each, 811), are borne
  only with their «Revancha» (34630-34635, paired by colour), and they lend their spells 33093-33098
  (`content/fights/alteration_spells.json`). The launch of a fight there spends one Revancha for each
  reinforcement a fighter bears, won or lost; one with no Revancha left is taken off with its spell.
  A world without the island has no altar. INFERRED: the element, and the answer read as the whole
  set borne. Zuhul and the Dard stand off the board (npc_fights «offBoard»).

## Zones

Every letter is drawn the way the client's zone factory builds it (`Zone`, read from the shape
classes of the 3.6.10 GameAssembly): the cross family `P X Q + # *` (Q and # without their centre,
param2 counted in steps along each ray), the circles `C O I`, the lines `L /`, `T -` and `l` (its
param1 the first step and param2 the length), `U` (a V bent back towards the caster), the cone `V`,
the fork `F`, the squares `G W`, the boomerang `B`, the checkerboard `D` (D60 and D61 its two
colours), the rectangle `R`, the outside circle `Z`, and `;`, the cells named outright.

`c` (3.8, 246 rows) names its cells as (dx, dy) steps from the centre, written for one way (the
zone's `forcedDirection`) and turned a quarter at a time to the way of the cast, as the 3.8 client's
zone builder does; written for no way (-1, 227 rows) it is never turned. A cast on one's own cell
turns it to the caster's facing: **inferred** — the Dard's kill lines (Trituración 33187), written
for ways 5, 7 and 1, lie on the board only from the posts its Túnel sends it to facing those ways.

## What is not there yet

Waves and altars of the newest dungeons; effects 202, 2020, 786, 107 (damage returned), 1189, 2184, 2188, 2027, 2194; the
confusion effects 770-775 are shown but do not turn a player's aim. Cells taken off the board
(4076) are not announced to the client (the frame is not measured); 2189 (an animation) only reaches
the panel; a prison glyph does not hold anybody in (the spells' `ignorePrisonGlyph` is not read).
