using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers;

/// <summary>Shared, cross-map visual states controlled by authored interactive elements.</summary>
internal static class InteractiveTriggers
{
    internal const string AuthoredFile = "interactives/interactive_triggers.json";
    internal const int LeverSkill = 179;
    internal const int ClosedState = 0;
    internal const int OpenState = 1;
    private static readonly object Sync = new();
    private static readonly SemaphoreSlim Changes = new(1, 1);
    private static Engine? _engine;

    internal sealed record Target(long Map, int Element, int[] Obstacles);
    internal sealed record Action(Target Target, int State, int TimeoutSeconds);
    internal sealed record Trigger(long Map, int Element, Action[] Targets);
    internal readonly record struct Change(Target Target, int State, long Version, int TimeoutSeconds);

    internal sealed class Engine
    {
        private readonly Dictionary<(long Map, int Element), Trigger> _triggers = new();
        private readonly Dictionary<(long Map, int Element), Target> _targets = new();
        private readonly Dictionary<(long Map, int Element), (int State, long Version)> _states = new();
        private Dictionary<long, Trigger[]> _triggersByMap = new();
        private Dictionary<long, Target[]> _targetsByMap = new();
        private long _version;

        internal static Engine Parse(string json)
        {
            using var document = JsonDocument.Parse(json);
            var engine = new Engine();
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
                        // All references share the same target, including obstacles supplied by a later reference.
                        if (existing.Obstacles.Length == 0 && obstacles.Length > 0)
                            engine._targets[key] = existing with { Obstacles = obstacles };
                    }
                    else
                        engine._targets.Add(key, new(targetMap, targetElement, obstacles));
                    actions.Add(new(engine._targets[key], state, timeout));
                }
                if (actions.Count == 0 || !engine._triggers.TryAdd((map, element), new(map, element, actions.ToArray())))
                    throw new InvalidDataException($"Empty or duplicate trigger {map}:{element}.");
            }
            // Resolve targets after parsing so every action sees an optional obstacle definition.
            foreach (var (key, trigger) in engine._triggers.ToArray())
            {
                engine._triggers[key] = trigger with
                {
                    Targets = trigger.Targets.Select(a => a with { Target = engine._targets[(a.Target.Map, a.Target.Element)] }).ToArray()
                };
                if (engine._triggers[key].Targets.Any(a => a.Target.Obstacles.Length > 0 &&
                    a.State != ClosedState && a.State != OpenState))
                    throw new InvalidDataException($"Target obstacles require state 0 or 1 in trigger {trigger.Map}:{trigger.Element}.");
            }
            var occupied = new HashSet<(long Map, int Cell)>();
            foreach (var target in engine._targets.Values)
                foreach (int cell in target.Obstacles)
                    if (!occupied.Add((target.Map, cell)))
                        throw new InvalidDataException($"Obstacle {target.Map}:{cell} belongs to more than one target.");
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
            if (!File.Exists(path))
            {
                Console.WriteLine($"[InteractiveTriggers] {path} is missing; interactive triggers are unavailable.");
                return _engine = new Engine();
            }
            try
            {
                return _engine = Engine.Parse(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
                                       or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
            {
                Console.WriteLine($"[InteractiveTriggers] Cannot load {path}: {ex.Message}");
                return _engine = new Engine();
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
            return engine.HasObstacle(map, cell, ClosedState);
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
        if (target.Obstacles.Length > 0)
        {
            var obstacleState = change.State == OpenState ? MapObstacleState.ObstacleOpened : MapObstacleState.ObstacleClosed;
            await SessionRegistry.BroadcastToMapAsync(target.Map,
                new MapObstacleUpdateEvent(target.Obstacles.Select(cell => new MapObstacle(cell, obstacleState)).ToArray()));
        }
    }
}
