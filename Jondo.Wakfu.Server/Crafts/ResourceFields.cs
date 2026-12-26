using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Crafts;

/// <summary>One resource in its cell.</summary>
public sealed class GrowingResource(Resource kind, Place place, int step)
{
    public Resource Kind { get; } = kind;
    public Place Place { get; } = place;
    public int Step { get; set; } = step;
    public DateTimeOffset GrowsAt { get; set; }

    /// <summary>Who is getting something of it.</summary>
    public WakfuConnection? Taker { get; set; }

    /// <summary>Somebody put it there: once taken it is gone.</summary>
    public bool Planted { get; init; }

    public GroundResource Sheet => new(Kind.Id, Place.X, Place.Y, Place.Altitude, Step);
}

/// <summary>
/// The resources of the worlds. Each protector says how many trees, crops and plants it wants in its territory, and the
/// levels of the monsters there which they are; ores are by the walls. They grow by themselves, and again once taken.
/// </summary>
public sealed class ResourceFields : IAsyncDisposable
{
    /// <summary>How often they are looked at, and how long each step takes.</summary>
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(5), Growing = TimeSpan.FromSeconds(90);

    /// <summary>How often one goes to its last step, the rare one, when it comes to it.</summary>
    private const double Rare = 0.04;

    /// <summary>How many ores a territory has, and how many kinds of each sort suit a level.</summary>
    private const int Ores = 24, KindsOfEach = 2;

    /// <summary>At most one for this many cells of the territory, and this far from other things.</summary>
    private const int CellsForEach = 25, Apart = 2;

    private readonly Lock _gate = new();
    private readonly WorldElements _elements;
    private readonly WorldMaps _maps;
    private readonly Territories _territories;
    private readonly IReadOnlyDictionary<int, Resource> _all;
    private readonly ILookup<(ResourceKind Kind, int Level), Resource> _kinds;
    private readonly Dictionary<long, Dictionary<(int X, int Y), GrowingResource>> _worlds = [];
    private readonly TimeProvider _clock;
    private readonly Population _population;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _growing;

    public ResourceFields(string clientFolder, WorldMaps maps, WorldElements elements, Territories territories, Population population, TimeProvider? clock = null)
    {
        (_maps, _elements, _territories, _population, _clock) = (maps, elements, territories, population, clock ?? TimeProvider.System);
        _all = Resource.All(clientFolder);
        _kinds = _all.Values.Where(resource => resource.Level > 0 && resource.Steps.Values.Any(step => step.Any(collect => collect.Craft != 0)))
            .OrderBy(resource => resource.Id).ToLookup(resource => (resource.Kind, resource.Level));
        _growing = GrowAsync();
    }

    public IReadOnlyCollection<GrowingResource> In(long world)
    {
        lock (_gate)
            return [.. Of(world).Values];
    }

    public GrowingResource? At(long world, int x, int y)
    {
        lock (_gate)
            return Of(world).GetValueOrDefault((x, y));
    }

    /// <summary>The floor of a cell that is nearest to a height.</summary>
    public Place? FloorAt(Place cell) => _maps.At(cell.World, cell.X, cell.Y).Select(ground => cell with { Altitude = ground.Altitude })
        .Where(each => _maps.CanStand(each)).OrderBy(each => Math.Abs(each.Altitude - cell.Altitude)).Select(each => (Place?)each).FirstOrDefault();

    /// <summary>Whether a seed would have room in a cell.</summary>
    public bool HasRoom(Place cell) => _maps.CanStand(cell) && At(cell.World, cell.X, cell.Y) is null
        && !_elements.Of(cell.World).Values.Any(element => (element.X, element.Y) == (cell.X, cell.Y));

    /// <summary>Puts in the ground something that will grow.</summary>
    public async Task<GrowingResource?> PlantAsync(int kind, Place cell)
    {
        if (!_all.TryGetValue(kind, out Resource? what) || !HasRoom(cell))
            return null;
        var made = new GrowingResource(what, cell, what.Steps.Keys.Where(step => step != Resource.Taken).DefaultIfEmpty(1).Min()) { Planted = true, GrowsAt = _clock.GetUtcNow() + Growing };
        lock (_gate)
            if (!Of(cell.World).TryAdd((cell.X, cell.Y), made))
                return null;
        await Population.TellAsync(_population.Everybody().Where(client => client.Character is { } character && Population.InSight(character.Place, cell))
            .Select(client => (client, (IToClient)new ResourceAppears(made.Sheet))));
        return made;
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
            if (!HasRoom(cell))
                continue;
            var one = new GrowingResource(what, cell, step) { Planted = true, GrowsAt = DateTimeOffset.MaxValue };
            lock (_gate)
                if (Of(cell.World).TryAdd((cell.X, cell.Y), one))
                    made.Add(one);
        }

        await Population.TellAsync(_population.Everybody().Where(client => client.Character is not null).SelectMany(client =>
            made.Where(each => Population.InSight(client.Character!.Place, each.Place)).Select(each => (client, (IToClient)new ResourceAppears(each.Sheet)))));
        return made;
    }

    /// <summary>Takes away those that nobody is getting anything of.</summary>
    public async Task ClearAsync(IEnumerable<GrowingResource> some)
    {
        List<GrowingResource> gone = [];
        lock (_gate)
            foreach (GrowingResource resource in some)
                if (Of(resource.Place.World).GetValueOrDefault((resource.Place.X, resource.Place.Y)) == resource && resource.Taker is null)
                {
                    resource.Step = Resource.Taken;
                    Of(resource.Place.World).Remove((resource.Place.X, resource.Place.Y));
                    gone.Add(resource);
                }

        await TellAsync(gone);
    }

    /// <summary>One of them is of the one who asks until it is let go; false when somebody else was first.</summary>
    public bool Hold(GrowingResource resource, WakfuConnection client)
    {
        lock (_gate)
        {
            if (resource.Taker is not null && resource.Taker != client)
                return false;
            resource.Taker = client;
            return true;
        }
    }

    /// <summary>Whoever had it lets it go, with or without taking what it had.</summary>
    public async Task LetGoAsync(GrowingResource resource, bool taken)
    {
        lock (_gate)
        {
            resource.Taker = null;
            if (!taken)
                return;
            resource.Step = Resource.Taken;
            resource.GrowsAt = _clock.GetUtcNow() + Growing;
            if (resource.Planted)
                Of(resource.Place.World).Remove((resource.Place.X, resource.Place.Y));
        }

        await TellAsync([resource]);
    }

    private Dictionary<(int X, int Y), GrowingResource> Of(long world)
    {
        if (_worlds.TryGetValue(world, out Dictionary<(int, int), GrowingResource>? field))
            return field;
        _worlds[world] = field = [];
        if (!_territories.Worlds.Contains(world))
            return field;
        HashSet<(int, int)> kept = [.. _elements.Of(world).Values.SelectMany(element =>
            from dx in Enumerable.Range(-Apart, 2 * Apart + 1)
            from dy in Enumerable.Range(-Apart, 2 * Apart + 1)
            select (element.X + dx, element.Y + dy))];
        foreach (var (protector, ground) in _territories.Of(world))
        {
            var luck = new Random(protector.Id);         // the same places every time
            int level = _territories.CraftLevelOf(protector);
            foreach (Wanted wanted in protector.Resources)
                Plant(field, kept, ground, luck, (ResourceKind)wanted.Family, level, (wanted.Fewest + wanted.Most) / 2);
            Plant(field, kept, ground, luck, ResourceKind.Ore, level, Ores);
        }

        return field;
    }

    private void Plant(
        Dictionary<(int, int), GrowingResource> field, HashSet<(int, int)> kept, IReadOnlyList<Place> ground, Random luck, ResourceKind kind, int level, int count)
    {
        Resource[] kinds = [.. _kinds[(kind, level)].Take(KindsOfEach)];
        if (kinds.Length == 0 || ground.Count == 0)
            return;
        count = Math.Min(count, ground.Count / CellsForEach);
        for (int tries = count * 30; tries > 0 && count > 0; tries--)
        {
            Place cell = ground[luck.Next(ground.Count)];
            int free = Free(cell);
            if (kept.Contains((cell.X, cell.Y)) || (kind == ResourceKind.Ore ? free is 8 or < 4 : free < 8))
                continue;
            Resource what = kinds[luck.Next(kinds.Length)];
            int[] steps = [.. what.Steps.Keys.Where(step => step != Resource.Taken && step != what.LastStep).DefaultIfEmpty(1)];
            field[(cell.X, cell.Y)] = new GrowingResource(what, cell, steps[luck.Next(steps.Length)]) { GrowsAt = _clock.GetUtcNow() + Growing * luck.NextDouble() };
            count--;
            for (int dx = -Apart; dx <= Apart; dx++)
                for (int dy = -Apart; dy <= Apart; dy++)
                    kept.Add((cell.X + dx, cell.Y + dy));
        }
    }

    /// <summary>How many of the cells around one can be walked on.</summary>
    private int Free(Place cell)
    {
        int free = 0;
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                if ((dx, dy) != (0, 0) && _maps.At(cell.World, cell.X + dx, cell.Y + dy).Any(ground => ground.Walkable && Math.Abs(ground.Altitude - cell.Altitude) <= 2))
                    free++;
        return free;
    }

    private async Task GrowAsync()
    {
        using var timer = new PeriodicTimer(Look, _clock);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                List<GrowingResource> grown = [];
                DateTimeOffset now = _clock.GetUtcNow();
                lock (_gate)
                    foreach (GrowingResource resource in _worlds.Values.SelectMany(field => field.Values))
                        if (resource.Taker is null && resource.GrowsAt <= now && NextOf(resource) is { } next)
                        {
                            (resource.Step, resource.GrowsAt) = (next, now + Growing);
                            grown.Add(resource);
                        }

                await TellAsync(grown);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static int? NextOf(GrowingResource resource)
    {
        if (resource.Step == Resource.Taken)
            return 1;
        int next = resource.Step + 1;
        return !resource.Kind.Steps.ContainsKey(next) || next == Resource.Taken || (next == resource.Kind.LastStep && Random.Shared.NextDouble() >= Rare) ? null : next;
    }

    private Task TellAsync(IReadOnlyList<GrowingResource> changed) => changed.Count == 0 ? Task.CompletedTask
        : Population.TellAsync(_population.Everybody().Where(client => client.Character is not null).SelectMany(client =>
            changed.Where(each => Population.InSight(client.Character!.Place, each.Place))
                .Select(each => (client, (IToClient)new ResourceGrows(each.Place.X, each.Place.Y, each.Place.Altitude, each.Step)))));

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _growing;
        _stop.Dispose();
    }
}
