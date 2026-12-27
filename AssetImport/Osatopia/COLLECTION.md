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
again. The original interface, seasonal class kit, calendar and all original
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
