using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Bots;

/// <summary>Where a simulated player can be and where it can walk to, by the client's own ground.</summary>
internal sealed class BotGround(WorldMaps maps, Territories territories, WorldElements elements, Population population)
{
    /// <summary>Astrub and the cities of the four nations.</summary>
    private static readonly long[] Towns = [527, 1134, 1135, 1136, 1137];

    /// <summary>The island of those who begin, whose monsters are part of its lessons.</summary>
    private const long FirstIsland = 1385;

    /// <summary>How far from the middle of a town, or from some monsters, one comes in, in steps.</summary>
    private const int NearTown = 22, NearPrey = 14, Least = 4;

    /// <summary>The steps of the longest stroll, and how far from where it came in one goes, in cells.</summary>
    private const int LongestStroll = 12, Roam = 28;

    /// <summary>How far away it notices monsters, the steps it takes to them, and how near it goes.</summary>
    private const int Notice = 40, LongestHunt = 60, Beside = 3;

    /// <summary>Ours: monsters with somebody this near are left to them.</summary>
    private const int Theirs = 25;

    /// <summary>How many levels under its own its prey may be, the most there may be together, and how many there usually are.</summary>
    private const int Under = 50, MostPrey = 3, UsualPrey = 2;

    /// <summary>It is by itself, so all of them together have at most this much of each hundred of its own health.</summary>
    private const int Fair = 100;

    /// <summary>Of how many places it chooses one: those with the strongest it can beat.</summary>
    private const int Best = 5;

    /// <summary>The kinds that live in each world, with the level they begin at and the health they have then.</summary>
    private readonly Lazy<(long World, int Level, int Health)[]> _wilds = new(() =>
        [.. territories.All.Where(each => each.World != FirstIsland)
            .SelectMany(each => each.Protector.Monsters.SelectMany(wanted => territories.KindsOf(wanted.Family)).Select(kind => (each.World, kind.MinLevel, kind.At(FighterStat.Health, kind.MinLevel))))
            .Distinct()]);

    /// <summary>The lowest level it goes against: there is not much near those of the highest that one can beat alone.</summary>
    private static int LowestFor(int level) => level - Math.Max(Under, level / 2);

    /// <summary>Somewhere to come in: in a town, or where there are monsters of about its level.</summary>
    /// <param name="towns">In how many of each hundred times it is a town.</param>
    public Place? Somewhere(int level, int health, int towns, Random dice) =>
        dice.Next(100) < towns ? InTown(dice) : InTheWild(level, health, dice) ?? InTown(dice);

    // Cache one connected district per nation. Patrols share the same patch of
    // countryside as workers, even when they are signed in at different times.
    private readonly Dictionary<int, Place> _districts = [];
    internal Place? District(CitizenProfile profile, Crafts.ResourceFields? fields, Random dice)
    {
        lock (_districts)
        {
            if (!_districts.TryGetValue(profile.Nation, out var centre))
            {
                if (fields is not null)
                    foreach (long world in territories.All.Where(t => t.Protector.Nation == profile.Nation && t.Protector.Resources.Count > 0)
                        .Select(t => t.World).Distinct().OrderBy(w => w == profile.Capital ? 0 : 1).Take(6))
                    {
                        var sites = fields.In(world).Where(r => r.Always == 0 && !r.Planted &&
                            r.Kind.Kind is ResourceKind.Tree or ResourceKind.Crop or ResourceKind.Plant &&
                            territories.KeeperAt(r.Place) is { } p && p.Nation == profile.Nation &&
                            p.Resources.Any(w => w.Family == (int)r.Kind.Kind)).ToArray();
                        foreach (var site in sites.OrderBy(_ => dice.Next()).Take(16))
                            if (maps.Nearest(world, site.Place.X, site.Place.Y, 3) is { } spot &&
                                territories.KeeperAt(spot)?.Nation == profile.Nation && Around(spot, 8).Count >= 65)
                            {
                                _districts[profile.Nation] = spot;
                                break;
                            }
                        if (_districts.ContainsKey(profile.Nation)) break;
                    }
                if (!_districts.TryGetValue(profile.Nation, out centre))
                {
                    if (TradingPost(profile.Capital, dice) is not { } board) return null;
                    _districts[profile.Nation] = centre = board;
                }
            }
            return Near(centre, 7, dice) ?? centre;
        }
    }

    internal Place? TradingPost(long world, Random dice)
    {
        foreach (var board in elements.Of(world).Values.Where(e => e.Kind == ElementKind.MarketBoard).OrderBy(_ => dice.Next()))
            if (maps.Nearest(world, board.X, board.Y, 3) is { } place)
            {
                var cells = Around(place, 4).Keys.Where(p => Far(place, p) >= 2 &&
                    Math.Max(Math.Abs(p.X - board.X), Math.Abs(p.Y - board.Y)) <= 5).ToArray();
                if (cells.Length != 0) return cells[dice.Next(cells.Length)];
            }
        return null;
    }

    internal WalkPath? ToMarket(Place here)
    {
        var boards = elements.Of(here.World).Values.Where(e => e.Kind == ElementKind.MarketBoard &&
            Math.Abs(e.X - here.X) + Math.Abs(e.Y - here.Y) <= 38).ToArray();
        if (boards.Length == 0) return null;
        bool NearBoard(Place p) => boards.Any(e => Math.Max(Math.Abs(p.X - e.X), Math.Abs(p.Y - e.Y)) <= 5);
        if (NearBoard(here)) return new WalkPath(here.X, here.Y, here.Altitude, []);
        var route = Around(here, 32, NearBoard);
        var end = route.Keys.Last();
        if (!NearBoard(end)) return null;
        var way = Way(route, here, end);
        return way with { Steps = [.. way.Steps.Take(LongestStroll)] };
    }

    public Place? InTown(Random dice)
    {
        long town = Towns[dice.Next(Towns.Length)];
        WorldElement[] middles = [.. elements.Of(town).Values.Where(each => each.Kind is ElementKind.Zaap or ElementKind.Phoenix)];
        return middles.Length == 0 ? null : Near(middles[dice.Next(middles.Length)] is var middle ? maps.Nearest(town, middle.X, middle.Y, Least) : null, NearTown, dice);
    }

    private Place? InTheWild(int level, int health, Random dice)
    {
        long[] worlds = [.. _wilds.Value.Where(each => each.Level <= level && each.Level >= LowestFor(level) && 100L * UsualPrey * each.Health <= (long)Fair * health)
            .GroupBy(each => each.World).OrderByDescending(same => same.Max(each => each.Level)).Take(dice.Next(3) == 0 ? int.MaxValue : Best).Select(same => same.Key)];
        if (worlds.Length == 0 || population.Monsters is not { } monsters)
            return null;
        MonsterGroup[] prey = [.. monsters.In(worlds[dice.Next(worlds.Length)]).Where(group => Suits(group, level, health))];
        return prey.Length == 0 ? null : Near(prey[dice.Next(prey.Length)].Middle, NearPrey, dice);
    }

    private Place? Near(Place? middle, int steps, Random dice)
    {
        if (middle is not { } from)
            return null;
        Place[] all = [.. Around(from, steps).Keys.Where(place => Far(place, from) >= Least)];
        return all.Length == 0 ? null : all[dice.Next(all.Length)];
    }

    /// <summary>A stroll that does not go far from home; null when there is nowhere to go.</summary>
    public WalkPath? Stroll(Place from, Place home, Random dice)
    {
        var around = Around(from, dice.Next(Least, LongestStroll + 1));
        Place[] goals = [.. around.Keys.Where(place => Far(place, from) >= Least)];
        Place[] close = [.. goals.Where(place => !place.IsWith(home) || Far(place, home) <= Roam)];
        goals = close.Length > 0 ? close : goals;
        return goals.Length == 0 ? null : Way(around, from, goals[dice.Next(goals.Length)]);
    }

    /// <summary>The nearest monsters it would fight; none that somebody else may be after.</summary>
    public MonsterGroup? Prey(Place from, int level, int health, IReadOnlyList<int>? wanted = null)
    {
        if (population.Monsters is not { } monsters)
            return null;
        return monsters.With(from).Where(group => Far(group.Middle, from) <= Notice && Suits(group, level, health)
            && (wanted is null || group.Monsters.Any(monster => wanted.Contains(monster.Kind.Id)))).OrderBy(group => Far(group.Middle, from)).FirstOrDefault(group => CanHunt(group, level, health));
    }

    /// <summary>Whether nobody fights those monsters, nor is about to.</summary>
    public bool CanHunt(MonsterGroup group, int level, int health) => Suits(group, level, health)
        && !population.Everybody().Any(each => !each.IsSimulated && each.Character?.Place is { } place && place.IsWith(group.Middle) && Far(place, group.Middle) <= Theirs);

    /// <summary>The way to some monsters; empty when it is already beside them, null when there is none.</summary>
    public WalkPath? WayTo(MonsterGroup prey, Place from)
    {
        Place goal = prey.Monsters[0].Place;
        if (Far(from, goal) <= Beside)
            return new WalkPath(from.X, from.Y, from.Altitude, []);
        var around = Around(from, LongestHunt, place => Far(place, goal) <= Beside);
        Place end = around.Keys.Last();
        return Far(end, goal) <= Beside ? Way(around, from, end) : null;
    }

    /// <summary>Those that live there, and neither of a dungeon, nor of a challenge, nor of a story.</summary>
    private static bool Suits(MonsterGroup group, int level, int health) =>
        group is { Fighting: false, After: null, Area: { Passing: false, Dungeon: 0, Boss: 0 } } && group.Monsters.Count <= MostPrey
        && group.Monsters.All(monster => monster.Level <= level && monster.Level >= LowestFor(level))
        && 100L * group.Monsters.Sum(monster => (long)monster.Kind.At(FighterStat.Health, monster.Level)) <= (long)Fair * health;

    /// <summary>The places it can walk to, nearest first, and from where it comes to each of them.</summary>
    /// <param name="until">Stops at the first one for which it holds, which is then the last.</param>
    private Dictionary<Place, (Place Before, Step Step)> Around(Place from, int steps, Func<Place, bool>? until = null)
    {
        Dictionary<Place, (Place, Step)> found = new() { [from] = default };
        Queue<(Place Place, int Left)> open = new([(from, steps)]);
        while (open.TryDequeue(out var here))
            if (here.Left > 0)
                foreach (var (step, next) in maps.Steps(here.Place))
                {
                    if (!found.TryAdd(next, (here.Place, step)))
                        continue;
                    if (until?.Invoke(next) == true)
                        return found;
                    open.Enqueue((next, here.Left - 1));
                }

        return found;
    }

    private static WalkPath Way(Dictionary<Place, (Place Before, Step Step)> around, Place from, Place to)
    {
        List<Step> steps = [];
        for (Place at = to; at != from; at = around[at].Before)
            steps.Add(around[at].Step);
        steps.Reverse();
        return new WalkPath(from.X, from.Y, from.Altitude, steps);
    }

    /// <summary>A bounded search, taking just the first stretch before looking again.</summary>
    public WalkPath? Towards(Place from, Place goal, int reach)
    {
        if (!from.IsWith(goal) || Far(from, goal) <= reach)
            return null;
        var around = Around(from, LongestHunt, cell => Far(cell, goal) <= reach);
        Place end = around.Keys.MinBy(cell => Far(cell, goal));
        if (Far(end, goal) >= Far(from, goal))
            return null;
        WalkPath way = Way(around, from, end);
        return new WalkPath(from.X, from.Y, from.Altitude, [.. way.Steps.Take(LongestStroll)]);
    }

    public Place? Landmark(Place from, Random dice)
    {
        WorldElement[] sights = [.. elements.Of(from.World).Values.Where(each =>
            each.Kind is ElementKind.Zaap or ElementKind.Phoenix or ElementKind.Drago or ElementKind.MarketBoard or ElementKind.Teleporter
            && Math.Max(Math.Abs(each.X - from.X), Math.Abs(each.Y - from.Y)) is > Roam and <= 160)];
        if (sights.Length == 0)
            return null;
        WorldElement goal = sights[dice.Next(sights.Length)];
        return new Place(from.World, goal.X, goal.Y, goal.Altitude) { Copy = from.Copy };
    }

    internal static int Far(Place one, Place other) => Math.Max(Math.Abs(one.X - other.X), Math.Abs(one.Y - other.Y));
}
