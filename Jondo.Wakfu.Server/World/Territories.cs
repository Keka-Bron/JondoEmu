using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// Who lives in each territory of the worlds. The client's list of worlds says how far it goes and what lives and grows
/// there; its protector, where it stands and how many of each family it wants.
/// </summary>
public sealed class Territories
{
    /// <summary>The family that goes in groups of three at most.</summary>
    private const int BowMeows = 302;

    /// <summary>
    /// The Celestial Island, where everybody begins at level 1 and alone, and the most that go together there. Ours: the client says nothing of it, and with the usual sizes
    /// eight of its ten groups were of three to seven, for somebody of 60 health who takes six from them in a turn.
    /// </summary>
    internal const long FirstIsland = 1385;
    private const int MostForBeginners = 2;

    /// <summary>Whoever is this much above the lowest of its family is another boss of its dungeon.</summary>
    private const int SameKindOfLevel = 12;

    private readonly WorldMaps _maps;
    private readonly ILookup<int, Monster> _families;
    private readonly HashSet<int> _bosses;
    private readonly ILookup<int, Dungeon> _dungeons;
    private readonly ILookup<long, (Territory Land, Protector Protector)> _byWorld;

    public Territories(string clientFolder, WorldMaps maps, IReadOnlyDictionary<int, Monster> kinds, Dungeons dungeons)
    {
        _maps = maps;
        _families = kinds.Values.ToLookup(kind => kind.Family);
        _bosses = [.. dungeons.All.Select(dungeons.BossOf)];
        _dungeons = dungeons.All.SelectMany(dungeon => dungeon.Monsters.Where(kinds.ContainsKey).Select(kind => (kinds[kind].Family, dungeon)))
            .Distinct().ToLookup(each => each.Family, each => each.dungeon);
        IReadOnlyList<Territory> whole = Territory.All(clientFolder);
        Dictionary<int, Territory> named = whole.Where(land => land.Squares.Count > 0 && maps.Exists(land.World)).DistinctBy(land => land.Id).ToDictionary(land => land.Id);
        _held = Protector.All(clientFolder).Where(each => named.ContainsKey(each.Zone)).GroupBy(each => each.Zone).Select(same => same.MaxBy(each => each.Id)!)
            .ToLookup(each => named[each.Zone].World, each => (named[each.Zone], each));
        Dictionary<int, Territory> lands = whole.Where(land => land.Families.Count > 0 && maps.Exists(land.World)).DistinctBy(land => land.Id).ToDictionary(land => land.Id);
        _byWorld = Protector.All(clientFolder).Where(each => each.Monsters.Count > 0 && lands.ContainsKey(each.Zone))
            .GroupBy(each => each.Zone).Select(same => same.MaxBy(each => each.Id)!)
            .ToLookup(each => lands[each.Zone].World, each => (lands[each.Zone], each));
    }

    public IEnumerable<long> Worlds => _byWorld.Select(world => world.Key);

    /// <summary>All the protectors that stand in some world.</summary>
    public IEnumerable<(long World, Protector Protector)> All => _byWorld.SelectMany(world => world.Select(each => (world.Key, each.Protector)));

    /// <summary>The same with those of the capitals, whose land wants no monsters.</summary>
    public IEnumerable<(long World, Protector Protector)> Keepers => _held.SelectMany(world => world.Select(each => (world.Key, each.Protector)));

    /// <summary>The territories of a world: their protectors, and what of its ground is theirs and players can walk to.</summary>
    public IReadOnlyList<(Protector Protector, IReadOnlyList<Place> Ground)> Of(long world) =>
        [.. _byWorld[world].Select(each => (each.Protector, (IReadOnlyList<Place>)[.. _maps.BlocksOf(world).Values.Where(block => each.Land.Squares.Contains((SquareOf(block.X), SquareOf(block.Y)))).SelectMany(block => Cells(world, block)).Where(_maps.IsReached)]))];

    /// <summary>What the client says of the territory of a protector.</summary>
    public Territory LandOf(Protector protector) => _byWorld.SelectMany(world => world).First(each => each.Protector.Id == protector.Id).Land;

    /// <summary>Whose the ground is that somebody stands on; null when it is nobody's.</summary>
    public Protector? At(Place place) => place.Copy != 0 ? null
        : _byWorld[place.World].FirstOrDefault(each => each.Land.Has(place)).Protector;

    /// <summary>All the lands that somebody looks after, those of the capitals too: no monsters are wanted there, but they are of a nation, with its laws and taxes.</summary>
    private readonly ILookup<long, (Territory Land, Protector Protector)> _held;

    /// <summary>Each of those that look after some land, with it: the ones of <see cref="All"/> and of <see cref="Keepers"/>.</summary>
    public IEnumerable<(Territory Land, Protector Protector)> Kept => _byWorld.Concat(_held).SelectMany(world => world).DistinctBy(each => each.Protector.Id);

    /// <summary>Every land of a world that somebody looks after, whether anything lives in it or not.</summary>
    public IEnumerable<(Territory Land, Protector Protector)> KeptIn(long world) => _byWorld[world].Concat(_held[world]).DistinctBy(each => each.Land.Id);

    /// <summary>Who looks after the ground that somebody stands on, whether it wants monsters or not; null when nobody does.</summary>
    public Protector? KeeperAt(Place place) => place.Copy != 0 ? null
        : At(place) ?? _held[place.World].FirstOrDefault(each => each.Land.Has(place)).Protector;

    /// <summary>The land of a capital that somebody stands on, where nothing is wanted; null anywhere else.</summary>
    public Territory? CapitalAt(Place place) => place.Copy != 0 || At(place) is not null ? null
        : _held[place.World].FirstOrDefault(each => each.Land.Has(place)).Land;

    public IReadOnlyList<MonsterArea> AreasOf(long world) =>
    [
        .. Of(world).Where(territory => territory.Ground.Count > 0).SelectMany(territory => territory.Protector.Monsters.Select(wanted =>
        {
            Monster[] kinds = KindsOf(wanted.Family);
            int most = kinds.Length == 0 ? 0 : world == FirstIsland ? MostForBeginners : wanted.Family == BowMeows ? 3 : Sizes.Count;
            int groups = (int)(Wished(wanted) / Average(most));
            return new MonsterArea(world, territory.Protector.X, territory.Protector.Y, 0, kinds.Length == 0 ? 0 : groups, [.. kinds.Select(kind => kind.Id)])
            {
                Name = $"Territory {territory.Protector.Id}, family {wanted.Family}", Biggest = most, Sizes = [.. Sizes.Take(most)], Ground = territory.Ground,
            };
        }).Where(area => area.Groups > 0)),
    ];

    /// <summary>
    /// How often a group is of one monster, of two and so on up to seven, in hundredths, as the game's developers told in
    /// their notes about the experience, whatever the level. Those who play the official game say that only the Bow Meows go in few.
    /// </summary>
    internal static IReadOnlyList<int> Sizes { get; } = [10, 17, 17, 17, 17, 17, 5];

    internal static double Average(int most) => Sizes.Take(most).Select((often, size) => often * (size + 1.0)).Sum() / Math.Max(1, Sizes.Take(most).Sum());

    /// <summary>
    /// Ours: how many of a family there are in a territory that nobody has touched. They are as many as its protector wants,
    /// a little over the fewest, so that those hunted for a while do not spoil its mood nor those that come with a quest.
    /// </summary>
    internal static int Wished(Wanted wanted) => wanted.Fewest > 0 ? wanted.Fewest + (wanted.Most - wanted.Fewest) / 3 : wanted.Most / 2;

    /// <summary>Those that go with one: the usual ones of its family.</summary>
    public IReadOnlyList<int> With(int kind) => _families.FirstOrDefault(family => family.Any(each => each.Id == kind)) is { } own ? [.. KindsOf(own.Key).Select(each => each.Id)] : [];

    /// <summary>
    /// The usual ones of a family: those of its dungeon but the boss, or whoever can be fought when it has none. The dungeons
    /// that have an archmonster of their own, which only comes when it is called there, have it in their list as well.
    /// </summary>
    internal Monster[] KindsOf(int family)
    {
        HashSet<int> usual = [.. _dungeons[family].Where(dungeon => dungeon.Rooms > 0).SelectMany(dungeon => dungeon.Monsters)];
        Monster[] kinds = [.. _families[family].Where(kind => usual.Contains(kind.Id) && !_bosses.Contains(kind.Id) && kind is { CanBeAttacked: true, Rank: MonsterRank.Common })];
        if (kinds.Length > 0)
            return [.. kinds.Where(kind => kind.MinLevel <= kinds.Min(each => each.MinLevel) + SameKindOfLevel)];
        Monster[] able = [.. _families[family].Where(kind => kind.CanBeAttacked && kind.Spells.Count > 0 && kind.MaxLevel > kind.MinLevel)];
        if (able.Length == 0) // some families have a single level each
            able = [.. _families[family].Where(kind => kind.CanBeAttacked && kind.Spells.Count > 0)];
        if (able.Length == 0)
            return [];
        return [.. able.Where(kind => kind.MinLevel <= able.Min(each => each.MaxLevel))];
    }

    private static int SquareOf(int cell) => (int)Math.Floor(cell / (double)MapBlock.Side);

    private static IEnumerable<Place> Cells(long world, MapBlock block)
    {
        for (int x = block.X; x < block.X + MapBlock.Side; x++)
            for (int y = block.Y; y < block.Y + MapBlock.Side; y++)
                foreach (Ground ground in block.At(x, y))
                    if (ground.Walkable)
                        yield return new Place(world, x, y, ground.Altitude);
    }
}
