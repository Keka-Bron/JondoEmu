using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>What state a resource is in. It is the f4 of the jss's f15.</summary>
    public enum ResourceState
    {
        /// <summary>Full. The real server does not send the field.</summary>
        Full = 0,

        /// <summary>Depleted: somebody has just gathered it.</summary>
        Depleted = 1,

        /// <summary>Someone is harvesting it right now.</summary>
        Busy = 2,
    }

    /// <summary>
    /// The world's harvestable resources: wheat, ash trees, fishing spots, minerals.
    ///
    /// ─── How a resource is recognised ───────────────────────────────────────────────────────
    ///
    /// The client knows where each element is and with which drawing, but not what it is: the TYPE and the
    /// SKILL are put by the server. So the 305 captures are crossed with the client's
    /// dump —tools/recursos_recoleccion.py does it— and out comes drawing → (type, skill). From the
    /// skill, the client's catalogue gives the profession and which item is obtained, because
    /// <c>gatheredRessourceItem</c> is in skills.json.
    ///
    /// 60 drawings come out, which are 25,090 resources on 4,507 maps and the six gathering professions.
    /// Miner and Hunter come out weak —415 and 325— because the captures barely set foot in mines or
    /// hunting zones; with more captures they go up on their own, without touching code.
    ///
    /// ─── How it is declared in the jss ──────────────────────────────────────────────────────
    ///
    /// With a twist that has to be respected or the client draws it wrong:
    ///
    ///   full      f11 { f1:1, f2:0, f4 { uid, skill }, f5: element, f6: type }   f15 without f4
    ///   depleted  f11 { f1:1,       f3 { uid, skill }, f5: element, f6: type }   f15 f4 = 1
    ///   in use    same as depleted, but the f15 carries f4 = 2
    ///
    /// That is, the skill changes field: it goes in 4 when it can be used and in 3 when
    /// it cannot. Checked on the 25 ash trees of one same map, without a single exception.
    ///
    /// The f2 of the full element is 0 for wood, wheat and sage, and 1 or 3 for the two
    /// fishing spots. What distinguishes those values has not been worked out, so 0 is sent: it is what was measured in
    /// three of the four professions and the client draws it right all the same.
    ///
    /// ─── The state is not stored ────────────────────────────────────────────────────────────
    ///
    /// It lives in memory and belongs to the whole server, not to each player: if one reaps a wheat, the one
    /// next to him sees it reaped. On restarting they all come back full, which is the same that would happen after
    /// the regrowth time.
    /// </summary>
    public static class Resources
    {
        /// <summary>How long a resource takes to be full again.</summary>
        public static readonly TimeSpan Regrowth = TimeSpan.FromMinutes(5);

        /// <summary>How long the harvesting gesture lasts. From the iwn's f3: 30 tenths.</summary>
        public const int GatherTenths = 30;

        /// <summary>A specific resource placed on a map.</summary>
        public sealed class Resource
        {
            public long MapId { get; init; }
            public int ElementId { get; init; }
            public int Cell { get; init; }
            public int Gfx { get; init; }
            public int Type { get; init; }
            public int SkillId { get; init; }
            public int JobId { get; init; }
            public int ItemId { get; init; }
            public int LevelMin { get; init; }

            /// <summary>How many it always gives, where its row says so; 0 for what the profession's level draws.</summary>
            public int Yield { get; init; }

            /// <summary>
            /// For a neighbour's resource drawn over this map's border (<see cref="Interactives.Element.IsCopy"/>):
            /// its own map, how many maps right and down of <see cref="MapId"/> that lies, and the cell of that
            /// map's grid it stands on. <see cref="Cell"/> is the one the client clamped onto this map.
            /// </summary>
            public long HomeMapId { get; init; }
            public int HomeCell { get; init; }
            public int HomeDx { get; init; }
            public int HomeDy { get; init; }

            /// <summary>Whether this is a neighbour's resource drawn over this map's border.</summary>
            public bool IsCopy => HomeDx != 0 || HomeDy != 0;

            /// <summary>Where its state is kept: a copy shares its home map's, being the same plant.</summary>
            internal (long, int) StateKey => (HomeMapId != 0 ? HomeMapId : MapId, ElementId);
        }

        private sealed class Kind
        {
            public int Type;
            public int SkillId;
            public int JobId;
            public int ItemId;
            public int LevelMin;
            public int Yield;
        }

        private static readonly Dictionary<int, Kind> _byGfx = new();

        /// <summary>
        /// What one element is, where its drawing does not say it: «porElemento» { map { element { tipo,
        /// habilidad, oficio, objeto, nivel } } }. One drawing can be several resources -- every
        /// freshwater fishing spot is drawing 1018, and the official server declares each its own fish
        /// (Gobião 75/124, Truta 74/125, Carpa Diem 79/127...) -- so a drawing's kind is only the
        /// default. Written from what the official server declared for each element on the maps that
        /// packet captures of it entered (2026-11): type and gathering skill as declared; job, item and
        /// level from the client's skills table for that skill.
        /// </summary>
        private static readonly Dictionary<(long, int), Kind> _byElementKind = new();

        private static Kind KindOf(JsonElement v) => new()
        {
            Type = v.GetProperty("tipo").GetInt32(),
            SkillId = v.GetProperty("habilidad").GetInt32(),
            JobId = v.TryGetProperty("oficio", out var j) ? j.GetInt32() : 0,
            ItemId = v.TryGetProperty("objeto", out var i) ? i.GetInt32() : 0,
            LevelMin = v.TryGetProperty("nivel", out var n) ? n.GetInt32() : 1,
        };
        private static readonly Dictionary<long, List<Resource>> _byMap = new();
        private static readonly Dictionary<(long, int), Resource> _byElement = new();

        /// <summary>A plant drawn on several maps (its own and the neighbours it hangs over): every map's entry.</summary>
        private static readonly Dictionary<(long, int), List<Resource>> _sameOnMaps = new();

        /// <summary>When each depleted resource is full again. No entry = full.</summary>
        private static readonly object HarvestGate = new();
        private static readonly Dictionary<(long, int), DateTime> _spent = new();

        /// <summary>The ones someone is harvesting right now.</summary>
        private static readonly Dictionary<(long, int), Harvest> _busy = new();

        // Identity matters: an old timer cannot spend or release a later reservation.
        internal sealed class Harvest(Resource resource, long characterId)
        {
            internal Resource Resource { get; } = resource;
            internal long CharacterId { get; } = characterId;
            internal (long, int) Key => Resource.StateKey;
            /// <summary>The skill instance the click named, to declare the resource again with it.</summary>
            internal int Instance { get; set; }
        }

        public static int Count => _byElement.Count;

        public static void Initialize()
        {
            _byGfx.Clear();
            _byElementKind.Clear();
            _byMap.Clear();
            _byElement.Clear();
            _sameOnMaps.Clear();
            lock (HarvestGate) { _spent.Clear(); _busy.Clear(); }
            ResourceAges.Load();

            string path = Paths.Resolve("recursos_3.6.10.10.json");
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Resources] {Path.GetFileName(path)} is missing; without it there is no " +
                                  "gathering. Generate it with tools/recursos_recoleccion.py.");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("recursos", out var list)) return;

                foreach (var entry in list.EnumerateObject())
                {
                    if (!int.TryParse(entry.Name, out int gfx)) continue;
                    _byGfx[gfx] = KindOf(entry.Value);
                }
                if (doc.RootElement.TryGetProperty("porElemento", out var perElement))
                {
                    foreach (var map in perElement.EnumerateObject())
                    {
                        if (!long.TryParse(map.Name, out long mapId)) continue;
                        foreach (var element in map.Value.EnumerateObject())
                            if (int.TryParse(element.Name, out int elementId))
                                _byElementKind[(mapId, elementId)] = KindOf(element.Value);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Resources] Could not read the resources: {ex.Message}");
                return;
            }

            int learned = LearnDrawingsFromElements();
            int written = ReadWritten();

            foreach (long mapId in Interactives.MapIds)
            {
                List<Resource>? here = null;
                foreach (var element in Interactives.ElementsOf(mapId))
                {
                    if (element.Cell == 0) continue;
                    if (!_written.TryGetValue((mapId, element.Id), out var kind)
                        && !_byElementKind.TryGetValue((mapId, element.Id), out kind)
                        && !_byGfx.TryGetValue(element.Gfx, out kind)) continue;
                    // A passage hung off it makes it a door, whatever its graphic says: the GM
                    // island's chest, 479462, has the placeholder graphic 682 every olivioleta
                    // tree has, and as a tree it asked for woodcutting 90 to be opened.
                    // TeleportManager is read first (Program), so its passages are known here.
                    if (TeleportManager.TryGet(mapId, element.Id, out _)) continue;

                    var resource = new Resource
                    {
                        MapId = mapId,
                        ElementId = element.Id,
                        Cell = element.Cell,
                        Gfx = element.Gfx,
                        Type = kind.Type,
                        SkillId = kind.SkillId,
                        JobId = kind.JobId,
                        ItemId = kind.ItemId,
                        LevelMin = kind.LevelMin,
                        Yield = kind.Yield,
                        HomeMapId = element.HomeMapId,
                        HomeCell = element.HomeCell,
                        HomeDx = element.HomeDx,
                        HomeDy = element.HomeDy,
                    };

                    var clave = (mapId, element.Id);
                    if (_byElement.ContainsKey(clave)) continue;
                    _byElement.Add(clave, resource);
                    (here ??= new List<Resource>()).Add(resource);
                }
                if (here != null) _byMap.Add(mapId, here);
            }

            // And the Gigalodón's salt deposits, which no capture shows: by the client's own names.
            int deposits = 0;
            foreach (var deposit in GuildRaidSaltDeposits.Read())
            {
                if (TeleportManager.TryGet(deposit.MapId, deposit.ElementId, out _)) continue;
                if (!_byElement.TryAdd((deposit.MapId, deposit.ElementId), deposit)) continue;
                if (!_byMap.TryGetValue(deposit.MapId, out var list)) _byMap[deposit.MapId] = list = new List<Resource>();
                list.Add(deposit);
                deposits++;
            }
            if (deposits > 0) Console.WriteLine($"[Resources] {deposits} salt deposits in the Gigalodón's abyss.");

            foreach (var r in _byElement.Values)
            {
                if (r.HomeMapId == 0) continue;
                if (!_sameOnMaps.TryGetValue(r.StateKey, out var same))
                {
                    _sameOnMaps[r.StateKey] = same = new List<Resource>();
                    if (_byElement.TryGetValue(r.StateKey, out var home)) same.Add(home);
                }
                same.Add(r);
            }

            var oficios = new SortedDictionary<int, int>();
            foreach (var r in _byElement.Values)
            {
                oficios.TryGetValue(r.JobId, out int n);
                oficios[r.JobId] = n + 1;
            }

            if (written > 0) Console.WriteLine($"[Resources] {written} gatherable(s) placed by hand.");
            Console.WriteLine($"[Resources] {_byElement.Count} gatherables on {_byMap.Count} " +
                              $"maps, {_byGfx.Count} graphics ({learned} learned from declared elements), " +
                              $"{oficios.Count} jobs.");
        }

        /// <summary>
        /// The gatherables placed by hand (content/interactives/gatherables.json): elements no packet
        /// capture declared, such as the Pandala realm's ink and paper. Each row names the element,
        /// the client's interactive type and the gathering skill; the job, the item and the level come
        /// from the client's skills table. They win over the captured kinds and teach no drawing:
        /// the realm's bushes share their graphics with plain scenery elsewhere. An optional «yield» is
        /// what the plant always gives: a quest's plants are counted one by one.
        /// </summary>
        private static readonly Dictionary<(long, int), Kind> _written = new();

        private static int ReadWritten()
        {
            _written.Clear();
            string path = Paths.ContentFile("interactives/gatherables.json");
            if (!File.Exists(path)) return 0;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("gatherables", out var list)) return 0;
                foreach (var row in list.EnumerateArray())
                {
                    int skill = row.GetProperty("skill").GetInt32();
                    var (job, item, level) = SkillOf(skill);
                    if (job == 0)
                    {
                        Console.WriteLine($"[Resources] Gatherable with unknown skill {skill} left out.");
                        continue;
                    }
                    _written[(row.GetProperty("map").GetInt64(), row.GetProperty("element").GetInt32())] = new Kind
                    {
                        Type = row.GetProperty("type").GetInt32(),
                        SkillId = skill,
                        JobId = job,
                        ItemId = item,
                        LevelMin = level,
                        Yield = row.TryGetProperty("yield", out var yield) ? yield.GetInt32() : 0,
                    };
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Resources] Could not read {Path.GetFileName(path)}: {ex.Message}");
            }
            return _written.Count;
        }

        /// <summary>A skill's job, the item it gathers and the level it asks, from the client's
        /// catalogue; job 0 when the skill is unknown.</summary>
        private static (int Job, int Item, int Level) SkillOf(int skill)
        {
            try
            {
                using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT ParentJobId, GatheredResourceItem, LevelMin FROM Skills WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", skill);
                using var reader = command.ExecuteReader();
                if (reader.Read()) return (reader.GetInt32(0), reader.GetInt32(1), Math.Max(1, reader.GetInt32(2)));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Resources] Could not read skill {skill}: {ex.Message}");
            }
            return (0, 0, 1);
        }

        /// <summary>
        /// A drawing with no default kind still names its resource when every declared element that
        /// carries it is the same resource. Copper, bronze, silver, gold and bauxite were only declared
        /// element by element, on the mine maps packet captures entered, so every other mine showed
        /// iron and nothing else. Each ore has drawings of its own (copper 1075/2200/4920, bronze
        /// 1074/2188/4921...), so the declared elements teach the drawing; a drawing two resources
        /// share (every freshwater fishing spot is 1018) stays per element only.
        /// </summary>
        private static int LearnDrawingsFromElements()
        {
            var seen = new Dictionary<int, Kind?>();
            foreach (var ((mapId, elementId), kind) in _byElementKind)
            {
                int gfx = 0;
                foreach (var element in Interactives.ElementsOf(mapId))
                    if (element.Id == elementId) { gfx = element.Gfx; break; }
                if (gfx == 0 || _byGfx.ContainsKey(gfx)) continue;

                if (!seen.TryGetValue(gfx, out var first)) seen[gfx] = kind;
                else if (first != null && (first.Type != kind.Type || first.SkillId != kind.SkillId
                                           || first.ItemId != kind.ItemId))
                    seen[gfx] = null;
            }

            int learned = 0;
            foreach (var (gfx, kind) in seen)
                if (kind != null) { _byGfx[gfx] = kind; learned++; }
            return learned;
        }

        /// <summary>A crop has to exist here. A harvest in progress still counts as standing.</summary>
        internal static bool AllDepleted(long mapId, int itemId)
        {
            lock (HarvestGate)
            {
                bool found = false;
                foreach (var plant in On(mapId))
                {
                    if (plant.ItemId != itemId) continue;
                    found = true;
                    if (StateLocked(plant.StateKey) != ResourceState.Depleted) return false;
                }
                return found;
            }
        }

        public static IReadOnlyList<Resource> On(long mapId)
            => _byMap.TryGetValue(mapId, out var list)
                ? list
                : (IReadOnlyList<Resource>)Array.Empty<Resource>();

        public static bool TryGet(long mapId, int elementId, out Resource resource)
            => _byElement.TryGetValue((mapId, elementId), out resource!);

        public static bool Is(long mapId, int elementId) => _byElement.ContainsKey((mapId, elementId));

        /// <summary>
        /// The same plant on every map that draws it: a tree and the copies of it its neighbours draw over their
        /// border share one state, so whoever stands on any of those maps sees it taken. Just itself for most.
        /// </summary>
        public static IReadOnlyList<Resource> SameOnMaps(Resource resource)
            => _sameOnMaps.TryGetValue(resource.StateKey, out var same) ? same : [resource];

        /// <summary>
        /// What state it is in. A depleted resource comes back on its own when the regrowth passes, so no
        /// timer is needed: the time is checked when someone asks.
        /// </summary>
        public static ResourceState StateOf(long mapId, int elementId)
        {
            lock (HarvestGate) return StateLocked(KeyOf(mapId, elementId));
        }

        /// <summary>Where the state of a map's element is kept: a copy of a neighbour's resource keeps its home's.</summary>
        private static (long, int) KeyOf(long mapId, int elementId)
            => _byElement.TryGetValue((mapId, elementId), out var resource) ? resource.StateKey : (mapId, elementId);

        private static ResourceState StateLocked((long, int) clave)
        {
            if (_busy.ContainsKey(clave)) return ResourceState.Busy;
            if (!_spent.TryGetValue(clave, out var cuando)) return ResourceState.Full;
            if (DateTime.UtcNow >= cuando) return ResourceState.Full;
            return ResourceState.Depleted;
        }

        /// <summary>When a depleted resource comes back; null when it is not depleted.</summary>
        internal static DateTime? RegrowsAt(long mapId, int elementId)
        {
            lock (HarvestGate) return _spent.TryGetValue(KeyOf(mapId, elementId), out var when) ? when : null;
        }

        /// <summary>
        /// Whether the depletion that ends at <paramref name="at"/> is over: the resource is whole again. False when
        /// it was forgotten meanwhile (the resources reloaded) or someone already found it back.
        /// </summary>
        internal static bool Regrown(long mapId, int elementId, DateTime at)
            => Regrown(mapId, elementId, at, DateTime.UtcNow);

        internal static bool Regrown(long mapId, int elementId, DateTime at, DateTime now)
        {
            lock (HarvestGate)
            {
                var key = KeyOf(mapId, elementId);
                if (!_spent.TryGetValue(key, out var when) || when != at || now < when) return false;
                _spent.Remove(key);
                return true;
            }
        }

        /// <summary>Takes the resource to harvest it. Returns null if another got there first.</summary>
        internal static Harvest? TryHold(Resource resource, long characterId)
        {
            lock (HarvestGate)
            {
                var key = resource.StateKey;
                return StateLocked(key) == ResourceState.Full ? _busy[key] = new(resource, characterId) : null;
            }
        }

        /// <summary>It has been harvested: it stays depleted until it regrows.</summary>
        internal static bool Spend(Harvest harvest)
        {
            var resource = harvest.Resource;
            // A salt deposit has its own time, five to ten minutes (the guides).
            var regrowth = GuildRaidSaltDeposits.IsDeposit(resource)
                ? GuildRaidSaltDeposits.Regrowth(Random.Shared)
                : Regrowth;

            // Today's Almanax may make it come back sooner: «La velocidad de aparición de madera de
            // todo tipo aumenta en un 100%» (type 8), here, for its job or its skill.
            int subarea = MapManager.GetMapInfo(resource.MapId)?.SubAreaId ?? 0;
            var where = Almanax.Where.AtWork(resource.JobId, resource.SkillId) with
            {
                Subarea = subarea,
                Area = subarea > 0 ? Interactives.AreaOfSubArea(subarea) : -1,
            };
            int faster = Almanax.BonusPercent(Almanax.BonusType.ResourceRespawn, where);
            if (faster > 0) regrowth = TimeSpan.FromTicks(regrowth.Ticks * 100 / (100 + faster));
            return Spend(harvest, regrowth);
        }

        internal static bool Spend(Harvest harvest, TimeSpan regrowth)
        {
            var back = DateTime.UtcNow + regrowth;
            lock (HarvestGate)
            {
                if (_busy.GetValueOrDefault(harvest.Key) != harvest) return false;
                _spent[harvest.Key] = back;
                _busy.Remove(harvest.Key);
            }
            if (Ages(harvest.Resource)) ResourceAges.Restart(harvest.Key, back);
            return true;
        }

        /// <summary>Whether a resource gains a bonus while it waits: a job's do, and not what anybody picks up
        /// (skills of the base job, which the captures send without it) nor what always gives the same.</summary>
        private static bool Ages(Resource resource) => resource.JobId != Handlers.WorkshopHandler.BaseJob
            && resource.Yield == 0 && !GuildRaidSaltDeposits.IsDeposit(resource);

        /// <summary>The bonus percent a resource has for having waited, or null for one without any, or taken.</summary>
        internal static int? AgeBonusOf(long mapId, int elementId)
            => _byElement.TryGetValue((mapId, elementId), out var resource) && Ages(resource)
               && StateOf(mapId, elementId) != ResourceState.Depleted
                ? ResourceAges.Of(resource.StateKey, DateTime.UtcNow) : null;

        /// <summary>
        /// Is the profession level of the player looking at this map enough?
        ///
        /// It is checked here and not only on clicking because the real game does not even let you try: on hovering
        /// over a resource that is beyond you, the icon comes out red just as if it
        /// were depleted. The client does that on its own, as long as the server declares the
        /// skill as not pressable. Warning through the chat was wrong for two reasons: it is not
        /// what the game does, and that line goes out through the general channel and everybody reads it.
        /// </summary>
        public static bool WithinReach(long mapId, int elementId)
        {
            if (!_byElement.TryGetValue((mapId, elementId), out var resource)) return true;
            return Network.SessionContext.State.JobLevel(resource.JobId) >= resource.LevelMin;
        }

        /// <summary>It has been let go without harvesting —the player left, or something failed—.</summary>
        internal static void Release(Harvest harvest)
        {
            lock (HarvestGate)
                if (_busy.GetValueOrDefault(harvest.Key) == harvest) _busy.Remove(harvest.Key);
        }
    }
}
