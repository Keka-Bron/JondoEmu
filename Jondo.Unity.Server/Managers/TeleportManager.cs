using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

using Jondo.Unity.World.Content;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>An instant passage from one map to another, hanging from a map element.</summary>
    public sealed class InteractiveTeleport
    {
        public long SourceMapId { get; init; }
        public int ElementId { get; init; }
        public int NpcId { get; init; }
        public int SourceCellId { get; init; }
        public int GfxId { get; init; }
        public int InteractiveType { get; init; }
        public int SkillId { get; init; }

        public IReadOnlyList<int>? MarkerSkills { get; init; }

        /// <summary>
        /// What the client calls the skill, a row of its SkillNamesDataRoot -- "Pasar al pasillo",
        /// "Dirigirse a los calabozos" -- instead of the skill's own name; 0 for the skill's.
        /// </summary>
        public int SkillNameId { get; init; }

        public long DestinationMapId { get; init; }
        public int DestinationCellId { get; init; }
        public bool AllowBorderLanding { get; init; }
        public string SourceVersion { get; init; } = "";
        public string Confidence { get; init; } = "";

        /// <summary>What whoever takes it has to meet, in the quests' criterion language; empty for anybody.</summary>
        public string Criterion { get; init; } = "";

        /// <summary>Where it leads instead while <see cref="InsteadWhen"/> holds; zero for nowhere else.</summary>
        public long InsteadMapId { get; init; }

        public int InsteadCellId { get; init; }

        public string InsteadWhen { get; init; } = "";

        /// <summary>The information message said when the criterion does not hold; zero for the generic one.</summary>
        public int Refusal { get; init; }

        /// <summary>The refusal's message type: 0 information, 1 error (449 of the holes).</summary>
        public int RefusalType { get; init; }

        /// <summary>The kamas the crossing costs, taken on arrival; zero for free.</summary>
        public int Fare { get; init; }

        /// <summary>
        /// The next floor passage on the same cell, tried when this one's <see cref="Criterion"/>
        /// does not hold; null for none. One cell can lead to a different map for each quest that
        /// sends players there: the cemetery's luminous vault opens on one crypt for each branch
        /// of «No dejes que tus hijos vaguen».
        /// </summary>
        public InteractiveTeleport? Otherwise { get; set; }
    }

    /// <summary>
    /// Imports, validates and indexes the passages taken from Giny 2.68.
    ///
    /// The normalised json is the source that is versioned; SQLite is the working copy the
    /// server queries. It is reimported on EVERY start, so touching the table by hand is of no
    /// use: what rules is the json.
    ///
    /// Houses are rejected here on purpose: their jqw protocol and their return state belong to
    /// <see cref="Houses"/> and HouseHandler, and putting them through here would break them.
    ///
    /// Of 1,678 candidates 1,586 remain active. The ones that drop do so for what
    /// Validate says: 55 are ambiguous —two destinations for the same element— and 37 point to a map
    /// that does not exist in 3.6.10.10. That filter is what makes a Dofus 2 dump usable.
    /// </summary>
    public static class TeleportManager
    {
        public const int UseSkill = 114;
        public const int ExitSkill = 339;
        internal const int SunGraphic = 3507;
        /// <summary>Fallback type for routes whose source provides no measurement.</summary>
        public const int GenericTeleportType = 0;
        private static IReadOnlyDictionary<(long MapId, int ElementId), InteractiveTeleport> _byElement =
            new Dictionary<(long, int), InteractiveTeleport>();
        private static IReadOnlyDictionary<long, IReadOnlyList<InteractiveTeleport>> _byMap =
            new Dictionary<long, IReadOnlyList<InteractiveTeleport>>();
        private static IReadOnlyDictionary<(long MapId, int CellId), InteractiveTeleport> _byCell =
            new Dictionary<(long, int), InteractiveTeleport>();

        public static IEnumerable<InteractiveTeleport> All => _byElement.Values;

        public static void Initialize()
        {
            // The catalogue's criteria have a column of their own; a base without it -- one fresh out
            // of datos/world.zip, or a test's that never went through DatabaseManager.Initialize --
            // gains it before anything is written or read.
            DatabaseManager.EnsureInteractiveTeleportSchema();
            ImportIfAvailable();
            LoadFromDatabase();
            // The per-cell index detects duplicates and also serves the floor passages. Those
            // are triggered after the last jrw is confirmed, while still answering the
            // jqi: normal exits through the edge thus keep their jsq/jqk exchange.
            Console.WriteLine($"[Teleport] {_byElement.Count} routes loaded, on " +
                              $"{_byMap.Count} maps.");
        }

        /// <summary>
        /// The Almanax temple's ways lead where today says (AlmanaxTemple), so the fixed routes the
        /// catalogues give them -- the sanctuary's door always to one hall, each room's way out to
        /// another -- are taken out.
        /// </summary>
        private static void LeaveTheTempleToToday(Dictionary<(long, int), InteractiveTeleport> byElement,
                                                  Dictionary<long, List<InteractiveTeleport>> byMap,
                                                  Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            int taken = 0;
            foreach (var (map, element) in AlmanaxTemple.Ways())
            {
                if (!byElement.Remove((map, element.Id), out var route)) continue;
                if (byMap.TryGetValue(map, out var list)) list.Remove(route);
                if (byCell.TryGetValue((map, route.SourceCellId), out var onCell) && ReferenceEquals(onCell, route))
                    byCell.Remove((map, route.SourceCellId));
                taken++;
            }
            if (taken > 0) Console.WriteLine($"[Teleport] {taken} fixed route(s) of the Almanax temple left to today's ways.");
        }

        /// <summary>
        /// The class temples' statues lead two ways, each with its own condition (InteractiveWays):
        /// the single converted route of each -- to the gods' territory, for everybody, onto a cell
        /// nobody can stand on -- goes, so that neither a click nor a step on its cell takes it.
        /// </summary>
        private static void LeaveTheStatuesToTheirWays(Dictionary<(long, int), InteractiveTeleport> byElement,
                                                       Dictionary<long, List<InteractiveTeleport>> byMap,
                                                       Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            int taken = 0;
            foreach (var ways in InteractiveWays.All)
            {
                if (!byElement.Remove((ways.MapId, ways.ElementId), out var route)) continue;
                if (byMap.TryGetValue(ways.MapId, out var list)) list.Remove(route);
                if (byCell.TryGetValue((ways.MapId, route.SourceCellId), out var onCell) && ReferenceEquals(onCell, route))
                    byCell.Remove((ways.MapId, route.SourceCellId));
                taken++;
            }
            if (taken > 0) Console.WriteLine($"[Teleport] {taken} statue route(s) left to their named ways.");
        }

        /// <summary>
        /// Ways an engine system answers itself keep their own declaration: the dimensions' portals
        /// back, with stay and leave from the Travelers' Tower (TravelersTower.WaysBack), and the
        /// door, grate and stairs of Gargandias's temple (GargandiasHandler.Ways, by cell). The 3.8
        /// client's graph also links some of them as plain passages (131596288/539188,
        /// 134351108/539191, 237240320/539273, 237241344/539272); such a route goes, as the statues'.
        /// A passage written by hand in teleports.json stays: 1595's on the Xelorium portal back
        /// (145100034/539196) is declared with the tower's own type and is part of the quest.
        /// </summary>
        private static void LeaveTheirWaysToTheTowerAndTheTemple(Dictionary<(long, int), InteractiveTeleport> byElement,
                                                                 Dictionary<long, List<InteractiveTeleport>> byMap,
                                                                 Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            var owned = TravelersTower.WaysBack.ToHashSet();
            var temple = Handlers.GargandiasHandler.Ways().ToHashSet();
            var taken = byElement.Values
                .Where(route => route.NpcId == 0 && route.Confidence != "authored" &&
                                (owned.Contains((route.SourceMapId, route.ElementId)) ||
                                 temple.Contains((route.SourceMapId, route.SourceCellId))))
                .ToList();
            foreach (var route in taken)
            {
                byElement.Remove((route.SourceMapId, route.ElementId));
                if (byMap.TryGetValue(route.SourceMapId, out var list)) list.Remove(route);
                if (byCell.TryGetValue((route.SourceMapId, route.SourceCellId), out var onCell) && ReferenceEquals(onCell, route))
                    byCell.Remove((route.SourceMapId, route.SourceCellId));
            }
            if (taken.Count > 0)
                Console.WriteLine($"[Teleport] {taken.Count} route(s) of the dimensions' portals back and Gargandias's temple left to their own ways.");
        }

        public static bool TryGet(long mapId, int elementId, out InteractiveTeleport route)
            => _byElement.TryGetValue((mapId, elementId), out route!);

        public static bool TryGetNpcPassage(long mapId, int routeId, int npcId, out InteractiveTeleport route)
            => TryGet(mapId, routeId, out route) && npcId > 0 && route.NpcId == npcId;

        public static bool TryGetCellTrigger(long mapId, int cellId, out InteractiveTeleport route)
            => _byCell.TryGetValue((mapId, cellId), out route!);

        public static IReadOnlyList<InteractiveTeleport> On(long mapId)
            => _byMap.TryGetValue(mapId, out var routes)
                ? routes
                : Array.Empty<InteractiveTeleport>();

        internal sealed class ImportRow
        {
            public required InteractiveTeleport Route { get; init; }
            public bool RequestedEnabled { get; init; }

            /// <summary>A graph route for an element Giny sends somewhere else: it goes first, so it wins.</summary>
            public bool OverridesGiny { get; init; }

            public bool Enabled { get; set; }
            public string ValidationStatus { get; set; } = "pending";
        }

        /// <summary>
        /// Merges the catalogues and leaves them in the base.
        ///
        /// They are up to THREE and the order matters: first Giny's, which brings the measured arrival
        /// cell; then the running client's own world graph, when its data root ships one (3.8.2.5
        /// does, for its whole world, La Source's maps included, which the older ones never had); and
        /// last the 2.73 graph's.
        /// The two graphs can only approximate the arrival cell, and the client's own graph is
        /// newer than the 2.73 dump, so it goes before it. When two speak of the same element the
        /// first wins, and the later one is left switched off with the reason written.
        ///
        /// Each route keeps the criterion its catalogue writes (the graph's transitions carry one:
        /// «(Qa=1938|Qf=1938)», «PO&lt;17277,1»), and TeleportHandler and the floor trigger refuse
        /// whoever does not meet it, as they do for an authored passage's.
        ///
        /// Except where they disagree on the map: the graph is the client's own data, of a later
        /// version, and Giny's map ids have moved under it -- the Hakam tree's lianas went to Amakna.
        /// Those graph routes carry «overridesGiny» and are taken before Giny's.
        ///
        /// Everything discarded is stored all the same, with its ValidationStatus, so that a route that
        /// disappears can be looked at instead of guessing why it is not there.
        /// </summary>
        private static void ImportIfAvailable()
        {
            var catalogos = new (string Ruta, string Nombre)[]
            {
                (Paths.InteractiveTeleportsJson, "Giny 2.68"),
                // Absent on 3.6.10.10, whose data root has no such file: no routes from it.
                (Paths.ClientWorldGraphTeleportsJson, "client graph"),
                (Paths.WorldGraphTeleportsJson, "graph 2.73"),
            };

            var rows = new List<ImportRow>();
            int housesSkipped = 0;

            try
            {
                foreach (var (ruta, nombre) in catalogos)
                {
                    if (!File.Exists(ruta))
                    {
                        Console.WriteLine($"[Teleport] The {nombre} catalogue is missing ({ruta}).");
                        continue;
                    }

                    using var document = JsonDocument.Parse(File.ReadAllText(ruta));
                    JsonElement root = document.RootElement;
                    if (!root.TryGetProperty("schemaVersion", out var schema) || schema.GetInt32() != 1)
                        throw new InvalidOperationException($"{nombre}: schemaVersion other than 1.");
                    if (!root.TryGetProperty("routes", out var routes) || routes.ValueKind != JsonValueKind.Array)
                        throw new InvalidOperationException($"{nombre}: the routes property is not a list.");

                    int leidas = 0;
                    foreach (var entry in routes.EnumerateArray())
                    {
                        var route = Read(entry);
                        if (IsHouse(route.SourceMapId, route.ElementId))
                        {
                            housesSkipped++;
                            continue;
                        }
                        rows.Add(new ImportRow
                        {
                            Route = route,
                            RequestedEnabled = entry.TryGetProperty("enabled", out var enabled) && enabled.GetBoolean(),
                            OverridesGiny = entry.TryGetProperty("overridesGiny", out var overrides)
                                            && overrides.ValueKind == JsonValueKind.True,
                        });
                        leidas++;
                    }
                    Console.WriteLine($"[Teleport] {nombre} catalogue: {leidas} routes read.");
                }

                if (rows.Count == 0)
                {
                    Console.WriteLine("[Teleport] No catalogue; the one in SQLite is kept.");
                    return;
                }

                // The graph's routes against Giny first, the rest in their catalogues' order.
                rows = rows.OrderBy(r => r.OverridesGiny ? 0 : 1).ToList();

                // Two destinations for the same element within the SAME catalogue: it cannot be chosen
                // for us, so none is activated.
                var ambiguous = rows
                    .Where(x => x.RequestedEnabled)
                    .GroupBy(x => (x.Route.SourceMapId, x.Route.ElementId, x.Route.SourceVersion))
                    .Where(x => x.Count() > 1)
                    .Select(x => (x.Key.SourceMapId, x.Key.ElementId))
                    .ToHashSet();

                // What has already been activated, so that the second catalogue does not overwrite the first. Both
                // keys are watched: the element, and the cell —two passages on the same cell
                // would leave the per-cell index not knowing which to go to—.
                var elementoTomado = new HashSet<(long, int)>();
                var celdaTomada = new HashSet<(long, int)>();

                int enabledCount = 0;
                foreach (var row in rows)
                {
                    var errors = Validate(row.Route);

                    if (!row.RequestedEnabled &&
                        string.Equals(row.Route.Confidence, "ambiguous", StringComparison.OrdinalIgnoreCase))
                        errors.Add("ambiguous-source");
                    if (ambiguous.Contains((row.Route.SourceMapId, row.Route.ElementId)))
                        errors.Add("ambiguous-source");

                    var porElemento = (row.Route.SourceMapId, row.Route.ElementId);
                    var porCelda = (row.Route.SourceMapId, row.Route.SourceCellId);
                    if (row.RequestedEnabled && errors.Count == 0)
                    {
                        if (elementoTomado.Contains(porElemento)) errors.Add("already-covered");
                        else if (celdaTomada.Contains(porCelda)) errors.Add("duplicate-source-cell");
                    }

                    row.Enabled = row.RequestedEnabled && errors.Count == 0;
                    row.ValidationStatus = errors.Count == 0 ? "ok" : string.Join(",", errors);
                    if (row.Enabled)
                    {
                        elementoTomado.Add(porElemento);
                        celdaTomada.Add(porCelda);
                        enabledCount++;
                    }
                }

                ReplaceDatabase(rows);
                Console.WriteLine($"[Teleport] Imported {rows.Count} routes, {enabledCount} active, " +
                                  $"{housesSkipped} houses ignored.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Teleport] Import cancelled; SQLite is kept: {ex.Message}");
            }
        }

        private static InteractiveTeleport Read(JsonElement entry)
        {
            long sourceMapId = entry.GetProperty("sourceMapId").GetInt64();
            long destinationMapId = entry.GetProperty("destinationMapId").GetInt64();
            return new InteractiveTeleport
            {
                SourceMapId = sourceMapId,
                ElementId = entry.GetProperty("elementId").GetInt32(),
                SourceCellId = entry.GetProperty("sourceCellId").GetInt32(),
                GfxId = entry.GetProperty("gfxId").GetInt32(),
                // The type is part of the element's identity on the client side. 538 Giny routes
                // carry a direct Dofus 3.6 measurement, notably gfx 3507 with type -1.
                // Overwriting it with zero does leave f11/f15 on the wire, but the client no longer
                // attaches the declaration to the exit drawing.
                InteractiveType = ReadInteractiveType(entry),
                SkillId = entry.GetProperty("skillId").GetInt32(),
                DestinationMapId = destinationMapId,
                DestinationCellId = entry.GetProperty("destinationCellId").GetInt32(),
                SourceVersion = entry.TryGetProperty("sourceVersion", out var source) ? source.GetString() ?? "" : "",
                Confidence = entry.TryGetProperty("confidence", out var confidence) ? confidence.GetString() ?? "" : "",
                Criterion = ReadCriterion(entry)
            };
        }

        /// <summary>
        /// A catalogue row's criterion, as written; empty when it has none. The world graph gives
        /// one to a transition only some players may take -- a quest's passage to whoever is at its
        /// step («(Qa=608|Qf=608)»), a door to whoever holds its item («PO&gt;9935,0») --, and
        /// leaving it out opened those to everybody.
        /// </summary>
        internal static string ReadCriterion(JsonElement entry)
            => entry.TryGetProperty("criterion", out var criterion) && criterion.ValueKind == JsonValueKind.String
                ? (criterion.GetString() ?? "").Trim()
                : "";

        internal static int ReadInteractiveType(JsonElement entry)
        {
            if (!entry.TryGetProperty("interactiveType", out var type) ||
                type.ValueKind != JsonValueKind.Number || !type.TryGetInt32(out int measured))
            {
                return GenericTeleportType;
            }
            return measured;
        }

        private static List<string> Validate(InteractiveTeleport route)
        {
            var errors = new List<string>();
            if (route.SourceMapId <= 0 || route.DestinationMapId <= 0) errors.Add("invalid-map");
            if (route.ElementId <= 0) errors.Add("invalid-element");
            if (route.DestinationCellId < 0 || route.DestinationCellId > 559) errors.Add("invalid-cell");
            // -1 is a valid, measured proto type: on the wire it becomes ulong.MaxValue.
            // The positive values also come from the captures (doors, transports, etc.).
            if (route.InteractiveType < -1) errors.Add("invalid-type");
            if (route.SkillId != UseSkill && route.SkillId != ExitSkill) errors.Add("unexpected-skill");
            if (IsReservedInteractive(route.SourceMapId, route.ElementId))
                errors.Add("reserved-interactive");

            var element = Interactives.ByElementId(route.SourceMapId, route.ElementId);
            if (element.Id == 0) errors.Add("missing-source-element");
            else
            {
                if (element.Cell != route.SourceCellId) errors.Add("source-cell-mismatch");
                if (element.Gfx != route.GfxId) errors.Add("gfx-mismatch");
            }
            if (MapManager.GetMapInfo(route.DestinationMapId) == null) errors.Add("missing-destination-map");
            return errors;
        }

        private static bool IsHouse(long mapId, int elementId)
        {
            if (Houses.TryGetDoor(mapId, elementId, out _)) return true;
            return Houses.TryGetExit(mapId, out var exit) && exit.ElementId == elementId;
        }

        /// <summary>
        /// One of Giny's old «Teleport» entries may really be a zaap, a zaapi or some
        /// other element whose real protocol we already know. Those stay in their manager, which
        /// knows how to do it right; only the generic passages come in here.
        /// </summary>
        private static bool IsReservedInteractive(long mapId, int elementId)
        {
            if (IsHouse(mapId, elementId)) return true;
            foreach (var element in Interactives.ZaapElements(mapId))
                if (element.Id == elementId) return true;
            if (Merkasako.ChestOf(mapId).Id == elementId) return true;
            if (Lottery.Of(mapId).Id == elementId) return true;
            foreach (var element in Zaapis.ElementsOn(mapId))
                if (element.Id == elementId) return true;
            foreach (var element in Bins.On(mapId))
                if (element.Id == elementId) return true;
            // The Temple of Alliances' door: 3.6 offers it with skill 184 and only to whoever carries
            // the gem, where the 2.68 route has it as a plain passage (114). Left active, its cell
            // would also let anybody walk in without the gem.
            if (mapId == Handlers.AllianceHandler.TempleMap && elementId == Handlers.AllianceHandler.TempleDoor)
                return true;
            // The localization room's models: 3.6 launches a legendary hunt with them («Localizar
            // una fisura»), where the 2.68 routes took straight into the dimension.
            if (mapId == TravelersTower.FissureRoom && TravelersTower.ModelOf(elementId) != null)
                return true;
            return false;
        }

        private static void ReplaceDatabase(IReadOnlyList<ImportRow> rows)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var transaction = connection.BeginTransaction();
            using (var clear = connection.CreateCommand())
            {
                clear.Transaction = transaction;
                clear.CommandText = "DELETE FROM InteractiveTeleports;";
                clear.ExecuteNonQuery();
            }

            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = @"
                INSERT INTO InteractiveTeleports
                    (SourceMapId,ElementId,SourceCellId,GfxId,InteractiveType,SkillId,
                     DestinationMapId,DestinationCellId,SourceVersion,Confidence,ValidationStatus,Enabled,
                     Criterion)
                VALUES
                    ($source,$element,$sourceCell,$gfx,$type,$skill,
                     $destination,$destinationCell,$version,$confidence,$status,$enabled,
                     $criterion);";
            foreach (string name in new[] { "$source", "$element", "$sourceCell", "$gfx", "$type", "$skill",
                                             "$destination", "$destinationCell", "$version", "$confidence",
                                             "$status", "$enabled", "$criterion" })
                insert.Parameters.Add(new SqliteParameter(name, null));

            foreach (var row in OnePerPassage(rows))
            {
                var route = row.Route;
                insert.Parameters["$source"].Value = route.SourceMapId;
                insert.Parameters["$element"].Value = route.ElementId;
                insert.Parameters["$sourceCell"].Value = route.SourceCellId;
                insert.Parameters["$gfx"].Value = route.GfxId;
                insert.Parameters["$type"].Value = route.InteractiveType;
                insert.Parameters["$skill"].Value = route.SkillId;
                insert.Parameters["$destination"].Value = route.DestinationMapId;
                insert.Parameters["$destinationCell"].Value = route.DestinationCellId;
                insert.Parameters["$version"].Value = route.SourceVersion;
                insert.Parameters["$confidence"].Value = route.Confidence;
                insert.Parameters["$status"].Value = row.ValidationStatus;
                insert.Parameters["$enabled"].Value = row.Enabled ? 1 : 0;
                insert.Parameters["$criterion"].Value = route.Criterion;
                insert.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        /// <summary>
        /// One row per passage, the most the table can hold: its key is (map, element, destination
        /// map, destination cell), and two catalogues can name the very same passage. The client's
        /// own graph repeats most of the 2.73 dump (3,739 of 3.8.2.5's 6,448 rows have a 2.73 row's
        /// key), and a second insert of a key would cancel the whole import. The row switched on is
        /// the one kept -- an element has one at most --, else the first catalogue's, whose status
        /// says why it is off.
        /// </summary>
        internal static List<ImportRow> OnePerPassage(IReadOnlyList<ImportRow> rows)
        {
            var at = new Dictionary<(long, int, long, int), int>();
            var kept = new List<ImportRow>(rows.Count);
            foreach (var row in rows)
            {
                var key = (row.Route.SourceMapId, row.Route.ElementId,
                           row.Route.DestinationMapId, row.Route.DestinationCellId);
                if (!at.TryGetValue(key, out int index))
                {
                    at.Add(key, kept.Count);
                    kept.Add(row);
                }
                else if (row.Enabled && !kept[index].Enabled)
                {
                    kept[index] = row;
                }
            }
            return kept;
        }

        private static void LoadFromDatabase()
        {
            var byElement = new Dictionary<(long, int), InteractiveTeleport>();
            var byMap = new Dictionary<long, List<InteractiveTeleport>>();
            var byCell = new Dictionary<(long, int), InteractiveTeleport>();
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT SourceMapId,ElementId,SourceCellId,GfxId,InteractiveType,SkillId,
                       DestinationMapId,DestinationCellId,SourceVersion,Confidence,Criterion
                FROM InteractiveTeleports WHERE Enabled=1 ORDER BY SourceMapId,ElementId;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var route = new InteractiveTeleport
                {
                    SourceMapId = reader.GetInt64(0), ElementId = reader.GetInt32(1),
                    SourceCellId = reader.GetInt32(2), GfxId = reader.GetInt32(3),
                    InteractiveType = reader.GetInt32(4), SkillId = reader.GetInt32(5),
                    DestinationMapId = reader.GetInt64(6), DestinationCellId = reader.GetInt32(7),
                    SourceVersion = reader.GetString(8), Confidence = reader.GetString(9),
                    Criterion = reader.GetString(10)
                };
                if (!byElement.TryAdd((route.SourceMapId, route.ElementId), route))
                    throw new InvalidOperationException(
                        $"Two active teleports for {route.SourceMapId}/{route.ElementId}.");
                if (!byMap.TryGetValue(route.SourceMapId, out var list))
                    byMap.Add(route.SourceMapId, list = new List<InteractiveTeleport>());
                list.Add(route);
                if (!byCell.TryAdd((route.SourceMapId, route.SourceCellId), route))
                    throw new InvalidOperationException(
                        $"Two Teleport routes for {route.SourceMapId}/{route.SourceCellId}.");
            }

            AplicarLosNuestros(byElement, byMap, byCell);
            AddRaidPassages(byElement, byMap, byCell);
            AddGuildHallDoors(byElement, byMap, byCell);
            AddFloorPassages(byCell);
            LeaveTheTempleToToday(byElement, byMap, byCell);
            LeaveTheStatuesToTheirWays(byElement, byMap, byCell);
            LeaveTheirWaysToTheTowerAndTheTemple(byElement, byMap, byCell);

            // Persisted rows and authored overrides may predate the house catalogue.
            // Enforce ownership on the final indexes as well as during catalogue import.
            foreach (var route in byElement.Values.Where(r => IsHouse(r.SourceMapId, r.ElementId)).ToArray())
            {
                byElement.Remove((route.SourceMapId, route.ElementId));
                if (byMap.TryGetValue(route.SourceMapId, out var routes)) routes.Remove(route);
                if (byCell.TryGetValue((route.SourceMapId, route.SourceCellId), out var onCell)
                    && ReferenceEquals(onCell, route)) byCell.Remove((route.SourceMapId, route.SourceCellId));
                Console.WriteLine($"[Teleport] {route.SourceMapId}/{route.ElementId} left to the house handler.");
            }

            _byElement = byElement;
            _byMap = byMap.ToDictionary(x => x.Key, x => (IReadOnlyList<InteractiveTeleport>)x.Value);
            _byCell = byCell;
        }

        /// <summary>
        /// The passages a person has decided, on top of the 3,815 extracted ones.
        /// </summary>
        /// <remarks>
        /// Without this the editor writes a file nobody reads. The InteractiveTeleports table is
        /// rebuilt every time world.db is remade, so a passage added there disappears
        /// on the next regeneration without a word; that is why ours lives in
        /// content/interactives/teleports.json and is laid ON TOP at start.
        ///
        /// It is replaced per element, not added: an element is a door and a door leads to one
        /// place. And if our version changes the origin cell, the old entry has to be removed
        /// from the per-cell index or two routes remain for the same cell and the start blows up,
        /// which is exactly what the exception above checks.
        /// </remarks>
        private static void AplicarLosNuestros(Dictionary<(long, int), InteractiveTeleport> byElement,
                                               Dictionary<long, List<InteractiveTeleport>> byMap,
                                               Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            var nuestros = TeleportContent.Load(Paths.ContentFile(TeleportContent.AuthoredFile),
                                                mensaje => Console.WriteLine("[Teleports] " + mensaje));

            int puestos = 0;
            int quitados = 0;

            void Descolgar(long mapa, int elemento)
            {
                if (!byElement.TryGetValue((mapa, elemento), out var vieja)) return;

                byElement.Remove((mapa, elemento));
                if (byMap.TryGetValue(mapa, out var lista)) lista.RemoveAll(r => r.ElementId == elemento);

                // Only if the cell still points to THIS route: two elements can share a
                // cell and deleting blindly would wipe out the other's.
                if (byCell.TryGetValue((mapa, vieja.SourceCellId), out var enLaCasilla) &&
                    ReferenceEquals(enLaCasilla, vieja))
                {
                    byCell.Remove((mapa, vieja.SourceCellId));
                }
            }

            foreach (var key in nuestros.ErasedKeys)
            {
                Descolgar(key.SourceMapId, (int)key.ElementId);
                quitados++;
            }

            static InteractiveTeleport Route(Passage passage) => new()
            {
                SourceMapId = passage.SourceMapId,
                ElementId = (int)passage.ElementId,
                NpcId = passage.NpcId,
                SourceCellId = passage.SourceCell,
                GfxId = passage.GfxId,
                InteractiveType = passage.InteractiveType,
                SkillId = passage.SkillId,
                MarkerSkills = passage.MarkerSkills,
                DestinationMapId = passage.DestinationMapId,
                DestinationCellId = passage.DestinationCell,
                AllowBorderLanding = passage.AllowBorderLanding,
                Criterion = passage.Criterion ?? "",
                InsteadMapId = passage.InsteadMapId,
                InsteadCellId = passage.InsteadCell,
                InsteadWhen = passage.InsteadWhen ?? "",
                Refusal = passage.Refusal,
                RefusalType = passage.RefusalType,
                Fare = passage.Fare,
                SourceVersion = "Jondo Studio",
                Confidence = "authored",
            };

            // A row of another client version: a map, the NPC or the element it names is not in this world
            // (the Source of client 3.8 on a 3.6 base). It is left out, and all of them named in one line;
            // an element's other rows still lead. Nothing read at all (a base without maps, templates or
            // elements) judges nothing.
            var templates = NpcTemplateIds(nuestros.Rows.Any(r => r.Value.Value.NpcId != 0));
            var absent = new List<string>();
            bool InThisWorld(Passage passage)
            {
                var maps = MapManager.Maps;
                bool Here(long map) => map == 0 || maps.Count == 0 || maps.ContainsKey(map);
                bool present = Here(passage.SourceMapId) && Here(passage.DestinationMapId) && Here(passage.InsteadMapId) &&
                               (passage.NpcId == 0 || templates.Count == 0 || templates.Contains(passage.NpcId)) &&
                               (passage.NpcId != 0 || Interactives.ElementsOf(passage.SourceMapId).Count == 0 ||
                                Interactives.ElementsOf(passage.SourceMapId).Any(e => e.Id == passage.ElementId));
                if (!present) absent.Add($"{passage.SourceMapId}/{passage.ElementId}->{passage.DestinationMapId}");
                return present;
            }

            foreach (var fila in nuestros.Rows)
            {
                var filas = new[] { fila.Value.Value }.Concat(fila.Value.Value.Alternatives ?? Array.Empty<Passage>())
                    .Where(InThisWorld).ToList();
                if (filas.Count == 0) continue;
                var passage = filas[0];
                int elemento = (int)passage.ElementId;

                var ruta = Route(passage);

                // The element's further rows, each with its criterion: the first that holds leads.
                var cola = ruta;
                foreach (var otra in filas.Skip(1))
                {
                    cola.Otherwise = Route(otra);
                    cola = cola.Otherwise;
                }

                Descolgar(ruta.SourceMapId, elemento);
                byElement[(ruta.SourceMapId, ruta.ElementId)] = ruta;

                if (!byMap.TryGetValue(ruta.SourceMapId, out var lista))
                {
                    byMap.Add(ruta.SourceMapId, lista = new List<InteractiveTeleport>());
                }

                lista.Add(ruta);

                // Another element on the same cell is left without its per-cell shortcut, and that is
                // right: the one that rules is the one decided by hand.
                // An actor's cell can be unwalkable: Incarnam's portal stands on 430. Only its
                // dialogue may take the passage; it is neither an iwo target nor a floor trigger.
                if (ruta.NpcId == 0) byCell[(ruta.SourceMapId, ruta.SourceCellId)] = ruta;
                puestos++;
            }

            if (puestos > 0 || quitados > 0)
            {
                Console.WriteLine($"[Teleports] {puestos} passage(s) placed by hand and {quitados} removed, " +
                                  "from content/interactives/teleports.json.");
            }
            if (absent.Count > 0)
            {
                Console.WriteLine($"[Teleports] {absent.Count} passage(s) left out, a map, NPC or element of theirs " +
                                  $"is not in this world: {string.Join(", ", absent)}.");
            }
        }

        /// <summary>
        /// The NPC templates of this world, when some passage is an NPC's; none if not needed or if the
        /// table cannot be read (a test base without it), and then no NPC is judged absent.
        /// </summary>
        private static HashSet<long> NpcTemplateIds(bool needed)
        {
            var ids = new HashSet<long>();
            if (!needed) return ids;
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Id FROM NpcTemplates;";
                using var reader = command.ExecuteReader();
                while (reader.Read()) ids.Add(reader.GetInt64(0));
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[Teleports] The NPC templates could not be read: {ex.Message}");
                ids.Clear();
            }
            return ids;
        }

        /// <summary>
        /// The guild raids' lifts and floor passages, read off the client's maps (GuildRaidPassages):
        /// the world's data has no route between those floors. A route the data already has wins.
        /// </summary>
        private static void AddRaidPassages(Dictionary<(long, int), InteractiveTeleport> byElement,
                                            Dictionary<long, List<InteractiveTeleport>> byMap,
                                            Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            int added = 0;
            foreach (var route in GuildRaidPassages.Derive())
            {
                if (byElement.ContainsKey((route.SourceMapId, route.ElementId))) continue;
                if (MapManager.GetMapInfo(route.DestinationMapId) == null) continue;
                byElement[(route.SourceMapId, route.ElementId)] = route;
                if (!byMap.TryGetValue(route.SourceMapId, out var list))
                    byMap.Add(route.SourceMapId, list = new List<InteractiveTeleport>());
                list.Add(route);
                byCell.TryAdd((route.SourceMapId, route.SourceCellId), route);
                added++;
            }
            if (added > 0) Console.WriteLine($"[Teleports] {added} guild raid lift(s) and passage(s) between floors.");
        }

        /// <summary>
        /// The guild halls' doors (GuildHalls.Doors): the street's into the Function Room and the
        /// rooms' between them, declared with the skill 184 the capture's jss gives them. A route
        /// the data already has wins.
        /// </summary>
        private static void AddGuildHallDoors(Dictionary<(long, int), InteractiveTeleport> byElement,
                                              Dictionary<long, List<InteractiveTeleport>> byMap,
                                              Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            int added = 0;
            foreach (var route in GuildHalls.Doors())
            {
                if (byElement.ContainsKey((route.SourceMapId, route.ElementId))) continue;
                if (MapManager.GetMapInfo(route.DestinationMapId) == null) continue;
                if (Interactives.ByElementId(route.SourceMapId, route.ElementId).Id == 0) continue;
                // The hall's own zaap is no door: Bonta's 540446 (217055492) was paired, inferred, with
                // the street, where the official server opens the zaap list on it (type 16, skill 114).
                if (Interactives.ZaapElements(route.SourceMapId).Any(z => z.Id == route.ElementId)) continue;
                byElement[(route.SourceMapId, route.ElementId)] = route;
                if (!byMap.TryGetValue(route.SourceMapId, out var list))
                    byMap.Add(route.SourceMapId, list = new List<InteractiveTeleport>());
                list.Add(route);
                byCell.TryAdd((route.SourceMapId, route.SourceCellId), route);
                added++;
            }
            if (added > 0) Console.WriteLine($"[Teleports] {added} guild hall door(s).");
        }

        /// <summary>
        /// The floor passages (<see cref="FloorPassages"/>): cells that move whoever stops on
        /// them, with no element.
        /// </summary>
        /// <remarks>
        /// Only in the index by cell, which is what WorldMoveHandler asks when a walk ends; not by
        /// element nor by map, so nothing is declared to the client for them. A cell that already
        /// has an element's passage keeps it: the element is what the map shows. And one leading to
        /// a map the world does not have is left out, as Validate leaves out an element's.
        /// </remarks>
        private static void AddFloorPassages(Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            Action<string> report = message => Console.WriteLine("[Teleports] " + message);
            string authoredFile = Paths.ContentFile(FloorPassages.AuthoredFile);
            int authored = AddFloorPassages(byCell, FloorPassages.Load(authoredFile, report),
                                            "authored", loud: true);
            // The doors of the mazes, whose rooms are a grid; before the graph's, which has two of each room's four.
            authored += AddFloorPassages(byCell, MazeDoors.All.SelectMany(maze => maze.Passages()).ToList(), "authored", loud: true);
            // Then the 2.73 graph's, the dungeons' and caves' stairs and holes: an authored one or an
            // element's passage on the same cell wins, and the cells the authored file removes --
            // a place rebuilt since -- keep none.
            var removed = FloorPassages.LoadRemoved(authoredFile, report);
            var fromGraph = FloorPassages.Load(Paths.WorldGraphFloorPassagesJson, report)
                                         .Where(p => !removed.Contains((p.SourceMapId, p.SourceCell)))
                                         .ToList();
            int graph = AddFloorPassages(byCell, fromGraph, "graph-2.73-approx", loud: false);

            if (authored + graph > 0)
                Console.WriteLine($"[Teleports] {authored} floor passage(s) from content/interactives/floor_passages.json, " +
                                  $"{graph} from the 2.73 world graph.");
        }

        private static int AddFloorPassages(Dictionary<(long, int), InteractiveTeleport> byCell,
                                            IReadOnlyList<FloorPassage> passages, string confidence, bool loud)
        {
            int added = 0;
            foreach (var floor in passages)
            {
                byCell.TryGetValue((floor.SourceMapId, floor.SourceCell), out var there);
                // Floor passages that each ask for a criterion share the cell: the first one that
                // holds leads. An element's passage, or one open to anybody, keeps the cell.
                bool chained = there != null && there.SourceVersion == "floor" &&
                               there.Criterion.Length > 0 && !string.IsNullOrEmpty(floor.Criterion);
                if (there != null && !chained)
                {
                    if (loud) Console.WriteLine($"[Teleports] Floor passage {floor}: the cell has an element's passage already; left out.");
                    continue;
                }
                if (MapManager.GetMapInfo(floor.DestinationMapId) == null)
                {
                    if (loud) Console.WriteLine($"[Teleports] Floor passage {floor}: the world has no map {floor.DestinationMapId}; left out.");
                    continue;
                }

                var route = new InteractiveTeleport
                {
                    SourceMapId = floor.SourceMapId,
                    SourceCellId = floor.SourceCell,
                    DestinationMapId = floor.DestinationMapId,
                    DestinationCellId = floor.DestinationCell,
                    SourceVersion = "floor",
                    Confidence = confidence,
                    Criterion = floor.Criterion ?? "",
                };
                if (chained)
                {
                    var last = there!;
                    while (last.Otherwise != null) last = last.Otherwise;
                    last.Otherwise = route;
                }
                else
                {
                    byCell[(floor.SourceMapId, floor.SourceCell)] = route;
                }
                added++;
            }
            return added;
        }
    }
}
