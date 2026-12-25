using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The monsters of the worlds: where they stand, who sees them, their short walks and their coming back. A fight asks
/// whom an attack is at (<see cref="OfActor"/>), takes the group (<see cref="TakeAsync"/>) and at its end says whether
/// it was beaten (<see cref="BeatenAsync"/>) or not (<see cref="FreeAsync"/>).
/// </summary>
public sealed class MonsterGroups : IAsyncDisposable
{
    /// <summary>How long a beaten group is away before another takes its place.</summary>
    public static readonly TimeSpan Away = TimeSpan.FromSeconds(60);

    public static readonly TimeSpan BetweenWalks = TimeSpan.FromSeconds(4);

    /// <summary>The first number given out; it goes down from here, clear of whatever else has one below zero.</summary>
    private const long FirstId = -2_000_000;

    /// <summary>How far a monster goes from where it came to be, and in one walk.</summary>
    private const int Roam = 4, LongestWalk = 3;

    /// <summary>How much it climbs or drops in a step.</summary>
    private const int Climb = 2;

    private const int Tries = 40;

    private readonly Lock _gate = new();
    private readonly WorldMaps _maps;
    private readonly IReadOnlyDictionary<int, Monster> _kinds;
    private readonly TimeProvider _clock;
    private readonly Random _dice;
    private readonly ILookup<long, MonsterArea> _areas;
    private readonly HashSet<long> _filled = [];
    private readonly Dictionary<long, MonsterGroup> _byActor = [];
    private readonly List<MonsterGroup> _groups = [];
    private readonly HashSet<WakfuConnection> _present = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _walking;
    private long _lastId = FirstId;

    public MonsterGroups(
        WorldMaps maps, IReadOnlyDictionary<int, Monster> kinds, IReadOnlyList<MonsterArea> areas,
        TimeProvider? clock = null, Random? dice = null)
    {
        (_maps, _kinds, _clock, _dice) = (maps, kinds, clock ?? TimeProvider.System, dice ?? new Random());
        _areas = areas.ToLookup(area => area.World);
        _walking = WalkAroundAsync();
    }

    /// <summary>The rooms of the dungeons, which have monsters as well.</summary>
    public Dungeons? Dungeons { get; init; }

    /// <summary>And the territories, with the families that live in them.</summary>
    public Territories? Territories { get; init; }

    /// <summary>The group of a monster somebody wants to attack; null when it is no monster of ours or it is taken.</summary>
    public MonsterGroup? OfActor(long actorId)
    {
        lock (_gate)
            return _byActor.TryGetValue(actorId, out MonsterGroup? group) && !group.Fighting ? group : null;
    }

    public IReadOnlyList<MonsterGroup> In(long world)
    {
        lock (_gate)
        {
            Fill(world);
            return [.. _groups.Where(group => group.Middle.World == world)];
        }
    }

    /// <summary>
    /// A fight begins with it: it goes out of everybody's sight but of who fights it, whose client needs it there
    /// until <see cref="ForgetAsync"/>. False when another fight was first.
    /// </summary>
    public async Task<bool> TakeAsync(MonsterGroup group, WakfuConnection? fighter = null)
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (group.Fighting || !_groups.Contains(group))
                return false;
            group.Fighting = true;
            if (fighter is not null)
                group.Watchers.Remove(fighter);
            Hide(group, news);
        }

        await Population.TellAsync(news);
        return true;
    }

    /// <summary>Who fought it is out of the fight, and its client can let go of it.</summary>
    public static Task ForgetAsync(MonsterGroup group, WakfuConnection fighter) =>
        Population.TellAsync([(fighter, Despawn(group))]);

    /// <summary>The fight ended without beating it: it is back where it was.</summary>
    public Task FreeAsync(MonsterGroup group)
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (!group.Fighting)
                return Task.CompletedTask;
            group.Fighting = false;
            Show(group, news);
        }

        return Population.TellAsync(news);
    }

    /// <summary>It is gone for good; after a while another one comes to the same area.</summary>
    public Task BeatenAsync(MonsterGroup group)
    {
        lock (_gate)
        {
            if (!_groups.Remove(group))
                return Task.CompletedTask;
            foreach (WorldMonster monster in group.Monsters)
                _byActor.Remove(monster.Id);
        }

        _ = ComeBackAsync(group.Area);
        return Task.CompletedTask;
    }

    /// <summary>Somebody has moved or has just come into a world: it hears of the groups it now sees and no longer sees.</summary>
    public Task LookAsync(WakfuConnection client)
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (client.Character is not { } character)
                return Task.CompletedTask;
            _present.Add(client);
            Fill(character.Place.World);
            foreach (MonsterGroup group in _groups)
            {
                bool near = !group.Fighting && Population.InSight(character.Place, group.Middle);
                if (near && group.Watchers.Add(client))
                    news.Add((client, Spawn(group)));
                else if (!near && group.Watchers.Remove(client))
                    news.Add((client, Despawn(group)));
            }
        }

        return Population.TellAsync(news);
    }

    /// <summary>Somebody leaves its world, or the game; its client forgets what was there on its own.</summary>
    public void Forget(WakfuConnection client)
    {
        lock (_gate)
        {
            _present.Remove(client);
            foreach (MonsterGroup group in _groups)
                group.Watchers.Remove(client);
        }
    }

    private async Task ComeBackAsync(MonsterArea area)
    {
        try
        {
            await Task.Delay(Away, _clock, _stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (Gather(area) is { } group)
                Show(group, news);
        }

        await Population.TellAsync(news);
    }

    /// <summary>The monsters of a world are there from the first time somebody looks at it.</summary>
    private void Fill(long world)
    {
        if (!_filled.Add(world))
            return;
        foreach (MonsterArea area in _areas[world].Concat(Dungeons?.AreasOf(world) ?? []).Concat(Territories?.AreasOf(world) ?? []))
            for (int count = 0; count < area.Groups; count++)
                Gather(area);
    }

    private MonsterGroup? Gather(MonsterArea area)
    {
        Monster[] kinds = [.. area.Monsters.Select(id => _kinds.GetValueOrDefault(id)).OfType<Monster>()];
        if (kinds.Length == 0 || Somewhere(area) is not { } middle)
            return null;

        List<WorldMonster> monsters = [];
        HashSet<(int, int)> taken = [];
        for (int left = _dice.Next(area.Smallest, area.Biggest + 1); left > 0; left--)
        {
            Place? place = monsters.Count == 0 ? middle : Beside(middle, taken);
            if (place is not { } own)
                break;
            taken.Add((own.X, own.Y));
            Monster kind = monsters.Count == 0 && _kinds.GetValueOrDefault(area.Boss) is { } boss ? boss : kinds[_dice.Next(kinds.Length)];
            int highest = Math.Max(kind.MinLevel, area.MaxLevel > 0 ? Math.Min(kind.MaxLevel, area.MaxLevel) : kind.MaxLevel);
            monsters.Add(new WorldMonster(--_lastId, kind, _dice.Next(kind.MinLevel, highest + 1), own)
            {
                Direction = _dice.Next(4) * 2 + 1,
            });
        }

        var group = new MonsterGroup(--_lastId, area, monsters);
        _groups.Add(group);
        foreach (WorldMonster monster in monsters)
            _byActor[monster.Id] = group;
        return group;
    }

    /// <summary>A cell of the area that is far from the other groups, when one is found soon enough.</summary>
    private Place? Somewhere(MonsterArea area)
    {
        Place? found = null;
        for (int left = Tries; left > 0; left--)
        {
            int x = area.X + _dice.Next(-area.Radius, area.Radius + 1), y = area.Y + _dice.Next(-area.Radius, area.Radius + 1);
            Place? drawn = area.Ground is { Count: > 0 } ground ? ground[_dice.Next(ground.Count)] : _maps.Nearest(area.World, x, y, reach: 2);
            if (drawn is not { } place || Steps(place).Count() < 2)
                continue;
            found = place;
            if (_groups.All(group => group.Middle.World != place.World || Far(group.Middle, place) > 2 * Roam))
                break;
        }

        return found;
    }

    private Place? Beside(Place middle, HashSet<(int, int)> taken)
    {
        Queue<Place> left = new([middle]);
        HashSet<Place> seen = [middle];
        while (left.TryDequeue(out Place place))
        {
            if (!taken.Any(cell => Math.Abs(cell.Item1 - place.X) <= 1 && Math.Abs(cell.Item2 - place.Y) <= 1))
                return place;
            foreach (var (_, next) in Steps(place))
                if (Far(middle, next) <= Roam && seen.Add(next))
                    left.Enqueue(next);
        }

        return null;
    }

    /// <summary>The cells one step away, along the four ways monsters look.</summary>
    private IEnumerable<(Step Step, Place Place)> Steps(Place from)
    {
        for (byte way = 1; way < 8; way += 2)
        {
            (int dx, int dy) = new Step(way, 0).Way;
            foreach (Ground ground in _maps.At(from.World, from.X + dx, from.Y + dy))
                if (ground.Walkable && Math.Abs(ground.Altitude - from.Altitude) <= Climb)
                {
                    yield return (new Step(way, (sbyte)(ground.Altitude - from.Altitude)),
                        new Place(from.World, from.X + dx, from.Y + dy, ground.Altitude));
                    break;
                }
        }
    }

    private static int Far(Place one, Place other) => Math.Max(Math.Abs(one.X - other.X), Math.Abs(one.Y - other.Y));

    private void Show(MonsterGroup group, List<(WakfuConnection, IToClient)> news)
    {
        foreach (WakfuConnection client in _present)
            if (client.Character is { } character && Population.InSight(character.Place, group.Middle) && group.Watchers.Add(client))
                news.Add((client, Spawn(group)));
    }

    private static void Hide(MonsterGroup group, List<(WakfuConnection, IToClient)> news)
    {
        foreach (WakfuConnection client in group.Watchers)
            news.Add((client, Despawn(group)));
        group.Watchers.Clear();
    }

    private static ActorSpawn Spawn(MonsterGroup group) =>
        new([.. group.Monsters.Select(monster => new SpawnedActor(ActorKind.Monster, monster.Id, monster.Sheet(group).Pack()))]);

    private static ActorDespawn Despawn(MonsterGroup group) =>
        new([.. group.Monsters.Select(monster => ((int, long))(ActorKind.Monster, monster.Id))]);

    private async Task WalkAroundAsync()
    {
        using var timer = new PeriodicTimer(BetweenWalks, _clock);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                List<(WakfuConnection, IToClient)> news = [];
                lock (_gate)
                    foreach (MonsterGroup group in _groups)
                        if (group.Watchers.Count > 0 && _dice.Next(3) == 0)
                            Stray(group, news);
                await Population.TellAsync(news);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>One of the group takes a few steps, never onto another nor far from where it belongs.</summary>
    private void Stray(MonsterGroup group, List<(WakfuConnection, IToClient)> news)
    {
        WorldMonster monster = group.Monsters[_dice.Next(group.Monsters.Count)];
        Place start = monster.Place, at = start;
        List<Step> steps = [];
        for (int left = _dice.Next(1, LongestWalk + 1); left > 0; left--)
        {
            var ways = Steps(at).Where(way => way.Place != start && Far(monster.Home, way.Place) <= Roam
                && group.Monsters.All(other => other == monster || other.Place != way.Place)).ToList();
            if (ways.Count == 0)
                break;
            (Step step, at) = ways[_dice.Next(ways.Count)];
            steps.Add(step);
        }

        if (steps.Count == 0)
            return;
        (monster.Place, monster.Direction) = (at, steps[^1].Direction);
        var walk = new ActorWalk(monster.Id, new WalkPath(start.X, start.Y, start.Altitude, steps));
        news.AddRange(group.Watchers.Select(client => (client, (IToClient)walk)));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _walking;
        _stop.Dispose();
    }
}
