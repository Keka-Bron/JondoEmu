using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.World.Content;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The dungeons: which maps are their rooms, where you go in and where you come out.
    ///
    /// It comes from the client's own data through extract_dungeons.py, and it is the only
    /// topology the game publishes beyond the 2.223 entries of MapScrolls. 187 dungeons, 763
    /// rooms and 159 entrance and exit maps — of which only 17 rooms had a MapScrolls row, so
    /// nearly all of it is new.
    ///
    /// Two things it is NOT:
    ///
    ///   - Entrances and exits are not border neighbours. entranceMapId is the map OUTSIDE with
    ///     the door on it, and in most dungeons the exit is that same map. They have no business
    ///     in MapScrolls.
    ///   - The order of the rooms is the order the data gives, and there is nothing to say it is
    ///     the order they are walked in. The Biblioteca del Maestro Cuerbok lists its three at
    ///     x = -14, -13, -15, which is not a progression. <see cref="NextRoom"/> follows it
    ///     anyway because it is the best there is, and it says so here rather than pretending.
    ///
    /// It is wired up now: <see cref="Handlers.DungeonHandler"/> takes the key at the door and
    /// puts the player in the first room, and the end of a fight moves them on to the next room
    /// or out through the exit.
    ///
    /// The walking order was doubted here for good reason and it has since been checked against a
    /// real playthrough. In the capture of the Corte del Jalató Real the player goes
    /// 121373185 → 121374209 → 121375233 → 121373187 → 121374211, which is exactly the order the
    /// data lists. That is one dungeon of 187, so the doubt stands for the other 186 — but the
    /// order is no longer only a guess.
    /// </summary>
    public static class DungeonManager
    {
        /// <summary>
        /// A lobby and the rooms around it: Kolosso's Caverns' first room and its four relic
        /// rooms. Each of those rooms has its door in the lobby, and the lobby leads on to
        /// <see cref="Then"/> once every one of them is won.
        /// </summary>
        public sealed class DungeonHub
        {
            public long Room { get; init; }

            /// <summary>Each room around the lobby, with the lobby cell a win in it lands on.</summary>
            public Dictionary<long, int> Rooms { get; } = new();

            public long Then { get; init; }

            /// <summary>Where in <see cref="Then"/> the last win lands: the map's centre unless written.</summary>
            public int ThenCell { get; init; } = 280;

            /// <summary>
            /// Where a win in <paramref name="room"/> leads, given the rooms already won in this
            /// run: back to the lobby while any room is left, on to <see cref="Then"/> after the
            /// last. Null for a room that is not around this lobby.
            /// </summary>
            public (long Map, int Cell)? AfterAWin(long room, IReadOnlyCollection<long> wonBefore)
            {
                if (!Rooms.TryGetValue(room, out int cell)) return null;
                bool allWon = Rooms.Keys.All(r => r == room || wonBefore.Contains(r));
                return allWon ? (Then, ThenCell) : (Room, cell);
            }
        }

        public sealed class Dungeon
        {
            public int Id { get; set; }
            public string Name { get; set; } = "";
            public int MinLevel { get; set; }
            public int OptimalLevel { get; set; }
            public int Difficulty { get; set; }
            public long EntranceMapId { get; set; }
            public long ExitMapId { get; set; }
            /// <summary>A repeat run quest offered automatically by successful admission.</summary>
            public int AdmissionQuest { get; set; }
            /// <summary>The rooms, in the order the client's data lists them.</summary>
            public List<long> Rooms { get; } = new List<long>();
            public List<int> Bosses { get; } = new List<int>();

            /// <summary>
            /// The dungeon an expedition is named after, whose boss it brings and whose fight it
            /// follows (<see cref="GiveExpeditionsTheirBosses"/>); 0 for any other dungeon.
            /// </summary>
            public int BaseId { get; set; }

            /// <summary>Whether the keyring opens it as well as its own key. 107 of the 187.</summary>
            public bool OnKeyring { get; set; }

            /// <summary>
            /// Whether the automatic dungeon search offers it: the client data's autoGroup, 117 of
            /// the 187 (Matchmaking).
            /// </summary>
            public bool AutoGroup { get; set; }

            /// <summary>
            /// Written by hand in content/world/dungeons.json, its rooms in the order they are
            /// fought: the mini-dungeons a quest NPC takes you into, which the catalogue lacks.
            /// </summary>
            public bool Authored { get; set; }

            /// <summary>
            /// Whether a hand-written dungeon still has a guardian who takes its key or the keyring at its
            /// entrance («door» in content/world/dungeons.json), as the catalogue's do.
            /// </summary>
            public bool KeepsADoor { get; set; }

            /// <summary>
            /// The map where its keeper takes the keys («doorMap»), when it is not the entrance: between the two
            /// stands the Dragon Pig's labyrinth. Zero for every other dungeon.
            /// </summary>
            public long DoorMapId { get; set; }

            /// <summary>
            /// The rooms a party goes through in halves («apart»), each by a door of its own: the Great Ougaa's from the
            /// Third to the Sixth. Whoever's heroes stay where they are leaves them there as he would outside.
            /// </summary>
            public HashSet<long> ApartRooms { get; } = new();

            /// <summary>
            /// What has to be in the bag to get in: item id and how many. 126 of the 187 ask for
            /// something.
            /// </summary>
            /// <remarks>
            /// It was in the client's data all along and the extractor was dropping it. The Jalató
            /// dungeon asks for item 1568, "Llave de la Corte del Jalató Real", and the capture of
            /// somebody walking in shows the guardian asking "¿Seguro que quieres utilizar el
            /// manojo de llaves para entrar?" before taking it.
            /// </remarks>
            public List<(int Item, int Count)> Required { get; } = new List<(int, int)>();

            /// <summary>
            /// The last room, where the boss stands. Zero when it has no rooms.
            /// </summary>
            /// <remarks>
            /// Not always <c>Rooms[^1]</c>: the catalogue sometimes trails a hub or an Exit after
            /// the real boss room, and a failed reorder used to leave First Room at the end.
            /// <see cref="OrderRooms"/> picks it; until then it falls back to the last entry.
            /// </remarks>
            public long LastRoom { get; internal set; }

            /// <summary>The room you start in.</summary>
            public long FirstRoom => Rooms.Count == 0 ? 0 : Rooms[0];

            /// <summary>
            /// The monsters, not bosses, that a quest asks to beat in one of its rooms: room → them.
            /// Dramak, the mini-boss of his theatre's fourth auditorium, whom «Ainsi font les petites
            /// marionnettes» (1425's 7920) wants beaten there.
            /// </summary>
            public Dictionary<long, List<int>> Quarry { get; } = new();

            /// <summary>
            /// The monsters a person wrote for a room of a hand-written dungeon (content/world/dungeons.json
            /// «quarry»), put into <see cref="Quarry"/> with the quests' own: Capsálocke in the room of
            /// Lord Crow's library that leads to the throne, which no objective names a map for.
            /// </summary>
            public Dictionary<long, List<int>> WrittenQuarry { get; } = new();

            /// <summary>
            /// Who a room of a hand-written dungeon is made of (content/world/dungeons.json
            /// «roster»), in the place of its subarea's monsters: Lord Crow's library's subarea 211
            /// lists Capsálocke's companions and the Master's together, and each room has its own.
            /// </summary>
            public Dictionary<long, List<int>> WrittenRoster { get; } = new();

            /// <summary>
            /// The rooms of a hand-written dungeon that are only walked through (content/world/dungeons.json
            /// «empty»): nobody is put in them, and the door at their far side leads on. The Dragon
            /// Pig's Den alternates them with its fights -- «Rien de spécial dans cette salle
            /// continuez jusque la prochaine» (Dofus pour les noobs, «Antre du Dragon Cochon»).
            /// A catalogue dungeon takes it from its «_overrides» patch: the Zuhul terraces (208,
            /// 221-225), whose fights are scripted and never a group standing on the map.
            /// </summary>
            public HashSet<long> EmptyRooms { get; } = new();

            /// <summary>
            /// The rooms whose guide counts the monsters beside the boss (content/world/dungeons.json
            /// «sizes»): room → how many by fighters, 1, 2, 3 and on, the last repeating. Such a room
            /// fights its bosses ON TOP of that many -- «il y aura le boss + 4 monstres», nine
            /// enemies for eight players (Dofus pour les noobs, «Archives d'Écorce») -- where every
            /// other room counts them among clamp(fighters, 4, 8), as the jalatós capture shows.
            /// </summary>
            public Dictionary<long, int[]> Sizes { get; } = new();

            /// <summary>Ordered members at explicit one-based grades. Sizes chooses a prefix of each list.</summary>
            public Dictionary<long, List<(int Monster, int Grade)>> Lineups { get; } = new();

            /// <summary>
            /// Where a win in a room of a hand-written dungeon leads when it is not the next room of
            /// the list (content/world/dungeons.json «next», room to room). A branched dungeon is
            /// written in the client's room numbers, one branch after the other, so the last room
            /// of the first branch points past the second: the Blacksmith Dungeon's Fifth Room
            /// opens on the boss room, not on the Sixth Room that follows it in the list.
            /// </summary>
            public Dictionary<long, long> WrittenNext { get; } = new();

            /// <summary>
            /// A hand-written dungeon's lobby (content/world/dungeons.json «hub»), or null. Its rooms
            /// are fought in any order through the lobby's doors, and a win in one leads back to the
            /// lobby until all of them are won.
            /// </summary>
            public DungeonHub? Hub { get; set; }

            /// <summary>
            /// The rooms of a hand-written dungeon whose monsters are fought alone, all of them and
            /// nobody else (content/world/dungeons.json «alone»): the Dragon Pig's Den's eleventh,
            /// its mini-boss the Gorgouille, whose side of the map has one starting cell.
            /// </summary>
            public Dictionary<long, List<int>> AloneRooms { get; } = new();

            /// <summary>
            /// Its rooms not to linger in, if it has any (content/world/dungeons.json «lingering»,
            /// <see cref="LingeringRooms"/>): the Dragon Pig's Den's two gas rooms.
            /// </summary>
            public LingeringRooms.Rule? Lingering { get; set; }

            /// <summary>
            /// Whether its bosses are fought alone in their room (<see cref="BossFightsAlone"/>, or
            /// «bossAlone» in content/world/dungeons.json), and all of them by whoever comes in.
            /// </summary>
            public bool BossAlone { get; set; }

            /// <summary>
            /// The colour rooms of a hand-written dungeon (content/world/dungeons.json «colours»), or
            /// null: each of its rooms holds one group per colour, and the colours won lead to the
            /// boss room (<see cref="DungeonPuddles"/>). The Gelatinous Dimension.
            /// </summary>
            public ColourRooms? Colours { get; set; }
        }

        /// <summary>
        /// A dungeon whose rooms hold one group per colour, each led by a majority of one monster, and
        /// whose boss room is chosen by the colours beaten: «Dans chaque salle du donjon, il y a 4
        /// groupes» and «vous affronterez la Gelée qui correspond à votre nombre le plus élevé de
        /// flaque» (Dofus pour les noobs, «Gelaxième Dimension»).
        /// </summary>
        public sealed class ColourRooms
        {
            /// <summary>The colours in their order, as their majority monster, and the room of the boss each leads to.</summary>
            public List<(int Monster, long Room)> Royals { get; } = new();

            /// <summary>The room every colour together leads to; 0 when there is none.</summary>
            public long All { get; set; }

            /// <summary>The majority monsters of the groups, in their order.</summary>
            public IEnumerable<int> Monsters => Royals.Select(r => r.Monster);

            /// <summary>Whether that map is one of the boss rooms the colours lead to.</summary>
            public bool LeadsTo(long map) => map != 0 && (map == All || Royals.Any(r => r.Room == map));
        }

        /// <summary>
        /// The dungeons whose boss stands alone in his room, not leading a group the room fills up to
        /// eight. The Giant Kralamoure (31): «Troisième et dernier combat : le Kralamoure Géant»,
        /// nobody else (wiki-dofus, Dofus pour les noobs); composed like the others, he came with
        /// seven of his lair's monsters. The Tynril's Laboratory (51): its four Tynrils «ne sont pas
        /// accompagnés d'autres monstres du donjon» (Dofus pour les noobs); a team of five or more
        /// found the dungeon's other monsters with them. Dramak's Theatre (72): the Puppet Master
        /// fights with the five Marionettes he summons, and turns vulnerable «une fois que les 5
        /// Marionnettes ont été éliminées et qu'il est seul sur le terrain» (Dofus pour les noobs,
        /// «Théâtre de Dramak»). Nothing in the client's data says it.
        /// </summary>
        public static readonly int[] BossFightsAlone = { 31, 51, 72 };

        /// <summary>
        /// The dungeons as one set: <see cref="Initialize"/> fills a new one on its own thread and
        /// publishes it whole, so a reader meanwhile sees the old dungeons or the new ones. It used
        /// to empty them in place, and a search window opened in that moment listed none.
        /// </summary>
        private sealed class Tables
        {
            public readonly Dictionary<int, Dungeon> ById = new();
            public readonly Dictionary<long, List<Dungeon>> ByRoom = new();
        }

        private static volatile Tables _published = new();
        [ThreadStatic] private static Tables? _building;
        private static Tables Current => _building ?? _published;

        private static Dictionary<int, Dungeon> _byId => Current.ById;

        /// <summary>Every dungeon a map belongs to. A map can be a room of more than one.</summary>
        private static Dictionary<long, List<Dungeon>> _byRoom => Current.ByRoom;

        public static IReadOnlyDictionary<int, Dungeon> All => _byId;
        public static bool IsLoaded => _byId.Count > 0;

        public static void Initialize() => InitializeFromFiles(Paths.DungeonsJson, Paths.ContentFile(AuthoredFile));

        internal static void InitializeFromFiles(string catalogue, string authored, Action? store = null)
        {
            var fresh = new Tables();
            var previous = _building;
            _building = fresh;
            try
            {
                if (!Fill(catalogue, authored, store ?? (Action)Store)) return;
            }
            finally
            {
                _building = previous;
            }
            _published = fresh;
        }

        /// <summary>The loading proper, into the set being built. False when there was nothing to read.</summary>
        private static bool Fill(string catalogue, string authored, Action store)
        {
            if (!ReadFromFiles(catalogue, authored)) return false;
            GiveExpeditionsTheirBosses();
            int reordenadas = OrderRooms();
            store();

            if (reordenadas > 0)
                Console.WriteLine($"[DungeonManager] {reordenadas} dungeon(s) had their rooms " +
                                  $"out of order; they have been put in their play order.");

            int rooms = 0;
            foreach (var dungeon in _byId.Values) rooms += dungeon.Rooms.Count;
            Console.WriteLine($"[DungeonManager] {_byId.Count} dungeons, {rooms} rooms, " +
                              $"{_byRoom.Count} maps that are one.");
            return true;
        }

        /// <summary>
        /// The bosses of the expeditions, which the catalogue gives none: each boss of the dungeon
        /// the expedition is named after, as the monster of the expedition's own rooms that bears
        /// his name -- Cocabulia 854 is 7906 in his expedition, the Tofu Real 382 is 7852, and the
        /// Bravura and Audacia expeditions bring the base boss himself.
        /// </summary>
        /// <remarks>
        /// With no boss, no room was the boss room: the boss was one more monster of the rooms'
        /// groups, and a player alone, who fights the first four of eight, never met him.
        /// </remarks>
        /// <summary>
        /// A dungeon's name as an expedition names it: lower case, without the articles. The
        /// Minotot's expeditions are «Sala de Minotot», his dungeon «Sala del Minotot».
        /// </summary>
        internal static string BaseNameKey(string name)
            => string.Join(' ', name.Trim().ToLowerInvariant()
                                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                                    .Where(w => w is not ("de" or "del" or "la" or "el" or "los" or "las")));

        // SQLite translations use a TEXT primary key; cast monster NameId
        // so the boss lookup uses its index instead of a full table scan.
        internal const string ExpeditionBossNameLookupSql =
            "SELECT t.Text FROM Monsters m JOIN Translations t ON t.Key = CAST(m.NameId AS TEXT) WHERE m.Id = $id;";

        private static void GiveExpeditionsTheirBosses()
        {
            var bases = _byId.Values.Where(d => d.Bosses.Count > 0 && Expeditions.CatalogueKey(d.Name) == null)
                             .GroupBy(d => BaseNameKey(d.Name))
                             .ToDictionary(g => g.Key, g => g.OrderBy(d => d.Id).First());
            var waiting = new List<(Dungeon Expedition, Dungeon Base)>();
            foreach (var dungeon in _byId.Values)
            {
                if (dungeon.Bosses.Count > 0 || dungeon.Rooms.Count == 0) continue;
                string? key = Expeditions.CatalogueKey(dungeon.Name);
                if (key == null || !bases.TryGetValue(BaseNameKey(key.Substring(key.IndexOf('|') + 1)), out var named)) continue;
                dungeon.BaseId = named.Id;
                waiting.Add((dungeon, named));
            }
            if (waiting.Count == 0) return;

            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                var names = new Dictionary<int, string?>();
                string? NameOf(int monster)
                {
                    if (names.TryGetValue(monster, out var known)) return known;
                    var command = connection.CreateCommand();
                    command.CommandText = ExpeditionBossNameLookupSql;
                    command.Parameters.AddWithValue("$id", monster);
                    return names[monster] = command.ExecuteScalar() as string;
                }
                List<int> RosterOf(long map)
                {
                    var command = connection.CreateCommand();
                    command.CommandText = "SELECT s.Monsters FROM MapSubareas m JOIN Subareas s ON s.Id = m.SubAreaId WHERE m.MapId = $map;";
                    command.Parameters.AddWithValue("$map", map);
                    if (command.ExecuteScalar() is not string json) return new List<int>();
                    using var doc = JsonDocument.Parse(json);
                    var array = doc.RootElement.ValueKind == JsonValueKind.Object &&
                                doc.RootElement.TryGetProperty("Array", out var inner) ? inner : doc.RootElement;
                    return array.ValueKind != JsonValueKind.Array ? new List<int>()
                         : array.EnumerateArray().Where(m => m.TryGetInt32(out _)).Select(m => m.GetInt32()).ToList();
                }

                int given = 0;
                foreach (var (expedition, named) in waiting)
                {
                    var own = expedition.Rooms.SelectMany(RosterOf).Distinct().ToList();
                    var bosses = BossesOfTheExpedition(named.Bosses, own, NameOf);
                    if (bosses.Count == 0) continue;
                    expedition.Bosses.AddRange(bosses);
                    given++;
                }
                Console.WriteLine($"[DungeonManager] {given} expedition(s) took the bosses of the dungeon they are named after.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DungeonManager] Could not give the expeditions their bosses: {ex.Message}");
            }
        }

        /// <summary>
        /// For each boss of the base dungeon, the first of the expedition's own monsters with his
        /// name; a boss none of them is named after is left out.
        /// </summary>
        internal static List<int> BossesOfTheExpedition(IEnumerable<int> baseBosses, IReadOnlyList<int> own,
                                                        Func<int, string?> nameOf)
        {
            var bosses = new List<int>();
            foreach (int boss in baseBosses)
            {
                string? name = nameOf(boss);
                if (string.IsNullOrEmpty(name)) continue;
                int match = own.FirstOrDefault(m => !bosses.Contains(m) && nameOf(m) == name);
                if (match != 0) bosses.Add(match);
            }
            return bosses;
        }

        /// <summary>
        /// Puts each dungeon's rooms into the order they are walked. Returns how many were wrong.
        /// </summary>
        /// <remarks>
        /// The extractor lists the rooms in whatever order the client's bundle held them, which is
        /// not the order they are played, and this server advances a player by taking the NEXT
        /// entry in the list. In the Famished Sunflower's Barn that list was Second, Fourth, Fifth,
        /// First, Third -- and a player entering it landed in room two, and was moved to four, then
        /// five, then three. Exactly the list, read straight down.
        ///
        /// Three sources say what the order is, and they are used in this order:
        ///
        /// <list type="number">
        /// <item>The room NAMES, when every room carries a different ordinal ("… - Third Room").
        /// It is the plainest statement of the order there is.</item>
        /// <item>The map LINKS otherwise. A room leads to the next through a corridor, and the
        /// corridor is the same map on both sides: the right-hand exit of one room is the left-hand
        /// entrance of the next. Following that from the only room nothing leads into gives the
        /// chain.</item>
        /// <item>The PARTIAL names when neither answers: the numbered rooms in their order, and the
        /// hubs and Exits without an ordinal kept after them instead of giving the dungeon up.
        /// Sandy Castle used to fail because one map is just "Sandy Castle".</item>
        /// </list>
        ///
        /// Then <see cref="Dungeon.LastRoom"/>: the map a quest names for one of the dungeon's
        /// bosses; otherwise, for a walked order, its last room short of the Exit; and only for a
        /// dungeon ordered by its partial names, the guess from them -- never a bare hub or an
        /// Exit, a named throne or fissure before the highest ordinal. Measured against what the
        /// boss rooms were before: the nine the corridors had right keep them, nineteen that sat
        /// on a First Room, an Entrance or an Exit get a real one.
        ///
        /// Anything neither source can order keeps the catalogue list, but LastRoom is still
        /// resolved — Lord Crow's Library has no ordinals and still needs its Throne Room.
        /// </remarks>
        private static int OrderRooms()
        {
            var scrolls = new Dictionary<long, (long Right, long Bottom, long Left, long Top)>();
            var names = new Dictionary<long, string>();

            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();

                var links = connection.CreateCommand();
                links.CommandText =
                    "SELECT MapId, RightMapId, BottomMapId, LeftMapId, TopMapId FROM MapScrolls;";
                using (var reader = links.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        scrolls[reader.GetInt64(0)] = (reader.GetInt64(1), reader.GetInt64(2),
                                                       reader.GetInt64(3), reader.GetInt64(4));
                    }
                }

                var titles = connection.CreateCommand();
                titles.CommandText = "SELECT MapId, Name FROM MapPositions WHERE Name IS NOT NULL;";
                using (var reader = titles.ExecuteReader())
                {
                    while (reader.Read()) names[reader.GetInt64(0)] = reader.GetString(1);
                }
            }
            catch (Exception ex)
            {
                // A first boot, or a world without these tables. The rooms keep the order they
                // came in, which is what happened before this method existed.
                Console.WriteLine($"[DungeonManager] Could not read the map to order the " +
                                  $"rooms: {ex.Message}");
                foreach (var dungeon in _byId.Values)
                    dungeon.LastRoom = dungeon.Rooms.Count == 0 ? 0 : dungeon.Rooms[^1];
                return 0;
            }

            CorridorsTheWorldLacks(_byId.Values.SelectMany(d => d.Rooms), scrolls, Paths.MapNeighboursJson);

            var questBossRooms = BossRoomsTheQuestsName();
            QuarryTheQuestsName();

            int changed = 0;
            foreach (var dungeon in _byId.Values)
                changed += OrderRoom(dungeon, names, scrolls, questBossRooms);

            return changed;
        }

        /// <summary>
        /// The corridors of the rooms whose row in MapScrolls names none, from the maps' own neighbours.
        /// </summary>
        /// <remarks>
        /// The corridor between two rooms is a map the world does not have, and it is only read to see
        /// that both rooms name the same one. The import of a newer client keeps no destination that is
        /// not a map, so there all of them were lost and the rooms in no numbered order went by the
        /// catalogue: Koutoulou waited in the Fourth Room, and Al Howin's patch began at its last ones.
        /// </remarks>
        internal static void CorridorsTheWorldLacks(IEnumerable<long> rooms,
            Dictionary<long, (long Right, long Bottom, long Left, long Top)> scrolls, string neighbours)
        {
            var lacking = rooms.Where(r => !scrolls.TryGetValue(r, out var row) || row == default).ToHashSet();
            if (lacking.Count == 0 || !File.Exists(neighbours)) return;
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(neighbours));
                foreach (long room in lacking)
                    if (document.RootElement.TryGetProperty(room.ToString(), out var row))
                        scrolls[room] = (Long(row, "right"), Long(row, "bottom"), Long(row, "left"), Long(row, "top"));
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
            {
                Console.WriteLine($"[DungeonManager] Could not read the maps' neighbours to order the rooms: {ex.Message}");
            }
        }

        internal static int OrderRoom(Dungeon dungeon, Dictionary<long, string> names,
            Dictionary<long, (long Right, long Bottom, long Left, long Top)> scrolls,
            Dictionary<int, HashSet<long>> questBossRooms)
        {
            if (dungeon.Rooms.Count == 0)
            {
                dungeon.LastRoom = 0;
                return 0;
            }

            // Whole authored entries keep their written order and last room.
            if (dungeon.Authored)
            {
                dungeon.LastRoom = dungeon.Rooms[^1];
                return 0;
            }
            if (dungeon.Rooms.Count == 1)
            {
                dungeon.LastRoom = dungeon.Rooms[0];
                return 0;
            }

            // Prefer a complete named or walked chain before partial room names. The other way
            // around, partial names moved the boss of nine dungeons whose corridors were right.
            var walked = ByEveryName(dungeon.Rooms, names) ?? ByLinks(dungeon.Rooms, scrolls);
            var byName = walked == null ? ByName(dungeon.Rooms, names) : default;
            List<long>? ordered = walked ?? byName.Rooms;
            int changed = 0;
            if (ordered != null && !ordered.SequenceEqual(dungeon.Rooms))
            {
                dungeon.Rooms.Clear();
                dungeon.Rooms.AddRange(ordered);
                changed++;
            }

            long named = questBossRooms.TryGetValue(dungeon.Id, out var maps)
                ? dungeon.Rooms.LastOrDefault(maps.Contains)
                : 0;
            dungeon.LastRoom = ResolveBossRoom(dungeon, names, named, walked != null, byName.NumberedLast);

            // If there is no ordinal chain, keep the boss before any exit maps.
            if (walked == null && byName.NumberedLast == 0 && MoveBossBeforeExits(dungeon, names))
                changed++;
            return changed;
        }

        /// <summary>
        /// The maps the quest catalogue names for each dungeon's bosses: the objectives that ask
        /// to beat one of them "on this map" (type 16). Sandy Castle's quest 896 wants its boss
        /// beaten in the Fifth Room, Ilyzaelle's in Erzal's Fissure, the Mastodon Cemetery's in
        /// its Final Room.
        /// </summary>
        private static Dictionary<int, HashSet<long>> BossRoomsTheQuestsName()
        {
            const int BeatOnThisMap = 16;
            var byDungeon = new Dictionary<int, HashSet<long>>();
            try
            {
                string path = Paths.QuestsJson;
                if (!File.Exists(path)) return byDungeon;

                var mapsOfMonster = new Dictionary<long, HashSet<long>>();
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("objectives", out var objectives)) return byDungeon;
                foreach (var objective in objectives.EnumerateObject())
                {
                    var o = objective.Value;
                    if (!o.TryGetProperty("type", out var type) || type.GetInt32() != BeatOnThisMap) continue;
                    if (!o.TryGetProperty("map", out var map) || !o.TryGetProperty("params", out var parameters)
                        || parameters.GetArrayLength() == 0) continue;
                    long monster = parameters[0].GetInt64();
                    if (!mapsOfMonster.TryGetValue(monster, out var set)) mapsOfMonster[monster] = set = new HashSet<long>();
                    set.Add(map.GetInt64());
                }

                foreach (var dungeon in _byId.Values)
                {
                    var rooms = new HashSet<long>(dungeon.Rooms);
                    foreach (int boss in dungeon.Bosses)
                    {
                        if (!mapsOfMonster.TryGetValue(boss, out var maps)) continue;
                        foreach (long map in maps.Where(rooms.Contains))
                        {
                            if (!byDungeon.TryGetValue(dungeon.Id, out var set)) byDungeon[dungeon.Id] = set = new HashSet<long>();
                            set.Add(map);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DungeonManager] Could not read the quests' boss maps: {ex.Message}");
            }
            return byDungeon;
        }

        /// <summary>
        /// Fills each dungeon's <see cref="Dungeon.Quarry"/>: the objectives that ask to beat a
        /// monster that is not one of its bosses in one of its rooms -- «in one fight» (6) or «on
        /// this map» (16), the monster their first parameter.
        /// </summary>
        /// <remarks>
        /// Five in the whole catalogue, and each a monster the room's group has to bring: a room is
        /// composed from its subarea's monsters in a drawn order and a player alone fights the first
        /// four, so Dramak, one of five there, stood in the fourth auditorium's fight or did not.
        /// </remarks>
        private static void QuarryTheQuestsName()
        {
            const int InOneFight = 6, OnThisMap = 16;
            try
            {
                string path = Paths.QuestsJson;
                if (!File.Exists(path)) return;

                var dungeonOfRoom = new Dictionary<long, Dungeon>();
                foreach (var dungeon in _byId.Values)
                {
                    dungeon.Quarry.Clear();
                    foreach (var (room, monsters) in dungeon.WrittenQuarry)
                        dungeon.Quarry[room] = monsters.Where(m => !dungeon.Bosses.Contains(m)).Distinct().ToList();
                    foreach (long room in dungeon.Rooms) dungeonOfRoom.TryAdd(room, dungeon);
                }

                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("objectives", out var objectives)) return;
                foreach (var objective in objectives.EnumerateObject())
                {
                    var o = objective.Value;
                    if (!o.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.Number) continue;
                    if (type.GetInt32() is not (InOneFight or OnThisMap)) continue;
                    if (!o.TryGetProperty("map", out var map) || map.ValueKind != JsonValueKind.Number) continue;
                    if (!o.TryGetProperty("params", out var parameters) || parameters.GetArrayLength() == 0) continue;
                    if (!dungeonOfRoom.TryGetValue(map.GetInt64(), out var where)) continue;

                    int monster = parameters[0].GetInt32();
                    if (where.Bosses.Contains(monster)) continue;
                    if (!where.Quarry.TryGetValue(map.GetInt64(), out var list)) where.Quarry[map.GetInt64()] = list = new List<int>();
                    if (!list.Contains(monster)) list.Add(monster);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DungeonManager] Could not read the quests' monsters in dungeon rooms: {ex.Message}");
            }
        }

        /// <summary>
        /// The last room of a walked order, the Exit left out: the corridors of the Magik Riktus
        /// Big Top run on into its Exit, which is no boss room.
        /// </summary>
        private static long LastBeforeTheExit(IReadOnlyList<long> rooms, Dictionary<long, string> names)
        {
            for (int i = rooms.Count - 1; i >= 0; i--)
            {
                if (names.TryGetValue(rooms[i], out string? name) && name != null && IsExitName(name)) continue;
                return rooms[i];
            }
            return rooms.Count == 0 ? 0 : rooms[^1];
        }

        internal static long ResolveBossRoom(Dungeon dungeon, Dictionary<long, string> names,
            long questRoom, bool walked, long numberedLast)
        {
            // Explicit post-boss content already identifies the actual boss room. December's
            // indoor maps can omit corridor destinations, so a name heuristic alone moves
            // Kardorim from his tomb to the fourth numbered room and skips the tomb on victory.
            long authored = dungeon.Rooms.LastOrDefault(room => DungeonExitRooms.AfterBoss(room)?.Dungeon == dungeon.Id);
            return authored != 0 ? authored : questRoom != 0 ? questRoom
                : walked ? LastBeforeTheExit(dungeon.Rooms, names)
                : PickBossRoom(dungeon.Rooms, names, numberedLast);
        }

        /// <summary>
        /// Rooms by the ordinal in their name when EVERY room has a different one, or null: the
        /// plainest statement of the order there is, and the one this server trusted first.
        /// </summary>
        internal static List<long>? ByEveryName(List<long> rooms, Dictionary<long, string> names)
        {
            var numbered = new List<(long Map, int Position)>();
            foreach (long room in rooms)
            {
                if (!names.TryGetValue(room, out string? name) || name == null) return null;
                int position = PlaceOf(name);
                if (position == 0) return null;
                numbered.Add((room, position));
            }

            // Two rooms claiming the same number is not an order, it is a coincidence of wording.
            if (numbered.Select(pair => pair.Position).Distinct().Count() != numbered.Count) return null;
            return numbered.OrderBy(pair => pair.Position).Select(pair => pair.Map).ToList();
        }

        /// <summary>Moves <see cref="Dungeon.LastRoom"/> ahead of any Exit maps. Returns whether the list changed.</summary>
        private static bool MoveBossBeforeExits(Dungeon dungeon, Dictionary<long, string> names)
        {
            long boss = dungeon.LastRoom;
            if (boss == 0 || !dungeon.Rooms.Contains(boss)) return false;

            var exits = new List<long>();
            var rest = new List<long>();
            foreach (long room in dungeon.Rooms)
            {
                if (room == boss) continue;
                if (names.TryGetValue(room, out string? name) && name != null && IsExitName(name))
                    exits.Add(room);
                else
                    rest.Add(room);
            }

            var rebuilt = new List<long>(rest) { boss };
            rebuilt.AddRange(exits);
            if (rebuilt.SequenceEqual(dungeon.Rooms)) return false;

            dungeon.Rooms.Clear();
            dungeon.Rooms.AddRange(rebuilt);
            return true;
        }

        /// <summary>The ordinals a room name can carry, in the language the map table is written in.</summary>
        private static readonly string[] Ordinals =
        {
            "first", "second", "third", "fourth", "fifth", "sixth",
            "seventh", "eighth", "ninth", "tenth", "eleventh", "twelfth",
            // The Dragon Pig's Den runs to a Thirteenth Room; without it the twelfth was its end.
            "thirteenth", "fourteenth", "fifteenth", "sixteenth", "seventeenth", "eighteenth",
            "nineteenth", "twentieth",
        };

        /// <summary>Result of a name-based reorder: the full room list and the last numbered map.</summary>
        internal readonly struct NameOrder
        {
            public List<long>? Rooms { get; init; }
            public long NumberedLast { get; init; }
        }

        /// <summary>
        /// Rooms by the ordinal in their name. Hubs and Exits without an ordinal are kept after
        /// the numbered chain instead of failing the whole dungeon.
        /// </summary>
        internal static NameOrder ByName(List<long> rooms, Dictionary<long, string> names)
        {
            var numbered = new List<(long Map, int Position, string Prefix)>();
            var extras = new List<long>();

            foreach (long room in rooms)
            {
                if (!names.TryGetValue(room, out string? name) || name == null)
                {
                    extras.Add(room);
                    continue;
                }

                int position = PlaceOf(name);
                if (position == 0)
                {
                    extras.Add(room);
                    continue;
                }

                numbered.Add((room, position, PrefixOf(name)));
            }

            if (numbered.Count < 2) return default;

            // Several prefixes (Koolich's Lair vs Koolich Cavern): keep the chain that owns an
            // Exit sibling, otherwise the longest unique-ordinal chain.
            var groups = numbered.GroupBy(pair => pair.Prefix, StringComparer.OrdinalIgnoreCase)
                                 .Select(group => group.ToList())
                                 .ToList();

            List<(long Map, int Position, string Prefix)>? chosen = null;
            foreach (var group in groups.OrderByDescending(g => g.Count))
            {
                if (group.Select(pair => pair.Position).Distinct().Count() != group.Count) continue;

                bool hasExit = extras.Any(map =>
                    names.TryGetValue(map, out string? n) && n != null &&
                    IsExitName(n) &&
                    string.Equals(PrefixOf(n), group[0].Prefix, StringComparison.OrdinalIgnoreCase));

                if (chosen == null || hasExit)
                {
                    chosen = group;
                    if (hasExit) break;
                }
            }

            if (chosen == null) return default;

            var chosenMaps = new HashSet<long>(chosen.Select(pair => pair.Map));
            var ordered = chosen.OrderBy(pair => pair.Position).Select(pair => pair.Map).ToList();
            long numberedLast = ordered[^1];

            // Numbered rooms from other prefixes stay reachable for OfRoom, after the main chain.
            foreach (var pair in numbered)
            {
                if (!chosenMaps.Contains(pair.Map)) extras.Add(pair.Map);
            }

            var nonExit = extras.Where(map =>
                !(names.TryGetValue(map, out string? n) && n != null && IsExitName(n))).ToList();
            var exits = extras.Where(map =>
                names.TryGetValue(map, out string? n) && n != null && IsExitName(n)).ToList();

            ordered.AddRange(nonExit);
            ordered.AddRange(exits);
            return new NameOrder { Rooms = ordered, NumberedLast = numberedLast };
        }

        /// <summary>
        /// Picks the boss room. Never an Exit or a bare hub; a named throne / fissure wins over
        /// the highest ordinal; otherwise the last numbered room from <see cref="ByName"/>.
        /// </summary>
        internal static long PickBossRoom(
            IReadOnlyList<long> rooms, Dictionary<long, string> names, long numberedLast = 0)
        {
            if (rooms == null || rooms.Count == 0) return 0;

            long named = 0;
            foreach (long room in rooms)
            {
                if (!names.TryGetValue(room, out string? name) || string.IsNullOrEmpty(name)) continue;
                if (IsExitName(name) || IsBareHub(name)) continue;
                if (OrdinalOf(name) != 0) continue;
                if (!LooksLikeBossName(name)) continue;
                named = room;
            }
            if (named != 0) return named;

            if (numberedLast != 0 && rooms.Contains(numberedLast)) return numberedLast;

            for (int i = rooms.Count - 1; i >= 0; i--)
            {
                long room = rooms[i];
                if (!names.TryGetValue(room, out string? name) || string.IsNullOrEmpty(name))
                    return room;
                if (IsExitName(name) || IsBareHub(name)) continue;
                return room;
            }

            return rooms[^1];
        }

        /// <summary>
        /// Where a room stands in its run: its ordinal, a second map of the same room («Fourth
        /// Room II») just after the first. 0 for a room with no ordinal.
        /// </summary>
        /// <remarks>
        /// Two maps with the ordinal four were two rooms with one number, so neither the names nor
        /// the partial names gave an order: the Moowolf Lair and Shadow's Pyramid kept the
        /// catalogue's list, which starts in their Third and Fourth Room.
        /// </remarks>
        internal static int PlaceOf(string name)
        {
            int ordinal = OrdinalOf(name);
            if (ordinal == 0) return 0;
            var repeat = RepeatedRoom.Match(name);
            return ordinal * 8 + (repeat.Success ? repeat.Groups[1].Value.Length - 1 : 0);
        }

        /// <summary>The figure of a room's second or third map: « Room II», « Room III».</summary>
        private static readonly System.Text.RegularExpressions.Regex RepeatedRoom =
            new(@" room (i{2,4})$", System.Text.RegularExpressions.RegexOptions.Compiled
                                    | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        internal static int OrdinalOf(string name)
        {
            string lower = name.ToLowerInvariant();
            for (int i = 0; i < Ordinals.Length; i++)
            {
                // " third room", and not just "third": "Third Room" is the ordinal of a room,
                // while a name like "Thirsty Room" must not be read as one.
                if (lower.Contains(Ordinals[i] + " room")) return i + 1;
            }
            return FigureOf(name);
        }

        /// <summary>
        /// A room numbered with a figure, «Dramak's Theatre - Auditorium 5»: its number, or 0.
        /// </summary>
        /// <remarks>
        /// Dramak's Theatre is the one dungeon that numbers its rooms this way, and it has two runs
        /// of them: the five auditoriums it is fought through -- Dramak in the fourth, the Puppet
        /// Master in the fifth (Dofus pour les noobs, «Théâtre de Dramak») -- and the two backstage
        /// rooms of its secret passage. Unread, the catalogue's list stood, which starts in the
        /// Puppet Master's auditorium and left the fourth as the boss room.
        /// </remarks>
        private static int FigureOf(string name)
        {
            var figure = NumberedRoom.Match(name);
            return figure.Success && int.TryParse(figure.Groups[1].Value, out int number)
                                  && number >= 1 && number <= Ordinals.Length
                ? number
                : 0;
        }

        /// <summary>The room part of a name ending in a figure: « - Auditorium 5».</summary>
        private static readonly System.Text.RegularExpressions.Regex NumberedRoom =
            new(@" - [^-]*\D (\d{1,2})$", System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>
        /// The run a numbered room belongs to: the dungeon's name, and for a room numbered with a
        /// figure its kind too («Dramak's Theatre - Auditorium»), so the backstage rooms are a run
        /// of their own and not a second room 1 and 2 of the auditoriums.
        /// </summary>
        private static string PrefixOf(string name)
        {
            if (FigureOf(name) != 0)
                return name.Substring(0, name.LastIndexOf(' '));
            int dash = name.LastIndexOf(" - ", StringComparison.Ordinal);
            return dash > 0 ? name.Substring(0, dash) : name;
        }

        internal static bool IsExitName(string name)
            => name.EndsWith(" - Exit", StringComparison.OrdinalIgnoreCase)
               || name.Equals("Exit", StringComparison.OrdinalIgnoreCase);

        /// <summary>A map titled only with the dungeon name, no " - …" room qualifier.</summary>
        internal static bool IsBareHub(string name)
            => name.IndexOf(" - ", StringComparison.Ordinal) < 0;

        private static bool LooksLikeBossName(string name)
        {
            string lower = name.ToLowerInvariant();
            if (lower.Contains("throne")) return true;
            if (lower.Contains("fissure")) return true;
            if (lower.Contains("last room")) return true;
            if (lower.Contains(" boss")) return true;
            // "Erzal's Fissure" already matched; "Somebody's Room" without an ordinal.
            if (lower.Contains("'s room") && OrdinalOf(name) == 0) return true;
            return false;
        }

        /// <summary>Rooms by following the corridors, or null when the chain is not a single line.</summary>
        private static List<long>? ByLinks(
            List<long> rooms, Dictionary<long, (long Right, long Bottom, long Left, long Top)> scrolls)
        {
            // Only the forward exits. Reading the backward ones too puts an edge in both directions
            // between every pair of neighbours, and then no room has nothing leading into it: the
            // first attempt at this ordered 31 dungeons instead of 143 for exactly that reason.
            var next = new Dictionary<long, HashSet<long>>();
            var incoming = new Dictionary<long, int>();
            foreach (long room in rooms) incoming[room] = 0;

            foreach (long from in rooms)
            {
                if (!scrolls.TryGetValue(from, out var exits)) continue;

                foreach (var (corridor, back) in new[] { (exits.Right, true), (exits.Bottom, false) })
                {
                    if (corridor == 0) continue;

                    foreach (long to in rooms)
                    {
                        if (to == from || !scrolls.TryGetValue(to, out var entrances)) continue;
                        if ((back ? entrances.Left : entrances.Top) != corridor) continue;

                        if (!next.TryGetValue(from, out var set)) next[from] = set = new HashSet<long>();
                        if (set.Add(to)) incoming[to]++;
                    }
                }
            }

            var starts = rooms.Where(room => incoming[room] == 0).ToList();
            if (starts.Count != 1) return null;

            var chain = new List<long>();
            var seen = new HashSet<long>();
            long? current = starts[0];

            while (current != null && seen.Add(current.Value))
            {
                chain.Add(current.Value);
                current = next.TryGetValue(current.Value, out var forward) && forward.Count == 1
                    ? forward.First()
                    : (long?)null;
            }

            return chain.Count == rooms.Count ? chain : null;
        }

        /// <summary>
        /// The mini-dungeons a person declared, in the same form as the client's: rooms a fight
        /// leads through with no key at their door -- Doctor Nauch's laboratory of «Le fils caché»,
        /// whose rooms the client's dungeon list does not hold.
        /// </summary>
        public const string AuthoredFile = "world/dungeons.json";

        /// <summary>Reads isolated catalogue tables without publishing them or writing world.db.</summary>
        internal static IReadOnlyDictionary<int, Dungeon> ReadSnapshot(string catalogue, string authored)
        {
            var previous = _building;
            var tables = new Tables();
            _building = tables;
            try
            {
                if (!ReadFromFiles(catalogue, authored))
                    throw new InvalidDataException("Could not read dungeon catalogue.");
                return tables.ById;
            }
            finally { _building = previous; }
        }

        private static bool ReadFromFiles(string path, string authored)
        {
            if (!File.Exists(path))
            {
                Console.WriteLine($"[DungeonManager] {Path.GetFileName(path)} is not there; " +
                                  "run extract_dungeons.py.");
                return false;
            }
            string? authoredText = null;
            JsonObject? overrides = null;
            try
            {
                authoredText = File.ReadAllText(authored);
                using var document = JsonDocument.Parse(authoredText);
                if (document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.TryGetProperty(DungeonOverrideContent.Property, out var patches))
                {
                    var root = new JsonObject
                    {
                        [DungeonOverrideContent.Property] = JsonNode.Parse(patches.GetRawText())
                    };
                    overrides = DungeonOverrideContent.Overrides(root);
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (IOException ex) { throw OverrideError(ex); }
            catch (UnauthorizedAccessException ex) { throw OverrideError(ex); }
            catch (JsonException ex) { throw OverrideError(ex); }
            catch (InvalidDataException ex) { throw OverrideError(ex); }
            catch (InvalidOperationException ex) { throw OverrideError(ex); }
            catch (ArgumentException ex) { throw OverrideError(ex); }

            bool read = Read(path, overrides: overrides);
            if (!read) return false;
            if (authoredText != null && !Read(authored, authored: true, content: authoredText) && overrides != null)
            {
                throw new InvalidDataException($"Could not read whole dungeon records in {authored}.");
            }
            return true;
        }

        private static InvalidDataException OverrideError(Exception ex)
            => new InvalidDataException($"Could not load dungeon overrides: {ex.Message}", ex);

        private static bool Read(string path, bool authored = false, JsonObject? overrides = null, string? content = null)
        {
            try
            {
                string json = content ?? File.ReadAllText(path);
                if (!authored && overrides != null)
                {
                    var catalogue = JsonNode.Parse(json) as JsonObject
                        ?? throw new InvalidDataException("Dungeon catalogue must be an object.");
                    json = DungeonOverrideContent.ApplyCatalogue(catalogue, overrides).ToJsonString();
                    // One content tree for every client: a patch for a dungeon this client's
                    // catalogue lacks (La Source's 208-225 on a 3.6 one) is left out, not thrown on.
                    var absent = DungeonOverrideContent.MissingTargets(catalogue, overrides);
                    if (absent.Count > 0)
                        Console.WriteLine($"[DungeonManager] {DungeonOverrideContent.Property} for {absent.Count} dungeon(s) " +
                                          $"this client's catalogue does not have, left out: {string.Join(", ", absent)}.");
                }
                using var doc = JsonDocument.Parse(json);
                foreach (var entry in doc.RootElement.EnumerateObject())
                {
                    if (!int.TryParse(entry.Name, out int id)) continue;
                    if (entry.Value.ValueKind != JsonValueKind.Object) continue;

                    var dungeon = new Dungeon
                    {
                        Id = id,
                        Name = Text(entry.Value, "name"),
                        MinLevel = Number(entry.Value, "minLevel"),
                        OptimalLevel = Number(entry.Value, "optimalLevel"),
                        Difficulty = Number(entry.Value, "difficulty"),
                        EntranceMapId = Long(entry.Value, "entrance"),
                        ExitMapId = Long(entry.Value, "exit"),
                        AdmissionQuest = Number(entry.Value, "admissionQuest"),
                        Authored = authored,
                        KeepsADoor = authored && Number(entry.Value, "door") != 0,
                        DoorMapId = authored ? Long(entry.Value, "doorMap") : 0,
                        BossAlone = BossFightsAlone.Contains(id) || (authored && Number(entry.Value, "bossAlone") != 0),
                    };

                    if (entry.Value.TryGetProperty("rooms", out var rooms))
                    {
                        foreach (var room in rooms.EnumerateArray()) dungeon.Rooms.Add(room.GetInt64());
                    }
                    if (entry.Value.TryGetProperty("bosses", out var bosses))
                    {
                        foreach (var boss in bosses.EnumerateArray()) dungeon.Bosses.Add(boss.GetInt32());
                    }

                    dungeon.OnKeyring = Number(entry.Value, "keyring") != 0;
                    dungeon.AutoGroup = Number(entry.Value, "autoGroup") != 0;
                    if (entry.Value.TryGetProperty("required", out var required))
                    {
                        foreach (var pair in required.EnumerateArray())
                        {
                            var numbers = pair.EnumerateArray();
                            if (!numbers.MoveNext()) continue;
                            int item = numbers.Current.GetInt32();
                            int count = numbers.MoveNext() ? numbers.Current.GetInt32() : 1;
                            if (item != 0) dungeon.Required.Add((item, Math.Max(1, count)));
                        }
                    }

                    if (entry.Value.TryGetProperty("quarry", out var quarry) && quarry.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var room in quarry.EnumerateObject())
                        {
                            if (!long.TryParse(room.Name, out long map) || room.Value.ValueKind != JsonValueKind.Array) continue;
                            dungeon.WrittenQuarry[map] = room.Value.EnumerateArray()
                                .Where(m => m.TryGetInt32(out _)).Select(m => m.GetInt32()).ToList();
                        }
                    }

                    // A whole record's, or a catalogue dungeon's through its «_overrides» patch.
                    if (entry.Value.TryGetProperty("empty", out var empty) && empty.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var room in empty.EnumerateArray())
                            if (room.TryGetInt64(out long map)) dungeon.EmptyRooms.Add(map);
                    }

                    if (entry.Value.TryGetProperty("sizes", out var sizes) && sizes.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var room in sizes.EnumerateObject())
                        {
                            if (!long.TryParse(room.Name, out long map) || room.Value.ValueKind != JsonValueKind.Array) continue;
                            var counts = room.Value.EnumerateArray()
                                .Select(n => n.TryGetInt32(out int count) ? count : 0)
                                .ToArray();
                            if (counts.Length > 0 && counts.All(n => n is >= 1 and <= DungeonOverrideContent.MaxRoomSize))
                                dungeon.Sizes[map] = counts;
                        }
                    }

                    if (authored && entry.Value.TryGetProperty("apart", out var apart) && apart.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var room in apart.EnumerateArray())
                            if (room.TryGetInt64(out long map)) dungeon.ApartRooms.Add(map);
                    }

                    if (authored && entry.Value.TryGetProperty("next", out var nextRooms) && nextRooms.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var room in nextRooms.EnumerateObject())
                            if (long.TryParse(room.Name, out long map) && room.Value.TryGetInt64(out long then) && then != 0)
                                dungeon.WrittenNext[map] = then;
                    }

                    if (authored && entry.Value.TryGetProperty("hub", out var hub) && hub.ValueKind == JsonValueKind.Object)
                    {
                        var lobby = new DungeonHub
                        {
                            Room = hub.TryGetProperty("room", out var at) && at.TryGetInt64(out long lobbyMap) ? lobbyMap : 0,
                            Then = hub.TryGetProperty("then", out var next) && next.TryGetInt64(out long thenMap) ? thenMap : 0,
                            ThenCell = hub.TryGetProperty("thenCell", out var landing) && landing.TryGetInt32(out int thenCell) ? thenCell : 280,
                        };
                        if (hub.TryGetProperty("rooms", out var around) && around.ValueKind == JsonValueKind.Object)
                            foreach (var room in around.EnumerateObject())
                                if (long.TryParse(room.Name, out long map) && room.Value.TryGetInt32(out int cell))
                                    lobby.Rooms[map] = cell;
                        if (lobby.Room != 0 && lobby.Then != 0 && lobby.Rooms.Count > 0) dungeon.Hub = lobby;
                    }

                    if (authored && entry.Value.TryGetProperty("alone", out var alone) && alone.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var room in alone.EnumerateObject())
                        {
                            if (!long.TryParse(room.Name, out long map) || room.Value.ValueKind != JsonValueKind.Array) continue;
                            var monsters = room.Value.EnumerateArray()
                                .Where(m => m.TryGetInt32(out _)).Select(m => m.GetInt32()).Where(m => m > 0).ToList();
                            if (monsters.Count > 0) dungeon.AloneRooms[map] = monsters;
                        }
                    }

                    if (authored && entry.Value.TryGetProperty("lingering", out var lingering) && lingering.ValueKind == JsonValueKind.Object)
                    {
                        var rule = new LingeringRooms.Rule { Warning = Number(lingering, "warning") };
                        if (lingering.TryGetProperty("rooms", out var gasRooms) && gasRooms.ValueKind == JsonValueKind.Array)
                            foreach (var room in gasRooms.EnumerateArray())
                                if (room.TryGetInt64(out long map)) rule.Rooms.Add(map);
                        if (lingering.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array)
                            foreach (var step in steps.EnumerateArray())
                                if (Number(step, "seconds") > 0 && Number(step, "item") != 0)
                                    rule.Steps.Add((Number(step, "seconds"), Number(step, "item")));
                        rule.Steps.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
                        if (rule.Rooms.Count > 0) dungeon.Lingering = rule;
                    }

                    if (authored && entry.Value.TryGetProperty("colours", out var colours) && colours.ValueKind == JsonValueKind.Object)
                    {
                        var rule = new ColourRooms { All = Long(colours, "all") };
                        if (colours.TryGetProperty("royals", out var royals) && royals.ValueKind == JsonValueKind.Object)
                            foreach (var royal in royals.EnumerateObject())
                                if (int.TryParse(royal.Name, out int monster) && monster > 0
                                    && royal.Value.TryGetInt64(out long map) && map != 0)
                                    rule.Royals.Add((monster, map));
                        if (rule.Royals.Count > 0) dungeon.Colours = rule;
                    }

                    if (entry.Value.TryGetProperty("lineups", out var lineups) && lineups.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var room in lineups.EnumerateObject())
                        {
                            if (!long.TryParse(room.Name, out long map) || room.Value.ValueKind != JsonValueKind.Array) continue;
                            dungeon.Lineups[map] = room.Value.EnumerateArray()
                                .Select(member => (member[0].GetInt32(), member[1].GetInt32())).ToList();
                        }
                    }

                    if (entry.Value.TryGetProperty("roster", out var roster) && roster.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var room in roster.EnumerateObject())
                        {
                            if (!long.TryParse(room.Name, out long map) || room.Value.ValueKind != JsonValueKind.Array) continue;
                            var monsters = room.Value.EnumerateArray()
                                .Where(m => m.TryGetInt32(out _)).Select(m => m.GetInt32()).Where(m => m > 0).ToList();
                            if (monsters.Count > 0) dungeon.WrittenRoster[map] = monsters;
                        }
                    }

                    // A hand-written dungeon with a catalogue id takes that dungeon's place: Ankama
                    // remade Lord Crow's library after the catalogue's rooms were written. Its old
                    // rooms are no longer its rooms.
                    if (_byId.TryGetValue(id, out var replaced))
                    {
                        foreach (long room in replaced.Rooms)
                        {
                            if (_byRoom.TryGetValue(room, out var holders) && holders.Remove(replaced) && holders.Count == 0)
                                _byRoom.Remove(room);
                        }
                    }

                    _byId[id] = dungeon;
                    foreach (long room in dungeon.Rooms)
                    {
                        if (!_byRoom.TryGetValue(room, out var list))
                        {
                            list = new List<Dungeon>();
                            _byRoom[room] = list;
                        }
                        list.Add(dungeon);
                    }
                }
                return true;
            }
            catch (IOException ex) { return ReadFailure(path, overrides, ex); }
            catch (UnauthorizedAccessException ex) { return ReadFailure(path, overrides, ex); }
            catch (JsonException ex) { return ReadFailure(path, overrides, ex); }
            catch (InvalidDataException ex) { return ReadFailure(path, overrides, ex); }
            catch (InvalidOperationException ex) { return ReadFailure(path, overrides, ex); }
            catch (ArgumentException ex) { return ReadFailure(path, overrides, ex); }
            catch (FormatException ex) { return ReadFailure(path, overrides, ex); }
            catch (OverflowException ex) { return ReadFailure(path, overrides, ex); }
        }

        private static bool ReadFailure(string path, JsonObject? overrides, Exception ex)
        {
            if (overrides != null) throw OverrideError(ex);
            Console.WriteLine($"[DungeonManager] Could not read {Path.GetFileName(path)}: {ex.Message}");
            return false;
        }

        /// <summary>Writes what was read into world.db, replacing whatever was there.</summary>
        private static void Store()
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var transaction = connection.BeginTransaction();

                var clear = connection.CreateCommand();
                clear.CommandText = "DELETE FROM DungeonRooms; DELETE FROM Dungeons;";
                clear.ExecuteNonQuery();

                var dungeon = connection.CreateCommand();
                dungeon.CommandText = @"INSERT INTO Dungeons
                    (Id, Name, MinLevel, OptimalLevel, Difficulty, EntranceMapId, ExitMapId, Bosses)
                    VALUES ($id, $name, $min, $opt, $dif, $in, $out, $bosses);";
                var room = connection.CreateCommand();
                room.CommandText = "INSERT INTO DungeonRooms (DungeonId, Position, MapId) " +
                                   "VALUES ($id, $pos, $map);";

                foreach (var d in _byId.Values)
                {
                    dungeon.Parameters.Clear();
                    dungeon.Parameters.AddWithValue("$id", d.Id);
                    dungeon.Parameters.AddWithValue("$name", d.Name ?? "");
                    dungeon.Parameters.AddWithValue("$min", d.MinLevel);
                    dungeon.Parameters.AddWithValue("$opt", d.OptimalLevel);
                    dungeon.Parameters.AddWithValue("$dif", d.Difficulty);
                    dungeon.Parameters.AddWithValue("$in", d.EntranceMapId);
                    dungeon.Parameters.AddWithValue("$out", d.ExitMapId);
                    dungeon.Parameters.AddWithValue("$bosses", string.Join(",", d.Bosses));
                    dungeon.ExecuteNonQuery();

                    for (int i = 0; i < d.Rooms.Count; i++)
                    {
                        room.Parameters.Clear();
                        room.Parameters.AddWithValue("$id", d.Id);
                        room.Parameters.AddWithValue("$pos", i);
                        room.Parameters.AddWithValue("$map", d.Rooms[i]);
                        room.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DungeonManager] Could not write the dungeons to world.db: {ex.Message}");
            }
        }

        // ─── What it is for ─────────────────────────────────────────────────────

        public static Dungeon? Get(int id) => _byId.TryGetValue(id, out var d) ? d : null;

        /// <summary>The dungeon a map is a room of, or null. When a map belongs to more than one,
        /// the lowest id wins, which is arbitrary and will need the fight to say which it is.</summary>
        public static Dungeon? OfRoom(long mapId)
        {
            if (!_byRoom.TryGetValue(mapId, out var list) || list.Count == 0) return null;

            var best = list[0];
            foreach (var d in list) if (d.Id < best.Id) best = d;
            return best;
        }

        public static bool IsRoom(long mapId) => _byRoom.ContainsKey(mapId);

        /// <summary>Whether a party may go on from that room in halves (<see cref="Dungeon.ApartRooms"/>).</summary>
        public static bool IsApart(long mapId) => OfRoom(mapId)?.ApartRooms.Contains(mapId) == true;

        /// <summary>
        /// The dungeon whose entrance is a lobby inside it: a map of the same subarea as its rooms,
        /// not one of them, where its guardian stands (Al Howin's Vegetable Patch); null for any
        /// other map, an outdoor door included.
        /// </summary>
        public static Dungeon? LobbyAt(long mapId)
        {
            var dungeon = AtEntrance(mapId);
            if (dungeon == null || dungeon.Rooms.Count == 0 || IsRoom(mapId)) return null;
            var here = MapManager.GetMapInfo(mapId);
            var first = MapManager.GetMapInfo(dungeon.Rooms[0]);
            return here != null && first != null && here.SubAreaId == first.SubAreaId ? dungeon : null;
        }

        /// <summary>
        /// The map outside a lobby with no door of its own: where the portal that leads into it
        /// stands. Zero when no interactive leads there from outside the dungeon.
        /// </summary>
        public static long OutsideOf(long lobbyMapId)
        {
            var subArea = MapManager.GetMapInfo(lobbyMapId)?.SubAreaId;
            foreach (var route in TeleportManager.All)
            {
                if (route.DestinationMapId != lobbyMapId || route.SourceMapId == lobbyMapId || IsRoom(route.SourceMapId)) continue;
                var from = MapManager.GetMapInfo(route.SourceMapId);
                if (from != null && from.SubAreaId != subArea) return route.SourceMapId;
            }
            return 0;
        }

        /// <summary>Whether a monster is a dungeon's guardian: one of the bosses of any of them.</summary>
        public static bool IsBoss(int monsterId) => _byId.Values.Any(d => d.Bosses.Contains(monsterId));

        /// <summary>
        /// Whether a dungeon's boss stands on a map of a subarea none of its dungeons' rooms belong to.
        /// The Maxiloubo's lair is in subarea 213, and the foothills (480) list him too; Cire Momore's
        /// cave is in Ereboria (1031), whose only monster he is, so he stays there.
        /// </summary>
        public static bool BossAwayFromItsDungeons(int monsterId, long mapId)
        {
            int subArea = MapManager.GetMapInfo(mapId)?.SubAreaId ?? 0;
            // Maps not loaded yet (the first seeding runs before them): kept, the load judges again.
            if (subArea == 0) return false;
            bool boss = false;
            foreach (var dungeon in _byId.Values)
            {
                if (!dungeon.Bosses.Contains(monsterId)) continue;
                boss = true;
                foreach (long room in dungeon.Rooms)
                {
                    if (room == mapId) return false;
                    if (MapManager.GetMapInfo(room)?.SubAreaId == subArea) return false;
                }
            }
            return boss;
        }

        /// <summary>
        /// The dungeon whose door is on this map, or null.
        /// </summary>
        /// <remarks>
        /// Built lazily rather than kept as a third index because it is asked once per NPC
        /// conversation and there are 187 of them. When two dungeons share an entrance map the
        /// lowest id wins, the same arbitrary rule <see cref="OfRoom"/> uses, unless the guardian
        /// being talked to is given: then the one his door replies name. Kazy Ingals keeps the
        /// Royal Tofu House in the workshop where Kurk Ingals keeps the Tofu House, and her
        /// «Darle la llave del Tofullinero Real» opened the Tofu House.
        /// </remarks>
        public static Dungeon? AtEntrance(long mapId, int npcId = 0)
        {
            if (mapId == 0) return null;

            Dungeon? best = null, named = null;
            foreach (var dungeon in _byId.Values)
            {
                if (dungeon.EntranceMapId != mapId) continue;
                // A hand-written one has no door: its NPC's tree takes you in (Doctor Niet's
                // «Entrar en el laboratorio»), and his other replies are his own. Unless it says
                // it keeps one: Lord Crow's library takes its key from Virgil in its first room.
                if (dungeon.Authored && !dungeon.KeepsADoor) continue;
                if (best == null || dungeon.Id < best.Id) best = dungeon;
                if (npcId != 0 && DungeonDoor.Names(npcId, dungeon.Name) && (named == null || dungeon.Id < named.Id))
                    named = dungeon;
            }

            return named ?? best;
        }

        /// <summary>
        /// The room a win in the dungeon's last room leaves the party in to choose its boss, when that
        /// choice is the way into other dungeons (the Snowfoux Den's transition room, from which
        /// Givrihaltès takes the party to Tengu alone or to Tengu and Fuji); 0 for any other dungeon.
        /// </summary>
        /// <remarks>The run goes on there, so it is a room the dungeon's checkpoint can hold.</remarks>
        public static long ChoiceRoom(Dungeon dungeon)
        {
            if (dungeon == null || dungeon.LastRoom == 0) return 0;
            if (DungeonExitRooms.AfterBoss(dungeon.LastRoom) is not { } after || after.Dungeon != dungeon.Id) return 0;
            return _byId.Values.Any(other => other.Id != dungeon.Id && other.EntranceMapId == after.MapId) ? after.MapId : 0;
        }

        /// <summary>
        /// The dungeon an item that takes you to that map is the key of: one whose first room it is
        /// and that asks for the item. The Gelatinous Dimension has no door, «il suffit de consommer
        /// un Multygely pour être téléporté dans le donjon» (Dofus pour les noobs). Null for any other
        /// item or map.
        /// </summary>
        public static Dungeon? KeyedInto(int item, long map)
        {
            if (item == 0 || map == 0) return null;
            return _byId.Values.Where(d => d.FirstRoom == map && d.Required.Any(r => r.Item == item))
                               .OrderBy(d => d.Id).FirstOrDefault();
        }

        /// <summary>The dungeon whose colours lead to that boss room (<see cref="ColourRooms"/>), or null.</summary>
        public static Dungeon? ColouredTo(long map)
        {
            if (map == 0) return null;
            return _byId.Values.Where(d => d.Colours?.LeadsTo(map) == true).OrderBy(d => d.Id).FirstOrDefault();
        }

        /// <summary>The dungeon whose <see cref="ChoiceRoom"/> is this one's way in, or null.</summary>
        public static Dungeon? ChosenFrom(Dungeon dungeon)
        {
            if (dungeon == null || dungeon.EntranceMapId == 0) return null;
            return _byId.Values.FirstOrDefault(other => other.Id != dungeon.Id && ChoiceRoom(other) == dungeon.EntranceMapId);
        }

        /// <summary>
        /// The room after this one, or 0 when this is the boss room (or unknown). Hubs and Exit
        /// maps that trail the catalogue after the boss are not walked into after a win.
        /// </summary>
        public static long NextRoom(Dungeon dungeon, long currentMapId)
        {
            if (dungeon == null) return 0;
            if (dungeon.LastRoom != 0 && currentMapId == dungeon.LastRoom) return 0;
            if (dungeon.WrittenNext.TryGetValue(currentMapId, out long written)) return written;

            int at = dungeon.Rooms.IndexOf(currentMapId);
            if (at < 0 || at + 1 >= dungeon.Rooms.Count) return 0;

            return dungeon.Rooms[at + 1];
        }

        /// <summary>Where the dungeon lets you out. Falls back to the entrance, which is where
        /// most of them put you: in 152 of the 187 the two are the same map.</summary>
        /// <remarks>
        /// Three catalogue exits are maps the world data does not have (Crocabulia's Lair,
        /// Koolich Cavern, Royal Tofu House): the teleport refused them and the winners stayed in
        /// the boss room with «Salir de la mazmorra» doing nothing. Those leave by the entrance.
        /// </remarks>
        public static long WayOut(Dungeon dungeon)
        {
            if (dungeon == null) return 0;
            long exit = dungeon.ExitMapId;
            if (exit != 0 && MapManager.Maps.Count > 0 && MapManager.GetMapInfo(exit) == null
                && MapManager.GetMapInfo(dungeon.EntranceMapId) != null)
                exit = 0;
            return exit != 0 ? exit : dungeon.EntranceMapId;
        }

        private static string Text(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

        private static int Number(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : 0;

        private static long Long(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.TryGetInt64(out long n) ? n : 0;
    }
}
