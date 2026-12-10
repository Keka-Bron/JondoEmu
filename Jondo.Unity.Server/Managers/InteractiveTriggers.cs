using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers;

/// <summary>Shared, cross-map states controlled by authored interactive elements.</summary>
internal static class InteractiveTriggers
{
    internal const string AuthoredFile = "interactives/interactive_triggers.json";
    internal const string GatesFile = "interactives/interactive_gates.json";
    internal const int LeverSkill = 179;
    internal const int ClosedState = 0;
    internal const int OpenState = 1;
    private static readonly object Sync = new();
    private static readonly SemaphoreSlim Changes = new(1, 1);
    private static Engine? _engine;

    internal sealed record Target(long Map, int Element, int[] Obstacles, int[] Cells);
    internal sealed record Action(Target Target, int State, int TimeoutSeconds);
    internal sealed record Trigger(long Map, int Element, Action[] Targets);
    internal readonly record struct Change(Target Target, int State, long Version, int TimeoutSeconds);

    internal sealed class Engine
    {
        private readonly Dictionary<(long Map, int Element), Trigger> _triggers = new();
        private readonly Dictionary<(long Map, int Element), Target> _targets = new();
        private readonly Dictionary<(long Map, int Cell), Target> _cellTargets = new();
        private readonly Dictionary<(long Map, int Element), (int State, long Version)> _states = new();
        private Dictionary<long, Trigger[]> _triggersByMap = new();
        private Dictionary<long, Target[]> _targetsByMap = new();
        private long _version;

        internal static Engine Parse(string json, string? gatesJson = null)
        {
            using var document = JsonDocument.Parse(json);
            var engine = new Engine();
            if (gatesJson != null)
            {
                using var gates = JsonDocument.Parse(gatesJson);
                foreach (var row in gates.RootElement.GetProperty("gates").EnumerateArray())
                {
                    long map = row.GetProperty("map").GetInt64();
                    int element = row.GetProperty("element").GetInt32();
                    int[] cells = row.GetProperty("cells").EnumerateArray()
                        .Select(c => c.GetInt32()).Distinct().OrderBy(c => c).ToArray();
                    if (map <= 0 || element <= 0 || cells.Length == 0 || cells.Any(c => !MapGeometry.IsValid(c)) ||
                        !engine._targets.TryAdd((map, element), new(map, element, [], cells)))
                        throw new InvalidDataException($"Invalid or duplicate gate {map}:{element}.");
                }
            }
            foreach (var row in document.RootElement.GetProperty("triggers").EnumerateArray())
            {
                long map = row.GetProperty("map").GetInt64();
                int element = row.GetProperty("element").GetInt32();
                if (map <= 0 || element <= 0)
                    throw new InvalidDataException("A trigger needs a positive map and element.");
                var actions = new List<Action>();
                var seen = new HashSet<(long, int)>();
                foreach (var entry in row.GetProperty("targets").EnumerateArray())
                {
                    long targetMap = entry.TryGetProperty("targetMap", out var mapValue) ? mapValue.GetInt64() : map;
                    int targetElement = entry.GetProperty("element").GetInt32();
                    int state = entry.GetProperty("state").GetInt32();
                    int timeout = entry.TryGetProperty("timeoutSeconds", out var timeoutValue) && timeoutValue.ValueKind != JsonValueKind.Null
                        ? timeoutValue.GetInt32() : 0;
                    int[] obstacles = entry.TryGetProperty("obstacles", out var cells)
                        ? cells.EnumerateArray().Select(c => c.GetInt32()).Distinct().OrderBy(c => c).ToArray() : [];
                    var key = (targetMap, targetElement);
                    if (targetMap <= 0 || targetElement <= 0 || state < 0 || timeout < 0 || timeout > 4_294_967 ||
                        obstacles.Any(c => !MapGeometry.IsValid(c)) || !seen.Add(key))
                        throw new InvalidDataException($"Invalid target {targetMap}:{targetElement}.");
                    if (engine._targets.TryGetValue(key, out var existing))
                    {
                        if (obstacles.Length > 0 && existing.Obstacles.Length > 0 && !existing.Obstacles.SequenceEqual(obstacles))
                            throw new InvalidDataException($"Conflicting definitions for target {targetMap}:{targetElement}.");
                        engine._targets[key] = existing with
                        {
                            Obstacles = existing.Obstacles.Length == 0 ? obstacles : existing.Obstacles
                        };
                    }
                    else
                        engine._targets.Add(key, new(targetMap, targetElement, obstacles, []));
                    actions.Add(new(engine._targets[key], state, timeout));
                }
                if (actions.Count == 0 || !engine._triggers.TryAdd((map, element), new(map, element, actions.ToArray())))
                    throw new InvalidDataException($"Empty or duplicate trigger {map}:{element}.");
            }
            // Resolve shared definitions after all triggers have been parsed.
            foreach (var (key, trigger) in engine._triggers.ToArray())
            {
                engine._triggers[key] = trigger with
                {
                    Targets = trigger.Targets.Select(a => a with { Target = engine._targets[(a.Target.Map, a.Target.Element)] }).ToArray()
                };
                if (engine._triggers[key].Targets.Any(a => (a.Target.Obstacles.Length > 0 || a.Target.Cells.Length > 0) &&
                    a.State != ClosedState && a.State != OpenState))
                    throw new InvalidDataException($"Gate cells and obstacles require state 0 or 1 in trigger {trigger.Map}:{trigger.Element}.");
            }
            foreach (var target in engine._targets.Values)
            {
                foreach (int cell in target.Obstacles.Concat(target.Cells).Distinct())
                    if (!engine._cellTargets.TryAdd((target.Map, cell), target))
                        throw new InvalidDataException($"Cell {target.Map}:{cell} belongs to more than one target.");
            }
            engine._triggersByMap = engine._triggers.Values.GroupBy(t => t.Map).ToDictionary(g => g.Key, g => g.ToArray());
            engine._targetsByMap = engine._targets.Values.GroupBy(t => t.Map).ToDictionary(g => g.Key, g => g.ToArray());
            return engine;
        }

        internal Trigger? Find(long map, int element) => _triggers.GetValueOrDefault((map, element));
        internal Trigger[] TriggersOn(long map) => _triggersByMap.GetValueOrDefault(map) ?? [];
        internal Target[] TargetsOn(long map) => _targetsByMap.GetValueOrDefault(map) ?? [];
        internal int State(Target target) => _states.TryGetValue((target.Map, target.Element), out var value) ? value.State : ClosedState;
        internal bool HasObstacle(long map, int cell, int state)
            => TargetsOn(map).Any(target => State(target) == state && target.Obstacles.Contains(cell));
        internal bool IsBlocked(long map, int cell)
            => _cellTargets.TryGetValue((map, cell), out var target) && State(target) != OpenState;

        internal Change[] Apply(Trigger trigger)
        {
            var changes = new List<Change>();
            foreach (var action in trigger.Targets)
            {
                if (State(action.Target) == action.State) continue;
                long version = ++_version;
                _states[(action.Target.Map, action.Target.Element)] = (action.State, version);
                changes.Add(new(action.Target, action.State, version,
                    action.State == ClosedState ? 0 : action.TimeoutSeconds));
            }
            return changes.ToArray();
        }

        internal Change? Expire(Change change)
        {
            var key = (change.Target.Map, change.Target.Element);
            if (!_states.TryGetValue(key, out var value) || value.Version != change.Version) return null;
            long version = ++_version;
            _states[key] = (ClosedState, version);
            return new(change.Target, ClosedState, version, 0);
        }
    }

    private static Engine Current()
    {
        lock (Sync)
        {
            if (_engine != null) return _engine;
            string path = Paths.ContentFile(AuthoredFile);
            string gatesPath = Paths.ContentFile(GatesFile);
            if (!File.Exists(path))
                Console.WriteLine($"[InteractiveTriggers] {path} is missing; interactive triggers are unavailable.");
            if (!File.Exists(gatesPath))
                Console.WriteLine($"[InteractiveTriggers] {gatesPath} is missing; separate interactive gates are unavailable.");
            try
            {
                return _engine = Engine.Parse(File.Exists(path) ? File.ReadAllText(path) : """{"triggers":[]}""",
                    File.Exists(gatesPath) ? File.ReadAllText(gatesPath) : null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
                                       or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
            {
                throw new InvalidDataException($"[InteractiveTriggers] Cannot load {path} or {gatesPath}: {ex.Message}", ex);
            }
        }
    }

    internal static void Forget()
    {
        lock (Sync) _engine = null;
    }

    internal static Trigger[] TriggersOn(long map)
    {
        lock (Sync) return Current().TriggersOn(map);
    }

    internal static (Target Target, int State)[] TargetsOn(long map)
    {
        lock (Sync)
        {
            var engine = Current();
            return engine.TargetsOn(map).Select(target => (target, engine.State(target))).ToArray();
        }
    }

    internal static bool IsBlocked(long map, int cell)
    {
        lock (Sync)
        {
            var engine = Current();
            return engine.IsBlocked(map, cell);
        }
    }

    internal static bool IsOpened(long map, int cell)
    {
        lock (Sync)
        {
            var engine = Current();
            return engine.HasObstacle(map, cell, OpenState);
        }
    }

    internal static async Task<bool> ActivateAsync(long map, int element)
    {
        await Changes.WaitAsync();
        try
        {
            Engine engine;
            Change[] changes;
            lock (Sync)
            {
                engine = Current();
                var trigger = engine.Find(map, element);
                if (trigger == null) return false;
                changes = engine.Apply(trigger);
            }
            foreach (var change in changes)
                if (change.TimeoutSeconds > 0) _ = ExpireLaterAsync(engine, change);
            foreach (var change in changes) await PublishAsync(change);
            return true;
        }
        finally { Changes.Release(); }
    }

    private static async Task ExpireLaterAsync(Engine engine, Change change)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(change.TimeoutSeconds));
            await Changes.WaitAsync();
            try
            {
                Change? expired;
                lock (Sync) expired = ReferenceEquals(_engine, engine) ? engine.Expire(change) : null;
                if (expired is { } result) await PublishAsync(result);
            }
            finally { Changes.Release(); }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[InteractiveTriggers] Timeout for {change.Target.Map}:{change.Target.Element} failed: {ex.Message}");
        }
    }

    private static async Task PublishAsync(Change change)
    {
        var target = change.Target;
        var element = Interactives.ByElementId(target.Map, target.Element);
        if (element.Id == 0)
            Console.WriteLine($"[InteractiveTriggers] Element {target.Element} not found on map {target.Map}.");
        else
            await SessionRegistry.BroadcastToMapAsync(target.Map,
                new StatedElementUpdatedEvent(new(element.Id, element.Cell, change.State, false)));
        var obstacles = ObstacleUpdates(target, change.State);
        if (obstacles.Length > 0)
        {
            await SessionRegistry.BroadcastToMapAsync(target.Map, new MapObstacleUpdateEvent(obstacles));
        }
        await RestorePassagesAsync(target, change.State, InteractiveRegistry.OnMap(target.Map));
    }

    internal static async Task RestorePassagesAsync(Target target, int state, IEnumerable<RegisteredInteractive> interactives)
    {
        if (state != OpenState) return;
        var cells = target.Cells.Concat(target.Obstacles).ToHashSet();
        if (cells.Count == 0) return;
        var passages = interactives.Where(i => i.MapId == target.Map && i.Element.Gfx == TeleportManager.SunGraphic &&
            i.Element.Id != target.Element && cells.Contains(i.Element.Cell) &&
            i.Actions.Any(a => a.Kind == InteractiveActionKind.Teleport) &&
            !PlateGates.IsGateElement(target.Map, i.Element.Id)).ToArray();
        if (passages.Length == 0) return;

        await SessionRegistry.SendToAsync(SessionRegistry.OnMap(target.Map), async viewer =>
        {
            using var scope = SessionContext.Push(viewer);
            foreach (var passage in passages)
            {
                var declaration = MapInteractiveMessages.Registered(passage, viewer.AccountId).Element;
                await viewer.SendAsync(new InteractiveElementUpdatedEvent(declaration));
            }
        });
    }

    internal static MapObstacle[] ObstacleUpdates(Target target, int state)
        => ObstacleUpdates(target, state, cell => MapManager.WalkableCells.TryGetValue(target.Map, out var walkable)
                                                  && walkable.Contains(cell));

    internal static MapObstacle[] ObstacleUpdates(Target target, int state, Func<int, bool> originallyWalkable)
    {
        var obstacleState = state == OpenState ? MapObstacleState.ObstacleOpened : MapObstacleState.ObstacleClosed;
        return target.Obstacles.Concat(target.Cells.Where(originallyWalkable)).Distinct()
            .Select(cell => new MapObstacle(cell, obstacleState)).ToArray();
    }
}
