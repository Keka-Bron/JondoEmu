<p align="center">
  <a href="https://discord.gg/NMtXeTnkr"><img src="https://img.shields.io/badge/Discord-Join%20the%20Jondo%20server-5865F2?style=for-the-badge&logo=discord&logoColor=white" alt="Join the Jondo Discord server"></a>
</p>

> 💬 **Want to test or contribute?** Join the [Jondo Discord server](https://discord.gg/NMtXeTnkr) to report bugs, try new builds and talk about development.

High-performance server emulator for the **Ankama worlds**: **Dofus 3 (Unity)**, **Dofus 2.07 (Flash)** and **Wakfu**, written in C# (**.NET 10**), with decoupled modular projects, a SQLite data layer, combat engines driven entirely by client data, a cross-platform launcher and a world editor.

## 🎮 Playable versions

One installation plays them all: choose the version in the launcher, above the play button. The accounts are the same everywhere; Dofus 3.8, Dofus 2.07 and Wakfu each keep characters of their own.

| Version | Status | Client | Runs on |
|---|---|---|---|
| **Dofus 3.6.10.11** (Unity) | ✅ Main version | Downloaded by the [installer](#-quick-start) | Windows, Linux |
| **Dofus 3.8.2.5** (Unity) | 🧪 Experimental | Downloaded by the launcher | Windows, Linux |
| **Dofus 2.07** (Flash, August 2012) | 🧪 Experimental | The community's archived copy, unpacked and checked by the launcher | Windows |
| **Wakfu 1.94** (Java) | 🧪 Experimental, first version | Downloaded by the launcher | Windows; Linux not tried yet |

**What each one has so far**

- **Dofus 3.6.10.11**: everything in [Emulation status](#-emulation-status). Client 3.6.10.10 works too.
- **Dofus 3.8.2.5**: the same server and content as 3.6, with the Beliade class, its new quests and the draconic runes. Expect things that do not work yet.
- **Dofus 2.07**: the world with its monsters, NPCs, zaaps and zaapis, fights, spells, equipment and drops, the Kolizeum, parties, trades, bid houses, alignment, houses, mounts, professions, and most of its quests, which are being checked one by one. Choose «2.07 (August 2012)»: Ankama no longer serves this client and the emulator does not host it, so the launcher opens the archived copy in your browser and then finds the downloaded `Release_2.7.6.rar`.
- **Wakfu 1.94**: characters, the continuous worlds with other players in them, chat, zaaps and other transport, monsters in their territories, and turn-based fights with spells, states, armor, glyphs, summons and critical hits, alone, with others or in duels. Items, builds, drops, quests with their dialogs and rewards, dungeons that go room by room, with their stasis levels and the archmonster of their altar, gathering and crafting, parties, friends and exchanges. The mechanics of all 19 classes, the market, the account chest, guilds with their chest, and haven bags with their rooms and furniture, and haven places: islands to clear, fence, build on and join with bridges, where creatures are bred and give things. Enchanting, costumes, auras, titles and emotes, and pets and mounts that eat, grow and can be ridden. Companions that dress, learn and fight beside their player, and heroes: other characters of the account that go along and fight too. Daily and weekly quests, mercenary contracts, the challenges that come up in every territory, archmonsters, and an ecosystem: every tree, crop, ore and shoal grows in its own ground, trappers take seeds from living monsters, and what is planted comes out of the ground. The first hour is told as in the game, with its films: the Celestial Island, its dojo and the fall into Astrub. Achievements, and the ladders of the dungeons. Dimensional rifts, with a wave of monsters after another, and steles that make the bosses harder for more winnings. The four nations with their territories, clan members, laws and elections: citizens earn points, stand, vote, and the governor speaks, makes laws, names ministers and seeks allies. Demonic pacts: more loot, kept apart until it is taken out at an altar, in exchange for being open to the attack of other players, with their ladder. Battles between nations for the territories, in their three ways: escort, flowers and free-for-all. The haven worlds of the guilds, with their land and buildings, and the territories managed by those who govern. Fights that can be watched. The creatures an Osamodas captures and calls to its fights. The weather of each territory, that plants and rulers care about. Exchange machines, chests, a book of artisans, and breaking items into shards and powder. Most main and side quests from end to end, with their places, conversations, fights and games of crates; some goals still cannot be done.

> ⚠️ Ankama's own launcher only provides the current client of the live game, which does not work here: let the
> installer and the launcher fetch the right ones. Ankama renames every protobuf message on some patches; the
> toolchain for that is in [Surviving the next patch](#-surviving-the-next-patch). Roadmap: the migration of the
> main version to 3.8 is planned for January 2027.

## 🧙 Class spells: debug status

Every class spell is tried by an automated harness in real fights with the game client: alone
against Puchs, in 2v2 and 3v3 team fights against bots of every class, and in scenarios that replay
each class mechanic from its in-game sheet. A spell passes when every effect it declares shows on
the board. Each summon is brought out too: it must take its own turn (or none, if it is static) and
its spells must pass.

> ⚠️ **These are automated checks, not finished classes.** They do not see which element a spell
> picks, how many times a turn it is cast, who controls a summon and from when, a turn that cannot
> be passed, what the client previews or draws, or a cast refused on a cell the client offers.
> Playing the Foggernaut by hand turned up several such bugs
> ([#100](https://github.com/Keka-Bron/JondoEmu/issues/100)). Every class is now being played by
> hand in the client, its summons and signature mechanics first; until a class has been, its 100%
> only means its automated checks pass.

<!-- class-status:start -->
| Class | Automated checks | Spells passing | Mechanic checks | Summons: own turn | Summons' spells |
|---|:---|:---:|:---:|:---:|:---:|
| Feca | `██████████` **100%** | 44/44 | 23/23 | 4/4 | — |
| Osamodas | `██████████` **100%** | 44/44 | 8/8 | 14/14 | 34/34 |
| Enutrof | `██████████` **100%** | 44/44 | 13/13 | 7/7 | 4/4 |
| Sram | `██████████` **100%** | 44/44 | 31/31 | — | — |
| Xelor | `██████████` **100%** | 44/44 | 14/14 | 3/3 | — |
| Ecaflip | `██████████` **100%** | 44/44 | 19/19 | 2/2 | 4/4 |
| Eniripsa | `██████████` **100%** | 44/44 | 19/19 | 10/10 | 29/29 |
| Iop | `██████████` **100%** | 44/44 | 18/18 | 1/1 | — |
| Cra | `██████████` **100%** | 44/44 | 12/12 | 2/2 | — |
| Sadida | `██████████` **100%** | 44/44 | 18/18 | 6/6 | 9/9 |
| Sacrier | `██████████` **100%** | 44/44 | 13/13 | 2/2 | 4/4 |
| Pandawa | `██████████` **100%** | 44/44 | 13/13 | 4/4 | — |
| Rogue | `██████████` **100%** | 44/44 | 72/72 | 7/7 | 8/8 |
| Masqueraider | `██████████` **100%** | 44/44 | 15/15 | 1/1 | — |
| Foggernaut | `██████████` **100%** | 44/44 | 25/25 | 6/6 | 12/12 |
| Eliotrope | `██████████` **100%** | 44/44 | 20/20 | 1/1 | — |
| Huppermage | `██████████` **100%** | 44/44 | 30/30 | 1/1 | 3/3 |
| Ouginak | `██████████` **100%** | 44/44 | 24/24 | 1/1 | 1/1 |
| Forgelance | `██████████` **100%** | 44/44 | 21/21 | 1/1 | — |
| Beliade (client 3.8.2.5) | `██████████` **100%** | 44/44 | — | — | — |
| **All** | **100%** | **880/880** | **408/408** | **73/73** | **108/108** |
<!-- class-status:end -->

- ✅ Legendary items, Dofus and prismaradites: all 74 answer every trigger the fights provoke

### Classes checked beyond the harness

Played by hand in the client, or audited spell by spell over several turns, initiative orders and
chained sub-spells against what each spell's sheet says.

| Class | How | Bugs found | Fixed | Still open |
|---|---|:---:|:---:|---|
| Foggernaut | Played by hand ([#100](https://github.com/Keka-Bron/JondoEmu/issues/100)) | 9 | 9 | — |
| Xelor | Multi-turn audit of all 44 spells, every fix checked in a fight: **44/44 with no known bug** | 14 | 14 | — |

---

## 📑 Contents

| 🖥️ [Launcher](#%EF%B8%8F-launcher) | 🧩 [Server](#-server) | 🛠️ [Jondo Studio](#%EF%B8%8F-jondo-studio) |
|:---|:---|:---|
| The player's window, in Avalonia. A team of up to eight accounts, each with its character drawn from the client's own bones. | The emulator itself. Five listeners in one process, one session per socket, and guards that refuse to boot on bad data. | The world editor. Pages over the client's data, writing a reviewable diff instead of a 240 MB binary. |

&nbsp;

> **New here?** [Playable versions](#-playable-versions) says which games it runs ·
> [Quick Start](#-quick-start) is one installer that leaves everything ready ·
> [What you get](#-what-you-get) is what lands on disk ·
> [Playing together](#playing-together-over-the-network) opens your server to a friend's machine

&nbsp;

- 🌍 &nbsp;**World** &nbsp;— &nbsp;[Connection and authentication](#-connection-and-authentication) · [World and movement](#%EF%B8%8F-world-and-movement) · [Travel](#-travel) · [Houses, bins and haven bags](#%EF%B8%8F-houses-bins-and-haven-bags) · [Banks and marketplaces](#-banks-and-marketplaces) · [Social](#-social) · [Guilds and raids](#%EF%B8%8F-guilds-and-raids) · [Alliances](#-alliances)

- 🎒 &nbsp;**Character** &nbsp;— &nbsp;[Character and inventory](#-character-and-inventory) · [Appearances](#-appearances) · [Professions](#%EF%B8%8F-professions)

- 📚 &nbsp;**Content** &nbsp;— &nbsp;[NPCs and monsters](#-npcs-and-monsters) · [Quests](#-quests) · [Achievements](#-achievements) · [Almanax](#-almanax) · [Dungeons](#-dungeons) · [Infinite Dreams](#-infinite-dreams) · [Jondo Coin](#-jondo-coin)

- ⚔️ &nbsp;**Combat** &nbsp;— &nbsp;[One engine, nine rulebooks](#%EF%B8%8F-one-engine-nine-rulebooks) · [PvM](#-pvm-combat) · [Duels](#-duels) · [Koliseo](#%EF%B8%8F-koliseo) · [Cities' war](#%EF%B8%8F-cities-war) · [Head hunters](#-head-hunters) · [Spell effect engine](#-spell-effect-engine) · [Spell check-list](#-spell-check-list) · [Combat challenges](#-combat-challenges)

- 🔎 &nbsp;**Tools** &nbsp;— &nbsp;[Admin window (F10)](#-admin-window-f10) · [Jondo Studio](#%EF%B8%8F-jondo-studio) · [Surviving the next patch](#-surviving-the-next-patch)

- 🤝 &nbsp;**Community** &nbsp;— &nbsp;[Community projects](#-community-projects) · [Disclaimer](#%EF%B8%8F-disclaimer)

- 🧱 &nbsp;**Under the hood** &nbsp;— &nbsp;[Tests](#-tests) · [Source layout](#-source-layout) · [Database and persistence](#-database-and-persistence)

---

## 🚀 Quick Start

**⬇️ [Download `JondoEmu-Setup-win-x64.exe`](../../releases/latest/download/JondoEmu-Setup-win-x64.exe)** (always the latest release) **and run it.** That one window installs and configures everything: nothing has to be compiled, unpacked or copied by hand. On Linux the same file is `JondoEmu-Setup-linux-x64`.

Before it starts, the installer asks three things, each with a default:

* **Installation folder**: `C:\Program Files\JondoEmu` (Windows asks for permission once), or `~/.local/share/JondoEmu` on Linux.
* **Dofus 3.6 client**: download it, from Ankama's official CDN or from the link below, or **I already have it** and choose your `Dofus.exe` (on Linux, `Dofus.x64` or `zaap-start.sh` too). On Linux the download offers the native **Linux** client or the **Windows** one through Wine.
* **Server**: **On this computer**, or **On another machine (VPS, LAN…)** with its IP or name.

Then it goes through each step with an animated progress bar, the step's name, its percentage and an estimated time:

1. Find the latest version on the selected release provider
2. Download .NET 10, only if the machine lacks it (from Microsoft, hash-checked)
3. Prepare the folder and the shortcuts
4. Download and install the emulator
5. Check or download the Dofus client
6. Install MelonLoader 0.7.3 into the client
7. Install the bundled standalone client DLLs into the client's `Mods/`
8. The client's first decompilation: MelonLoader's first start, the long one, run hidden
9. Prepare the world database
10. Start the server, when it runs on this computer

Setup automates steps 6 to 8 on Windows. On Linux, the native client can launch after configuration.
For client mods, see [Mods on Linux](docs/linux-desktop.md#mods-on-linux).

When it is done the launcher opens on its sign-in screen with the server online. Sign in or **CREATE ACCOUNT**, tick one or several accounts of the team and press play. Up to eight Dofus clients can run at once.

**Updates.** Each time it starts, the launcher checks its configured GitHub, Gitea or GitLab-compatible repository for releases. When a newer one is out, the game cannot be played until you press **UPDATE TO vX.Y.Z**: it stops the server, downloads only the files that changed (the whole release when most did) and puts them in place. Accounts, characters and settings stay: `bases/`, `config/` and `logs/` are never touched. The mods reach the client the next time it starts.

The installer lets you choose **GitHub**, **Gitea**, or **GitLab / Other**. GitHub is selected automatically for a GitHub URL or `owner/name`; choose the provider explicitly for self-hosted forges. **GitLab / Other** uses the GitLab v4 API, so another host is supported only if it implements that API. GitHub repositories use `owner/name`; Gitea and GitLab projects use their full HTTPS project URL.

The provider and repository are saved together in the installation's `install.json`. Older installations without a provider field infer GitHub for GitHub repositories and GitLab for other forge URLs, preserving the previous behavior.

**Settings** lets you change both the provider and repository later, check for updates, and uninstall (optionally taking the client along).

Each forge needs public releases whose links carry the same asset names and manifest as the GitHub ones.

The launcher and the server window speak Spanish, English, French and Brazilian Portuguese and start in the system's language; the game's own language is chosen apart in **Settings**.

### The test account

On its first start the server unpacks `datos/world.zip` into `bases/world.db` (about 240 MB) and creates `bases/auth.db` with a test account:

```
Account: keka
Password: test
```

It is an **administrator**, so every command and the [admin window (F10)](#-admin-window-f10) can be tried with it, and it comes with characters already made. For a player account of your own, use **CREATE ACCOUNT** in the launcher.

> ⚠️ The test account's password is published right here. Before opening a server to other machines (`JONDO_PUBLIC_BIND=1`), change it or lower its role (a deleted one comes back at the next start): anybody who knows it is an administrator.

### The Dofus 3.6 client

Ankama's launcher only provides the current version of the live game, which this emulator does not support. The installer fetches 3.6.10.11 by itself; the same client is here:

**⬇️ [Dofus 3.6.10.11 — download](https://mega.nz/file/EIcmDRaK#lRP1LPKjc1fBLzRHDNWieTxPWNeufdNhE-OYEUTj_f0)**

It is the stock Ankama client. A 3.6.10.11 or 3.6.10.10 install from before the patch also works: keep the official launcher from updating it.

What the mods do: **JondoFix** sends the client's sockets, Named Pipes and DNS queries to the emulator (ports `8888`, `5555`, `15881`, `6337`), accepts its self-signed certificate and injects the environment variables the client expects. It also adds the JondoBots card to the Koliseo window, the loot and achievements to the monster group tooltip, and the [admin window (F10)](#-admin-window-f10). **Headhunters** is the [head hunters' window](#-head-hunters) and **Heroes** the [hero mode](docs/heroes.md)'s window (Ctrl+Tab). The launcher uses the server’s client manifest. The server loads the bundled Heroes and Headhunters packages by default. See the [server package setup](docs/server-mod-migration.md).

**JondoOpenWorld** experimentally displays neighbouring maps and expands the camera view (F9 toggles it, Ctrl+F9 changes modes). **NpcPortraits** adds animated NPC portraits above their dialogues, with optional custom images. Both are optional client DLLs in `mods/`, accompanied by localized `.manifest.json` files so the launcher's **Mods** tab can describe them. They remain disabled until enabled by the server operator.

MelonLoader drops a **`version.dll`** next to `Dofus.exe`: renaming it to `version.dll.disabled` turns the mods off to play the official game, and renaming it back turns them on. It writes a log per run under **`MelonLoader/Logs/`**: if the client starts but never reaches the emulator, look there first.

> **Antivirus warnings.** Several engines, Microsoft Defender among them since November 2026, flag the **v0.1.0** launcher as a generic trojan (`Gen:Variant.Midie`, `Trojan:Win32/Yomal!rfn`). It is a false positive: the release is built by GitHub Actions from this repository's source. Take the latest release, whose launcher is a new build. Why it happens and how it is reported: **[`docs/antivirus.md`](docs/antivirus.md)**.

### Other ways to run it

* **The full zip.** Each release also has `JondoEmu-vX.Y.Z-win-x64.zip` and `JondoEmu-vX.Y.Z-linux-x64.zip`: the same `JondoEmu` folder, unpacked by hand. Then install **MelonLoader 0.7.x** yourself from [its releases page](https://github.com/LavaGang/MelonLoader/releases), pointed at your `Dofus.exe` (it is published as a pre-release: tick *show pre-releases*, since **0.6.x does not work with this client**), and start **`Jondo Emulator Launcher.exe`**. The .NET 10 *Desktop Runtime* comes from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0).
* **Docker:** the server also runs as a headless container: `docker compose up -d --build`. See [Jondo Server in Docker](docs/docker.md).
* **Linux from source:** all four desktop tools have a native Linux workflow. See [Linux desktop setup](docs/linux-desktop.md) for building, configuring `Dofus.x64` without a mod loader, and desktop verification.

**`Jondo Studio.exe`** is the third executable and needs nothing else running. See [Jondo Studio](#%EF%B8%8F-jondo-studio).

### Playing together over the network

One machine runs the server; everybody else only installs and starts the launcher.

**On the server's machine**

1. Change the test account's password or lower its role: anybody who knows it is an administrator.
2. Open the server to the network: run `setx JONDO_PUBLIC_BIND 1` in a terminal, then start the launcher again. The server's log says *Network binding: the whole network*.
3. Let the TCP ports **5555, 5556, 6337, 8888 and 15881** in: allow `Jondo Server.exe` when Windows asks. Over the internet, either forward those five ports on the router, or put every machine on one virtual network (Hamachi, ZeroTier, Tailscale…), which needs no forwarding.

**On each other player's machine**

1. Run the setup and pick **On another machine (VPS, LAN…)** with the server machine's address: its Hamachi, ZeroTier or Tailscale address, or its public IP when the ports are forwarded. It can be changed later in **Settings**.
2. The launcher starts no server of its own and takes the client to that address. Make an account on that server with **CREATE ACCOUNT**.

---

## 📂 What you get

```
Jondo Emulator Launcher.exe   ← this is what you run
Jondo Server.exe              the server; the launcher starts it
Jondo Studio.exe              the world editor
content/                      the only files edited by hand, versioned in git
datos/                        json and bin the emulator reads (maps, items, appearances, zaaps…)
bases/                        writable databases and backups
docs/                         technical documentation
launcher_assets/              launcher artwork and music
JondoFix/                     source for the MelonLoader redirect mod
ModSources/                   source for the optional mods (Heroes, Headhunters, DynamicEconomy, Playerbots)
Jondo.Unity.*/                source code
```

Player and administrator actions are logged in `logs/activity.jsonl`. Credentials, launcher tokens and game tickets are never included.

---

## ✅ Emulation status

This is the state of the main version, Dofus 3.6. The others are summed up in [Playable versions](#-playable-versions).

✅ done · 🟡 partial · 🚧 in progress · ❌ missing

### 🖥️ Launcher
<img width="1280" height="720" alt="The installer: folder, client and server" src="docs/images/launcher-installer.png" />
<img width="1280" height="720" alt="Installing, step by step" src="docs/images/launcher-progress.png" />
<img width="1280" height="720" alt="The team of accounts, ready to play" src="docs/images/launcher-team.png" />

Built with **Avalonia**, the same toolkit as the Studio.

- ✅ Four screens — *Play*, *Accounts*, *News*, *Settings* — with the server status in the header
- ✅ Account cards with the character drawn in them, as they look in the world: head, equipment and cosmetics
- ✅ A team of up to 8 accounts, one independent Dofus process each
- ✅ Account creation and login; saved credentials are encrypted
- ✅ Embedded server log; single-file deployment; ES/EN/FR/PT
- ✅ One-click installer: .NET 10, the emulator, the Dofus client (from Ankama's CDN or the README's link, or one already on disk), MelonLoader, the mods and the client's first decompilation, each step with its progress bar, percentage and estimated time
- ✅ Updates from GitHub, Gitea or GitLab-compatible releases, required before playing: only the files that changed, or the whole release when most did
- ✅ Server on this computer, started by the launcher, or on another machine (VPS, LAN); update repository and uninstall in *Settings*
- ✅ HD and 4K scenery packs from Ankama's own CDN for the client's version: resumable and verified downloads
- ✅ The Windows or Linux client from Ankama's CDN in *Settings*: downloads it whole, or checks the one in use and fetches only what is missing or damaged; on Windows the Linux client can be saved to take to another computer
- ✅ *News* page: the notes of the latest configured release, kept for offline starts, and the roadmap
- 🟡 Dofus 2.07 (August 2012, Flash): the client from the archive the player downloads, every file checked, with the AIR runtime included and the language picked in the launcher
- 🟡 Wakfu 1.94: downloaded from Ankama and started against your own server, in the language picked in the launcher
- ✅ Animated neon sign and falling stars
- 🟡 Sign-in through the website (browser, PKCE), for servers that have one configured

### 🧩 Server
<img width="2558" height="1508" alt="image" src="https://github.com/user-attachments/assets/df3cce87-166d-4f5a-8aff-a4fcd2575c87" />

`Jondo Server.exe`. The launcher starts it, but it can be run on its own — or on another machine.

The server uses one **Avalonia GUI on Windows and Linux**, including the live log, counters,
settings and restart controls. On Linux, run `sh Jondo.Unity.Server/run.sh` from a source checkout,
or `./"Jondo Server"` from an unpacked server package. Use `--headless` for a terminal/service;
Linux sessions without a display select headless mode automatically.
See [Server desktop and Linux deployment](docs/server-desktop.md) for requirements and publishing.

- ✅ Five listeners in one process — HAAPI (`8888`), Zaap (`15881`), game (`5555`), game node (`5556`) and chat (`6337`)
- ✅ One session per socket: eight clients on one machine never see each other's state
- ✅ Its own window, four pages (Ctrl+1..4): *Console* with the live log and counters, *Players* with the connected clients, *Events* and *Settings*
- ✅ Seasonal events switched from the *Events* page — Kwismas Island, Al Howin, Vulkania, St. Ballotwine's Day, Fleaster and Me Hearty Party — each *Calendar*, *Open* or *Closed*: their NPCs, boat passages and event monsters in the groups follow it
- ✅ **Each game has its own settings and events**: a button for each version over both pages (Dofus 3.6, Dofus 3.8, Dofus 2.07, Wakfu)
  - Dofus 2.07: experience, job, drop and kamas bonus, random loot, characters per account, starting level and kamas, most AP and MP, hardcore, energy, welcome message, Kwismas and Vulkania, simulated players
  - Wakfu: experience, craft, drop and kamas bonus, characters per account, starting level and kamas, growth of the resources, heroes per player, hardcore, welcome message, the date of the world (each season, or Kwismas all year), simulated players
  - Those two count as soon as they are saved, with no restart; those of the other Dofus 3 version are kept in its own folder
- ✅ Startup checks that refuse to boot when the shipped data is inconsistent — see [Tests](#-tests)
- ✅ Runs on another machine with `JONDO_PUBLIC_BIND=1`; the launcher relays the client to it
- ✅ A **Settings** window (the *SETTINGS* button) for what the game itself does not decide, stored in
  `config\server_settings.json`. *SAVE AND RESTART* warns every player, counts down a minute and
  restarts the server with the new values. At their defaults the settings leave the game as it is; the head hunters start off.
  Maximized, it spreads its cards over the whole screen; on a small screen the hints move into tooltips
  so that every setting is still in sight.

  | Setting | What it does |
  |:---|:---|
  | Fewest players to start a raid | Below the client's eight, for small guilds |
  | Most AP / most MP | A cap on what a character can stack |
  | Experience, drop and kamas bonus | A percent on top, for everybody |
  | Hardcore mode | Monsters at twice their size, with three times their life and characteristics |
  | Dying costs no energy | A lost fight keeps the energy |
  | Random loot | See below |
  | Welcome message | A line in the chat on coming into the world |
  | Simulate players | Jondobot-Xx bots of a random class, each over its own connection: they walk, fight monsters, gather, go to the Koliseo and accept every duel; how many are in varies under the maximum chosen. Three of every five go to the [cities' war](#%EF%B8%8F-cities-war) |
  | Server mods | Drop DLLs or unpack packages into `mods/`, set their load order, and restart. See [Server mods](docs/server-desktop.md#server-mods). |
  | Character slots | Characters per account (8 by default) |
  | Zaaps to discover | Off opens every zaap from the start |

  **Random loot.** Besides its own table, each monster beaten has a chance (10 % by default, raised
  by challenges and the drop bonus) of dropping two to five items around its level: ordinary
  equipment 25 %, cosmetics 15 %, mounts and pets 10 %, dofus 5 %, legendary equipment 0.5 %, a
  perfect piece with an exo 0.05 %, and consumables the rest. Every piece of equipment that drops
  comes with its characteristics rolled in its range.

### 🔐 Connection and authentication

- ✅ Zaap, HAAPI and connection server emulation
- ✅ Account creation and login, with hashed passwords and rate-limited attempts
- ✅ Server and character selection, showing the mount being ridden and each character's equipment,
  with the character played last at the top
<img width="2560" height="1500" alt="image" src="https://github.com/user-attachments/assets/c4c194ad-dcd1-407f-a3f1-b44c8f4baed2" />
<img width="2558" height="1504" alt="image" src="https://github.com/user-attachments/assets/70d02ad2-8fc0-4ec8-b836-1dda959ed271" />

- ✅ Character creation with a starter kit — Astrub zaap, adventurer set, 1,000,000 kamas, 100
  scrolled points per characteristic
<img width="2560" height="1504" alt="image" src="https://github.com/user-attachments/assets/881c9530-6631-46ed-b85e-c7fd92602455" />
<img width="2560" height="1502" alt="image" src="https://github.com/user-attachments/assets/09a94e1f-165a-407d-91f1-1dd7b18063de" />
<img width="2558" height="1510" alt="image" src="https://github.com/user-attachments/assets/a65407d0-7e65-4481-bdfe-ea65554bb29e" />

- ✅ Account roles
- ✅ Reconnecting into a fight: close the client mid-fight and the fight goes on; log back in and
  you are put back on the board as it stands

### 🗺️ World and movement
- ✅ World loading, spawn, last cell and map saved. Multiclient
<img width="2560" height="1506" alt="image" src="https://github.com/user-attachments/assets/8882de29-36b0-4af9-be22-2d5f3bd4c6d4" />

- ✅ **15,360 maps** with walkable and combat cells
- ✅ Movement, map changes, auto-pilot from the minimap and *travel to*
<img width="538" height="452" alt="image" src="https://github.com/user-attachments/assets/a6438938-00c2-4a76-b4e1-48abf3d56934" />

- ✅ Other players arriving and leaving
- ✅ Everybody is drawn wearing their gear — on the map, in fights and on the selection screen
- 🧪 Open world (experimental, off by default; *Settings* → *World*): the maps around are drawn too, with their live monsters, NPCs and players; houses, shops, dungeons and fights keep the game's own view (F9 turns it off and on in game)

### 🌀 Travel

- ✅ **62 zaaps** with the real cost and destination list
<img width="2560" height="1502" alt="image" src="https://github.com/user-attachments/assets/1524d485-a845-4b62-a71c-b88de3bb7b54" />

- ✅ Zaaps discovered on reaching their map, each character his own and his heroes with him, remembered (the server's settings file can open them all); Frigost's only from level 50
- ✅ Saving your position at a zaap: a lost fight and the recall potion bring you back there
- ✅ Zaapis of Bonta (24), Brakmar (21), Sufokia (6) and Frigost (7)
<img width="2560" height="1484" alt="image" src="https://github.com/user-attachments/assets/472e09f2-a49d-431e-8935-f60355457cdd" />

- ✅ Boats
- ✅ The karts of route 666 in the Landas de Sidimote: seven stops, 100 kamas a trip
- ✅ The Travelers' Tower: its seven rooms joined by their teleporters, and the dimensional portal —
  the mechanism opens it to Anutropía, Sramvil, Xelorium, Zurcalia or Osavora for those with that
  dimension's *Portal* alteration, everybody in the room sees it change, and each dimension's portal
  leads back to the tower
- ✅ Finding a fissure: each model in the localization room launches its dimension's legendary hunt
  (level 50) — five stages of five steps, flags, digs and four tries — that ends in a fight against
  the fissure and four of its dimension's monsters; whoever wins it gets the portal for good, and
  the hunter its divine chest; lost, the hunt is lost
- ✅ The hunts' steps name the landmark to look for — 166 of them on 3,947 maps, as the players have mapped them
- ✅ A nod to the old days: the portals to Anutropía, Sramvil, Xelorium and Zurcalia, gone from the game
  since version 3.2, stand for good in the Amakna village square by the vendors — anybody can talk to
  them or cross them, as often as they like
- ✅ Ecaflip's herald at Zurcalia's entry
- ✅ Osavora's seasons — Naissance, Chasse and Repos, one a week from Monday 8:00 — change the look of
  the dimension's maps
- ✅ Osavora's weekly quests come with their season, once a week each: the season is the game's world
  event and the quest's marker says when you last did it
- ✅ The seasons change Osavora's monsters: +1 MP in the Naissance, more damage in the Chasse, more life in
  the Repos, and every fifth blow they take, the season's own reaction
- ✅ The titan Gargandias, every weekend from Friday 19:00 to Monday 8:00: his temple in Osabana, the altar
  that takes the season's offering (1, 2, then 3 of it, five tries a week), the grate it opens and the
  fight in his room, four players at most
- ✅ **16 temporal anomalies** with their 120-minute countdown
- ✅ Their guardians: each anomaly opens on one of eleven places — Noximilian's workshop, Kelba's
  market, Bonta's palace, Brâkmar… — where its guardian waits with his brutoforme, cublaforme and
  kaxaforme; the zone shows the anomaly, its zaap the vestige, and the clocks tell the hour
<img width="2560" height="1514" alt="image" src="https://github.com/user-attachments/assets/942d4d71-9711-45f1-9156-5381f7ad14b8" />

- ✅ **5,328 interactive teleports** and passages that fire when you step on a cell — the suns and
  stars of houses and caves among them
- ✅ 510 more cells that move you on — the stairs and holes drawn into dungeons and caves, the Dragocerdo's
  labyrinth, the Gélifux caverns, Otomai's ark… —, the ones a quest gates only for those on it
- ✅ The GM prison's three maps joined in a round: trapdoor, hanging cage and treasure chest
- ✅ New passages can be created, both ways, from Jondo Studio
<img width="2560" height="1506" alt="image" src="https://github.com/user-attachments/assets/e3908060-2ad1-415c-a11a-cb6f323b9378" />

### 🏘️ Houses, bins and haven bags

- ✅ **765 houses** (1,652 doors on 605 maps), all enterable, with **261 house models**
<img width="1112" height="920" alt="image" src="https://github.com/user-attachments/assets/1506283c-f6cd-45b5-b9c4-f345273f67bb" />

- ✅ Every house can be bought, each with a model of its own neighbourhood
- ✅ Owning a house: plaque, selling and taking off sale, the access code and its keypad, the house
  chests with their lock code
- ✅ Houses with their own rooms and chests: 744 of the 765 doors lead into a house of their own
  neighbourhood with a chest, its stairs and trapdoors taking you through its rooms
- ✅ A house is private: only its owner, whoever knows its code, or its guild when he shares it
- ✅ Sharing a house with the guild, with its rights over the door and the chests
- ✅ Throwing someone out of your house
- ✅ Each house is its own copy of its interior: owners of different houses never meet inside
- ✅ The estate agency of Bonta and Brakmar: every house on sale, searched by price, area, rooms and
  chests
- ✅ Several owners per building, as in the real game: the Casa grande de Bonta has many copies, and
  the door lists each owner's and the next free one
- ✅ The Palacio de los Lagos encantados: its door leads into the palace, and its stars, doors and
  stairs take you through its fifteen rooms; the vault door opens on the treasure room's six chests
- ✅ **67 public bins**, shared by everybody
- ✅ Haven bags: entering and leaving, their own zaap, **four rooms** and **every theme** for every
  character, **4,083 furniture pieces** placed and saved, the chest, the lottery machine
- ✅ Each haven bag is its owner's alone, from level 10
- ✅ Sharing it with friends or the guild, who visit it from the friends and guild lists
- ✅ Inviting a player into it, and putting a visitor out
<img width="2560" height="1492" alt="image" src="https://github.com/user-attachments/assets/a81a3b24-8559-4ad5-8a27-e6913eef95a8" />

> The client does not say which interior sits behind each door: each door leads to one of the
> client's own houses of its neighbourhood (Bonta's and Brakmar's to their residences), with its
> rooms and its chests. The mapping lives in `datos/casas_mundo_3.6.10.10.json` and can be
> corrected by hand.

### 🏦 Banks and marketplaces

- ✅ The bank: the account's items and kamas, shared by all its characters, in all ten banks of the world
- ✅ The bank's transfer buttons: everything in or out, what is already on the other side, a selection
- ✅ The guild chest, in the 24 banks that have one, with the ranks' rights per tab and a new tab at
  guild levels 3, 7 and 11
- ✅ The guild chest's history: every deposit and withdrawal in the logbook's chest tab
- ✅ Items sent from one tab of the guild chest to another, joining their like there
- ✅ The bank from level 10: under it the banker says so and offers no chest
- ✅ The seven marketplaces — resources, equipment, consumables, runes, creatures, souls and
  cosmetics — across **40 counters**, the breeders' village's four among them: browse, buy lots of 1, 10, 100 or 1000, sell for the 2 % tax,
  take a lot back, change its price, the sales history
- ✅ Item tooltips show the average price items sell for in the marketplaces
- ✅ The shop's gifts window: take a gift, or all of them, with any of the account's characters
- ✅ The veteran rewards: the 76 the client lists, from 5 «Silbar» scrolls at a week to the as'hesin set,
  arrive as gifts as the account's days of subscription earn them
- ❌ Merchant mode: the 3.6 client has no screen for it

### 💬 Social

- ✅ Information messages in the client's own language
- ✅ Level-up window, with the new spells added to the bar
<img width="2560" height="1514" alt="image" src="https://github.com/user-attachments/assets/490997fc-1300-4a29-9963-32077efdf0dd" />

- ✅ Private messages
- ✅ Player cards («Mostrar perfil»): class, level, looks, whether they are playing and the background you pick for yours
- ✅ «Informaciones» on a player: the game date and who they are in the chat — account, area, server, guild and alliance
- ✅ Pings on players and creatures on the map, seen by your party
- ✅ Friends window: contacts, mutual friends seen playing (character, level, class, in a fight), blocked and ignored players
- ✅ Ankama friends: invite by nickname and tag, accept or refuse, see them connected
- ✅ Blocked and ignored players cannot whisper to you, and you do not hear them on the map
- ✅ Chat status: available, away with a message, idle, private (only friends whisper to you) and solo (no party invitations), seen by your friends, guild and party
- ✅ Parties — invite, accept, refuse, leave, hand over the lead, kick, follow the leader, and the leader's
  switch that has the whole party follow him
- ✅ Following any member of the party from his card, not only the leader
- ✅ Trading with another player: items and kamas
- ✅ Commands answer in Spanish, English or French
- ✅ Emotes, sitting included, and smileys; emotes learned from scrolls and potions
- ✅ Administrators' characters have every attitude of the game
- ✅ Party search: post an announcement, browse the board, apply or join at once, accept or reject
  applicants, edit it, leave it, take it down
- ✅ Automatic dungeon search: wait for the dungeons you choose, or any, alone or as a party; the ready
  check; then one party, the key spent and everybody in the first room (fewer than four players in the
  server settings for small servers)
- ✅ Inside a dungeon found by the search: unanimous votes to give up together (everybody back where
  they were, no penalty) or to put someone out; an hour without searching for whoever leaves a full
  group or is put out of one
- ✅ A group of the search short of players can ask to be completed: the newcomers join it in its room
- ✅ The party invitation's *Details* button
- ✅ Withdrawing an invitation still open, and the party window's lock
- ✅ The ladders window: experience, achievements, Koliseo (by mode, class and level band) and Infinite
  Dreams, the top 100 with your own place, and a search by name

### ⚜️ Guilds and raids

- ✅ Guilds: founding, emblem and renaming, ranks and rights, members, applications, logbook and directory
- ✅ The weekly tier, contributions, the oracle shop and the twelve weekly missions, counted as you play
- ✅ The guild chest, the houses shared with the guild and the guild halls of the seven nations
- ✅ Guild experience from missions and the raids ladder
- ✅ Raids on the client's own screens, bought in the guild shop: the Eternal Gardens Sanctuary and the Gigalodón Abyss
- ✅ The Abyss: its floors and lifts, the light bands, the luminomachines, the Exécrabe and the Gigalodón
- ✅ The Sanctuary: the four guardians and their enigmas, the castle, the Reina Escarlata and the Princesa Maldita
- ✅ The final score, the weekly frieze rewards and the raids ladder

Full list in **`docs/guilds.md`**.

### 🔱 Alliances

An alliance is made of characters, not guilds.

- ✅ Founding, the tag under the name, the directory, ranks and their eighteen rights, chat and bulletin
- ✅ Tax collectors: placed, gathering, collected, attacked and defended, with their equipment and spells
- ✅ Prisms: one per subarea, with their teleport, attacked and defended, weakened and then vulnerable
- ✅ Nuggets: recycling, the alliance's pot and the prisms' share
- ✅ Conquests (King of the Hill): the score, aggressions, roles, tombs and pacifying crystals
- ✅ Conquest times and protections in the server settings

Full list in **`docs/alliances.md`**.

### 🎒 Character and inventory

- ✅ Alignment: Chantal Inea, in Incarnam's militia, has you swear loyalty to Bonta or Brakmar, Morry
  Gann, in Amakna's, makes you neutral again for his fee, two weeks apart; your side shows on your
  sheet and to the others, and opens the cities' quests
- ✅ Alignment level and order: each of your city's hundred alignment quests raises your level, and the
  orders' apprenticeships give their ranks, from Néophyte to Héros Légendaire; leaving the city loses them
- ✅ PvP switch in the alignment tab: on, your wings show to everybody, and you may attack the other
  city's winged players up to fifty levels above you — see [Cities' war](#%EF%B8%8F-cities-war)
- ✅ **21,748 item templates** — spawning, equipping, bags, destruction, persistence
- ✅ **929 item sets** with their bonuses
- ✅ Quest progress flags stay hidden: no red crosses in the bag and no «you got» line for them
- ✅ Boxes that open with a double click, by their own drop tables
- ✅ Travel items: recall potion, city, class and quest potions, home potion, anklas
- ✅ Food and potions that restore life and energy; the lower the energy, the less life they give back
- ✅ Characteristic scrolls and breads
- ✅ Books and documents
- ✅ Experience and job scrolls
- ✅ x2, x3 or x4 experience for the characters below others of the same account and server
- ✅ Items dropped on the ground, seen and picked up by anybody on the map
- ✅ Alterations, with their own window, and the items that grant them
- ✅ Candies and blessings in their bonus slots
- ✅ Perlequines: their flavour lasts its hour on the clock
- ✅ Spell scrolls: the special spells are learnt for good
- ✅ The guild hall and guild house potions
- ✅ Name and sex change potions: the name is asked for, and the sex changed, on the next connection
- ✅ Pets grow from level 0 to 100 fed with resources from their «Alimentar» window, each resource worth
  what the client says, their characteristics growing with the level; the Almanax's day 341 feeds them more
- ✅ Legendary pets: the bebemot's reflection makes a pet legendary, an impregnated croquette gives it a
  power, and the power is a spell in your fights
- ✅ Mutations: the Orbalantir de Meriana takes you to its nine epic fights, most of them turned into a
  monster with its look, spells and characteristics, until the fight is over or you go back
- ✅ Disguises, curses and followers: the camouflage and disguise potions turn you into what they say
  until a fight or your first step, the curses weigh on your characteristics, and the balloons and
  creatures some items call walk behind you
- ✅ **520 mounts** with their look, swapped and unequipped correctly
<img width="2560" height="1500" alt="image" src="https://github.com/user-attachments/assets/375da573-ab61-4bf0-83fd-6f2a8f872cde" />
<img width="2560" height="1506" alt="image" src="https://github.com/user-attachments/assets/581b105c-9569-4f54-ab77-01e122b8ce06" />

- ✅ Breeding: the gates of the six paddocks open the breeding window, each from its breeder level
- ✅ The stable and the paddocks: rides moved between them and the bag, and renamed
- ✅ The paddock gauges: fuel, two on at a time, serenity, love, maturity, stamina and experience
- ✅ Rides that level up to 200, their characteristics growing with their level
- ✅ Mating with its preview, mákinas and genetichas; cloning and extraction
- ✅ Catching wild rides with nets: the net in the consumables slot gives its spell, once a fight
- ✅ Characteristic points, with scrolled characteristics kept apart
- ✅ Dodge, withdrawal, escape, lock, initiative, prospecting and pods count what your equipment gives
- ✅ Builds («Conjuntos»): made empty, from what you wear or as a copy, with their own items, points,
  spells, name and icon; saved or thrown away, updated, deleted, and put on in one click
- ✅ The item bar keeps what you drag onto it — items, emotes and builds — between sessions, and either
  bar can be emptied in one go and stays empty
<img width="708" height="1048" alt="image" src="https://github.com/user-attachments/assets/b07f0ac2-f701-4f3a-82e2-c04f884d696d" />

- ✅ **17,113 spells**; **638 character heads**
<img width="2560" height="1508" alt="image" src="https://github.com/user-attachments/assets/02b5e575-20e3-47ed-b095-55443fb792ab" />

- ✅ **539 titles** and **167 ornaments**
<img width="2560" height="1498" alt="image" src="https://github.com/user-attachments/assets/0e579800-2776-4aba-8629-58bb2e6c7acf" />
<img width="2560" height="1502" alt="image" src="https://github.com/user-attachments/assets/25225e6b-2b6e-4aa6-8f56-12937b0754a0" />

- ✅ Life regeneration and energy
- ✅ Commands — `.teleport`, `.kamas`, `.shop`, `.size`, `.level`, `.item`, `.itemset`, `.receta`, `.sueno`, `.gremio`
- ✅ Admin `.win` ends the current fight as a win
- ✅ Monsters drawn at their size and colours
- ✅ Live administration over HTTP for administrators — see [`docs/live-character-admin.md`](docs/live-character-admin.md)

### 👕 Appearances
<img width="2560" height="1508" alt="image" src="https://github.com/user-attachments/assets/30ee645b-191b-4146-9966-d2c3fb72a9cf" />
<img width="2560" height="1500" alt="image" src="https://github.com/user-attachments/assets/2655dfd1-d565-484c-9735-54dd00f4f8b0" />

**2,371 of the 2,420 cosmetics** of the catalogue work.

| Type | Working / catalogue | | Type | Working / catalogue |
|---|---:|---|---|---:|
| Shields | 524 / 524 | | Petmounts | 151 / 151 |
| Hats | 464 / 464 | | Mounts | 121 / 121 |
| Capes | 357 / 357 | | Shoulders | 121 / 121 |
| Pets | 242 / 242 | | Costumes | 92 / 92 |
| Weapons | 194 / 194 | | Living objects | 61 / 61 |
| Wings | 44 / 44 | | Miscellaneous | 0 / 49 |

- ✅ Appearance weapons and living objects
- ✅ Mount and pet appearances are mutually exclusive
- ✅ Real equipment renders too, and a cosmetic replaces it
- ✅ Per-character colours: the ones chosen at creation are kept in the look
- ✅ The cosmetics collection: each account keeps its own, filled from the bag and emptied back into it
- ✅ The appearance window's draft switch
- ✅ Mimisymbics: a real item spent into an appearance, kept in the collection for good
- ✅ Hiding an empty slot hides the real piece under it
- ✅ The faces tab: any creation face of your class and sex
- ✅ The bodies tab: your class's «base» or «retro» body
- ✅ The colours tab: recolour your character, slot by slot
- ✅ Face, body and pose items unlock their payable look for every character of the account
- 🟡 The idles tab: your idle is kept and shown to everybody; not yet checked against the real client
- ✅ Saved outfits: keep a look under a name and an icon, star it, copy it, put it on with one click or throw it away
- ✅ A build can be given an outfit, and putting the build on puts the outfit on too
- ✅ Auras: the one you pick is kept between sessions, and other players see it

### ⛏️ Professions

- ✅ **25,090 resources on 4,507 maps** across the six gathering jobs, with their states
- ✅ Job levels and experience
- ✅ Resource protectors: from job level 20 a harvest may bring out its scarecrow, crackrock or kind, which attacks there and then
- ✅ **577 workshop stations** and the craft window with **4,858 recipes**
- ✅ Crafted equipment rolls each characteristic in its range
<img width="2488" height="1396" alt="image" src="https://github.com/user-attachments/assets/9651bea6-a649-4154-9389-f30c1da7ea58" />

- ✅ Smithmagic on the magus tables: success, partial success, failure, over and exo
<img width="2560" height="1508" alt="image" src="https://github.com/user-attachments/assets/b4b5f143-fe17-4e42-b656-407480a0414c" />
- ✅ Signature runes
- 🟡 The rune odds follow the community's model; Ankama never published theirs
- ✅ Maging for someone else
- ✅ Breaking items into runes, with the focus
<img width="1378" height="1218" alt="image" src="https://github.com/user-attachments/assets/acb6b847-1ab0-4966-83db-657fd0fa38c3" />
- ✅ The artisans' directory
- ✅ Transcendence runes
- ✅ Draconic runes on client 3.8.2.5: they change an item's elements and lock it against any later rune
- ✅ `.oficios`, `.oficio` and `.receta`
- ✅ Forgegod mode for administrators (`.forjadios on|off`)
<img width="1370" height="1182" alt="image" src="https://github.com/user-attachments/assets/751cb412-d2de-4b21-b91e-498342754dce" />

### 👹 NPCs and monsters
<img width="954" height="836" alt="image" src="https://github.com/user-attachments/assets/78779a18-0cd2-4f5c-b403-0c39cd291bcb" />
<img width="2560" height="1510" alt="image" src="https://github.com/user-attachments/assets/43ebcfc4-fdbb-4924-b876-0c06743f8294" />
<img width="2558" height="1510" alt="image" src="https://github.com/user-attachments/assets/0b4adf75-9b36-4298-b428-d0444297adb3" />

- ✅ **6,468 NPC templates** with their looks and dialogue trees
- ✅ **422 NPCs** placed across **202 maps**
- ✅ **5,134 monsters**, quest monsters and archmonsters included — one archmonster of each per zone, back
  two hours after it is beaten
- ✅ Soul capture: wear an empty soul stone, cast Captura de Almas, win with its state still on —
  the group's souls go into full stones, each archmonster and guardian in its own, up to the stone's level
- ✅ Wanted criminals: 81 of them, and the two bounties no quest wants, each in one group of his zone and
  gone three hours once caught;
  beat him with his quest to take him — he walks behind you — and hand him to his jailer, in his prison, who
  also sells news of him for 500 kamas
- ✅ Every wanted poster can be read on its board — the militias of Astrub, Amakna castle, Frigost, Bonta and
  Brâkmar, the Justiciers' base, Sufokia, Saharach and the divine dimensions' outposts — and starts its quest
<img width="1700" height="930" alt="image" src="https://github.com/user-attachments/assets/02254e58-ec87-4839-82ac-f142ec5ef9cd" />

- ✅ **38,744 monster groups**, respawned and kept populated, across **562 sub-areas**
- ✅ No monsters in houses, shops or on zaaps; they stand in dungeons and in indoor hunting grounds (mines, sewers, mazes)
- ✅ Monster groups stroll a few cells around their map while players are there; dungeon rooms' groups wait in place
- 🟡 371 monsters have no spells in the client's own data: summoned objects, and six that roam (eggs, spirits)
- ✅ Dialogue trees authored in `content/npcs/dialogues.json`
  - Edited in Studio: openings, replies, cycles and conditions
<img width="1138" height="694" alt="image" src="https://github.com/user-attachments/assets/fc1182c3-a261-4bcd-9532-84a2ceda8dc8" />
<img width="1082" height="692" alt="image" src="https://github.com/user-attachments/assets/39cdf857-b506-4968-b2f9-c0c5f80b64c3" />

- ✅ Monster groups placed by hand in `content/monsters/groups.json`
- ✅ The kanojedo of the Amakna village and the training room of the Astrub Militia Tower:
  training fights against the Puch Ingball and its themed versions

### 📜 Quests
<img width="2560" height="1498" alt="image" src="https://github.com/user-attachments/assets/6dbe2000-4f3c-4b41-9409-5be932f84d6e" />
<img width="1452" height="1226" alt="image" src="https://github.com/user-attachments/assets/77256193-a9dd-48df-9d0a-5408613fef34" />

**1,976 quests**, with their 2,225 steps and 15,547 objectives.

<!-- quest-status:start -->
Quests played end to end in the game client — each step, conversation, NPC, item, interactive and
reward checked against the guides and the client's own data. The rest are in the game but not yet
played through.

| Area | Played | Quests |
|---|:---|:---:|
| Frigost Island | `██████████` **100%** | 228/228 |
| World Quests | `██████████` **100%** | 145/145 |
| Sufokia | `██████████` **100%** | 57/57 |
| Astrub | `██████████` **100%** | 51/51 |
| Class Temple | `██████████` **100%** | 39/39 |
| Kingdom of Amakna | `██████████` **100%** | 38/38 |
| Wanted Notices | `██████████` **100%** | 82/82 |
| Srambad | `██████████` **100%** | 33/33 |
| Pandala Island | `██████████` **100%** | 55/55 |
| Xelorium | `██████████` **100%** | 28/28 |
| Enurado | `██████████` **100%** | 33/33 |
| Cania | `██████████` **100%** | 26/26 |
| Incarnam | `██████████` **100%** | 24/24 |
| Sidimote | `██████████` **100%** | 24/24 |
| Wabbit Islands | `██████████` **100%** | 23/23 |
| Vigilantes | `██████████` **100%** | 21/21 |
| Ohwymi | `██████████` **100%** | 36/36 |
| Krosmoz | `██████████` **100%** | 18/18 |
| Towers of the Brotherhood of the Forgotten | `██████████` **100%** | 18/18 |
| Archipelago of Vulkania | `██████████` **100%** | 60/60 |
| Otomai Island | `██████████` **100%** | 14/14 |
| Bwork and Goblin Camps | `██████████` **100%** | 12/12 |
| Bonta Alignment | `██████████` **100%** | 115/115 |
| Kwismas | `██████████` **100%** | 79/79 |
| Moon Island | `██████████` **100%** | 10/10 |
| Brakmar Alignment | `██████████` **100%** | 120/120 |
| Eliocalypse | `██████████` **100%** | 30/30 |
| Atoll of the Possessed | `██████████` **100%** | 8/8 |
| Ravagers’ Nightmare | `██████████` **100%** | 8/8 |
| Koalak Mountain | `██████████` **100%** | 7/7 |
| Osavora | `██████████` **100%** | 21/21 |
| Bonta | `██████████` **100%** | 5/5 |
| Brakmar | `██████████` **100%** | 5/5 |
| Guided Tutorial | `██████████` **100%** | 5/5 |
| Fleaster Island | `██████████` **100%** | 16/16 |
| Evil Forest | `██████████` **100%** | 4/4 |
| Almanax | `██████████` **100%** | 390/390 |
| Ecaflipus | `██████████` **100%** | 24/24 |
| Events | `██████████` **100%** | 25/25 |
| Nimaltopia | `██████████` **100%** | 7/7 |
| Archipelago of Scales | `██████████` **100%** | 6/6 |
| Archipelago of Valonia | `██████████` **100%** | 16/16 |
| Temporis (temporary servers only) | On separate worlds, not counted here | 10 |
| **All quests** | **99.5%** | **1966/1976** |

- The ten Temporis quests were played, with test assistance, on [separate worlds](AssetImport/Osatopia/README.md) built from archives you supply ([report](docs/temporis-quest-validation.md)).

The 20 quests that client 3.8.2.5 adds have been played in that client too.

[Bonta alignment](docs/bonta-alignment-quest-validation.md) covers missions 8–9 and 27–100, the fifteen order quests, final rewards and the limits of assisted client testing.

[Brakmar alignment](docs/brakmar-alignment-quest-validation.md) covers 120 client completions across the missions, mutually exclusive choices and three orders. The report lists final payments and explains the test assistance used.

<!-- almanax-native-evidence-20261213 -->
Almanax: [390/390 native quest validations](docs/validation/almanax/2026-12-13/almanax-native-report.md) ([manifest](docs/validation/almanax/2026-12-13/almanax-native-manifest.json)). The evidence documents the isolated QA preparation and reconstruction limits.
[Kwismas quest validation](docs/kwismas-quest-validation.md) covers 69 additional client runs, rewards and test limits.
World Quests is complete at 145/145. See the [native runs, rewards and count reconciliation](docs/world-quests-native-validation.md).

[Vulkania client runs and rewards](docs/vulkania-quest-validation.md) cover all 60 quests, including the four boss pairs, Tarad Bay, Bo Peye's wager and the final delivery.

[Ecaflipus client replays and reward checks](docs/ecaflipus-quest-validation.md) document the 24th entry and the corrected routes.

<!-- quest-status:end -->

**Ohwymi native validation (10 December 2026): 36/36 (100%).** The remaining 15 quests from this upstream baseline have complete native routes and measured final rewards. Existing quest corrections do not add duplicate coverage. [Validation report, reconstruction choices and test limitations](docs/ohwymi-quest-validation.md).

- ✅ Quests handed over by NPCs
- ✅ Objectives completed by clicking, by beating monsters and by bringing the souls they ask for in full soul stones
- ✅ Quest items dropped by monsters to whoever is on the quest, and hunters' meat
- ✅ Step rewards: experience, kamas and emotes
- ✅ The followed quests' box keeps the quests you follow, in the order you put them
- ✅ The yearly events' quests only while their event runs: Halouine, Sain Ballotin, the island of Pwâk,
  Vulkania and the Ripate's feast
- 🟡 Start conditions: 1,964 of the 1,976 are fully understood — the class quests by class, the job
  quests by job level, the Almanax's by the day, Osavora's weekly ones by the season and their marker's week
- ✅ Items that validate a quest objective when used (316 of them)
- ✅ Treasure hunts at the Malle aux trésors: Cano Dhain hands out the daily, archaeological and
  saints' hunts, the Enutrof box draws the map — three or four stages, flags, digs, four tries —
  and the Treasure is fought at the end, hitting the chest on legs among its four Vigicofres; its
  chest closes the quest, one hunt a day from 7:00
- ✅ Legendary hunts: put a criminal's map together from its fragments at the Pupitre, start it at
  the planning table and fight the criminal at its end; a defeat gives the map back
- ✅ The guidebook's suggestions: cards drawn from the client's 1,410 activities by level, category and
  area, and the ones you lock stay

Full workings in **`docs/quests.md`**.

<!-- wakfu-quest-status:start -->
### 📜 Wakfu quests

**99 of 1,465 quests completed (6.8%)** across 182 areas and journal categories in Wakfu 1.94.3.

Each quest counts once when a test character finishes it in the [game client](docs/qa/wakfu-astrub-pts-fr.md). Replays and additional heroes do not increase the count. Some runs use saved checkpoints or adjusted levels.

| Area | Played | Quests |
|---|:---|:---:|
| Astrub - City | `██████████` **100%** | 5/5 |
| Astrub - Dragoturkey Quest | `█████████░` **91.7%** | 11/12 |
| Astrub - Plains | `██████████` **100%** | 5/5 |
| Astrub - Prologue | `█████░░░░░` **50%** | 5/10 |
| Astrub - Secondary Quests | `████░░░░░░` **44.4%** | 4/9 |
| Astrub - Sewers | `██████████` **100%** | 5/5 |
| Boss Hunt [006-020] | `███░░░░░░░` **25%** | 1/4 |
| Boss Hunt [021-035] | `███░░░░░░░` **33.3%** | 1/3 |
| Celestial Island of Rii | `█████████░` **88.9%** | 8/9 |
| Extra | `██░░░░░░░░` **16.7%** | 1/6 |
| Level Group [006-020] | `█░░░░░░░░░` **14.3%** | 1/7 |
| Level Group [021-035] | `█░░░░░░░░░` **14.3%** | 1/7 |
| Nations - Chapter 1 | `██████████` **100%** | 9/9 |
| Nations - Chapter 2 | `██████████` **100%** | 20/20 |
| Nations - Chapter 3 | `█████████░` **90.5%** | 19/21 |
| Nations - Chapter 4 | `██░░░░░░░░` **20%** | 1/5 |
| Otomai's Disciples | `██░░░░░░░░` **20%** | 2/10 |
| **All quests** | **6.8%** | **99/1465** |

<details>
<summary>Show the 165 remaining areas and categories with no recorded completion</summary>

| Area | Played | Quests |
|---|:---|:---:|
| Abandoned Workshop | `░░░░░░░░░░` **0%** | 0/4 |
| Adjustable Level | `░░░░░░░░░░` **0%** | 0/2 |
| Adjustable Level - Bosses 6 to 50 | `░░░░░░░░░░` **0%** | 0/13 |
| Adjustable Level - Bosses 51 to 95 | `░░░░░░░░░░` **0%** | 0/25 |
| Adjustable Level - Bosses 96 to 140 | `░░░░░░░░░░` **0%** | 0/21 |
| Adjustable Level - Bosses 141 to 185 | `░░░░░░░░░░` **0%** | 0/21 |
| Adjustable Level - Bosses 186 to 230 | `░░░░░░░░░░` **0%** | 0/24 |
| Al Howin | `░░░░░░░░░░` **0%** | 0/7 |
| Almanax | `░░░░░░░░░░` **0%** | 0/1 |
| Amakna - Contract Rank III (156-170) | `░░░░░░░░░░` **0%** | 0/1 |
| Amakna - Contracts Rank I (036-050) | `░░░░░░░░░░` **0%** | 0/3 |
| Amakna - Contracts Rank II (096-110) | `░░░░░░░░░░` **0%** | 0/1 |
| Amakna - Subquests | `░░░░░░░░░░` **0%** | 0/14 |
| Astrub | `░░░░░░░░░░` **0%** | 0/2 |
| Astrub - Ruel the Bounty Hunter | `░░░░░░░░░░` **0%** | 0/4 |
| Autumn Festival | `░░░░░░░░░░` **0%** | 0/2 |
| Battlefield - Score | `░░░░░░░░░░` **0%** | 0/6 |
| Battlefield - Victory | `░░░░░░░░░░` **0%** | 0/6 |
| Bellaphone Island | `░░░░░░░░░░` **0%** | 0/3 |
| Bellaphone Lineages | `░░░░░░░░░░` **0%** | 0/18 |
| Bestial | `░░░░░░░░░░` **0%** | 0/2 |
| Bilbiza - Main Quest | `░░░░░░░░░░` **0%** | 0/14 |
| Bilbiza - Secondary Quests | `░░░░░░░░░░` **0%** | 0/3 |
| Bitter-Hammer Caverns | `░░░░░░░░░░` **0%** | 0/3 |
| Bonta - Contracts Rank I (66-80) | `░░░░░░░░░░` **0%** | 0/1 |
| Bonta - Contracts Rank II (126-140) | `░░░░░░░░░░` **0%** | 0/1 |
| Bonta - Subquests | `░░░░░░░░░░` **0%** | 0/1 |
| Boss Hunt [036-050] | `░░░░░░░░░░` **0%** | 0/6 |
| Boss Hunt [051-065] | `░░░░░░░░░░` **0%** | 0/11 |
| Boss Hunt [066-080] | `░░░░░░░░░░` **0%** | 0/8 |
| Boss Hunt [081-095] | `░░░░░░░░░░` **0%** | 0/8 |
| Boss Hunt [096-110] | `░░░░░░░░░░` **0%** | 0/7 |
| Boss Hunt [111-125] | `░░░░░░░░░░` **0%** | 0/8 |
| Boss Hunt [126-140] | `░░░░░░░░░░` **0%** | 0/7 |
| Boss Hunt [141-155] | `░░░░░░░░░░` **0%** | 0/8 |
| Boss Hunt [156-170] | `░░░░░░░░░░` **0%** | 0/7 |
| Boss Hunt [171-185] | `░░░░░░░░░░` **0%** | 0/6 |
| Boss Hunt [186-200] | `░░░░░░░░░░` **0%** | 0/8 |
| Boss Hunt [201-215] | `░░░░░░░░░░` **0%** | 0/8 |
| Boss Hunt [216-230] | `░░░░░░░░░░` **0%** | 0/8 |
| Boss Hunt [231-245] | `░░░░░░░░░░` **0%** | 0/6 |
| Brakmar - Contracts Rank I (81-95) | `░░░░░░░░░░` **0%** | 0/1 |
| Brakmar - Subquests | `░░░░░░░░░░` **0%** | 0/2 |
| Bwork Swamps | `░░░░░░░░░░` **0%** | 0/2 |
| Charred Forest | `░░░░░░░░░░` **0%** | 0/3 |
| Chillberg Island | `░░░░░░░░░░` **0%** | 0/7 |
| Cosmo Canyon | `░░░░░░░░░░` **0%** | 0/2 |
| Cursed Beach | `░░░░░░░░░░` **0%** | 0/3 |
| Cweatures! | `░░░░░░░░░░` **0%** | 0/3 |
| Death is a Way of Life | `░░░░░░░░░░` **0%** | 0/1 |
| Ebony Dofus | `░░░░░░░░░░` **0%** | 0/4 |
| Eliocalypse Chapter 1 (Resonance) | `░░░░░░░░░░` **0%** | 0/5 |
| Eliocalypse Chapter 2 (Resonance) | `░░░░░░░░░░` **0%** | 0/8 |
| Eliocalypse Chapter 3 (Resilience) | `░░░░░░░░░░` **0%** | 0/5 |
| Eliocalypse Chapter 4 (Resilience) | `░░░░░░░░░░` **0%** | 0/7 |
| Eliocalypse Chapter 5 (Reminiscence) | `░░░░░░░░░░` **0%** | 0/5 |
| Fleaster | `░░░░░░░░░░` **0%** | 0/4 |
| Forfut | `░░░░░░░░░░` **0%** | 0/5 |
| Frigost - Main Quest | `░░░░░░░░░░` **0%** | 0/19 |
| Grambos' Desolation | `░░░░░░░░░░` **0%** | 0/2 |
| Grampar - Secondary Quests | `░░░░░░░░░░` **0%** | 0/3 |
| Harebourg Castle Courtyard | `░░░░░░░░░░` **0%** | 0/2 |
| Haunted Cemetery | `░░░░░░░░░░` **0%** | 0/3 |
| Haven Places | `░░░░░░░░░░` **0%** | 0/6 |
| Huppermage School | `░░░░░░░░░░` **0%** | 0/20 |
| Ice Floe - Secondary Quests | `░░░░░░░░░░` **0%** | 0/3 |
| Ivory Dofus | `░░░░░░░░░░` **0%** | 0/3 |
| Kelba - Chapter 1 | `░░░░░░░░░░` **0%** | 0/16 |
| Kelba - Chapter 2 | `░░░░░░░░░░` **0%** | 0/9 |
| Kelba - Lands | `░░░░░░░░░░` **0%** | 0/5 |
| Kelba - Peaks | `░░░░░░░░░░` **0%** | 0/5 |
| Kwismas | `░░░░░░░░░░` **0%** | 0/53 |
| La Mädrague | `░░░░░░░░░░` **0%** | 0/9 |
| Level Group [036-050] | `░░░░░░░░░░` **0%** | 0/11 |
| Level Group [051-065] | `░░░░░░░░░░` **0%** | 0/15 |
| Level Group [066-080] | `░░░░░░░░░░` **0%** | 0/17 |
| Level Group [081-095] | `░░░░░░░░░░` **0%** | 0/15 |
| Level Group [096-110] | `░░░░░░░░░░` **0%** | 0/13 |
| Level Group [111-125] | `░░░░░░░░░░` **0%** | 0/17 |
| Level Group [126-140] | `░░░░░░░░░░` **0%** | 0/15 |
| Level Group [141-155] | `░░░░░░░░░░` **0%** | 0/15 |
| Level Group [156-170] | `░░░░░░░░░░` **0%** | 0/15 |
| Level Group [171-185] | `░░░░░░░░░░` **0%** | 0/13 |
| Level Group [186-200] | `░░░░░░░░░░` **0%** | 0/15 |
| Level Group [201-215] | `░░░░░░░░░░` **0%** | 0/15 |
| Level Group [216-230] | `░░░░░░░░░░` **0%** | 0/15 |
| Level Group [231-245] | `░░░░░░░░░░` **0%** | 0/11 |
| Mentorship | `░░░░░░░░░░` **0%** | 0/1 |
| Mercenary - Lower Slope - Drhellers | `░░░░░░░░░░` **0%** | 0/5 |
| Mercenary - Lower Slope - Whirlies | `░░░░░░░░░░` **0%** | 0/5 |
| Mineral Tower | `░░░░░░░░░░` **0%** | 0/2 |
| Miniarch and the Archies | `░░░░░░░░░░` **0%** | 0/56 |
| Misses Ugly | `░░░░░░░░░░` **0%** | 0/1 |
| Misty Isle | `░░░░░░░░░░` **0%** | 0/7 |
| Monster Hunt | `░░░░░░░░░░` **0%** | 0/31 |
| Moon - Archmonsters | `░░░░░░░░░░` **0%** | 0/3 |
| Moon - Secondary Quests | `░░░░░░░░░░` **0%** | 0/6 |
| Moon Island - Depths | `░░░░░░░░░░` **0%** | 0/5 |
| Moon Island - Surface | `░░░░░░░░░░` **0%** | 0/5 |
| Mount Zinit - Chapter 1 | `░░░░░░░░░░` **0%** | 0/26 |
| Mount Zinit - Chapter 2 | `░░░░░░░░░░` **0%** | 0/18 |
| Mount Zinit - Chapter 3 | `░░░░░░░░░░` **0%** | 0/15 |
| Mount Zinit - Chapter 4 | `░░░░░░░░░░` **0%** | 0/5 |
| Mount Zinit - Dor'Mor Cave | `░░░░░░░░░░` **0%** | 0/5 |
| Mount Zinit - Mount Zinit Summit - Dreggons | `░░░░░░░░░░` **0%** | 0/5 |
| Mount Zinit - Mount Zinit Summit - Ethernals | `░░░░░░░░░░` **0%** | 0/5 |
| Mount Zinit - Schnek Cave | `░░░░░░░░░░` **0%** | 0/5 |
| Mount Zinit - Upper Slope - Badgerox | `░░░░░░░░░░` **0%** | 0/5 |
| Mount Zinit - Upper Slope - Kali's Henchmen | `░░░░░░░░░░` **0%** | 0/5 |
| Mount Zinit - Wild Beach | `░░░░░░░░░░` **0%** | 0/5 |
| Nations | `░░░░░░░░░░` **0%** | 0/1 |
| Nations - Chapter 5 | `░░░░░░░░░░` **0%** | 0/7 |
| Nations Quests | `░░░░░░░░░░` **0%** | 0/2 |
| Necroworld | `░░░░░░░░░░` **0%** | 0/2 |
| Neo Adventure | `░░░░░░░░░░` **0%** | 0/3 |
| Neo Quests | `░░░░░░░░░░` **0%** | 0/14 |
| New Sufokian Mine | `░░░░░░░░░░` **0%** | 0/3 |
| Nogord Wungleezared | `░░░░░░░░░░` **0%** | 0/6 |
| Ocean Prison | `░░░░░░░░░░` **0%** | 0/3 |
| Ohwymi | `░░░░░░░░░░` **0%** | 0/32 |
| Ouginak Story Arc | `░░░░░░░░░░` **0%** | 0/5 |
| Pandalucia | `░░░░░░░░░░` **0%** | 0/1 |
| Pandissident Village | `░░░░░░░░░░` **0%** | 0/3 |
| Percedal's Training | `░░░░░░░░░░` **0%** | 0/29 |
| Pirate Beach | `░░░░░░░░░░` **0%** | 0/3 |
| Primal Forest | `░░░░░░░░░░` **0%** | 0/2 |
| Return of Count Harebourg | `░░░░░░░░░░` **0%** | 0/11 |
| Sadida Kingdom - Secondary Quests | `░░░░░░░░░░` **0%** | 0/2 |
| Sanctuaries | `░░░░░░░░░░` **0%** | 0/5 |
| Savannah | `░░░░░░░░░░` **0%** | 0/2 |
| Secondary Quests - Citadel of Horror | `░░░░░░░░░░` **0%** | 0/3 |
| Secondary Quests - Dementya | `░░░░░░░░░░` **0%** | 0/3 |
| Secondary Quests - Kingdom of Despair | `░░░░░░░░░░` **0%** | 0/3 |
| Secondary Quests - Route of the Dead | `░░░░░░░░░░` **0%** | 0/3 |
| Secondary Quests - Void Spiral | `░░░░░░░░░░` **0%** | 0/3 |
| Shadofang | `░░░░░░░░░░` **0%** | 0/5 |
| Sham Moon | `░░░░░░░░░░` **0%** | 0/6 |
| Shhhudoku Kingdom - Main Quest | `░░░░░░░░░░` **0%** | 0/4 |
| Shhhudoku Kingdom - Secondary Quests | `░░░░░░░░░░` **0%** | 0/2 |
| Spring Has Sprung | `░░░░░░░░░░` **0%** | 0/9 |
| Sufokia - Contracts Rank I (051-065) | `░░░░░░░░░░` **0%** | 0/1 |
| Sufokia - Contracts Rank II (111-125) | `░░░░░░░░░░` **0%** | 0/1 |
| Sufokia - Contracts Rank III (156-170) | `░░░░░░░░░░` **0%** | 0/1 |
| Sufokia - Subquests | `░░░░░░░░░░` **0%** | 0/8 |
| Swamps | `░░░░░░░░░░` **0%** | 0/3 |
| The Bestial Pact | `░░░░░░░░░░` **0%** | 0/3 |
| The Crimson Spark | `░░░░░░░░░░` **0%** | 0/7 |
| The Gleat Histoholic | `░░░░░░░░░░` **0%** | 0/2 |
| The Snowbound Snowbound Village | `░░░░░░░░░░` **0%** | 0/11 |
| The Voyager - Chapter 1 | `░░░░░░░░░░` **0%** | 0/19 |
| The Voyager - Chapter 2 | `░░░░░░░░░░` **0%** | 0/11 |
| The Voyager - Chapter 3 | `░░░░░░░░░░` **0%** | 0/10 |
| The Voyager - Chapter 4 | `░░░░░░░░░░` **0%** | 0/12 |
| The Voyager - Prologue | `░░░░░░░░░░` **0%** | 0/12 |
| Tundra - Secondary Quests | `░░░░░░░░░░` **0%** | 0/3 |
| Turquoise Dofus - Secondary Quests | `░░░░░░░░░░` **0%** | 0/3 |
| Tutorial | `░░░░░░░░░░` **0%** | 0/5 |
| Upwoaw at the Wa's Castle | `░░░░░░░░░░` **0%** | 0/8 |
| Wabbit - Main Quest | `░░░░░░░░░░` **0%** | 0/4 |
| Wabbit - Main Quest III | `░░░░░░░░░░` **0%** | 0/14 |
| Wabbit - Secondary Quests | `░░░░░░░░░░` **0%** | 0/1 |
| Wakfu Birthday (5 years) | `░░░░░░░░░░` **0%** | 0/6 |
| Wild Estate | `░░░░░░░░░░` **0%** | 0/24 |
| Xelorium - Past | `░░░░░░░░░░` **0%** | 0/5 |
| Xelorium - Present | `░░░░░░░░░░` **0%** | 0/5 |

</details>

<details>
<summary>How to check the counts and completed quest IDs</summary>

The total includes visible epic, main, secondary, repeatable and event quests in the client data, even when an event is inactive. It excludes achievements and hidden entries. A zero means no completed playthrough has been recorded.

Group [Quest.All](Jondo.Wakfu.Server/Data/Quest.cs) entries with `Visible` set and `Kind` from 1 to 5 by `Category`. Combine categories that share the same English name. Match their IDs against the completed quests below. The client lists the tutorial and Rii separately.

| Area | Completed IDs |
|---|---|
| Astrub - City | 2135, 2137, 2140, 2141, 2142 |
| Astrub - Dragoturkey Quest | 2013, 2014, 2015, 2016, 2017, 2018, 2019, 2025, 2026, 2027, 2048 |
| Astrub - Plains | 2138, 2143, 2144, 2145, 2146 |
| Astrub - Prologue | 2165, 2166, 2170, 5568, 5569 |
| Astrub - Secondary Quests | 1721, 2160, 2161, 2162 |
| Astrub - Sewers | 2139, 2147, 2149, 2150, 2151 |
| Boss Hunt [006-020] | 4142 |
| Boss Hunt [021-035] | 4144 |
| Celestial Island of Rii | 5143, 5145, 5146, 5155, 5156, 5160, 5161, 5163 |
| Extra | 1647 |
| Level Group [006-020] | 3766 |
| Level Group [021-035] | 3765 |
| Nations - Chapter 1 | 2675, 2676, 2684, 2687, 2688, 2689, 2690, 2691, 5492 |
| Nations - Chapter 2 | 2692, 2698, 2699, 2700, 2701, 2702, 2703, 2704, 2705, 2706, 2707, 2708, 2709, 2710, 2711, 2712, 2713, 2714, 2720, 5493 |
| Nations - Chapter 3 | 2715, 2753, 2754, 2755, 2756, 2757, 2758, 2759, 2760, 2761, 2762, 2763, 2764, 2765, 2766, 2767, 2770, 2799, 5494 |
| Nations - Chapter 4 | 2927 |
| Otomai's Disciples | 1695, 1708 |

</details>
<!-- wakfu-quest-status:end -->

### 🏆 Achievements

**2,780 achievements** in 134 categories.

- ✅ The achievement window with each objective's progress
- ✅ Earned by quests, exploration, levels, crafting, monsters, dungeon challenges and items —
  **2,410 of 2,780** fully judged
- ✅ Rewards claimed from the window: kamas, experience, items and emotes
- ✅ Breeding, ride hunting, sweets, breaking items, Koliseo leagues, guild missions and tokens, challenge
  tallies and the guild hall's achievements
- ✅ Players nearby read in their chat the achievements one unlocks
- ✅ Incarnam's maps, the Infinite Dreams' fragments, monsters and guardians, and the dream trials
- ✅ Alignment achievements: the level and rank come from quests. [Renew the oath](docs/achievement-dialogue-validation.md) with the ruler of your city for each of the five order achievements.
- [Replay Aerafal’s six auspices](docs/emerald-replay.md) with local gifts and a configured closing date. The replay is off by default.
- ✅ The [Gigalodon Salt achievement](docs/achievement-dialogue-validation.md#gigalodon-salt) uses the balance shown to raid members after spending on light.
- ✅ The five pages of the Eternal Gardens Sanctuary count towards Exploration when read and unlock the bound manuscript.
- ✅ Prospecting for loot and group details includes the Chance from gear and temporary bonuses shown on the sheet.
- ✅ Rivet restores the printed amount of HP when a character ends a turn on the Hyperscampe’s blue glyph.
- ✅ [Skale’s training](docs/achievement-dialogue-validation.md#bizutage-and-skales-training) now awards recruit cards for Bizutage across the ten years.
- ✅ Dremoan can plant his Germ in a zombified summon from the opposing team.
- **Dofus rewards:** Volkaragnar and Silvosse now complete the final conversations for the Forgelave and Sylvestre achievements.
- ✅ [Skeunk’s Hideout](docs/achievement-dialogue-validation.md#skeunks-hideout) has the four brooches, the Kaliptus Dofus exchange and Diamantine’s spell.
- ✅ [Divine audiences](docs/achievement-dialogue-validation.md#divine-audiences) in Enutrosor, Srambad, Xélorium, Ecaflipus and Osavora, with the three gifts and the titles.

Full workings in **`docs/achievements.md`**.

### 📅 Almanax

- ✅ **376 days**, each with its saint, offering quest and bonuses
- ✅ Ontoral Zo hands over the day's offering once a day
- ✅ The temple follows the seasons: the sanctuary's door opens on the hall of today's season, its door on
  the room of today's month, and the other seasons' rooms lie asleep
- ✅ Every day its saint, alone in the room of its month
- ✅ The day's bonuses, for everybody: fights, dungeons, the Koliseo, quests, jobs, crafting, breeding,
  tax collectors, pets, the Dreams and more
- ✅ «El año del dragón»: every offering gives a page of the calendar, and Ontoral Zo trades 365 of them
  for the Dolmanax

### 🏰 Dungeons
<img width="2550" height="1498" alt="image" src="https://github.com/user-attachments/assets/f79f7881-c68e-45b5-ae29-b4aaba928a1d" />
<img width="2560" height="1510" alt="image" src="https://github.com/user-attachments/assets/3c73a696-1de3-46ae-bea6-149bc06009fb" />
<img width="2560" height="1508" alt="image" src="https://github.com/user-attachments/assets/7b481a47-2fea-43da-a8a0-5b2692030473" />
<img width="2560" height="1510" alt="image" src="https://github.com/user-attachments/assets/a6347069-3d31-45bc-b40f-f4d942674e48" />

**187 dungeons**, with their **763 rooms**, their key and their boss.

- ✅ Hand over the key to the guardian, fight room after room, beat the boss and come out
- ✅ Leave a dungeon, or the haven bag, from the map panel
- ✅ The monster side grows with each player in the fight, up to eight
- ✅ Dungeon challenges and their achievements
- ✅ Played through in the client, room by room and boss mechanics included: **148/187 (79%)**

Full workings in **`docs/dungeons.md`**.

### 🌙 Infinite Dreams

Entered from the Plano Astral's well: a dream of 26 rooms in depth, walked band by band.
<img width="2560" height="1504" alt="image" src="https://github.com/user-attachments/assets/f33f6c10-6889-41f6-8a25-cc17068b7191" />
<img width="2560" height="1500" alt="image" src="https://github.com/user-attachments/assets/3bd5a03b-10e0-4dad-8227-627a5f2abf7d" />
<img width="2560" height="1506" alt="image" src="https://github.com/user-attachments/assets/65ae17bf-b8cc-4b3c-a811-3258e7c9bfd4" />
<img width="2560" height="1502" alt="image" src="https://github.com/user-attachments/assets/27bdff8a-abac-49da-8e6b-1dc2c72b6095" />
<img width="2560" height="1496" alt="image" src="https://github.com/user-attachments/assets/002bdcb9-da34-44ff-95c3-b2f84e578c6b" />
<img width="2560" height="1506" alt="image" src="https://github.com/user-attachments/assets/7b2732db-be45-44a2-b405-282091d35f4a" />

- ✅ Ten difficulties in three families (Sueño, Paradoja, Pesadilla), five bands and the **Fin du rêve** in waves
- ✅ Fountains, dream favours, dream spells, rewards, loot and dreamer levels
- ✅ Goblins, astral storms, Draconiros arenas and the Dream Market
- ✅ Dreams in a group, dream codes and training mode; a dream survives a disconnection or a restart
- ✅ The trials (FONSOCAC, REVERSED, NILEZAFF, SINJSONJ…), each with its achievement

Full list in **`docs/dreams.md`**.

### 🪙 Jondo Coin

A currency of this server's own.
<img width="1676" height="1102" alt="image" src="https://github.com/user-attachments/assets/aee2eb3f-b2a3-4c35-a35c-fafe69669355" />

- ✅ Drops from every monster: one coin per 25 monster levels, up to 9 per monster
- ✅ Its own description in the five client languages
- ✅ Vendors that charge in coins, appearance shops among them

See `docs/jondo-coin.md`.

---

## ⚔️ One engine, nine rulebooks

One fight engine serves nine kinds of fight: against monsters, duels, the Koliseo, training,
aggressions, tax collectors, prisms, dreams and the Gigalodon's escape. The four most common:

| | Against monsters | Duel | Koliseo | Training |
|---|:---:|:---:|:---:|:---:|
| Challenges offered | yes | no | no | no |
| Placement clock | 45.0 s | — | 59.2 s | 45.0 s |
| Monster loot and experience | yes | no | no | no |
| Koliseo payout | no | no | yes | no |
| Clears the group on a win | yes | no | no | no |
| A defeat costs energy, half the life and the way home | yes | no | no | no |

### 🐉 PvM combat
<img width="2560" height="1510" alt="image" src="https://github.com/user-attachments/assets/d5fdf2d1-0244-4529-b2b9-06cf3dcdc1e5" />

- ✅ Tactical arenas, placement phase and cell swapping
- ✅ Swapping places with an ally during the placement: he is asked and accepts or refuses
- ✅ Line of sight, turns with their timer (40 s, 90 s in a dream, ten minutes in the guided tutorial's first fight), AP and MP; unused turn time partly kept
- ✅ Movement, tackle and escape
- ✅ Loot, victory and defeat screens, experience over **1,889 levels**, group respawn
- ✅ End-of-fight statistics
- ✅ Monsters and bosses run their own spells' mechanics — see **`docs/bosses.md`**
- ✅ Monster AI that plans its turn
- ✅ Weapon strikes, with their slash
- ✅ Push and collision damage; along a diagonal a push goes half its cells, rounded up, as in the real game
- ✅ Joining someone else's fight; party fights and their options
- ✅ Cells marked for your side
- ✅ The Forgelance's spells drawn as in the real game, and its Immortal Lance's states
- ✅ Watching a fight: the map's list of fights, or a friend's, guild mate's or alliance mate's from
  their lists; the fight's sides can close it to spectators
- ✅ A won fight is shared among the players
- ✅ Experience as the monster group's tooltip counts it: group bonus, levels, wisdom and the 5 % bonus
- ✅ The monster group's tooltip also lists the achievements beating it can still earn (the boss's
  challenges too) and what it drops, each item with its chance at your prospecting (JondoFix)
- ✅ Limit on earned experience, from the characteristics panel
- ✅ As in Dofus 3, mounts gain experience by breeding and guilds by their weekly activity
- ✅ Losing costs energy and half the life, and sends you back to the zaap; no ghosts or phoenixes,
  as in Dofus 3 (tombs only in conquests)

### 🤺 Duels
<img width="2560" height="1506" alt="image" src="https://github.com/user-attachments/assets/286367e0-6342-4aef-b07b-52d3bdbdf9d4" />
<img width="2560" height="1502" alt="image" src="https://github.com/user-attachments/assets/c1f3f058-81ea-4189-8f4b-312e3209f63a" />

Player against player, on the map, by challenging somebody standing there.

- ✅ Offer, accept and refuse
- ✅ Both fighters with their own look, level, characteristics and equipment
- ✅ Victory and defeat screens, and both sides back on the map
- ✅ Nothing is won and nothing is lost

### 🏟️ Koliseo
<img width="2560" height="1504" alt="image" src="https://github.com/user-attachments/assets/2b19a035-4124-41d6-9c43-0c6881f69e40" />
<img width="2560" height="1498" alt="image" src="https://github.com/user-attachments/assets/417c9bf9-c895-4a7a-8de3-ef394ce5392c" />
<img width="2560" height="1498" alt="image" src="https://github.com/user-attachments/assets/0a3bc3d6-ce61-4729-aa23-958a024c07fb" />
<img width="2560" height="1496" alt="image" src="https://github.com/user-attachments/assets/dfb0aeb1-b507-48b0-8e05-286c3fa1945e" />

Ranked PvP through a queue. Open the window, pick a format, get matched, fight, get paid.

- ✅ 1v1, 2v2, 3v3 and a fourth card, **1v1 against a JondoBot**
- ✅ **JondoBots**: a random class at level 200, dressed in an epic set and riding a mount, played by
  the server's tactics
<img width="2560" height="1506" alt="image" src="https://github.com/user-attachments/assets/7506287d-71b4-40a6-ad76-d4e67625aeac" />
<img width="2560" height="1500" alt="image" src="https://github.com/user-attachments/assets/53350da7-e8e9-42b3-85a2-cc8c473a4310" />
<img width="2560" height="1512" alt="image" src="https://github.com/user-attachments/assets/f468a367-7a7e-485b-a552-2ee143b0f05a" />
<img width="2560" height="1500" alt="image" src="https://github.com/user-attachments/assets/71b362a6-6893-4652-ad38-e4073343ddb1" />

- ✅ A JondoBot plans its whole turn, trying sequences of casts on a copy of the fight, and plays its
  class: the Xelor's telefrags, the Pandawa's drink and throws, the Masqueraider's masks, the Sadida's dolls,
  the Rogue's bombs and walls, the Foggernaut's turrets, the Eliotrope's portals, and the rest of the
  classes' states
- ✅ Giving up a fight against JondoBots
- ✅ Giving up a fight of people: leave alone, or vote with your team to surrender
- ✅ Matchmaking by rating, with levels kept apart and parties kept together
- ✅ Leaving the queue
- ✅ The winner is paid — kamas, Kolichas, Vitorichas and experience
- ✅ Fights on the Koliseo's own arenas
- ✅ The ladder: hidden rating, the client's **26 leagues**, placement fights, seasons
- 🟡 The payout is fixed amounts, not the game's formula
- 🟡 The rating curve and the season length are this server's own
- ✅ The *match found* popup with accept and refuse, and the sanction for letting it run out
- ✅ The ranking lists, per mode, class and level band, in the ladders window

### 🛡️ Cities' war

Bonta against Brakmar, wherever the map allows it.

- ✅ **Aggressions**: with your wings out, *Attack* a winged player of the other city on any map that
  allows it — not in Astrub, its fields or the cities' streets
- ✅ **Honour and ten grades**, up to 20,000 honour; the alignment tab shows your grade and its bar
- ✅ Winning pays honour by how even the fight was: beating someone stronger, or more of them, is
  worth more, up to 300; the losers lose six tenths of it
- ✅ Beating the same player again within the hour pays nothing
- ✅ **Dishonour**: attackers who beat someone under half their level get dishonour instead of honour;
  each even win washes a point of it away, and while you have any you cannot hunt heads
- ✅ The results screen shows the honour won or lost on the grade's bar
- ✅ JondoBots go to war: three of every five swear to a city, and from level 20 they wear their wings
  on the Cania Plains beside Astrub, look for the enemy and attack someone their size

### 🪓 Head hunters

With the [Headhunters server package](docs/server-mod-migration.md#headhunters) active, players can hunt a player of the other city for a bounty. **F7**, or the *HEAD HUNTERS* button beside the honour bar in the alignment tab, opens its window.

- ✅ **Board**: the enemies within reach — winged, level 30 or more, from 20 levels below you to 50
  above — online first, each with its bounty and its hunters (three at most)
- ✅ **Hunt order**: from level 50, sworn, wings out and no dishonour; one at a time, for three days;
  giving it up costs ten minutes
- ✅ The hunt opens when both of you are in the world: 15 minutes, then the prey rests 30 before it
  can open again (both in the server's settings)
- ✅ While it is open, the hunter is told where the prey was seen every 45 seconds, with a map link,
  and a strip at the top of the screen counts down; the prey is warned and cannot fold their wings
- ✅ While it is open, the prey fights nobody but the hunter and cannot hide: no monsters, no duels,
  no Koliseo, no Merkasako, no dungeon, no house
- ✅ Beat your prey in an aggression: 3 to 13 **chapeuvepés**, by its grade, its kill streak and its
  level, and 50 honour
- ✅ The prey who beats their hunter gets a chapeuvepé and 50 honour, and the hunter waits an hour
- ✅ Chapeuvepés buy scrolls, Alicha and gems from Tomás Sacre in Bonta's militia and Ema Sacre in
  Brakmar's
- ✅ *My hunt*: grade, honour, dishonour, chapeuvepés, kills, survivals and streak
- ✅ JondoBots at war take orders too, and come after their prey

### ✨ Spell effect engine

One engine for all nineteen classes, driven entirely by the client's spell data. Of the **179 effects
the 836 class spells use, 116 have a branch in the engine and 63 are plain characteristics** — none
is missing. The table is [`docs/effect-coverage.txt`](docs/effect-coverage.txt).

- ✅ Effects, triggers and target masks read from each spell
- ✅ Area shapes, pushes and pulls, teleports, swaps, carry and throw, illusions
- ✅ Criticals, steals, erosion, damage and resistance percentages, healing, shields
- ✅ Buffs and states, cooldowns and cast limits, spell modifiers
- ✅ Sub-casts, glyphs, traps and runes, summons, bombs and their walls, portals, poisons
- ✅ Class passives and item attitudes
- ✅ AP and MP removal against dodge

### 🔬 Spell check-list

Every class spell resolves in the engine. *Seen working* counts the spells checked against the real
game; the list is generated by `tools/spell_checklist.py`.

**836/836** class spells seen working: the 44 of each of the 19 classes. The Beliade's 44 are checked
on client 3.8.2.5, where the class exists; her mechanic scenarios are still to come.

### 🎯 Combat challenges

- ✅ The preparation phase: two candidates, marked and validated
- ✅ **39 of the 43** general challenges watched live, *Hired Killer* among them (the other four are a breach's)
- ✅ The bonus folded into experience, kamas and drops
- ✅ Dungeon and anomaly challenges
- ✅ Dungeon bosses' special challenges, judged live by the client's own rules (kill order, summons, pushes,
  turns), with their achievements

---

## 🔑 Admin window (F10)

An administration panel inside the game. Press **F10** with an administrator's character in the
world and a window opens over the map, drawn with the client's own pieces. Press F10 again, or its
cross, to close it.

It started as [JimmyMtl's item window](https://github.com/Keka-Bron/JondoEmu/pull/49) and grew into
five tabs.

An administrator's characters also carry the spells Ankama keeps for its team — *Doom de Masas* and
the «[!] Sorts admins» set — and every attitude of the game.

<img width="2050" height="1426" alt="image" src="https://github.com/user-attachments/assets/e126bd4c-00ef-4266-ab2a-10c57cd872fa" />

- ✅ Needs an administrator account (see `docs/role.md`) and the game started from the Jondo launcher
- ✅ **Items**: search the catalogue, give with max or random stats, or gift one to an account
- ✅ **Character**: level, characteristics, kamas and mounts
- ✅ **Teleport**: find a place, go to a player or bring one
- ✅ **Spawn**: NPCs and monster groups on your cell, and removing them from the map
- ✅ **Jail**: ten minutes in the GM prison, with early release from the list
- ✅ Right-click a character for the client's own admin menu; **F11** for the staff console
- ✅ Every button is a request to the server's control API, checked against the account's role

<img width="2560" height="1498" alt="image" src="https://github.com/user-attachments/assets/1b35bc2b-56b6-41ce-af52-6f43f79cc6d5" />

Full workings in **`docs/admin-window.md`** and **`docs/live-character-admin.md`**.

---

## 🛠️ Jondo Studio
<img width="2560" height="1508" alt="image" src="https://github.com/user-attachments/assets/14ee4541-d473-4bd1-81dd-617d03c8ba82" />
<img width="2558" height="1502" alt="image" src="https://github.com/user-attachments/assets/21917c8d-4e7a-43a1-a7bc-73dddee31137" />
<img width="2558" height="1496" alt="image" src="https://github.com/user-attachments/assets/39afe77a-c451-43a2-a67b-8ab5e6abe4c4" />
<img width="2558" height="1508" alt="image" src="https://github.com/user-attachments/assets/c139b38c-232d-4a58-9f45-572e643ccd93" />

> ⚠️ **Very early.** The Studio changes often. Keep a copy of `content/` before a long session. Nothing
> in it can damage `world.db` or a running server.

The world editor: a third executable that needs neither the launcher nor the server running. Built
with **Avalonia**, so it runs on Windows, macOS and Linux.

The client holds every item, spell and monster, but not what the real server decided: which reply in
a dialogue leads to which line, where an NPC stands, which passage leads where. Those are authored in
`content/`, as versioned JSON, so every change is a reviewable diff.

- ✅ **Overview**, **Traffic** (the live client-server conversation) and **Packets**
- ✅ **NPCs**, **Dialogues** and **Monsters**
- ✅ **Spells** — every spell with its effects and its reach drawn on the map
- ✅ **Quests** — every quest with its steps and objectives (read-only)
- ✅ **Dungeons** — catalogue and authored dungeon exits
- ✅ **Passages** — link existing interactive elements both ways, or one way to a selected destination cell
- ✅ **Map events** — edit supported map gates
- ✅ **Map cells** — paint the walkable, line-of-sight and combat layers
- ✅ Spanish, English and French
- 🚧 NPC actions, editing spells, shops, loot tables and quests

Details: [Dungeon Studio](docs/dungeon-studio.md), [map events](docs/map-events.md).

Architecture notes and history in **`docs/world-editor.md`**.

---

## 🧪 Tests

All four xUnit suites target portable .NET 10 and run in CI on Linux and Windows.
`Jondo.Unity.Tests` contains the general tests grouped by domain, including headless
Avalonia rendering. The focused suites cover the connection and game protocol codecs and
the server's transport and window.

```bash
dotnet test Jondo.Unity.Tests
dotnet test Jondo.Unity.Protocol.Connection.Tests
dotnet test Jondo.Unity.Protocol.Game.Tests
dotnet test Jondo.Unity.Server.Tests
```

**Publishing the server runs them first and fails if any is red.** The escape hatch is
`-p:SkipTests=true`; the Linux `run.sh` script uses it for normal development launches.

For database-backed general tests, extract `datos/world.zip` into `bases/` first,
as both CI platforms do. Those tests use writable database fixtures. Cases requiring
optional installed-client assets still return early when those assets are absent.

The server also checks its shipped data at startup and refuses to boot when it is inconsistent.

---

## 🔎 Surviving the next patch

Every protobuf message in Dofus 3 is named with three random letters, and on some patches Ankama
reshuffles them. **`protocolbuilder`** is the command line for that; **`Jondo Desofuscador.exe`** is
the same engine behind one window. The `Op` layer is one generated file, `Jondo.Unity.Protocol/Op.cs`,
so applying a mapping never means editing the emulator by hand.

```bash
protocolbuilder proto    <client dll> [out.proto]      the client's own message shapes
protocolbuilder mapear   <old client> <new client>     who is who between two versions
protocolbuilder capa     <client> <anchors> . --aplicar  regenerate Op.cs and migrate call sites
protocolbuilder bajar    3.6.4.3 3.6.10.10 clientes    fetch old clients from the CDN
protocolbuilder cadena   clientes                      measure each patch on its own
```

Full write-up in `docs/deobfuscation.md`.

---

## 🧱 Source layout

The three executables:
* **`Jondo.Unity.Server`** → `Jondo Server.exe` — network, handlers, managers, database and the server window
* **`Jondo.Unity.Launcher`** → `Jondo Emulator Launcher.exe` — the player's window, in Avalonia
* **`Jondo.Unity.Studio`** → `Jondo Studio.exe` — the world editor, in Avalonia

Shared:
* **`Jondo.Unity.Contract`** — paths, settings and the shared palette
* **`Jondo.Unity.Core`** — the file lookup: `datos/`, then `bases/`, then the root
* **`Jondo.Unity.Protocol`** — message definitions and the generated `Op` layer
* **`Jondo.Unity.Protocol.Connection`**, **`Jondo.Unity.Protocol.Game`** (and their `.Wire`) — the connection and game message codecs
* **`Jondo.Unity.World`** — world and fight logic, buffs, areas, geometry and criteria
* **`Jondo.Dofus2.Protocol`**, **`Jondo.Dofus2.Data`** — the messages and the data files of the Flash client, for Dofus 2.07
* **`Jondo.Wakfu.Protocol`**, **`Jondo.Wakfu.Server`** — the messages, the world and the fights of Wakfu
* **`Jondo.Unity.Sprites`** — draws characters and NPCs out of the client's own bones and skins
* **`Jondo.Unity.Cytrus`** — reads Ankama's Cytrus manifests for the texture packs
* **`Jondo.Unity.Tests`** and the other `*.Tests` suites — the xUnit tests, and the gate on publishing
* **`Jondo.Unity.Mcp`** — the MCP server that plays the emulator through the real client, for testing

The protocol toolchain, which the emulator does not depend on:
* **`Jondo.Unity.Reversing`**, **`Jondo.Unity.ProtocolGenerator`**, **`Jondo.Unity.ProtocolBuilder`** → `protocolbuilder`, **`Jondo.Unity.Deobfuscator`** → `Jondo Desofuscador.exe`

Client integration and optional packages:

* **`JondoFix`** — core MelonLoader client integration.
* **`Headhunters`** and **`Headhunters.Server`** — optional head hunters client and server code.
* **`Heroes`** and **`Heroes.Server`** — optional hero mode client and server code.
* **`Playerbots.Server`** — optional persistent population, quests, economy and dungeon recruitment; [configuration and limits](docs/playerbots.md).

Documentation index in `docs/README.md`.

---

## 💾 Database and persistence

Three **SQLite** databases in `bases/`, and one folder of text:

* **`world.db`** — characters, inventories, positions, guilds, alliances, houses and every other saved
  state. Distributed compressed as `datos/world.zip` and extracted on first run.
* **`auth.db`** — accounts and sessions, created on first run.
* **`paquetes.db`** — packets the server does not yet answer. It can be deleted.
* **`content/`** — the authored layer, in versioned JSON. See [Jondo Studio](#%EF%B8%8F-jondo-studio).

---

## 🤝 Community projects

Projects other people build on top of Jondo. They live in their own repositories, with their own authors and licences.

| Project | Author | What it is |
|:---|:---|:---|
| [Jondo.Unity.WebClient](https://github.com/leonardo-spy/Jondo.Unity.WebClient) | [leonardo-spy](https://github.com/leonardo-spy) | The Dofus 3 client running in the browser (Unity, WebGL), connecting to Jondo over WebSocket. |

Building something on Jondo? Open an issue or a pull request adding it to this table.

## ⚖️ Disclaimer

Jondo is a non-commercial community project for game preservation and research. The Jondo team does not run,
endorse or promote any private server, and in particular none that charges players or sells in-game advantages.
Anyone who hosts a server built from this code does so on their own and is solely responsible for it. Jondo is not
affiliated with or endorsed by Ankama; Dofus and its assets are property of Ankama Games.

Any use of Jondo, and of any server run with it, is entirely at the user's own risk and responsibility. The software
is provided "as is", without warranty of any kind (see [LICENSE](LICENSE)); its authors and contributors accept no
liability for how it is used, and no legal relationship of any kind with its users or with third parties arises
from its use.
