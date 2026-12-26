using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// Who lives in each territory of the worlds. Its protector says where it is, which families it wants and how many of
/// each; the dungeons, which have those same families, which world it is in; and the moods of the map, how far it goes.
/// </summary>
public sealed class Territories
{
    /// <summary>How many monsters go together on average, for as many as a protector wants to become groups.</summary>
    private const int Together = 3;

    /// <summary>The levels from which groups are of three and of four at most.</summary>
    private const int OfThree = 10, OfFour = 30;

    /// <summary>Whoever is this much above the lowest of its family is another boss of its dungeon.</summary>
    private const int SameKindOfLevel = 12;

    /// <summary>The dungeons of the first group of levels are of 12, and its crafts of 1.</summary>
    private const int FirstGroupEnds = 20;

    private const int Astrub = 527, BowMeows = 563;

    private readonly WorldMaps _maps;
    private readonly WorldElements _elements;
    private readonly ILookup<int, Monster> _families;
    private readonly HashSet<int> _bosses;
    private readonly ILookup<int, Dungeon> _dungeons;
    private readonly ILookup<long, Protector> _byWorld;

    public Territories(string clientFolder, WorldMaps maps, WorldElements elements, IReadOnlyDictionary<int, Monster> kinds, Dungeons dungeons)
    {
        (_maps, _elements) = (maps, elements);
        _families = kinds.Values.ToLookup(kind => kind.Family);
        _bosses = [.. dungeons.All.Select(dungeons.BossOf)];
        _dungeons = dungeons.All.SelectMany(dungeon => dungeon.Monsters.Where(kinds.ContainsKey).Select(kind => (kinds[kind].Family, dungeon)))
            .Distinct().ToLookup(each => each.Family, each => each.dungeon);
        _byWorld = Protector.All(clientFolder).Where(each => each.Monsters.Count > 0)
            .Select(each => (World: WorldOf(each), Protector: each)).Where(each => each.World != 0)
            .GroupBy(each => (each.World, each.Protector.X, each.Protector.Y)).Select(same => same.MaxBy(each => each.Protector.Id))
            .ToLookup(each => each.World, each => each.Protector);
    }

    public IEnumerable<long> Worlds => _byWorld.Select(world => world.Key);

    /// <summary>All the protectors that stand in some world.</summary>
    public IEnumerable<(long World, Protector Protector)> All => _byWorld.SelectMany(world => world.Select(protector => (world.Key, protector)));

    /// <summary>The territories of a world: their protectors, and what of its ground is theirs.</summary>
    public IReadOnlyList<(Protector Protector, IReadOnlyList<Place> Ground)> Of(long world)
    {
        IReadOnlyDictionary<(int X, int Y), int> moods = _elements.MoodsOf(world);
        return
        [
            .. _byWorld[world].GroupBy(each => MoodAt(moods, each.X, each.Y)).SelectMany(together =>
            {
                Protector[] owners = [.. together];
                ILookup<Protector, Place> ground = _maps.BlocksOf(world).Values
                    .Where(block => together.Key is null || moods.TryGetValue((SquareOf(block.X), SquareOf(block.Y)), out int mood) && mood == together.Key)
                    .SelectMany(block => Cells(world, block))
                    .ToLookup(cell => owners.MinBy(owner => Math.Abs(owner.X - cell.X) + Math.Abs(owner.Y - cell.Y))!);
                return owners.Select(owner => (owner, (IReadOnlyList<Place>)[.. ground[owner]]));
            }),
        ];
    }

    /// <summary>Whose the ground is that somebody stands on; null when it is nobody's.</summary>
    public Protector? At(Place place)
    {
        if (place.Copy != 0 || !_byWorld.Contains(place.World))
            return null;
        IReadOnlyDictionary<(int X, int Y), int> moods = _elements.MoodsOf(place.World);
        int? here = MoodAt(moods, place.X, place.Y);
        ILookup<bool, Protector> owners = _byWorld[place.World].Where(each => MoodAt(moods, each.X, each.Y) is var mood && (mood is null || mood == here))
            .ToLookup(each => MoodAt(moods, each.X, each.Y) is not null);
        return owners[true].Concat(owners[false]).MinBy(owner => (owners[true].Contains(owner) ? 0 : 1, Math.Abs(owner.X - place.X) + Math.Abs(owner.Y - place.Y)));
    }

    public IReadOnlyList<MonsterArea> AreasOf(long world) =>
    [
        .. Of(world).Where(territory => territory.Ground.Count > 0).SelectMany(territory => territory.Protector.Monsters.Select(wanted =>
        {
            Monster[] kinds = KindsOf(wanted.Family);
            int most = kinds.Length == 0 ? 0 : kinds.Min(kind => kind.MinLevel) switch { < OfThree => 2, < OfFour => 3, _ => 4 };
            int groups = Math.Max(wanted.Fewest, wanted.Most / 2) / Together;
            return new MonsterArea(world, territory.Protector.X, territory.Protector.Y, 0, kinds.Length == 0 ? 0 : groups, [.. kinds.Select(kind => kind.Id)])
            {
                Name = $"Territory {territory.Protector.Id}, family {wanted.Family}", Smallest = most > 2 ? 2 : 1, Biggest = most, Ground = territory.Ground,
            };
        }).Where(area => area.Groups > 0)),
    ];

    /// <summary>The level of the crafts for the resources of a territory, by who lives there.</summary>
    public int CraftLevelOf(Protector protector) =>
        protector.Monsters.SelectMany(wanted => _dungeons[wanted.Family]).Select(dungeon => dungeon.Level).DefaultIfEmpty(1).Min() is var level && level < FirstGroupEnds ? 1 : level;

    /// <summary>Those that go with one: the usual ones of its family.</summary>
    public IReadOnlyList<int> With(int kind) => _families.FirstOrDefault(family => family.Any(each => each.Id == kind)) is { } own ? [.. KindsOf(own.Key).Select(each => each.Id)] : [];

    /// <summary>The usual ones of a family: those of its dungeon but the boss, or whoever can be fought when it has none.</summary>
    private Monster[] KindsOf(int family)
    {
        HashSet<int> usual = [.. _dungeons[family].Where(dungeon => dungeon.Rooms > 0).SelectMany(dungeon => dungeon.Monsters)];
        Monster[] kinds = [.. _families[family].Where(kind => usual.Contains(kind.Id) && !_bosses.Contains(kind.Id) && kind.CanBeAttacked)];
        if (kinds.Length > 0)
            return [.. kinds.Where(kind => kind.MinLevel <= kinds.Min(each => each.MinLevel) + SameKindOfLevel)];
        int lowest = _families[family].Where(kind => kind.CanBeAttacked && kind.Spells.Count > 0).Select(kind => kind.MaxLevel).DefaultIfEmpty().Min();
        return [.. _families[family].Where(kind => kind.CanBeAttacked && kind.Spells.Count > 0 && kind.MaxLevel > kind.MinLevel && kind.MinLevel <= lowest)];
    }

    private long WorldOf(Protector protector)
    {
        IEnumerable<long> worlds = protector.Monsters.SelectMany(wanted => _dungeons[wanted.Family]).Select(dungeon => dungeon.Entry);
        if (protector.Monsters.Any(wanted => wanted.Family == BowMeows))
            worlds = worlds.Append(Astrub);              // the only ones without a dungeon that says so
        return worlds.Distinct().FirstOrDefault(world => _maps.Exists(world) && _maps.Nearest(world, protector.X, protector.Y, 3) is not null);
    }

    private static int? MoodAt(IReadOnlyDictionary<(int X, int Y), int> moods, int x, int y) =>
        moods.TryGetValue((SquareOf(x), SquareOf(y)), out int mood) ? mood : null;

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
