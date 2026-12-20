using Jondo.Unity.Launcher;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Jondo.Unity.World.Content;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server
{
    public class MapInfo
    {
        public long MapId { get; set; }
        public int PosX { get; set; }
        public int PosY { get; set; }
        public int SubAreaId { get; set; }
        public bool Outdoor { get; set; }
        public string Name { get; set; }
        public long Flags { get; set; }
    }

    public class MapScrollAction
    {
        public long MapId { get; set; }
        public long RightMapId { get; set; }
        public long BottomMapId { get; set; }
        public long LeftMapId { get; set; }
        public long TopMapId { get; set; }
    }

    public static class MapManager
    {
        public static Dictionary<long, MapInfo> Maps = new Dictionary<long, MapInfo>();
        public static Dictionary<long, MapScrollAction> ScrollActions = new Dictionary<long, MapScrollAction>();
        public static Dictionary<long, List<int>> WalkableCells = new Dictionary<long, List<int>>();

        /// <summary>Cells that can be walked on during a fight (mov=1 and nonWalkableDuringFight=0).</summary>
        public static Dictionary<long, HashSet<int>> FightWalkableCells = new Dictionary<long, HashSet<int>>();

        /// <summary>Opaque cells (los=0): they break the line of sight of spells.</summary>
        public static Dictionary<long, HashSet<int>> LosBlockingCells = new Dictionary<long, HashSet<int>>();

        /// <summary>
        /// Cells a character can stand on outside fights (mov=1, nonWalkableDuringRP=0) that the
        /// roleplay set leaves out because it trims the borders. Where somebody crossing from the
        /// next map lands when the mirrored cell is a wall.
        /// </summary>
        public static Dictionary<long, HashSet<int>> EdgeCells = new Dictionary<long, HashSet<int>>();

        /// <summary>
        /// The cell changes a person has made, on top of the three generated files.
        /// </summary>
        /// <remarks>
        /// Without this the cell editor writes a file nobody reads. The three files in
        /// datos/ are remade by tools/ whenever it feels like it, so a fix made there disappears
        /// without a word; that is why ours lives in content/maps/cells.json and they are DELTAS -the
        /// changed cells, not the 560- and they are laid on top at start.
        ///
        /// The merge is done by CellContent.Apply, which is the same method the editor uses to
        /// draw the preview. Two implementations of this would agree with each other until the day
        /// someone fixed one.
        /// </remarks>
        private static void AplicarLasCasillasNuestras()
        {
            try
            {
                var nuestras = CellContent.Load(Paths.ContentFile(CellContent.AuthoredFile),
                                                mensaje => Console.WriteLine("[MapManager] " + mensaje));
                if (nuestras.Count == 0) return;

                // WalkableCells stores lists and the other two sets, so it goes through
                // a set and only what changes is turned back into a list.
                var pisables = new Dictionary<long, HashSet<int>>();
                foreach (var par in WalkableCells) pisables[par.Key] = new HashSet<int>(par.Value);

                CellContent.Apply(nuestras.Values, pisables, FightWalkableCells, LosBlockingCells);
                // A border cell walled up by hand is no landing either; the other two sets are already done.
                CellContent.Apply(nuestras.Values.Where(p => EdgeCells.ContainsKey(p.MapId)), EdgeCells,
                                  new Dictionary<long, HashSet<int>>(), new Dictionary<long, HashSet<int>>());

                foreach (var par in pisables) WalkableCells[par.Key] = par.Value.ToList();

                int mapas = nuestras.Values.Select(p => p.MapId).Distinct().Count();
                Console.WriteLine($"[MapManager] {nuestras.Count} cell(s) changed by hand on {mapas} map(s), " +
                                  "from content/maps/cells.json.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MapManager] The cells from content/ could not be applied: {ex.Message}");
            }
        }

        private static readonly object _loadLock = new object();

        /// <summary>The tables as they were read, once.</summary>
        private static (Dictionary<long, MapInfo> Maps, Dictionary<long, MapScrollAction> Scrolls,
                        Dictionary<long, List<int>> Walkable, Dictionary<long, HashSet<int>> Fight,
                        Dictionary<long, HashSet<int>> Sight, Dictionary<long, HashSet<int>> Edge)? _read;

        /// <summary>
        /// Reads the maps, once, into tables of their own; called again, it only puts back the
        /// tables as read wherever something has swapped one for another.
        /// </summary>
        /// <remarks>
        /// It used to empty the world's tables and fill them again, in place. With the tests'
        /// collections running side by side, one doing so left the others reading half a world --
        /// a raid's arena with no cell blocking sight, a dream's room with no map --, which is what
        /// made the CI fail now and then. Swapping a table for a new one never empties the one
        /// somebody else is still reading.
        /// </remarks>
        public static void Initialize()
        {
            lock (_loadLock)
            {
                if (_read is { } read)
                {
                    Maps = read.Maps;
                    ScrollActions = read.Scrolls;
                    WalkableCells = read.Walkable;
                    FightWalkableCells = read.Fight;
                    LosBlockingCells = read.Sight;
                    EdgeCells = read.Edge;
                    return;
                }
                Load();
                if (Maps.Count > 0) _read = (Maps, ScrollActions, WalkableCells, FightWalkableCells, LosBlockingCells, EdgeCells);
            }
        }

        private static void Load()
        {
            try
            {
                Maps = new Dictionary<long, MapInfo>();
                ScrollActions = new Dictionary<long, MapScrollAction>();
                WalkableCells = new Dictionary<long, List<int>>();
                FightWalkableCells = new Dictionary<long, HashSet<int>>();
                LosBlockingCells = new Dictionary<long, HashSet<int>>();
                EdgeCells = new Dictionary<long, HashSet<int>>();

                // Fight data. map_walkable_cells.json is no use here: it trims the map borders on
                // purpose so that mobs can be placed in roleplay, and on top of that it says
                // nothing about which cells block sight. This other file comes from the same place
                // (the client bundles) but keeps the whole map and carries the `los` field.
                string fightJsonPath = Paths.FightCellsJson;
                if (File.Exists(fightJsonPath))
                {
                    try
                    {
                        using var fDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(fightJsonPath));
                        foreach (var prop in fDoc.RootElement.EnumerateObject())
                        {
                            if (!long.TryParse(prop.Name, out long mId)) continue;

                            if (prop.Value.TryGetProperty("f", out var fArr))
                            {
                                var set = new HashSet<int>();
                                foreach (var e in fArr.EnumerateArray()) set.Add(e.GetInt32());
                                if (set.Count > 0) FightWalkableCells[mId] = set;
                            }
                            if (prop.Value.TryGetProperty("b", out var bArr))
                            {
                                var set = new HashSet<int>();
                                foreach (var e in bArr.EnumerateArray()) set.Add(e.GetInt32());
                                if (set.Count > 0) LosBlockingCells[mId] = set;
                            }
                        }
                        Console.WriteLine($"[MapManager] Loaded fight data for {FightWalkableCells.Count} maps ({LosBlockingCells.Count} with opaque cells).");
                    }
                    catch (Exception fex)
                    {
                        Console.WriteLine($"[MapManager] Error loading map_fight_cells.json: {fex.Message}");
                    }
                }
                else
                {
                    Console.WriteLine($"[MapManager] WARNING: {fightJsonPath} does not exist. No line of sight and no fight walkability.");
                }

                string walkableJsonPath = Paths.WalkableCellsJson;
                if (File.Exists(walkableJsonPath))
                {
                    try
                    {
                        string json = File.ReadAllText(walkableJsonPath);
                        using var doc = System.Text.Json.JsonDocument.Parse(json);
                        foreach (var prop in doc.RootElement.EnumerateObject())
                        {
                            if (long.TryParse(prop.Name, out long mId))
                            {
                                var cellList = new List<int>();
                                foreach (var elem in prop.Value.EnumerateArray())
                                {
                                    cellList.Add(elem.GetInt32());
                                }
                                if (cellList.Count > 0)
                                {
                                    WalkableCells[mId] = cellList;
                                }
                            }
                        }
                        Console.WriteLine($"[MapManager] Loaded walkable cell data for {WalkableCells.Count} maps from map_walkable_cells.json.");
                    }
                    catch (Exception wex)
                    {
                        Console.WriteLine($"[MapManager] Error loading map_walkable_cells.json: {wex.Message}");
                    }
                }

                string edgeJsonPath = Paths.EdgeCellsJson;
                if (File.Exists(edgeJsonPath))
                {
                    try
                    {
                        using var eDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(edgeJsonPath));
                        foreach (var prop in eDoc.RootElement.EnumerateObject())
                        {
                            if (!long.TryParse(prop.Name, out long mId)) continue;
                            var set = new HashSet<int>();
                            foreach (var e in prop.Value.EnumerateArray()) set.Add(e.GetInt32());
                            if (set.Count > 0) EdgeCells[mId] = set;
                        }
                        Console.WriteLine($"[MapManager] Loaded standable border cells for {EdgeCells.Count} maps.");
                    }
                    catch (Exception eex)
                    {
                        Console.WriteLine($"[MapManager] Error loading map_edge_cells.json: {eex.Message}");
                    }
                }

                AplicarLasCasillasNuestras();

                using (var connection = new SqliteConnection(DatabaseManager.WorldConnectionString))
                {
                    connection.Open();

                    // 1. Load Positions & Flags
                    var infoCommand = connection.CreateCommand();
                    infoCommand.CommandText = "SELECT p.MapId, p.PosX, p.PosY, p.SubAreaId, p.Outdoor, p.Name, t.Data FROM MapPositions p LEFT JOIN MapTemplates t ON p.MapId = t.Id;";
                    int infoCount = 0;
                    using (var reader = infoCommand.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            long mapId = reader.GetInt64(0);
                            int subAreaId = reader.GetInt32(3);
                            if (subAreaId == 444)
                            {
                                subAreaId = 20663;
                            }

                            long flags = 0;
                            if (!reader.IsDBNull(6))
                            {
                                try
                                {
                                    using var tDoc = System.Text.Json.JsonDocument.Parse(reader.GetString(6));
                                    if (tDoc.RootElement.TryGetProperty("m_flags", out var fElem))
                                    {
                                        flags = fElem.GetInt64();
                                    }
                                }
                                catch { }
                            }

                            var info = new MapInfo
                            {
                                MapId = mapId,
                                PosX = reader.GetInt32(1),
                                PosY = reader.GetInt32(2),
                                SubAreaId = subAreaId,
                                Outdoor = reader.GetInt32(4) == 1,
                                Name = reader.IsDBNull(5) ? "" : reader.GetString(5),
                                Flags = flags
                            };
                            Maps[mapId] = info;
                            infoCount++;
                        }
                    }
                    Console.WriteLine($"[MapManager] Loaded {infoCount} map info records (with flags) from database successfully.");

                    // 2. Load Scrolls
                    var scrollCommand = connection.CreateCommand();
                    scrollCommand.CommandText = "SELECT MapId, RightMapId, BottomMapId, LeftMapId, TopMapId FROM MapScrolls;";
                    int scrollCount = 0;
                    using (var reader = scrollCommand.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            long mapId = reader.GetInt64(0);
                            var action = new MapScrollAction
                            {
                                MapId = mapId,
                                RightMapId = reader.GetInt64(1),
                                BottomMapId = reader.GetInt64(2),
                                LeftMapId = reader.GetInt64(3),
                                TopMapId = reader.GetInt64(4)
                            };
                            ScrollActions[mapId] = action;
                            scrollCount++;
                        }
                    }
                    Console.WriteLine($"[MapManager] Loaded {scrollCount} map scroll action records from database successfully.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MapManager] Error loading maps from database: {ex.Message}");
            }
        }

        /// <summary>
        /// Whether a map's coordinates are a place on the world map, which a [x,y] link can point at.
        /// </summary>
        /// <remarks>
        /// [0,0] is a real square -- Amakna's village -- and also what 3,357 maps carry for having
        /// none: the Koliseo's arenas («Ecaflip City (Duel)», 233313286), instances, houses. A real
        /// [0,0] has a neighbour one step away with the coordinates that go with it; of the 3,357,
        /// eleven do. The arenas have neighbours too, at [0,0] as well.
        /// </remarks>
        public static bool OnTheWorldMap(long mapId)
        {
            var map = GetMapInfo(mapId);
            if (map == null) return false;
            if (map.PosX != 0 || map.PosY != 0) return true;
            if (!ScrollActions.TryGetValue(mapId, out var scroll)) return false;
            return OneStep(scroll.RightMapId, 1, 0) || OneStep(scroll.BottomMapId, 0, 1)
                   || OneStep(scroll.LeftMapId, -1, 0) || OneStep(scroll.TopMapId, 0, -1);

            static bool OneStep(long next, int x, int y)
                => next > 0 && GetMapInfo(next) is { } there && there.PosX == x && there.PosY == y;
        }

        public static MapInfo GetMapInfo(long mapId)
        {
            if (Maps.TryGetValue(mapId, out var info))
            {
                return info;
            }
            return null;
        }

        /// <summary>The arenas' flags in the world's map data.</summary>
        public const int ArenaFlags = 69262589;

        /// <summary>A raid floor's arenas: <see cref="ArenaFlags"/> plus bit 17.</summary>
        public const int RaidArenaFlags = 69393661;

        /// <summary>
        /// Whether a map is a fight's arena: no position and the arena flags, a raid floor's
        /// included. A tactical board with no way out, never a place to stand outside a fight.
        /// </summary>
        public static bool IsArena(long mapId) => Maps.TryGetValue(mapId, out var info) && IsArena(info);

        private static bool IsArena(MapInfo info)
            => info.PosX == 0 && info.PosY == 0 && (info.Flags == ArenaFlags || info.Flags == RaidArenaFlags);

        // deterministic assignment so that at least the same map always ends up using the same arena.
        private static long Hashed(long mapId, IReadOnlyList<long> pool) => pool[(int)(Math.Abs(mapId) % pool.Count)];

        public static long ResolveArenaMapId(long roleplayMapId) => ResolveArenaMapId(roleplayMapId, Maps);

        /// <summary>
        /// The board of an adventure room's advanced twin, or zero for any other map.
        /// </summary>
        /// <remarks>
        /// La Source's adventure rooms (client 3.8: the rooms of dungeons 209, 211, 213, 215, 217
        /// and 219, whose subareas are evolutive) have no board of their own: their id plus four
        /// is no map, and the client flags no placement on them. Each is drawn cell for cell like
        /// one room of the advanced dungeon at the same door with the same bosses, at the same
        /// place of the world, and that room's board the client does flag. The bosses' spells are
        /// written for those boards: the Cólera de la Protectora's starting spell (32972)
        /// teleports her to cell 261 and lays her body on the eight cells round it, all of them
        /// ground on the Arena's board (245628932) and none of them on the fight maps the rule
        /// took instead (185992198), where she stayed wherever she had been placed and no start
        /// cell saw her. Which board the adventure fight is fought on is INFERRED (no capture):
        /// the room's drawing and the boss's own cells say it.
        /// </remarks>
        internal static long AdventureTwinBoard(long roomId, IReadOnlyDictionary<long, MapInfo> maps)
        {
            if (!maps.TryGetValue(roomId, out var info) || !Managers.AdventureMode.IsEvolutive(info.SubAreaId)) return 0;
            var dungeon = Managers.DungeonManager.OfRoom(roomId);
            if (dungeon == null || !WalkableCells.TryGetValue(roomId, out var drawn) || drawn.Count == 0) return 0;
            var drawing = new HashSet<int>(drawn);
            foreach (var advanced in Managers.DungeonManager.All.Values.OrderBy(d => d.Id))
            {
                if (advanced.Id == dungeon.Id || advanced.EntranceMapId != dungeon.EntranceMapId
                    || !advanced.Bosses.SequenceEqual(dungeon.Bosses)) continue;
                foreach (long room in advanced.Rooms)
                {
                    if (!maps.TryGetValue(room, out var twin) || Managers.AdventureMode.IsEvolutive(twin.SubAreaId)
                        || twin.PosX != info.PosX || twin.PosY != info.PosY) continue;
                    if (!WalkableCells.TryGetValue(room, out var cells) || !drawing.SetEquals(cells)) continue;
                    long board = Managers.DungeonPlacements.BoardOf(room);
                    if (board != 0 && maps.ContainsKey(board)) return board;
                }
            }
            return 0;
        }

        /// <summary>The same, over a given set of maps: the tests' own, never the world's swapped under the others.</summary>
        internal static long ResolveArenaMapId(long roleplayMapId, IReadOnlyDictionary<long, MapInfo> maps)
        {
            // A measured arena rules over any rule
            long measuredArena = Managers.MeasuredArenas.Of(roleplayMapId);
            if (measuredArena != 0 && maps.ContainsKey(measuredArena)) return measuredArena;

            // A pool of measured arenas, pick one of them using the hash
            var measuredPool = Managers.MeasuredArenas.ArenasOf(roleplayMapId).Where(maps.ContainsKey).ToList();
            if (measuredPool.Count > 0) return Hashed(roleplayMapId, measuredPool);

            // A dungeon room fights on its own twin arena, the one whose placement is the room's
            long dungeonBoard = Managers.DungeonPlacements.BoardOf(roleplayMapId);
            if (dungeonBoard != 0 && maps.ContainsKey(dungeonBoard)) return dungeonBoard;

            // An adventure room, which has none, fights on its advanced twin's (AdventureTwinBoard)
            long twinBoard = AdventureTwinBoard(roleplayMapId, maps);
            if (twinBoard != 0) return twinBoard;

            // A temporal anomaly's room fights on its place's arena (AnomalyPlaces).
            long anomaly = Managers.AnomalyPlaces.ArenaOf(roleplayMapId);
            if (anomaly != 0 && maps.ContainsKey(anomaly)) return anomaly;

            if (!maps.TryGetValue(roleplayMapId, out var info)) return roleplayMapId;

            // A map that is an arena already is fought on as it is.
            if (IsArena(info))
                return roleplayMapId;

            // A raid floor's own arenas: its maps without a position and with the arena flags plus
            // bit 17 -- five on each of the Gigalodón's floors, fight layouts drawn for it
            var raidArenas = maps.Values
                .Where(m => m.SubAreaId == info.SubAreaId && m.PosX == 0 && m.PosY == 0 && m.Flags == RaidArenaFlags)
                .Select(m => m.MapId)
                .OrderBy(id => id)
                .ToList();
            if (raidArenas.Count > 0) return raidArenas[(int)(Math.Abs(roleplayMapId) % raidArenas.Count)];

            // Some arenas are named and excluded from the general rule below
            // If the area name matches the battle arena name, pick it
            if (!string.IsNullOrEmpty(info.Name))
            {
                var sameName = maps.Values
                    .Where(m => m.SubAreaId == info.SubAreaId && m.PosX == 0 && m.PosY == 0
                            && m.Flags == ArenaFlags && m.Name == info.Name)
                    .Select(m => m.MapId)
                    .OrderBy(id => id)
                    .ToList();
                if (sameName.Count > 0) return Hashed(roleplayMapId, sameName);
            }

            // The Santuario's arenas have a square: each of its maps fought on has a twin, a map
            // without a name on the same square of the same zone with the arena flags -- the Obra's
            // [22,8] is fought on 238294018, the tower's dungeons on 238295313 --, and the castle's
            // corridor rooms, with none, fight on the zone's two arenas no map is twin to, the
            // bare boards the guides speak of ("Les maps de combat du Corridor n'ont aucun
            // obstacle"). Only raids: 57 such twins stand in 21 subareas of the world, whose fights
            // the measured rule below already places.
            if (Jondo.Unity.World.Content.Raids.BySubArea(info.SubAreaId) != null)
            {
                var positioned = maps.Values
                    .Where(m => m.SubAreaId == info.SubAreaId && m.MapId != roleplayMapId
                             && !(m.PosX == 0 && m.PosY == 0) && string.IsNullOrEmpty(m.Name) && m.Flags == ArenaFlags)
                    .OrderBy(m => m.MapId)
                    .ToList();
                var twins = positioned.Where(m => m.PosX == info.PosX && m.PosY == info.PosY).Select(m => m.MapId).ToList();
                if (twins.Count > 0) return Hashed(roleplayMapId, twins);

                var named = maps.Values.Where(m => m.SubAreaId == info.SubAreaId && !string.IsNullOrEmpty(m.Name))
                                       .Select(m => (m.PosX, m.PosY)).ToHashSet();
                var loose = positioned.Where(m => !named.Contains((m.PosX, m.PosY))).Select(m => m.MapId).ToList();
                if (loose.Count > 0) return Hashed(roleplayMapId, loose);
            }

            // A subarea uses a pool of 5 open world arenas and is defaulted if provided in content/fight/arenas.json
            // Every specific battle area in the zone (temples, mines, dungeons) has been settled above.
            // Similar behavior as open_world_arenas below, but this block is manually tested
            // and should be prioritized over the default rule
            var globalPool = Managers.MeasuredArenas.PoolOf(info.SubAreaId).Where(maps.ContainsKey).ToList();
            if (globalPool.Count > 0) return Hashed(roleplayMapId, globalPool);

            // Do NOT return the roleplay map here for outdoor maps: the reference capture proves
            // the opposite. The Incarnam fight at (-2,-3) -- an OUTDOOR map with real coordinates,
            // 154010883 -- was fought in arena 153891076. Proof: 6 out of 6 fighter positions are
            // walkable in the arena and 0 out of 6 in the roleplay map. With the early return,
            // every open-air fight stayed on the roleplay map: no arena and therefore no scene
            // change and no music.
            var arenas = maps.Values
                .Where(m => m.SubAreaId == info.SubAreaId
                         && m.PosX == 0 && m.PosY == 0
                         && m.Outdoor == true
                         && string.IsNullOrEmpty(m.Name)
                         && m.Flags == 69262589)
                .Select(m => m.MapId)
                .Where(id => WalkableCells.TryGetValue(id, out var c) && c.Count >= 40)
                .OrderBy(id => id)
                .ToList();

            // No outdoor arena found with the current data
            // Wider the search by adding indoor and named locations
            if (arenas.Count == 0)
                arenas = maps.Values
                    .Where(m => m.SubAreaId == info.SubAreaId
                             && m.PosX == 0 && m.PosY == 0
                             && m.Flags == 69262589)
                    .Select(m => m.MapId)
                    .Where(id => WalkableCells.TryGetValue(id, out var c) && c.Count >= 40)
                    .OrderBy(id => id)
                    .ToList();

            // Unless specified, arenas that belong to a dedicated place are nobody else's: exclude of the default general pool.
            arenas = arenas.Where(id => !Managers.MeasuredArenas.IsReserved(id)).ToList();

            // A subarea with no arena of its own fights on the family of arenas drawn most like its
            // maps (datos/open_world_arenas.json). The real game never fights on the roleplay map
            if (arenas.Count == 0)
            {
                // First try the open world areas measured in open_world_arenas.json
                arenas = OpenWorldArenasOf(info.SubAreaId).Where(maps.ContainsKey).OrderBy(id => id).ToList();

                // No open world arena is found, like a quest's cave with two maps and no monsters, the
                // Cueva de la conciencia (940) -- fights on the «Fight maps» (1036) themselves,
                // still never on the roleplay map. Unless the map flags fight cells of its own:
                // a boss room with no board (Missiz Freezz's) is fought on itself, as measured.
                if (arenas.Count == 0 && Managers.MapPlacements.Of(roleplayMapId) == null)
                    arenas = maps.Values.Where(m => m.SubAreaId == FightMapsSubArea && IsArena(m))
                                        .Select(m => m.MapId).OrderBy(id => id).ToList();
                return arenas.Count == 0 ? roleplayMapId : Hashed(roleplayMapId, arenas);
            }

            // The same block of ids first. A subarea's arenas can come in more than one family:
            // the Edge of the Evil Forest (22) has five next to its maps (882176xx) and five
            // underground ones (994851xx), and the hash below put a fight at (-1,14) in a cave.
            var sameBlock = arenas.Where(id => id >> 16 == roleplayMapId >> 16).ToList();
            if (sameBlock.Count > 0) arenas = sameBlock;
            else
            {
                // None in its block: the family drawn most like this map, when the maps' scenery
                // tells one (datos/open_world_arenas.json, «maps»). The Rocky Roads (525) have four
                // boards of their open air and five of a mine, and the hash fought the ruffians'
                // camp of [-30,-19] underground; the Cania Fields' (68) only one is a house's hall.
                var drawnLikeIt = ArenasDrawnLike(roleplayMapId).Where(maps.ContainsKey).OrderBy(id => id).ToList();
                if (drawnLikeIt.Count > 0) return drawnLikeIt[(int)(Math.Abs(roleplayMapId) % drawnLikeIt.Count)];
            }

            // Pairing by a fixed id offset. There is no single rule for the whole game, but within
            // a given zone the arena id is the roleplay map id plus a small, constant offset.
            // This rule is the last one checked because it can lead to false positives, but is
            // nonetheless accurate most of the time
            // Verified against real data:
            //   Astrub City (y=-18): 191102978 -> 191102984, 191104002 -> 191104008,
            //                        191105026 -> 191105032, 191106050 -> 191106056   (+6)
            //   Tutorial maps                                                          (+4)
            // We try the small offsets in order and keep the first one that lands on a valid arena
            // in the same subarea.
            foreach (int delta in new[] { 4, 6, 2, 8, 10, 12, 14, 16 })
            {
                if (arenas.Contains(roleplayMapId + delta))
                    return roleplayMapId + delta;
            }

            // No recognizable offset: deterministic assignment.
            return Hashed(roleplayMapId, arenas);
        }

        /// <summary>The client's «Fight maps» subarea: boards borrowed by places with none of their own.</summary>
        public const int FightMapsSubArea = 1036;

        /// <summary>The file of the open world's borrowed fight maps, in datos/.</summary>
        public const string OpenWorldArenasFile = "open_world_arenas.json";

        private static Dictionary<int, long[]>? _openWorldArenas;
        private static Dictionary<long, long[]> _arenasByMap = new();
        private static readonly object _openWorldLock = new object();

        /// <summary>
        /// The arenas a subarea with none of its own fights on: the family of arenas drawn most like
        /// its maps, out of the client's map bundles (tools/extract_open_world_arenas.py). Empty
        /// when the subarea is not in the file.
        /// </summary>
        public static IReadOnlyList<long> OpenWorldArenasOf(int subAreaId)
        {
            lock (_openWorldLock)
            {
                _openWorldArenas ??= ReadOpenWorldArenas();
                return _openWorldArenas.TryGetValue(subAreaId, out var pool) ? pool : Array.Empty<long>();
            }
        }

        /// <summary>
        /// The family of arenas one map in particular fights on, in a subarea whose own arenas are of
        /// several places or of another; empty when the subarea's rule needs no help.
        /// </summary>
        public static IReadOnlyList<long> ArenasDrawnLike(long roleplayMapId)
        {
            lock (_openWorldLock)
            {
                _openWorldArenas ??= ReadOpenWorldArenas();
                return _arenasByMap.TryGetValue(roleplayMapId, out var family) ? family : Array.Empty<long>();
            }
        }

        private static Dictionary<int, long[]> ReadOpenWorldArenas()
        {
            var pools = new Dictionary<int, long[]>();
            var byMap = new Dictionary<long, long[]>();
            _arenasByMap = byMap;
            try
            {
                string path = Paths.Resolve(OpenWorldArenasFile);
                if (!File.Exists(path)) return pools;
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
                foreach (var entry in doc.RootElement.GetProperty("subareas").EnumerateArray())
                {
                    int subArea = entry.GetProperty("subArea").GetInt32();
                    long[] arenas = entry.GetProperty("arenas").EnumerateArray().Select(a => a.GetInt64()).Where(a => a > 0).ToArray();
                    if (arenas.Length > 0) pools[subArea] = arenas;
                }
                if (doc.RootElement.TryGetProperty("maps", out var families))
                    foreach (var entry in families.EnumerateArray())
                    {
                        long[] arenas = entry.GetProperty("arenas").EnumerateArray().Select(a => a.GetInt64()).Where(a => a > 0).ToArray();
                        if (arenas.Length == 0) continue;
                        foreach (var map in entry.GetProperty("maps").EnumerateArray()) byMap[map.GetInt64()] = arenas;
                    }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MapManager] Could not read {OpenWorldArenasFile}: {ex.Message}");
            }
            return pools;
        }

        /// <summary>Cells walkable during a fight; falls back to the roleplay ones when there is no data.</summary>
        public static HashSet<int> GetFightWalkable(long mapId)
        {
            if (FightWalkableCells.TryGetValue(mapId, out var set)) return set;
            if (WalkableCells.TryGetValue(mapId, out var list)) return new HashSet<int>(list);
            return null;
        }

        /// <summary>
        /// The ground of a fight in progress: its board's fight cells plus the ones the fight added
        /// to it (4075 on cells the board lacks, <see cref="Jondo.Unity.World.Fights.FightInstance.EnabledCells"/>).
        /// The board's own set when the fight added none -- the live one, never to be changed --,
        /// null when the board has no data (anything goes, as for the map id).
        /// </summary>
        public static HashSet<int> GetFightWalkable(Jondo.Unity.World.Fights.FightInstance fight)
        {
            var board = GetFightWalkable(fight.ArenaMapId);
            if (board == null || fight.EnabledCells.Count == 0) return board;
            var ground = new HashSet<int>(board);
            ground.UnionWith(fight.EnabledCells);
            return ground;
        }

        /// <summary>
        /// Every cell a character can stand on outside fights, borders included; null when the
        /// map's border cells were never extracted.
        /// </summary>
        public static HashSet<int> GetStandable(long mapId)
        {
            if (!EdgeCells.TryGetValue(mapId, out var edge)) return null;
            var set = new HashSet<int>(edge);
            if (WalkableCells.TryGetValue(mapId, out var list)) set.UnionWith(list);
            return set;
        }

        /// <summary>Cells that break the line of sight; empty if the map has none.</summary>
        public static HashSet<int> GetLosBlockers(long mapId)
            => LosBlockingCells.TryGetValue(mapId, out var set) ? set : null;

        /// <summary>
        /// Whether you can walk from one map straight into the other.
        /// </summary>
        /// <remarks>
        /// Nobody asked this before, and that was the hole: the map-change request carries the
        /// destination the CLIENT wants, and the server wrote it into the session and saved it to
        /// the database without ever asking whether the two maps touch. One edited packet put a
        /// character on any of the 15,360 maps in the game -- past a zaap they had not unlocked,
        /// inside a dungeon, on top of somebody else -- and the world had no way to notice, because
        /// from that point on the session genuinely believed it was there.
        ///
        /// The four neighbours come from MapScrolls, which is the game's own answer to this
        /// question. Measured before trusting it: 15,360 maps with a position, 17,353 scroll rows,
        /// and <b>zero</b> maps without one, so refusing what is not a neighbour cannot strand
        /// anybody on a map the data forgot about.
        ///
        /// This is only about walking off an edge. Zaaps, doors and teleports arrive by other
        /// routes and answer to their own rules.
        /// </remarks>
        public static bool IsNeighbour(long fromMapId, long toMapId)
        {
            if (toMapId <= 0 || fromMapId == toMapId) return false;
            if (!ScrollActions.TryGetValue(fromMapId, out var scroll) || scroll == null) return false;

            return scroll.RightMapId == toMapId
                || scroll.BottomMapId == toMapId
                || scroll.LeftMapId == toMapId
                || scroll.TopMapId == toMapId;
        }

        public static MapScrollAction GetScrollAction(long mapId)
        {
            if (ScrollActions.TryGetValue(mapId, out var action))
            {
                return action;
            }
            return null;
        }

        public static bool IsCellWalkable(long mapId, int cellId)
        {
            if (WalkableCells.TryGetValue(mapId, out var cells))
            {
                return cells.Contains(cellId);
            }
            return true;
        }

        public static int GetNearestWalkableCell(long mapId, int targetCellId)
        {
            if (!WalkableCells.TryGetValue(mapId, out var cells) || cells.Count == 0)
            {
                return targetCellId;
            }
            if (cells.Contains(targetCellId))
            {
                return targetCellId;
            }

            int targetRow = targetCellId / 14;
            int targetCol = targetCellId % 14;

            int bestCell = cells[0];
            double minDistance = double.MaxValue;

            foreach (var cell in cells)
            {
                int r = cell / 14;
                int c = cell % 14;
                double dist = Math.Pow(r - targetRow, 2) + Math.Pow(c - targetCol, 2);
                if (dist < minDistance)
                {
                    minDistance = dist;
                    bestCell = cell;
                }
            }
            return bestCell;
        }
    }
}
