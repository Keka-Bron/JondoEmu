# November beta assets

The `3.8.1.2` protocol target pairs with the **3.8.1.2 beta** client. For
development, stage the data in a separate root so the beta has its own settings,
SQLite saves and logs. `beta-run.sh` looks for that root under
`host-artifacts/beta-data/3.8.1.2` by default.

## Stage and run

From a JondoEmu checkout with Python 3.11+ and the November client installed:

```sh
mkdir -p host-artifacts/beta-data
python3 -m venv host-artifacts/asset-venv
host-artifacts/asset-venv/bin/python -m pip install -r AssetImport/requirements.txt
client=/absolute/path/to/november-client
host-artifacts/asset-venv/bin/python AssetImport/import-beta.py --client "$client"

export JONDO_CLIENT_EXECUTABLE="$client/Dofus.x64"
Jondo.Unity.Server/beta-run.sh --headless
```

The importer checks the client version and build date, then uses UnityPy to
read the type trees embedded in `Content/Data` and `Content/Map/Data`. It checks
map coverage and stages the result only after SQLite validation. It refuses
to overwrite an existing root. To refresh
later, use `--output` to stage a new root and set `JONDO_EMULATOR_ROOT` to its
absolute path before running `beta-run.sh`. Both variants use the same ports;
stop the default server before starting the beta.

For Studio or a launcher built from source, set the same `JONDO_CLIENT_EXECUTABLE`
and `JONDO_EMULATOR_ROOT` so text, icons, portraits, and catalogues come from
the beta install and root. The renderer reads November's linked animation
assets and uses the staged body catalogue to select breed 21's rig. Build the
Linux launcher with `-p:JondoProtocolTarget=3.8.1.2` to validate the installed
`3.8.1.2` client.
Start the beta server before starting that launcher. The release installer still
installs the default client.

## Coverage

This refresh stages breed looks and characteristic costs, heads and bodies,
Spanish translations, and the client's map metadata, border destinations,
walkability, sight and team placements. The import excludes farm cells from
roleplay/fight walkability and haven-bag cells from fight walkability.

`AssetImport/catalogue.py` brings the rest of the client's own tables:

- in the world: items and their effects, recipes and skills, monsters, NPCs,
  every class's and monster's spells and ranks, subareas, effects and the
  dungeons the seed does not have;
- in `datos/`: item sets and types, weapon zones, alterations, drop groups,
  emotes, titles and ornaments, NPC lines, effect weights, spell states and
  pairs, achievements, quests and dungeons. They keep their file names;
- from client 3.8 on, also the Beliade's: `spell_halos.json` (each belaura with
  the spells cast on entering and leaving it and its shapes, smallest first) and
  `breed_lineages.json` (the six lineages, their dragon's look and colours,
  the experience each of their six levels starts at and the spell each level
  gives). A client without those tables gives `{}`, and so does the shipped file;
- in `datos/` too: the zaaps (`waypoints.json`), the fight challenges
  (`retos_3.6.10.10.json`, keeping the bonus percentages measured on the wire,
  which the client does not have) and the map references and choices of the
  travel items (`travel_3.6.10.11.json`). Those three keep the layout of the
  shipped file.

`catalogue.from_maps` makes what comes from the maps themselves:

- `interactive_elements.json`, every map's clickable elements. Client 3.8 has
  no `mapData`: an element is a `ClientInteractiveMapElement` (or `...Animated...`)
  reference with the id in `interactiveId`; a still one stands on the cell of
  the middleground entry that lists it (`november_assets.map_elements`, which
  also reads the 3.6 layout). A map the client does not have keeps its elements;
- `zaap_overrides.json`: a zaap of the client's table whose map has a single
  element, not drawn as a zaap, gets that element (La Source's 243140612);
- `mazmorras_colocacion.json`: the rooms of a dungeon the shipped
  `datos/dungeons.json` does not have are fought on the map four ids past the
  room, in its subarea, when that map flags red and blue cells (`twin4`);
- `interactive_teleports_worldgraph_client.json`, the teleport catalogue of the
  client's own world graph (`Assets/Content/World/world-graph.asset` in
  `aa/StandaloneWindows64/worldassets_assets_all.bundle`, read by
  `world_graph.py`) with each passage's criterion as the client writes it. The
  arrival cell is approximate, as in the 2.73 catalogue: the cell of the way
  back. A passage with no way back is left out; an element with several
  destinations comes switched off as `ambiguous`. A client without the bundle
  gets no such file.

Run against client 3.6.10.11, the same code gives back the shipped files. Some
fields have another name in 3.8 (an effect's `actionId`, a monster's
`reductionFire`): `RENAMED` at the top of the file gives them the one the server
reads, so nothing else has to know. How an item looks when worn is not in the
client: new equipment has no skin until it is seen on the official servers.

The staged SQLite seed starts from the shipped `datos/world.zip`. Authored
`content/`, existing map names/classifications, the rooms of known dungeons, old
routes with no new destination, and rows the client dropped are carried forward.
The asset report is `beta-assets.json` at the root.
