using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The monsters of the worlds: where they stand, who sees them, their short walks and their coming back. A fight asks
/// whom an attack is at (<see cref="OfActor"/>), takes the group (<see cref="Take"/>) and at its end says whether
/// it was beaten (<see cref="BeatenAsync"/>) or not (<see cref="FreeAsync"/>).
/// </summary>
public sealed class MonsterGroups : IAsyncDisposable
{
    internal Nations.IWakfuLands? LivingStore { get; init; }
    internal sealed record SavedRare(int Breed, int Level, Place Home);

    private void RestoreLiving(long world)
    {
        if (LivingStore == null) return;
        foreach (var (id, pack) in LivingStore.Living(world))
        {
            var members = System.Text.Json.JsonSerializer.Deserialize<SavedRare[]>(pack);
            if (members is not { Length: > 0 } || members.Any(m => m.Home.World != world || !_kinds.ContainsKey(m.Breed)))
                continue;
            var at = members[0].Home;
            var area = new MonsterArea(world, at.X, at.Y, 0, 1, [.. members.Select(m => m.Breed)]) { Passing = true };
            // Those kept from when they could come where no monster goes are brought to the nearest ground that is for them.
            if (members.Any(m => !IsFor(m.Home)) && _maps.Nearest(world, at.X, at.Y, fits: IsFor) is { } better)
            {
                HashSet<(int, int)> taken = [];
                foreach (int index in Enumerable.Range(0, members.Length))
                {
                    Place home = Beside(better, taken, IsFor) ?? better;
                    taken.Add((home.X, home.Y));
                    members[index] = members[index] with { Home = home };
                }
            }

            var group = new MonsterGroup(--_lastId, area, [.. members.Select(m => new WorldMonster(--_lastId, _kinds[m.Breed], m.Level, m.Home))]) { LivingId = id };
            _groups.Add(group);
            foreach (var monster in group.Monsters) _byActor[monster.Id] = group;
        }
    }

    /// <summary>How long a beaten group is away before another takes its place.</summary>
    public static readonly TimeSpan Away = TimeSpan.FromSeconds(60);

    /// <summary>How long a copy of a world is kept with nobody in it.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromMinutes(10);

    public static readonly TimeSpan BetweenWalks = TimeSpan.FromSeconds(4);

    /// <summary>The first number given out; it goes down from here, clear of whatever else has one below zero.</summary>
    private const long FirstId = -2_000_000;

    /// <summary>How far a monster goes from where it came to be, and in one walk.</summary>
    private const int Roam = 4, LongestWalk = 3;

    private const int Tries = 40, MostPlaces = 12;

    private readonly Lock _gate = new();
    private readonly WorldMaps _maps;
    private readonly IReadOnlyDictionary<int, Monster> _kinds;
    private readonly TimeProvider _clock;
    private readonly Random _dice;
    private readonly ILookup<long, MonsterArea> _areas;
    private readonly HashSet<(long World, long Copy)> _filled = [];

    /// <summary>The copies of a world with nobody in them, and since when.</summary>
    private readonly Dictionary<(long World, long Copy), DateTimeOffset> _empty = [];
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

    /// <summary>The sides from which the client can show the kinds that it has not drawn from them all.</summary>
    public IReadOnlyDictionary<int, string> Sides { get; init; } = new Dictionary<int, string>();

    /// <summary>Those of the four ways that a monster may look and still be seen.</summary>
    internal string WaysOf(Monster kind) => DrawnSides.WaysOf(Sides, kind.Id);

    /// <summary>Those that somebody at a place could meet, in its own copy of the world.</summary>
    internal IReadOnlyList<MonsterGroup> With(Place place, bool fighting = false)
    {
        lock (_gate)
            return [.. Living.Where(group => (fighting || !group.Fighting) && group.Middle.IsWith(place))];
    }

    /// <summary>Whether the monsters of a world wait for the step of a story each player is at: then each party has its own.</summary>
    public bool IsOfAStory(long world) => Dungeons?.IsStoryMap(world) == true || _areas[world].Any(area => area.When.Length > 0 || area.Ally > 0);

    public Monster? KindOf(int kind) => _kinds.GetValueOrDefault(kind);

    /// <summary>Told of a group that is gone for good, and of a copy of a world that is.</summary>
    public Func<MonsterGroup, Task> Beaten { get; set; } = _ => Task.CompletedTask;

    /// <summary>A fight with a group has been lost, and it stays where it was.</summary>
    public Func<MonsterGroup, Task> Lost { get; set; } = _ => Task.CompletedTask;
    public Action<long, long> Dropped { get; set; } = (_, _) => { };

    /// <summary>The group of a monster somebody wants to attack; null when it is no monster of ours or it is taken.</summary>
    public MonsterGroup? OfActor(long actorId) => OfActor(actorId, fallen: false);

    /// <summary>The group of a monster, alive or fallen as is asked.</summary>
    public MonsterGroup? OfActor(long actorId, bool fallen)
    {
        lock (_gate)
            return _byActor.TryGetValue(actorId, out MonsterGroup? group) && !group.Fighting && group.BodiesOf is not null == fallen ? group : null;
    }

    /// <summary>Ours: how long the bodies of those beaten are there.</summary>
    internal static readonly TimeSpan Lying = TimeSpan.FromMinutes(5);

    /// <summary>The bodies of a group that was beaten stay where it was for a while, if there is anything to get of them.</summary>
    public async Task LeaveBodiesAsync(MonsterGroup beaten)
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            // Each corpse has its own lifetime, even when the fight involved a whole pack.
            foreach (var monster in beaten.Monsters)
            {
                if (!monster.Kind.LeavesBody || !monster.Kind.Collects.Any(collect => collect.Dead))
                    continue;
                var body = new WorldMonster(--_lastId, monster.Kind, monster.Level, monster.Place)
                    { Fallen = true, Direction = monster.Direction };
                var bodies = new MonsterGroup(--_lastId, beaten.Area, [body]) { BodiesOf = beaten };
                _groups.Add(bodies);
                _byActor.Add(body.Id, bodies);
                Show(bodies, news);
                // Drop removes unclaimed bodies when the dungeon copy closes.
                if (body.Place.Copy == 0 || (beaten.Area.Dungeon == 0 && Dungeons?.Of(body.Place.World) is null))
                    _ = RotAsync(bodies);
            }
        }
        await Population.TellAsync(news);
    }

    private async Task RotAsync(MonsterGroup bodies)
    {
        try
        {
            await Task.Delay(Lying, _clock, _stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await BeatenAsync(bodies);
    }

    private IEnumerable<MonsterGroup> Living => _groups.Where(group => group.BodiesOf is null);

    public IReadOnlyList<MonsterGroup> In(long world)
    {
        lock (_gate)
        {
            Fill(world, 0);
            return [.. Living.Where(group => (group.Middle.World, group.Middle.Copy) == (world, 0))];
        }
    }

    /// <summary>
    /// A fight begins with it: it stays where it is, for all to see, and nobody else can begin another. False when
    /// another fight was first.
    /// </summary>
    public bool Take(MonsterGroup group)
    {
        lock (_gate)
            return !group.Fighting && group.BodiesOf is null && _groups.Contains(group) && (group.Fighting = true);
    }

    /// <summary>Whom each one has just fought. Its client may still be showing the end of it, and would lose them out of the fight itself.</summary>
    private readonly Dictionary<WakfuConnection, MonsterGroup> _fought = [];

    /// <summary>Somebody is out of the fight against a group; nothing of that group is told to it until its client is done.</summary>
    public void Hold(MonsterGroup group, WakfuConnection fighter)
    {
        lock (_gate)
        {
            group.Watchers.Remove(fighter);
            _fought[fighter] = group;
        }
    }

    /// <summary>The client of somebody has closed its fight: it can let go of those in it, and see them again if they are still there.</summary>
    public async Task LetGoAsync(WakfuConnection fighter)
    {
        MonsterGroup? group;
        lock (_gate)
            if (!_fought.Remove(fighter, out group))
                return;
        await Population.TellAsync([(fighter, Despawn(group))]);
        await LookAsync(fighter);
    }

    internal Func<WakfuConnection, string, bool> Holds { get; init; } = (_, _) => false;

    /// <summary>Whether somebody is in a fight: its client shows nobody else then, and nobody walks for it alone.</summary>
    internal Func<WakfuConnection, bool> IsFighting { get; init; } = _ => false;
    private bool MaySee(WakfuConnection client, MonsterGroup group) =>
        (_fought.GetValueOrDefault(client) is not { } fought || (fought != group && fought != group.BodiesOf && fought != group.StoodFor))
        && (!group.Area.Staged || Holds(client, group.Area.When));

    /// <summary>The fight ended without beating it: it is back where it was.</summary>
    public async Task FreeAsync(MonsterGroup group)
    {
        List<(WakfuConnection, IToClient)> news = [];
        bool leaves;
        lock (_gate)
        {
            if (!group.Fighting)
                return;
            group.Fighting = false;
            leaves = group.Leaves;
            if (!leaves)
                Show(group, news);
        }

        if (leaves)
        {
            await BeatenAsync(group);
            return;
        }

        await Population.TellAsync(news);
        await Lost(group);
    }

    /// <summary>The group of the boss of a copy of a dungeon; null once it has been beaten.</summary>
    internal MonsterGroup? OfBoss(Place place)
    {
        lock (_gate)
            return _groups.FirstOrDefault(group => group is { BodiesOf: null, Area: { Boss: not 0, Dungeon: > 0, Passing: false } } && group.Middle.IsWith(place));
    }

    /// <summary>Somebody comes to a group in the place of one of its own, or as one more at the side of the last of them; null when it cannot be, as in a fight.</summary>
    internal async Task<MonsterGroup?> ReplaceAsync(MonsterGroup group, int which, int kind, Guest guest)
    {
        List<(WakfuConnection, IToClient)> news = [];
        MonsterGroup now;
        lock (_gate)
        {
            if (group.Fighting || which < InterventionStone.OneMore || which >= group.Monsters.Count || _kinds.GetValueOrDefault(kind) is not { } comes || !_groups.Contains(group))
                return null;
            bool more = which == InterventionStone.OneMore;
            WorldMonster goes = group.Monsters[more ? ^1 : which];
            Place stands = more ? Beside(goes.Place, [.. group.Monsters.Select(each => (each.Place.X, each.Place.Y))], IsFor, apart: 0) ?? goes.Place : goes.Place;
            int highest = Math.Max(comes.MinLevel, group.Area.MaxLevel > 0 ? Math.Min(comes.MaxLevel, group.Area.MaxLevel) : comes.MaxLevel);
            var own = new WorldMonster(--_lastId, comes, _dice.Next(comes.MinLevel, highest + 1), more ? stands : goes.Home) { Direction = DrawnSides.Nearest(WaysOf(comes), goes.Direction), Place = stands };
            now = new MonsterGroup(--_lastId, group.Area, more ? [.. group.Monsters, own] : [.. group.Monsters.Select((monster, at) => at == which ? own : monster)]) { Guests = [.. group.Guests, guest], Ordeal = group.Ordeal, Rules = group.Rules };
            Change(group, now, news);
        }

        await Population.TellAsync(news);
        return now;
    }

    /// <summary>A group is as it was before somebody came to it.</summary>
    internal async Task PutBackAsync(MonsterGroup group, MonsterGroup before)
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (group.Fighting || !_groups.Contains(group))
                return;
            before.StoodFor = group;
            Change(group, before, news);
        }

        await Population.TellAsync(news);
    }

    private void Change(MonsterGroup group, MonsterGroup now, List<(WakfuConnection, IToClient)> news)
    {
        _groups.Remove(group);
        Hide(group, news);
        foreach (WorldMonster monster in group.Monsters)
            _byActor.Remove(monster.Id);
        _groups.Add(now);
        foreach (WorldMonster monster in now.Monsters)
            _byActor[monster.Id] = now;
        Show(now, news);
    }

    /// <summary>All those that are free within so many cells are gone at once, for nothing.</summary>
    public async Task BlastAsync(Place middle, int cells)
    {
        List<MonsterGroup> hit;
        lock (_gate)
            hit = [.. Living.Where(group => group.Middle.World == middle.World && middle.Copy == 0 && !group.Area.Passing && !group.Fighting
                && Math.Abs(group.Middle.X - middle.X) + Math.Abs(group.Middle.Y - middle.Y) <= cells)];
        foreach (MonsterGroup group in hit)
            await BeatenAsync(group);
    }

    /// <summary>It is gone for good; after a while another one comes to the same area, but not in a copy of a world.</summary>
    public async Task BeatenAsync(MonsterGroup group)
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (group.LivingId != 0 && _groups.Contains(group)) LivingStore?.RemoveLiving(group.LivingId);
            if (!_groups.Remove(group))
                return;
            Hide(group, news);
            foreach (WorldMonster monster in group.Monsters)
                _byActor.Remove(monster.Id);
        }

        if (group.Middle.Copy == 0 && !group.Area.Passing && group.BodiesOf is null)
            _ = ComeBackAsync(group.Area);
        await Population.TellAsync(news);
        if (group.BodiesOf is null)
            await Beaten(group);
    }

    internal bool IsSpent(WorldMonster monster, int collect)
    {
        lock (_gate)
            return monster.Taken.Contains(collect);
    }

    // Claim and remove under the same lock as fighting, expiry and copy disposal.
    internal async Task<bool> HarvestAsync(MonsterGroup group, WorldMonster monster, int collect, int growthBonus)
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (group.Fighting || _byActor.GetValueOrDefault(monster.Id) != group || !monster.Taken.Add(collect))
                return false;
            if (monster.Fallen)
            {
                _byActor.Remove(monster.Id);
                _groups.Remove(group);
                Hide(group, news);
            }
            else
                foreach (var watcher in group.Watchers)
                    news.Add((watcher, new MonsterOffers(monster.Id, collect, Still: false)));
        }
        await Population.TellAsync(news);
        if (!monster.Fallen)
            _ = RegrowAsync(group, monster, collect, Crafts.ResourceFields.GrowthDelay(growthBonus));
        return true;
    }

    private async Task RegrowAsync(MonsterGroup group, WorldMonster monster, int collect, TimeSpan delay)
    {
        try
        {
            await Task.Delay(delay, _clock, _stop.Token);
        }
        catch (OperationCanceledException) { return; }
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (_byActor.GetValueOrDefault(monster.Id) != group || !monster.Taken.Remove(collect))
                return;
            foreach (var watcher in group.Watchers)
                news.Add((watcher, new MonsterOffers(monster.Id, collect, Still: true)));
        }
        await Population.TellAsync(news);
    }

    private static IEnumerable<IToClient> Spent(WorldMonster monster) =>
        monster.Taken.Select(collect => new MonsterOffers(monster.Id, collect, Still: false));

    /// <summary>How many monsters of some kinds there are in a world.</summary>
    public int Count(long world, IReadOnlyCollection<int> kinds)
    {
        lock (_gate)
            return Living.Where(group => group.Middle.World == world && group.Middle.Copy == 0).Sum(group => group.Monsters.Count(monster => kinds.Contains(monster.Kind.Id)));
    }

    internal int CountIn(Territory land, int breed)
    {
        lock (_gate)
            return _groups.Where(group => group.Middle.Copy == 0 && land.Has(group.Middle))
                .Sum(group => group.Monsters.Count(monster => monster.Kind.Id == breed));
    }

    /// <summary>How many monsters of each family there are in a territory.</summary>
    public IReadOnlyDictionary<int, int> CountIn(Territory land)
    {
        lock (_gate)
            return Living.Where(group => group.Middle.Copy == 0 && land.Has(group.Middle)).SelectMany(group => group.Monsters)
                .GroupBy(monster => monster.Kind.Family).ToDictionary(same => same.Key, same => same.Count());
    }

    /// <summary>Monsters of a family come out of the ground.</summary>
    public Task HatchAsync(int family, Place place) => Territories?.KindsOf(family).Select(kind => kind.Id).ToArray() is { Length: > 0 } kinds
        ? BringAsync(new MonsterArea(place.World, place.X, place.Y, 2, 1, kinds) { Passing = true, Biggest = 2 }) : Task.CompletedTask;

    /// <summary>Brings the groups of an area to the world, for a while or until they are beaten.</summary>
    public async Task<IReadOnlyList<MonsterGroup>> BringAsync(MonsterArea area, long copy = 0, bool rare = false)
    {
        List<(WakfuConnection, IToClient)> news = [];
        List<MonsterGroup> come = [];
        lock (_gate)
        {
            Fill(area.World, copy);
            for (int left = area.Groups; left > 0; left--)
                if (Gather(area, copy) is { } group)
                {
                    if (rare && copy == 0 && LivingStore != null)
                        group.LivingId = LivingStore.SaveLiving(area.World, System.Text.Json.JsonSerializer.Serialize(
                            group.Monsters.Select(m => new SavedRare(m.Kind.Id, m.Level, m.Home))));
                    come.Add(group);
                    Show(group, news);
                }
        }

        await Population.TellAsync(news);
        return come;
    }

    /// <summary>Whether some are still about.</summary>
    public bool IsAbout(MonsterGroup group)
    {
        lock (_gate)
            return _groups.Contains(group);
    }

    /// <summary>The first of a group goes along a road, cell after cell from where it is; false when it cannot.</summary>
    public async Task<bool> MarchAsync(MonsterGroup group, IReadOnlyList<Place> road)
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (group.Fighting || !_groups.Contains(group) || road.Count == 0)
                return false;
            WorldMonster monster = group.Monsters[0];
            Place start = road[0], at = start;
            List<Step> steps = [];
            foreach (Place next in road.Skip(1))
            {
                if (Steps(at).Where(way => way.Place == next).Select(way => (Step?)way.Step).FirstOrDefault() is not { } step)
                    return false;
                steps.Add(step);
                at = next;
            }

            if (steps.Count > 0)
            {
                monster.Direction = steps[^1].Direction;
                var walk = new ActorWalk(monster.Id, new WalkPath(start.X, start.Y, start.Altitude, steps));
                news.AddRange(group.Watchers.Select(client => (client, (IToClient)walk)));
            }

            monster.Place = monster.Home = at;
            Show(group, news);
        }

        await Population.TellAsync(news);
        return true;
    }

    /// <summary>Takes some groups away; those in a fight go when it ends.</summary>
    public async Task SendAwayAsync(IEnumerable<MonsterGroup> groups)
    {
        foreach (MonsterGroup group in groups)
        {
            lock (_gate)
                if (group.Fighting)
                {
                    group.Leaves = true;
                    continue;
                }

            await BeatenAsync(group);
        }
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
            Fill(character.Place.World, character.Place.Copy);
            foreach (MonsterGroup group in _groups)
            {
                bool near = Population.InSight(character.Place, group.Middle, group.Watchers.Contains(client));
                bool visible = near && MaySee(client, group);
                if (visible && group.Watchers.Add(client))
                    news.AddRange(Seen(group).Select(each => (client, each)));
                else if ((!near || (group.Area.Staged && !visible)) && group.Watchers.Remove(client))
                    news.Add((client, Despawn(group)));
            }
        }

        return Population.TellAsync(news);
    }

    /// <summary>Somebody leaves its world, or the game.</summary>
    /// <returns>What its client has to forget, if it is still there.</returns>
    public IReadOnlyList<IToClient> Forget(WakfuConnection client)
    {
        lock (_gate)
        {
            _present.Remove(client);
            List<IToClient> seen = [.. _groups.Where(group => group.Watchers.Remove(client)).Select(Despawn)];
            if (_fought.Remove(client, out MonsterGroup? fought))
                seen.Add(Despawn(fought));
            if (client.Character is { Place: { Copy: not 0 } place } && !_present.Any(other => other.Character?.Place.IsWith(place) == true))
                _empty[(place.World, place.Copy)] = _clock.GetUtcNow();
            return seen;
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
            if (IsOn(area) && Gather(area, 0) is { } group)
                Show(group, news);
        }

        await Population.TellAsync(news);
    }

    /// <summary>The date the world goes by, for the areas that are only there during a feast.</summary>
    internal Func<DateTime> Today { get; init; } = () => DateTime.UtcNow;

    private static readonly TimeSpan BetweenFeasts = TimeSpan.FromMinutes(1);

    /// <summary>The areas of a feast whose monsters have been put where they live.</summary>
    private readonly HashSet<MonsterArea> _feasts = new(ReferenceEqualityComparer.Instance);
    private DateTimeOffset _feastsAt;

    private bool IsOn(MonsterArea area) => area.During.Length == 0 || Quests.PlayerQuestions.IsTime(area.During, Today());

    /// <summary>A feast that begins brings its monsters to the worlds where somebody has been, and one that is over takes them away, but those who are fighting.</summary>
    internal async Task TurnFeastsAsync()
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            _feastsAt = _clock.GetUtcNow() + BetweenFeasts;
            foreach (MonsterArea area in _areas.SelectMany(each => each).Where(each => each.During.Length > 0))
                if (!IsOn(area))
                {
                    _feasts.Remove(area);
                    foreach (MonsterGroup group in _groups.Where(each => !each.Fighting && ReferenceEquals(each.Area, area)).ToList())
                    {
                        Hide(group, news);
                        _groups.Remove(group);
                        foreach (WorldMonster monster in group.Monsters)
                            _byActor.Remove(monster.Id);
                    }
                }
                else if (_filled.Contains((area.World, 0)) && _feasts.Add(area))
                    for (int count = 0; count < area.Groups; count++)
                        if (Gather(area, 0) is { } group)
                            Show(group, news);
        }

        await Population.TellAsync(news);
    }

    /// <summary>The monsters of a world are there from the first time somebody looks at it.</summary>
    private void Fill(long world, long copy)
    {
        _empty.Remove((world, copy));
        if (!_filled.Add((world, copy)))
            return;
        foreach (var (old, _) in _empty.Where(each => each.Value + Kept < _clock.GetUtcNow()).ToList())
            Drop(old);
        if (copy == 0) RestoreLiving(world);
        foreach (MonsterArea area in _areas[world].Select(area => Dungeons?.InItsRoom(area) ?? area).Concat(Dungeons?.AreasOf(world).Where(area => area.Order == 0) ?? []).Concat(Territories?.AreasOf(world) ?? []))
        {
            if (!IsOn(area) || area.During.Length > 0 && (copy != 0 || !_feasts.Add(area)))
                continue;
            for (int count = 0; count < area.Groups; count++)
                Gather(area, copy);
        }
    }

    private void Drop((long World, long Copy) old)
    {
        _empty.Remove(old);
        _filled.Remove(old);
        Dropped(old.World, old.Copy);
        foreach (MonsterGroup group in _groups.Where(group => (group.Middle.World, group.Middle.Copy) == old).ToList())
        {
            _groups.Remove(group);
            foreach (WorldMonster monster in group.Monsters)
                _byActor.Remove(monster.Id);
        }
    }

    /// <summary>Whether a copy of a world is still as somebody left it.</summary>
    public bool IsKept(long world, long copy)
    {
        lock (_gate)
            return _filled.Contains((world, copy));
    }

    /// <summary>A number for somebody who is only in a fight.</summary>
    public long NextId()
    {
        lock (_gate)
            return --_lastId;
    }

    /// <param name="tried">How many places have been tried that had no room for all of them.</param>
    private MonsterGroup? Gather(MonsterArea area, long copy, int tried = 0)
    {
        Monster[] kinds = [.. area.Monsters.Select(id => _kinds.GetValueOrDefault(id)).OfType<Monster>()];
        if (kinds.Length == 0 || Somewhere(area, copy) is not { } middle)
            return null;

        List<WorldMonster> monsters = [];
        HashSet<(int, int)> taken = [];
        int size = area.Together ? kinds.Length : area.SizeFor(_dice);
        int first = _kinds.ContainsKey(area.Boss) || _kinds.ContainsKey(area.Leader) ? 1 : 0;
        // Out in the world a leader goes with all sorts of its family; the rooms of dungeons have their own ways.
        IReadOnlyList<Monster>? following = area.Together ? kinds
            : area.Mixed || area is { Leader: > 0, Dungeon: 0 } && first > 0 ? MonsterArea.Following(kinds, size - first, _dice) : null;
        for (int left = size; left > 0; left--)
        {
            bool Fits(Place cell) => area.Within?.Invoke(cell) != false && IsFor(cell);
            // Where the maps let no monster be, as in some rooms of stories, they are around the first one all the same; so are those that
            // the group cannot do without. Where there is no room for more of the others, it is smaller.
            bool anywhere = area.Ground is null && (area.Together || monsters.Count < area.Smallest || !IsFor(middle));
            Place? place = monsters.Count == 0 ? middle : IsFor(middle) ? Beside(middle, taken, Fits) : null;
            // When it is said how many they are all of them come, however far or close together they have to stand.
            if (following is not null && IsFor(middle))
                place ??= Beside(middle, taken, Fits, 2 * Roam) ?? Beside(middle, taken, Fits, 2 * Roam, apart: 0);
            if (place is null && following is not null && (area.Radius > 0 || area.Ground is not null) && tried < MostPlaces)
                return Gather(area, copy, tried + 1);
            place ??= anywhere ? Beside(middle, taken, area.Within) : null;
            if (place is not { } own)
                break;
            taken.Add((own.X, own.Y));
            Monster kind = area.Together ? kinds[monsters.Count] : monsters.Count == 0 && _kinds.GetValueOrDefault(area.Boss != 0 ? area.Boss : area.Leader) is { } boss ? boss
                : following is not null ? following[monsters.Count - first] : kinds[_dice.Next(kinds.Length)];
            int highest = Math.Max(kind.MinLevel, area.MaxLevel > 0 ? Math.Min(kind.MaxLevel, area.MaxLevel) : kind.MaxLevel);
            monsters.Add(new WorldMonster(--_lastId, kind, kind.MinLevel >= Monster.OfAnyLevel && area.Level > 0 ? area.Level : _dice.Next(kind.MinLevel, highest + 1), own)
            {
                Direction = WaysOf(kind) is var ways ? ways[_dice.Next(ways.Length)] - '0' : 0,
            });
        }

        var group = new MonsterGroup(--_lastId, area, monsters) { Rules = [.. area.Drawn.Select(state => (state, _dice.Next(1, 3)))] };
        _groups.Add(group);
        foreach (WorldMonster monster in monsters)
            _byActor[monster.Id] = group;
        return group;
    }

    /// <summary>Whether the maps of the client let monsters be in a place, and players get to it.</summary>
    private bool IsFor(Place place) => _maps.IsForMonsters(place) && !_maps.IsNook(place);

    /// <summary>
    /// A cell of the area for a group: one that is for monsters, or at least dry, and that players walk to when they do to
    /// the middle of the area. Where it has none, or is a single cell, it is as whoever made the area said.
    /// </summary>
    private Place? Somewhere(MonsterArea area, long copy)
    {
        if (area.Radius == 0 && area.Ground is null)
            return Somewhere(area, copy, null);
        bool open = area.Ground is null && _maps.Nearest(area.World, area.X, area.Y, reach: 2) is { } middle && _maps.IsReached(middle);
        bool IsOpen(Place place) => !_maps.IsNook(place) && (!open || _maps.IsReached(place));
        return Somewhere(area, copy, place => _maps.IsForMonsters(place) && IsOpen(place))
            ?? Somewhere(area, copy, place => !_maps.IsWater(place) && IsOpen(place)) ?? Somewhere(area, copy, null);
    }

    /// <summary>A cell of the area that is far from the other groups, when one is found soon enough.</summary>
    private Place? Somewhere(MonsterArea area, long copy, Func<Place, bool>? fits)
    {
        Place? found = null;
        for (int left = Tries; left > 0; left--)
        {
            int x = area.X + _dice.Next(-area.Radius, area.Radius + 1), y = area.Y + _dice.Next(-area.Radius, area.Radius + 1);
            Place? drawn = area.Ground is { Count: > 0 } ground ? ground[_dice.Next(ground.Count)] : _maps.Nearest(area.World, x, y, reach: 2, fits);
            if (drawn is not { } place || fits?.Invoke(place) == false || Steps(place).Count() < 2)
                continue;
            found = place = place with { Copy = copy };
            if (Living.All(group => !group.Middle.IsWith(place) || Far(group.Middle, place) > 2 * Roam))
                break;
        }

        return found;
    }

    /// <param name="reach">How far it may be.</param>
    /// <param name="apart">How many cells there are at least to the others.</param>
    private Place? Beside(Place middle, HashSet<(int, int)> taken, Func<Place, bool>? within, int reach = Roam, int apart = 1)
    {
        Queue<Place> left = new([middle]);
        HashSet<Place> seen = [middle];
        while (left.TryDequeue(out Place place))
        {
            if (!taken.Any(cell => Math.Abs(cell.Item1 - place.X) <= apart && Math.Abs(cell.Item2 - place.Y) <= apart))
                return place;
            foreach (var (_, next) in Steps(place))
                if (Far(middle, next) <= reach && within?.Invoke(next) != false && seen.Add(next))
                    left.Enqueue(next);
        }

        return null;
    }

    /// <summary>The cells one step away, along the four ways monsters look.</summary>
    private IEnumerable<(Step Step, Place Place)> Steps(Place from) => _maps.Steps(from);

    private static int Far(Place one, Place other) => Math.Max(Math.Abs(one.X - other.X), Math.Abs(one.Y - other.Y));

    private void Show(MonsterGroup group, List<(WakfuConnection, IToClient)> news)
    {
        foreach (WakfuConnection client in _present)
            if (client.Character is { } character && Population.InSight(character.Place, group.Middle) && MaySee(client, group) && group.Watchers.Add(client))
                news.AddRange(Seen(group).Select(each => (client, each)));
    }

    private static void Hide(MonsterGroup group, List<(WakfuConnection, IToClient)> news)
    {
        foreach (WakfuConnection client in group.Watchers)
            news.Add((client, Despawn(group)));
        group.Watchers.Clear();
    }

    /// <summary>All that somebody has to hear of a group when it comes into sight.</summary>
    private static IEnumerable<IToClient> Seen(MonsterGroup group) =>
    [
        Spawn(group), .. group.Circles,
        .. group.Monsters.Where(monster => monster.Fallen).Select(monster => new MonsterProperty(monster.Id, MonsterProperty.Dead)), .. group.Monsters.SelectMany(Spent),
    ];

    private static ActorSpawn Spawn(MonsterGroup group) =>
        new([.. group.Monsters.Select(monster => new SpawnedActor(ActorKind.Monster, monster.Id, monster.Sheet(group).Pack()))]);

    private static ActorDespawn Despawn(MonsterGroup group) =>
        new([.. group.Monsters.Select(monster => ((int, long))(ActorKind.Monster, monster.Id))]);

    private async Task WalkAroundAsync()
    {
        using var timer = new PeriodicTimer(BetweenWalks, _clock);
        try
        {
            await timer.EachAsync(async () =>
            {
                List<(WakfuConnection, IToClient)> news = [];
                lock (_gate)
                    foreach (MonsterGroup group in _groups)
                        if (!group.Fighting && group.BodiesOf is null && _dice.Next(3) == 0 && group.Watchers.Any(watcher => !IsFighting(watcher)))
                            Stray(group, news);
                await Population.TellAsync(news);
                if (_clock.GetUtcNow() >= _feastsAt)
                    await TurnFeastsAsync();
            }, _stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>One of the group takes a few steps, never onto another nor far from where it belongs.</summary>
    internal void Stray(MonsterGroup group, List<(WakfuConnection, IToClient)> news)
    {
        WorldMonster monster = group.Monsters[_dice.Next(group.Monsters.Count)];
        if (WaysOf(monster.Kind) != DrawnSides.Ways)
            return;                                      // it would be left looking the way it went, and nobody would see it
        Place start = monster.Place, at = start;
        List<Step> steps = [];
        bool free = !IsFor(monster.Home);
        for (int left = _dice.Next(1, LongestWalk + 1); left > 0; left--)
        {
            var ways = Steps(at).Where(way => way.Place != start && Far(monster.Home, way.Place) <= Roam && group.Area.Within?.Invoke(way.Place) != false && (free || IsFor(way.Place))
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
