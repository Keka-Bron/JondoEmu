# The Source: enabling it for the 3.8.2.5 client

The way in is Joris at **[-2,-2]**: start **Open Source**, then cross the portal to the primordial lake and its zaap at **[20,67]**. The later areas open with the quests. Guides: [Source quests](https://www.dofuspourlesnoobs.com/quetes-de-la-source.html), [Open Source](https://www.dofuspourlesnoobs.com/open-source.html).

## Data it needs

The maps alone are not enough. The full import of the client must also bring the NPC templates, texts and objectives, quest items, subareas, dungeons, interactives and `interactive_teleports_worldgraph_client.json`. The authored content of the repository brings the conversations, placements and special passages. Joris (8027) stands on map 88213273, cell 287, beside the portal; that cell and the way he faces are **inferred**, not measured.

Client area 104 holds 22 subareas, 271 maps, 272 interactives and 84 placements for 46 NPC templates. The ambiguous branches of the world graph (the terraces, the class statue) are handled by the elements with several destinations in the content.

## Refreshing an existing installation

1. Build a new staging with `AssetImport/import-beta.py --profile 3.8.2.5 --client <client> --output <staging>`; see [the asset import](beta-assets.md).
2. Stop the server, keep the existing database and run `AssetImport/merge_reference.py --staged <staging> --runtime <installation> --work <work>` to look at the plan.
3. Once the plan is checked and the server is really stopped, add `--apply`. It backs up the database and the files it replaces, merges only the named catalogues, checks the other tables and rolls back on any difference. Characters are never replaced by those of the seed. Existing maps and rooms are only added to.
4. Start the server again and check `/api/estado`, the 3.8.2.5 profile and that NPCs and passages load.

No quest is completed and no XP is given retroactively.

## Map scenes

The server plays the client's own map sequences when the action is accepted and restores their state on arrival, from the quest log. A refused or repeated click does not credit an inspection twice.

- **Frescoes:** the six frescoes of Open Source are read as documents 759 to 764. The first two give the markers 34809 and 34810, once each; the other four credit their objective after the conversation they need.
- **Portal (88213273):** sequence 107 `PORTAIL_FINAL` plays when the quest is accepted and is restored while it is active or finished.
- **Temple:** each offering animates its receptacle and the third opens the door.
- **Guira:** the flames burn until she is freed; crossing one sends the player back to cell 353. The 58 dangerous cells are derived from the targets of the map's effects. No loss of HP was invented.
- **Elil:** the five objects play their sequence, then the chains open and the conversation starts. Her last reply reveals the stairs.
- **Ninma:** the button lowers the armrest and dries the waterfall; the reply in the cradle room reveals the stairs.
- **Eresh:** the pillar lights the flames and reveals Utu; the conversation reveals the stairs.
- **Utu:** cushion, drawer, tablet and fresco; the stairs appear after the seven distinct inspections.

## The fight of the sisters

Utu keeps her endless threshold (33143) for the whole of this fight (start map 243540992, incarnate Tiama 8428, rule `endsWhenOnly` 8403). Each time she reaches it `TR33143` heals the living sisters; if Unhealable stops her own heal she stays at 1 HP. Other thresholds are not affected.

Once her four sisters are dead, Utu casts **33142 grade 5**, which kills Tiama. The result is a **scripted defeat without penalty**: objective 19661 accepts it through `orDefeat`, and the player goes back to the temple, 242221316 cell 450.

## What has been checked

- The whole of Open Source (2551) and quest 2552, with its reward and its state after a reconnection, were played in the client on 21 and 22 December.
- `SourceActivationTests`, `SourceRoutesTests`, `SourceDungeonDoorTests`, `SourceScriptedFightsTests`, `SourceFrescoTests`, `SourceSceneryTests` and `SourceSistersEndingTests` cover the rules on the server. They need the full 3.8 data: set `JONDO_EMULATOR_ROOT` and build with `-p:JondoProtocolTarget=3.8.2.5`.
- `AssetImport/test_merge_reference.py` covers the merge.

Still to be played in the client: the other quests of the area, its six dungeons, every placement and cinematic, Unhealable on Utu, and the state after a server restart. The arrival cells taken from the inverse graph are approximate.
