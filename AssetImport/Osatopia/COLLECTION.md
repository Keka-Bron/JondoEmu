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
achievement counts, habitat names and a team strip. The portraits are the
supplied spell icons. Paging replaces Flash scrolling. The counts reflect the
current bag. The interface does not run ActionScript or import Flash themes.
Saved team presets, map navigation and sharing remain outside this change.
Keep the UI archive, artwork and generated catalogues local.

## Daily rewards in VIII

In the VIII world's config/server_settings.json set
`"OsatopiaDailyRotation": [29, 32, 38, 45, 30, 33, 39, 40, 31, 34, 41, 46, 42]` and restart. An empty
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
| 37, 44, 47, 48 | Box rolls require working loot groups 233–235. Leave these days off in 3.6 when the groups are missing. |

The archive also lists a Tempofus multiplier, a biscuit substitution, a purse
and an exclusive shop title (35, 36, 43 and 49). Those entries have no verified
reward path here and cannot charge a player. A dated override always wins,
including an explicitly disabled date. The daily cycle only applies to VIII.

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
keeps the existing spell icons. VII always uses its own icons. The visible
VIII achievements use 203 and 78. The hidden achievement icon 82 stays
in the archive. Keep all generated images and both indexes outside Git.

In a test world, press F8, switch the first entry to Kroma, then browse all six
pages in each filter. Page six should select number 141. Returning one page
should select number 113. VII should have no Kroma controls.
