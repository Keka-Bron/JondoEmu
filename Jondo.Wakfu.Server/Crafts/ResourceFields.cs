using System.Text.Json;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Crafts;

/// <summary>One resource in its cell.</summary>
public sealed class GrowingResource(Resource kind, Place place, int step)
{
    public Resource Kind { get; } = kind;
    /// <summary>Its cell, in the copy of the world that it is in.</summary>
    public Place Place { get; internal set; } = place;
    public int Step
    {
        get;
        set
        {
            ComesBack = field == Resource.Taken && value != Resource.Taken;
            field = value;
            Rolled = false;
        }
    } = step;
    internal bool Rolled { get; set; }

    /// <summary>Whether it was not there before its step of now, or before those that it has gone through at once.</summary>
    internal bool ComesBack { get; set; }

    /// <summary>What grew there by itself before somebody planted this one.</summary>
    internal GrowingResource? Before { get; init; }

    /// <summary>A tree, a crop or a plant that was there when the world was made: once taken it only comes back where the server says so.</summary>
    internal bool Wild { get; init; }

    /// <summary>Sown to stay, and kept from one day to the next; not so what an event brings for a while.</summary>
    internal bool Sown { get; init; }

    internal static bool IsOfTheLand(ResourceKind kind) => kind is ResourceKind.Tree or ResourceKind.Crop or ResourceKind.Plant;
    internal long Keeper { get; private set; }
    internal DateTimeOffset ProtectedUntil { get; private set; }

    /// <summary>The client's own time for it (ecosystem.resources.protection.seconds).</summary>
    internal static readonly TimeSpan Protection = TimeSpan.FromSeconds(300);

    /// <summary>What somebody has planted is for that account alone for a while.</summary>
    internal void Protect(long owner, DateTimeOffset now)
    {
        if (owner == 0 || Always != 0 || !IsOfTheLand(Kind.Kind))
            return;
        Keeper = owner;
        ProtectedUntil = now + Protection;
    }

    internal bool CanGather(long owner, DateTimeOffset now) => owner == Keeper || now >= ProtectedUntil;

    public DateTimeOffset GrowsAt { get; set; }

    /// <summary>Who is getting something of it.</summary>
    public WakfuConnection? Taker { get; set; }

    /// <summary>Somebody put it there: once taken it is gone.</summary>
    public bool Planted { get; init; }

    /// <summary>Whether it has been taken from where it grew by itself, whether it comes back or not.</summary>
    internal bool IsAway => Step == Resource.Taken && Always == 0 && !Planted && GrowsAt != DateTimeOffset.MaxValue;

    /// <summary>The step it is always at, when it is there for a quest; 0 for those that grow.</summary>
    public int Always { get; init; }

    public GroundResource Sheet => new(Kind.Id, Place.X, Place.Y, Place.Altitude, Step);

    /// <summary>
    /// What tells of its step to who sees it already. There, one that is taken falls and goes away at step 0;
    /// the other number changes nothing of what is seen, and those who come later are not told of what is not there.
    /// </summary>
    public ResourceGrows Growth => new(Place.X, Place.Y, Place.Altitude, Step == Resource.Taken ? ResourceGrows.Gone : Step);

    /// <summary>
    /// The client forgets one that has been taken as soon as it has fallen (bRj), and then its next step says nothing to it:
    /// it has to be told that there is one again. If it still has it, the step comes first and it goes on growing from there.
    /// </summary>
    internal IEnumerable<IToClient> News(Place seer, bool isNew = false) =>
        (isNew || ComesBack) && Scenery.IsAround(seer, Place) ? [Growth, new ResourceAppears(Sheet)] : [Growth];
}

/// <summary>Stands of ore of a world that the client draws without a mark in the ground, or spots whose mark fits several, and what we put in them; also the crops of the islets, which grow again like an ore.</summary>
public sealed record OreStands(long World, int Resource, IReadOnlyList<IReadOnlyList<int>> Cells)
{
    private sealed record Stored(IReadOnlyList<OreStands>? Ores);

    public static IReadOnlyList<OreStands> In(string contentFolder)
    {
        string file = Path.Combine(contentFolder, "ores.json");
        return (File.Exists(file) ? JsonSerializer.Deserialize<Stored>(File.ReadAllText(file), JsonSerializerOptions.Web)?.Ores : null) ?? [];
    }
}

/// <summary>
/// The resources of the worlds. The client says what grows in each territory and in which kinds of ground, cell by cell;
/// its protector, how many trees, crops and plants it wants. The ores and the fish grow again once taken. The trees, crops and
/// plants grow once, when the world is made, and then it is for the players to sow them, unless <see cref="WakfuRules.PlantsComeBack"/>
/// says so: the client counts them for each territory, asks for them to be replanted when they are few, calls a kind extinct when
/// none is left, and has a mark (autoRespawn) for the resources that do come back.
/// </summary>
public sealed class ResourceFields : IAsyncDisposable
{
    /// <summary>How often they are looked at, and how long each step takes.</summary>
    internal static TimeSpan GrowthDelay(int bonusPercent) => Growing / (1 + Math.Clamp(bonusPercent, 0, 10_000) / 100.0);

    private static readonly TimeSpan Look = TimeSpan.FromSeconds(5), Growing = TimeSpan.FromSeconds(90), Hatching = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How often one goes to its last step, the rare one, when it comes to it: 10 in 100 for the fish, whose recipes ask for many
    /// more of them, and 2 for the ores; the rest, which the protectors have a say in, 1, or 2 where theirs is content with them.
    /// </summary>
    internal static double RareChance(ResourceKind kind, bool balanced) => kind switch
    {
        ResourceKind.Fish => 0.1,
        ResourceKind.Ore => 0.02,
        _ => balanced ? 0.02 : 0.01,
    };

    /// <summary>The same, unless the settings of the server say another.</summary>
    internal static double RareChance(ResourceKind kind, bool balanced, WakfuRules rules) =>
        (kind == ResourceKind.Fish ? rules.RareFishPercent : rules.RareResourcePercent) is > 0 and var held ? held / 100.0 : RareChance(kind, balanced);

    public Func<Place, Rain?> RainAt { get; set; } = _ => null;

    /// <summary>How often a seed grows, in hundredths: what the client shows beside the cursor, reckoned as it does. Nothing that can be worn makes it better in this version.</summary>
    /// <param name="soil">How well it grows in that ground.</param>
    internal static int Chance(Resource kind, int soil, Rain? rain)
    {
        bool likes = rain is null or Rain.None || kind.BestRain == 0 || kind.BestRain == Math.Min(3, (int)rain + 1);
        return (int)Math.Floor(Math.Clamp(soil / 100.0 * (likes ? 1 : 0.8), 0, 1) * 100 + 0.5);
    }

    internal ResourceKind KindOf(int kind) => _all[kind].Kind;

    internal int ChanceAt(int kind, Place cell) =>
        Chance(_all[kind], _soils.GetValueOrDefault(SoilAt(cell))?.For(_all[kind]) ?? 0, RainAt(cell));

    /// <summary>
    /// The ores and the fish are where the client marks them, cell by cell, with a kind of ground that nothing else has: some fifty
    /// cells for each territory, and all of them have theirs. No protector says how many it wants of them.
    /// </summary>
    private static bool HasSpots(Resource kind) => kind.Family == 0 && kind.Kind is ResourceKind.Ore or ResourceKind.Fish;

    /// <summary>Ours: how many a territory has of the sorts that neither its protector nor the list of worlds says anything of.</summary>
    private const int Untold = 24;

    /// <summary>How far they are from each other and from other things, where there is this many times more room than they need.</summary>
    private const int Apart = 2, Wide = 25;

    /// <summary>Stands of ore that the client draws and does not mark.</summary>
    public IReadOnlyList<OreStands> Unmarked { get; init; } = [];

    /// <summary>What our stories put in the ground.</summary>
    public IReadOnlyList<Growth> OfQuests { get; init; } = [];

    /// <summary>What to do when monsters come out of the ground.</summary>
    public Func<int, Place, Task> Hatched { get; init; } = (_, _) => Task.CompletedTask;

    /// <summary>Where the worlds of everybody are kept, as far as they are not as they were made; null to keep nothing.</summary>
    public IWakfuGround? Ground { get; init; }

    /// <summary>What there was in a world of somebody's own, and what to do when that changes.</summary>
    public Func<Place, IEnumerable<GrowingResource>> Kept { get; set; } = _ => [];

    public Action<Place, IReadOnlyCollection<GrowingResource>> Changed { get; set; } = (_, _) => { };

    /// <summary>How warm it is somewhere; null where there is no weather.</summary>
    public Func<Place, float?> TemperatureAt { get; set; } = _ => null;

    /// <summary>How long something takes to its next step in the weather there is. Monsters come out of the ground in some seconds, whatever the weather.</summary>
    private TimeSpan GrowthOf(Resource kind, Place place) =>
        kind.Family != 0 ? Hatching : GrowthDelay(Rules().GrowthBonusPercent) * (TemperatureAt(place) is { } temperature ? kind.SlownessAt(temperature) : 1);

    /// <summary>What the operator of the server has chosen.</summary>
    public Func<WakfuRules> Rules { get; init; } = () => new WakfuRules();

    private readonly Lock _gate = new();
    private readonly WorldElements _elements;
    private readonly WorldMaps _maps;
    private readonly Territories _territories;
    private readonly ILookup<long, Territory> _lands;
    private readonly IReadOnlyDictionary<int, Resource> _all;

    internal IEnumerable<Resource> Kinds => _all.Values;
    private readonly IReadOnlyDictionary<int, Soil> _soils;

    /// <summary>The ores and the fish that each kind of ground is for.</summary>
    private readonly ILookup<int, Resource> _spots;
    /// <summary>By world and by copy of it: what a party gets in its dungeon is still there in that of another.</summary>
    private readonly Dictionary<(long World, long Copy), Dictionary<(int X, int Y), GrowingResource>> _worlds = [];
    private readonly TimeProvider _clock;
    private readonly Population _population;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _growing;

    public ResourceFields(string clientFolder, WorldMaps maps, WorldElements elements, Territories territories, Population population, TimeProvider? clock = null)
    {
        (_maps, _elements, _territories, _population, _clock) = (maps, elements, territories, population, clock ?? TimeProvider.System);
        _all = Resource.All(clientFolder);
        _soils = Soil.All(clientFolder);
        _spots = _soils.Values.SelectMany(soil => _all.Values.Where(kind => HasSpots(kind) && kind.Level > 0 && soil.For(kind) > 0).Select(kind => (soil.Id, kind))).ToLookup(each => each.Id, each => each.kind);
        _lands = Territory.All(clientFolder).DistinctBy(land => land.Id).ToLookup(land => land.World);
        _growing = GrowAsync();
    }

    public IReadOnlyCollection<GrowingResource> In(long world) => In(new Place(world, 0, 0, 0));

    /// <summary>What there is in the world of a place, or in the copy of it that it is in.</summary>
    public IReadOnlyCollection<GrowingResource> In(Place place)
    {
        lock (_gate)
            return [.. Of(place).Values];
    }

    /// <summary>The kind of ground of a cell of somebody's own; null where the map of the client says it.</summary>
    public Func<Place, int?> OwnSoil { get; set; } = _ => null;

    /// <summary>Whether there is something else in a cell of somebody's own.</summary>
    public Func<Place, bool> IsTaken { get; set; } = _ => false;

    private int SoilAt(Place cell) => OwnSoil(cell) ?? _elements.SoilAt(cell.World, cell.X, cell.Y);

    public GrowingResource? At(Place cell)
    {
        lock (_gate)
            return Of(cell).GetValueOrDefault((cell.X, cell.Y));
    }

    /// <summary>The floor of a cell that is nearest to a height.</summary>
    public Place? FloorAt(Place cell) => _maps.At(cell.World, cell.X, cell.Y).Select(ground => cell with { Altitude = ground.Altitude })
        .Where(each => _maps.CanStand(each)).OrderBy(each => Math.Abs(each.Altitude - cell.Altitude)).Select(each => (Place?)each).FirstOrDefault();

    /// <summary>
    /// Whether a seed would have room in a cell. Where one that grows by itself has been taken there is room: its client has
    /// nothing there any more, and offers the cell.
    /// </summary>
    public bool HasRoom(Place cell) => _maps.CanStand(cell) && !IsTaken(cell) && At(cell) is null or { IsAway: true }
        && !_elements.Of(cell.World).Values.Any(element => (element.X, element.Y) == (cell.X, cell.Y));

    /// <summary>Whether something would grow in a cell: it has room, and soil that is good for it.</summary>
    public bool WouldGrow(int kind, Place cell) =>
        _all.TryGetValue(kind, out Resource? what) && HasRoom(cell) && Grows(what, SoilAt(cell));

    /// <summary>Puts in the ground something that will grow.</summary>
    public async Task<GrowingResource?> PlantAsync(int kind, Place cell, long owner = 0)
    {
        if (!WouldGrow(kind, cell) || !_all.TryGetValue(kind, out Resource? what))
            return null;
        GrowingResource? made;
        lock (_gate)
            if ((made = Sow(what, cell)) is null)
                return null;
            else
                made.Protect(owner, _clock.GetUtcNow());

        Tell(cell);
        Keep([made]);
        await AppearAsync(made);
        return made;
    }

    private GrowingResource? Sow(Resource what, Place cell)
    {
        if (!HasRoom(cell))
            return null;
        return Of(cell)[(cell.X, cell.Y)] = new GrowingResource(what, cell, what.Steps.Keys.Where(step => step != Resource.Taken).DefaultIfEmpty(1).Min())
        {
            Planted = true, Sown = true, Before = At(cell), GrowsAt = what.StaysAsLeft ? DateTimeOffset.MaxValue : _clock.GetUtcNow() + GrowthOf(what, cell),
        };
    }

    /// <summary>Writes down those of a world of everybody that have changed: what is wild and gone, and what is sown and there.</summary>
    private void Keep(IReadOnlyCollection<GrowingResource> changed)
    {
        if (Ground is null)
            return;
        List<KeptGrowth> kept = [], forgotten = [];
        lock (_gate)
            foreach (GrowingResource each in changed.Where(each => (each.Wild || each.Sown) && KeyOf(each.Place).Copy == 0).Distinct())
                ((each.Wild ? each.Step == Resource.Taken : At(each.Place) == each) ? kept : forgotten)
                    .Add(new KeptGrowth(each.Kind.Id, each.Place with { Copy = 0 }, each.Sown, each.Step, each.GrowsAt, each.Rolled));
        Ground.Save(kept, forgotten);
    }

    /// <summary>Whether something that has been taken comes back by itself. On the first island it does, where everybody begins with nothing to sow.</summary>
    private bool ComesBack(GrowingResource taken) => !taken.Wild || taken.Place.World == Territories.FirstIsland || Rules().PlantsComeBack;

    /// <summary>
    /// The cells of the resources that nobody goes through. One that has been taken is in the way of whoever sees it fall (bQX.bcg) until the
    /// client takes it away (bRj.b): it is counted for as long as it would take to come back.
    /// </summary>
    public IEnumerable<(int X, int Y)> InTheWay(Place place)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        return In(place).Where(each => each.Kind.Blocks && (each.Step != Resource.Taken || each.GrowsAt > now || ComesBack(each))).Select(each => (each.Place.X, each.Place.Y));
    }

    /// <summary>Puts some of a kind here and there, that do not grow; once taken they are gone.</summary>
    public async Task<IReadOnlyList<GrowingResource>> ScatterAsync(int kind, int step, IReadOnlyList<Place> ground, int count, Random dice)
    {
        List<GrowingResource> made = [];
        if (!_all.TryGetValue(kind, out Resource? what) || ground.Count == 0)
            return made;
        step = what.Steps.Keys.Where(each => each != Resource.Taken && each <= step).DefaultIfEmpty(1).Max();   // some do not grow as far as it says
        for (int tries = count * 5; tries > 0 && made.Count < count; tries--)
        {
            Place cell = ground[dice.Next(ground.Count)];
            if (!HasRoom(cell) || !_maps.IsForResources(cell))
                continue;
            var one = new GrowingResource(what, cell, step) { Planted = true, GrowsAt = DateTimeOffset.MaxValue };
            lock (_gate)
                if (Of(cell).TryAdd((cell.X, cell.Y), one))
                    made.Add(one);
        }

        if (made.Count > 0)
            Tell(made[0].Place);
        await Population.TellAsync(_population.Everybody().SelectMany(client =>
            VisibleTo(client, made).Where(each => client.Character is { } character && Scenery.IsAround(character.Place, each.Place)).Select(each => (client, (IToClient)new ResourceAppears(each.Sheet)))));
        return made;
    }

    private Task AppearAsync(GrowingResource made) => TellAsync([made], isNew: true);

    /// <summary>One is gone for good: what grew there before it takes its time to come back, if it does.</summary>
    private void Remove(GrowingResource resource)
    {
        Dictionary<(int, int), GrowingResource> field = Of(resource.Place);
        field.Remove((resource.Place.X, resource.Place.Y));
        if (resource.Before is not { } before)
            return;
        before.GrowsAt = _clock.GetUtcNow() + GrowthOf(before.Kind, before.Place);
        field[(before.Place.X, before.Place.Y)] = before;
    }

    /// <summary>Puts one in a cell, that changes only when it is told to.</summary>
    /// <param name="anywhere">Also where nobody could stand, as in the water.</param>
    public async Task<GrowingResource?> PutAsync(int kind, Place cell, int step, bool anywhere = false)
    {
        if (!_all.TryGetValue(kind, out Resource? what) || !anywhere && !HasRoom(cell))
            return null;
        var made = new GrowingResource(what, cell, step) { GrowsAt = DateTimeOffset.MaxValue };
        lock (_gate)
            if (!Of(cell).TryAdd((cell.X, cell.Y), made))
                return null;
        await AppearAsync(made);
        return made;
    }

    public Task StepAsync(GrowingResource resource, int step)
    {
        lock (_gate)
            resource.Step = step;
        return TellAsync([resource]);
    }

    /// <summary>Takes away those that nobody is getting anything of.</summary>
    public async Task ClearAsync(IEnumerable<GrowingResource> some)
    {
        List<GrowingResource> gone = [];
        lock (_gate)
            foreach (GrowingResource resource in some)
                if (Of(resource.Place).GetValueOrDefault((resource.Place.X, resource.Place.Y)) == resource && resource.Taker is null)
                {
                    resource.Step = Resource.Taken;
                    Remove(resource);
                    gone.Add(resource);
                }

        foreach (GrowingResource resource in gone.DistinctBy(each => KeyOf(each.Place)))
            Tell(resource.Place);
        Keep(gone);
        await TellAsync(gone);
    }

    /// <summary>One of them is of the one who asks until it is let go; false when somebody else was first.</summary>
    public bool Hold(GrowingResource resource, WakfuConnection client)
    {
        lock (_gate)
        {
            if (resource.Taker is not null || !resource.CanGather(client.Account?.Id ?? 0, _clock.GetUtcNow())
                || At(resource.Place) != resource)
                return false;
            resource.Taker = client;
            return true;
        }
    }

    /// <summary>Whoever had it lets it go, with or without taking what it had.</summary>
    /// <param name="next">The step it is left at.</param>
    public async Task LetGoAsync(GrowingResource resource, bool taken, int next = Resource.Taken)
    {
        lock (_gate)
        {
            if (taken)
            {
                resource.Rolled = false;
                if (resource.Keeper != 0)
                    resource.Protect(resource.Taker?.Account?.Id ?? 0, _clock.GetUtcNow());
            }
            resource.Taker = null;
            if (!taken)
                return;
            bool stays = next != Resource.Taken && resource.Kind.Steps.ContainsKey(next);
            resource.Step = stays ? next : Resource.Taken;
            if (resource.GrowsAt != DateTimeOffset.MaxValue)
                resource.GrowsAt = _clock.GetUtcNow() + GrowthOf(resource.Kind, resource.Place);
            if (resource.Planted && !stays)
                Remove(resource);
        }

        Tell(resource.Place);
        Keep([resource]);
        await TellAsync([resource]);
    }

    private static (long World, long Copy) KeyOf(Place place) => (place.World, place.Copy);

    /// <summary>Ours: how long what grows in the copy of a party stays as it has left it, once nobody is there.</summary>
    internal static readonly TimeSpan Unvisited = TimeSpan.FromHours(1);

    /// <summary>When somebody was last in each of those copies.</summary>
    private readonly Dictionary<(long World, long Copy), DateTimeOffset> _visited = [];

    /// <summary>Lets go of the copies of the parties that nobody has come back to: there is a new one each time.</summary>
    private void LeaveEmpty(DateTimeOffset now)
    {
        HashSet<(long, long)> there = [.. _population.Everybody().Select(each => each.Character?.Place).OfType<Place>().Where(each => each.Copy > 0).Select(KeyOf)];
        foreach ((long World, long Copy) copy in _worlds.Keys.Where(each => each.Copy > 0).ToList())
            if (there.Contains(copy) || !_visited.TryGetValue(copy, out DateTimeOffset last))
                _visited[copy] = now;
            else if (now - last > Unvisited)
            {
                _worlds.Remove(copy);
                _visited.Remove(copy);
            }
    }

    /// <summary>Whether what grows in a world is in every cell of its soil.</summary>
    public Func<long, bool> IsFull { get; set; } = _ => false;

    /// <summary>What grows in a copy of a world is as at the beginning for whoever goes into it next.</summary>
    public void Forget(long world, long copy)
    {
        lock (_gate)
        {
            _worlds.Remove((world, copy));
            _visited.Remove((world, copy));
        }
    }

    /// <summary>Has what somebody owns kept, as it is now.</summary>
    private void Tell(Place place)
    {
        if (place.Copy < 0)
            Changed(place, In(place));
    }

    /// <summary>A resource as it was left.</summary>
    public GrowingResource? Restore(int kind, Place cell, int step, DateTimeOffset growsAt, bool planted, bool rolled = false) =>
        _all.TryGetValue(kind, out Resource? what) && FloorAt(cell) is { } floor ? new GrowingResource(what, floor, step) { Planted = planted, GrowsAt = growsAt, Rolled = rolled } : null;

    private Dictionary<(int X, int Y), GrowingResource> Of(Place place)
    {
        if (_worlds.TryGetValue(KeyOf(place), out Dictionary<(int, int), GrowingResource>? field))
            return field;
        _worlds[KeyOf(place)] = field = [];
        long world = place.World;
        if (place.Copy < 0)
        {
            foreach (GrowingResource resource in Kept(place))
                field[(resource.Place.X, resource.Place.Y)] = resource;
            return field;
        }
        foreach (Growth growth in OfQuests.Where(each => each.World == world && _all.ContainsKey(each.Resource)))
            foreach (IReadOnlyList<int> cell in growth.Cells)
                field[(cell[0], cell[1])] = new GrowingResource(_all[growth.Resource], new Place(world, cell[0], cell[1], (short)cell[2]), growth.Step) { Always = growth.Step };
        HashSet<(int, int)> kept = [.. _elements.Of(world).Values.Select(element => (element.X, element.Y)), .. field.Keys];
        foreach (Territory land in _lands[world])        // also those with no protector, such as the mines
            FillSpots(field, kept, land);
        FillUnmarked(field, kept, world);
        FillLand(field, kept, world, place.Copy);
        if (place.Copy > 0)                              // of a party, and made anew for it: nothing of it is written down
        {
            foreach (GrowingResource each in field.Values)
                each.Place = each.Place with { Copy = place.Copy };
            return field;
        }

        // As the players have left it: first what they have taken, and over it what they have sown.
        foreach (KeptGrowth each in (Ground?.Of(world) ?? []).OrderBy(each => each.Sown))
        {
            GrowingResource? there = field.GetValueOrDefault((each.Place.X, each.Place.Y));
            if (!each.Sown)
            {
                if (there is { Wild: true } && there.Kind.Id == each.Kind)
                    (there.Step, there.GrowsAt) = (Resource.Taken, each.GrowsAt);
            }
            else if (there is null or { IsAway: true } && _all.TryGetValue(each.Kind, out Resource? what))
                field[(each.Place.X, each.Place.Y)] = new GrowingResource(what, each.Place, each.Step) { Planted = true, Sown = true, Before = there, GrowsAt = each.GrowsAt, Rolled = each.Rolled };
        }

        return field;
    }

    /// <summary>All that there is of a kind that grew by itself in a territory, and when some of it was last seen there.</summary>
    private sealed record Stock(Territory Land, Resource Kind, IReadOnlyList<GrowingResource> Wild)
    {
        public DateTimeOffset? Seen { get; set; }
    }

    private readonly List<Stock> _stocks = [];

    /// <summary>
    /// Ours, for a server of a few players: how long a territory is without any of a kind that it had before its protector sows some again, and how
    /// many. In the client some of them say that they do so in theirs ("I have to replant them myself"), and that elsewhere nobody will.
    /// </summary>
    internal static readonly TimeSpan Extinct = TimeSpan.FromHours(1);
    private const int FewestSown = 3, SownOfEach = 4;

    /// <summary>The protectors sow a few of the kinds that have been lost, anywhere they would grow in their territory.</summary>
    private List<GrowingResource> Resow(DateTimeOffset now)
    {
        List<GrowingResource> sown = [];
        foreach (Stock stock in _stocks)
        {
            if (stock.Wild.Any(each => each.Step != Resource.Taken) || ComesBack(stock.Wild[0]))
                continue;
            var place = new Place(stock.Land.World, 0, 0, 0);
            if (Of(place).Values.Any(each => each.Kind == stock.Kind && each.Step != Resource.Taken && stock.Land.Has(each.Place)))
            {
                stock.Seen = now;
                continue;
            }

            if (now < (stock.Seen ?? stock.Wild.Max(each => each.GrowsAt)) + Extinct)
                continue;
            Place[] ground = [.. CellsOf(stock.Land).Where(each => Grows(stock.Kind, each.Soil)).Select(each => each.Cell)];
            Random.Shared.Shuffle(ground);
            sown.AddRange(ground.Select(cell => Sow(stock.Kind, cell)).OfType<GrowingResource>().Take(Math.Max(FewestSown, stock.Wild.Count / SownOfEach)));
            stock.Seen = now;
        }

        return sown;
    }

    /// <summary>The trees, crops and plants of a world as it is made.</summary>
    private void FillLand(Dictionary<(int, int), GrowingResource> field, HashSet<(int, int)> kept, long world, long copy)
    {
        Dictionary<int, Protector> keepers = _territories.KeptIn(world).ToDictionary(each => each.Land.Id, each => each.Protector);
        foreach (Territory land in _lands[world])        // those with no protector too: the client says what is in each
        {
            Protector? protector = keepers.GetValueOrDefault(land.Id);
            var luck = new Random(protector?.Id ?? land.Id);         // the same places every time
            ILookup<int, Place> cells = CellsOf(land).ToLookup(each => each.Soil, each => each.Cell);
            foreach (IGrouping<ResourceKind, Resource> sort in land.Resources.Select(id => _all.GetValueOrDefault(id)).OfType<Resource>().Where(each => each.Family == 0 && !HasSpots(each)).GroupBy(each => each.Kind))
            {
                Resource[] kinds = [.. sort];
                Wanted? asked = protector?.Resources.Select(each => (Wanted?)each).FirstOrDefault(each => each!.Value.Family == (int)sort.Key);
                int count = IsFull(world) ? cells.Sum(soil => soil.Count()) * kinds.Length : asked is { } wanted ? (wanted.Fewest + wanted.Most) / 2 : land.Amounts.GetValueOrDefault((int)sort.Key) is { Most: > 0 } own ? (own.Fewest + own.Most) / 2 : Untold;
                foreach (Resource kind in kinds)
                    if (Plant(field, kept, [.. cells.Where(soil => Grows(kind, soil.Key)).SelectMany(soil => soil)], luck, kind, Math.Max(1, count / kinds.Length)) is { Count: > 0 } wild && wild[0].Wild && copy == 0 && !IsFull(world))
                        _stocks.Add(new Stock(land, kind, wild));
            }
        }
    }

    private bool Grows(Resource kind, int soil) => _soils.TryGetValue(soil, out Soil? ground) && ground.For(kind) > 0;

    /// <summary>Puts an ore or a shoal in each cell that the client marks for one that the territory has.</summary>
    private void FillSpots(Dictionary<(int, int), GrowingResource> field, HashSet<(int, int)> kept, Territory land)
    {
        ILookup<int, Resource> sorts = land.Resources.Select(id => _all.GetValueOrDefault(id)).OfType<Resource>().Where(HasSpots)
            .SelectMany(kind => _soils.Values.Where(soil => soil.For(kind) > 0).Select(soil => (soil.Id, kind))).ToLookup(each => each.Id, each => each.kind);
        var luck = new Random(land.Id);                  // the same in the same places every time
        foreach (IGrouping<int, Place> same in SpotsOf(land, soil => sorts.Contains(soil) || _spots.Contains(soil)).ToLookup(each => each.Soil, each => each.Cell).OrderByDescending(each => sorts.Contains(each.Key)))
        {
            Resource[] kinds = sorts.Contains(same.Key) ? [.. sorts[same.Key]] : Unlisted([.. _spots[same.Key]], land);
            if (kinds.Length == 0 || (kinds.Length > 1 && !sorts.Contains(same.Key) && same.Count() < FewestMarks))
                continue;
            Place[] spots = [.. same.Where(cell => kept.Add((cell.X, cell.Y)))];
            luck.Shuffle(spots);
            for (int at = 0; at < spots.Length; at++)
                field[(spots[at].X, spots[at].Y)] = Grown(kinds[at % kinds.Length], spots[at], luck);
        }
    }

    /// <summary>Ours: fewer cells than these with a mark that the territory has nothing for, and that could be of several, are left alone.</summary>
    private const int FewestMarks = 5;

    /// <summary>Ours: a territory for levels further apart than these says nothing of which resource it would have.</summary>
    private const int WidestRange = 60;

    /// <summary>
    /// INFERRED. What to put where the client marks cells, and draws their stands, in a territory whose list has nothing for them: the only one
    /// that goes in that kind of ground, or of several those nearest to the levels of the territory.
    /// </summary>
    internal static Resource[] Unlisted(Resource[] fit, Territory land)
    {
        if (fit.Length > 1 && (land.MaxLevel <= 0 || land.MaxLevel - land.MinLevel > WidestRange))
            return [];
        int Off(Resource kind) => Math.Max(0, Math.Max(land.MinLevel - kind.Level, kind.Level - land.MaxLevel));
        return [.. fit.Where(kind => Off(kind) == fit.Min(Off))];
    }

    /// <summary>INFERRED too, but by hand: see <c>ores.json</c>.</summary>
    private void FillUnmarked(Dictionary<(int, int), GrowingResource> field, HashSet<(int, int)> kept, long world)
    {
        var luck = new Random((int)world);
        foreach (OreStands stands in Unmarked.Where(each => each.World == world))
            foreach (IReadOnlyList<int> at in stands.Cells)
                if (_all.TryGetValue(stands.Resource, out Resource? kind) && SpotAt(world, at[0], at[1]) is { } cell && kept.Add((cell.X, cell.Y)))
                    field[(cell.X, cell.Y)] = Grown(kind, cell, luck, comesBack: true);
    }

    /// <summary>A cell where there may be an ore or a shoal: one gets to it, or it is of the water and a line reaches it from a shore.</summary>
    private Place? SpotAt(long world, int x, int y)
    {
        if (!_maps.BlocksOf(world).TryGetValue(((int)Math.Floor(x / (double)MapBlock.Side), (int)Math.Floor(y / (double)MapBlock.Side)), out MapBlock? block))
            return null;
        var cell = new Place(world, x, y, block.HeightAt(x, y));
        return !_maps.At(world, x, y).Any() ? IsCastAt(cell) ? cell : null : FloorAt(cell) is { } floor && _maps.IsReached(floor) ? floor : null;
    }

    /// <summary>The cells of a territory with some kinds of ground: those one gets to, and those of the water that a line reaches from a shore.</summary>
    private IEnumerable<(int Soil, Place Cell)> SpotsOf(Territory land, Func<int, bool> isOne)
    {
        foreach (var (column, row) in land.Squares)
            for (int x = column * MapBlock.Side; x < (column + 1) * MapBlock.Side; x++)
                for (int y = row * MapBlock.Side; y < (row + 1) * MapBlock.Side; y++)
                    if (_elements.SoilAt(land.World, x, y) is var soil && isOne(soil) && SpotAt(land.World, x, y) is { } cell)
                        yield return (soil, cell);
    }

    /// <summary>Whether somebody can fish in a cell of the water: from the shore in a straight line, as the client looks for where to stand.</summary>
    private bool IsCastAt(Place water)
    {
        for (int far = 1; far <= CraftHandler.ReachOf(CraftHandler.Fisherman); far++)
            foreach (var (x, y) in new[] { (far, 0), (-far, 0), (0, far), (0, -far) })
                if (FloorAt(water with { X = water.X + x, Y = water.Y + y }) is { } shore && _maps.IsReached(shore))
                    return true;
        return false;
    }

    /// <summary>The cells of a territory in which something may grow on land.</summary>
    private IEnumerable<(int Soil, Place Cell)> CellsOf(Territory land)
    {
        foreach (var (column, row) in land.Squares)
            for (int x = column * MapBlock.Side; x < (column + 1) * MapBlock.Side; x++)
                for (int y = row * MapBlock.Side; y < (row + 1) * MapBlock.Side; y++)
                    if (_elements.SoilAt(land.World, x, y) is not 0 and var soil && _maps.At(land.World, x, y).Where(ground => ground.Walkable).Select(ground => (Ground?)ground).FirstOrDefault() is { IsForResources: true } floor
                        && new Place(land.World, x, y, floor.Altitude) is var cell && _maps.IsReached(cell))
                        yield return (soil, cell);
    }

    /// <summary>One that has been growing there by itself for some time.</summary>
    private GrowingResource Grown(Resource kind, Place cell, Random luck, bool comesBack = false)
    {
        int[] steps = [.. kind.Steps.Keys.Where(step => step != Resource.Taken && step != kind.RareStep).DefaultIfEmpty(1)];
        return new GrowingResource(kind, cell, steps[luck.Next(steps.Length)]) { GrowsAt = _clock.GetUtcNow() + Growing * luck.NextDouble(), Wild = !comesBack && GrowingResource.IsOfTheLand(kind.Kind) };
    }

    private List<GrowingResource> Plant(Dictionary<(int, int), GrowingResource> field, HashSet<(int, int)> kept, Place[] ground, Random luck, Resource kind, int count)
    {
        List<GrowingResource> wild = [];
        luck.Shuffle(ground);
        int apart = ground.Length > count * Wide ? Apart : 0;
        foreach (Place cell in ground)
        {
            if (count == 0)
                break;
            if (kept.Contains((cell.X, cell.Y)))
                continue;
            wild.Add(field[(cell.X, cell.Y)] = Grown(kind, cell, luck));
            count--;
            for (int dx = -apart; dx <= apart; dx++)
                for (int dy = -apart; dy <= apart; dy++)
                    kept.Add((cell.X + dx, cell.Y + dy));
        }

        return wild;
    }

    /// <summary>How many resources of each sort there are in a territory; none, of a sort of its own that has all been taken: its client shuts the window of whoever has no sort at all.</summary>
    public IReadOnlyDictionary<int, int> Count(Territory land)
    {
        Dictionary<int, int> all;
        lock (_gate)
            all = Of(new Place(land.World, 0, 0, 0)).Values.Where(each => each.Step != Resource.Taken && land.Has(each.Place)).GroupBy(each => (int)each.Kind.Kind).ToDictionary(same => same.Key, same => same.Count());
        foreach (int own in land.Resources)
            if (_all.TryGetValue(own, out Resource? kind))
                all.TryAdd((int)kind.Kind, 0);
        return all;
    }

    private async Task GrowAsync()
    {
        using var timer = new PeriodicTimer(Look, _clock);
        try
        {
            await timer.EachAsync(async () =>
            {
                Dictionary<int, IReadOnlyDictionary<int, int>> census = [];
                bool Balanced(GrowingResource resource)
                {
                    if (_territories.At(resource.Place) is not { } protector)
                        return false;
                    int family = (int)resource.Kind.Kind;
                    var wish = protector.Resources.FirstOrDefault(wanted => wanted.Family == family);
                    if (wish.Family == 0)
                        return false;
                    if (!census.TryGetValue(protector.Id, out var counts))
                        census[protector.Id] = counts = Count(_territories.LandOf(protector));
                    int count = counts.GetValueOrDefault(family);
                    return count >= wish.Fewest && count <= wish.Most;
                }

                List<GrowingResource> grown = [], hatched = [], changed = [], sown;
                DateTimeOffset now = _clock.GetUtcNow();
                lock (_gate)
                {
                    LeaveEmpty(now);
                    foreach (GrowingResource resource in _worlds.Values.SelectMany(field => field.Values))
                    {
                        if (resource.Taker is not null || resource.GrowsAt > now)
                            continue;
                        bool wasAway = resource.Step == Resource.Taken;
                        if (wasAway && !ComesBack(resource))
                            continue;
                        // As many steps as there has been time for: with the server off, it has gone on growing.
                        (int before, bool rolled) = (resource.Step, resource.Rolled);
                        while (resource.GrowsAt <= now && !(resource.Kind.Family != 0 && resource.Step == resource.Kind.LastStep)
                            && NextOf(resource, Balanced, Random.Shared.NextDouble, Rules()) is { } next)
                            (resource.Step, resource.GrowsAt) = (next, resource.GrowsAt + GrowthOf(resource.Kind, resource.Place));
                        if (resource.Step != before)
                        {
                            resource.ComesBack = wasAway;
                            grown.Add(resource);
                        }

                        // Of the wild ones only their coming back is written down; the others are as they were made.
                        if (resource.Wild ? wasAway : resource.Step != before || resource.Rolled != rolled)
                            changed.Add(resource);
                        if (resource.GrowsAt <= now && resource.Kind.Family != 0 && resource.Step == resource.Kind.LastStep)
                            hatched.Add(resource);
                    }

                    sown = Resow(now);
                }

                foreach (GrowingResource resource in changed.DistinctBy(each => KeyOf(each.Place)))
                    Tell(resource.Place);
                Keep([.. changed, .. sown]);
                await TellAsync(grown);
                await TellAsync(sown, isNew: true);
                await ClearAsync(hatched);
                foreach (GrowingResource resource in hatched)
                    await Hatched(resource.Kind.Family, resource.Place);
            }, _stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal static int? NextOf(GrowingResource resource) => NextOf(resource, _ => false, Random.Shared.NextDouble);

    internal static int? NextOf(GrowingResource resource, Func<GrowingResource, bool> balanced, Func<double> roll, WakfuRules? rules = null)
    {
        if (resource.Always > 0)
            return resource.Step == resource.Always ? null : resource.Always;
        if (resource.Step == Resource.Taken)
            return 1;
        if (resource.Rolled || resource.Step == resource.Kind.RareStep)
            return null;
        int next = resource.Step + 1;
        if (next == resource.Kind.RareStep)
        {
            resource.Rolled = true;
            if (roll() < RareChance(resource.Kind.Kind, balanced(resource), rules ?? new WakfuRules()))
                return next;
            next++;                                      // trees that give fruit have it after the rare step
        }
        return next != Resource.Taken && resource.Kind.Steps.ContainsKey(next) ? next : null;
    }

    internal static IEnumerable<GrowingResource> VisibleTo(WakfuConnection client, IEnumerable<GrowingResource> changes)
    {
        if (client.Character is not { } player)
            yield break;
        // TellAsync awaits each send. The player can leave or switch characters between two updates.
        foreach (var resource in changes)
        {
            if (client.Character is not { } current || current.Id != player.Id)
                yield break;
            if (Population.InSight(current.Place, resource.Place))
                yield return resource;
        }
    }

    /// <summary>
    /// Whether the client of somebody has the square of a cell. It keeps no resource of the others, so there is nothing for it to change
    /// in them: they are told of, as they are by then, when it comes to them.
    /// </summary>
    internal Func<WakfuConnection, Place, bool> HasSquareOf { get; set; } = (client, cell) => client.Character is { } character && Scenery.IsAround(character.Place, cell);

    private Task TellAsync(IReadOnlyList<GrowingResource> changed, bool isNew = false) => changed.Count == 0 ? Task.CompletedTask
        : Population.TellAsync(_population.Everybody().SelectMany(client =>
            VisibleTo(client, changed).Where(each => HasSquareOf(client, each.Place))
                .SelectMany(each => client.Character is { } character ? each.News(character.Place, isNew) : [])
                .Select(news => (client, news))));

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _growing;
        _stop.Dispose();
    }
}
