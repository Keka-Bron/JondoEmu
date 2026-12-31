using System;
using System.IO;

namespace Jondo.Unity.Launcher
{
    /// <summary>
    /// Centralized resolution of the emulator's paths.
    ///
    /// Every file used to carry absolute paths to C:\Jondo scattered all over the code (28 of
    /// them in total). Now everything the emulator needs lives inside the emulator folder and the
    /// root is derived at run time from the assembly directory.
    ///
    /// The root keeps no loose files: whoever downloads the emulator has to see the .exe and little
    /// else, without doubting what to open. The data goes in <c>datos\</c> and the databases in <c>bases\</c>.
    /// The search looks in those folders first and the root afterwards, so a half-moved
    /// installation still starts the same; and if it is not there either, it falls back to the historical path.
    /// </summary>
    public static class Paths
    {
        /// <summary>Historical location of the data, used as a fallback.</summary>
        public const string LegacyRoot = @"C:\Jondo 3.6.10.10";

        /// <summary>Where each file is looked for, in this order.</summary>
        private static readonly string[] SubFolders = { "datos", "bases", "" };

        /// <summary>
        /// Data root of the emulator: the directory where the running assembly lives.
        /// With the current deployment that is the "Jondo Unity Emulator" folder.
        /// </summary>
        public static string Root { get; } = ResolveRoot();

        /// <summary>Dofus client folder (it lives outside the emulator root).</summary>
        public static string ClientDir
        {
            get => ClientInstallation.Find()?.Root ?? ClientInstallation.DefaultDirectory;
        }

        /// <summary>
        /// The client's content folder: the texts, the icons, the maps.
        ///
        /// Everything the editor needs to show something presentable is already in there, and
        /// it is read from there instead of being copied: the client already takes up what it takes up on disk, and a
        /// copy of ours would go stale the day of the next patch without anyone noticing.
        /// </summary>
        public static string ClientContentDir
            => Path.Combine(ClientDir, "Dofus_Data", "StreamingAssets", "Content");

        /// <summary>
        /// The client's text table in one language, with the game's 339,342 texts inside.
        ///
        /// They are the names of the NPCs, the monsters, the items and the spells, and the
        /// dialogues' sentences. The language goes in the file name: es, en, fr, de, pt.
        /// </summary>
        public static string ClientTextFile(string language)
            => Path.Combine(ClientContentDir, "I18n", language + ".bin");

        /// <summary>The monsters' icons, 64 px, inside a Unity bundle.</summary>
        public static string MonsterIconsBundle
            => Path.Combine(ClientContentDir, "Picto", "Monsters", "monster_assets_1x.bundle");

        public static string ClientUiIconsBundle
            => Path.Combine(ClientDir, "Dofus_Data", "StreamingAssets", "aa",
                (ClientInstallation.Find()?.IsWindows ?? OperatingSystem.IsWindows())
                    ? "StandaloneWindows64" : "StandaloneLinux64", "icons_assets_1x.bundle");

        // ─── Databases ──────────────────────────────────────────────────────────
        // The databases create themselves the first time, so they go through ResolveWritable: if they do not
        // exist yet, the path that comes out is that of bases\ and not that of the root.
        public static string WorldDb => ResolveWritable("world.db", DatabaseFolder);
        public static string AuthDb => SharedAccounts ?? ResolveWritable("auth.db", DatabaseFolder);

        /// <summary>
        /// The Wakfu players, beside the accounts and so shared like them: any version's server plays that client, and
        /// whoever comes in has to find the same characters whichever is open.
        /// </summary>
        public static string WakfuDb => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(AuthDb))!, "wakfu.db");
        public static string WakfuConnectionString => "Data Source=" + WakfuDb.Replace('\\', '/');

        /// <summary>The characters of the 2.07 client and all that is theirs, beside the accounts for the same reason.</summary>
        public static string Dofus2Db => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(AuthDb))!, "dofus2.db");
        public static string Dofus2ConnectionString => "Data Source=" + Dofus2Db.Replace('\\', '/');

        /// <summary>
        /// The name of the file, beside the databases, that says where another installation's accounts are.
        /// </summary>
        /// <remarks>
        /// The launcher writes it for a second version of the game: each keeps its own world -- the characters of
        /// one client mean nothing to the other -- and both know the same accounts. A path from the root.
        /// </remarks>
        public const string SharedAccountsFile = "accounts.path";

        private static string SharedAccounts { get; } = ReadSharedAccounts(Root);

        internal static string ReadSharedAccounts(string root)
        {
            string link = Path.Combine(root, DatabaseFolder, SharedAccountsFile);
            if (!File.Exists(link)) return null;
            string named = File.ReadAllText(link).Trim();
            if (named.Length == 0) return null;
            string accounts = Path.GetFullPath(Path.Combine(root, named));
            if (Directory.Exists(Path.GetDirectoryName(accounts))) return accounts;
            Console.WriteLine($"[Paths][WARNING] {link} names accounts in a folder that is gone ({accounts}); using this folder's own.");
            return null;
        }
        public static string WorldZip => Resolve("world.zip");
        public static string DatabaseBackupsDir => Path.Combine(Root, DatabaseFolder, "backups");

        /// <summary>
        /// The server's settings, the ones its Settings window edits: inside the emulator's own
        /// folder, in config\, which each server keeps for itself (it is not in the repository).
        /// </summary>
        public static string ServerSettingsFile => Path.Combine(Root, "config", "server_settings.json");

        public static string ModsDirectory => Path.Combine(Root, "mods");

        public const string ModConfigFolder = "config";
        public const string ModDataFolder = "data";

        /// <summary>
        /// One settings file per server mod (mods\config\&lt;id&gt;.json), kept apart from the package so that
        /// updating or reinstalling a mod never touches what the server owner set.
        /// </summary>
        public static string ModConfigDirectory => Path.Combine(ModsDirectory, ModConfigFolder);

        public static string LegacyModConfigDirectory => Path.Combine(Root, "config", "mods");

        /// <summary>
        /// The yearly events as the server's Events page leaves them: each one on its calendar, held
        /// open or held shut, and whether its monsters come out. Read again whenever it changes.
        /// </summary>
        public static string EventsFile => Path.Combine(Root, "config", "events.json");

        /// <summary>
        /// The diagnostics database where the packets we do not know how to handle are recorded.
        ///
        /// It goes apart from world.db and auth.db on purpose: it carries nothing needed to play,
        /// it can be deleted to start from scratch and it can be copied to another machine to look at it without
        /// taking anyone's characters along.
        /// </summary>
        public static string PacketTelemetryDb => ResolveWritable("paquetes.db", DatabaseFolder);

        public static string WorldConnectionString => "Data Source=" + WorldDb.Replace('\\', '/');
        public static string AuthConnectionString => "Data Source=" + AuthDb.Replace('\\', '/');
        public static string PacketTelemetryConnectionString
            => "Data Source=" + PacketTelemetryDb.Replace('\\', '/');

        // ─── Game data ──────────────────────────────────────────────────────────
        public static string DataDir => ResolveDir("dofus3_data");
        public static string WalkableCellsJson => Resolve("map_walkable_cells.json");
        // FIGHT cells: walkable (mov=1, nonWalkableDuringFight=0) and opaque (los=0).
        // Generated by extract_fight_cells.py from the client bundles.
        public static string FightCellsJson => Resolve("map_fight_cells.json");
        // Standable border cells (mov=1, nonWalkableDuringRP=0) that map_walkable_cells.json trims.
        // Generated by tools/extract_edge_cells.py from the client bundles.
        public static string EdgeCellsJson => Resolve("map_edge_cells.json");
        // Accumulated experience required for each character level.
        // Generated by extract_character_xp.py from the client bundles.
        public static string CharacterXpJson => Resolve("character_xp.json");
        // Base look of each breed (bones, skins, scales and default colors).
        // Generated by extract_breed_looks.py from the client bundles.
        public static string BreedLooksJson => Resolve("breed_looks.json");
        // Character heads: the skin of each one and which is the default per breed and sex.
        // Generated by extract_heads.py from the client bundles.
        public static string HeadsJson => Resolve("heads.json");
        // Character bodies: the base skin each one puts first in the look, per breed and sex.
        // Generated by extract_bodies.py from the client bundles.
        public static string BodiesJson => Resolve("bodies.json");
        // Idle animations: which each breed knows with nothing unlocked.
        // Generated by extract_idles.py from the client bundles.
        public static string IdlesJson => Resolve("idles.json");
        // What a point of each characteristic costs, per breed and per band.
        // Generated by extract_breed_stats.py from the client bundles.
        public static string BreedStatsJson => Resolve("breed_stats.json");
        // The sets, and what wearing several pieces of one is worth.
        // Generated by extract_item_sets.py from the dofusdude dump.
        public static string ItemSetsJson => Resolve("item_sets.json");
        // Which field of the message each item effect's value goes in, learnt from the capture.
        public static string EffectFieldsJson => Resolve("item_effect_fields.json");
        // The dungeons: their rooms, their entrance and their exit.
        // Generated by extract_dungeons.py from the client bundles.
        public static string DungeonsJson => Resolve("dungeons.json");
        // The guild raids as the client's data has them: raids, groups, goals, the weekly frieze
        // and the ladder's rewards. Generated by extract_guild_raids.py from the client bundles.
        public static string GuildRaidsJson => Resolve("guild_raids_3.6.10.11.json");
        // The guild missions as the client's data has them: the weekly activity tiers and their
        // milestones, the missions and their objectives. Generated by extract_guild_missions.py.
        public static string GuildMissionsJson => Resolve("guild_missions_3.6.10.11.json");
        // The guild halls as the client's data has them -- the halls, their rooms, the looks -- and
        // their doors' passages. Generated by extract_guild_halls.py.
        public static string GuildHallsJson => Resolve("guild_halls_3.6.10.11.json");
        public static string GuildHallDoorsJson => Resolve("guild_hall_doors_3.6.10.11.json");
        // What a box's effect 222 can give: the client's random drop groups, by weight.
        // Generated by extract_random_drops.py.
        public static string RandomDropGroupsJson => Resolve("random_drop_groups_3.6.10.11.json");
        // The alliances as the client's data has them: the default ranks, the rights and their
        // groups, the recruitment tags and the tax collectors' names. Generated by extract_alliances.py.
        public static string AlliancesJson => Resolve("alliances_3.6.10.11.json");
        // Where the travel items go: the client's map references (a map and a cell per id, what
        // effects 826 and 1155 carry) and its choices (an ankla's dungeons). Generated by
        // extract_travel.py.
        public static string TravelJson => Resolve("travel_3.6.10.11.json");
        // The client's breeding data: the six paddocks with their gates, the paddock gauges and
        // the rides. Generated by extract_breeding.py.
        public static string BreedingJson => Resolve("breeding_3.6.10.11.json");

        // The pets' growth: their levels and their characteristics by level. Generated by
        // extract_pets.py.
        public static string PetsJson => Resolve("pets_3.6.10.11.json");
        // Which hunt landmarks each map shows, as DofusDB's treasure hunt helper knows them.
        // Generated by extract_hunt_pois.py.
        public static string HuntPoisJson => Resolve("hunt_pois.json");
        public static string RaidStagingsJson => Resolve("raid_stagings_3.6.10.11.json");
        // The client's alterations (what a candy, an oracle or the Trool fair's potion sets), with
        // their category tree and effects. Generated by extract_alterations.py.
        public static string AlterationsJson => Resolve("alterations_3.6.10.11.json");
        // The client's legendary treasure hunts: level, final monster, chest and map item -- the
        // divine dimensions' fissures among them. Generated by extract_legendary_hunts.py.
        public static string LegendaryHuntsJson => Resolve("legendary_hunts_3.6.10.11.json");
        // The wanted posters: each criminal, its quest and zone, and the jailers it is handed to,
        // with their bribe's replies. Generated by extract_wanted.py.
        public static string WantedJson => Resolve("wanted_3.6.10.10.json");
        // Osavora's maps' sequences for its seasons and its parasite, by name. Generated by
        // extract_osavora_seasons.py.
        public static string OsavoraSeasonsJson => Resolve("osavora_seasons_3.6.10.11.json");
        // The veteran rewards: an account's days of subscription and the item each earns. Generated
        // by extract_veteran_rewards.py.
        public static string VeteranRewardsJson => Resolve("veteran_rewards_3.6.10.11.json");
        // The guidebook's activity suggestions and their categories. Generated by
        // extract_activity_suggestions.py.
        public static string ActivitySuggestionsJson => Resolve("activity_suggestions_3.6.10.11.json");
        // Every item type with its family (super type) and category, as the client sorts them.
        // Generated by extract_item_types.py from the client bundles.
        public static string ItemTypesJson => Resolve("item_types_3.6.10.11.json");
        // The spell states that change the rules of a fight: invulnerable, cannot be moved,
        // incurable... Only the flagged ones, 103 of the client's 6,375.
        // Generated by extract_spell_states.py from the client bundles.
        public static string SpellStatesJson => Resolve("spell_states.json");
        // The zones a fighter carries around with him, a Beliade's belaura: their shapes and the spells
        // they cast on whoever comes in or goes out. Empty for a client without them (3.6).
        // Generated by AssetImport/catalogue.py from the client bundles.
        public static string SpellHalosJson => Resolve("spell_halos.json");
        // The lineages of a class that picks one, the Beliade's six: the companion's look, the experience
        // each level asks for and the spells it gives. Empty for a client without them (3.6).
        // Generated by AssetImport/catalogue.py from the client bundles.
        public static string BreedLineagesJson => Resolve("breed_lineages.json");
        // Which world graphic is a workshop station, with its type and its craft skills.
        // Generated by extract_workshops.py from the captures and the client bundles.
        public static string WorkshopsJson => Resolve("talleres_3.6.10.10.json");
        // What smithmagic needs of every effect: its weight (effectPowerRate), its category, whether
        // it rolls, and its opposite. Generated by extract_effect_weights.py from the client bundles.
        public static string EffectWeightsJson => Resolve("effect_weights.json");
        // The zone each weapon type hits in: a hammer's cross, a staff's bar, a lance's line.
        // Generated by extract_weapon_zones.py from the client bundles.
        public static string WeaponZonesJson => Resolve("weapon_zones.json");
        // What can be clicked on each map, with its cell and its drawing, and the zaaps with their
        // map and their subzone. extract_interactivos.py generates them from the client's bundles.
        /// <summary>Which map is on each side of each map. 17,353 rows.</summary>
        public static string MapNeighboursJson => Resolve("map_neighbours.json");

        public static string InteractiveElementsJson => Resolve("interactive_elements.json");

        /// <summary>
        /// The interactive type really seen for each drawing, measured from the
        /// captures: 415 gfx, of which 20 do not match what we declare.
        /// </summary>
        public static string InteractiveTypesJson => Resolve("tipos_interactivos_3.6.10.10.json");

        /// <summary>
        /// The passages between maps, normalised from Giny 2.68's interactive_skills table. The
        /// server validates them against its own data and only imports the ones that survive.
        /// </summary>
        public static string InteractiveTeleportsJson => Resolve("interactive_teleports_giny_2.68.json");

        /// <summary>
        /// The passages taken from the navigation graph of the Dofus 2.73 client, generated by
        /// tools/extraer_world_graph.py. They fill in the gaps Giny's catalogue does not cover.
        ///
        /// They go in a separate file and NOT mixed with Giny's on purpose: these bring an
        /// approximate arrival cell —the graph does not carry it— and that has to be distinguishable
        /// at a glance, both here and in the base's Confidence column.
        /// </summary>
        public static string WorldGraphTeleportsJson
            => Resolve("interactive_teleports_worldgraph_2.73.json");

        /// <summary>
        /// The passages of the running client's own world graph (its Addressables asset
        /// world-graph.asset), in the same schema and with each transition's criterion, generated
        /// by AssetImport for a data root that has one: 3.8.2.5's covers its whole world, La Source's
        /// maps included, which no older dump knows. A data root without the file has no routes
        /// from it.
        /// </summary>
        public static string ClientWorldGraphTeleportsJson
            => Resolve("interactive_teleports_worldgraph_client.json");

        /// <summary>
        /// The same graph's cell passages no route covers -- the stairs and holes drawn into the
        /// dungeons' and caves' maps --, with an approximate arrival cell and their criterion.
        /// Generated by tools/extraer_pasos_de_casilla.py.
        /// </summary>
        public static string WorldGraphFloorPassagesJson
            => Resolve("floor_passages_worldgraph_2.73.json");

        /// <summary>
        /// The same graph's map borders that lead somewhere other than the map next door, where
        /// MapScrolls names a map the world does not have (the Pandala bridge's two halves).
        /// Generated by tools/extraer_bordes.py.
        /// </summary>
        public static string WorldGraphBorderPassagesJson
            => Resolve("border_passages_worldgraph_2.73.json");
        /// <summary>
        /// The raw catalogues of professions, skills and recipes. They are left out of
        /// <c>datos</c> on purpose: the server imports them into world.db and never serves them.
        ///
        /// <c>dofus3_data</c> is searched BEFORE <c>JsonFromDofusDude</c>, which is where whoever
        /// wrote this put them. The three files come from the client dump and already lived in
        /// dofus3_data from before, so looking only in the new folder they were not found and the
        /// import skipped itself without anyone noticing: the tables were left created and
        /// empty. The two earlier folders are still looked in, because whoever has them there need not
        /// move them.
        ///
        /// The check is per FILE and not per folder: <c>dofus3_data</c> exists in any
        /// installation, so asking whether the folder exists would always have chosen it, whether it had
        /// the catalogues inside or not.
        /// </summary>
        public static string DofusDudeJsonDir
        {
            get
            {
                foreach (string candidate in new[]
                {
                    DataDir,
                    Path.Combine(Root, "JsonFromDofusDude"),
                    Path.GetFullPath(Path.Combine(Root, "..", "JsonFromDofusDude")),
                })
                {
                    if (File.Exists(Path.Combine(candidate, "jobs.json"))) return candidate;
                }

                return Path.Combine(Root, "JsonFromDofusDude");
            }
        }
        public static string JobsJson => Path.Combine(DofusDudeJsonDir, "jobs.json");
        public static string SkillsJson => Path.Combine(DofusDudeJsonDir, "skills.json");
        public static string RecipesJson => Path.Combine(DofusDudeJsonDir, "recipes.json");
        public static string WaypointsJson => Resolve("waypoints.json");
        public static string ZaapOverridesJson => Resolve("zaap_overrides.json");
        public static string HavenBagJson => Resolve("havenbag.json");
        public static string TitlesOrnamentsJson => Resolve("titles_ornaments.json");
        public static string CosmeticsJson => Resolve("cosmetics.json");
        public static string CosmeticSkinsJson => Resolve("cosmetic_skins.json");
        // The look of the REAL EQUIPMENT (not the appearance garments), measured on the
        // tournament server's captures with tools/extraer_equipo_real.py.
        public static string EquipmentSkinsJson => Resolve("equipment_skins.json");

        // The koliseo arenas with their placement cells per side, taken from the client
        // with tools/extraer_mapas_koliseo.py. The three koliseo subareas and nothing else.
        public static string KoliseoMapsJson => Resolve("koliseo_mapas.json");
        // The dungeon rooms' placement cells per side, the red and blue flags the client marks
        // in each room's cellsData[], read with extract_dungeon_placements.py.
        public static string DungeonPlacementsJson => Resolve("mazmorras_colocacion.json");
        // Every map that flags its own placement, the same red and blue flags of cellsData[],
        // read with extract_map_placements.py.
        public static string MapPlacementsJson => Resolve("map_placements_3.6.10.11.json");
        // Each mount's look, indexed by the item that gives it. Generated by
        // extract_monturas.py from the client's bundles.
        public static string MountsJson => Resolve("mounts.json");
        // What each shop NPC sells and at what price, measured from the tournament server with
        // tools/extraer_tiendas.py.
        public static string NpcShopsJson => Resolve("npc_shops.json");

        /// <summary>
        /// The shops that charge in tokens instead of kamas. By hand, not generated: what a token shop
        /// sells and for how much is Jondo's content and does not come from any capture.
        /// </summary>
        public static string TokenShopsJson => Resolve("tiendas_en_fichas.json");

        /// <summary>
        /// Which sellers Jondo merges into one and what they are called. Also by hand, and the
        /// client mod also reads it so that the name and the catalogue do not drift apart.
        /// </summary>
        public static string JondoVendorsJson => Resolve("vendedores_jondo.json");


        /// <summary>
        /// Where each NPC of the world is, taken from the captures of Ankama's server: 422 on
        /// 202 maps. Generated by tools/extraer_npcs_reales.py.
        /// </summary>
        public static string WorldNpcsJson => Resolve("npcs_reales.json");

        /// <summary>
        /// NPC placements worked out from the quest catalogue, for the NPCs no capture covers.
        /// </summary>
        /// <remarks>
        /// The captures know where 327 NPCs stand, out of 6,468 templates. The client's own quest
        /// data names 2,098 of them on a map — whoever hands a quest out, and whoever an objective
        /// sends you to — and that is where these come from: 1,692 with a map id, plus 317 more
        /// resolved from a coordinate hint. The map is the client's; <b>the cell is a guess</b>,
        /// the walkable cell nearest the middle of the map, because the cell only ever appears in
        /// the packet that spawns the actor.
        ///
        /// That is why it loads as the Base layer and not as Measured: a captured placement beats
        /// it outright, and dragging one in the Studio beats them both. Generated by
        /// tools/derive_npc_spawns.py.
        /// </remarks>
        public static string WorldNpcsDerivedJson => Resolve("npc_spawns_derived.json");

        /// <summary>
        /// The quest catalogue: 1,976 quests, 2,225 steps, 15,547 objectives, 6,707 rewards.
        /// </summary>
        /// <remarks>
        /// Flattened by tools/extract_quests.py out of the six files the client keeps quests in,
        /// which are 11.4 MB of Unity serialisation scaffolding in a folder the repository does
        /// not carry. Text is left as translation keys so the editor can show it in any of the
        /// three languages.
        /// </remarks>
        public static string QuestsJson => Resolve("quests_3.6.10.10.json");

        /// <summary>
        /// The achievement catalogue: 2,780 of them, 8,946 objectives, 6,394 rewards.
        /// </summary>
        /// <remarks>
        /// Flattened by tools/extract_achievements.py from four files the client keeps them in.
        /// 259 of the achievements are earned by finishing quests, which is what ties this to the
        /// quest engine; the rest are exploring, fighting and job levels, and this emulator can
        /// only judge some of those.
        /// </remarks>
        public static string AchievementsJson => Resolve("achievements_3.6.10.10.json");

        /// <summary>
        /// The 272 achievement objectives the client names but does not describe, tied to what
        /// finishes them: a subarea to enter, a level, a job level, a quest, a monster.
        /// </summary>
        /// <remarks>
        /// Generated by tools/extract_achievement_links.py from each achievement's own name and
        /// description. The exploration ones are measured: the 17 the captures earn all fire on
        /// entering the subarea the achievement is named after.
        /// </remarks>
        public static string AchievementLinksJson => Resolve("achievement_links_3.6.10.10.json");

        /// <summary>The 324 emotes: animation, cooldown, mount rule and criterion.</summary>
        /// <remarks>Generated by tools/extract_emotes.py from the client's emoticon table.</remarks>
        public static string EmotesJson => Resolve("emotes_3.6.10.10.json");

        /// <summary>The Almanax calendar: 376 days, each with its saint, its offering quest and its bonuses.</summary>
        /// <remarks>Generated by tools/extract_almanax.py from the client's calendar table.</remarks>
        public static string AlmanaxJson => Resolve("almanax_3.6.10.10.json");

        /// <summary>
        /// The authored content layer: the only files a person edits by hand.
        ///
        /// It sits next to the emulator and it is versioned in git, unlike <c>datos/</c> and
        /// <c>bases/</c>, which are generated. That is the whole point of it being text and being
        /// small: a diff anybody can review, and two people can edit different maps without
        /// colliding. Nothing regenerates this folder, so nothing can quietly wipe it.
        ///
        /// JONDO_CONTENT_ROOT, when given, is read instead: the test harness runs a server built
        /// from a branch's checkout against the data root's databases, and the branch's content
        /// goes with its code -- a fight's «solo» tried without copying npc_fights.json over the
        /// data root's and back.
        /// </summary>
        public static string ContentDir { get; } =
            Environment.GetEnvironmentVariable("JONDO_CONTENT_ROOT") is { Length: > 0 } content && Directory.Exists(content)
                ? Path.GetFullPath(content)
                : Path.Combine(Root, "content");

        /// <summary>
        /// The missing hop to read an NPC dialogue: message id -> translation key.
        ///
        /// An NPC's template brings in dialogData a messageId that is NOT a translation, but an
        /// NpcMessageData id; one has to go through NpcMessagesDataRoot, which is 16.8 MB of the client
        /// dump, to get to the real key. This file is that hop distilled into one
        /// number per entry. Generated by tools/extraer_dialogos_npc.py.
        ///
        /// The replies do not need it: dialogReplies already brings the key next to the id.
        /// </summary>
        public static string NpcDialoguesJson => Resolve("npc_dialogos_3.6.10.10.json");

        /// <summary>
        /// The 513 message names the client still carries inside.
        ///
        /// The obfuscator renames the classes to three letters but leaves these strings in
        /// global-metadata.dat. They are orphaned -nobody references them- but they are the CLOSED list of
        /// valid names of this version, so naming an opcode stops being inventing and becomes
        /// choosing from a list.
        /// </summary>
        public static string RealNamesTsv => Resolve("nombres_reales_3.6.10.10.tsv");

        /// <summary>One file of the authored layer, by its path relative to the content root.</summary>
        public static string ContentFile(string relative)
            => Path.Combine(ContentDir, relative.Replace('/', Path.DirectorySeparatorChar));

        /// <summary>
        /// The whole protocol as the client declares it, rebuilt from its own classes by
        /// <c>protocolbuilder</c>: 2,169 messages and 550 enums with real field numbers and types.
        ///
        /// The version is in the filename, so this looks for the one that matches and then falls
        /// back to whichever game protocol is there. The fallback is on purpose: this file only
        /// ever feeds the frame view in the editor, and reading a frame against a protocol one
        /// patch out of date is worth far more than reading it against nothing. The connection
        /// protocol is a different, much smaller file and is deliberately not picked up here.
        /// </summary>
        public static string ProtocolProto
        {
            get
            {
                string preferred = Resolve("protocolo_3.6.10.10.proto");
                if (File.Exists(preferred)) return preferred;

                try
                {
                    string folder = Path.GetDirectoryName(preferred) ?? Root;
                    var candidates = Directory.GetFiles(folder, "protocolo_*.proto");
                    Array.Sort(candidates, StringComparer.OrdinalIgnoreCase);
                    for (int i = candidates.Length - 1; i >= 0; i--)
                    {
                        string name = Path.GetFileName(candidates[i]);
                        if (!name.StartsWith("protocolo_conexion", StringComparison.OrdinalIgnoreCase))
                        {
                            return candidates[i];
                        }
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }

                return preferred;
            }
        }
        // The base/variant spell pairs, one for each bar slot. From the client
        // dump; the character carries one of each pair, not both.
        public static string SpellVariantsJson
        {
            get
            {
                string inData = Path.Combine(DataDir, "spell_variants.json");
                return File.Exists(inData) ? inData : Resolve("spell_variants.json");
            }
        }

        /// <summary>
        /// What each bomb does: its explosion, what it casts at the target and its chain. It comes from the
        /// client with tools/extract_bomb_spells.py, from the SpellBombData class.
        /// </summary>
        public static string BombsJson => Resolve("bombas.json");

        public static string LogsDir
        {
            get
            {
                string dir = Path.Combine(Root, "logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        // ─── Logs ───────────────────────────────────────────────────────────────
        // Logs are ALWAYS written inside the logs/ folder to keep the root clean.
        public static string DebugLog => Path.Combine(LogsDir, "emulator_debug.log");
        public static string TrafficLog => Path.Combine(LogsDir, "gameserver_traffic.log");
        public static string ActivityLog => Path.Combine(LogsDir, "activity.jsonl");

        /// <summary>
        /// File that marks which folder is the emulator's data root.
        ///
        /// Deliberately NOT world.db: there are 0-byte copies of world.db inside bin\Debug,
        /// bin\Release and the project folder, and the upward search would have stopped at them,
        /// taking a build folder with an empty database as the root. This marker only exists in
        /// the real root.
        /// </summary>
        private const string RootMarker = ".jondo-root";

        /// <summary>Whether a folder is that of an emulator, or of one of its versions of the game.</summary>
        internal static bool IsRoot(string directory) => File.Exists(Path.Combine(directory, RootMarker));

        /// <summary>
        /// Locates the data root by walking up from the assembly directory until the marker file
        /// shows up. That way it works the same running the deployment
        /// (...\Jondo Unity Emulator\) as with `dotnet run` (...\bin\Debug\net10.0\), which would
        /// otherwise take the build folder as the root and never find the data.
        /// </summary>
        private static string ResolveRoot()
        {
            string configured = Environment.GetEnvironmentVariable("JONDO_EMULATOR_ROOT");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                string root = Path.GetFullPath(configured);
                if (!File.Exists(Path.Combine(root, RootMarker)))
                    throw new DirectoryNotFoundException($"JONDO_EMULATOR_ROOT has no {RootMarker}: {root}");
                return root;
            }
            foreach (string start in new[] { SafeBaseDirectory(), SafeCurrentDirectory() })
            {
                string found = SearchUpwards(start);
                if (found != null) return found;
            }

            // No marker: fall back to the assembly directory, and failing that, to the historical path.
            string fallback = SafeBaseDirectory();
            return string.IsNullOrEmpty(fallback) ? LegacyRoot : fallback;
        }

        private static string SearchUpwards(string start)
        {
            if (string.IsNullOrEmpty(start)) return null;
            try
            {
                var dir = new DirectoryInfo(start);
                // 8 levels cover the deployment and bin/<config>/<tfw>/ of a mod test under ModSources/<mod>/Tests/.
                for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
                {
                    if (File.Exists(Path.Combine(dir.FullName, RootMarker)))
                    {
                        return dir.FullName.TrimEnd(Path.DirectorySeparatorChar);
                    }
                }
            }
            catch { }
            return null;
        }

        private static string SafeBaseDirectory()
        {
            try
            {
                string d = AppContext.BaseDirectory;
                return Directory.Exists(d) ? d.TrimEnd(Path.DirectorySeparatorChar) : null;
            }
            catch { return null; }
        }

        private static string SafeCurrentDirectory()
        {
            try { return Directory.GetCurrentDirectory().TrimEnd(Path.DirectorySeparatorChar); }
            catch { return null; }
        }

        /// <summary>
        /// Looks for a file in datos\, in bases\ and in the root; if it is in none, in the historical
        /// path. When it does not show up anywhere it returns the <c>datos\</c> path, which is
        /// where it must be created.
        /// </summary>
        public static string Resolve(string filename)
        {
            foreach (string sub in SubFolders)
            {
                string candidate = Combine(Root, Path.Combine(sub, filename));
                if (File.Exists(candidate)) return candidate;
            }

            string legacy = Combine(LegacyRoot, filename);
            if (File.Exists(legacy))
            {
                Console.WriteLine($"[Paths][WARNING] '{filename}' is still at the old path ({LegacyRoot}). " +
                                  $"Move it to {Root} to complete the migration.");
                return legacy;
            }

            return Combine(Root, Path.Combine(DataFolder, filename));
        }

        /// <summary>Same as Resolve but for directories.</summary>
        public static string ResolveDir(string dirname)
        {
            foreach (string sub in SubFolders)
            {
                string candidate = Combine(Root, Path.Combine(sub, dirname));
                if (Directory.Exists(candidate)) return candidate;
            }

            string legacy = Combine(LegacyRoot, dirname);
            if (Directory.Exists(legacy))
            {
                Console.WriteLine($"[Paths][WARNING] Directory '{dirname}' is still at the old path ({LegacyRoot}).");
                return legacy;
            }
            return Combine(Root, Path.Combine(DataFolder, dirname));
        }

        /// <summary>Data folder. Whatever does not exist will be created here.</summary>
        public const string DataFolder = "datos";

        /// <summary>Folder of the databases, which are the ones the emulator writes.</summary>
        public const string DatabaseFolder = "bases";

        /// <summary>
        /// Like Resolve but for files the emulator CREATES: if it does not exist yet, the
        /// path it returns is that of the folder it belongs in, not that of the root.
        /// </summary>
        /// <remarks>
        /// A database: it is looked for FIRST in its folder, bases\, and only then in the rest.
        ///
        /// Before, it used the same order as the data —datos\ first— and that cost an afternoon. If for
        /// whatever reason a world.db shows up in datos\, the server starts writing there and stops
        /// seeing the one in bases\: the character comes out where you did not leave it, the professions go back to level 1,
        /// and there is no code bug to find because each half is consistent with
        /// itself. A database is not game data: datos\ is read-only and comes from the client,
        /// bases\ is what the server writes.
        ///
        /// If a loose copy is left somewhere else a warning goes to the console, because it is exactly the
        /// kind of thing that is not noticed until a game has been lost.
        /// </remarks>
        private static string ResolveWritable(string filename, string folder)
        {
            string propia = Combine(Root, Path.Combine(folder, filename));
            if (File.Exists(propia))
            {
                AvisarDeCopias(filename, propia);
                return propia;
            }

            foreach (string sub in SubFolders)
            {
                string candidate = Combine(Root, Path.Combine(sub, filename));
                if (File.Exists(candidate)) return candidate;
            }

            string legacy = Combine(LegacyRoot, filename);
            if (File.Exists(legacy)) return legacy;

            string destino = Combine(Root, folder);
            try { Directory.CreateDirectory(destino); } catch { }
            return Path.Combine(destino, filename);
        }

        /// <summary>The loose copies already warned about: WorldDb is resolved on every connection.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _warnedCopies =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Warns, once per copy, if the same database exists in two places. See ResolveWritable.</summary>
        private static void AvisarDeCopias(string filename, string usada)
        {
            foreach (string sub in SubFolders)
            {
                string otra = Combine(Root, Path.Combine(sub, filename));
                if (!File.Exists(otra)) continue;
                if (string.Equals(otra, usada, StringComparison.OrdinalIgnoreCase)) continue;
                if (!_warnedCopies.TryAdd(otra, 0)) continue;

                Console.WriteLine($"[Paths] WATCH OUT: there is another {filename} in {otra}. {usada} is used " +
                                  "and that other one is left untouched; delete the one that is not needed.");
            }
        }

        private static string Combine(string a, string b) => Path.Combine(a, b);

        public static void LogResolvedPaths()
        {
            Console.WriteLine($"[Paths] emulator root     : {Root}");
            Console.WriteLine($"[Paths] world.db          : {WorldDb}");
            Console.WriteLine($"[Paths] auth.db           : {AuthDb}");
            Console.WriteLine($"[Paths] dofus3_data       : {DataDir}");
            Console.WriteLine($"[Paths] walkable cells    : {WalkableCellsJson}");
            Console.WriteLine($"[Paths] client            : {ClientDir}");
        }
    }
}
