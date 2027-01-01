using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;
using WrittenGroups = Jondo.Unity.World.Content.ContentStore<Jondo.Unity.World.Content.MobGroupKey,
                                                             Jondo.Unity.World.Content.MobGroupSpawn>;

namespace Jondo.Unity.Server.Managers
{
    public static class MobSpawnManager
    {
        private const string IndoorCombatMapsFile = "monsters/indoor_spawns.json";

        /// <summary>MapInformationFlags.CapabilityAllowMonsterRespawn: monsters stand and come back on the map.</summary>
        private const int CapabilityAllowMonsterRespawn = 1 << 13;

        /// <summary>The banned maps, kept so that the repopulator respects them too.</summary>
        private static HashSet<long> _vetados = new HashSet<long>();

        /// <summary>Incarnam's maps (area 45), where group sizes follow the measured spread.</summary>
        private static HashSet<long> _incarnam = new HashSet<long>();

        /// <summary>
        /// A group's size in Incarnam, by the official server: 76 groups over 20 maps (packet captures
        /// of the official server, 2026-11-17 to 11-20, every group a map's contents listed) were 43 of
        /// one monster, 23 of two, 9 of three and 1 of four. The seeding drew 1 to 8 evenly, which is
        /// what filled Incarnam with crowds. <paramref name="roll"/> is 0..75.
        /// </summary>
        internal static int IncarnamGroupSize(int roll) => roll < 43 ? 1 : roll < 66 ? 2 : roll < 75 ? 3 : 4;
        internal const int IncarnamGroupRolls = 76;

        internal static HashSet<long> LoadIncarnam(SqliteConnection connection)
        {
            var maps = new HashSet<long>();
            try
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT m.Id FROM MapTemplates m JOIN SubAreaTemplates s " +
                                  "ON s.Id = json_extract(m.Data, '$.subAreaId') " +
                                  "WHERE json_extract(s.Data, '$.areaId') = 45;";
                using var reader = cmd.ExecuteReader();
                while (reader.Read()) maps.Add(reader.GetInt64(0));
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[MobSpawnManager] Could not read Incarnam's maps: {ex.Message}");
            }
            return maps;
        }

        /// <summary>
        /// The maps where a monster is NOT placed, however much the table has them.
        ///
        /// MapMobs is generated from subarea rosters, so it also seeds houses, banks and shops:
        /// pios inside a house, a bank or a shop, and on top of the village zaap. The rule:
        ///
        ///   INDOORS         MapPositions.Outdoor = 0
        ///   EXCEPT          the indoor combat maps of content/monsters/indoor_spawns.json -- mines,
        ///                   sewers, mazes -- that the client lets monsters respawn on (map flag
        ///                   0x2000, CapabilityAllowMonsterRespawn)
        ///   WITH A ZAAP     the travel point catalogue's maps
        ///   ARENAS          a fight's board
        ///   DUNGEON BOARDS  a dungeon room's board, even with a position, and its post-boss room
        ///   EXCEPT DUNGEON  the dungeon rooms, nearly all marked «indoors», keep their monsters
        ///
        /// It is filtered ON LOADING and not by deleting rows from the database on purpose: world.db
        /// is regenerated and distributed compressed, and a deletion would be lost.
        /// </summary>
        private static HashSet<long> MapasSinMonstruos(Microsoft.Data.Sqlite.SqliteConnection connection)
        {
            var vetados = new HashSet<long>();
            var salas = new HashSet<long>();

            void Recoger(string sql, HashSet<long> donde)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = sql;
                using var reader = cmd.ExecuteReader();
                while (reader.Read()) donde.Add(reader.GetInt64(0));
            }

            try
            {
                Recoger("SELECT MapId FROM DungeonRooms;", salas);
                Recoger("SELECT MapId FROM MapPositions WHERE Outdoor = 0;", vetados);
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[MobSpawnManager] Could not read where monsters do not go: {ex.Message}");
                return new HashSet<long>();
            }

            try
            {
                string path = Paths.ContentFile(IndoorCombatMapsFile);
                if (File.Exists(path))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
                    var combatMaps = doc.RootElement.GetProperty("zones").EnumerateArray()
                        .SelectMany(zone => zone.GetProperty("maps").EnumerateArray())
                        .Select(map => map.GetInt64())
                        .ToArray();
                    // Only where the client lets monsters respawn: the list cannot override it.
                    // The first room of Lord Crow's library, where Virgil lets a player in, lacks
                    // the flag that its fifteen rooms beyond carry.
                    var respawning = new HashSet<long>();
                    if (combatMaps.Length > 0)
                    {
                        Recoger("SELECT Id FROM MapTemplates WHERE Id IN (" + string.Join(",", combatMaps) + ") " +
                                $"AND (json_extract(Data, '$.m_flags') & {CapabilityAllowMonsterRespawn}) != 0;",
                                respawning);
                    }
                    // A map of a newer client says nothing in an older one, which does not have it.
                    foreach (long skipped in combatMaps.Where(m => !respawning.Contains(m) && MapManager.GetMapInfo(m) != null))
                        Console.WriteLine($"[MobSpawnManager] {IndoorCombatMapsFile}: map {skipped} does not let monsters respawn; left without groups.");
                    vetados.ExceptWith(respawning);
                    // A few quest interiors (notably the Xelorium outpost) are mislabeled
                    // as outdoor by MapPositions. Keep their authored safe-room list separate
                    // from the indoor combat exceptions. Scripted quest encounters still work.
                    if (doc.RootElement.TryGetProperty("peacefulMaps", out var peaceful))
                        foreach (var map in peaceful.EnumerateArray())
                            vetados.Add(map.GetInt64());
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[MobSpawnManager] Could not read {IndoorCombatMapsFile}: {ex.Message}");
            }

            // The zaaps come from the travel point catalogue. The file is read here instead of
            // asking Interactives because that one is initialised AFTER the spawner, and
            // asking it now would return an empty list without giving any error.
            try
            {
                string ruta = Paths.WaypointsJson;
                if (File.Exists(ruta))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(ruta));
                    foreach (var entrada in doc.RootElement.EnumerateArray())
                    {
                        if (entrada.TryGetProperty("mapId", out var m) && m.TryGetInt64(out long mapa))
                        {
                            vetados.Add(mapa);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[MobSpawnManager] Could not read the zaaps: {ex.Message}");
            }

            // And the arenas: a fight's board, no position and the arena flags (MapManager.IsArena).
            // The seeding put 5,803 groups on 1,950 of them, and they came out around whoever was
            // left standing on one. Read off the templates here: MapManager loads after the spawner.
            try
            {
                Recoger("SELECT Id FROM MapTemplates WHERE json_extract(Data, '$.posX') = 0 " +
                        "AND json_extract(Data, '$.posY') = 0 " +
                        $"AND json_extract(Data, '$.m_flags') IN ({MapManager.ArenaFlags}, {MapManager.RaidArenaFlags});",
                        vetados);
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[MobSpawnManager] Could not read the arenas: {ex.Message}");
            }

            // And a dungeon room's board, wherever it stands, and the room its winners are left in
            // after the boss. The base seeds both like any map of the subarea: La Source's boards
            // keep the room's own position (245628932, the Arena's, at [14,58]), so the rule above
            // misses them, and its «Salida» rooms had two to four groups each. The board is the one
            // the placements give the room (DungeonPlacements) or, for a room the file does not
            // list yet, its twin: the room's id + 4 with the arena flags (245891072 -> 245891076).
            // The post-boss rooms are content/world/dungeon_exits.json's. A room of a dungeon keeps
            // its group below even when another dungeon's rows name it.
            try
            {
                Recoger("SELECT m.Id FROM DungeonRooms r JOIN MapTemplates m ON m.Id = r.MapId + 4 " +
                        $"WHERE json_extract(m.Data, '$.m_flags') IN ({MapManager.ArenaFlags}, {MapManager.RaidArenaFlags});",
                        vetados);
                vetados.UnionWith(DungeonPlacements.Boards);
                vetados.UnionWith(DungeonExitRooms.Rooms);
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[MobSpawnManager] Could not read the dungeon boards: {ex.Message}");
            }

            // NOT a rule: MapInformationFlags.CapabilityAllowMonsterRespawn (1 << 13). In one
            // official capture of Incarnam (2026-11-17) the 3 maps without the bit were empty, but
            // the Incarnam mine (subarea 778) lacks it on every map and is full of Aminite groups on
            // the official server. Do not veto by it.

            // And the dungeon rules over everything else.
            vetados.ExceptWith(salas);
            return vetados;
        }

        public class MonsterGrade
        {
            public int Level { get; set; }
        }

        public class MonsterData
        {
            public int Id { get; set; }
            public int NameId { get; set; }
            public string Look { get; set; }
            public List<MonsterGrade> Grades { get; set; } = new List<MonsterGrade>();
        }

        public class MobMember
        {
            public MonsterData Monster { get; set; }
            public int GradeIndex { get; set; }

            /// <summary>How many grades are handed out to generated groups: 1 to 5, not one more.</summary>
            public const int MaxGradesPerMonster = 5;

            /// <summary>
            /// The grades the kanojedo bags and the legendary treasure-hunt picks reach. A group written
            /// or composed by hand takes any grade the monster has: the quest monsters that grow with the
            /// character have one every 20 levels, up to the tenth.
            /// </summary>
            /// <remarks>
            /// Measured: the kanojedo's level 200 Puch Ingball travels as <c>f2=200 f4=6</c> in
            /// two captures and the client draws it and lets it be inspected. The cap of five was measured on
            /// wild groups, which never went beyond that; it is not that the sixth does not exist, it is that
            /// it had not been seen.
            /// </remarks>
            public const int MaxWrittenGrades = 6;

            /// <summary>A room explicitly sets this grade even when the same monster scales in the boss fight.</summary>
            public bool FixedGrade { get; set; }
            public int Level { get; set; }
        }

        public class MobGroup
        {
            public long MobId { get; set; }

            /// <summary>A quest supplied the whole group, including the companions.</summary>
            public bool QuestSpawn { get; set; }
            public int CellId { get; set; }

            /// <summary>Which way it faces, 1 to 7. Generated ones face south-east.</summary>
            public int Orientation { get; set; } = 1;

            /// <summary>
            /// A character's turn against it, in tenths, when its written group sets one
            /// (groups.json «playerTurn»); 0 leaves it to the fight's rules.
            /// </summary>
            public int PlayerTurn { get; set; }

            public List<MobMember> Members { get; set; } = new List<MobMember>();

            /// <summary>
            /// A dungeon room's group: its eight in a fixed order, of which a fight takes the first
            /// clamp(fighters, 4, 8) -- see <see cref="MembersFor"/>. Drawn with its alternatives.
            /// </summary>
            public bool Modular { get; set; }

            /// <summary>
            /// How many of its first members come into every fight, whatever its size: a room fought
            /// by its bosses alone brings them all -- the Royal Rainbow Blop with the four Royal
            /// Blops, five, to a player who comes alone. Zero for any other group.
            /// </summary>
            public int Leaders { get; set; }

            /// <summary>
            /// A dungeon room's group whose guide counts the monsters beside the boss
            /// (<see cref="DungeonManager.Dungeon.Sizes"/>): how many of them by fighters, 1, 2, 3
            /// and on, the last repeating. Null for the rule of clamp(fighters, 4, 8).
            /// </summary>
            public IReadOnlyList<int>? Sizes { get; set; }

            /// <summary>
            /// With <see cref="Sizes"/>: how many of its first members, its bosses, come on top of
            /// that count instead of in it -- «le boss + 4 monstres» for one to four players.
            /// </summary>
            public int Apart { get; set; }

            /// <summary>
            /// How many of its first members, its bosses, a room fought in waves keeps out of the
            /// first one for a later one (<see cref="DimensionDungeons"/> «bossInWave»): the
            /// Amargura de la Psicopompa comes only with the Pozo de las Sombralmas' last wave.
            /// The first wave is then the room's count without them (<see cref="MembersFor"/>).
            /// Zero for any other group.
            /// </summary>
            public int Later { get; set; }

            /// <summary>
            /// Drawn from its subarea on the fly (<see cref="GenerateDynamicMobsForMap"/>,
            /// <see cref="RespawnOneGroup"/>), not loaded: what a map with nothing to come back to
            /// stands with.
            /// </summary>
            public bool OnTheFly { get; set; }

            /// <summary>Whether this group can walk around its map outside combat.</summary>
            internal bool CanRoam { get; init; }

            /// <summary>
            /// Who sees the group, judged per character (<see cref="SeenBy(MobGroup, long)"/>);
            /// empty for everyone. Only a written group has one (monsters/groups.json).
            /// </summary>
            public string Criterion { get; set; } = "";

            /// <summary>Items each winner of a fight against it is given, one of each.</summary>
            public IReadOnlyList<int> WinItems { get; set; } = Array.Empty<int>();

            /// <summary>Monsters that fight beside the attacker (groups.json «allies»).</summary>
            public IReadOnlyList<(int Monster, int Grade)> Allies { get; set; } = Array.Empty<(int, int)>();
        }

        /// <summary>
        /// Whether the character of the current session sees this group: its criterion holds for
        /// him. A group without one is everybody's. The visibility of a group is a judgement on
        /// whoever looks, so the session has to be pushed (<see cref="SessionContext.Push"/>)
        /// or passed to the other overload.
        /// </summary>
        public static bool SeenBy(MobGroup group, long mapId)
            => group == null ? false
             : string.IsNullOrWhiteSpace(group.Criterion) || PlayerCriteria.Met(group.Criterion, mapId);

        /// <summary>Whether this session's character sees the group; nobody's when there is none.</summary>
        public static bool SeenBy(GameSession session, MobGroup group, long mapId)
        {
            if (group == null) return false;
            if (string.IsNullOrWhiteSpace(group.Criterion)) return true;
            if (session == null) return false;

            using (SessionContext.Push(session)) return PlayerCriteria.Met(group.Criterion, mapId);
        }

        private static volatile Dictionary<int, MonsterData> _monsters = new Dictionary<int, MonsterData>();

        /// <summary>Every monster the server knows, with its grades: what the admin window lists levels from.</summary>
        public static IReadOnlyCollection<MonsterData> AllMonsters => _monsters.Values;
        private static Dictionary<long, List<MobGroup>> _mapMobs = new Dictionary<long, List<MobGroup>>();
        private static volatile bool _initialized;

        /// <summary>
        /// The lock on the groups per map.
        ///
        /// <see cref="_mapMobs"/> is a bare Dictionary and it is touched from each player's thread:
        /// two entering at once maps with no written groups both did a <c>_mapMobs[id] =</c>
        /// on the same table, which is how a Dictionary really breaks —an infinite loop
        /// inside .NET itself, not an exception—. With one player it was never noticed.
        ///
        /// This is NOT the shared monsters phase: marking a group as busy when it is already in a
        /// fight is still missing. It is just that handing out ids touches this same
        /// dictionary and leaving it without a lock would make it worse.
        /// </summary>
        private static readonly object _candado = new object();

        /// <summary>
        /// Whether this is one of the maps where no monster may be planted.
        /// </summary>
        /// <remarks>
        /// Indoors, on top of a zaap, and the arenas. 6,228 maps, and 13,017 groups from the database are
        /// dropped for them at boot. Public because the answer is worth being able to ask: the bug
        /// this exposes was that two different places had to agree about it and only one did.
        /// </remarks>
        public static bool IsVetoed(long mapId) => _vetados.Contains(mapId);

        /// <summary>How many maps are vetoed. Zero before the world is loaded.</summary>
        public static int VetoedCount => _vetados.Count;

        /// <summary>The monsters and their grades, from the Monsters table. Published whole: whoever asks meanwhile never sees half of them.</summary>
        private static void LoadMonsterData(SqliteConnection connection)
        {
            var monsters = new Dictionary<int, MonsterData>();
            using var cmdMonsters = connection.CreateCommand();
            cmdMonsters.CommandText = "SELECT Id, NameId, Look, Grades FROM Monsters;";
            using (var reader = cmdMonsters.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var data = new MonsterData {
                        Id = id,
                        NameId = reader.GetInt32(1),
                        Look = reader.GetString(2)
                    };
                    byte[] gradesJson = reader.GetFieldValue<byte[]>(3);
                    try {
                        using var doc = System.Text.Json.JsonDocument.Parse(gradesJson);
                        var root = doc.RootElement;
                        if (root.ValueKind == System.Text.Json.JsonValueKind.Object && root.TryGetProperty("Array", out var arrProp))
                        {
                            root = arrProp;
                        }
                        if (root.ValueKind == System.Text.Json.JsonValueKind.Array)
                        {
                            foreach(var g in root.EnumerateArray()) {
                                int lvl = g.TryGetProperty("level"u8, out var l) ? l.GetInt32() : 1;
                                data.Grades.Add(new MonsterGrade { Level = lvl });
                            }
                        }
                    } catch {}
                    monsters[id] = data;
                }
            }
            _monsters = monsters;
        }

        /// <summary>
        /// For tests: the monsters without the world -- what composing a group needs, without
        /// reading and spawning 38,744 groups.
        /// </summary>
        internal static void EnsureMonsterData()
        {
            if (_monsters.Count > 0) return;
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            LoadMonsterData(connection);
        }

        public static void InitializeAndSpawnAll()
            => InitializeAndSpawnAll(null);

        internal static void InitializeAndSpawnAll(MapManager.CellPreload? cells)
        {
            var timing = StartupTimings.Begin("mobs");
            _initialized = false;
            Console.WriteLine("[MobSpawnManager] Loading data from SQLite...");
            
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();

            // The maps' cells BEFORE the seeding. Without them GetInnerWalkableCells answers its fallback
            // (288, 303, 312, 327, 344, 350) for every map, and that is where the seeding put the 38,744
            // groups of MapMobs: on those six cells, inside a wall on one map in three. Initialize only
            // reads once; Program calls it again later.
            timing?.Mark("open");
            MapManager.Initialize(cells);
            timing?.Mark("maps");

            DatabaseManager.EnsureMobsSeeded(connection);
            timing?.Mark("ensure_mobs");

            LoadMonsterData(connection);
            timing?.Mark("templates", _monsters.Count);

            // Which subareas are in adventure mode, before any group is read or composed: their
            // monsters stand at their adventure grade (AdventureMode).
            AdventureMode.Load(connection);
            timing?.Mark("adventure");

            // Under the lock: a map loading meanwhile walks these tables (PlaceCriminals), and a
            // table changed under its foreach throws «Collection was modified».
            lock (_candado)
            {
                _mapMobs.Clear();
                _village = VillageInvasion();
                _fromTable.Clear();
                _placedByFile.Clear();
                _erasedByFile.Clear();

                // Load MapMobs from SQLite database
                // Who is an archmonster, who is a wanted monster, and where each one belongs. It has to
                // be known before the groups are read, because they are thinned as they come in.
                var spawnTemplates = MonsterCatalogue.Load(connection).Spawns;
                MonsterFlags.UseWorld();
                timing?.Mark("catalogue", spawnTemplates.Count);
                Archimonsters.Initialize(spawnTemplates);
                timing?.Mark("village_and_archmonsters");

                // And who is wanted: the criminals come out of the groups as they are read, and are
                // put back one to a zone (PlaceCriminals).
                WantedMonsters.Initialize(spawnTemplates);
                timing?.Mark("wanted");

                // And the monsters their maps hold one of: swapped out of the groups as they are read,
                // and placed in one of their maps' groups when the first map is loaded (PlaceUniques).
                UniqueMonsters.Load();

                // Rare members are kept according to their group chance, with duplicates collapsed.
                RareMonsters.Load();
                var rares = RareMonsters.All;
                foreach (var rare in rares)
                {
                    if (!_monsters.TryGetValue(rare.Monster, out var data) || data.Grades.Count == 0)
                        Console.WriteLine($"[Rare monsters] Monster {rare.Monster} is missing from the world database.");
                }

                // Who lives in each subarea, which is who a dungeon room is made of.
                _subareaRosters = LoadSubareaRosters(connection);
                timing?.Mark("rare_unique_and_rosters");

                // And where a monster is NOT placed however much the table says so.
                _vetados = MapasSinMonstruos(connection);
                timing?.Mark("excluded_maps", _vetados.Count);
                var vetados = _vetados;
                _incarnam = LoadIncarnam(connection);
                timing?.Mark("incarnam", _incarnam.Count);
                int incarnamTrimmed = 0;

                int count = 0;
                int archmonsters = 0;
                int criminals = 0;
                int wanted = 0;
                int uniques = 0;
                int bajoTecho = 0;
                int beasts = 0;
                int questOnly = 0;
                int strayBosses = 0;
                // Only a boss needs the full dungeon/subarea check. Take these sets for this
                // load, after authored dungeons and expedition bosses have been resolved.
                var bosses = DungeonManager.All.Values.SelectMany(d => d.Bosses).ToHashSet();
                var rareIds = rares.Select(r => r.Monster).ToHashSet();
                Predicate<int> isRare = rareIds.Contains;
                {
                    // Only ids are thinned in place. The original members also feed Dreams.
                    var ids = new List<int>(8);
                    var definitions = MapMob.Read(connection);
                    Dreams.LoadMonsters(definitions, spawnTemplates);
                    foreach (var row in definitions)
                    {
                        long mapId = row.MapId;

                        // Not in a house, not in a bank, not in a shop, not on top of a zaap, not on an arena.
                        if (vetados.Contains(mapId)) { bajoTecho++; continue; }

                        if (!row.CanSpawn) continue;
                        long mobId = row.MobId;

                        var group = new MobGroup {
                            MobId = mobId,
                            CellId = row.CellId,
                            CanRoam = true
                        };

                        try
                        {
                            if (row.Members.Length > 0)
                            {
                                ids.Clear();
                                foreach (var member in row.Members) ids.Add(member.Id);

                                // The database ships four groups in ten holding an archmonster, up to
                                // eight in one group. This thins them to the rules — one per group,
                                // one per map, one in ten, and one of each per zone — swapping the
                                // ones that do not stay for the ordinary monster they are the rare
                                // version of, so the group keeps its size.
                                //
                                // A dungeon room's base groups are thrown away by ComposeDungeonRooms,
                                // so they keep none: one reserved there stood nowhere and never came
                                // back: three of quest 737's five archmonsters were lost that way.
                                bool keeps = !DungeonManager.IsRoom(mapId);
                                if (Archimonsters.Thin(mapId, mobId, ids, mayStand: keeps) != 0) archmonsters++;

                                // The wanted monsters come in 6.352 groups. Same rules; the ones that
                                // do not stay have no ordinary version and are taken out (id 0).
                                if (WantedMonsters.Thin(mapId, mobId, ids, mayStand: keeps) != 0) wanted++;

                                // The library's three unique monsters are in almost every group of
                                // its rooms, up to four times in one: each stands in a single group,
                                // which PlaceUniques chooses.
                                uniques += UniqueMonsters.Strip(ids);
                                var keptRareMembers = keeps && ids.Exists(isRare)
                                    ? RareMonsters.FilterGroupMemberIndices(ids, _rand.NextDouble).ToHashSet()
                                    : null;

                                for (int i = 0; i < ids.Count; i++) {
                                    if (keptRareMembers != null && !keptRareMembers.Contains(i)) continue;
                                    // A wanted criminal stands in one group of his zone, not in the
                                    // 6,352 the database puts him in. La Bête is in the Frigost
                                    // roster and in hundreds of map groups, but only belongs in
                                    // Albert Pess's cellar.
                                    if (!Roams(mapId, ids[i])) {
                                        if (ids[i] == LaBete) beasts++;
                                        else if (WantedPosters.Is(ids[i])) criminals++;
                                        continue;
                                    }
                                    // Nor a quest's monster: the Shoon Mine's groups had its quest's
                                    // level-140 creatures among its own miners.
                                    if (QuestOnly(mapId, ids[i])) { questOnly++; continue; }
                                    // Nor a dungeon's boss: the Crackler Mountain foothills' roster
                                    // names the Maxiloubo, whose lair opens beside them.
                                    if (bosses.Contains(ids[i]) && BossOutsideItsDungeon(mapId, ids[i])) { strayBosses++; continue; }
                                    if (_monsters.TryGetValue(ids[i], out var mData)) {
                                        // Same as above: the database stores grades the
                                        // client does not accept, and they have to be trimmed here too.
                                        // On an adventure map the monster stands at its adventure
                                        // grade: the base drew La Source's zones at random over
                                        // grades 1-6, levels 200-212 where a level-10 player walks.
                                        var original = row.Members[i];
                                        int grade = AdventureMode.GradeOn(mapId, mData)
                                                    ?? Math.Clamp(original.Grade, 0, MobMember.MaxGradesPerMonster - 1);
                                        group.Members.Add(new MobMember {
                                            Monster = mData,
                                            GradeIndex = grade,
                                            Level = grade == original.Grade || grade >= mData.Grades.Count
                                                ? original.Level
                                                : mData.Grades[grade].Level
                                        });
                                    }
                                }
                            }
                        } catch {}

                        // A group that was only its criminal, or only wanted monsters that did not get to
                        // stay, is no group.
                        if (group.Members.Count == 0) continue;

                        // Incarnam's groups to the measured sizes. Drawn from the group's id, not from
                        // Random, so a map looks the same after a restart; the leader (first) stays.
                        if (_incarnam.Contains(mapId))
                        {
                            int size = IncarnamGroupSize(new Random(unchecked((int)mobId)).Next(IncarnamGroupRolls));
                            if (group.Members.Count > size)
                            {
                                group.Members.RemoveRange(size, group.Members.Count - size);
                                incarnamTrimmed++;
                            }
                        }
                        TryOsatopiaWild(mapId, group);

                        if (!_mapMobs.ContainsKey(mapId))
                            _mapMobs[mapId] = new List<MobGroup>();
                        _mapMobs[mapId].Add(group);
                        _fromTable.Add(group.MobId);
                        count++;
                    }
                }

                timing?.Mark("read_and_filter_groups", count);
                // The dungeon bosses, before what is written by hand so that a person can
                // move them or remove them.
                int jefes = ComposeDungeonRooms();
                timing?.Mark("dungeons");

                // And whatever a person has decided, on top of everything before.
                var deLaMano = AplicarLosEscritos(LoadWritten(WrittenFile), running: false);
                timing?.Mark("authored");

                // What every map had once loaded, to put a map back as it was (RestoreMap).
                lock (_candado)
                {
                    _asLoaded = _mapMobs.ToDictionary(kv => kv.Key, kv => kv.Value.Select(CloneOf).ToList());
                    // A pool worked out before every group was in would stay short, or empty, until the next start.
                    _bySubArea.Clear();
                }
                timing?.Mark("snapshot", _asLoaded.Count);

                // The written groups bring their id set from the seeding. The dispenser has to
                // step below the lowest of all of them before handing out its first one, or the
                // first group generated on the fly would take a number already taken on another
                // map —and then GetMobGroupById would return the wrong one—. The hand-placed ones
                // count the same: their ids start at -2,000,000 and are the lowest of all.
                long menor = ActorIds.PrimerMonstruo;
                foreach (var lista in _mapMobs.Values)
                {
                    foreach (var grupo in lista)
                    {
                        if (grupo.MobId < menor) menor = grupo.MobId;
                    }
                }
                ActorIds.ReservarMonstruosHasta(menor);
                timing?.Mark("reserve_ids");

                Console.WriteLine($"[MobSpawnManager] Loaded {count} persistent mobs across {_mapMobs.Count} maps from database.");
                if (bajoTecho > 0)
                {
                    Console.WriteLine($"[MobSpawnManager] {bajoTecho} groups discarded for being indoors, " +
                                      $"on top of a zaap or on an arena; {vetados.Count} maps vetoed.");
                }
                Console.WriteLine($"[MobSpawnManager] {incarnamTrimmed} Incarnam groups cut to the official sizes (1-4).");
                Console.WriteLine($"[MobSpawnManager] Group ids handed out down to {menor}; " +
                                  "the ones spawned on the fly carry on below.");
                Console.WriteLine($"[MobSpawnManager] {archmonsters} groups keep an archmonster " +
                                  $"({100.0 * archmonsters / Math.Max(1, count):0.0}% of them), one per map and one per zone.");
                Console.WriteLine($"[MobSpawnManager] {criminals} wanted criminals taken out of the groups; " +
                                  "each comes back in one group of its zone when the first map is loaded.");
                Console.WriteLine($"[MobSpawnManager] {wanted} groups keep a wanted monster " +
                                  $"({100.0 * wanted / Math.Max(1, count):0.0}% of them), one per map and one per zone.");
                if (beasts > 0)
                    Console.WriteLine($"[MobSpawnManager] {beasts} La Bête member(s) taken out of groups outside {LaBeteBasement}.");
                if (questOnly > 0)
                    Console.WriteLine($"[MobSpawnManager] {questOnly} quest monster(s) taken out of the wild groups.");
                if (strayBosses > 0)
                    Console.WriteLine($"[MobSpawnManager] {strayBosses} dungeon boss(es) taken out of the wild groups.");
                if (uniques > 0)
                {
                    Console.WriteLine($"[MobSpawnManager] {uniques} unique monster(s) swapped for their ordinary version; " +
                                      "each stands in one group of its maps once the first map is loaded.");
                }
                // The two numbers separately, not the subtraction. With one group placed and another removed the
                // subtraction gives zero and the line does not come out, which is exactly the start where it is most needed
                // to see that content/ has touched something.
                if (deLaMano.Puestos != 0 || deLaMano.Quitados != 0)
                {
                    Console.WriteLine($"[MobSpawnManager] From content/: {deLaMano.Puestos} group(s) " +
                                      $"placed by hand and {deLaMano.Quitados} removed.");
                }
            }
            _initialized = true;
        }

        /// <summary>
        /// Whether a monster currently exists in a live group on any map in a subarea.
        /// This deliberately reads the placed groups without asking GetMobsForMap, which may
        /// generate possible groups for an unvisited map and would turn a spawn possibility
        /// into a false live-presence claim.
        /// </summary>
        public static bool? IsMonsterAliveInSubarea(int monsterId, int subAreaId)
        {
            if (!_initialized || monsterId <= 0 || subAreaId <= 0) return null;
            var maps = DatabaseManager.MapsOfSubArea(subAreaId);
            if (maps.Count == 0) return null;

            lock (_candado)
            {
                if (subAreaId == _village.Area)
                    WithdrawInvaders(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                foreach (long mapId in maps)
                {
                    if (!_mapMobs.TryGetValue(mapId, out var groups)) continue;
                    if (groups.Any(group => group.Members.Any(member => member.Monster?.Id == monsterId)))
                        return true;
                }

                // We can conclude absence only after the spawner has loaded and the subarea
                // mapping was available. Empty/unmaterialized dynamic maps do not imply presence.
                return false;
            }
        }

        /// <summary>Where the boss groups are numbered from. Below the hand-written ones.</summary>
        private const long PrimerJefe = -3_000_000;

        /// <summary>
        /// Where the groups of the dungeon rooms that had none in the base are numbered from: past
        /// the bosses' stretch and above the missions', so no two ways of handing out ids meet.
        /// </summary>
        private const long FirstComposedRoom = -3_500_000;

        /// <summary>The members a dungeon room's group has: one leader and seven, as in the capture.</summary>
        public const int DungeonGroupSize = 8;

        /// <summary>The fewest monsters a dungeon room fights with: four, whoever comes in alone.</summary>
        public const int DungeonMinimum = 4;

        /// <summary>
        /// Every dungeon room with its group, composed once, the way the jalatós capture shows it.
        /// </summary>
        /// <remarks>
        /// Measured in <c>Mazmorras/mazmorra de los jalatós completa</c>, a Sacrier alone through
        /// the five rooms of dungeon 1:
        ///
        /// <list type="bullet">
        /// <item>each room has ONE group of eight -- a leader and seven -- and its jss carries the
        /// ones a team fights, by team size: 4 for 1 player (and up to 4), then 5, 6, 7 and 8,
        /// each the first N of the eight;</item>
        /// <item>the first four are four different monsters; in the boss room the boss leads and
        /// is there once;</item>
        /// <item>every monster of room k is at grade k: 1 to 5 over the five rooms, the boss at 5
        /// with the others;</item>
        /// <item>the solo player fought four in every room, the boss's included -- the player and
        /// fighters -1 to -4 in the jxg and the jzu.</item>
        /// </list>
        ///
        /// Who is in them is the dungeon's own: <c>Subareas.Monsters</c> of the room's subarea,
        /// the dungeon's bosses taken out, which for dungeon 1 is exactly the capture's
        /// {149, 134, 101, 148, 4822}. The base's MapMobs for these maps are the subarea's generic
        /// background -- two to four groups of one to eight, drawn at random -- and a room made of
        /// them was what left a solo player facing one monster in 574 of the 763 rooms.
        ///
        /// Runs BEFORE the layer written by hand, so a person can still move or remove a group
        /// from the editor without touching code.
        /// </remarks>
        private static int ComposeDungeonRooms()
        {
            if (!DungeonManager.IsLoaded) return 0;

            int composed = 0, bosses = 0, empty = 0;
            foreach (var dungeon in DungeonManager.All.Values)
            {
                if (dungeon.Rooms.Count == 0) continue;

                // What the base put in its rooms, for a room whose subarea lists nobody.
                var fallback = new List<int>();
                foreach (long room in dungeon.Rooms)
                {
                    if (!_mapMobs.TryGetValue(room, out var groups)) continue;
                    foreach (var member in groups.SelectMany(g => g.Members))
                        if (member.Monster != null && !fallback.Contains(member.Monster.Id)) fallback.Add(member.Monster.Id);
                }

                for (int index = 0; index < dungeon.Rooms.Count; index++)
                {
                    long room = dungeon.Rooms[index];
                    // A room only walked through keeps nobody, not even what the base put there.
                    if (dungeon.EmptyRooms.Contains(room)) { _mapMobs.Remove(room); empty++; continue; }
                    _mapMobs.TryGetValue(room, out var before);

                    // A colour room holds one group per colour (the Gelatinous Dimension).
                    if (dungeon.Colours != null)
                    {
                        int first = composed;
                        var colourGroups = ComposeColourRoom(dungeon, index,
                            k => before != null && k < before.Count ? before[k].MobId : FirstComposedRoom - first - k);
                        if (colourGroups.Count == 0) { empty++; continue; }
                        _mapMobs[room] = colourGroups;
                        composed += colourGroups.Count;
                        continue;
                    }

                    bool bossRoom = room == dungeon.LastRoom && dungeon.Bosses.Count > 0;
                    long id = bossRoom ? PrimerJefe - bosses
                            : before?.FirstOrDefault()?.MobId ?? FirstComposedRoom - composed;

                    var group = ComposeDungeonRoom(dungeon, index, fallback, id, before?.FirstOrDefault()?.CellId);
                    if (group == null) { empty++; continue; }

                    _mapMobs[room] = new List<MobGroup> { group };
                    composed++;
                    if (bossRoom) bosses++;
                }
            }

            Console.WriteLine($"[Dungeon] {composed} rooms composed at {DungeonGroupSize} ({bosses} with their boss); " +
                              $"{empty} with nobody to put in.");
            return bosses;
        }

        /// <summary>
        /// A dungeon room's group: its eight, from the dungeon's own monsters, the boss leading in
        /// the boss room. Null when there is nobody to put in it.
        /// </summary>
        /// <remarks>
        /// It stands where the base's first group of the room stood, unless nobody can stand there.
        /// The base seeded its groups on six fallback cells, inside a wall on one map in three, and
        /// <see cref="PlaceOnWalkableCells"/> only moves the base's own groups: a boss room's group
        /// takes a new id, so it stayed in the wall. The Fábrica de Malefíscof's machine room had
        /// Malefíscof and her seven on 350, outside the room, where nobody could see them, let alone
        /// click them to start the fight.
        /// </remarks>
        internal static MobGroup? ComposeDungeonRoom(DungeonManager.Dungeon dungeon, int index,
                                                    IReadOnlyList<int> fallback, long id, int? cell)
        {
            long room = dungeon.Rooms[index];
            if (dungeon.EmptyRooms.Contains(room)) return null;
            if (cell is int seeded && !MapManager.IsCellWalkable(room, seeded)) cell = null;
            // An adventure room (AdventureMode): its monsters and its boss at their adventure grade.
            bool adventure = AdventureMode.IsAdventureMap(room);
            if (dungeon.Lineups.TryGetValue(room, out var lineup))
            {
                var ordered = new List<MobMember>();
                foreach (var (monster, grade) in lineup)
                {
                    if (!_monsters.TryGetValue(monster, out var data) || grade < 1 || grade > data.Grades.Count)
                    {
                        Console.WriteLine($"[Dungeon] Room {room} needs monster {monster} at grade {grade}.");
                        return null;
                    }
                    ordered.Add(new MobMember { Monster = data, GradeIndex = grade - 1,
                        Level = data.Grades[grade - 1].Level, FixedGrade = true });
                }
                if (ordered.Count == 0) return null;
                return new MobGroup
                {
                    MobId = id,
                    CellId = cell ?? MiddleOfTheFloor(room),
                    Members = ordered,
                    Modular = true,
                    Sizes = dungeon.Sizes.TryGetValue(room, out var count) ? count : new[] { ordered.Count },
                };
            }
            if (dungeon.AloneRooms.TryGetValue(room, out var alone))
            {
                var them = alone.Where(m => _monsters.TryGetValue(m, out var d) && d.Grades.Count > 0)
                                .Select(m => MemberAt(_monsters[m], RoomGrade(index, dungeon.Rooms.Count))).ToList();
                if (them.Count == 0) return null;
                if (adventure) them = AtAdventureGrade(them);
                return new MobGroup
                {
                    MobId = id,
                    CellId = cell ?? MiddleOfTheFloor(room),
                    Members = them,
                    Modular = true,
                    Leaders = them.Count,
                };
            }
            bool bossRoom = room == dungeon.LastRoom && dungeon.Bosses.Count > 0;
            var roster = RoomRoster(dungeon, room, RosterOf(room), fallback, DungeonManager.IsBoss);

            // A room whose guide counts the monsters beside its boss (Dungeon.Sizes): its bosses
            // come on top of the largest count, so eight players meet nine. A room fought in waves
            // may count them on its waves' row instead (DimensionDungeons «waveSizes»), and may
            // keep its bosses for a later wave («bossInWave»): room for them on top of eight.
            bool bossAlone = bossRoom && dungeon.BossAlone;
            var (waveSizes, bossesWait) = bossRoom && !bossAlone ? DimensionDungeons.RoomOf(dungeon, room) : default;
            int[]? sizes = bossAlone ? null
                         : dungeon.Sizes.TryGetValue(room, out var written) ? written
                         : waveSizes?.ToArray();
            IReadOnlyList<int> bosses = bossRoom ? dungeon.Bosses : Array.Empty<int>();
            int waiting = bossesWait ? bosses.Distinct().Count() : 0;
            int capacity = sizes == null ? DungeonGroupSize + waiting : bosses.Distinct().Count() + sizes.Max();

            // A boss fought alone (DungeonManager.BossFightsAlone): his room is him and nobody else.
            var members = bossAlone
                ? ComposeRoom(Array.Empty<int>(), dungeon.Bosses, index, dungeon.Rooms.Count, room)
                : ComposeRoom(roster, bosses, index, dungeon.Rooms.Count, room,
                              QuarryOf(dungeon, room, bossRoom), capacity);
            if (members.Count == 0) return null;
            if (!bossRoom && !dungeon.WrittenRoster.ContainsKey(room)) RareGuest(room, id, members);
            if (adventure) members = AtAdventureGrade(members);
            int leading = members.TakeWhile(m => m.Monster != null && bosses.Contains(m.Monster.Id)).Count();

            return new MobGroup
            {
                MobId = id,
                CellId = cell ?? MiddleOfTheFloor(room),
                Members = members,
                Modular = true,
                Leaders = bossAlone ? members.Count : 0,
                Sizes = sizes,
                Apart = sizes == null ? 0 : leading,
                // Its bosses wait for their wave only if somebody is there to fight the first.
                Later = waiting > 0 && leading < members.Count ? leading : 0,
                // A dungeon room's group waits where the room puts it: it does not roam.
            };
        }

        /// <summary>
        /// The archmonster of a room's zone may stand there as in any other group of it (<see cref="Archimonsters.Thin"/>):
        /// one in ten, one of each at a time, in the place of the monster it is the rare version of. «L'Archi-monstre
        /// Doktopuss le Maléfique peut se trouver dans ces cavernes» (Dofus pour les noobs, «Caverne du Koulosse»).
        /// </summary>
        private static void RareGuest(long room, long id, List<MobMember> members)
        {
            var map = MapManager.GetMapInfo(room);
            if (map == null) return;
            var ids = members.Select(m => m.Monster?.Id ?? 0).ToList();
            Archimonsters.MayComeBack(map.SubAreaId, ids);
            Archimonsters.Thin(room, id, ids);
            for (int i = 0; i < ids.Count; i++)
                if (ids[i] != (members[i].Monster?.Id ?? 0) && _monsters.TryGetValue(ids[i], out var rare) && rare.Grades.Count > 0)
                    members[i] = MemberAt(rare, members[i].GradeIndex);
        }

        /// <summary>
        /// The groups of a colour dungeon's room (<see cref="DungeonManager.ColourRooms"/>): one per
        /// colour, in the colours' order, each with its colour in the majority however many come
        /// (<see cref="ColourRoster"/>), at the room's grade, spread over the room. Empty for a room
        /// with nobody to put in. «Dans chaque salle du donjon, il y a 4 groupes. Chaque groupe est
        /// composé de manière différente afin qu'il y ait un type de gelée majoritaire dans chacun
        /// des groupes» (Dofus pour les noobs, «Gelaxième Dimension»).
        /// </summary>
        internal static List<MobGroup> ComposeColourRoom(DungeonManager.Dungeon dungeon, int index, Func<int, long> idFor)
        {
            var groups = new List<MobGroup>();
            var rule = dungeon.Colours;
            if (rule == null || index < 0 || index >= dungeon.Rooms.Count) return groups;
            long room = dungeon.Rooms[index];
            if (dungeon.EmptyRooms.Contains(room)) return groups;

            var colours = rule.Monsters.Where(m => _monsters.TryGetValue(m, out var d) && d.Grades.Count > 0).ToList();
            var cells = SpreadCells(room, colours.Count);
            int grade = RoomGrade(index, dungeon.Rooms.Count);
            for (int k = 0; k < colours.Count; k++)
            {
                groups.Add(new MobGroup
                {
                    MobId = idFor(k),
                    CellId = cells[k],
                    Members = ColourRoster(colours, k).Select(m => MemberAt(_monsters[m], grade)).ToList(),
                    Modular = true,
                });
            }
            return groups;
        }

        /// <summary>
        /// The eight of the colour <paramref name="k"/>'s group, in their order: its colour first,
        /// second, fourth, sixth and eighth, one of each other colour between, so the first four,
        /// five, six, seven or eight that come in (<see cref="MembersFor"/>) always hold more of its
        /// colour than of any other. INFERRED: the guide gives no group's exact make-up.
        /// </summary>
        internal static List<int> ColourRoster(IReadOnlyList<int> colours, int k)
        {
            int colour = colours[k];
            var others = colours.Where((_, i) => i != k).ToList();
            var roster = new List<int>();
            int next = 0;
            for (int slot = 0; slot < DungeonGroupSize; slot++)
                roster.Add(slot is 2 or 4 or 6 && next < others.Count ? others[next++] : colour);
            return roster;
        }

        /// <summary>The monster a group opens with: a colour room's group's colour (<see cref="ColourRoster"/>).</summary>
        private static int LeadingMonster(MobGroup group) => group.Members.FirstOrDefault()?.Monster?.Id ?? 0;

        /// <summary>
        /// <paramref name="count"/> cells of a room for its groups: the middle of its floor first,
        /// then the free cells nearest to it at least <see cref="GroupSpacing"/> steps from the
        /// others, away from its NPCs. The same cells every time.
        /// </summary>
        private static List<int> SpreadCells(long room, int count)
        {
            int middle = MiddleOfTheFloor(room);
            var candidates = GetGroupCells(room).OrderBy(c => MapGeometry.Distance(c, middle)).ThenBy(c => c).ToList();
            var cells = new List<int>();
            foreach (int c in candidates)
            {
                if (cells.Count >= count) break;
                if (cells.All(o => MapGeometry.Distance(c, o) >= GroupSpacing)) cells.Add(c);
            }
            foreach (int c in candidates)
            {
                if (cells.Count >= count) break;
                if (!cells.Contains(c)) cells.Add(c);
            }
            while (cells.Count < count) cells.Add(middle);
            return cells;
        }

        /// <summary>
        /// The monsters a room's group must bring, once, right after its bosses: what a quest asks
        /// to beat there (<see cref="DungeonManager.Dungeon.Quarry"/>) and, in a dimension dungeon's
        /// boss room, the boss's own company (<see cref="DimensionDungeons.BesideTheBoss"/>): King
        /// Nidas's Bobolsa, whom his subarea does not list.
        /// </summary>
        internal static List<int>? QuarryOf(DungeonManager.Dungeon dungeon, long room, bool bossRoom)
        {
            var quarry = dungeon.Quarry.TryGetValue(room, out var written) ? new List<int>(written) : new List<int>();
            if (bossRoom)
                foreach (int monster in DimensionDungeons.BesideTheBoss(DimensionDungeons.RulesOf(dungeon)))
                    if (!quarry.Contains(monster)) quarry.Add(monster);
            return quarry.Count > 0 ? quarry : null;
        }

        /// <summary>
        /// Who a dungeon room's group is drawn from: what a person wrote for the room, or else its
        /// subarea's monsters, or else the base's own group; never the dungeon's bosses, whose room is
        /// the last, nor the monster a quest wants beaten in another of its rooms -- Dramak is the
        /// fourth auditorium's mini-boss and was leading the first's group.
        /// </summary>
        /// <remarks>
        /// Nor, unless a person wrote it, another dungeon's boss: the Count's subarea lists Klime,
        /// Missiz Frizz, Nileza and Sylargh with his own clockwork monsters, and they were standing in
        /// every one of his fifteen rooms.
        /// </remarks>
        internal static List<int> RoomRoster(DungeonManager.Dungeon dungeon, long room, IReadOnlyList<int> subarea,
                                             IReadOnlyList<int> fallback, Func<int, bool> isAnyBoss)
        {
            var bosses = new HashSet<int>(dungeon.Bosses);
            var elsewhere = dungeon.Quarry.Where(pair => pair.Key != room).SelectMany(pair => pair.Value).ToHashSet();
            bool Belongs(int m) => !bosses.Contains(m) && !elsewhere.Contains(m);

            if (dungeon.WrittenRoster.TryGetValue(room, out var written))
                return written.Where(Belongs).ToList();
            // Nor an archmonster: every monster of the roster is in the room once, and Koolich's Lair, whose
            // subarea lists one, had it in all of its six rooms at once. One may still come: RareGuest.
            bool Common(int m) => Belongs(m) && !isAnyBoss(m) && !Archimonsters.Is(m);
            var roster = subarea.Where(Common).ToList();
            if (roster.Count == 0) roster = fallback.Where(Common).ToList();
            return roster;
        }

        /// <summary>
        /// The walkable cell nearest the middle of a room's floor: where a room's group stands when
        /// the base gives it no cell of its own, or one nobody can stand on.
        /// </summary>
        /// <remarks>
        /// The map's centre cell is no use here: 280 is on the left edge of every map, and a room
        /// drawn to the right of it -- the Fábrica de Malefíscof's machine room -- had its group in
        /// the corner against the wall. The middle of the cells one can walk on is the room's own.
        /// </remarks>
        internal static int MiddleOfTheFloor(long room)
        {
            if (!MapManager.WalkableCells.TryGetValue(room, out var cells) || cells.Count == 0)
                return MapManager.GetNearestWalkableCell(room, Handlers.TeleportHandler.MapCentre);
            double x = 0, y = 0;
            foreach (int c in cells)
            {
                var (cx, cy) = MapGeometry.CellToPoint(c);
                x += cx; y += cy;
            }
            x /= cells.Count; y /= cells.Count;
            int best = cells.First();
            double nearest = double.MaxValue;
            foreach (int c in cells)
            {
                var (cx, cy) = MapGeometry.CellToPoint(c);
                double d = (cx - x) * (cx - x) + (cy - y) * (cy - y);
                if (d < nearest) { nearest = d; best = c; }
            }
            return best;
        }

        /// <summary>
        /// The eight of a dungeon room, in their order: the bosses first, at their top grade and
        /// never twice; then every monster of the roster once, so the four a solo player fights are
        /// four different ones; then the roster again, drawn, up to eight. All but the bosses at
        /// the room's grade. Seeded by the map, so a room is the same each time it is composed.
        /// After the bosses and before the roster, once and at the room's grade, the monsters a
        /// quest asks to beat in this room (<see cref="DungeonManager.Dungeon.Quarry"/>): Dramak in
        /// his fourth auditorium. <paramref name="capacity"/> is eight but for a room whose guide
        /// counts the monsters beside its boss (<see cref="DungeonManager.Dungeon.Sizes"/>): its
        /// bosses and its largest count.
        /// </summary>
        internal static List<MobMember> ComposeRoom(IReadOnlyList<int> roster, IReadOnlyList<int> bosses,
                                                    int room, int rooms, long seed,
                                                    IReadOnlyList<int>? quarry = null,
                                                    int capacity = DungeonGroupSize)
        {
            var dice = new Random(unchecked((int)(seed ^ (seed >> 32))));
            var members = new List<MobMember>();

            foreach (int boss in bosses.Distinct())
            {
                if (members.Count >= capacity) break;
                if (!_monsters.TryGetValue(boss, out var data) || data.Grades.Count == 0)
                {
                    Console.WriteLine($"[Dungeon] Boss {boss} is not in the database.");
                    continue;
                }
                members.Add(MemberAt(data, int.MaxValue));
            }

            var wanted = new HashSet<int>();
            foreach (int monster in (quarry ?? Array.Empty<int>()).Distinct())
            {
                if (members.Count >= capacity || bosses.Contains(monster)) continue;
                if (!_monsters.TryGetValue(monster, out var data) || data.Grades.Count == 0) continue;
                members.Add(MemberAt(data, RoomGrade(room, rooms)));
                wanted.Add(monster);
            }

            var species = roster.Distinct().Where(m => !wanted.Contains(m))
                                .Where(m => _monsters.TryGetValue(m, out var d) && d.Grades.Count > 0)
                                .OrderBy(m => m).ToList();
            var order = species.OrderBy(_ => dice.Next()).ToList();
            foreach (int monster in order)
            {
                if (members.Count >= capacity) break;
                members.Add(MemberAt(_monsters[monster], RoomGrade(room, rooms)));
            }
            while (members.Count < capacity && order.Count > 0)
                members.Add(MemberAt(_monsters[order[dice.Next(order.Count)]], RoomGrade(room, rooms)));

            return members;
        }

        /// <summary>
        /// The members at their adventure grade, the ones that have one (<see cref="AdventureMode"/>):
        /// an adventure room's, boss included. The others are left as they are.
        /// </summary>
        internal static List<MobMember> AtAdventureGrade(IEnumerable<MobMember> members)
            => members.Select(member => AdventureMode.AdventureGradeIndex(member.Monster) is int grade
                    ? new MobMember { Monster = member.Monster, GradeIndex = grade, Level = member.Monster.Grades[grade].Level }
                    : member).ToList();

        /// <summary>
        /// The grade of a room's monsters, 0-based: the rooms spread over the five grades so the
        /// first is at the lowest and the last at the highest -- rooms 1 to 5 at grades 1 to 5 in
        /// the capture. A dungeon of one room is all top grade. How Ankama spreads the rooms of a
        /// dungeon with more or fewer than five is not measured; this is the linear reading.
        /// </summary>
        internal static int RoomGrade(int room, int rooms)
        {
            int top = MobMember.MaxGradesPerMonster - 1;
            if (rooms <= 1) return top;
            return (int)Math.Round((double)Math.Clamp(room, 0, rooms - 1) * top / (rooms - 1), MidpointRounding.AwayFromZero);
        }

        /// <summary>A monster at a grade, brought down to the ones it has; its level from that grade.</summary>
        private static MobMember MemberAt(MonsterData data, int grade)
        {
            int index = Math.Clamp(grade, 0, Math.Min(data.Grades.Count, MobMember.MaxGradesPerMonster) - 1);
            return new MobMember { Monster = data, GradeIndex = index, Level = data.Grades[index].Level };
        }

        /// <summary>The monsters of a map's subarea, as <c>Subareas.Monsters</c> lists them.</summary>
        public static IReadOnlyList<int> RosterOfMap(long mapId) => RosterOf(mapId);

        private static IReadOnlyList<int> RosterOf(long mapId)
        {
            var info = MapManager.GetMapInfo(mapId);
            if (info == null) return Array.Empty<int>();
            return _subareaRosters.TryGetValue(info.SubAreaId, out var roster) ? roster : Array.Empty<int>();
        }

        private static Dictionary<int, List<int>> _subareaRosters = new Dictionary<int, List<int>>();

        /// <summary>The Kanojedo's punching bag: placed by hand there and in the dojo, never met in the wild.</summary>
        internal const int PunchingBag = 494;

        /// <summary>
        /// The five training punchbags (Vil Smisse, Shadow, Scampihorse, Sylargh, Pink Skull: 3588 to 3592).
        /// The Milifutaie subarea (482) roster lists them, and the generated groups mixed them in with
        /// the zone's piwis and arachnids, so several stood in the open. Like the Kanojedo's one, they
        /// are never met in a wandering group.
        /// </summary>
        internal static bool IsTrainingBag(int monster) => monster is >= 3588 and <= 3592;

        /// <summary>La Bête, the vaccine quest's boss: its only home is Albert Pess's cellar.</summary>
        internal const int LaBete = 2911;

        /// <summary>The cellar under Albert Pess's house, where «Los monólogos de la vacuna» fights La Bête.</summary>
        internal const long LaBeteBasement = 54535201;

        /// <summary>
        /// Whether a subarea's roster may put a monster in its groups. The tables list the punching
        /// bag in Amakna's subareas, and it came out, level 100 and ten thousand life points, among
        /// the level-13 monsters of an ordinary map. A criminal of a wanted poster is placed apart.
        /// La Bête is in Frigost Village's roster and in hundreds of map groups, but only belongs in
        /// the quest's cellar.
        /// </summary>
        internal static bool Roams(int monster) => Roams(0, monster);

        /// <summary>The same rule for a group on a known map: La Bête only survives in its cellar.</summary>
        internal static bool Roams(long mapId, int monster)
            => monster != PunchingBag
               && !IsTrainingBag(monster)
               && !WantedPosters.Is(monster)
               && !VictoryRespawnGates.Reserves(monster)
               && (monster != LaBete || mapId == LaBeteBasement);

        /// <summary>
        /// Whether a member of a group the database seeds on that map is a quest's monster that
        /// does not belong there. The subarea rosters name the creatures a quest or an event brings
        /// out (m_flags IsQuestMonster), and the generated groups took them in with the zone's own:
        /// the Shoon Mine's groups held its quest's level-140 monsters, and the Katigger and the
        /// Faded Stunted Rat stood in hundreds of maps. A quest gives its fights by its own spawns and
        /// NPC fights. Kept: the dungeon rooms, whose rosters are their quests' rooms too; an
        /// event's guests (<see cref="EventGuests"/>), which their event shows and hides; and La
        /// Bête in its cellar.
        /// </summary>
        internal static bool QuestOnly(long mapId, int monster)
            => MonsterFlags.IsQuest(monster)
               && !DungeonManager.IsRoom(mapId)
               && !EventGuests.IsGuest(monster)
               && !(monster == LaBete && mapId == LaBeteBasement);

        /// <summary>
        /// Whether a monster is a dungeon's boss standing away from its dungeon: on a map of a
        /// subarea none of its rooms belong to. A few subarea rosters name the boss of the dungeon
        /// that opens beside them -- the Crackler Mountain foothills list the Maxiloubo, the boss of
        /// its lair -- and the generated groups were led by him in the open.
        /// </summary>
        internal static bool BossOutsideItsDungeon(long mapId, int monster)
            => !DungeonManager.IsRoom(mapId) && DungeonManager.BossAwayFromItsDungeons(monster, mapId);

        /// <summary>
        /// The subarea roster entries that may stand in a generated group: only living templates
        /// that pass <see cref="Roams"/>. An empty result means the subarea has nothing to spawn;
        /// callers must skip it, never retry with the unfiltered roster.
        /// </summary>
        internal static List<int> RoamingRoster(
            IEnumerable<int> roster, IReadOnlyDictionary<int, MonsterData> monsters)
            => roster.Where(id => monsters.ContainsKey(id) && Roams(id)).ToList();

        /// <summary>Who lives in each subarea: <c>Subareas.Monsters</c>, a JSON <c>{"Array":[...]}</c>.</summary>
        internal static Dictionary<int, List<int>> LoadSubareaRosters(SqliteConnection connection)
        {
            var rosters = new Dictionary<int, List<int>>();
            try
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Id, Monsters FROM Subareas;";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (reader.IsDBNull(1)) continue;
                    using var doc = System.Text.Json.JsonDocument.Parse(reader.GetString(1));
                    var array = doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                                doc.RootElement.TryGetProperty("Array", out var inner) ? inner : doc.RootElement;
                    if (array.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                    rosters[reader.GetInt32(0)] = array.EnumerateArray()
                        .Where(e => e.ValueKind == System.Text.Json.JsonValueKind.Number)
                        .Select(e => e.GetInt32())
                        .Where(id => Roams(id))
                        .ToList();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MobSpawnManager] Could not read the subareas' monsters: {ex.Message}");
            }
            return rosters;
        }

        /// <summary>
        /// A dungeon room's group again, after it was beaten: the same composition, under a new
        /// id. Null for a map that is not a dungeon room, or one with nobody to put in it.
        /// </summary>
        public static MobGroup? RecomposeDungeonRoom(long mapId)
        {
            var dungeon = DungeonManager.OfRoom(mapId);
            if (dungeon == null) return null;

            lock (_candado)
            {
                // A colour room: the beaten colour comes back beside the others, where it stood.
                if (dungeon.Colours != null)
                {
                    _mapMobs.TryGetValue(mapId, out var standing);
                    standing ??= new List<MobGroup>();
                    var present = standing.Select(LeadingMonster).ToHashSet();
                    var missing = ComposeColourRoom(dungeon, dungeon.Rooms.IndexOf(mapId), _ => 0)
                                    .Where(g => !present.Contains(LeadingMonster(g))).ToList();
                    if (missing.Count == 0) return null;
                    foreach (var back in missing)
                    {
                        back.MobId = ActorIds.NuevoMonstruo();
                        standing.Add(back);
                    }
                    _mapMobs[mapId] = standing;
                    return missing[0];
                }

                var group = ComposeDungeonRoom(dungeon, dungeon.Rooms.IndexOf(mapId), Array.Empty<int>(),
                                               ActorIds.NuevoMonstruo(), null);
                if (group == null) return null;
                _mapMobs[mapId] = new List<MobGroup> { group };
                return group;
            }
        }

        /// <summary>
        /// Who of a group comes into a fight: all of an ordinary group; of a dungeon room's, the
        /// first <c>clamp(fighters, 4, 8)</c> -- four for a player alone, one more each from the
        /// fifth, as the jss's alternatives say; never fewer than its <see cref="MobGroup.Leaders"/>.
        /// A room whose guide counts the monsters beside its boss (<see cref="MobGroup.Sizes"/>)
        /// brings its <see cref="MobGroup.Apart"/> bosses and that many more.
        /// A boss of <see cref="MonsterPartyGrades"/> comes at the grade of that many fighters.
        /// A room that keeps its bosses for a later wave (<see cref="MobGroup.Later"/>) brings
        /// the same count without them: that many more, or the first clamp(fighters, 4, 8) after
        /// them (<see cref="WaitingFor"/> gives them).
        /// </summary>
        public static List<MobMember> MembersFor(MobGroup group, int fighters)
            => !group.Modular
                ? group.Members
                : group.Later > 0
                ? group.Members.Skip(group.Later).Take(SizeFor(group, fighters) - group.Apart)
                    .Select(member => ForParty(member, fighters)).ToList()
                : group.Members.Take(Math.Max(group.Leaders, SizeFor(group, fighters)))
                    .Select(member => ForParty(member, fighters)).ToList();

        /// <summary>
        /// The bosses a dungeon room's group keeps out of the first wave for a later one
        /// (<see cref="MobGroup.Later"/>), as they fight that many fighters: at the grade
        /// <see cref="MembersFor"/> would have given them. Empty for any other group.
        /// </summary>
        public static List<MobMember> WaitingFor(MobGroup group, int fighters)
            => group.Modular
                ? group.Members.Take(group.Later).Select(member => ForParty(member, fighters)).ToList()
                : new List<MobMember>();

        /// <summary>
        /// Every member of a dungeon room's group at the grade it fights that many fighters at
        /// (<see cref="MembersFor"/>): what a room fought in waves draws its later waves from, so
        /// that they come at its first one's level. Dofus pour les noobs gives La Source's
        /// advanced wave dungeons one level by party size, 200 up to four characters to 212 for
        /// eight, not one a wave. The group's own members for any other group.
        /// </summary>
        public static List<MobMember> PartyGraded(MobGroup group, int fighters)
            => group.Modular ? group.Members.Select(member => ForParty(member, fighters)).ToList() : group.Members;

        /// <summary>How many of a dungeon room's group fight that many fighters, before its leaders.</summary>
        private static int SizeFor(MobGroup group, int fighters)
            => group.Sizes is { Count: > 0 } sizes
                ? group.Apart + sizes[Math.Clamp(fighters, 1, sizes.Count) - 1]
                : Math.Clamp(fighters, DungeonMinimum, DungeonGroupSize);

        /// <summary>
        /// The member as it fights a party of <paramref name="fighters"/>: itself, unless its grade
        /// follows the party. A member at its adventure grade keeps it: the party grades are the
        /// advanced mode's (<see cref="AdventureMode.PartyGrades"/>), and never reach that grade.
        /// </summary>
        private static MobMember ForParty(MobMember member, int fighters)
        {
            if (member.FixedGrade || member.Monster == null
                || AdventureMode.AdventureGradeIndex(member.Monster) == member.GradeIndex
                || MonsterPartyGrades.GradeFor(member.Monster.Id, fighters, AdventureMode.PartyGrades(member.Monster)) is not int grade
                || grade == member.GradeIndex)
                return member;
            return new MobMember { Monster = member.Monster, GradeIndex = grade, Level = member.Monster.Grades[grade].Level };
        }


        /// <summary>
        /// Places the groups a person has decided and removes the ones they decided to remove.
        /// </summary>
        /// <remarks>
        /// The base's 38,744 groups are Ankama's placement and are regenerated with it, so
        /// neither adding nor removing can be done there: the work would disappear the next time
        /// someone remade the base, without warning. That is why this goes in <c>content/</c>, in text and
        /// versioned.
        ///
        /// The removed ones are deleted AFTER the base has been loaded on purpose. The other way round the list of
        /// tombstones would have to be checked inside the reading loop, and that list is empty almost
        /// always: this way it is paid once per tombstone instead of 38,744 times for nothing.
        ///
        /// Each member's level is not written: it comes from the monster and the grade, which is where
        /// it comes from for the base's ones. Storing it would be a second copy of a derived number.
        ///
        /// <paramref name="running"/> says the world is up (<see cref="ReloadWritten(string)"/>): a
        /// group taken off then lets its criminal, its unique and its rare monsters go, as a beaten
        /// one does, and it leaves the groups the world loaded too.
        ///
        /// Returns the two numbers, for the log.
        /// </remarks>
        private static (int Puestos, int Quitados) AplicarLosEscritos(WrittenGroups escritos, bool running)
        {
            int puestos = 0, quitados = 0;

            try
            {
                foreach (var clave in escritos.ErasedKeys)
                {
                    _mapMobs.TryGetValue(clave.MapId, out var aqui);
                    SetAside(clave.MapId, clave.GroupId, aqui, running);
                    if (running && _asLoaded.TryGetValue(clave.MapId, out var cargados))
                        cargados.RemoveAll(grupo => grupo.MobId == clave.GroupId);
                    if (aqui == null) continue;
                    quitados += running ? TakeOff(clave.MapId, aqui, clave.GroupId)
                                        : TakeOffAtLoad(clave.MapId, aqui, clave.GroupId);
                }

                foreach (var escrito in escritos.Values)
                {
                    var grupo = new MobGroup
                    {
                        MobId = escrito.GroupId,
                        CellId = escrito.Cell,
                        Orientation = escrito.Orientation,
                        PlayerTurn = escrito.PlayerTurn,
                        Modular = escrito.Modular,
                        Criterion = escrito.Criterion ?? "",
                        WinItems = escrito.WinItems ?? Array.Empty<int>(),
                        Allies = escrito.Allies.Select(a => (a.MonsterId, a.Grade)).ToList(),
                    };

                    var writtenMonsterIds = escrito.Members.Select(member => member.MonsterId).ToArray();
                    var keptRareMembers = DungeonManager.IsRoom(escrito.MapId)
                        ? Enumerable.Range(0, writtenMonsterIds.Length).ToHashSet()
                        : RareMonsters.FilterGroupMemberIndices(writtenMonsterIds, _rand.NextDouble).ToHashSet();
                    for (int i = 0; i < escrito.Members.Count; i++)
                    {
                        if (!keptRareMembers.Contains(i)) continue;
                        var miembro = escrito.Members[i];
                        if (!_monsters.TryGetValue(miembro.MonsterId, out var datos))
                        {
                            Console.WriteLine($"[MobSpawnManager] Group {escrito.GroupId} asks for " +
                                              $"monster {miembro.MonsterId}, which is not in the database.");
                            continue;
                        }

                        // Any grade the monster declares: the level 200 Puch Ingball travels as grade 6
                        // in the kanojedo captures and the client draws it, and the quest monsters that
                        // grow with the character go up to the tenth. The cap of five stays for the
                        // generated ones, which is where it was measured.
                        int grado = Math.Clamp(miembro.Grade, 0,
                                               datos.Grades.Count - 1);
                        grupo.Members.Add(new MobMember
                        {
                            Monster = datos,
                            GradeIndex = grado,
                            Level = grado < datos.Grades.Count ? datos.Grades[grado].Level : 1,
                        });
                    }

                    // A group with nobody inside is not placed: the client draws an empty group and
                    // attacking it opens a fight without enemies that cannot be left.
                    if (grupo.Members.Count == 0) continue;

                    if (!_mapMobs.TryGetValue(escrito.MapId, out var aqui))
                    {
                        aqui = new List<MobGroup>();
                        _mapMobs[escrito.MapId] = aqui;
                    }

                    // One written for a banned map is placed all the same, and on purpose: the ban is a
                    // rule about what Ankama placed on its own, not about what someone places
                    // here knowingly.
                    SetAside(escrito.MapId, escrito.GroupId, aqui, running);
                    if (running) TakeOff(escrito.MapId, aqui, escrito.GroupId);
                    else TakeOffAtLoad(escrito.MapId, aqui, escrito.GroupId);
                    aqui.Add(grupo);
                    _placedByFile.Add((escrito.MapId, escrito.GroupId));
                    puestos++;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MobSpawnManager] The written groups could not be applied: {ex.Message}");
            }

            return (puestos, quitados);
        }

        /// <summary>The written groups of a file; none when it cannot be read.</summary>
        private static WrittenGroups LoadWritten(string path)
        {
            try
            {
                return Jondo.Unity.World.Content.MobGroupContent.Load(path, Console.WriteLine);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MobSpawnManager] The written groups could not be read: {ex.Message}");
                return new WrittenGroups();
            }
        }

        /// <summary>
        /// Keeps, the first time the file takes it off, the world's group it erases or writes over, as
        /// a start loads it: at the start the map's own; with the world running the copy the world
        /// loaded -- the one on the map may carry a criminal or a unique that is not its own.
        /// </summary>
        private static void SetAside(long mapId, long groupId, List<MobGroup>? here, bool running)
        {
            if (_erasedByFile.ContainsKey((mapId, groupId))) return;
            var from = running ? (_asLoaded.TryGetValue(mapId, out var loaded) ? loaded : null) : here;
            var original = from?.FirstOrDefault(g => g.MobId == groupId);
            if (original != null) _erasedByFile[(mapId, groupId)] = CloneOf(original);
        }

        private static Random _rand = new Random();

        /// <summary>
        /// A map's groups, in a SEPARATE list.
        ///
        /// It used to return the inner list as is, and whoever received it walked it already outside the
        /// lock: the jpv of a map load, the jss of an entry, the group lookup on
        /// attacking. Meanwhile, another player winning his fight on that same map did a
        /// RemoveAll and an Add on that same list, and the first one's foreach died with a
        /// «Collection was modified» that the retired map loader's try/catch swallowed without a word:
        /// the jpv did not go out, and the player entered an empty map —without his character, without NPCs and without
        /// monsters— with no error anywhere.
        ///
        /// The MobGroups inside are still the same objects; what is copied is the list.
        /// </summary>
        public static List<MobGroup> GetMobsForMap(long mapId)
        {
            lock (_candado)
            {
                // The wanted criminals that may come back, back in a group of their zone.
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                PlaceCriminals(now);
                if (InRetreat(mapId)) WithdrawInvaders(now);

                // And the unique monsters that are standing nowhere, each in a group of its maps.
                PlaceUniques();

                // A map with written groups that has been emptied stays empty: what fills a map on
                // the fly is for maps that have none written (GetSpawnableMonsterIds). Where a beaten
                // group is replaced, its fight already put one back; where it is not -- a dream room,
                // a guild raid's floor --, refilling the map with the subarea's monsters undid the
                // clearing, and the Gigalodón's first floor could never be cleared.
                if (_mapMobs.TryGetValue(mapId, out var mobs)
                    && (mobs.Count > 0 || _emptiedByHand.Contains(mapId)
                        || (_asLoaded.TryGetValue(mapId, out var written) && written.Count > 0)))
                {
                    DressForEvents(mapId, mobs);
                    return new List<MobGroup>(mobs);
                }

                if (InRetreat(mapId)) return new List<MobGroup>();
                mobs = GenerateDynamicMobsForMap(mapId);
                _mapMobs[mapId] = mobs;
                DressForEvents(mapId, mobs);
                return new List<MobGroup>(mobs);
            }
        }

        internal static MapInfo? NearestArchmonster(GameSession session)
        {
            var origin = MapManager.GetMapInfo(session.MapId)
                ?? throw new InvalidOperationException($"Unknown map {session.MapId} for archmonster detection.");
            lock (_candado)
            {
                return _mapMobs.Where(pair => MapManager.GetMapInfo(pair.Key)?.SubAreaId == origin.SubAreaId
                    && pair.Value.Any(group =>
                        !Handlers.FightHandler.IsGroupFighting(group.MobId)
                        && SeenBy(session, group, pair.Key)
                        && group.Members.Any(member => Archimonsters.Is(member.Monster.Id))))
                    .Select(pair => MapManager.GetMapInfo(pair.Key))
                    .OfType<MapInfo>()
                    .OrderBy(map => Math.Abs((long)map.PosX - origin.PosX) + Math.Abs((long)map.PosY - origin.PosY))
                    .ThenBy(map => map.MapId)
                    .FirstOrDefault();
            }
        }

        /// <summary>
        /// The yearly events' monsters in this map's groups, or back out of them when their event
        /// closed (<see cref="EventGuests"/>). Never in a dungeon room. Under the lock.
        /// </summary>
        private static void DressForEvents(long mapId, List<MobGroup> mobs)
        {
            if (mobs.Count == 0 || DungeonManager.IsRoom(mapId)) return;
            int area = Interactives.AreaOfSubArea(MapManager.GetMapInfo(mapId)?.SubAreaId ?? 0);
            EventGuests.Dress(mobs, area, EventSettings.Current,
                id => _monsters.TryGetValue(id, out var data) ? data : null,
                Handlers.FightHandler.IsGroupFighting,
                criterion => SeasonalEvents.IsOn(criterion, Almanax.Clock()),
                id => !UniqueMonsters.Is(id) && !WantedPosters.Is(id),
                () => GetSpawnableMonsterIds(mapId));
        }

        /// <summary>
        /// Which monsters can come out on a map that has no written groups.
        ///
        /// Those of its zone, and nobody else. Before, this returned a fixed list of pios —491, 492, 493,
        /// 463 and the 234x— for any map in the world, so at the foot of Frigost's clepsydra
        /// tower, which has no groups in the table, Astrub pios came out. And inside the
        /// haven bag too.
        ///
        /// The zone is known by the map's subzone, and what lives in it by the groups that are
        /// written on the other maps of that same subzone: 12,907 maps have them, so
        /// there is almost always somewhere to take it from. If there is not, nobody comes out, which is better than bringing out
        /// whoever does not belong.
        ///
        /// A group only some see, or one a quest brought out, is not the zone's: its monsters drawn into a
        /// wild group stood there for everybody, as the time elementals of quest 2064 did in Astrub.
        /// </summary>
        private static List<int> GetSpawnableMonsterIds(long mapId)
        {
            var map = MapManager.GetMapInfo(mapId);
            if (map == null) return new List<int>();

            // The temporary wild slot must not be sampled twice, or become the only
            // permanent resident of a small area. Draw its regular residents first.
            if (_incarnam.Contains(mapId) && OsatopiaSeason.WildArea(map.SubAreaId)
                && !DungeonManager.IsRoom(mapId) && _subareaRosters.TryGetValue(OsatopiaSeason.Habitat(map.SubAreaId), out var regular))
                return regular.Where(id => id != OsatopiaSeason.Wild && _monsters.ContainsKey(id)).ToList();
            if (_bySubArea.TryGetValue(map.SubAreaId, out var vecinos)) return WithoutQuestMonsters(mapId, vecinos);

            var salida = new List<int>();
            foreach (var otro in _mapMobs)
            {
                var suyo = MapManager.GetMapInfo(otro.Key);
                if (suyo == null || suyo.SubAreaId != map.SubAreaId) continue;

                foreach (var grupo in otro.Value)
                {
                    if (grupo.QuestSpawn || !string.IsNullOrWhiteSpace(grupo.Criterion)) continue;
                    foreach (var miembro in grupo.Members)
                    {
                        if (miembro.Monster != null && !salida.Contains(miembro.Monster.Id))
                        {
                            salida.Add(miembro.Monster.Id);
                        }
                    }
                }
            }

            _bySubArea[map.SubAreaId] = salida;
            return WithoutQuestMonsters(mapId, salida);
        }

        /// <summary>The rule of the groups read at start (<see cref="QuestOnly"/>), for the ones drawn later.</summary>
        private static List<int> WithoutQuestMonsters(long mapId, List<int> monsters)
            => monsters.Where(monster => !QuestOnly(mapId, monster)).ToList();

        /// <summary>Each subzone's monsters, which are worked out once and kept.</summary>
        private static readonly Dictionary<int, List<int>> _bySubArea = new Dictionary<int, List<int>>();

        internal static MobGroup? BuildRandomGroup(long mapId, List<int> availableMonsters, List<int> validCells, HashSet<int> usedCells)
        {
            // A subarea's pool is made of the groups of its maps, those placed by hand too: the bags of the
            // Kanojedo of Astrub came out among the piwis of its streets. A group drawn now has none of them.
            if (availableMonsters.Any(id => !Roams(mapId, id))) availableMonsters = availableMonsters.Where(id => Roams(mapId, id)).ToList();
            if (availableMonsters.Count == 0 || validCells.Count == 0) return null;

            int cellId = validCells[_rand.Next(validCells.Count)];
            int attempts = 0;
            while (usedCells.Contains(cellId) && attempts++ < validCells.Count)
            {
                cellId = validCells[_rand.Next(validCells.Count)];
            }
            if (usedCells.Contains(cellId)) return null;
            usedCells.Add(cellId);

            var group = new MobGroup
            {
                MobId = ActorIds.NuevoMonstruo(),
                CellId = cellId,
                OnTheFly = true,
                CanRoam = true,
            };

            int groupSize = _incarnam.Contains(mapId)
                ? IncarnamGroupSize(_rand.Next(IncarnamGroupRolls))   // measured on the official server
                : _rand.Next(1, 9);                   // 1 to 8 elsewhere: not measured yet
            var ids = new List<int>(groupSize);
            for (int m = 0; m < groupSize; m++) ids.Add(availableMonsters[_rand.Next(availableMonsters.Count)]);

            // The archmonster and wanted monster rules hold for a group that comes out now as for
            // the ones read at start: the subarea's roster holds the one that stood there, and drawn
            // freely a group could have it two and three times over. And one of the subarea's that
            // is up -- standing nowhere, its respawn time over -- may come back, and stays without
            // a draw.
            var map = MapManager.GetMapInfo(mapId);
            if (map != null)
            {
                Archimonsters.MayComeBack(map.SubAreaId, ids);
                WantedMonsters.MayComeBack(map.SubAreaId, ids);
            }
            Archimonsters.Thin(mapId, group.MobId, ids, draw: false);
            WantedMonsters.Thin(mapId, group.MobId, ids, draw: false);

            // Nor a unique monster: it stands in the one group PlaceUniques gives it.
            UniqueMonsters.Strip(ids);

            // And no criminal: each stands in one group of his zone, and that one is chosen by
            // PlaceCriminals, not drawn from the roster.
            WantedPosters.Strip(ids);
            if (!DungeonManager.IsRoom(mapId))
            {
                ids = RareMonsters.FilterGroupMemberIndices(ids, _rand.NextDouble)
                    .Select(index => ids[index])
                    .ToList();
            }

            foreach (int monsterId in ids)
            {
                if (!_monsters.TryGetValue(monsterId, out var mData)) continue;
                int gradeIdx = 0;
                int lvl = 1;
                if (mData.Grades.Count > 0)
                {
                    // Only the first five. The grade that travels to the client goes from 1 to 5 and no
                    // monster in the real captures goes beyond that, but our data brings
                    // monsters with six, ten and even twenty grades. Picking one of the higher
                    // ones sent a grade the client cannot resolve, and that group
                    // was left without information on hovering over it.
                    // On an adventure map, its adventure grade (AdventureMode).
                    gradeIdx = AdventureMode.GradeOn(mapId, mData)
                               ?? _rand.Next(Math.Min(mData.Grades.Count, MobMember.MaxGradesPerMonster));
                    lvl = mData.Grades[gradeIdx].Level;
                }

                group.Members.Add(new MobMember
                {
                    Monster = mData,
                    GradeIndex = gradeIdx,
                    Level = lvl
                });
            }

            TryOsatopiaWild(mapId, group);
            return group.Members.Count == 0 ? null : group;
        }

        // Applied only to ordinary groups, after sizing and before any written
        // or quest-specific groups. No mutation of MapMobs or of a spawned group.
        private static void TryOsatopiaWild(long mapId, MobGroup group)
        {
            if (!OsatopiaSeason.Enabled || DungeonManager.IsRoom(mapId)) return;
            var map = MapManager.GetMapInfo(mapId);
            if (map == null || !_monsters.TryGetValue(OsatopiaSeason.WildFor(map.SubAreaId), out var wild)
                || !_subareaRosters.TryGetValue(OsatopiaSeason.Habitat(map.SubAreaId), out var regular)) return;
            // These five opponents have their own combat grades and proof drops.
            // One ticket alongside the regular residents for a lone, non-quest spawn.
            if (!group.QuestSpawn && group.Members.Count == 1 &&
                OsatopiaTrack.Opponent(map.SubAreaId) is > 0 and var opponent &&
                regular.Contains(group.Members[0].Monster.Id) &&
                _monsters.TryGetValue(opponent, out var unique) && unique.Grades.Count > 0 &&
                _rand.Next(regular.Count + 2) == 0)
            {
                group.Members[0] = MemberAt(unique, group.Members[0].GradeIndex);
                return;
            }
            RollOsatopiaWild(group, regular, wild, _rand.Next);
        }

        // Jondo gives every species one ticket per normal slot. This is a local
        // spawn policy, independent of the historical 50% capture roll on victory.
        internal static void RollOsatopiaWild(MobGroup group, IReadOnlyList<int> regular,
                                              MonsterData wild, Func<int,int> next)
        {
            if (group.QuestSpawn || regular.Count == 0 || !OsatopiaSeason.IsWild(wild.Id)
                || wild.Grades.Count == 0 || group.Members.Any(m => m.Monster.Id == wild.Id)) return;
            for (int i = 0; i < group.Members.Count; i++)
            {
                var member = group.Members[i];
                if (!regular.Contains(member.Monster.Id) || next(regular.Count + 1) != 0) continue;
                group.Members[i] = MemberAt(wild, member.GradeIndex);
            }
        }

        private static List<MobGroup> GenerateDynamicMobsForMap(long mapId)
        {
            var result = new List<MobGroup>();
            if (_monsters.Count == 0) return result;

            // INDOORS AND ON TOP OF A ZAAP NOBODY IS PLACED, same as on loading. Without this
            // line the ban bit its own tail, and that is the whole explanation of the creature inside the
            // blacksmiths' workshop and of the ones that came out on top of the Astrub zaap:
            //
            //   on start the base's groups of the 3,472 banned maps are discarded
            //     -> those maps are left WITHOUT A KEY in _mapMobs
            //       -> GetMobsForMap finds nothing and takes them for empty maps
            //         -> it repopulates them on the fly with 2 to 4 groups of the subzone
            //
            // So removing the groups was exactly what caused others to appear.
            // The first one to enter any of those 3,472 maps found them.
            //
            // It goes IN HERE and not in GetMobsForMap on purpose: the groups written by hand do
            // ignore the ban -that is what they are for- and already live in _mapMobs, so checking it higher
            // up would hide them. With the check here, an indoor quest group is
            // still served, and when the player kills it the map stays empty instead of
            // filling up again with creatures of the zone.
            if (_vetados.Contains(mapId)) return result;

            // In the haven bag one fights nobody: it is one's home.
            if (Merkasako.IsHavenBag(mapId)) return result;

            // A dungeon room is its own composition, not the subarea's background.
            if (DungeonManager.IsLoaded && DungeonManager.IsRoom(mapId))
            {
                var dungeon = DungeonManager.OfRoom(mapId)!;
                if (dungeon.Colours != null)
                {
                    result.AddRange(ComposeColourRoom(dungeon, dungeon.Rooms.IndexOf(mapId), _ => ActorIds.NuevoMonstruo()));
                    return result;
                }
                var room = ComposeDungeonRoom(dungeon, dungeon.Rooms.IndexOf(mapId), Array.Empty<int>(),
                                              ActorIds.NuevoMonstruo(), null);
                if (room != null) result.Add(room);
                return result;
            }

            var availableMonsters = GetSpawnableMonsterIds(mapId);
            var validCells = GetGroupCells(mapId);
            var usedCells = new HashSet<int>();

            int numMobs = _rand.Next(2, 5); // 2 to 4 groups per map
            for (int i = 0; i < numMobs; i++)
            {
                var g = BuildRandomGroup(mapId, availableMonsters, validCells, usedCells);
                if (g != null) result.Add(g);
            }

            return result;
        }

        /// <summary>
        /// Restocks one monster group on the map after the player has defeated another one. It
        /// leaves the existing groups untouched: it only adds a new one on a free cell, using the
        /// same generator that populates a map for the first time.
        /// Returns null if there was no room left.
        /// </summary>
        public static MobGroup? RespawnOneGroup(long mapId)
        {
            if (_monsters.Count == 0) return null;

            // The same rule as on loading. Today a banned map should not get here -if no
            // group is placed, there is no fight to replenish-, but this is the other door through which
            // monsters appear and both had better say the same.
            if (_vetados.Contains(mapId)) return null;

            lock (_candado)
            {
                if (!_mapMobs.TryGetValue(mapId, out var mobs))
                {
                    mobs = new List<MobGroup>();
                    _mapMobs[mapId] = mobs;
                }

                var usedCells = new HashSet<int>(mobs.Select(m => m.CellId));
                var pool = GetSpawnableMonsterIds(mapId);
                if (InRetreat(mapId)) pool = pool.Except(_village.Invaders).ToList();
                var group = BuildRandomGroup(mapId, pool, GetGroupCells(mapId), usedCells);
                if (group == null) return null;

                mobs.Add(group);
                // The subarea's list names the events' monsters too, and whoever stands there sees the
                // new group at once: an Al Howin Gobball came back in December until the map was loaded again.
                DressForEvents(mapId, [group]);
                return group;
            }
        }

        /// <summary>
        /// Puts a group written in content/monsters/groups.json back as it was loaded -- its cell,
        /// its members, its id -- after it has been beaten; null when it was not one of those.
        /// </summary>
        /// <remarks>
        /// A group placed by hand is that group and no other: the tutorial's celestial puch is
        /// there to be hit as often as one likes («puedes seguir entrenándote en el puch»), and the
        /// capture's jss of the platform after the win has it again. A random group of the subarea
        /// in its place was the generic rule's doing.
        /// </remarks>
        public static MobGroup? RestoreWritten(long mapId, long groupId)
        {
            if (groupId > WrittenGroupIds) return null;
            lock (_candado)
            {
                if (!_asLoaded.TryGetValue(mapId, out var loaded)) return null;
                var original = loaded.FirstOrDefault(g => g.MobId == groupId);
                if (original == null) return null;
                if (!_mapMobs.TryGetValue(mapId, out var mobs))
                {
                    mobs = new List<MobGroup>();
                    _mapMobs[mapId] = mobs;
                }
                mobs.RemoveAll(g => g.MobId == groupId);
                var group = CloneOf(original);
                mobs.Add(group);
                return group;
            }
        }

        /// <summary>The groups content/monsters/groups.json placed, by map.</summary>
        private static HashSet<(long Map, long Group)> _placedByFile = new();

        /// <summary>
        /// The world's groups the file erases or writes over, each as a start loads it: what stands
        /// again on its map the day the file no longer does (<see cref="ReloadWritten(string)"/>).
        /// </summary>
        private static readonly Dictionary<(long Map, long Group), MobGroup> _erasedByFile = new();

        /// <summary>
        /// content/monsters/groups.json read again with the server running (the content reload):
        /// the groups the file placed before are taken off their maps, the file's groups are put
        /// back as it now writes them -- and recorded as their maps' loaded groups, so a beaten one
        /// comes back as written --, a group of the world it now erases goes, and one it no longer
        /// erases stands again. A group taken off lets its criminal, its unique and its rare monsters
        /// go, as a beaten one does. A map filled on the fly for having nothing to come back to
        /// loses that fill once it has something; the maps' other groups stay as they are. Each map
        /// ends as a restart would leave it; a client sees the change on entering the map again.
        /// </summary>
        /// <remarks>
        /// The file used to be read at the start only, so a group written for a quest stood
        /// nowhere until the server was restarted.
        /// </remarks>
        public static (int Placed, int Removed) ReloadWritten() => ReloadWritten(WrittenFile);

        /// <summary>The file the written groups are read from: content/monsters/groups.json.</summary>
        private static string WrittenFile
            => Paths.ContentFile(Jondo.Unity.World.Content.MobGroupContent.AuthoredFile);

        /// <summary><see cref="ReloadWritten()"/> from another file: the tests' own.</summary>
        internal static (int Placed, int Removed) ReloadWritten(string path)
        {
            lock (_candado)
            {
                var escritos = LoadWritten(path);
                var erasedNow = escritos.ErasedKeys.Select(k => (k.MapId, k.GroupId)).ToHashSet();
                var writtenNow = escritos.Values.Select(g => (g.MapId, g.GroupId)).ToHashSet();

                // The maps that had groups to come back to. The others were filled on the fly,
                // which is for a map with nothing loaded (GetMobsForMap).
                var hadLoaded = _asLoaded.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key).ToHashSet();

                foreach (var (map, id) in _placedByFile)
                {
                    if (_mapMobs.TryGetValue(map, out var here)) TakeOff(map, here, id);
                    if (_asLoaded.TryGetValue(map, out var loaded)) loaded.RemoveAll(g => g.MobId == id);
                }
                _placedByFile = new HashSet<(long Map, long Group)>();

                // The groups of the world the file no longer erases nor writes over, back as a
                // start loads them.
                var restored = new List<(long Map, long Group)>();
                foreach (var (key, original) in _erasedByFile.ToList())
                {
                    if (erasedNow.Contains(key) || writtenNow.Contains(key)) continue;
                    _erasedByFile.Remove(key);
                    if (!_mapMobs.TryGetValue(key.Map, out var here)) _mapMobs[key.Map] = here = new List<MobGroup>();
                    TakeOff(key.Map, here, key.Group);
                    here.Add(CloneOf(original));
                    var loaded = LoadedOf(key.Map);
                    loaded.RemoveAll(g => g.MobId == key.Group);
                    loaded.Add(CloneOf(original));
                    restored.Add(key);
                }

                var result = AplicarLosEscritos(escritos, running: true);

                foreach (var (map, id) in _placedByFile)
                {
                    var group = _mapMobs[map].First(g => g.MobId == id);
                    var loaded = LoadedOf(map);
                    loaded.RemoveAll(g => g.MobId == id);
                    loaded.Add(CloneOf(group));
                }

                // A group erased since the start never stood on a cell the start checked
                // (PlaceOnWalkableCells): it stands where a restart would put it.
                if (_spreadDone)
                {
                    foreach (long map in restored.Select(k => k.Map).Distinct())
                        if (_mapMobs.TryGetValue(map, out var groups)) Spread(map, groups);
                }

                // A map filled on the fly that has groups to come back to now: a restart would
                // never have drawn its fill.
                foreach (long map in _placedByFile.Select(k => k.Map).Concat(restored.Select(k => k.Map)).Distinct())
                {
                    if (hadLoaded.Contains(map) || !_mapMobs.TryGetValue(map, out var here)) continue;
                    foreach (var drawn in here.Where(g => g.OnTheFly).ToList()) TakeOff(map, here, drawn.MobId);
                }

                if (_placedByFile.Count > 0) ActorIds.ReservarMonstruosHasta(_placedByFile.Min(k => k.Group));
                Console.WriteLine($"[MobSpawnManager] Written groups read again: {result.Puestos} placed, " +
                                  $"{result.Quitados} erased, {restored.Count} put back.");
                return result;
            }
        }

        /// <summary>The groups a map had when the world was loaded, an empty list kept for it if none.</summary>
        private static List<MobGroup> LoadedOf(long mapId)
        {
            if (!_asLoaded.TryGetValue(mapId, out var loaded)) _asLoaded[mapId] = loaded = new List<MobGroup>();
            return loaded;
        }

        /// <summary>Ids of groups written by hand run from -2000000 down (see groups.json).</summary>
        private const long WrittenGroupIds = -2000000;

        /// <summary>The groups each map had when the world was loaded.</summary>
        private static Dictionary<long, List<MobGroup>> _asLoaded = new Dictionary<long, List<MobGroup>>();

        private static MobGroup CloneOf(MobGroup group) => new MobGroup
        {
            MobId = group.MobId,
            QuestSpawn = group.QuestSpawn,
            CellId = group.CellId,
            Orientation = group.Orientation,
            PlayerTurn = group.PlayerTurn,
            Modular = group.Modular,
            Leaders = group.Leaders,
            Sizes = group.Sizes,
            Apart = group.Apart,
            Later = group.Later,
            OnTheFly = group.OnTheFly,
            CanRoam = group.CanRoam,
            Criterion = group.Criterion,
            WinItems = group.WinItems,
            Allies = group.Allies,
            Members = group.Members.Select(m => new MobMember { Monster = m.Monster, GradeIndex = m.GradeIndex, Level = m.Level, FixedGrade = m.FixedGrade }).ToList(),
        };

        /// <summary>
        /// Puts a map's monster groups back as the world was loaded, the groups beaten since
        /// standing again and the ones that came in their place gone: what a guild raid's floors
        /// are when a raid starts, since inside a raid nothing comes back.
        /// </summary>
        public static int RestoreMap(long mapId) => RestoreMap(mapId, omittedMonster: 0);

        internal static int RestoreMap(long mapId, int omittedMonster)
        {
            lock (_candado)
            {
                WantedPosters.ReleasedFrom(mapId, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                var groups = _asLoaded.TryGetValue(mapId, out var loaded) ? loaded.Select(CloneOf).ToList() : new List<MobGroup>();
                if (omittedMonster > 0)
                {
                    foreach (var group in groups)
                        group.Members.RemoveAll(member => member.Monster.Id == omittedMonster);
                    groups.RemoveAll(group => group.Members.Count == 0);
                }
                _mapMobs[mapId] = groups;
                _emptiedByHand.Remove(mapId);
                return groups.Count;
            }
        }

        /// <summary>Empties a map for good, until something puts groups back (RestoreMap).</summary>
        public static void ClearMap(long mapId)
        {
            lock (_candado)
            {
                WantedPosters.ReleasedFrom(mapId, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                _mapMobs[mapId] = new List<MobGroup>();
                _emptiedByHand.Add(mapId);
            }
        }

        /// <summary>
        /// A beaten group is not replaced on a map a quest asks to clear (the barracks of «Une voix
        /// de crystal», 1912): once its last group falls the map stays empty for
        /// <paramref name="howLong"/>, and only then do its monsters come back -- as the world loaded
        /// them where it has written groups, from its subarea on the next load where it has none.
        /// </summary>
        public static void LeaveClearedFor(long mapId, TimeSpan howLong)
        {
            lock (_candado)
            {
                if (_mapMobs.TryGetValue(mapId, out var mobs) && mobs.Count > 0) return;
                _mapMobs[mapId] = new List<MobGroup>();
                _emptiedByHand.Add(mapId);
            }
            _ = Task.Run(async () =>
            {
                await Task.Delay(howLong);
                lock (_candado)
                {
                    if (!_emptiedByHand.Contains(mapId) || (_mapMobs.TryGetValue(mapId, out var now) && now.Count > 0)) return;
                    if (_asLoaded.TryGetValue(mapId, out var loaded) && loaded.Count > 0)
                        _mapMobs[mapId] = loaded.Select(CloneOf).ToList();
                    else
                        _mapMobs.Remove(mapId);
                    _emptiedByHand.Remove(mapId);
                }
            });
        }

        /// <summary>Whether a monster group stands on the map now.</summary>
        public static bool HasGroups(long mapId)
        {
            lock (_candado) return _mapMobs.TryGetValue(mapId, out var groups) && groups.Count > 0;
        }

        /// <summary>How many groups a map had when the world was loaded.</summary>
        public static int LoadedGroups(long mapId)
        {
            lock (_candado) return _asLoaded.TryGetValue(mapId, out var loaded) ? loaded.Count : 0;
        }

        /// <summary>Where the groups a quest brings out are numbered from.</summary>
        /// <remarks>
        /// Their own bracket, below the bosses', so that the three id dispensers -- the
        /// hand-written ones, the bosses and these -- never step on each other.
        /// </remarks>
        private const long PrimerGrupoDeMision = -4_000_000;
        private static long _siguienteDeMision;

        /// <summary>
        /// The grade a quest brings a monster out at: its last one that has spells of its own.
        /// </summary>
        /// <remarks>
        /// The last grade is the strongest, but in 33 templates the client gives it no spell at all
        /// (spellGrades "0,…" on every spell): the Zombified Chafers of «Visitors from the Future» (3876)
        /// have their spells on grades 1 to 4 and none on 5, and brought out at 5 they stood still for
        /// the whole fight. A template with no spells on any grade keeps its last one.
        /// </remarks>
        internal static int QuestGrade(MonsterData datos)
        {
            int last = Math.Clamp(datos.Grades.Count - 1, 0, MobMember.MaxGradesPerMonster - 1);
            for (int grade = last; grade >= 0; grade--)
            {
                var stats = DatabaseManager.GetMonsterGradeStats(datos.Id, grade);
                if (stats != null && stats.SpellIds.Any(s => !stats.SpellsAbsentAtGrade.Contains(s))) return grade;
            }
            return last;
        }

        /// <summary>
        /// Places on the map a group of one specific monster, the one a quest asks for.
        /// </summary>
        /// <remarks>
        /// It goes through neither the ban nor the subzone's distribution: a map is not being populated here,
        /// a creature is being brought out of its hiding place because someone has pressed something. The Rata
        /// Nsiosa is in zero groups of the world precisely because its place is this and not the map.
        ///
        /// Returns null when the monster is not in the base or the map has nowhere to put it,
        /// and the caller has to report it: an objective that says «make it come out» and does not bring it out leaves
        /// the quest stuck without saying why.
        /// </remarks>
        public static MobGroup? SpawnNamed(long mapId, int monsterId, int howMany, params int[] alsoMonsters)
        {
            if (!_monsters.TryGetValue(monsterId, out var datos)) return null;

            lock (_candado)
            {
                if (!_mapMobs.TryGetValue(mapId, out var mobs))
                {
                    mobs = new List<MobGroup>();
                    _mapMobs[mapId] = mobs;
                }

                var ocupadas = new HashSet<int>(mobs.Select(m => m.CellId));
                int celda = 0;
                foreach (int libre in GetGroupCells(mapId))
                {
                    if (ocupadas.Contains(libre)) continue;
                    celda = libre;
                    break;
                }

                if (celda == 0) celda = MapManager.GetNearestWalkableCell(
                    mapId, Handlers.TeleportHandler.MapCentre);
                if (celda == 0) return null;

                int grado = QuestGrade(datos);
                var miembros = new List<MobMember>();
                for (int i = 0; i < Math.Max(1, howMany); i++)
                {
                    miembros.Add(new MobMember
                    {
                        Monster = datos,
                        GradeIndex = grado,
                        Level = grado < datos.Grades.Count ? datos.Grades[grado].Level : 1,
                    });
                }

                // And one of each other kind with them: the granary's larva comes with a moskito,
                // the sick arakmutant with an araknausea and a tofu.
                foreach (int alsoMonster in alsoMonsters ?? Array.Empty<int>())
                {
                    if (alsoMonster == 0 || !_monsters.TryGetValue(alsoMonster, out var otro)) continue;
                    int suyo = QuestGrade(otro);
                    miembros.Add(new MobMember
                    {
                        Monster = otro,
                        GradeIndex = suyo,
                        Level = suyo < otro.Grades.Count ? otro.Grades[suyo].Level : 1,
                    });
                }

                var grupo = new MobGroup
                {
                    MobId = PrimerGrupoDeMision - _siguienteDeMision++,
                    CellId = celda,
                    Members = miembros,
                    QuestSpawn = true,
                };

                mobs.Add(grupo);
                return grupo;
            }
        }

        /// <summary>
        /// Plants a group with a given composition, for the rooms of the Infinite Dreams.
        /// </summary>
        /// <remarks>
        /// <see cref="SpawnNamed"/> plants N copies of one same monster, which serves what
        /// it was made for —a quest objective— and not this: a dream's room reproduces a group
        /// of the world, and those groups are mixed. Planting five copies of the first would change the
        /// fight without telling anyone.
        ///
        /// The group goes with one of the negative identifiers, just like the quest ones, so that it does not
        /// clash with the world's nor survive a respawn.
        /// </remarks>
        /// <param name="cell">
        /// The cell to put it on -- the one an administrator stands on --, or -1 for the first free
        /// one inside the map.
        /// </param>
        public static MobGroup? SpawnComposed(long mapId, IEnumerable<(int Monstruo, int Grado)> miembros, int cell = -1)
        {
            var quienes = Componer(miembros);
            if (quienes.Count == 0) return null;

            lock (_candado)
            {
                if (!_mapMobs.TryGetValue(mapId, out var mobs))
                {
                    mobs = new List<MobGroup>();
                    _mapMobs[mapId] = mobs;
                }

                var ocupadas = new HashSet<int>(mobs.Select(m => m.CellId));
                int celda = cell >= 0 ? cell : 0;
                foreach (int libre in cell >= 0 ? (IEnumerable<int>)Array.Empty<int>() : GetGroupCells(mapId))
                {
                    if (ocupadas.Contains(libre)) continue;
                    celda = libre;
                    break;
                }

                if (celda == 0) celda = MapManager.GetNearestWalkableCell(
                    mapId, Handlers.TeleportHandler.MapCentre);
                if (celda == 0) return null;

                var grupo = new MobGroup
                {
                    MobId = PrimerGrupoDeMision - _siguienteDeMision++,
                    CellId = celda,
                    Members = quienes,
                };

                mobs.Add(grupo);
                return grupo;
            }
        }

        /// <summary>
        /// The 0-based grade of this monster for a character of this level: the highest one not above it,
        /// the first if all are, up to its last one (the quest monsters that grow with the character
        /// have one grade every 20 levels, up to the tenth).
        /// </summary>
        public static int GradeForLevel(int monster, int level)
        {
            if (!_monsters.TryGetValue(monster, out var data)) return 0;
            int best = 0;
            int top = data.Grades.Count;
            for (int i = 0; i < top; i++)
            {
                if (data.Grades[i].Level <= level) best = i;
            }
            return best;
        }

        /// <summary>The members of a hand-composed group, at any grade the monster has.</summary>
        /// <summary>Monsters as fight members, by monster and 0-based grade: an NPC fight's allies.</summary>
        public static List<MobMember> ComposeMembers(IEnumerable<(int Monster, int Grade)> members) => Componer(members);

        private static List<MobMember> Componer(IEnumerable<(int Monstruo, int Grado)> miembros)
        {
            var quienes = new List<MobMember>();
            foreach (var (monstruo, grado) in miembros)
            {
                if (!_monsters.TryGetValue(monstruo, out var datos)) continue;
                if (datos.Grades.Count == 0) continue;

                int cual = Math.Clamp(grado, 0, datos.Grades.Count - 1);
                quienes.Add(new MobMember
                {
                    Monster = datos,
                    GradeIndex = cual,
                    Level = datos.Grades[cual].Level,
                });
            }

            return quienes;
        }

        /// <summary>
        /// A hand-composed group that is NOT placed on any map: it only exists for the fight
        /// about to be opened with it.
        /// </summary>
        /// <remarks>
        /// It is what the kanojedo's puch master does: in the capture the fight starts with a
        /// group with a new id -the kmu carries a -23597 that was not in the jss- and no jsn
        /// draws it on the map beforehand. Placing it on the map as <see cref="SpawnComposed"/> does would
        /// leave it visible and clickable for the others while the fight lasts.
        /// </remarks>
        public static MobGroup? ComposeOffMap(IEnumerable<(int Monstruo, int Grado)> miembros)
        {
            var quienes = Componer(miembros);
            if (quienes.Count == 0) return null;

            lock (_candado)
            {
                return new MobGroup
                {
                    MobId = PrimerGrupoDeMision - _siguienteDeMision++,
                    CellId = 0,
                    Members = quienes,
                };
            }
        }

        /// <summary>The groups read from MapMobs -- not placed by hand, not a dungeon room's: the ones <see cref="PlaceOnWalkableCells"/> may move.</summary>
        private static readonly HashSet<long> _fromTable = new HashSet<long>();

        /// <summary>The six cells <see cref="GetInnerWalkableCells"/> answers for a map whose cells it does not know.</summary>
        private static readonly HashSet<int> FallbackCells = new() { 288, 303, 312, 327, 344, 350 };

        /// <summary>The groups <see cref="PlaceOnWalkableCells"/> has placed: where it put them is where they stay.</summary>
        private static readonly HashSet<long> _spread = new();

        /// <summary>How many steps around an NPC no monster group stands on.</summary>
        private const int NpcClearance = 3;

        /// <summary>How many steps apart <see cref="PlaceOnWalkableCells"/> tries to keep the groups of a map.</summary>
        private const int GroupSpacing = 3;

        /// <summary>
        /// The inner cells a monster group may stand on: <see cref="GetInnerWalkableCells"/> without the
        /// NPCs and the cells around them. A group beside an NPC hides it and takes the clicks meant for
        /// it. When that leaves nothing, the NPCs' own cells are still kept clear.
        /// </summary>
        /// <remarks>
        /// Nor where the client's map forbids a fight: that is how it marks the water one can wade in, the
        /// stairs and the ledges. The harbour of Sufokia had its groups standing in the sea, under the bridge.
        /// </remarks>
        public static List<int> GetGroupCells(long mapId)
        {
            MapManager.WalkableCells.TryGetValue(mapId, out var floor);
            return GroupCells(mapId, floor == null ? null : RoamingFloor(mapId, floor), InteractiveCells(mapId), Npcs.CellsOn(mapId));
        }

        private static bool NearNpc(int cell, int[] npcs)
        {
            foreach (int npc in npcs)
                if (MapGeometry.Distance(cell, npc) <= NpcClearance) return true;
            return false;
        }

        private static List<int> GroupCells(long mapId, IReadOnlySet<int>? floor, HashSet<int> occupied, int[] npcs)
        {
            var inner = InnerWalkableCells(mapId, floor, occupied);
            if (inner.Any(c => MayFightOn(mapId, c)))
                inner.RemoveAll(c => !MayFightOn(mapId, c));
            else if (floor != null)
            {
                var dry = floor.Where(c => !OnTheBorder(c) && !occupied.Contains(c) && MayFightOn(mapId, c)).ToList();
                if (dry.Count > 0) inner = dry;
            }
            if (npcs.Length == 0) return inner;
            var clear = inner.Where(c => !NearNpc(c, npcs)).ToList();
            if (clear.Count > 0) return clear;
            var notOnThem = inner.Where(c => !npcs.Contains(c)).ToList();
            return notOnThem.Count > 0 ? notOnThem : inner;
        }

        /// <summary>Whether the client's map lets a fight stand on a cell; true on a map whose fight floor is unknown.</summary>
        private static bool MayFightOn(long mapId, int cell) =>
            !MapManager.FightWalkableCells.TryGetValue(mapId, out var floor) || floor.Contains(cell);

        /// <summary>
        /// Spreads over the map the groups of MapMobs that stand where they should not: in a wall, a
        /// building, on something clickable, beside an NPC, or on the six fallback cells of
        /// <see cref="GetInnerWalkableCells"/>.
        /// </summary>
        /// <remarks>
        /// A database seeded before the maps were read (see InitializeAndSpawnAll) has every group on
        /// those six fallback cells: 12,751 of them in the scenery -- two of the four Pious of Astrub
        /// City (4,-19) stand in its walls -- and on the other maps all the groups huddled in the
        /// middle, around whoever stands there. Called once the maps, the interactives AND the NPCs
        /// are loaded; the draw is seeded by the group, so a group lands on the same cell at every
        /// start, at least <see cref="GroupSpacing"/> steps from the others when the map has room.
        /// </remarks>
        /// <returns>How many groups were moved.</returns>
        public static int PlaceOnWalkableCells()
        {
            int moved = 0;
            lock (_candado)
            {
                foreach (var (mapId, groups) in _mapMobs) moved += Spread(mapId, groups);
                _spreadDone = true;
            }
            Console.WriteLine($"[MobSpawnManager] {moved} group(s) of MapMobs moved off cells nobody can stand on.");
            return moved;
        }

        /// <summary>Whether <see cref="PlaceOnWalkableCells"/> has run: a group put back later goes through it too.</summary>
        private static bool _spreadDone;

        /// <summary>The maps with a group of MapMobs standing where nobody can, sea or wall, although they have floor to spare.</summary>
        internal static List<long> MapsWithGroupsOffTheFloor()
        {
            lock (_candado)
                return _mapMobs.Where(m => MapManager.WalkableCells.TryGetValue(m.Key, out var floor) && floor.Count > m.Value.Count * 2
                    && m.Value.Any(g => _fromTable.Contains(g.MobId) && !floor.Contains(g.CellId))).Select(m => m.Key).ToList();
        }

        /// <summary>Whether a cell is so near the map's edge that a group there would hide its exits.</summary>
        private static bool OnTheBorder(int cell) => cell / 14 is < 8 or > 28 || cell % 14 is < 2 or > 11;

        /// <summary>One map's part of <see cref="PlaceOnWalkableCells"/>, under the lock: how many of its groups moved.</summary>
        private static int Spread(long mapId, List<MobGroup> groups)
        {
            if (!MapManager.WalkableCells.TryGetValue(mapId, out var walkable) || walkable.Count == 0) return 0;
            walkable = RoamingFloor(mapId, walkable);
            // The walkable set already supports membership tests. Only the interactives
            // need a separate lookup, shared with the search for inner cells.
            var occupied = InteractiveCells(mapId);
            bool hasDryFloor = walkable.Any(c => !OnTheBorder(c) && !occupied.Contains(c) && MayFightOn(mapId, c));
            bool Standable(int cell) => walkable.Contains(cell) && !occupied.Contains(cell)
                && (!hasDryFloor || MayFightOn(mapId, cell));
            var npcs = Npcs.CellsOn(mapId);
            bool Misplaced(MobGroup g) => _fromTable.Contains(g.MobId) && !_spread.Contains(g.MobId)
                && (!Standable(g.CellId) || FallbackCells.Contains(g.CellId) || NearNpc(g.CellId, npcs));
            var used = new HashSet<int>(groups.Count);
            foreach (var group in groups)
                if (!Misplaced(group)) used.Add(group.CellId);
            List<int>? cells = null;
            var choices = new List<int>();
            int moved = 0;
            foreach (var group in groups)
            {
                if (!Misplaced(group)) continue;
                cells ??= GroupCells(mapId, walkable, occupied, npcs);
                // Refill in the original order before each group's seeded shuffle.
                choices.Clear();
                choices.EnsureCapacity(cells.Count);
                foreach (int candidate in cells)
                    if (!used.Contains(candidate) && !FallbackCells.Contains(candidate)) choices.Add(candidate);
                if (choices.Count == 0)
                    foreach (int candidate in cells)
                        if (!used.Contains(candidate)) choices.Add(candidate);
                // A narrow map has fewer roomy cells than groups: the shore of Kwismas Island has one, and its
                // other two groups were left standing in the sea. Any free floor is better than no floor.
                if (choices.Count == 0 && !Standable(group.CellId))
                {
                    foreach (int candidate in walkable)
                        if (Standable(candidate) && !used.Contains(candidate) && !npcs.Contains(candidate))
                            choices.Add(candidate);
                    if (choices.Any(c => !OnTheBorder(c) && !NearNpc(c, npcs)))
                        choices.RemoveAll(c => OnTheBorder(c) || NearNpc(c, npcs));
                }
                if (choices.Count == 0) { used.Add(group.CellId); continue; }
                var draw = new Random(unchecked((int)(group.MobId ^ mapId)));
                for (int i = choices.Count - 1; i > 0; i--)
                {
                    int j = draw.Next(i + 1);
                    (choices[i], choices[j]) = (choices[j], choices[i]);
                }
                int cell = choices[0];
                foreach (int candidate in choices)
                {
                    if (!HasRoom(candidate, used)) continue;
                    cell = candidate;
                    break;
                }
                used.Add(cell);
                _spread.Add(group.MobId);
                if (cell == group.CellId) continue;
                group.CellId = cell;
                moved++;
            }
            // RestoreMap puts a map back as it was loaded: as it now stands.
            if (moved > 0 && _asLoaded.TryGetValue(mapId, out var loaded))
                foreach (var copy in loaded)
                    if (groups.FirstOrDefault(g => g.MobId == copy.MobId) is { } now) copy.CellId = now.CellId;
            return moved;
        }

        private static bool HasRoom(int cell, HashSet<int> used)
        {
            foreach (int other in used)
                if (MapGeometry.Distance(cell, other) < GroupSpacing) return false;
            return true;
        }

        internal static async Task RoamAsync()
        {
            var occupiedMaps = SessionRegistry.InWorld()
                .Where(SessionRegistry.StandsOnTheMap)
                .GroupBy(session => session.MapId)
                .ToList();
            foreach (var map in occupiedMaps)
            {
                var audience = map.First().Map;
                if (audience.MapId != map.Key) continue;

                var occupied = map.Where(session => session.MapId == map.Key)
                    .Select(session => session.State.CellId).ToHashSet();
                if (occupied.Count == 0) continue;
                foreach (var movement in WalkGroups(map.Key, occupied))
                    await audience.SendAsync(
                        new GameMapMovementEvent(movement.Cells, movement.ActorId, false),
                        fightId: 0);
            }

            // A map nobody stands on but somebody draws from a neighbour (OpenWorldView): its groups walk too.
            var stoodOn = occupiedMaps.Select(map => map.Key).ToHashSet();
            foreach (long watched in OpenWorldView.Watched())
            {
                if (stoodOn.Contains(watched)) continue;
                foreach (var movement in WalkGroups(watched, []))
                    await OpenWorldView.ForwardAsync(watched,
                        new GameMapMovementEvent(movement.Cells, movement.ActorId, false));
            }
        }

        private static List<(long ActorId, List<int> Cells)> WalkGroups(long mapId, HashSet<int> occupied)
        {
            var movements = new List<(long ActorId, List<int> Cells)>();
            // Apply the same movement rules to groups on indoor and outdoor maps.
            lock (_candado)
            {
                if (!_mapMobs.TryGetValue(mapId, out var groups)) return movements;
                var candidates = groups.Where(g => g.CanRoam && g.Members.Count > 0 &&
                    !Handlers.FightHandler.IsGroupFighting(g.MobId) && Random.Shared.Next(3) == 0).ToList();
                if (candidates.Count == 0) return movements;

                if (!MapManager.WalkableCells.TryGetValue(mapId, out var walkable) ||
                    walkable.Count == 0) return movements;

                // Spawn cells need room on all sides. A walk can use a narrow passage, but it
                // ends where a group may stand (GetGroupCells): off the borders, where it would
                // hide the map's exits, and clear of the NPCs.
                var npcs = Npcs.CellsOn(mapId);
                var spots = GetGroupCells(mapId).ToHashSet();
                var allowed = RoamingFloor(mapId, walkable).ToHashSet();
                allowed.ExceptWith(npcs);
                allowed.ExceptWith(Interactives.ElementsOf(mapId).Where(e => e.Cell != 0).Select(e => e.Cell));
                allowed.ExceptWith(occupied);
                allowed.ExceptWith(groups.Select(g => g.CellId));

                foreach (var group in candidates)
                {
                    int preferredLength = Random.Shared.Next(2, 6);
                    var nearby = allowed.Where(cell => MapGeometry.Distance(group.CellId, cell) <= 5).ToHashSet();
                    var destinations = nearby
                        .Select(cell => (Cell: cell, Distance: MapGeometry.Distance(group.CellId, cell)))
                        .Where(target => target.Distance >= 2 && spots.Contains(target.Cell))
                        .OrderBy(target => Math.Abs(target.Distance - preferredLength))
                        .ThenBy(_ => Random.Shared.Next());

                    var cells = destinations
                        .Select(target => MapGeometry.FindShortestPath(group.CellId, target.Cell, nearby))
                        .FirstOrDefault(path => path.Count is >= 3 and <= 6);
                    if (cells == null) continue;

                    // Groups can animate at the same time, so reserve the full path for this tick.
                    allowed.ExceptWith(cells);
                    var (x, y) = MapGeometry.CellToPoint(cells[^2]);
                    var (lastX, lastY) = MapGeometry.CellToPoint(cells[^1]);
                    group.Orientation = (lastX - x, lastY - y) switch
                    {
                        (1, 0) => 1,
                        (0, -1) => 3,
                        (-1, 0) => 5,
                        _ => 7
                    };
                    group.CellId = cells[^1];
                    movements.Add((group.MobId, cells));
                }
            }

            return movements;
        }

        private const long BontaMountMarket = 212601346;

        // At [-30,-58] the decorative mounts' pen is a separate walkable island.
        // Keep the street reached from the north, without changing the map for NPCs.
        private static IReadOnlySet<int> RoamingFloor(long mapId, IReadOnlySet<int> floor)
        {
            if (mapId != BontaMountMarket) return floor;
            var remaining = floor.ToHashSet();
            const int street = 93;
            if (!remaining.Remove(street)) return new HashSet<int>();
            var cells = new List<int> { street };
            for (int i = 0; i < cells.Count; i++)
                foreach (int next in MapGeometry.GetNeighbors(cells[i]))
                    if (remaining.Remove(next)) cells.Add(next);
            return cells.ToHashSet();
        }

        public static List<int> GetInnerWalkableCells(long mapId)
        {
            MapManager.WalkableCells.TryGetValue(mapId, out var cells);
            return InnerWalkableCells(mapId, cells == null ? null : RoamingFloor(mapId, cells), InteractiveCells(mapId));
        }

        private static HashSet<int> InteractiveCells(long mapId)
        {
            var occupied = new HashSet<int>();
            foreach (var element in Interactives.ElementsOf(mapId))
                if (element.Cell != 0) occupied.Add(element.Cell);
            return occupied;
        }

        private static List<int> InnerWalkableCells(long mapId, IReadOnlySet<int>? cells, HashSet<int> occupied)
        {
            if (cells == null || cells.Count == 0) return new List<int> { 288, 303, 312, 327, 344, 350 };
            var innerCells = new List<int>();

            // Offsets for radius 1 and radius 2 surrounding cells (12 neighbor cells total)
            ReadOnlySpan<int> radiusOffsets =
            [
                -14, 14, -1, 1,          // Radius 1
                -28, 28, -2, 2,          // Radius 2 orthogonal
                -15, -13, 13, 15         // Radius 2 diagonal
            ];

            foreach (var cell in cells)
            {
                if (OnTheBorder(cell)) continue;

                // Verify all 12 cells in a radius of 2 steps are 100% walkable
                bool allWalkable = true;
                foreach (int offset in radiusOffsets)
                {
                    if (!cells.Contains(cell + offset))
                    {
                        allWalkable = false;
                        break;
                    }
                }

                if (allWalkable)
                {
                    innerCells.Add(cell);
                }
            }

            // The narrow market street has just two wide spots for three groups.
            if (mapId == BontaMountMarket)
                innerCells = cells.Where(c => !OnTheBorder(c) && MapGeometry.GetNeighbors(c).All(cells.Contains)).ToList();

            // If there is no cell far enough inside, the old fallback
            // to walkable cells is kept. It has to be chosen BEFORE removing the interactives:
            // otherwise, when all the inside cells are taken, the fallback puts back exactly
            // the clickable cells that have just been set aside.
            var candidatas = innerCells.Count > 0 ? innerCells : new List<int>(cells);

            // And out with the cells that have something clickable on top. A group planted
            // on the zaap covers it: the click goes to the monster and there is no longer a way to travel.
            // The map ban already leaves out the 62 zaap maps entirely, but the doors, the
            // workshops and the resources are on maps that are not banned and count just the same.
            if (occupied.Count > 0) candidatas.RemoveAll(occupied.Contains);

            return candidatas;
        }

        /// <summary>
        /// Returns the MobGroup occupying the specified cell on the given map, or null if no mob is there.
        /// Uses a proximity check (±1 cell) to account for pathfinding rounding.
        /// </summary>
        public static MobGroup? GetMobAtCell(long mapId, int cellId)
        {
            lock (_candado)
            {
                if (!_mapMobs.TryGetValue(mapId, out var mobs)) return null;
                // Exact match first
                var exact = mobs.FirstOrDefault(m => m.CellId == cellId);
                if (exact != null) return exact;
                // Proximity check: adjacent cells (±1, ±14)
                return mobs.FirstOrDefault(m =>
                    Math.Abs(m.CellId - cellId) == 1 ||
                    Math.Abs(m.CellId - cellId) == 14);
            }
        }

        /// <summary>
        /// The maps an administrator emptied by hand. An empty map is otherwise filled again with
        /// fresh groups the next time somebody loads it (<see cref="GetMobsForMap"/>), which is
        /// right after a fight and wrong after "take these monsters away".
        /// </summary>
        private static readonly HashSet<long> _emptiedByHand = new();

        /// <summary>
        /// An administrator takes a group off its map, until the server stops; an emptied map stays
        /// empty. False when the group was not there.
        /// </summary>
        public static bool RemoveByHand(long mapId, long mobId)
        {
            lock (_candado)
            {
                if (!_mapMobs.TryGetValue(mapId, out var mobs)) return false;
                ReleaseRareMonsters(mapId, mobs, mobId);
                if (mobs.RemoveAll(m => m.MobId == mobId) == 0) return false;
                if (mobs.Count == 0) _emptiedByHand.Add(mapId);
                return true;
            }
        }

        // DPLN on-recherche-fuji-givrefoux.html and mise-a-jour-301.html.
        // Client 2970 is the cave bounty. The dungeon boss and Rat Bougri are unrelated.
        internal static BountyInvasion VillageInvasion()
            => new(2970, 622, 603, [2888, 2889, 2890, 2891], TimeSpan.FromHours(1));

        private static BountyInvasion _village = VillageInvasion();

        private static bool InRetreat(long map)
            => _village.RetreatAt.HasValue && _village.Withholding(MapManager.GetMapInfo(map)?.SubAreaId ?? 0);

        // Only called by the once-per-victory world settlement. The poster must
        // recognise this exact group. Reserving its absence grants no quest credit.
        internal static bool RemoveDefeatedGroup(long mapId, long mobId, IEnumerable<int> beaten)
        {
            lock (_candado)
            {
                int zone = MapManager.GetMapInfo(mapId)?.SubAreaId ?? 0;
                bool hold = false;
                if (_mapMobs.TryGetValue(mapId, out var groups) && groups.Find(g => g.MobId == mobId) is { } group)
                {
                    if (zone == _village.Home && group.Members.Any(m => m.Monster.Id == _village.Leader))
                    {
                        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        _village.Defeated(zone, beaten, now,
                            id => WantedPosters.Captured(id, mapId, mobId, now, _rand).HasValue);
                    }
                    if (_village.Withholding(zone))
                        hold = _village.Cleared(zone, mapId, group.Members.Select(m => m.Monster.Id));
                }
                RemoveMobGroup(mapId, mobId);
                return hold;
            }
        }

        // Expire on a map read or delivery check, as with the wanted poster timer.
        // A group still fighting stays until its fight has settled.
        private static void WithdrawInvaders(long now)
        {
            if (!_village.Withdrawing(now)) return;
            foreach (long map in DatabaseManager.MapsOfSubArea(_village.Area))
            {
                if (!_mapMobs.TryGetValue(map, out var groups)) continue;
                for (int i = groups.Count - 1; i >= 0; i--)
                {
                    var g = groups[i];
                    if (Handlers.FightHandler.IsGroupFighting(g.MobId)
                        || !_village.Cleared(_village.Area, map, g.Members.Select(m => m.Monster.Id))) continue;
                    TakeOff(map, groups, g.MobId);
                }
            }
        }

        /// <summary>
        /// Removes a mob group from the map after it is defeated in combat.
        /// </summary>
        public static void RemoveMobGroup(long mapId, long mobId)
        {
            lock (_candado)
            {
                if (_mapMobs.TryGetValue(mapId, out var mobs))
                {
                    ReleaseRareMonsters(mapId, mobs, mobId);
                    mobs.RemoveAll(m => m.MobId == mobId);
                }
            }
        }

        /// <summary>A group off its map the way a beaten one goes (<see cref="ReleaseRareMonsters"/>); how many went.</summary>
        private static int TakeOff(long mapId, List<MobGroup> mobs, long mobId)
        {
            ReleaseRareMonsters(mapId, mobs, mobId);
            return mobs.RemoveAll(m => m.MobId == mobId);
        }

        /// <summary>
        /// A group the written file takes off while the world is still loading: its archmonster and
        /// its wanted monster were reserved when the group was read, and with the group gone nobody
        /// meets them, so they are let go at once, with no respawn time. Criminals and uniques are
        /// placed after loading and have nothing to give back yet.
        /// </summary>
        private static int TakeOffAtLoad(long mapId, List<MobGroup> mobs, long mobId)
        {
            foreach (var group in mobs.Where(m => m.MobId == mobId))
            {
                var members = group.Members.Where(m => m.Monster != null).Select(m => m.Monster.Id).ToList();
                Archimonsters.Release(mapId, members, beaten: false);
                WantedMonsters.Release(mapId, members, beaten: false);
            }
            return mobs.RemoveAll(m => m.MobId == mobId);
        }

        /// <summary>For tests: the written file at <paramref name="path"/> applied as a start does.</summary>
        internal static (int Puestos, int Quitados) ApplyWrittenAtStart(string path)
        {
            lock (_candado) return AplicarLosEscritos(LoadWritten(path), running: false);
        }

        /// <summary>
        /// A group that leaves its map lets its archmonster and its wanted monster go, so the zone
        /// can have them again somewhere else (<see cref="Archimonsters.MayComeBack"/>,
        /// <see cref="WantedMonsters.MayComeBack"/>), and its criminal, who comes back in another
        /// group (<see cref="PlaceCriminals"/>).
        /// </summary>
        private static void ReleaseRareMonsters(long mapId, List<MobGroup> mobs, long mobId)
        {
            var group = mobs.Find(m => m.MobId == mobId);
            if (group == null) return;
            var members = group.Members.Where(m => m.Monster != null).Select(m => m.Monster.Id).ToList();
            Archimonsters.Release(mapId, members);
            WantedMonsters.Release(mapId, members);
            UniqueMonsters.Released(mapId, mobId);
            WantedPosters.Released(mapId, mobId, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }

        /// <summary>When the criminals may next be looked at: GetMobsForMap runs on every map load.</summary>
        private static long _criminalsDueAt;

        /// <summary>Places the criminals that may come back now, whenever they were last looked at.</summary>
        internal static int PlaceCriminalsNow()
        {
            lock (_candado)
            {
                _criminalsDueAt = 0;
                int placed = PlaceCriminals(Jondo.Unity.World.Quests.QuestCriterion.Now.ToUnixTimeMilliseconds());
                _criminalsDueAt = 0;
                return placed;
            }
        }

        /// <summary>
        /// Puts every criminal that may come back into a group of his zone, swapping one of its
        /// members for him, the way the guides meet them: «Alliés de circonstance», weaker for each
        /// monster beside him. Under the lock; at most once a minute.
        /// </summary>
        /// <remarks>
        /// Lazily, on a map load, because the zones are the maps' and MapManager is read after the
        /// groups. A zone with no written group gets him once one of its maps has been filled.
        /// </remarks>
        private static int PlaceCriminals(long nowMs)
        {
            if (nowMs < _criminalsDueAt || MapManager.Maps.Count == 0) return 0;
            _criminalsDueAt = nowMs + 60_000;

            var due = WantedPosters.Due(nowMs);
            if (due.Count == 0) return 0;

            var zones = new Dictionary<int, List<long>>();
            foreach (long mapId in _mapMobs.Keys)
            {
                var info = MapManager.GetMapInfo(mapId);
                if (info == null || (DungeonManager.IsLoaded && DungeonManager.IsRoom(mapId))) continue;
                if (!zones.TryGetValue(info.SubAreaId, out var maps)) zones[info.SubAreaId] = maps = new List<long>();
                maps.Add(mapId);
            }

            int placed = 0;
            foreach (var criminal in due)
            {
                if (!_monsters.TryGetValue(criminal.Monster, out var data) || data.Grades.Count == 0) continue;
                var candidates = new List<(long Map, MobGroup Group)>();
                foreach (int zone in criminal.Subareas)
                {
                    if (!zones.TryGetValue(zone, out var maps)) continue;
                    foreach (long mapId in maps)
                        foreach (var group in _mapMobs[mapId])
                            if (group.Members.Count > 0 && !group.Modular) candidates.Add((mapId, group));
                }
                if (candidates.Count == 0) continue;

                var (where, chosen) = candidates[_rand.Next(candidates.Count)];
                int grade = _rand.Next(Math.Min(data.Grades.Count, MobMember.MaxGradesPerMonster));
                // A new list, not the old one changed: the groups are read outside the lock (the
                // list GetMobsForMap hands out is a copy, its groups are not), and changing a list
                // somebody is walking throws.
                var members = new List<MobMember>(chosen.Members);
                members[_rand.Next(members.Count)] = new MobMember
                {
                    Monster = data,
                    GradeIndex = grade,
                    Level = data.Grades[grade].Level,
                };
                chosen.Members = members;
                WantedPosters.Placed(criminal.Monster, where, chosen.MobId);
                foreach (long villageMap in _village.Returned(criminal.Monster))
                {
                    if (!_mapMobs.TryGetValue(villageMap, out var live) || _emptiedByHand.Contains(villageMap)
                        || live.Any(g => g.Members.Any(m => _village.Invaders.Contains(m.Monster.Id)))) continue;
                    var group = BuildRandomGroup(villageMap, _village.Invaders.ToList(), GetGroupCells(villageMap),
                        live.Select(g => g.CellId).ToHashSet());
                    if (group != null) live.Add(group);
                }
                placed++;
            }

            if (placed > 0) Console.WriteLine($"[Wanted] {placed} criminal(s) back in their zones.");
            return placed;
        }

        /// <summary>
        /// Puts every unique monster that is standing nowhere into a group of its maps chosen at
        /// random, in the place of its ordinary version if the group has one, of any member
        /// otherwise. Groups in a fight are left alone. Under the lock.
        /// </summary>
        /// <remarks>
        /// Lazily, on a map load, like the criminals: the groups are read before anything else and
        /// a map's are only final once loaded. A unique whose group went away without its fight --
        /// emptied by hand, put back as it was loaded -- stands nowhere and is placed again.
        /// </remarks>
        private static int PlaceUniques()
        {
            // Two roaming monsters may share a group. Each needs its own slot.
            static bool IsOrdinary(MobMember member) => !UniqueMonsters.Is(member.Monster?.Id ?? 0);

            var due = UniqueMonsters.Due((monster, map, group) =>
                _mapMobs.TryGetValue(map, out var groups)
                && groups.Any(g => g.MobId == group && g.Members.Any(m => m.Monster?.Id == monster)));
            if (due.Count == 0) return 0;

            int placed = 0;
            foreach (var unique in due)
            {
                if (!_monsters.TryGetValue(unique.Monster, out var data) || data.Grades.Count == 0) continue;
                var candidates = new List<(long Map, MobGroup Group)>();
                foreach (long mapId in unique.Maps)
                {
                    if (!_mapMobs.TryGetValue(mapId, out var groups)) continue;
                    foreach (var group in groups)
                        if (!group.Modular && !Handlers.FightHandler.IsGroupFighting(group.MobId)
                            && group.Members.Any(IsOrdinary))
                            candidates.Add((mapId, group));
                }
                if (candidates.Count == 0) continue;

                var (where, chosen) = candidates[_rand.Next(candidates.Count)];
                int grade = _rand.Next(Math.Min(data.Grades.Count, MobMember.MaxGradesPerMonster));
                // A new list, as for the criminals: the groups are read outside the lock.
                var members = new List<MobMember>(chosen.Members);
                int slot = members.FindIndex(m => m.Monster?.Id == unique.Ordinary);
                if (slot < 0)
                {
                    var ordinarySlots = Enumerable.Range(0, members.Count)
                        .Where(index => IsOrdinary(members[index]))
                        .ToArray();
                    slot = ordinarySlots[_rand.Next(ordinarySlots.Length)];
                }
                members[slot] = new MobMember
                {
                    Monster = data,
                    GradeIndex = grade,
                    Level = data.Grades[grade].Level,
                };
                chosen.Members = members;
                UniqueMonsters.Placed(unique.Monster, where, chosen.MobId);
                Console.WriteLine($"[Uniques] {unique.Monster} stands in group {chosen.MobId} of map {where}.");
                placed++;
            }
            return placed;
        }

        public static MobGroup? GetMobGroupById(long mobId)
        {
            lock (_candado)
            {
                foreach (var list in _mapMobs.Values)
                {
                    var found = list.FirstOrDefault(m => m.MobId == mobId);
                    if (found != null) return found;
                }
                return null;
            }
        }

        /// <summary>How many monster groups are placed in the whole world. The server prints it.</summary>
        public static int TotalGrupos
        {
            get
            {
                lock (_candado)
                {
                    int total = 0;
                    foreach (var lista in _mapMobs.Values) total += lista.Count;
                    return total;
                }
            }
        }

        /// <summary>On how many maps there are groups placed.</summary>
        public static int MapasConGrupos
        {
            get { lock (_candado) { return _mapMobs.Count; } }
        }

        public static MonsterData? GetMonsterData(int monsterId)
        {
            return _monsters.TryGetValue(monsterId, out var data) ? data : null;
        }
    }
}
