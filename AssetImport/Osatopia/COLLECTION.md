# Osatopia VII collection on 3.6

Run these commands from the repository root with a local Datafus 9217317b archive
and a clean 3.6 world. Use a separate world for VIII. The two seasons reuse IDs.
The tools do not fetch archives. Keep generated data and media outside Git.

```sh
python -B AssetImport/Osatopia/verify_vii_collection.py VII.zip world.db --missing temporis_missing.json
python -B AssetImport/Osatopia/osatopia_vii.py VII.zip vii.json --breed-looks datos/breed_looks.json --collection
python -B AssetImport/Osatopia/osatopia_stage.py world.db vii.json seven.db
python -B AssetImport/Osatopia/osatopia_vii_preview.py . vii.json seven-content
```

The audit file is optional. The verifier stages in memory. The other commands
create a catalogue, a new database and content overlays. Use all three together
in the VII test world. Without --collection the importer keeps the four starters.
Regenerate the icon catalogue with the expanded VII file before starting the client.

The 151 named items cover 115 wild species, 30 certificate evolutions, five
Tempoton rewards and Miaou. The unnamed item 27382 is excluded. The 21 wild
templates use 224 weighted outcomes. The 59 Bestiology recipes include the
30 certificates. Use .alteres to inspect the team. Six slots can be saved and
two summons can be active together.

## Scope and evidence

The [2022 species guide](https://www.gamosaurus.com/jeux/dofus/dofus-temporis-7-obtention-des-alteres-ou-les-trouver-et-zones)
and [Miaou guide](https://www.millenium.org/guide/392479.html) describe VII.
[Osatopia 2](https://www.dofuspourlesnoobs.com/temporis-osatopia2.html) pertains to VIII.
The archived tables supply the IDs, weights, recipes and spell levels.

The historical carriage interaction is absent on 3.6. Entering Astrub [0,-18]
with all 150 other items in the bag awards Miaou once. This checks current
inventory. A previously owned form that has since been consumed must be obtained
again. The original interface, all original
artwork are outside this collection import.

A prepared character with seeded items, Tempotons and boosted stats fought a
forced wild encounter in an isolated client. Checks included a capture, one
certificate, five milestones, six saved slots after reconnect, two controlled
summons, a repeated map visit, Miaou movement and a finishing hit by Nwarzo.
These checks do not cover every spell or a fresh progression through the season.

## Local VII graphics

Put the two 2.64.7.22 D2P packages in a local directory named packages,
using the SHA-1 filenames listed in osatopia_vii_models.py. Use a separate
working folder from the 2.69 conversion. From AssetImport/Osatopia run

```powershell
python -B osatopia_vii_models.py packages seven-art
python -B prepare_clips.py seven-art --vii
./render_clips.ps1 -Models seven-art -FFDec path/to/ffdec.jar
python -B verify_models.py seven-art --vii
```

Combine the six numbered directories under seven-art/render with the existing
render directory (including 6912). Set JONDO_OSATOPIA_FRAMES to this combined
directory for the client. The importer validates both packs before extraction.
The renderer uses the local clip definitions and omits the original script tags.

Chacharmant and Moulouche use models 6915 and 6916. The four other models
belong to optional Brutal appearances. Regenerate the full VII catalogue and
world together. In a VII world, use the matching appearance item outside combat.
The reverse item in the bag selects the alternate summon on subsequent casts.
Use that item to switch back. This emulates the appearance using the reversible
inventory exchange. It does not implement a separate cosmetic entitlement or
distribute the items to characters. The original source was a rare bundle in the
[Twitch drop campaign](https://www.millenium.org/news/392286.html).

| Base | Enable | Restore | Brutal model |
| --- | --- | --- | --- |
| Manchic | 27058 | 27161 | 6934 |
| Vautouragan | 27162 | 27163 | 6935 |
| Bastortue | 27164 | 27165 | 6932 |
| Balafrousse | 27166 | 27167 | 6933 |

## Trainer spells and the Mobédex

For either season, extend the full catalogue **before** generating the database,
content overlays and icons. Use the same archive that produced the catalogue.

```sh
python -B osatopia_trainers.py VII.zip vii.json seven-with-classes.json
python -B osatopia_trainers.py VIII.zip viii.json eight-with-classes.json
```

The optional extension reads CustomModeBreedSpells, Modsters and the referenced
spell levels. An equipped team adds the active spells of the character's class
and replaces the opening passive. The server checks class and minimum level
again when casting. VII includes 77 class entries across 18 classes. VIII
includes 105 across 19. The existing effect engine executes the spell data.
Individual class mechanics and all trigger chains have not been exhaustively
validated.

F8 opens a native Unity collection window on an extended client. It shows the
bag, missing forms, Kromas where applicable, spell names and a six-place team.
Select a portrait, use Ajouter or select a team member to remove it, then use
Enregistrer. The launcher must supply the normal authenticated game session.
The Unity window adapts the 2.69.3.9 Grimoire layout from the locally supplied
collectionTab.xml and forgettableModstersUi.xml. It uses a left detail panel,
seven columns of portraits, search by name or number, a normal/Kroma switch,
achievement counts, habitat names and a team strip. The optional albums supply portraits. Paging replaces Flash scrolling. The counts reflect the
current bag. The interface does not run ActionScript or import Flash themes.
Saved team presets, map navigation and sharing remain outside this change.
Keep the UI archive, artwork and generated catalogues local.

## Daily rewards in VIII

In the VIII world's config/server_settings.json set
`"OsatopiaDailyRotation": [29, 49, 45, 40, 35, 32, 38, 30, 33, 39, 31, 34, 41, 46, 42, 36, 37, 43, 44, 47, 48]` and restart. An empty
array leaves the existing explicit schedule in control. The example is a
custom cycle anchored on 26 September 2023 using the server quest day (07:00).
A dated JONDO_OSATOPIA_CALENDAR entry overrides that date, even if disabled.
Rebuild the VIII alteration overlay before using XP days. An absent or invalid
definition prevents charging the player.

| Area | Prospecting | Combat experience |
| --- | --- | --- |
| Any | 29 (+125) | 32 (×1.50) |
| Outside dungeons | 30 (+150) | 33 (×1.75) |
| Dungeons | 31 (+200) | 34 (×2.00) |

The [daily quest](https://www.dofuspourlesnoobs.com/l-opportunite-d-un-jour.html)
costs five Osatons for a 24-hour effect. [Bonus list](https://www.gamosaurus.com/jeux/dofus/dofus-temporis-8-bonus-journalier-ou-aller-aujourdhui-osatopia-2)
and [class guide](https://www.gamosaurus.com/jeux/dofus/dofus-tous-les-passifs-actifs-des-classes-temporis-8-osatopia-2).
The archive supplies the area criteria and multipliers. The published sources
do not establish the historical sequence. The example above is a custom cycle.

| Day ID | Effect |
| --- | --- |
| 45, 46 | +50% or +25% job XP on gathering and crafting |
| 38, 39, 40, 41, 42 | One personal roll per eligible victory for a treat at 5%, 5%, 10%, 5% or 5% respectively |
| 37 | 5% for one box containing one bound dimensional Ankre, equally likely across three dimensions |
| 43 | 10% for one 1,000-kama purse (8815) |
| 44 | 5% for one artisan chest with a stack of 3 to 10 common crafting resources |
| 47 | 25% for one bestiologist chest with one mutagen (65/25/10 by tier) |
| 48 | 5% for one gatherer chest with one of five low-tier Rékloot boxes |

The last five rows use the documented chances. **Their contents and the
purse amount are estimates for this emulator.** The original item descriptions
identify the professions. The two chests 27100 and 27094 both point to group
235, so the fallback uses the chest template as its key. Edit
`content/quests/osatopia_boxes.json` in the VIII profile and restart to tune
quantities and weights. Native groups take priority. Remove the five day IDs
from the rotation for a schedule without these estimates. Missing rewards
prevent the charge. The cycle only applies to VIII.

## Optional VIII Mobédex illustrations

Use the local 2.69.3.9 client files. Copy the 150 SWFs numbered 7406–7555
from `content/gfx/modsters` and the three PNGs numbered 78, 82 and 203 from
`content/gfx/achievements` into one private input directory. Use JPEXS 26.6.0.

```sh
python -B AssetImport/Osatopia/osatopia_album.py INPUT ffdec.jar VIII_ICONS
```

The importer checks the inputs, places the Normal and Chroma symbols on
separate stages and exports 300 unique 120 × 120 portraits without running
ActionScript. It writes `album.json` and `album/` beside `icons.json`.
The client checks the index and individual image hashes. An absent album
keeps the existing spell icons. VII uses its own album or spell icons. The visible
VIII achievements use 203 and 78. The hidden achievement icon 82 stays
in the archive. Keep all generated images and both indexes outside Git.

In a test world, press F8, switch the first entry to Kroma, then browse all six
pages in each filter. Page six should select number 141. Returning one page
should select number 113. VII should have no Kroma controls.

## VIII Tempofus and daily exchanges

After generating the VIII trainers, run the following command before staging a
fresh database. Use the same resulting file on the client and the server.

```sh
python -B AssetImport/Osatopia/osatopia_tempofus.py eight-with-classes.json VIII.zip eight-full.json
```

The optional extension adds 25 consumables. Each eligible boss has a roll
per wrapper, so the Legendary Crackler can give both Cacao and Cawwot.
The [season VIII guide](https://www.millenium.org/guide/407249.html)
reports a 0.3% base chance. The [boss list](https://www.gamosaurus.com/jeux/dofus/dofus-temporis-8-ou-obtenir-les-dofus-drop-et-quetes-osatopia-2)
attributes 0.6% to VII. The list also uses the [October 2023 video description](https://www.youtube.com/watch?v=u7GO0jMUH_w).
The server applies its regular prospecting, zone, challenge and rate modifiers.
Using a wrapper exchanges one copy for its character-bound Dofus in a transaction.

| ID | Behaviour on the extended VIII profile |
| --- | --- |
| 35 | Doubles the Tempofus base roll to 0.6%. Requires all 25 templates and targets. |
| 36 | Provides a Super Sablé Yé on a qualifying victory with neither biscuit in the bag. |
| 49 | Sophrie sells the Opportuniste diploma for 100 Osatons on the active day after claiming the alteration. Only one can be purchased and used. |

Day 36 uses the [replenishment rule documented in VII](https://www.millenium.org/news/391876.html).
The VIII activation itself qualifies the player because the historical
preregistration magnet is absent from 3.6. Day 49 uses the existing 3.6
diploma 27203 directly, skipping the old event voucher 29351 and its
cross-server transfer marker. Ownership is persisted in CharacterTitles.
The existing wardrobe may already display all titles on unrestricted servers.

## Optional VII illustrations

Place the 151 numbered SWFs from the private 2.64.7.22 modsters directory
in INPUT. Use JPEXS 26.6.0 and Node with @resvg/resvg-js 2.6.2 resolvable
by the importer. Keep dependencies outside Git.

```sh
python -B AssetImport/Osatopia/osatopia_album_vii.py INPUT ffdec.jar VII_ICONS
```

The script verifies the source set and the output index. Verify all six
pages in the client, including Miaou at position 151. Keep each season's
album in its own icons directory. The old spell icons remain the fallback.
