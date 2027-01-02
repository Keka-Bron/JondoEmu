using System.Collections.Concurrent;
using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The dungeons with their monsters inside. The client says who is in each one, and by its doors and teleporters which
/// rooms it has: there is a group in the open ground of each of them, and the boss at the far end of the last.
/// </summary>
public sealed class Dungeons
{
    /// <summary>How far from its place, and how much above or below it, a group may stand.</summary>
    private const int AtHand = 2;

    /// <summary>How much ground around a cell counts, and how much of it makes room for a fight.</summary>
    private const int Around = 5, Wide = 50, Fight = 80;

    /// <summary>How far groups stay from the way in and from one another.</summary>
    private const int FromTheDoor = 10, Apart = 8;

    /// <summary>The part of the way where the boss may be.</summary>
    private const double FarEnd = 0.85;

    private const int FewestTogether = 2, MostTogether = 4, WithBoss = 4;

    private readonly Dictionary<long, Dungeon> _byWorld;
    private readonly WorldMaps _maps;
    private readonly WorldElements _elements;
    private readonly IReadOnlyDictionary<int, Teleporter> _teleporters;
    private readonly IReadOnlyDictionary<int, Monster> _kinds;

    private readonly ConcurrentDictionary<long, Lazy<DungeonPlan>> _plans = new();
    private readonly ConcurrentDictionary<long, IReadOnlyList<MonsterArea>> _areas = new();
    private readonly IReadOnlyDictionary<long, IReadOnlyList<(int X, int Y)>> _gaps;
    private readonly IReadOnlyDictionary<long, KeyedDoor> _keyed;
    private readonly ILookup<long, Placement> _placements;
    private readonly IReadOnlyDictionary<long, (int X, int Y)[]> _chambers;
    private readonly IReadOnlyDictionary<(long World, int Room), ToldRoom> _rooms;

    /// <param name="contentFolder">Where what the client's maps do not close is said.</param>
    public Dungeons(string clientFolder, WorldMaps maps, IReadOnlyDictionary<int, Monster> kinds, string? contentFolder = null)
    {
        _gaps = DungeonPlan.Gaps(contentFolder);
        _keyed = KeyedDoor.Load(contentFolder);
        _bosses = Bosses(contentFolder);
        Rooms told = Told(contentFolder);
        _companies = (told.Groups ?? []).Concat(told.Drawn ?? []).ToDictionary(company => company.World);
        _placements = Placement.Load(contentFolder);
        _chambers = Placement.Chambers(contentFolder);
        _rooms = ToldRoom.Load(contentFolder);
        _vows = (told.AllAlive ?? []).ToDictionary(vow => vow.World);
        _laid = (told.Laid ?? []).ToLookup(thing => thing.World);
        _stands = (told.Stands ?? []).ToDictionary(standing => standing.World);
        _edges = (told.Borders ?? []).ToDictionary(edge => edge.World);
        _ofKin = (told.Families ?? []).ToDictionary(kin => kin.Family, kin => kin.Area);
        (_maps, _elements, _teleporters, _kinds) = (maps, new WorldElements(clientFolder), Teleporter.All(clientFolder), kinds);
        _byWorld = Dungeon.All(clientFolder).Values.Concat(told.Unlisted ?? []).Where(dungeon => dungeon.World != 0 && dungeon.Monsters.Count > 0)
            .DistinctBy(dungeon => dungeon.World).ToDictionary(dungeon => dungeon.World);
    }

    public IReadOnlyCollection<Dungeon> All => _byWorld.Values;

    /// <summary>The dungeon a world is; null for the rest.</summary>
    public Dungeon? Of(long world) => _byWorld.GetValueOrDefault(world);

    /// <summary>The bosses that the client's lists leave out, by world.</summary>
    private readonly IReadOnlyDictionary<long, int> _bosses;

    private sealed record Rooms(IReadOnlyList<Dungeon>? Unlisted, IReadOnlyList<Company>? Groups, IReadOnlyList<Company>? Drawn, IReadOnlyList<Edge>? Borders, IReadOnlyList<Vow>? AllAlive, IReadOnlyList<Thing>? Laid, IReadOnlyList<Standing>? Stands, IReadOnlyList<Kin>? Families = null);

    /// <summary>Where a boss waits, where the client says it: by its scenes, as a rule.</summary>
    private sealed record Standing(long World, int X, int Y);

    /// <summary>What lies on the ground in the fight with a boss before anybody does anything.</summary>
    private sealed record Thing(long World, int Area, int X, int Y);


    /// <summary>What goes along the edge of the fights of a dungeon, by the numbers of the client's areas; 0 is nothing.</summary>
    /// <param name="Rooms">In each room, in the order in which one gets to them, that of the boss last; one alone is for all of them, and with fewer than
    /// there are the one before the last goes on.</param>
    private sealed record Edge(long World, IReadOnlyList<int> Rooms)
    {
        public int In(int room, bool last) => last || Rooms.Count == 1 ? Rooms[^1] : Rooms[Math.Min(room, Rooms.Count - 2)];
    }

    private readonly IReadOnlyDictionary<long, Edge> _edges;
    private readonly ILookup<long, Thing> _laid;
    private readonly IReadOnlyDictionary<long, Standing> _stands;

    /// <summary>
    /// The rooms before that of the boss that only let go on whoever keeps everybody alive in them, with the moments of the client's scene that say so, that
    /// it has been so and that it has not: one of each for each room.
    /// </summary>
    internal sealed record Vow(long World, int Scene, IReadOnlyList<int> Asks, IReadOnlyList<int> Kept, IReadOnlyList<int> Broken);

    private readonly IReadOnlyDictionary<long, Vow> _vows;

    /// <summary>What a room asks for, and which one of those that ask for it it is; null when to win is enough.</summary>
    internal (Vow Vow, int At)? VowOf(MonsterArea area) => area.Boss == 0 && _vows.GetValueOrDefault(area.World) is { } vow
        && AreasOf(area.World).Where(each => each.Boss == 0).TakeWhile(each => each.Room != area.Room).Count() is var at && at < vow.Asks.Count ? (vow, at) : null;

    /// <summary>What goes along the edge of the fights in the first room of a dungeon, which is ours for whoever is called to it.</summary>
    internal int BorderOf(long world) => _edges.GetValueOrDefault(world)?.In(0, last: false) ?? 0;

    /// <summary>What goes along the edge of the fights of a family in the open, where its dungeon does not say it.</summary>
    private sealed record Kin(int Family, int Area);

    private readonly IReadOnlyDictionary<int, int> _ofKin;
    private readonly ConcurrentDictionary<int, int> _edgeOfFamily = new();

    /// <summary>
    /// What goes along the edge of a fight in the open against some monsters: that of their family, wherever they are, as players of the game tell. It is that of the
    /// first room of its dungeon, the one with most of its kinds among those where it is most of who there is; 0 when nothing is known of it.
    /// </summary>
    internal int EdgeOf(IEnumerable<Monster> monsters) =>
        monsters.GroupBy(each => each.Family).OrderByDescending(same => same.Count()).Select(same => _edgeOfFamily.GetOrAdd(same.Key, EdgeOfFamily)).FirstOrDefault();

    private int EdgeOfFamily(int family)
    {
        if (_ofKin.TryGetValue(family, out int told))
            return told;
        int In(Dungeon dungeon) => dungeon.Monsters.Count(kind => _kinds.GetValueOrDefault(kind)?.Family == family);
        return All.Where(dungeon => BorderOf(dungeon.World) != 0 && 2 * In(dungeon) > dungeon.Monsters.Count).OrderByDescending(In).ThenBy(dungeon => dungeon.World)
            .Select(dungeon => BorderOf(dungeon.World)).FirstOrDefault();
    }

    /// <summary>Who waits in the rooms of a dungeon, in the order in which one gets to them.</summary>
    /// <param name="Size">How many wait in each room besides the boss, where only their kinds are told: which there are more of is drawn once for the room; 0 is all of them, as many times as they are there.</param>
    private sealed record Company(long World, IReadOnlyList<IReadOnlyList<int>> Rooms, int Size = 0);

    private readonly IReadOnlyDictionary<long, Company> _companies;

    /// <summary>What we say of them: those of an event, which are in the client's maps and have no row in its table of dungeons, and who is in each room.</summary>
    private static Rooms Told(string? contentFolder) =>
        (contentFolder is null || Path.Combine(contentFolder, "dungeons.json") is var file && !File.Exists(file) ? null
            : JsonSerializer.Deserialize<Rooms>(File.ReadAllText(file), new JsonSerializerOptions(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })) ?? new Rooms(null, null, null, null, null, null, null);

    private bool IsBossElsewhere(Dungeon dungeon, int kind) => _byWorld.Values.Any(other => other != dungeon && BossOf(other) == kind);

    private static IReadOnlyDictionary<long, int> Bosses(string? contentFolder)
    {
        if (contentFolder is null || Path.Combine(contentFolder, "dungeons.json") is var file && !File.Exists(file))
            return new Dictionary<long, int>();
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return !document.RootElement.TryGetProperty("bosses", out JsonElement all) ? new Dictionary<long, int>()
            : all.EnumerateArray().ToDictionary(each => each.GetProperty("world").GetInt64(), each => each.GetProperty("boss").GetInt32());
    }

    /// <summary>The boss of a dungeon: of its monsters, the one of highest level. Whoever only comes to help or to meddle is none if there is another.</summary>
    public int BossOf(Dungeon dungeon) => _bosses.TryGetValue(dungeon.World, out int named) && _kinds.ContainsKey(named) ? named
        : dungeon.Monsters.Where(_kinds.ContainsKey).Reverse().OrderByDescending(kind => _kinds[kind].Rank != MonsterRank.Intervention).ThenByDescending(kind => _kinds[kind].MinLevel).FirstOrDefault();

    /// <summary>Those that a story puts in a dungeon stay in the room they are put in, as its own do.</summary>
    internal MonsterArea InItsRoom(MonsterArea area)
    {
        if (area.Within is not null || PlanOf(area.World) is not { } plan || plan.Rooms.Select(room => CellNear(room, (area.X, area.Y))).OfType<Place>()
                .OrderBy(cell => Math.Abs(cell.X - area.X) + Math.Abs(cell.Y - area.Y)).Select(cell => (Place?)cell).FirstOrDefault() is not { } middle)
            return area;
        int room = plan.RoomOf(middle);
        return area with { Within = cell => plan.RoomOf(cell) == room, Ground = [.. plan.Rooms[room].Cells.Keys.Where(cell => Math.Abs(cell.X - area.X) <= area.Radius && Math.Abs(cell.Y - area.Y) <= area.Radius).DefaultIfEmpty(middle)] };
    }

    /// <summary>The rooms of a dungeon and what closes them; null for a world that is none.</summary>
    public DungeonPlan? PlanOf(long world)
    {
        // Story maps have gates but no competitive dungeon row. Keep them out of Of/All and stasis runs.
        Dungeon? dungeon = Of(world) ?? Story(world);
        return dungeon is not null && _maps.Exists(world) ? _plans.GetOrAdd(world, _ => new Lazy<DungeonPlan>(() => Plan(dungeon))).Value : null;
    }

    private static readonly Dungeon Bovis = new(2045, 23, 1134, 1002, 4, [3847, 3838, 3839, 3848, 3840, 3841, 3842, 3845]);

    private static readonly Dungeon Excavation = new(1666, 50, 711, 717, 3, [2802]);

    /// <summary>The worlds of stories that go room by room.</summary>
    internal static IReadOnlyList<long> StoryMaps { get; } = [Bovis.World, Excavation.World];

    private static Dungeon? Story(long world) => world == Bovis.World ? Bovis : world == Excavation.World ? Excavation : null;

    internal bool IsStoryMap(long world) => Story(world) is not null && Of(world) is null;

    internal static MonsterArea BovisGroup(MonsterArea area) => area with
    {
        Together = true,
        Boss = 0, // A quest victory, not a ranked dungeon clear.
        Ally = area.Room is 2 or 3 ? 3854 : 0,
        Monsters = area.Room switch
        {
            0 => [3847, 3847, 3838, 3839],
            1 => [3847, 3848, 3900],
            2 => [3840, 3841, 3842],
            3 => [3845],
            _ => throw new ArgumentOutOfRangeException(nameof(area))
        }
    };

    private DungeonPlan Plan(Dungeon dungeon)
    {
        IReadOnlyCollection<WorldElement> elements = [.. _elements.Of(dungeon.World).Values];
        // Those of the other servers share teleporters with the first ones, that ask on which of them one is.
        IEnumerable<long> outside = elements.SelectMany(ExitsOf).Select(exit => (long)exit.World).Prepend(dungeon.Entry).Where(world => !_byWorld.ContainsKey(world) && _maps.Exists(world)).Distinct();
        Place[] landings = [.. outside.SelectMany(world => _elements.Of(world).Values).Where(element => element is { Kind: ElementKind.Teleporter, Visible: true, Usable: true })
            .Select(ExitsOf).Select(exits => exits.FirstOrDefault(exit => exit.World == dungeon.World)).OfType<TeleporterExit>().Select(exit => new Place(exit.World, exit.X, exit.Y, (short)exit.Altitude)).Distinct()];
        return DungeonPlan.Of(dungeon, _maps, elements, ExitsOf, landings, _gaps.GetValueOrDefault(dungeon.World) ?? [], _keyed.GetValueOrDefault(dungeon.World)?.Doors);
    }

    /// <summary>Where the monsters of a world are, if it is a dungeon; the boss is in the last place.</summary>
    public IReadOnlyList<MonsterArea> AreasOf(long world) => _areas.GetOrAdd(world, Areas);

    private IReadOnlyList<MonsterArea> Areas(long world)
    {
        if (PlanOf(world) is not { Last: >= 0 } plan || BossOf(plan.Dungeon) is not (not 0 and var boss))
            return [];
        Dungeon dungeon = plan.Dungeon;
        // Their lists have more than who waits in the rooms: the archmonster that one can call there, whoever comes to meddle in a
        // fight, and in the dungeons made anew the boss they had before.
        int[] others = [.. dungeon.Monsters.Where(kind => kind != boss && _kinds.GetValueOrDefault(kind) is { Rank: not (MonsterRank.Archmonster or MonsterRank.Intervention) } && !IsBossElsewhere(dungeon, kind))];
        List<MonsterArea> areas = [];
        Company? company = _companies.GetValueOrDefault(world) is { } known && known.Rooms.Count == plan.Rooms.Sum(room => room.Groups) ? known : null;
        MonsterArea With(MonsterArea area, IReadOnlyList<int> kinds, int size, int lot = 0) => area with
        {
            Monsters = size == 0 ? kinds : [.. area.Boss != 0 ? new[] { area.Boss } : [], .. MonsterArea.Following(kinds, size, new Random(lot))], Together = true
        };
        int groups = plan.Rooms.Sum(room => room.Groups);
        foreach (DungeonRoom room in plan.Rooms.Where(room => room.Groups > 0))
        {
            List<Place> spots = SpotsIn(plan, room, room.Id == plan.Last);
            Placement[] placed = [.. _placements[world].Where(placement => placement.Room == room.Id)];
            for (int at = 0; at < room.Groups; at++)
            {
                bool last = room.Id == plan.Last && at == room.Groups - 1;
                if (!last && others.Length == 0 && dungeon != Excavation)
                    continue;
                Place spot = last ? _stands.GetValueOrDefault(world) is { } told && CellNear(room, (told.X, told.Y)) is { } stand ? stand : spots[^1] : spots[at % spots.Count];
                // Where the game's cells are known, the group stands among those of the monsters.
                ToldRoom? its = _rooms.GetValueOrDefault((world, last ? groups : areas.Count(area => area.Boss == 0) + 1));
                Placement? placement = its?.Cells is { } seen ? seen with { Room = room.Id } : placed.Length == 0 ? null : last ? placed[^1] : placed[at % placed.Length];
                if (placement is not null && CellNear(room, placement.Middle, placement.Ground) is { } start && CellNear(room, Placement.MiddleOf(placement.Monsters), placement.Ground) is { } among)
                    (spot, placement) = (among, (last ? placement.With(boss, IsBig(boss)) : placement) with { Start = start });
                else
                    placement = null;
                areas.Add(new MonsterArea(world, spot.X, spot.Y, 2, 1, others.Length > 0 ? others : [boss])
                {
                    Field = FieldIn(plan, room, placement?.Start ?? spot, placement?.Middle),
                    Name = $"Dungeon {dungeon.Id}, {areas.Count + 1}", Dungeon = dungeon.Id, Boss = last ? boss : 0, Border = _edges.GetValueOrDefault(world)?.In(areas.Count(area => area.Boss == 0), last) ?? 0, Room = room.Id, Order = at, Placement = placement,
                    Laid = [.. last ? _laid[world].Select(thing => (thing.Area, thing.X, thing.Y)) : [], .. its?.Laid ?? []], Drawn = its?.Drawn ?? [],
                    Ground = GroundAround(plan, room, spot), Within = cell => plan.RoomOf(cell) == room.Id,
                    Smallest = last ? Math.Min(WithBoss, others.Length + 1) : FewestTogether,
                    Biggest = last ? Math.Min(WithBoss, others.Length + 1) : MostTogether,
                });
                if (company is not null && (last ? company.Rooms[^1] : company.Rooms[areas.Count(area => area.Boss == 0) - 1]) is { Count: > 0 } members)
                    areas[^1] = With(areas[^1], members, company.Size, LotOf(world, room.Id, at));
                if (its is { Monsters.Count: > 0 })
                    areas[^1] = With(areas[^1], its.Monsters, 0);
                areas[^1] = areas[^1] with { Lot = LotOf(world, room.Id, at) };
            }
        }

        if (dungeon == Excavation)
            return [.. areas.Select((area, index) => area with
            {
                Together = true, Boss = 0, Monsters = [.. Enumerable.Repeat(2802, 4 + index)]
            })];
        if (dungeon == Bovis)
            return [.. areas.Select(BovisGroup)];
        return [.. Settled(areas, others, world).OrderBy(area => area.Boss != 0)];
    }

    private bool IsBig(int kind) => _kinds.GetValueOrDefault(kind)?.Radius > 0;

    /// <summary>The number that what is drawn for a room goes by: always the same one, whoever comes and whatever is known of the others.</summary>
    private static int LotOf(long world, int room, int at) => unchecked((int)(world * 1_000_003 + room * 131 + at));

    /// <summary>
    /// Who waits in a room is the same in every run, as players tell of the game. Where nobody has told who it is, it is drawn once for the room: ours, until somebody tells it
    /// (<c>rooms.json</c>). All the kinds of the dungeon are in some room of it, or some would never be met: where they are too many, the smallest groups are bigger. Whoever is
    /// as much as a boss is met once, and with the boss.
    /// </summary>
    private IEnumerable<MonsterArea> Settled(List<MonsterArea> areas, int[] others, long world)
    {
        int First(MonsterArea area) => area.Boss != 0 ? 1 : 0;
        int[] sizes = [.. areas.Select(area => area.SizeFor(new Random(area.Lot)))];
        for (int left = others.Length - sizes.Sum() + areas.Sum(First); areas.Count > 0 && left > 0; left--)
            sizes[Array.IndexOf(sizes, sizes.Min())]++;
        List<int>[] dealt = [.. areas.Select(_ => new List<int>())];
        bool Leads(int kind) => _kinds[kind].Rank is MonsterRank.Boss or MonsterRank.UltimateBoss;
        int[] kinds = [.. others.Where(kind => !Leads(kind))], leading = [.. others.Where(Leads)];
        new Random(LotOf(world, 0, 0)).Shuffle(kinds);
        if (areas.FindIndex(area => area.Boss != 0) is >= 0 and var his)
            dealt[his].AddRange(leading.Take(sizes[his] - 1));
        int next = 0;
        foreach (int kind in areas.Count == 0 ? [] : kinds)
            for (int tried = 0; tried < areas.Count; tried++)
                if (next++ % areas.Count is var at && dealt[at].Count < sizes[at] - First(areas[at]))
                {
                    dealt[at].Add(kind);
                    break;
                }

        return areas.Select((area, at) =>
        {
            if (area.Together || area.Mixed)
                return area;
            if (others.Length == 0)
                return area.Boss != 0 ? area with { Monsters = [area.Boss], Together = true } : area;
            List<int> own = [.. area.Boss != 0 ? new[] { area.Boss } : [], .. dealt[at]];
            own.AddRange(MonsterArea.Following([.. kinds.Except(dealt[at]).Order().DefaultIfEmpty(kinds.FirstOrDefault(others[0]))], sizes[at] - own.Count, new Random(area.Lot)));
            return area with { Monsters = own, Together = true };
        });
    }

    /// <summary>
    /// Some monsters that come to a room of a dungeon, such as an archmonster that is called there: they are fought on the ground of that room, as players tell of the game,
    /// and not on one that depends on where they are attacked.
    /// </summary>
    public MonsterArea InRoom(MonsterArea area, DungeonPlan plan, Place at)
    {
        int room = plan.RoomOf(at);
        if (AreasOf(area.World).LastOrDefault(each => each.Room == room) is { Field: not null } own)
            return area with { Field = own.Field, Placement = area.Leader != 0 ? own.Placement?.With(area.Leader, IsBig(area.Leader)) : own.Placement, Lot = own.Lot };
        return plan.Rooms.FirstOrDefault(each => each.Id == room) is { } empty ? area with { Field = FieldIn(plan, empty, at, null) } : area;
    }

    // The altar reuses the boss room, but the party starts on the nest.
    // Measured from the raised 3x3 platform in the supplied placement views.
    public static MonsterArea AltarGroup(DungeonPlan plan, MonsterArea area)
    {
        if (area is not { World: 1087, Leader: 4101, Passing: true } || plan.Dungeon.World != area.World)
            return area;
        var placement = new Placement(area.World, plan.Last, true,
            [(34, -13), (34, -12), (34, -11), (35, -13), (35, -12), (35, -11)],
            [(41, -11), (37, -16), (39, -17), (38, -12), (40, -14), (38, -9), (43, -14), (40, -9)])
            { FirstMonster = area.Leader, FirstRow = -20 };
        if (CellNear(plan.Rooms[plan.Last], placement.Middle) is not { } start)
            return area;
        return area with
        {
            Placement = placement with { Start = start },
            Together = true, Monsters = [4101, 704, 704, 5, 5, 4, 4, 6],
            Smallest = 8, Biggest = 8
        };
    }

    /// <summary>The cell of a room nearest to a place on the map, the lowest of them where there are floors over floors.</summary>
    /// <param name="within">The only ones that count, when it is not any.</param>
    private static Place? CellNear(DungeonRoom room, (int X, int Y) at, IReadOnlySet<(int X, int Y)>? within = null) => room.Cells.Keys.Where(cell => within?.Contains((cell.X, cell.Y)) != false)
        .OrderBy(cell => Math.Abs(cell.X - at.X) + Math.Abs(cell.Y - at.Y)).ThenBy(cell => cell.Altitude).ThenBy(cell => cell.X).ThenBy(cell => cell.Y)
        .Select(cell => (Place?)cell).FirstOrDefault();

    /// <summary>The ground of a fight that broke out in a cell, with all the doors shut: one climbs less in a fight than walking.</summary>
    private Arena ArenaAt(DungeonPlan plan, Place cell, (int X, int Y)? middle = null) => new(cell, _maps, centre: middle, shut: (x, y) => plan.GatesAt(x, y).Any());

    /// <summary>The same areas, with the ground of their chamber for those of a story that wait in one; of two chambers, in the nearest.</summary>
    internal IReadOnlyList<MonsterArea> InChambers(IReadOnlyList<MonsterArea> areas) => [.. areas.Select(area =>
        area is { Dungeon: 0, Passing: false, Field: null } && _chambers.TryGetValue(area.World, out (int X, int Y)[]? middles)
        && middles.Index().MinBy(each => Math.Abs(each.Item.X - area.X) + Math.Abs(each.Item.Y - area.Y)) is var (at, (x, y)) && _maps.Nearest(area.World, x, y) is { } start
            ? area with { Field = (start, x, y), Lot = LotOf(area.World, at, 0) } : area)];

    /// <summary>
    /// The ground of a fight in a room of a dungeon, the same one every time; null for a group that has none of its own. Where all its cells are told they are those, even under a
    /// door, which the game has as its edge; elsewhere the doors are the end of it.
    /// </summary>
    /// <param name="shut">What else is closed there.</param>
    internal Arena? FieldOf(MonsterArea area, Func<int, int, bool>? shut = null, Func<Cell, bool>? taken = null) =>
        area is { World: 312, Ally: 4691 } ? GrandmeowRoom(area, shut, taken)
            : area.Field is not var (start, x, y) ? null
            : PlanOf(area.World) is not { } plan ? new Arena(start, _maps, centre: (x, y), shut: shut, taken: taken) { PreferInteriorStarts = true }
            : area.Placement is { World: 1087 } or { Ground: not null } ? Arena.Of(area.Placement, _maps, (cx, cy) => area.Placement.Ground is null && (plan.GatesAt(cx, cy).Any() || shut?.Invoke(cx, cy) == true),
                taken is null ? null : cell => !area.Laid.Any(thing => (thing.X, thing.Y) == (cell.X, cell.Y)) && taken(cell))       // the cube of Nox comes where his stele is
            : new Arena(start, _maps, centre: (x, y), shut: (cx, cy) => plan.GatesAt(cx, cy).Any() || shut?.Invoke(cx, cy) == true, taken: taken) { PreferInteriorStarts = area.Placement is null };

    /// <summary>
    /// The hall and corridor share a floor across the doorway at Y=-2. The cellar is below both.
    /// Anchor each fight on its own group even when attacked through the connecting passage.
    /// </summary>
    private Arena GrandmeowRoom(MonsterArea area, Func<int, int, bool>? shut, Func<Cell, bool>? taken)
    {
        short floor = area.Monsters.Contains(1816) ? (short)-11 : (short)0;
        var centre = new Place(area.World, area.X, area.Y, floor);
        return new Arena(centre, _maps, level: true, taken: taken,
            shut: (x, y) => floor == 0 && (y < -2) != (area.Y < -2) || shut?.Invoke(x, y) == true)
            { PreferInteriorStarts = true, CompactStarts = true };
    }

    /// <summary>
    /// The ground of the fights of a room, which is always the same: that around the cells of the game where they are known. The client does not say
    /// which it is, so elsewhere it is ours: the piece as big as a fight goes that has the most of the room, with whoever waits in it well inside.
    /// </summary>
    private (Place Start, int X, int Y) FieldIn(DungeonPlan plan, DungeonRoom room, Place start, (int X, int Y)? known)
    {
        if (known is { } told)
            return (start, told.X, told.Y);
        const int inside = Arena.Reach - AtHand, tried = 16;
        (int X, int Y)[] floor = [.. room.Cells.Keys.Select(cell => (cell.X, cell.Y)).Distinct()];
        var likely = (from dx in Enumerable.Range(-inside, 2 * inside + 1)
                      from dy in Enumerable.Range(-inside, 2 * inside + 1)
                      let middle = (X: start.X + dx, Y: start.Y + dy)
                      orderby floor.Count(cell => Math.Abs(cell.X - middle.X) <= Arena.Reach && Math.Abs(cell.Y - middle.Y) <= Arena.Reach) descending, Math.Abs(dx) + Math.Abs(dy), dx, dy
                      select middle).Take(tried);
        // Not all of the ground is reached in a fight: one climbs less.
        var (x, y) = likely.MaxBy(middle => ArenaAt(plan, start, middle).Count);
        return (start, x, y);
    }

    /// <summary>The cells of the same room where a group may be, so that it never stands beyond a wall or on another floor.</summary>
    private Place[] GroundAround(DungeonPlan plan, DungeonRoom room, Place spot)
    {
        Arena arena = ArenaAt(plan, spot);
        return [.. room.Cells.Keys.Where(cell => Math.Abs(cell.X - spot.X) <= AtHand && Math.Abs(cell.Y - spot.Y) <= AtHand && arena.At(cell.X, cell.Y)?.Altitude == cell.Altitude)];
    }

    /// <summary>Where there is most room for each of its groups, in the order in which one gets to them; the boss is at the far end.</summary>
    private List<Place> SpotsIn(DungeonPlan plan, DungeonRoom room, bool last)
    {
        KeyValuePair<Place, int>[] cells = [.. room.Cells.Where(cell => !_maps.IsWater(cell.Key))];
        if (cells.Length == 0)
            cells = [.. room.Cells];
        HashSet<(int, int)> floor = [.. cells.Select(cell => (cell.Key.X, cell.Key.Y))];
        int Open(Place cell)
        {
            int open = 0;
            for (int x = cell.X - Around; x <= cell.X + Around; x++)
                for (int y = cell.Y - Around; y <= cell.Y + Around; y++)
                    open += floor.Contains((x, y)) ? 1 : 0;
            return open;
        }

        int first = room.Cells.Values.Min();
        (Place Cell, int Steps, int Room)[] all = [.. cells.Select(cell => (cell.Key, cell.Value - first, Open(cell.Key))).OrderByDescending(each => each.Item3).ThenBy(each => each.Item2)];
        (Place Cell, int Steps, int Room)[] open = [.. all.Where(each => each.Room >= Wide && each.Steps >= FromTheDoor)];
        if (open.Length == 0)
            open = all;
        double far = open.Max(each => each.Steps) * FarEnd;
        bool Fits((Place Cell, int Steps, int Room) each) => ArenaAt(plan, each.Cell).Count >= Fight;
        Place? found = (last ? open.Where(each => each.Steps >= far) : open).Concat(open).Concat(all).Where(Fits).Select(each => (Place?)each.Cell).FirstOrDefault();
        Place main = found ?? all.Select(each => each.Cell).MaxBy(cell => ArenaAt(plan, cell).Count);
        List<(Place Cell, int Steps)> spots = [];
        foreach (var each in open)
            if (spots.Count < room.Groups - 1 && spots.Select(spot => spot.Cell).Append(main).All(other => Math.Max(Math.Abs(other.X - each.Cell.X), Math.Abs(other.Y - each.Cell.Y)) >= Apart) && Fits(each))
                spots.Add((each.Cell, each.Steps));
        return [.. spots.OrderBy(each => each.Steps).Select(each => each.Cell), main];
    }

    private IReadOnlyList<TeleporterExit> ExitsOf(WorldElement stair) =>
        stair.Kind == ElementKind.Teleporter && int.TryParse(stair.Parameter, out int id) && _teleporters.TryGetValue(id, out Teleporter? teleporter) ? teleporter.Exits : [];

    /// <summary>The archmonster of the family of a dungeon; null when there is none.</summary>
    public Monster? ArchmonsterOf(Dungeon dungeon)
    {
        HashSet<int> families = [.. dungeon.Monsters.Select(kind => _kinds.GetValueOrDefault(kind)).OfType<Monster>().Select(kind => kind.Family)];
        return _kinds.Values.Where(kind => kind.Rank == MonsterRank.Archmonster && families.Contains(kind.Family)).MaxBy(kind => (kind.MaxLevel, kind.Id));
    }
}
