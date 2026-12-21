using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Gates that open while characters stand on every one of their plates, and shut again a
    /// while later (content/maps/gates.json).
    /// </summary>
    /// <remarks>
    /// The wabbits' tic-tac-toe room under the Cawotte island, «Viaje al centro del wabbit»: «il
    /// vous faut être 3 minimum pour ouvrir la grille et ces 3 personnes doivent en être au même
    /// point ou plus loin que vous dans ces quêtes. Placez les personnages sur les dalles marquées
    /// d'un point violet», then «si vous ne lui parlez pas avant que la grille se referme, lorsque
    /// la grille se refermera votre personnage sera remis à l'extérieur de la grille» (Dofus pour
    /// les noobs).
    ///
    /// A shut gate is the map as the client draws it: its cells are not walkable in the client's
    /// own map data. Opening it is the jqx the client keeps for map obstacles, a list of
    /// jrg { f1: state, f2: cell } -- read in the client (enq, the map's cell service): each
    /// entry sets its cell's «mov» to (state == 0), so 0 opens a cell and 1 shuts it. The jss
    /// carries the same list in its f3 for whoever comes onto the map while it stands open.
    ///
    /// The gate's own elements are drawn only with a placement (f15), as the abyssal base's
    /// doors: INFERRED, 1 for open, the absence of a state for shut. How long it stays open is
    /// not measured: INFERRED, thirty seconds, as long as an abyssal door.
    ///
    /// A gate with a lever opens on the lever, not on the last plate: Henual's tile rooms,
    /// «De fil en aiguille» (1585), «5 personnages se placent sur les dalles afin de reproduire la
    /// forme faite par les tonneaux et un personnage actionne le levier» (Dofus pour les noobs).
    /// Its plates are the room's slabs and its shape the barrels' cells; the lever opens it only
    /// when the slabs held at that moment are the shape moved as a whole onto them
    /// (<see cref="Reproduces"/>).
    /// </remarks>
    public static class PlateGates
    {
        public const string AuthoredFile = "maps/gates.json";

        /// <summary>An open gate's elements (INFERRED); 0 is the element as its map draws it.</summary>
        public const int Open = 1;

        public sealed class Gate
        {
            public long MapId { get; init; }

            /// <summary>The gate's own elements, drawn open or shut.</summary>
            public int[] Elements { get; init; } = Array.Empty<int>();

            /// <summary>The cells the gate stands on: walkable only while it is open.</summary>
            public int[] Obstacles { get; init; } = Array.Empty<int>();

            /// <summary>
            /// The plates, each wanting a character on it at once; for a gate with a <see cref="Shape"/>,
            /// the slabs the shape is laid on.
            /// </summary>
            public int[] Plates { get; init; } = Array.Empty<int>();
            public long RemoteMap { get; init; }
            public int[] RemotePlates { get; init; } = Array.Empty<int>();

            // The rope holders below and the helpers above have to be present
            // together. A reconnect must not let one character hold two places.
            internal bool Covered(IEnumerable<(long Map, int Cell, long Character)> people)
            {
                var occupied = people.Where(p => p.Character > 0).GroupBy(p => p.Character)
                    .Where(g => g.Count() == 1).Select(g => g.Single())
                    .Select(p => (p.Map, p.Cell)).ToHashSet();
                return RemoteMap > 0 && RemoteMap != MapId && RemotePlates.Length > 0
                    && Plates.All(c => occupied.Contains((MapId, c)))
                    && RemotePlates.All(c => occupied.Contains((RemoteMap, c)));
            }

            /// <summary>Optional individual requirements in the same order as Plates.</summary>
            public string[] PlateCriteria { get; init; } = Array.Empty<string>();
            public string MarkCriterion { get; init; } = "";

            internal bool Accepts(int cell, Func<string, bool> met)
            {
                int index = Array.IndexOf(Plates, cell);
                if (index < 0 || (Criterion.Length != 0 && !met(Criterion))) return false;
                return PlateCriteria.Length == 0 || (PlateCriteria.Length == Plates.Length
                    && !string.IsNullOrWhiteSpace(PlateCriteria[index]) && met(PlateCriteria[index]));
            }

            /// <summary>The element that opens it, or 0 when the plates open it on their own.</summary>
            public int Lever { get; init; }

            /// <summary>
            /// The cells whose figure the characters on the plates must make, moved as a whole (no
            /// turn, no mirror) onto the plates: Henual's barrels. Empty: every plate, as it stands.
            /// </summary>
            public int[] Shape { get; init; } = Array.Empty<int>();

            /// <summary>The elements drawn open or shut, when not all of them: a passage stays as its map draws it.</summary>
            public int[]? Drawn { get; init; }

            /// <summary>The mark (Ue) whoever is on its map when it opens keeps, or 0.</summary>
            public int Marks { get; init; }

            /// <summary>What each character on a plate has to meet to count, or empty for anybody.</summary>
            public string Criterion { get; init; } = "";

            /// <summary>What the character working the lever must meet, independently of the plates.</summary>
            public string LeverCriterion { get; init; } = "";

            /// <summary>The cells behind the gate, its own included.</summary>
            public int[] Inside { get; init; } = Array.Empty<int>();

            /// <summary>Where whoever is caught behind it when it shuts is put back.</summary>
            public int Outside { get; init; }

            /// <summary>Who may stay behind it when it shuts: whoever meets this; empty for nobody.</summary>
            public string Stays { get; init; } = "";

            public TimeSpan OpenFor { get; init; } = TimeSpan.FromSeconds(30);

            /// <summary>
            /// The information message (type, id) the whole server reads when it opens, or null:
            /// the Kralamoure's «Les portes de l'Antre du Kralamoure Géant se sont ouvertes».
            /// </summary>
            public (int Type, int Id)? Announce { get; init; }

            /// <summary>
            /// Whether its elements are drawn open or shut. Not the Kralamoure's: drawn with a
            /// state its element stopped being clickable in the client -- the gate opened and no
            /// click came any more --, so it keeps its map drawing and the passage itself refuses
            /// while it is shut (<see cref="MayPass"/>).
            /// </summary>
            public bool DrawsState { get; init; } = true;
        }

        private static Dictionary<long, Gate>? _gates;
        // A map can hold one gate per quest line sharing the same lever and elements (Bonta 263 and
        // Brakmar 330 at 214434824): every variant is kept, and the one last opened answers On().
        private static Dictionary<long, List<Gate>> _variants = new();
        private static readonly Dictionary<long, Gate> _opened = new();
        private static readonly object _lock = new();
        private static readonly Dictionary<long, DateTime> _openUntil = new();

        /// <summary>For a content reload: read the file again, and forget the gates left open.</summary>
        public static void Forget()
        {
            LinkedPlateCircuits.Forget();
            VictoryRespawnGates.Forget();
            lock (_lock)
            {
                _gates = null;
                _variants = new();
                _opened.Clear();
                _openUntil.Clear();
            }
        }

        public static Gate? On(long mapId)
        {
            var gates = Load();
            lock (_lock)
                if (_opened.TryGetValue(mapId, out var opened)) return opened;
            return gates.TryGetValue(mapId, out var gate) ? gate : null;
        }

        /// <summary>Every gate of the map, the first loaded first.</summary>
        public static IReadOnlyList<Gate> AllOn(long mapId)
        {
            Load();
            lock (_lock)
                return _variants.TryGetValue(mapId, out var all) ? all : On(mapId) is { } one ? [one] : [];
        }

        public static bool IsOpen(long mapId)
        {
            lock (_lock) return _openUntil.TryGetValue(mapId, out var until) && until > DateTime.UtcNow;
        }

        /// <summary>Whether that element is a gate's, drawn open or shut.</summary>
        public static bool IsGateElement(long mapId, int elementId)
            => On(mapId) is { } gate && gate.Elements.Contains(elementId) || LinkedPlateCircuits.IsGateElement(mapId, elementId) || VictoryRespawnGates.IsGateElement(mapId, elementId);

        public static int StateOf(long mapId) => IsOpen(mapId) && On(mapId) is { DrawsState: true } ? Open : 0;

        /// <summary>That element's state: open only if the gate is and the element is one it draws.</summary>
        public static int StateOf(long mapId, int elementId)
            => VictoryRespawnGates.TryState(mapId, elementId, out int victory) ? victory
                : LinkedPlateCircuits.TryState(mapId, elementId, out int linked) ? linked
                : On(mapId) is { } gate && DrawnOf(gate).Contains(elementId) ? StateOf(mapId) : 0;

        private static int[] DrawnOf(Gate gate)
            => !gate.DrawsState ? Array.Empty<int>() : gate.Drawn ?? gate.Elements;

        /// <summary>Whether that element is the lever of its map's gate.</summary>
        public static bool IsLever(long mapId, int elementId)
            => elementId != 0 && On(mapId) is { } gate && gate.Lever == elementId;

        /// <summary>
        /// Whether the plates held make the gate's figure: with a <see cref="Gate.Shape"/>, the held
        /// plates are exactly the shape moved by one offset on the map's grid -- no plate missing,
        /// none more (INFERRED: a character on another slab spoils the figure) --; without one,
        /// every plate held.
        /// </summary>
        public static bool Reproduces(Gate gate, IEnumerable<int> held)
        {
            var plates = held.Where(gate.Plates.Contains).ToHashSet();
            if (gate.Shape.Length == 0) return plates.Count == gate.Plates.Length;
            var shape = gate.Shape.Distinct().Select(MapGeometry.CellToPoint).ToArray();
            if (plates.Count != shape.Length) return false;
            var points = plates.Select(MapGeometry.CellToPoint).ToHashSet();
            // The figure's first point lands on some held plate; the rest follow by the same offset.
            foreach (var (x, y) in points)
            {
                int dx = x - shape[0].X, dy = y - shape[0].Y;
                if (shape.All(p => points.Contains((p.X + dx, p.Y + dy)))) return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a passage lets through: anything but a shut gate's own element. The
        /// Kralamoure's gate is itself the way into its lair, and only while it stands open.
        /// </summary>
        public static bool MayPass(long mapId, int elementId)
            => VictoryRespawnGates.IsGateElement(mapId, elementId)
                ? VictoryRespawnGates.MayPass(mapId, elementId)
                : LinkedPlateCircuits.IsGateElement(mapId, elementId)
                ? LinkedPlateCircuits.MayPass(mapId, elementId)
                : !IsGateElement(mapId, elementId) || IsOpen(mapId);

        public static Task TellShutAsync(GameSession session, long mapId)
            => session.SendAsync(new Jondo.Unity.Protocol.Game.TextInformationEvent(
                Jondo.Unity.Protocol.Game.TextInformationType.TextInformationMessage, InfoMessages.FreeText,
                [Handlers.CommandTexts.Get(session.State.Language, On(mapId) is { Lever: not 0 } ? "gate.lever" : "gate.shut")]));

        /// <summary>
        /// A gate's lever pulled: it opens if the others on the map stand on its plates in its
        /// figure; otherwise the puller hears that nothing gave. The puller himself never counts as
        /// on a plate (INFERRED: «un personnage actionne le levier» is one more than those on the
        /// slabs). False when that element is no gate's lever.
        /// </summary>
        public static async Task<bool> PulledAsync(GameSession puller, long mapId, int elementId)
        {
            var levers = AllOn(mapId).Where(g => g.Lever != 0 && g.Lever == elementId).ToList();
            if (levers.Count == 0) return false;
            // With several gates on one lever, the first whose puller and plates qualify opens.
            foreach (var gate in levers)
                if (await TriesAsync(puller, mapId, gate)) return true;
            await TellShutAsync(puller, mapId);
            return true;
        }

        /// <summary>True when the pull opened the gate (or found it open).</summary>
        private static async Task<bool> TriesAsync(GameSession puller, long mapId, Gate gate)
        {
            using (SessionContext.Push(puller))
                if (gate.LeverCriterion.Length > 0 && !PlayerCriteria.Met(gate.LeverCriterion, mapId))
                {
                    return false;
                }
            if (IsOpen(mapId)) return true;

            var held = new Dictionary<int, string>();
            foreach (var session in SessionRegistry.OnMap(mapId))
            {
                if (session.State.CharacterId == puller.CharacterId || session.State.IsInFight) continue;
                int at = session.State.CellId;
                if (!gate.Plates.Contains(at) || held.ContainsKey(at)) continue;
                bool counts;
                using (SessionContext.Push(session))
                    counts = gate.Accepts(at, condition => PlayerCriteria.Met(condition, mapId));
                if (counts) held[at] = session.State.CharacterName;
            }

            if (!Reproduces(gate, held.Keys))
            {
                Console.WriteLine($"[PlateGates] The lever of {mapId} gives nothing: plates held {string.Join(", ", held.Keys.OrderBy(c => c))}.");
                return false;
            }
            await OpenAsync(gate, $"its lever, with {string.Join(", ", held.Values)} on its plates");
            return true;
        }

        /// <summary>
        /// A character has stopped on a cell: on the last free plate, with everybody on the plates
        /// meeting the gate's criterion, the gate opens.
        /// </summary>
        public static async Task SteppedAsync(long mapId, int cell)
        {
            // Either floor can be the last one filled.
            foreach (var linked in Load().Values)
            {
                if (linked.RemoteMap == 0 || linked.Lever != 0) continue;
                if (!(mapId == linked.MapId && linked.Plates.Contains(cell))
                    && !(mapId == linked.RemoteMap && linked.RemotePlates.Contains(cell))) continue;
                if (IsOpen(linked.MapId)) continue;
                var present = new List<(long Map, int Cell, long Character)>();
                foreach (long floor in new[] { linked.MapId, linked.RemoteMap })
                foreach (var player in SessionRegistry.OnMap(floor))
                {
                    if (player.State.IsInFight || !player.IsInWorld || player.MapId != floor) continue;
                    int at = player.State.CellId;
                    using var context = SessionContext.Push(player);
                    if (floor == linked.MapId && !linked.Accepts(at, condition => PlayerCriteria.Met(condition, floor))) continue;
                    present.Add((floor, at, player.State.CharacterId));
                }
                if (linked.Covered(present)) await OpenAsync(linked, "both floors occupied");
            }
            if (On(mapId) is not { } gate || gate.RemoteMap != 0 || gate.Lever != 0 || !gate.Plates.Contains(cell) || IsOpen(mapId)) return;

            var standing = new Dictionary<int, string>();
            foreach (var session in SessionRegistry.OnMap(mapId))
            {
                int at = session.State.CellId;
                if (!gate.Plates.Contains(at) || standing.ContainsKey(at)) continue;
                if (session.State.IsInFight) continue;
                bool counts;
                using (SessionContext.Push(session))
                    counts = gate.Accepts(at, condition => PlayerCriteria.Met(condition, mapId))
                        && (mapId != KwismasPrison.Hall || KwismasPrison.MeetsPlate(session, at));
                if (counts) standing[at] = session.State.CharacterName;
            }

            if (standing.Count < gate.Plates.Length) return;

            await OpenAsync(gate, $"{string.Join(", ", standing.Values)} on its plates");
        }

        /// <summary>
        /// Opens a gate without asking for its plates: the staff's way past a gate that wants a
        /// group. False when the map has no gate, or its gate is already open.
        /// </summary>
        public static async Task<bool> ForceOpenAsync(long mapId, string? by = null)
        {
            if (On(mapId) is not { } gate) return false;
            return await OpenAsync(gate, by == null ? "forced open by staff" : $"forced open by {by}");
        }

        /// <summary>Claims the open window once, then shows and announces it and schedules its close.</summary>
        private static async Task<bool> OpenAsync(Gate gate, string cause)
        {
            DateTime expires;
            lock (_lock)
            {
                if (_openUntil.TryGetValue(gate.MapId, out var until) && until > DateTime.UtcNow) return false;
                _openUntil[gate.MapId] = expires = DateTime.UtcNow + gate.OpenFor;
                _opened[gate.MapId] = gate;
            }

            Console.WriteLine($"[PlateGates] The gate of {gate.MapId} opens: {cause}.");
            await ShowAsync(gate, open: true);
            if (gate.Marks != 0)
                foreach (var session in SessionRegistry.OnMap(gate.MapId))
                {
                    if (session.State.IsInFight) continue;
                    if (gate.MarkCriterion.Length > 0)
                    {
                        // A ritual can also reward a bystander. Do not wait on another player's
                        // turn while holding the last plate holder's turn.
                        if (session.HasTransport) _ = MarkParticipantAsync(gate, session);
                    }
                    else if (session.State.ElementsUsed.Add(gate.Marks))
                        DatabaseManager.RememberElement(session.State.CharacterId, gate.Marks);
                }
            if (gate.Announce is { } announce)
            {
                await SessionRegistry.SendToAsync(SessionRegistry.InWorld(), new TextInformationEvent((TextInformationType)announce.Type, announce.Id, []));
            }
            _ = ShutLaterAsync(gate, expires);
            return true;
        }

        private static async Task ShutLaterAsync(Gate gate, DateTime expires)
        {
            try
            {
                await Task.Delay(gate.OpenFor + TimeSpan.FromMilliseconds(200));
                lock (_lock)
                {
                    if (_openUntil.GetValueOrDefault(gate.MapId) != expires) return;
                    _openUntil.Remove(gate.MapId);
                }
                await ShowAsync(gate, open: false);
                Console.WriteLine($"[PlateGates] The gate of {gate.MapId} shuts.");

                foreach (var session in SessionRegistry.OnMap(gate.MapId))
                {
                    if (session.State.IsInFight) continue;
                    if (!gate.Inside.Contains(session.State.CellId)) continue;
                    using var turn = await session.EnterTurnAsync();
                    using (SessionContext.Push(session))
                    {
                        if (IsOpen(gate.MapId) || !session.IsInWorld || session.State.IsInFight || session.MapId != gate.MapId || !gate.Inside.Contains(session.State.CellId)) continue;
                        if (gate.Stays.Length > 0 && PlayerCriteria.Met(gate.Stays, gate.MapId)) continue;
                        Console.WriteLine($"[PlateGates] {session.State.CharacterName} is put back outside the gate of {gate.MapId}.");
                        await Handlers.TeleportHandler.ToMapAsync(session, gate.MapId, gate.Outside);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PlateGates] The gate of {gate.MapId}: {ex.Message}");
            }
        }

        private static async Task ShowAsync(Gate gate, bool open)
        {
            if (gate.Obstacles.Length > 0)
            {
                var state = open ? MapObstacleState.ObstacleOpened : MapObstacleState.ObstacleClosed;
                await SessionRegistry.BroadcastToMapAsync(gate.MapId, new MapObstacleUpdateEvent(gate.Obstacles.Select(cell => new MapObstacle(cell, state)).ToArray()));
            }

            foreach (int elementId in DrawnOf(gate))
            {
                var element = Interactives.ByElementId(gate.MapId, elementId);
                if (element.Id == 0) continue;
                await SessionRegistry.BroadcastToMapAsync(gate.MapId, new StatedElementUpdatedEvent(new(element.Id, element.Cell, open ? Open : 0, false)));
            }
        }

        private static async Task MarkParticipantAsync(Gate gate, GameSession session)
        {
            try
            {
                using var turn = await session.EnterTurnAsync();
                using var context = SessionContext.Push(session);
                if (!session.IsInWorld || session.State.IsInFight || session.MapId != gate.MapId
                    || !PlayerCriteria.Met(gate.MarkCriterion, gate.MapId)) return;
                if (session.State.ElementsUsed.Add(gate.Marks))
                    DatabaseManager.RememberElement(session.State.CharacterId, gate.Marks);
                await Quests.AfterObjectivesAsync(session);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PlateGates] Failed to credit ritual on {gate.MapId}: {ex.Message}");
            }
        }

        private static Dictionary<long, Gate> Load()
        {
            lock (_lock)
            {
                if (_gates != null) return _gates;
                var gates = new Dictionary<long, Gate>();
                var variants = new Dictionary<long, List<Gate>>();
                try
                {
                    string path = Paths.ContentFile(AuthoredFile);
                    if (File.Exists(path))
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(path));
                        foreach (var entry in doc.RootElement.GetProperty("gates").EnumerateArray())
                        {
                            var gate = new Gate
                            {
                                MapId = entry.GetProperty("map").GetInt64(),
                                Elements = Ints(entry, "elements"),
                                Obstacles = Ints(entry, "obstacles"),
                                Plates = Ints(entry, "plates"),
                                RemoteMap = entry.TryGetProperty("remoteMap", out var remote) ? remote.GetInt64() : 0,
                                RemotePlates = Ints(entry, "remotePlates"),
                                PlateCriteria = entry.TryGetProperty("plateCriteria", out var conditions)
                                    ? conditions.EnumerateArray().Select(c => c.GetString() ?? "").ToArray() : [],
                                MarkCriterion = Text(entry, "markCriterion"),
                                Lever = entry.TryGetProperty("lever", out var l) ? l.GetInt32() : 0,
                                Shape = Ints(entry, "shape"),
                                Drawn = entry.TryGetProperty("drawn", out _) ? Ints(entry, "drawn") : null,
                                Marks = entry.TryGetProperty("marks", out var m) ? m.GetInt32() : 0,
                                Criterion = Text(entry, "criterion"),
                                LeverCriterion = Text(entry, "leverCriterion"),
                                Inside = Ints(entry, "inside"),
                                Outside = entry.TryGetProperty("outside", out var o) ? o.GetInt32() : 0,
                                Stays = Text(entry, "stays"),
                                OpenFor = TimeSpan.FromSeconds(entry.TryGetProperty("openSeconds", out var s) ? s.GetInt32() : 30),
                                Announce = Ints(entry, "announce") is { Length: 2 } said ? (said[0], said[1]) : null,
                                DrawsState = !entry.TryGetProperty("drawsState", out var ds) || ds.ValueKind != JsonValueKind.False,
                            };
                            if (gate.RemoteMap != 0 || gate.RemotePlates.Length > 0)
                            {
                                if (gate.RemoteMap <= 0 || gate.RemoteMap == gate.MapId || gate.Lever != 0
                                    || gate.RemotePlates.Length == 0 || gate.Plates.Length == 0
                                    || gate.RemotePlates.Distinct().Count() != gate.RemotePlates.Length
                                    || gate.Plates.Distinct().Count() != gate.Plates.Length
                                    || gate.RemotePlates.Concat(gate.Plates).Any(cell => cell is < 0 or >= 560))
                                    throw new InvalidDataException($"Invalid linked plates on map {gate.MapId}");
                            }
                            // A gate shuts cells, or is itself the passage (its elements): the
                            // Kralamoure's has no cell behind it to walk.
                            // A class-specific tap, such as the Pandawa spring, can be
                            // operated by its puller alone. Never load an empty unguarded gate.
                            if (gate.MapId > 0 && (gate.Plates.Length > 0 || (gate.Lever > 0 && !string.IsNullOrWhiteSpace(gate.LeverCriterion))) && (gate.Obstacles.Length > 0 || gate.Elements.Length > 0 || (gate.Marks != 0 && gate.MarkCriterion.Length > 0)))
                            {
                                if (!variants.TryGetValue(gate.MapId, out var list)) variants[gate.MapId] = list = new();
                                list.Add(gate);
                                gates.TryAdd(gate.MapId, gate);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Content] {AuthoredFile} is unreadable: {ex.Message}");
                }
                _gates = gates;
                _variants = variants;
                return gates;
            }
        }

        private static int[] Ints(JsonElement entry, string name)
            => entry.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(x => x.GetInt32()).ToArray()
                : Array.Empty<int>();

        private static string Text(JsonElement entry, string name)
            => entry.TryGetProperty(name, out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
    }
}
