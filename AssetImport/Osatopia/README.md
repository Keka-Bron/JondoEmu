# Osatopia VII and VIII

These tools rebuild two isolated versions of the Temporis VII and VIII quests from archives you supply. This folder contains no data archives, graphics, character databases or executables. The two seasons are separate configurations; always work on a copy.

The ten quests are not a complete season. The team of six Altérés is chosen from the bag and the spells. The historical collection window, the full list of species, the seasonal class spells and the League's second difficulty are not rebuilt.

## The temporary worlds

The server's settings have two independent switches in the World section, both off by default. They are also in the classic world's `config/server_settings.json`, next to its other properties:

```json
{
  "EnableTemporisVII": false,
  "EnableTemporisVIII": false
}
```

At its next start the server opens each edition switched on in a process of its own, without a window, with its own folder, accounts and characters. Closing the main server closes them. Switching an edition off keeps its saves. If one cannot start, the server's log says why and where the edition's own log is, and the classic world opens as usual. The editions follow the main server's network binding. The Dofus 2 and Wakfu modes stay on the classic server.

| World | Folder under the Jondo root | Game | Node | Chat | HAAPI | Zaap |
|---|---|---:|---:|---:|---:|---:|
| Classic | root | 5555 | 5556 | 6337 | 8888 | 15881 |
| Temporis VII | `temporis/vii` | 6555 | 6556 | 7337 | 9888 | 16881 |
| Temporis VIII | `temporis/viii` | 7555 | 7556 | 8337 | 10888 | 17881 |

### Installing an edition

1. On the server, prepare the edition's folder as an independent Jondo installation: copy the `.jondo-root` marker, the original `datos` and `content` folders and the modules you use. Start from a blank world database with no personal accounts or characters. Do not link the databases of two worlds, and do not copy `bases/accounts.path`: the server refuses the edition. The classic world keeps the original files.
2. Put the content generated for that edition (see [Preparing the two copies](#preparing-the-two-copies)) in that folder only, the catalogue as `catalogue.json` and the database made by `osatopia_stage.py` as `bases/world.db`. The season recorded in the database, the catalogue and the NPC that welcomes players have to match. For an older test database, import again from the blank source into another folder and keep the save.
3. Where the launcher runs, put the same `catalogue.json` in the same relative folder, with the prepared icons, Unity models and Flash pictures beside it as `icons`, `bones` and `frames`. The launcher learns the edition from the server's answer and gives those files to that one client. Keep them on your machine.
4. Restart the server.

An edition is a frozen copy: updating Jondo does not update its `content`, `datos` or database.

### Playing

- **On the machine that hosts it.** The launcher's settings list each edition that is up, after your saved servers. Select it and press *Connect to this server*. The client then talks to the edition's own ports, so the classic world stays open and other players can be in both. No remote profile, relay or port change is needed. If the main server is closed, the launcher starts it.
- **From another computer.** Add a remote server with the host's address and the edition's five ports from the table, or the published ones behind a port redirection.

Each edition has its own accounts: create one there, or use the administrator account every installation has (see the main README).

### After the tutorial

*Leave the tutorial* sends the character to the Dofusarium. In both editions the choice of the first Altéré is offered there again when the character missed it or left it halfway in the earlier rooms. The places are an adaptation to the Unity client's route. VII's deed and the Altérés stay tied to the same objectives in every room, and the NPCs leave the Dofusarium once the choice is made. Both editions have to be generated with this version of the scripts.

## Preparing the two copies

Run everything from this folder with Python 3.12, replacing the arguments in capitals with your own paths. The first archive is from August 2023 (`9217317b`), the second from version 2.69.3.9 (`086f8d63`). `CLIENT` contains `Dofus_Data`. `WORLD_DB` is a Jondo game database without an Osatopia import. `BREED_LOOKS` is that revision's `datos/breed_looks.json`. The output paths must not exist yet.

```text
python -B osatopia_vii.py ZIP_9217317b vii.json --breed-looks BREED_LOOKS
python -B osatopia_vii_preview.py CLEAN_REPO vii.json content-vii
python -B osatopia_stage.py WORLD_DB vii.json world-vii.db
python -B osatopia_deck.py ZIP_086f8d63 viii.json --breed-looks BREED_LOOKS
python -B osatopia_content.py CLEAN_REPO viii.json content-viii
python -B osatopia_stage.py WORLD_DB viii.json world-viii.db
```

Generate the content from Jondo's original files, before installing any generated JSON. The `--test-incarnam` option of `osatopia_stage.py` is only for VIII's deterministic test fights: it adds three prepared groups.

### Checking the result

```text
python -B test_osatopia_sizes.py -v
python -B test_osatopia_overlays.py -v
python -B verify_osatopia.py JONDO_REPO ZIP_9217317b ZIP_086f8d63 WORLD_DB CLIENT
```

The check copies the repository's data to a temporary folder, rebuilds both catalogues and both databases, checks the spell links and compares the fourteen generated content files with the expected hashes. It does not start the game. The fourteen files must match one verified version together; a partial mix fails. Two are known: Jondo's base data, and the one with the restored achievements, dialogues and Skeunk rooms, for which `overlays-restorations.json` replaces five of the hashes. If the classic world's data changes, compare each season with the world it starts from before accepting a new reference.

To check two games already played, use consistent offline saves, with SQLite's journal files beside each database if there are any:

```text
python -B test_osatopia_saves.py
python -B verify_quest_saves.py JONDO_REPO VII_WORLD_DB VIII_WORLD_DB
```

It opens the databases read-only, checks their edition and compares the quests with the 3.6 catalogue and the published result. In VIII a single character must have finished the nine quests; duplicates and quests in progress do not count. It prints no account or character id. It proves neither how the fights went, nor the playing conditions, nor the results of other categories.

## Models

The scripts read the six packages you supply, under their 40-character names, and the Windows manifests `6.0_2.69.3.9.manifest` and `6.0_3.3.20.19.manifest`. They need Python 3.12, PowerShell, Java and JPEXS Free Flash Decompiler, and a new output folder. Neither the originals nor the pictures produced belong in this repository.

```powershell
python -B osatopia_models.py MANIFESTS PACKAGES OUTPUT
python -B prepare_clips.py OUTPUT
./render_clips.ps1 OUTPUT FFDEC_JAR
python -B verify_models.py OUTPUT
python -B check_icons.py CLIENT CATALOGUE_VII CATALOGUE_VIII icon-check.json
```

Install the output's `3.3.20.19` folder as `bones` (four SHA-256 hashes are allowed, and the client's own references come first) and its `render` folder as `frames`. The pictures are transparent, 512 × 512 pixels, 25 a second, and follow the actors on the map and in fights. The client first tries to resolve the references it lacks and may log a key error before the animation shows. Portraits and bar icons are not drawn this way. The name check of the binary icon catalogues is indicative: it proves neither that they load nor the reassigned numbers.

This is for the 3.6.10.11 client. The mod built for 3.8.2.5 leaves the editions out.

## Icons of version 2.69.3.9

Use the folder of the Windows manifest `6.0_2.69.3.9.manifest` and the eight packages, under their original names. The output must be a new folder whose parent exists.

```text
python -B osatopia_icons.py MANIFESTS PACKAGES ICONS_OUTPUT vii.json viii.json
```

The script checks the blocks, the twelve D2P archives and the structure of the PNG files. It writes `controle-8.json`, the twelve archives and, for each season, a folder of pictures with an `icons.json` index: install `ICONS_OUTPUT/vii` or `ICONS_OUTPUT/viii` as that edition's `icons`. The client checks the SHA-256 of the index and then of each picture it asks for. Use trusted files only. Without the folder, this loading is off.

VIII has 402 different files, eight of them alteration pictures; VII has 16. For VII the archives lack four portraits, the picture of item 223072 and the Caraboom spell 10629: the client shows the summoning symbol of the same Altéré, as it does for VIII's Altéré items without an icon in the data. These substitutions change no spell, cost or picture of other characters.

## Encounters in Incarnam

In VIII only, the ordinary groups of Incarnam are drawn when the world is created and when groups are renewed. In the seven subareas of monster 7557, any place of an ordinary species of the area can take this model. The server reads the usual numbers from `Subareas`, keeps the size of the groups, leaves the `MapMobs` rows alone and maps 20663 to 444 for the Fields. One more species among the usual N gives a probability of 1/(N+1) for each place. That is a Jondo convention: the historical rate is not known. The capture at the end of a fight is another draw, 50 % without bonus.

To check it, use a world created **without** `--test-incarnam`, with its catalogue and models. Look for the encounters before a fight on the Road of Souls, the Lake, the Forest, the Fields, the Pastures, the Cemetery and the Mine. After a victory, compare the id of the beaten group with those of the map; the group that replaces it may have only ordinary species. As a negative check, repeat it in VII or without a catalogue.

## Treats and exchanges in Osatopia 2

VIII's catalogue has the seven treats and their icons, and the generated trades go in `npcs/barters.json`. Replace the catalogue, the icons and the C# side together, and run `verify_osatopia.py` first: it also checks the percentages by which the four elemental damage bonuses, dodge, lock and the resistances are passed on, for every playable rank of both seasons.

In the Ephemeral Dimension, [Sophrie Louth](https://www.dofuspourlesnoobs.com/l-opportunite-d-un-jour.html) asks five Osatons for a 24-hour alteration. The server reads the environment variable `JONDO_OSATOPIA_CALENDAR`, as `YYYY-MM-DD=id` with commas between days. The day changes at 7:00, server time. The operator chooses the dates, because the complete historical rotation has not been found. Without a valid entry for the day, the exchange is refused before anything is taken.

| Id | Bonus on the sheet and in the loot | Condition in the 2.69 archive |
|---|---|---|
| 29 | +125 prospecting | None |
| 30 | +150 prospecting | Outside dungeons (`Mt=0`) |
| 31 | +200 prospecting | In dungeons (`Mt=1`) |

[Gamosaurus](https://www.gamosaurus.com/jeux/dofus/dofus-temporis-8-bonus-journalier-ou-aller-aujourdhui-osatopia-2) also restricts bonus 29 to outside dungeons. The archive's name, description and condition field say so only for 30, and the implementation follows the client's data. The effect is kept when changing area, even while its bonus is inactive. The calendar's other rewards are still to be documented.

The trades cover Incarnam's seven species, normal and Kroma. Joëlle's cell on Sophrie's map is an estimate.

## Building and testing

Build with the .NET 10 SDK from the Jondo repository. For the mod, set `DOFUS_CLIENT_DIR` to a copy of the client with MelonLoader; `SkipModDeploy` keeps it from replacing the mod of an existing installation.

```text
dotnet build Jondo.Unity.Server -m:1
dotnet build JondoFix -m:1 -p:SkipModDeploy=true
dotnet test Jondo.Unity.Tests -m:1 -p:SkipModDeploy=true --filter "FullyQualifiedName~Temporis"
```

`TemporisArrivalTests` uses VIII's five objectives when they are installed and, in the classic world, the same conditions made in memory. Run `TemporisTreatTests` a second time, in a new process, with `JONDO_OSATOPIA_CATALOGUE` set to the absolute path of `viii.json`: that pass checks how the seven treats are read at start. The tutorial, the fights and the mod need a real client.

To try the mod by hand, the variables the launcher sets for an edition's client are `JONDO_OSATOPIA_CATALOGUE`, `JONDO_OSATOPIA_ICONS`, `JONDO_OSATOPIA_BONES` and `JONDO_OSATOPIA_FRAMES`, with absolute paths, for that process only and before it starts, and `JONDO_CLIENT_PORT_OFFSET` (1000 or 2000). The launcher clears them all for a classic launch. `JONDO_OSATOPIA_TRACE=1` logs the model and the animation asked for, and the icons as `[Osatopia] Icon load`.
