# Dungeons

Going in, moving from room to room, killing the boss and leaving. Measured on
`Mazmorras\mazmorra de los jalatós completa`, which is someone walking the Corte del Jalató Real
from end to end, and on the client dump.

---

## 1. What Ankama does

The capture shows dungeon 1 whole. Eleven maps and five fights, with a pattern that repeats
exactly five times:

```
120063489   entrance, with the guardian (NPC 173, «Rotabla, el pastor»)
121373185   room 0   ┐
121373190   corridor ┘ fight
121374209   room 1   ┐
121374214   corridor ┘ fight
121375233   room 2   ...
121373187   room 3
121374211   room 4   ← last one: the boss
121374216   corridor
121375235   corridor
120063489   back at the entrance, which in this one is also the exit
```

**And the order of `DungeonRooms` is the real order.** That had been in doubt for years —
`DungeonManager` itself says so: the Biblioteca del Maestro Cuerbok lists its rooms at x = -14, -13, -15,
which is not a progression— and now there is a dungeon to check it against. The five rooms of the
capture come out in the order the table gives. One out of 187, so the doubt still stands for the other
186; but it is no longer only an assumption.

### The door

```
C->S  iov  {1:3, 2:120063489, 3:actor}     clicks the guardian, «talk» action
S->C  ioc                                  the dialog opens
S->C  ios  {1: 646, ...}                   the guardian complains about his jalatós
C->S  ioy                                  the player answers
S->C  ios  {1: 17040, ...}                 «¿Seguro que quieres utilizar el manojo de llaves
                                            para entrar?»
C->S  ioy                                  answers yes
S->C  kld                                  the dialog closes
S->C  iun                                  the key is spent
S->C  jru  {2: 121373185}                  inside, room 0
```

Line 17040 is not declared by any NPC: the server puts it there, just like the quest ones.

---

## 2. The missing data

`tools/extract_dungeons.py` **threw away half of what was needed**. The client dump carried
`availableOnKeyring`, `requiredObjects`, `achievements`,
`availableInAutomaticGroupSearch` and `availableInLobby` from the start, and the extractor kept eight fields and
discarded the rest. That is why there was no way to lock a dungeon with a key: the data existed and did not
get through.

With the extractor extended, out of the 187:

| | |
|---|---|
| ask for a key | **126** |
| also accept the keyring | **107** |
| declare a boss | **126** |
| distinct items used as keys | 129 |

Number 1 asks for item **1568, «Llave de la Corte del Jalató Real»**, and the keyring is **10207,
«Manojo de llaves»**.

---

## 3. What this server does

`DungeonManager` existed —226 lines— and **nobody called it**; its own comment said so.
It is now wired in.

**Going in.** Talking to an NPC standing on a dungeon's entrance map and answering it:
it checks the minimum level, looks for the key in the bag —its own key first, the keyring after—, spends it
and teleports to the first room. 53 of the 187 entrances already have a guardian placed, and
the names give it away: «Guawdia wabbit», «Guardián koalak», «Discípulo de Ugah».

**Moving on.** Winning a fight in a room moves to the next one. In the last one, to the exit,
except for Kardorim's post-boss room described below.

**Rooms after the boss (`content/world/dungeon_exits.json`).** A dungeon can leave its
winners in a room of its own before the way out: one row per dungeon names the boss room,
the post-boss room and its cell, the NPC there and his replies that leave. Kardorim's is
the only one so far.

**Kardorim (23 October 2026).** Victory in his boss room `152834048` loads the post-boss
room `152835072` on cell **382**, before the fight's return-map message is sent. This
room is not added to `DungeonRooms`: it has no fight group and is not another boss room.
The catalogue's exterior exit stays **`153881600`**. Talking to Kardorim (NPC **2936**)
there and choosing **"Quitter la crypte de Kardorim"** closes the conversation, then
loads that exterior map. All four exit reply ids declared by his template are handled:
`24994`, `24997`, `25000`, `25001` (client text ids `555709`–`555712`). His other quest
and Milimilou replies keep their existing behaviour. The map panel's leave option also
recognises this post-boss room. Other dungeons retain their existing victory routes
and default arrival cell. `KardorimExitTests` checks the victory's map/cell and load
message, the NPC's exit replies, the panel exit and unchanged routes.

**The groups.** Each room has ONE group of eight, built at startup from the monsters belonging
to the room's subarea (`Subareas.Monsters`, without the dungeon's bosses), and the fight takes the
first `clamp(players, 4, 8)`: four for one to four players, and one more for each player
from the fifth on. That is what the capture `Mazmorras/mazmorra de los jalatós completa` shows: the `jss`
of each room carries the group of eight and its alternatives by number of players (1 → 4, 5 → 5 … 8 → 8),
each one the first N of the eight, and the sacrier who went in alone fought four in all five
rooms. The first four are four different species; the monsters of room k are at grade k
(1 to 5 in that dungeon; in the others, spread linearly across the grades). The map sends the
group with its alternatives, identical byte for byte to those in the capture (`DungeonGroupSizeTests`).

**The boss.** In the last room of the 126 dungeons with a declared boss, the boss leads the group, a
single time and at its highest grade, with seven of the dungeon's monsters behind it.

**On winning**, the room is rebuilt the same way —its boss included— instead of being repopulated at random.

### Composition: rooms counted beside the boss, adventure mode, strays (client 3.8)

**Rooms counted beside the boss.** A catalogue dungeon's `_overrides` patch in
`content/world/dungeons.json` may write `sizes`: room → how many monsters its fight brings *beside*
its bosses, by fighters 1, 2, 3 and on, the last repeating (1 to 8 each). Such a room is composed
with room for its bosses and its largest count, and the bosses come on top of the count: La
Source's advanced boss rooms bring «le boss + 4 monstres» for one to four players up to «le boss + 8
monstres» for eight, nine enemies (Dofus pour les noobs). Its `jss` alternatives are one per count,
each for the fewest fighters that meet it. Every other room keeps `clamp(players, 4, 8)` with the
boss inside it, as the capture shows. The patch may also write `empty`: the Zuhul terraces (208,
221-225) hold nobody, as his fights are scripted NPC fights.

**Adventure mode.** The client marks a subarea adventure mode with `isEvolutive` (new in 3.8; La
Source's zones, adventure dungeon rooms and Zuhul's quest terraces). A monster's adventure grade is
a sixth and last grade below its first: La Source's monsters are levels 200-212 on grades 1-5 (220
for a boss) and 25 on grade 6 (30 for a boss). On an evolutive map, base groups, generated groups and
composed rooms stand at that grade (`AdventureMode`). Zuhul (8427), whose sixth grade is his level-1600
final, has none by his own data. A 3.6 world has no `isEvolutive`, so nothing changes there.

**Adventure level** (`AdventureScaling`). An adventure fight brings every red monster at its adventure
grade to the strongest character's level: the players' characters on the blue side, capped at 200
(not an ally monster, one played by hand as Joris, a companion, a summon or a double). The monster
fights at `max(min(strongest, 200), its grade's level)`, so never below 25 (30 for a boss), as the
client's group tooltip shows it, and pays `getEXP(min(strongest, 200), boss)`, the tooltip's
experience. Its sheet comes from the client's own scale formulas (`luaformulas`, keyed by
`characteristics.scaleFormulaId`, with the monster's `characRatios`, 1.0 when it lists none): life
by formula 4 (`roundToSignificantFigures(floor(ratio * level^1.625), 2)`), strength, intelligence,
chance, agility and wisdom by formula 5 (`floor(7 + level^1.26 * ratio)`), movement points by formula
3 from the grade's points and level (-1 and 0 kept, as formula 3's comment says: the bosses 8383 and
8421 have 0 in every grade and do not walk). Action points, resistances and the grade's own dodge and tackle
bonuses have no formula and stay; vitality, range and damage percent have one but the engine reads
none of them off a monster's grade. That the official server runs these formulas from the adventure
grade is INFERRED (no 3.8 capture). The level is set when the fight is created, when a join or a
leave rebuilds a room's monsters, and last when the fight starts (its jxb carries the sheets), each
time before the fight is on, with the turn list built again on the scaled initiatives; later
waves come at the fight's level. Zuhul (8427) and his ally Joris (8435) have no adventure grade, so
the quest fights on the 1164 terraces keep the grades their npc_fights rows write.

**Party grades.** La Source's monsters and bosses follow the party from four players
(`content/monsters/party_grades.json`): level 200 up to four, 212 for eight. The party grades never
reach the adventure grade, and a member at its adventure grade keeps it.

**Strays.** A dungeon room's board (the room + 4 with the board flags, or a board of
`datos/mazmorras_colocacion.json`) and the room after a boss (`content/world/dungeon_exits.json`)
carry no generated monsters, even with a world position: the 3.6 world had 78 groups on 27 positioned
boards of Frigost's dungeons (subareas 790-794 and 893) and 3 on the Despedazadora's altar. A map
that is itself a dungeon room keeps its group.

**One content tree.** A patch for a dungeon the running client's catalogue lacks (La Source's
208-225 on a 3.6 catalogue, which ends at 205) is left out with one log line, never thrown on; its
shape is still checked.

### Waves: the divine dimensions and La Source

`content/fights/dimension_dungeons.json` lists the dungeons whose boss room is one fight in timed
waves (`DimensionDungeons`, `FightHandler.PlanDimensionWaves`). The rules are the Twelve's: five
waves, the next every five turns (turns 1, 6, 11, 16, 21) or at once when nobody is left in front,
each as many monsters as the first (`clamp(fighters, 4, 8)`, the boss leading the first), drawn
from the room's own monsters at the grade the first wave fights at (`PartyGraded`: a monster of
`monsters/party_grades.json` follows the party in every wave, as La Source's advanced rooms are
level 200 to 212 by party size); every newcomer under state 56 until its first turn ends, and from the
second wave on with 75 % life. A row may write `beside` (the boss's company) or its own `waves`
(the Dragon's dimension).

A row may also write its own numbers over the rules:
- `waveCount`: the waves in all, the first included;
- `everyTurns`: the turns between two drawn waves;
- `waveSizes`: the monsters every wave brings beside the boss, by fighters 1, 2, 3 and on, the last
  repeating. It sizes the room's group (the first wave) too, unless the dungeon's `_overrides`
  write `sizes` for that room;
- `lifePercentFromSecondWave`: now for drawn waves too, not only written ones;
- `bossInWave`: the wave the bosses come with (2 or more). The room's group keeps them
  (`MobGroup.Later`, room for eight more), the first wave is the room's count without them
  (`MembersFor`), and they lead that wave on top of its count, at the grade they would have had
  in the first (`WaitingFor`). The map still shows the boss as the group's leader.

La Source (client 3.8, Dofus pour les noobs' pages of each dungeon and mode): three waves on turns
1, 6 and 11 («3 vagues au lieu de 5»).

| Dungeon | Waves | Life of waves 2-3 | Size of a wave | Boss |
|---|---|---|---|---|
| 212 Arena Vitrificada | 3 | 75 % | rules (INFERRED: the page gives none) | first wave |
| 211 Arena Vitrificada (aventura) | 3 | 75 % | 3 for 1-2 characters, 4 from 3 | first wave, on top of the count |
| 210 Pozo de las Sombralmas | 3 | 100 % | rules (INFERRED) | third wave, on top (INFERRED) |
| 209 Pozo de las Sombralmas (adventure) | 3 | 100 % | 3 for 1-2 characters, 4 from 3 | third wave, on top (INFERRED) |

The Twelve's and the Dragon's dungeons keep every number they had (`WaveRowTests`). A 3.6
catalogue has no 209-212: their rows are inert there, with one log line.

### Doors that name their dungeon: two modes, resume, party call (client 3.8)

Each Source keeper guards two dungeons behind one door: an adventure-mode one («(aventura)», level
10: 209, 211, 213, 215, 217, 219) and its normal-mode twin (level 190: 210, 212, ...). The wording of a
reply cannot tell them apart -- the Well's two are both «Pozo de las Sombralmas» -- so the keeper's
written reply names its dungeon (`content/npcs/dialogues.json`):

    { "reply": 94304, "criterion": "OA=9104", "door": "key", "dungeon": 212 }

- `dungeon` (`DialogueChoice.Dungeon`): the dungeon the reply's door opens. It has to be one whose
  entrance is the map of the conversation, and one this world has: otherwise the reply opens nothing,
  with a line in the log (`DungeonHandler.WrittenDungeon`). Without it, the door is the one
  `DungeonManager.AtEntrance` picks, as before. A `dungeon` without a `door` is a complaint.
- `"door": "resume"`: back to the room of that dungeon where the run stopped (`DungeonProgress`, kept
  per character and dungeon, so each mode resumes on its own). It is offered only while there is such a
  room (`NpcHandler.ChoiceBlocker`). With a `next` it is a step of the talk: the keepers' «Retomar la
  arena donde la dejaste» shows «*un lugar aparece en tu mente: mapa#1 *» first, and that line's
  «Regresar a este lugar» goes. A keeper whose tree has resume replies of its own is not offered the
  template's, found by its wording (`DungeonHandler.WritesItsResume`).
- «mapa#1»: the client's French text is «$map#1», a map id the client names; the Spanish and English
  ones lost the «$» and the bare «mapa#1» went out as the character's name. `LinePlaceholders.Kind.Map`
  reads both, and a written line with a resume reply fills it with the room that reply goes back to.
  INFERRED (source38 critic C15): no capture shows what the keepers send there.
- The normal mode of every Source dungeon opens with the achievement «Le héraut des siècles»
  (`OA=9104`); the adventure mode during the zone's quest, and again once its boss is beaten.
- **Party call.** «Teletransportar a los miembros del grupo» brings the party to the door. A keeper may
  declare several (`DungeonDoor.Options.PartyCalls`): Joris (8035) one per stage of Zuhul's story, Zuhul
  (8093) two. They keep no key and no keyring, and they count as keepers all the same. An NPC whose
  template is read after the boot (placed while the server runs) is read the same way the first time
  it is asked about.
- **A door that is its own room** (Zuhul's summit 208 and the five terraces 221-225) is never gone into
  by a reply that names no door: the keeper's fight is the way in (`content/fights/npc_fights.json`).
- **Exit rooms.** Twelve rows of `content/world/dungeon_exits.json` leave the winners of each Source
  dungeon by its golem's remains (or by Tiama), where the keeper's «Abandonar ...» sees them out by the
  entrance. Their landing cells are inferred (open floor in the middle of the room).

---

## 4. How it differs from Ankama, and why

**There are no corridors and no walking between rooms: winning teleports you.** It is not a design
choice, it is the only thing the topology allows: **none of the 187 dungeons has a single one of
its internal passages**, neither in the extracted table nor in Ankama's own world graph. A
player put in room 0 would have no way out.

**Any fight won in a room moves on.** Each room has a single group, so winning it is
clearing it.

**Any answer to the guardian lets you in**, because the dialog tree of those NPCs is not written.
The confirmation line exists and is theirs; putting it in is the editor's job.

**The group grows during placement**, as in the game. Each time someone joins the fight of
a room, the monsters' side is rebuilt whole with the first `clamp(players, 4, 8)` of its
eight and with new ids, even if the number does not change: that is what `Busqueda grupo/busqueda
automatica de grupo...` shows, four players joining fight 471 one by one, with -1..-4 removed
(jzw) and -5..-8 added (kae) on the second arrival, and so on up to -13..-16. See
`Handlers/FightJoin.cs` and `docs/fight.md`.

---

## 5. A bug there was and no longer is

`MobSpawnManager` started **before** `DungeonManager`, and it reads `DungeonRooms` so as not to empty the
dungeons with the «no monsters indoors» veto —753 of the 763 rooms are flagged that way—.
Since `DungeonManager` is the one that writes that table, what the spawner read was **what the previous
startup left written**. In a stable world it does not show; the day the list of rooms changes, it does.
They now go in the right order.

---

## 6. What is missing

Boss rooms impose the achievement challenges that the fight can judge for the monsters present
(`ChallengeHandler.ImposeAsync`). The 3.8.2.5 dungeons' challenges name the normal mode's boss room
instead (`Gm=id,<map>&Gm=d`) and are imposed on that map only. These have a zero combat bonus and are
omitted once completed.
Kardorim's Special checks the boss's position at the end of its turn and protects its Chadaribs
from damage and pushback.

Across the 136 achievements titled “(especial)” in the 3.6.10.10 client catalogue, 100 have both a
fight rule and a matching boss in the emulator's dungeon data. Of the rest, 32 need complete fight
rules, and the four Grozilla and Grasmera variants have rules but lack matching dungeon boss entries.
The extracted spell data contains the original Special scripts. Their failure effects (2877,
FightInvalidateChallenge) carry the challenge ID, and their trigger and target fields identify
conditions such as state entry and specific monster templates. A 2877 that resolves in a fight breaks
its challenge when the fight has it fixed and no rule of its own judges it (`ChallengeWatcher.FailAsync`);
the scripts the official server applies from its own code are cast by nothing here, so a "Ma=1"
challenge with no other judge is still not imposed. Some checks still need engine support,
including ability-linked targets, failed displacement attempts, and the encounter-specific waves or
invulnerability in Ilyzaelle and Bzupervibzor.

Already implemented:
- the guardian's replies: only the key's and the keyring's let one in (`DungeonHandler.DoorReplies`,
  `DungeonDoor`), or a written reply that names its door, its dungeon or a resume; any other answer
  leaves the player outside;
- the group search: the announcements and the automatic matchmaking of the dungeons' lobby.

- **The internal passages**, in part. The 2.73 world graph's cell passages no route covered -- 510 stairs,
  holes and doorways drawn into dungeons' and caves' maps -- are floor passages since 22/10
  (`datos/floor_passages_worldgraph_2.73.json`, tools/extraer_pasos_de_casilla.py), with an approximate
  arrival cell and their criterion. Doors the graph does not have are still missing.
- **The waves** of some new dungeons (Despedazadora, Venerable, Bzupervibzor) and the hunting altar: the
  client has their arrival (`jyb`, done for the dreams) but not which monsters come in which wave.
