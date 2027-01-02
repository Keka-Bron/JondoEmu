using System.Text.Json;
using System.Net.Sockets;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using static Jondo.Unity.World.Content.InteractiveTriggerContent;

namespace Jondo.Unity.Server.Managers;

/// <summary>Shared, cross-map states controlled by authored interactive elements.</summary>
internal static class InteractiveTriggers
{
    internal const string AuthoredFile = InteractiveTriggerContent.TriggersFile;
    internal const string GatesFile = InteractiveTriggerContent.GatesFile;
    internal const int LeverSkill = 179;
    internal const int ClosedState = 0;
    internal const int OpenState = 1;
    private static readonly object Sync = new();
    private static readonly SemaphoreSlim Changes = new(1, 1);
    private static Engine? _engine;

    internal readonly record struct Change(Target Target, int State, long Version, int TimeoutSeconds);

    internal sealed class Engine
    {
        private readonly Dictionary<(long Map, int Element), Trigger> _triggers;
        private readonly Dictionary<(long Map, int Cell), Target> _cellTargets = new();
        private readonly Dictionary<(long Map, int Element), (int State, long Version)> _states = new();
        private readonly Dictionary<long, Trigger[]> _triggersByMap;
        private readonly Dictionary<long, Target[]> _targetsByMap;
        private long _version;
        internal Definitions Definitions { get; }

        internal Engine(Definitions definitions, IEnumerable<Target>? openFirst = null)
        {
            Definitions = definitions;
            foreach (var target in openFirst ?? []) _states[(target.Map, target.Element)] = (OpenState, 0);
            _triggers = definitions.Triggers.ToDictionary(t => (t.Map, t.Element));
            foreach (var target in definitions.Targets)
                foreach (int cell in target.Obstacles.Concat(target.Cells).Distinct())
                    _cellTargets.Add((target.Map, cell), target);
            _triggersByMap = definitions.Triggers.GroupBy(t => t.Map).ToDictionary(g => g.Key, g => g.ToArray());
            _targetsByMap = definitions.Targets.GroupBy(t => t.Map).ToDictionary(g => g.Key, g => g.ToArray());
        }

        internal static Engine Parse(string json, string? gatesJson = null)
            => new(InteractiveTriggerContent.Parse(json, gatesJson ?? """{"gates":[]}"""));

        internal Trigger? GateOpening(long map, int element)
        {
            var gate = TargetsOn(map).FirstOrDefault(t => t.Element == element && t.Cells.Length > 0);
            return gate == null ? null : new Trigger(map, element, [new(gate, OpenState, 60)]);
        }

        internal Trigger? Find(long map, int element) => _triggers.GetValueOrDefault((map, element));
        internal Trigger[] TriggersOn(long map) => _triggersByMap.GetValueOrDefault(map) ?? [];
        internal Target[] TargetsOn(long map) => _targetsByMap.GetValueOrDefault(map) ?? [];
        internal int State(Target target) => _states.TryGetValue((target.Map, target.Element), out var value) ? value.State : ClosedState;
        internal bool HasObstacle(long map, int cell, int state)
            => _cellTargets.TryGetValue((map, cell), out var target) && State(target) == state && target.Obstacles.Contains(cell);
        internal bool IsBlocked(long map, int cell)
            => _cellTargets.TryGetValue((map, cell), out var target) && State(target) != OpenState;
        internal bool IsOpenedObstacle(long map, int cell) => HasObstacle(map, cell, OpenState);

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
                var written = InteractiveTriggerContent.Parse(File.Exists(path) ? File.ReadAllText(path) : """{"triggers":[]}""",
                    File.Exists(gatesPath) ? File.ReadAllText(gatesPath) : """{"gates":[]}""");
                var doors = MazeDoors.Doors();
                var engine = new Engine(written with { Targets = written.Targets.Concat(doors.Select(d => d.Target)).Concat(RoomGates.Targets()).ToArray() },
                    doors.Where(d => d.OpenFirst).Select(d => d.Target));
                ValidatePlateConflicts(engine.Definitions, PlateGates.On);
                return _engine = engine;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
                                       or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
            {
                throw new InvalidDataException($"[InteractiveTriggers] Cannot load {path} or {gatesPath}: {ex.Message}", ex);
            }
        }
    }

    internal static void ValidatePlateConflicts(Definitions definitions, Func<long, PlateGates.Gate?> plateOn)
    {
        foreach (var target in definitions.Targets)
        {
            var plate = plateOn(target.Map);
            if (plate != null && ConflictsWithPlate(target, plate.MapId, plate.Lever,
                plate.Elements, plate.Obstacles, plate.Plates))
                throw new InvalidDataException($"Target {target.Map}:{target.Element} conflicts with a plate gate.");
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

    /// <summary>The state an element stands in, null when nothing here moves it.</summary>
    internal static int? StateOf(int element)
    {
        lock (Sync)
        {
            var engine = Current();
            var target = engine.Definitions.Targets.FirstOrDefault(t => t.Element == element);
            return target == null ? null : engine.State(target);
        }
    }

    internal static bool IsBlocked(long map, int cell)
    {
        lock (Sync) return Current().IsBlocked(map, cell);
    }

    internal static bool IsOpened(long map, int cell)
    {
        lock (Sync) return Current().IsOpenedObstacle(map, cell);
    }

    internal static Task<bool> ActivateAsync(long map, int element)
        => ApplyAsync(engine => engine.Find(map, element));

    internal static Task<bool> OpenGateAsync(long map, int element)
        => ApplyAsync(engine => engine.GateOpening(map, element));

    /// <summary>Opens and shuts several elements at once, for good: the doors of a maze's room.</summary>
    internal static Task<bool> SetAsync(long map, IReadOnlyCollection<(int Element, int State)> states)
        => ApplyAsync(engine =>
        {
            var actions = engine.TargetsOn(map).SelectMany(t => states.Where(s => s.Element == t.Element)
                                                                      .Select(s => new InteractiveTriggerContent.Action(t, s.State, 0))).ToArray();
            return actions.Length == 0 ? null : new Trigger(map, 0, actions);
        });

    private static async Task<bool> ApplyAsync(Func<Engine, Trigger?> choose)
    {
        await Changes.WaitAsync();
        try
        {
            Engine engine;
            Change[] changes;
            lock (Sync)
            {
                engine = Current();
                var trigger = choose(engine);
                if (trigger == null) return false;
                changes = engine.Apply(trigger);
            }
            foreach (var change in changes)
                if (change.TimeoutSeconds > 0) _ = ExpireLaterAsync(engine, change);
            foreach (var change in changes)
            {
                lock (Sync) if (!ReferenceEquals(_engine, engine)) return true;
                await PublishAsync(change);
            }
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
        catch (Exception ex) when (ex is IOException or InvalidOperationException or SocketException or OperationCanceledException)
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
            await SessionRegistry.BroadcastToMapAsync(target.Map, new MapObstacleUpdateEvent(obstacles));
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
