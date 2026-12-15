# Playerbots

Playerbots is an optional server package that runs persistent player characters through the
emulator's ordinary game connections. It targets **700 characters by default** and accepts a
configured population from **1 to 10,000**. The package ships with every release in
`mods/playerbots` and stays off until the owner enables it. It needs no additional client DLL, external AI service or API key.

The package chooses an activity; the host executes the relevant game messages. Inventory,
kamas, quest rewards, combat results and access checks remain owned by the existing game
handlers. A saved agenda is not evidence that a quest or a fight was completed.

## Installation

Use the host built from the same revision as the package: this package requires the host's
`IPlayerbotsWorld` service and the separate admission pool for managed bot connections.
Every release already contains the package in `mods/playerbots` (`manifest.json` and
`Playerbots.Server.dll`). For another server, copy that directory from `playerbots-server-mod.zip`
into the server's `mods/` directory. Either way it does nothing until the two steps below.

Add `playerbots` to the existing `ServerMods` array in `config/server_settings.json` and keep
any other selected packages in that array. For example:

```json
{
  "ServerMods": ["heroes", "headhunters", "playerbots"]
}
```

Create `mods/config/playerbots.json`, or use the Playerbots page in the server settings:

```json
{
  "Enabled": true,
  "Population": 700,
  "EnableDungeonReserve": true,
  "DungeonReservePercent": 20,
  "DungeonResponseSeconds": 10
}
```

Restart after installing a new package or changing the package selection. The loaded package
can apply its own settings without a server restart. Disabling it disconnects its population
and saves its agendas; it does not delete accounts, characters, inventories or quest journals.
The legacy simulated-player controller and this package never own the population concurrently.
If the legacy option was enabled, the host restores it after the managed population drains.

To build and stage the package from source:

```sh
dotnet build ModSources/Playerbots.Server/Playerbots.Server.csproj -c Release -m:1 -nr:false -p:StageServerMod=true
```

The release scripts (`New-ServerModPackages.ps1` and `New-JondoRelease.ps1`) build the package,
archive it and bundle it into every release's `mods/`. Being installed does not enable it.

## What the population does

| Activity | Behaviour |
| --- | --- |
| World presence | Persistent identities, six agenda types, exploration through real map exits, gathering, idle periods and staggered decisions. Nearby human players receive more frequent activity than distant maps. |
| Groups | Accepts an eligible invitation, follows the human leader, joins the leader's fights against monsters (never aggressions, duels, the Koliseum, tax collectors, prisms or alliance defences) and stays committed to the party. A bot four levels above the inviter is allowed; five levels above is refused. |
| Dungeon finder | Keeps a standby population, joins ordinary dungeon searches through native messages and accepts the ready check. Reserved bots suspend unrelated activities and remain available to their group. |
| Combat | Uses the existing tactical player AI with bounded planning work. Supports ordinary monster fights, duels and Koliseum matchmaking. Human groups have a reserved work budget. |
| Quests | Chooses supported objectives from real quest data, walks to the target, talks to NPCs using available replies, discovers maps, uses known interactives/items/emotes, gathers or acquires needed items and fights identified targets. |
| Economy | Off by default (`EnableEconomy`). Buys equipment, supplies and keys with owned kamas; sells owned surplus; preserves quest supplies; crafts only with owned ingredients and the required profession. |
| Guilds and social activity | Forms persistent cohorts, creates a guild when it owns a Guildalogem and can reach the guild temple, joins cohort guilds through automatic recruitment, accepts incoming guild invitations, contributes to the guild and remembers companions. Optional greeting replies are off by default. |

Names remain visibly identifiable as bots and are unique for every bot up to the 10,000-character ceiling.
The package does not claim that these accounts are human players.

### Initial creation and persistence

New characters are seeded across the configured initial level range, 1–200 by default.
With `SpawnInAstrub` enabled, they start on walkable maps around Astrub rather than all being
left inside the tutorial. This is initial population setup: it does not finish tutorial quests
and does not move an existing character when the package restarts. Initial inventory and kamas
come from the server's ordinary new-character defaults. There is no periodic balance refill.

This is why `EnableEconomy` is off by default. With a starting balance of 1,000,000 kamas,
700 new characters bring 700,000,000 kamas and 1,000 bring 1,000,000,000; with the economy on,
their purchases hand that capital to human sellers. The spending limits spread purchases over
time but do not remove it. With the economy off, bots neither buy, sell nor craft, so a bot
cohort cannot buy the Guildalogem a new guild needs. Check the server's starting balance before
enabling it. Existing characters keep their saved balance when this setting changes.

Subsequent XP, kamas, quest progress, equipment and profession progress use ordinary gameplay.
Character state stays in the existing server databases. Personality, current agenda and agenda
outcomes are saved separately in `mods/data/playerbots/agendas.json`, once a minute and on
clean shutdown, using an atomic file replacement. The package rejects an unsupported or oversized
agenda file instead of silently discarding it.

### Dungeon availability

`DungeonReservePercent` is a minimum warm standby target, not a ceiling on recruitment. At
the default population, 20% gives a target of 140 idle candidates. If more players need help,
the reserve can recruit other available characters from the population. Bots already committed
to another group or fight are not taken away from it.

Selection respects the inviter's level, a useful dungeon level bracket, real dungeon access
and the required key or usable keyring. Each pass weighs at most the ten offered dungeons closest
to the human's level, and passes over a bot whose session is busy. Missing keys can be bought through the marketplace.
The reserve registers only the missing places, avoids recruiting extra bots after a ready
check is offered and preserves commitments while the matchmaker forms the party. A socketless
Hero does not count as a connected human leader.

The response setting is a recruitment target, not a guarantee for every possible dungeon.
If all eligible characters are committed, or nobody has the required access or key, the
population cannot legitimately fill that search immediately. The bot journal records unfilled
searches and missing key templates. It does not mint keys, clear prerequisite quests or teleport
characters through closed access gates to make a counter appear successful.

### Economy rules

A bot spends at most 25% of its available balance during a market visit by default, with at
most three new listings per visit and a population-wide limit of 90 marketplace actions per
minute. Regular equipment errands normally recur around 30 minutes apart, with randomized
timing. Level changes, interrupted errands and targeted key or guild purchases follow separate
retry rules. Quest supplies are reserved before surplus is sold.

Price estimates use an available marketplace reference provider and recent transactions from
independent human sellers. A repeating seller, self-trade, bot sale or extreme price alone does
not teach the population a new price. Candidate equipment is shortlisted before querying offers
and transaction history. Failed crafting does not grant missing ingredients or profession XP.

Other marketplace packages retain their own behaviour. In particular, enabling a package that
creates stock still allows that package to create stock; Playerbots itself buys through the
same marketplace rules as a player.

### Quest coverage

The quest planner is generic and deliberately bounded. It examines a page of at most 24 start
candidates, stops accepting new quests at 12 active entries and examines at most 48 existing
entries per decision. It explores at most 512 maps per route search and advances one route
segment per activity. Three attempts without progress put the goal on cooldown before a
different activity is considered. Group commitments interrupt autonomous quest work.
Other managed errands and group-follow route searches examine at most 2,048 maps. An invitation
or dungeon reservation interrupts a background errand between route segments and before its
next transaction; an errand already serving the group, such as buying its key, can continue.

Coverage is not equivalent to every quest in the game being playable by a bot. Quest-specific
crafting chains, soul captures, complex riddles, special equipment mechanics, conditional
passages and unusual scripted battles can still require dedicated handlers. An unsupported
objective is deferred; it is never marked completed by the planner. Real quest-start,
objective, step and finish events update the observed progress for supported client protocols.

## Resource budgets

Population size is separate from how much work can run at once. A bot is a real headless game
session, not a Unity client and not a dedicated operating-system thread. Connections, saved
characters and asynchronous session tasks still have a cost. "10,000" is a configuration
ceiling, not a measured hardware-independent capacity promise.

| Setting | Default | Purpose |
| --- | ---: | --- |
| `Population` | 700 | Persistent characters to connect; allowed range 1–10,000. |
| `SpawnIntervalMilliseconds` | 500 | Staggers connection startup instead of creating the whole population at once. |
| `DecisionsPerSecond` | 24 | Global admission rate for background activities. |
| `ConcurrentActivities` | 32 | Simultaneous background world activities. |
| `AutonomousFights` | 16 | Autonomous combat/PvP commitments; human groups use their priority budget. |
| `MinimumThinkMilliseconds` | 5,000 | Base decision interval near human players. |
| `DistantThinkMilliseconds` | 30,000 | Base decision interval away from human players, with per-bot jitter. |
| `DungeonReservePercent` | 20 | Minimum warm standby share. |
| `DungeonResponseSeconds` | 10 | Target time before filling an eligible human search. |

The work scheduler also reserves 16 concurrent activity places and 12 decisions per second for
human-group work. Total active world work is therefore at most 48 with default settings, even
when priority work enters first. Tactical planning admits two concurrent planners with bounded
search time and search width. An unaccepted combat offer holds a short reservation so a burst
of pending challenges cannot evade the autonomous fight limit.

Managed bots use a distinct connection pool. They do not consume the existing 500 ordinary
client slots, and ordinary clients cannot claim a bot slot by enabling quiet logging. Admission
requires a loopback socket whose source port was registered by the in-process bot controller.
This pool changes admission limits; it does not remove the CPU, memory or database cost of
servicing those connections.

World travel, gathering, quests, economy, duels, Koliseum, guilds, greeting replies and the
dungeon reserve have enable flags. The `AutonomousFights` budget also controls autonomous
monster fights. Start with the defaults, inspect actual CPU and memory during fights and
market activity, and increase population separately from activity budgets. Raising every
limit together defeats the purpose of the budgets.

## Administration and diagnosis

The Playerbots settings page shows the in-world count, human groups, combat count, activities
and deferred decisions. The administrator command `.playerbots` gives a compact status.
`GET /api/playerbots/status` uses the server's authenticated control route and additionally
requires an administrator account. It returns at most 100 individual bot details, including
current activity, reason and observed quest goal.

`logs/simulated_players.log` records connection failures, activity exceptions (the message
only, at most one line per activity kind a minute) and reserve availability. A deferred activity is expected under a saturated work budget; a repeated
exception or a population that never reaches its target needs investigation. Do not treat
planner decision counters as completed gameplay objectives.

Full hexadecimal/text traffic dumps exclude managed bot sockets by default, avoiding a large
stream of diagnostic disk writes from an otherwise idle population. Set `JONDO_TRACE_PLAYERBOTS=1`
before starting the server when a packet-level bot diagnosis is needed. This does not change
human traffic recording or the bot activity journal. The existing global traffic-disable setting
still takes precedence.

## Verification

The [validation report](playerbots-validation.md) records the tested revisions, automated
coverage, native scenarios and measured resource use, with the limits of each observation.

The automated suites cover package lifecycle and settings, finite work admission, the separate
connection capacity, 10,000 unique identities, invitation boundaries, dungeon reservations,
market budget and price safeguards, and supported quest planning/protocol cases:

```sh
dotnet test ModSources/Playerbots.Server/Tests/Playerbots.Server.Tests.csproj -m:1 -nr:false
dotnet test Jondo.Unity.Server.Tests/Jondo.Unity.Server.Tests.csproj -m:1 -nr:false --filter FullyQualifiedName~Playerbot
dotnet test Jondo.Unity.Tests/Jondo.Unity.Tests.csproj -m:1 -nr:false --filter FullyQualifiedName~PlayerbotQuestTests
```

The planner benchmark exercises 700 and 10,000 in-memory agendas only. It excludes network
sessions, world loading, pathfinding, the database and combat, and must not be reported as a
10,000-bot live load test. Live validation must separately record actual connected characters,
CPU/memory, native group and fight results, quest rewards and persistence after reconnecting.


## Character names and starter equipment

Managed bots keep their login accounts (`jondobot-NNN`) and character ids. Each bot's character
gets a generated, readable name (`PlayerbotIdentity`: three syllables from fixed lists, 10,000
unique names). When the package runs, a bot whose character still carries its old label
(`Jondobot-Aa`, `JondoBot-001`) renames it once, in place. The rename only applies to a character
of that bot's own account under that bot's own old label, and never runs while the package is
off, so a person's character is never renamed. Each rename is recorded in the
`PlayerbotNameMigration` table (character id, old name, new name, time).

`EnableStarterEquipment` (on by default) gives a managed bot one level- and element-appropriate
outfit from real item templates, once per character and never above its level. Characters
that are already well equipped keep their own gear. The outfit is recorded in the
`PlayerbotStarterKit` and `PlayerbotStarterKitItems` tables. A managed bot lists nothing on a
marketplace while `EnableEconomy` is off, and never lists its starter items when it is on.

Bots in a human party turn on the game's auto-join and auto-ready options before the group
starts a fight, and join only fights against monsters. Outside combat they keep stable,
walkable cells around the leader and never stand on the leader's cell.

### Going back to an earlier build

The renames and the starter outfits stay in `world.db`. An earlier build looks for the old
labels and, not finding them, would make a new character for each bot. To go back:

1. Stop the server and keep a copy of `world.db`.
2. For each `PlayerbotNameMigration` row whose character still has the new name, set the
   character's name back to the old one, unless another character has taken it meanwhile.
3. If the starter outfits should go too, delete from `CharacterItems` only the rows whose
   `CharacterId` and `Uid` are listed in `PlayerbotStarterKitItems`. No other item is affected.
4. Drop the three tables `PlayerbotNameMigration`, `PlayerbotStarterKit` and
   `PlayerbotStarterKitItems`, then start the earlier build.
