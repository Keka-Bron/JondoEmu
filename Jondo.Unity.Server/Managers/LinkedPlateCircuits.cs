using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// Optional linked plate circuits. No circuit, duration, lever policy or scene state
/// is inferred from legacy gates. Missing content leaves all legacy gates unchanged.
/// </summary>
internal static class LinkedPlateCircuits
{
    internal const string AuthoredFile = "maps/linked_plate_circuits.json";
    internal enum Activation { AnyLever, AllLeversWhileOccupied, SynchronizedLevers }
    internal sealed record Bank(long Map, int Lever, int Skill, int Type, int[] Plates, string Criterion = "");
    internal sealed record Face(long Map, int[] Elements, int[] Drawn, int[] Obstacles, int ClosedState, int OpenState);
    internal sealed record Circuit(string Id, Activation Policy, TimeSpan OpenFor, Bank[] Banks, Face[] Faces, Bank? RemoteLever = null, int SyncSeconds = 0)
    {
        // The Porco mine has two rooms of plates but only one lever, in a third room.
        public Bank[] Controls => RemoteLever is { } lever ? [lever] : Banks;
    }
    internal readonly record struct Presence(Guid Session, long Character, long Map, int Cell, long Revision);

    /// <summary>One shared window and one set of pending controls for all faces.</summary>
    internal sealed class Window
    {
        private readonly object _sync = new();
        private readonly HashSet<(long Map, int Lever)> _controls = new();
        private Presence[] _occupants = [];
        private object? _token;
        private DateTime _until;
        internal bool IsOpen(DateTime now) { lock (_sync) return _until > now; }
        internal DateTime Until { get { lock (_sync) return _until; } }
        internal bool Owns(object token) { lock (_sync) return ReferenceEquals(_token, token); }

        private readonly Dictionary<long, (Presence Puller, DateTime Until)> _signals = new();

        private bool Synchronized(Circuit circuit, long map, Presence[] current, Guid session, DateTime now)
        {
            // Moving away, disconnecting or changing rooms invalidates the earlier signal.
            foreach (var (room, signal) in _signals.ToArray())
                if (now >= signal.Until || !current.Contains(signal.Puller))
                    _signals.Remove(room);
            var here = current.FirstOrDefault(p => p.Session == session && p.Map == map);
            if (here.Character <= 0 || current.Count(p => p.Character == here.Character) != 1) return false;
            _signals[map] = (here, now.AddSeconds(circuit.SyncSeconds));
            if (_signals.Values.Select(s => s.Puller.Character).Distinct().Count() != circuit.Banks.Length)
                return false;
            _signals.Clear();
            return true;
        }

        internal object? Pull(Circuit circuit, long map, int lever, Presence[] current, DateTime now, Guid session = default)
        {
            lock (_sync)
            {
                if (_until > now) return null;
                if (!circuit.Controls.Any(bank => bank.Map == map && bank.Lever == lever)) return null;
                if (circuit.Policy == Activation.SynchronizedLevers)
                {
                    if (!Synchronized(circuit, map, current, session, now)) return null;
                    _until = now + circuit.OpenFor;
                    return _token = new object();
                }
                var slots = circuit.Banks.SelectMany(bank => bank.Plates.Select(cell => (bank.Map, Cell: cell))).ToArray();
                // A single character, even present in a duplicate connection, cannot fill two plates.
                var unique = current.GroupBy(p => p.Character).Where(g => g.Key > 0 && g.Count() == 1).Select(g => g.Single()).ToArray();
                var selected = new List<Presence>();
                foreach (var slot in slots.OrderBy(s => s.Map).ThenBy(s => s.Cell))
                {
                    var on = unique.Where(p => p.Map == slot.Map && p.Cell == slot.Cell).OrderBy(p => p.Character).ToArray();
                    if (on.Length == 0) { _controls.Clear(); _occupants = []; return null; }
                    selected.Add(on[0]);
                }
                var snapshot = selected.ToArray();
                if (!_occupants.SequenceEqual(snapshot)) _controls.Clear();
                _occupants = snapshot;
                _controls.Add((map, lever));
                if (circuit.Policy == Activation.AllLeversWhileOccupied && _controls.Count != circuit.Controls.Length) return null;
                _controls.Clear();
                _occupants = [];
                _until = now + circuit.OpenFor;
                return _token = new object();
            }
        }

        internal bool Expire(object token, DateTime now)
        {
            lock (_sync)
            {
                if (!ReferenceEquals(_token, token) || now < _until) return false;
                _token = null;
                _until = default;
                return true;
            }
        }

        internal void Reset()
        {
            lock (_sync)
            {
                _controls.Clear();
                _signals.Clear();
                _occupants = [];
                _token = null;
                _until = default;
            }
        }
    }

    internal sealed class Entry(Circuit circuit)
    {
        internal Circuit Circuit { get; } = circuit;
        internal Window Window { get; } = new();
        // Serialize the claim, packet publication and close of this circuit only.
        // No other session's turn is acquired, so two pullers cannot deadlock each other.
        internal SemaphoreSlim Turn { get; } = new(1, 1);
    }

    private static readonly object LoadLock = new();
    private static Entry[]? _entries;
    private static Task _reload = Task.CompletedTask;
    internal static void Forget()
    {
        lock (LoadLock)
        {
            var old = _entries;
            _entries = null;
            // ContentReload is synchronous. Queue the close of the old faces, and do not
            // allow a replacement circuit to open before those closing packets finish.
            // Dropping only the cache would leave connected clients drawing an open gate.
            if (old is { Length: > 0 }) _reload = CloseForgottenAsync(_reload, old);
        }
    }
    internal static Task ReloadSettled { get { lock (LoadLock) return _reload; } }
    private static async Task CloseForgottenAsync(Task previous, Entry[] old)
    {
        await Task.Yield(); // never publish from inside the content-cache lock
        await previous;
        foreach (var entry in old)
        {
            await entry.Turn.WaitAsync();
            try
            {
                entry.Window.Reset();
                await ShowAsync(entry.Circuit, false);
            }
            catch (Exception ex) { Console.WriteLine($"[LinkedPlateCircuits] Reload-close {entry.Circuit.Id}: {ex.Message}"); }
            finally { entry.Turn.Release(); }
        }
    }
    private static bool Current(Entry entry) => Load().Contains(entry);
    internal static IEnumerable<Bank> LeversOn(long map) => Load().SelectMany(e => e.Circuit.Controls).Where(b => b.Map == map);
    internal static IEnumerable<Face> FacesOn(long map) => Load().SelectMany(e => e.Circuit.Faces).Where(f => f.Map == map);
    private static Entry? ForFace(long map, int element)
        => Load().SingleOrDefault(e => e.Circuit.Faces.Any(f => f.Map == map && f.Elements.Contains(element)));
    internal static bool IsGateElement(long map, int element) => ForFace(map, element) != null;
    internal static bool MayPass(long map, int element)
        => ForFace(map, element) is not { } entry || entry.Window.IsOpen(DateTime.UtcNow);
    internal static bool TryState(long map, int element, out int state)
    {
        state = 0;
        if (ForFace(map, element) is not { } entry) return false;
        var face = entry.Circuit.Faces.Single(f => f.Map == map && f.Elements.Contains(element));
        if (!face.Drawn.Contains(element)) return false;
        state = entry.Window.IsOpen(DateTime.UtcNow) ? face.OpenState : face.ClosedState;
        return true;
    }
    internal static IReadOnlyList<MapObstacle> Obstacles(long map)
        => Load().SelectMany(entry => entry.Circuit.Faces.Where(face => face.Map == map)
            .SelectMany(face => face.Obstacles.Select(cell => new MapObstacle(cell,
                entry.Window.IsOpen(DateTime.UtcNow) ? MapObstacleState.ObstacleOpened : MapObstacleState.ObstacleClosed)))).ToArray();

    internal static Presence[] ReadOccupants(Circuit circuit, IEnumerable<GameSession> sessions)
    {
        var maps = circuit.Banks.Concat(circuit.Controls).Select(b => b.Map).ToHashSet();
        var result = new List<Presence>();
        foreach (var session in sessions)
        {
            var state = session.State;
            long version = state.PlatePresenceRevision;
            // Socketless sessions and known server-managed bots never count. Test sinks
            // are isolated transports, never a production presence source or admin override.
            if (!session.HasTransport || Bots.SimulatedPlayers.IsSimulated(session.AccountId)
                || !session.IsAuthenticated || !session.IsInWorld || session.CharacterId <= 0
                || !SessionRegistry.StandsOnTheMap(session) || state.PendingMovementMapId != 0
                || state.PendingMovementCellId >= 0 || !maps.Contains(session.MapId)) continue;
            var here = new Presence(session.Id, session.CharacterId, session.MapId, state.CellId, version);
            if (state.PlatePresenceRevision == version) result.Add(here);
        }
        return result.ToArray();
    }

    internal static async Task<bool> TryUseAsync(GameSession puller, long map, int element)
    {
        await ReloadSettled;
        var entry = Load().SingleOrDefault(e => e.Circuit.Controls.Any(b => b.Map == map && b.Lever == element));
        if (entry == null) return false;
        var bank = entry.Circuit.Controls.Single(b => b.Map == map && b.Lever == element);
        // The caller has already resolved the real map/element/skill instance.
        await puller.SendAsync(InteractiveUseMessages.Started(puller, element, bank.Skill));
        try
        {
            await entry.Turn.WaitAsync();
            try
            {
                if (!Current(entry) || !ReloadSettled.IsCompleted) return true;
                var sessions = SessionRegistry.All();
                var present = ReadOccupants(entry.Circuit, sessions);
                if (puller.MapId != map || !sessions.Contains(puller) || !present.Any(p => p.Session == puller.Id))
                    return true;
                // Take a second stable collection: moving, entering a fight, changing a map
                // or leaving and returning invalidates a saved first-control signal.
                var again = ReadOccupants(entry.Circuit, sessions);
                if (!present.OrderBy(p => p.Session).SequenceEqual(again.OrderBy(p => p.Session))) return true;
                if (bank.Criterion.Length > 0 && !PlayerCriteria.Met(bank.Criterion, map)) return true;
                var token = entry.Window.Pull(entry.Circuit, map, element, again, DateTime.UtcNow, puller.Id);
                if (token != null)
                {
                    // Own the expiration before sending anything. Normal map fan-out isolates
                    // socket failures, and even an unexpected publication exception must not
                    // prevent the eventual close of this already claimed window.
                    _ = CloseLaterAsync(entry, token);
                    await ShowAsync(entry.Circuit, true);
                }
                else if (!entry.Window.IsOpen(DateTime.UtcNow))
                    await puller.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage, InfoMessages.FreeText,
                        [Handlers.CommandTexts.Get(puller.State.Language, "gate.lever")]));
            }
            finally { entry.Turn.Release(); }
        }
        finally
        {
            // Each successful or refused pull frees the same native lever for another click.
            var native = Interactives.ByElementId(map, element);
            if (puller.MapId == map && native.Id != 0)
            {
                await puller.SendAsync(InteractiveUseMessages.Ended(element));
                await puller.SendAsync(new StatedElementUpdatedEvent(new(element, native.Cell, (int)ResourceState.Full, true)));
                // The native decor has a registry row without actions. Preserve the circuit's
                // advertised skill, instead of replacing it with that empty decoration row.
                await puller.SendAsync(new InteractiveElementUpdatedEvent(MapInteractiveMessages.Declaration(
                    element, bank.Type, [new(bank.Skill, Interactives.SkillInstanceOf(element), null)], true)));
            }
        }
        return true;
    }

    private static async Task CloseLaterAsync(Entry entry, object token)
    {
        try
        {
            while (Current(entry) && entry.Window.Owns(token))
            {
                var delay = entry.Window.Until - DateTime.UtcNow;
                if (delay > TimeSpan.Zero) await Task.Delay(delay);
                await entry.Turn.WaitAsync();
                try
                {
                    if (!Current(entry)) return;
                    if (entry.Window.Expire(token, DateTime.UtcNow))
                    {
                        await ShowAsync(entry.Circuit, false);
                        return;
                    }
                    // A newer opening owns a different token. An old timer must not wait for
                    // or close that window; expiry returns false for its obsolete token.
                    if (!entry.Window.Owns(token)) return;
                }
                finally { entry.Turn.Release(); }
            }
        }
        catch (Exception ex) { Console.WriteLine($"[LinkedPlateCircuits] Close {entry.Circuit.Id}: {ex.Message}"); }
    }

    private static async Task ShowAsync(Circuit circuit, bool open)
    {
        foreach (var face in circuit.Faces)
        {
            if (face.Obstacles.Length > 0)
                await SessionRegistry.BroadcastToMapAsync(face.Map, new MapObstacleUpdateEvent(face.Obstacles.Select(cell =>
                    new MapObstacle(cell, open ? MapObstacleState.ObstacleOpened : MapObstacleState.ObstacleClosed)).ToArray()), fightId: 0);
            foreach (int id in face.Drawn)
            {
                var native = Interactives.ByElementId(face.Map, id);
                if (native.Id != 0)
                    await SessionRegistry.BroadcastToMapAsync(face.Map, new StatedElementUpdatedEvent(
                        new(id, native.Cell, open ? face.OpenState : face.ClosedState, true)), fightId: 0);
            }
        }
    }

    internal static Circuit[] Parse(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var result = new List<Circuit>();
        var controls = new HashSet<(long, int)>();
        var faces = new HashSet<(long, int)>();
        var obstacles = new HashSet<(long, int)>();
        foreach (var row in doc.RootElement.GetProperty("circuits").EnumerateArray())
        {
            // Unknown/omitted policy, timing, cells and scene states are an error, never defaults.
            string id = row.GetProperty("id").GetString() ?? "";
            var policy = row.GetProperty("activation").GetString() switch
            {
                "synchronizedLevers" => Activation.SynchronizedLevers,
                "anyLever" => Activation.AnyLever,
                "allLeversWhileOccupied" => Activation.AllLeversWhileOccupied,
                _ => throw new InvalidDataException("An explicit reviewed lever policy is required")
            };
            int seconds = row.GetProperty("openSeconds").GetInt32();
            bool synchronized = policy == Activation.SynchronizedLevers;
            int sync = synchronized ? row.GetProperty("syncSeconds").GetInt32() : 0;
            int expected = synchronized ? 3 : 2;
            Bank Control(JsonElement b, int[] plates) => new(b.GetProperty("map").GetInt64(),
                b.GetProperty("lever").GetInt32(), b.GetProperty("skill").GetInt32(), b.GetProperty("type").GetInt32(), plates,
                synchronized ? b.GetProperty("criterion").GetString() ?? "" : "");
            Bank? remote = row.TryGetProperty("remoteLever", out var control) ? Control(control, []) : null;
            var banks = row.GetProperty("banks").EnumerateArray().Select(b => remote == null
                ? Control(b, Ints(b, "plates"))
                : new Bank(b.GetProperty("map").GetInt64(), 0, 0, 0, Ints(b, "plates"))).ToArray();
            var targets = row.GetProperty("faces").EnumerateArray().Select(f => new Face(f.GetProperty("map").GetInt64(),
                Ints(f, "elements"), Ints(f, "drawn"), Ints(f, "obstacles"),
                f.GetProperty("closedState").GetInt32(), f.GetProperty("openState").GetInt32())).ToArray();
            var declared = new Circuit(id, policy, TimeSpan.FromSeconds(seconds), banks, targets, remote, sync);
            if (id.Length == 0 || result.Any(c => c.Id == id) || seconds <= 0 || seconds > 86400
                || banks.Length != expected || banks.Select(b => b.Map).Distinct().Count() != expected
                || (synchronized && (sync <= 0 || sync > seconds || banks.Any(b => string.IsNullOrWhiteSpace(b.Criterion))))
                || declared.Controls.Any(b => b.Map <= 0 || b.Lever <= 0 || b.Skill <= 0)
                || (remote != null && (policy != Activation.AnyLever || banks.Any(b => b.Map == remote.Map)))
                || banks.Any(b => b.Map <= 0 || b.Plates.Length != (synchronized ? 0 : 2)
                    || b.Plates.Distinct().Count() != b.Plates.Length || b.Plates.Any(c => c is < 0 or >= 560))
                || targets.Length == 0 || targets.Any(f => f.Map <= 0 || f.Elements.Length == 0
                    || f.Elements.Any(e => e <= 0) || f.Elements.Distinct().Count() != f.Elements.Length
                    || f.Drawn.Any(e => !f.Elements.Contains(e)) || f.Drawn.Distinct().Count() != f.Drawn.Length
                    || f.Obstacles.Any(c => c is < 0 or >= 560) || f.ClosedState < 0 || f.OpenState < 0
                    || (f.Drawn.Length > 0 && f.ClosedState == f.OpenState)))
                throw new InvalidDataException("Invalid or incomplete linked circuit " + id);
            if (declared.Controls.Any(b => !controls.Add((b.Map, b.Lever)))
                || targets.SelectMany(f => f.Elements.Select(e => (f.Map, e))).Any(key => !faces.Add(key))
                || targets.SelectMany(f => f.Obstacles.Select(cell => (f.Map, cell))).Any(key => !obstacles.Add(key)))
                throw new InvalidDataException("A control, face or obstacle is declared more than once");
            result.Add(declared);
        }
        if (controls.Overlaps(faces)) throw new InvalidDataException("A lever cannot also be a guarded gate face");
        return result.ToArray();
    }

    private static int[] Ints(JsonElement row, string name)
        => row.GetProperty(name).EnumerateArray().Select(x => x.GetInt32()).ToArray();

    private static Entry[] Load()
    {
        lock (LoadLock)
        {
            if (_entries != null) return _entries;
            string path = Paths.ContentFile(AuthoredFile);
            if (!File.Exists(path)) return _entries = [];
            // Every lever and face is checked against the world's interactives: loaded first when nothing
            // has loaded them yet (a tool or a test asking for a map before the server's start does).
            if (!Interactives.Loaded) Interactives.Initialize();
            try
            {
                var circuits = Parse(File.ReadAllText(path));
                var localMaps = new HashSet<long>();
                string legacy = Paths.ContentFile(PlateGates.AuthoredFile);
                if (File.Exists(legacy))
                {
                    using var old = JsonDocument.Parse(File.ReadAllText(legacy));
                    foreach (var gate in old.RootElement.GetProperty("gates").EnumerateArray()) localMaps.Add(gate.GetProperty("map").GetInt64());
                }
                foreach (var circuit in circuits)
                {
                    if (circuit.Banks.Concat(circuit.Controls).Any(b => localMaps.Contains(b.Map)) || circuit.Faces.Any(f => localMaps.Contains(f.Map)))
                        throw new InvalidDataException("Linked circuits cannot replace any legacy gate map");
                    foreach (var bank in circuit.Controls)
                        if (Interactives.ByElementId(bank.Map, bank.Lever).Id == 0 || InteractiveRegistry.HasActionsAt(bank.Map, bank.Lever))
                            throw new InvalidDataException("A linked control must be a real unassigned local lever");
                    foreach (var face in circuit.Faces)
                        if (face.Elements.Any(e => Interactives.ByElementId(face.Map, e).Id == 0))
                            throw new InvalidDataException("A linked face must name only real local elements");
                }
                return _entries = circuits.Select(c => new Entry(c)).ToArray();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Content] {AuthoredFile} is invalid: {ex.Message}");
                // A malformed configured circuit must not silently disappear and leave an
                // already-authored passage unguarded. No inferred or partial fallback exists.
                throw;
            }
        }
    }
}
