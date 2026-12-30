# Jondo documentation

Server emulator for Dofus **3.6.10.10**, C# on .NET 10. This folder explains how the client talks
to the server, what each thing that travels on the wire means, and where every piece of data comes
from.

Nothing here is guesswork. The protocol was measured against **242 `.pcapng` captures** of real
sessions (246 MB, sorted into 31 topic folders), and the numbers come from `datos/`, from
`bases/world.db` and from the client dump. Where something could not be checked, it says so.

Every count in these documents is tied to that 242-capture set, as it stood on **15 August 2026**.
The collection keeps growing, so a fresh sweep will not match to the last digit — a new capture can
add an opcode nobody had seen. Treat the counts as measurements of a snapshot, not as constants.
What does not drift is the shape of things: which field carries what, and why.

The captures are **not** in the repository. They carry real account names, so `.gitignore` keeps
`*.pcapng` out. The documents quote what was measured from them, never their contents.

---

## The documents

**`protocol.md`** — How a message travels.
The TCP framing on port 5555: the varint length prefix, the protobuf `Any` envelope carrying
`type.ankama.com/` plus a three-letter opcode, and the three root fields (server push, client
request, server answer). It also covers the two details that break implementations: the client
always sends request id `-1`, so answers pair up by order and not by id, and it drops any message
over 131,072 bytes — that limit is the client's own log line, not a guess.
*Go there* when you have to read or write a frame by hand, or when the client closes the connection
without saying why.

**`opcodes.md`** — What those three letters mean.
The opcode table, built by crossing two sources: the **234** opcodes the code names and the **669**
seen in the captures. **128** are in both lists — what is actually implemented. **541** appear only
in captures: what the game uses and the emulator does not answer yet. **106** appear only in the
code: every one of them sits inside a full `type.ankama.com/` URI, so they are not noise from the
scan — they are messages the emulator builds that none of the 242 captures triggered. Some may be
left over from version 3.6.4.3; that is not confirmed.
*Go there* when an unknown opcode shows up in a dump, or before implementing something, to see
whether the message is already identified.

**[`connection-protocol.md`](connection-protocol.md)** — Stable connection messages,
the pinned 3.6.10.11 schema, generated wire types and mapping-driven conversions.
Includes worked mappings, standalone regeneration commands, semantic validation
policies and TCP handshake tests.

**[`populated-unmapped-fields.md`](populated-unmapped-fields.md)** — Non-default wire data outside semantic mappings.
Cases backed by captures, documented measurements or explicit JondoEmu construction
paths, with the client-use finding and handling implications for each. Read alongside
[`game-protocol.md`](game-protocol.md) when a stable projection would omit populated data.

**[Legacy protobuf audit](legacy-protobuf-audit.md)** — Remaining Game request migrations, raw writers, profile gaps and client capture checks.

**`appearances.md`** — What the character looks like.
Dofus does not ship the item-to-look table in its client data: the server sends it. So the looks
were measured one garment at a time in the appearance window — **2,371** of the **2,420** in the
catalogue (`datos/cosmetics.json`, 12 types). The document explains where each type plugs in — a
skin on the character for hats, capes and shields, a sub-entity for pets, the root of the look for
mounts and petmounts — and why appearance weapons carry no look but do occupy a slot.
*Go there* when a garment does not show, shows in the wrong colour, or pushes another one out.

**`forgelance.md`** — Forgelance combat visuals and its Immortal Lance.
The class-specific sequence types, immediate script actions, armed/disarmed/guard looks,
blue/green lance indicators and retrieval lifecycle, measured from the spell-by-spell
3.6.10.10 captures. It also describes the rank-1 behaviour for a low-level character and
the scope guards that leave other classes unchanged.

**`world.md`** — The map and what lives on it.
The **15,360** maps in `world.db`, the walkable-cell data covering **17,211** map ids, the
neighbours, the **62** zaaps, the **187** dungeons with their **763** rooms, the **5,134** monsters
and how they are spread over **562** sub-areas.
*Go there* when something in the world is not where it should be: a map that will not load, a
monster inside a wall, a zaap that leads nowhere.

**`interactives.md`** — Clickable map elements and their actions.
How the generic `(map, element, skill instance)` registry declares elements in `jss`, resolves
client `iwo` requests and dispatches zaaps, haven-bag chests and the lottery without sharing player
state between sockets. It also gives the extension path for doors, buildings, workshops, crafting
stations and resources.
*Go there* when an element has no cursor or action, when an `iwo` is rejected, or before adding a
new interactive category.

**`epic-server.md`** — Permanent death, triple gains and starting again.
The `EpicServer` setting and its rules, which fights kill, what is lost and kept, and what the
client's Epic screens ask of the server number.
*Go there* when a defeat should or should not have been final.

**`sessions.md`** — Multiple connected accounts and map broadcasts.
Why the former static player state could only support one client, how `GameSession`, `SessionState`,
`SessionContext` and the concurrent `SessionRegistry` divide ownership now, how a socket is bound to
an account and character, and how targeted sends and map broadcasts stay frame-safe.
*Go there* when adding a handler that reads player state, when sending an event to nearby players,
or when debugging cross-account state leaks.

**`launcher.md`** — Native launcher and teams of up to eight accounts.
How profiles and selections are persisted, how one process is launched per selected account, how
`InstanceId`, launch hash, Zaap `gameSession`, game token and single-use ticket preserve identity,
and where the independent process and socket limits are enforced.
*Go there* when changing the team UI, the launch arguments, account-token resolution or the path
from a launcher row to its game socket.

**[`linux-desktop.md`](linux-desktop.md)** — Building and running all four desktop tools on Linux.
Native client discovery and configuration, XDG profile paths, optional audio, local publishing and
the normal test commands.
*Go there* when setting up a Linux checkout or selecting a native `Dofus.x64` installation.

**`client-graphics.md`** — The HD and 4K scenery packs and the Windows renderer.
What makes a pack show (on disk, `--hdReady` / `--4kReady` saying so, the player's pick in the
game's options), why `-force-d3d11` is a separate choice, where the packs are on Ankama's CDN for
the client's own version, and how the Jondo launcher downloads, verifies and passes them.
*Go there* when an installed HD pack is not offered, when changing the client's launch arguments,
or when a pack download misbehaves.

**`antivirus.md`** — Why some engines flag the launcher, and what to do.
What VirusTotal showed for the first release, why the launcher's habits look like a loader's to a
heuristic, what the build does about it, and where each engine takes false-positive reports.
*Go there* when a player reports a trojan warning, or after publishing a release.

**`remote-server.md`** — Running the server on another machine.
How `JONDO_PUBLIC_BIND` opens all server services consistently, how the launcher's managed loopback
relay bridges Windows and native Linux clients to the configured host, which ports are involved and
what the relay does not provide in terms of transport security.
*Go there* when moving the server to a LAN host or VPS.

**`data.md`** — Where each number comes from.
The **27** files in `datos/` (22 json, 4 bin and `world.zip`), the **31** tables in
`bases/world.db`, and which of the **22** Python scripts in `tools/` builds each one. Most come out
of `dofus3_data/`; a few — the item-to-look table among them — were measured off the captures
instead. Three generators that `Paths.cs` still names by hand (`extract_fight_cells.py`,
`extract_character_xp.py`, `extraer_world.py`) are no longer in `tools/`.
*Go there* when you need to regenerate a data file, or when you want to know which source a value
came from before trusting it.

**`database-backups.md`** — Verified snapshots before database migrations.
How `auth.db` and `world.db` are copied with SQLite's online backup API, checked before publication,
rotated to five complete sets and restored as a matching pair.
*Go there* before changing database initialization or recovering an installation after an update.

**`bosses.md`** — Monster and boss mechanics.
How the engine runs what the monsters' spells say: the behaviour spell cast at the fight's start,
triggered rows armed on every fighter they name, the 30-odd triggers fired, state disabling (952),
telefrags and the T/W masks, life thresholds, revives, glyphs, and what is still missing.
*Go there* before touching a boss, or when a monster does something its guide says it should not.

**`guilds.md`**, **`alliances.md`**, **`dreams.md`**, **`admin-window.md`** — The full feature lists.
What the README sums up in a few lines for guilds and their raids, alliances and conquests, the
Infinite Dreams and the in-game admin window (F10), item by item.
*Go there* to know whether a given part of those systems is done.

**`item-commands.md`** — Administrator item creation commands.
The exact syntax and behavior of `.item`, `.itemset` and `.receta`, including role checks, template,
set and recipe data sources, maximum factory effects, stacking, persistence, inventory updates and
partial failures.
*Go there* when giving an item by template id, creating a complete set or diagnosing a rejected id.

**`web-api.md`** — The website's API: sessions, rankings, character sheets and administration.
The `/api/web/` routes, their errors, the sessions apart from the launcher's, and the reverse proxies whose
`X-Forwarded-For` is believed.
*Go there* when building a website on the server's accounts and characters.

**`live-character-admin.md`** — Live character administration over the local control API.
The authenticated `POST /api/personaje` route, its administrator-role check, accepted base-stat and
kamas fields, session serialization, persistence, immediate client refresh and error responses.
*Go there* when building an administration tool that must update an online character without a
restart or reconnect.
**[`admin-menu.md`](admin-menu.md)** - The client's admin menu and the staff commands behind it.
What `menuadmin.xml` supports in the 3.6.10 client (types, `%p`, the `#item` and `#npc` selectors, colors),
how JondoFix installs it, every staff command with its role and syntax, and the tests that keep the menu
and `CommandHandler` in step.
*Go there* when adding an entry to the menu, a staff command, or when a click in the menu does nothing.

**`command-localization.md`** — Spanish, English and French command replies.
How the launch language crosses the single-use session ticket, why it belongs to `SessionState`,
which replies are translated and how catalogue completeness is guarded at startup.
*Go there* when adding a command response or another server-side player message.

**`unknown-packets.md`** — What the client sends that no handler claims.
Why it is grouped by message shape rather than by opcode, the measured field-number ceiling that
keeps a byte blob from posing as a structure, and the `.packets` command.
*Go there* before hunting for a missing feature: the list says where to look.

**[Writing server mods](writing-server-mods.md)** builds a server-only package and shows
how to use host services, register gameplay hooks and add a new extension point to the server.
The [server mod contract](server-mod-contract.md) describes package discovery, settings
and client DLL distribution. The [migration guide](server-mod-migration.md) covers how
to install and test the optional Headhunters and Heroes packages.

**[Playerbots](playerbots.md)** — Optional persistent bot population, native dungeon recruitment,
quests, economy and guild activity. Explains installation, resource budgets, access rules and
the distinction between the 10,000-character setting ceiling and measured live capacity.

**[StuffHelper](stuff-helper.md)** — Optional window (Ctrl+F6) to plan a character's equipment, from Huz's sets, a
Dofusbook page or slot by slot: what is worn or stored, the bonuses, and the resources to craft the rest. Installation, where the sets come from and the code.

**`cities-war.md`** — Bonta against Brakmar, and the head hunters.
Who may attack whom and where, how honour, grades and dishonour are settled, the hunt orders and
their chapeuvepés, the Headhunters mod's routes, and how the JondoBots join the war.
*Go there* when tuning the honour numbers, or when an aggression pays what it should not.

**`jondo-coin.md`** — The server's own currency.
Which Ankama item it reuses and why, how much each monster drops, how the client is made to call it
"Jondo Coin", and how to point an NPC shop at it so it charges coins instead of kamas.
*Go there* when changing the drop rate, adding a shop that charges in coins, or renaming an item.

**`role.md`** — The account-role scale and its migration.
The corrected Giny-compatible roles 1 through 5, why the former 1-to-4 definition was ambiguous,
how old administrators are migrated exactly once, and the current command permission thresholds.
*Go there* when adding a protected command, changing an account role or investigating access.

**`auth-migration-notes.md`** — The jump from 3.6.4.3 to 3.6.10.10.
The full sequence from client start to walking on a map, message by message, with what changed in
this version: server selection, character list, character creation, world entry, map actors,
characteristics, chat, spells and equipment. It also tracks what is done and what is missing.
*Go there* when something fails before you reach the world, or when you want to know which exact
message changed since the previous version.

**[`mcp.md`](mcp.md)** — Debugging with an AI agent.
The MCP server an agent drives the emulator through: the server started from source, a test
character in the world without the client (`HeadlessClient`), and the real client clicked, read and
photographed through JondoFix's input port.
*Go there* to set it up for OpenCode or Claude Code, or before adding a test route.

---

## Contributing

### Where things live

| What | Where |
|---|---|
| Server processes, handlers, managers, database and server UI | `Jondo.Unity.Server/` |
| Launcher UI, client processes, texture packs and HTTP control client | `Jondo.Unity.Launcher/` |
| Shared settings, control contract, palette and credential encryption | `Jondo.Unity.Contract/` |
| Message handlers, one per subject | `Jondo.Unity.Server/Handlers/` |
| In-memory tables: cosmetics, mounts, spells, dungeons, mobs… | `Jondo.Unity.Server/Managers/` |
| Envelope, framing and the per-port servers | `Jondo.Unity.Server/Network/` and `Jondo.Unity.Server/Zaap/ZaapService.cs` |
| The generated protobuf message classes | `Jondo.Unity.Protocol/Messages/Protocol.proto` |
| The game opcodes | `Jondo.Unity.Protocol/Op.cs`; used by server network code and handlers |
| Fight state, monster AI, damage and isometric geometry | `Jondo.Unity.World/Fights/`, `Jondo.Unity.World/Maps/MapGeometry.cs`; the packet side of a fight is `Jondo.Unity.Server/Handlers/FightHandler.cs` |
| File lookup order: `datos/`, then `bases/`, then the root | `Jondo.Unity.Core/Paths.cs` |
| The MelonLoader mod that redirects the client | `JondoFix/` |

`Jondo.Unity.Core` holds file lookup (`Paths`), shared client discovery (`ClientInstallation`) and
platform profile directories (`UserDirectories`). Authentication and HAAPI live in
`Jondo.Unity.Server/Network/` (`HaapiServer.cs` and the login path of the game server).

The opcodes are the constants of `Jondo.Unity.Protocol/Op.cs`. The old `OpcodeRegistry.cs` and
`TypeRegistry.cs`, which nothing referenced, are gone.

### Checking things yourself

Python is invoked as **`py`**, never as `python`.

- `py tools/pcap.py <capture.pcapng>` reassembles the TCP stream and prints the opcode timeline;
  add `--raw <opcode>` for a hex dump of those messages.
- `py tools/cliente_falso.py` talks to the emulator without opening the game.

`tools/`, `bases/` and `dofus3_data/` are **not** in the repository. None of them is needed to run
the emulator: `datos/` already holds everything it reads, `bases/world.db` is unpacked from
`datos/world.zip` on first run (`bases/auth.db` the emulator creates itself), and `tools/` only
regenerates `datos/` and reads the captures. The emulator never calls any of it.

### When writing documentation

It has to be checkable. Every figure must come from the code, from `datos/`, from `world.db` or
from a capture. If you cannot verify it, either leave it out or mark it clearly as unconfirmed.
A short, correct table beats a long, guessed one — and never invent the meaning of an opcode.

Write in English, and explain *why* a decision was made, not only what it does.

### Real account data: never

The captures come from real accounts. **Do not write any character name, nickname, account label or
chat text into the documentation**, yours or anyone else's. Numbers — item ids, map ids, opcodes —
are fine; they identify nobody.

The same rule applies to the repository. `.gitignore` already excludes `logs/`, `*.log`, `*.csv`,
`*.pcapng` and `*.hex` under a comment that is exactly this blunt:

> `# Nunca. Llevan nombres de cuentas reales.` — *Never. They carry real account names.*

`bases/` and `dofus3_data/` are excluded too. If you add a new tool or a new dump, check first that
it does not drag anything from an account with it.
