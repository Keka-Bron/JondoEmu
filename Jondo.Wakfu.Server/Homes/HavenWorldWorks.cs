using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>What the guilds do in their haven worlds: buy land, build, raise, dress, move and destroy, and bring items to do it with.</summary>
public sealed partial class HavenWorldHandler
{
    /// <summary>The client's own: what a square of land costs, and how many workers there are at first.</summary>
    private const int PlotPrice = 250_000, FirstWorkers = 3;

    /// <summary>Ours: how many buildings and decorations fit in what the client can be told at once.</summary>
    private const int MostBuildings = 1_500;

    /// <summary>What each boon takes from a price or from the time it takes to build, in hundredths.</summary>
    private static readonly IReadOnlyDictionary<HavenBoon, int> ForTime = new Dictionary<HavenBoon, int> { [HavenBoon.FasterBuilding] = 10, [HavenBoon.MuchFasterBuilding] = 25 };
    private static readonly IReadOnlyDictionary<HavenBoon, int> ForKamas = new Dictionary<HavenBoon, int> { [HavenBoon.FewerKamas] = 2, [HavenBoon.MuchFewerKamas] = 5 };
    private static readonly IReadOnlyDictionary<HavenBoon, int> ForResources = new Dictionary<HavenBoon, int> { [HavenBoon.FewerResources] = 2, [HavenBoon.MuchFewerResources] = 5 };

    /// <summary>What is left of a price or of a time, whole numbers as the client counts it.</summary>
    private long Left(HavenWorld world, long whole, IReadOnlyDictionary<HavenBoon, int> boons) => whole * Math.Max(0, 100 - BoonsOf(world).Sum(boon => boons.GetValueOrDefault(boon))) / 100;

    /// <summary>Why somebody may not manage a haven world.</summary>
    private HavenProblem ProblemOf(WakfuConnection client, HavenWorld world) => guilds.Of(client) is not { } guild || !IsOf(guild, world) ? HavenProblem.WrongGuild
        : guild.May(client.Character!.Id, GuildRight.ManageHavenWorld) ? HavenProblem.None : HavenProblem.NoRight;

    private async Task ChangeAsync(WakfuConnection client, IReadOnlyList<HavenChange> changes)
    {
        foreach (HavenChange change in changes)
        {
            await _turn.WaitAsync();
            try
            {
                HavenProblem problem = _catalog is null || Around(client) is not { } world ? HavenProblem.NoWorld
                    : ProblemOf(client, world) is var why and not HavenProblem.None ? why
                    : await DoAsync(client, world, change);
                if (problem != HavenProblem.None)
                    await client.SendAsync(new HavenChanged(change, problem));
            }
            finally
            {
                _turn.Release();
            }
        }
    }

    private Task<HavenProblem> DoAsync(WakfuConnection client, HavenWorld world, HavenChange change) => change.Act switch
    {
        HavenAct.AddPlot => AddPlotAsync(client, world, change),
        HavenAct.ChangeGround => ChangeGroundAsync(client, world, change),
        HavenAct.Build => BuildAsync(client, world, change),
        HavenAct.Destroy => DestroyAsync(client, world, change),
        HavenAct.Raise => RaiseAsync(client, world, change),
        HavenAct.Dress => DressAsync(client, world, change),
        _ => MoveAsync(client, world, change),
    };

    /// <summary>A change has been made: it is kept, whoever asked for it is told first, and then all who are there.</summary>
    private async Task<HavenProblem> MadeAsync(WakfuConnection client, HavenWorld world, HavenChange change, params IToClient[] news)
    {
        Keep(world);
        await client.SendAsync(new HavenChanged(change, HavenProblem.None));
        await TellAsync(world, news);
        log($"character {client.Character!.Id} does {change.Act} in the haven world of guild {world.Guild}");
        return HavenProblem.None;
    }

    // Land

    private async Task<HavenProblem> AddPlotAsync(WakfuConnection client, HavenWorld world, HavenChange change)
    {
        if (!IsForSale(change.X * 2, change.Y * 2) || !IsForSale(change.X * 2 + 1, change.Y * 2 + 1))
            return HavenProblem.UnknownPlot;
        if (world.Land.Any(plot => (plot.X, plot.Y) == (change.X, change.Y)))
            return HavenProblem.PlotTaken;
        if (!await items.PayAsync(client, -PlotPrice))
            return HavenProblem.NoMoney;
        HavenPlot plot = HavenWorld.PlotOfGrass(change.X, change.Y);
        return await MadeAsync(client, world.With(plot), change, plot);
    }

    private static bool IsForSale(int x, int y) => x is >= HavenWorld.FirstX and <= HavenWorld.LastX && y is >= HavenWorld.FirstY and <= HavenWorld.LastY;

    private async Task<HavenProblem> ChangeGroundAsync(WakfuConnection client, HavenWorld world, HavenChange change)
    {
        if (world.Land.FirstOrDefault(plot => (plot.X, plot.Y) == (change.X >> 1, change.Y >> 1)) is not { } plot)
            return HavenProblem.UnknownPlot;
        if (!HavenGround.IsLand(change.Kind) || !_grounds.ContainsKey(change.Kind) || !_groundPrices.TryGetValue(change.Kind, out int price))
            return HavenProblem.UnknownKind;
        plot = (change.X & 1, change.Y & 1) switch
        {
            (0, 0) => plot with { UpperLeft = change.Kind },
            (1, 0) => plot with { UpperRight = change.Kind },
            (0, 1) => plot with { LowerLeft = change.Kind },
            _ => plot with { LowerRight = change.Kind },
        };
        HavenWorld after = world.With(plot);
        if (after.Buildings.Any(building => ShapeOf(building) is { } shape && !IsLevel(after, shape, building.X, building.Y)))
            return HavenProblem.SomethingThere;
        return await items.PayAsync(client, -price) ? await MadeAsync(client, after, change, plot) : HavenProblem.NoMoney;
    }

    // Buildings

    /// <summary>Whether all the land under a building can be built on.</summary>
    private bool IsLevel(HavenWorld world, BuildingShape shape, int x, int y) => shape.CellsAt(x, y).All(cell =>
        IsForSale(QuarterOf(cell.X), QuarterOf(cell.Y)) && HavenGround.IsLand(world.GroundAt(QuarterOf(cell.X), QuarterOf(cell.Y))) && LandAt(world, cell.X, cell.Y) is { Altitude: 0 });

    /// <summary>Whether a building leaves a cell as it was, so that a decoration may be there.</summary>
    private static bool LeavesFree(BuildingShape shape, (int X, int Y) cell) => shape.Grounds.GetValueOrDefault(cell) is not { } floors || floors.Count == 0 || floors is [{ Altitude: 0 }];

    /// <summary>What keeps a building from being put somewhere.</summary>
    private HavenProblem PlaceFor(HavenWorld world, HavenBuildingKind kind, int skin, int x, int y, long except = 0)
    {
        if (_shapes.GetValueOrDefault(kind.LookWith(skin)) is not { } shape)
            return HavenProblem.UnknownKind;
        if (!IsLevel(world, shape, x, y) || world.Buildings.Any(other => other.Uid != except && Collide(kind, shape, x, y, other)))
            return HavenProblem.NoRoom;
        return In(world).Any(client => shape.Grounds.ContainsKey((client.Character!.Place.X - x, client.Character.Place.Y - y))) ? HavenProblem.SomebodyThere : HavenProblem.None;
    }

    private bool Collide(HavenBuildingKind kind, BuildingShape shape, int x, int y, HavenBuilding other)
    {
        if (ShapeOf(other) is not { } its || _catalog!.Kind(other.Kind) is not { } otherKind)
            return false;
        foreach ((int cellX, int cellY) in shape.CellsAt(x, y))
        {
            (int X, int Y) own = (cellX - x, cellY - y), there = (cellX - other.X, cellY - other.Y);
            if (there.X < 0 || there.Y < 0 || there.X >= its.Width || there.Y >= its.Height)
                continue;
            if (!kind.Decoration && !otherKind.Decoration)
                return true;
            if (!LeavesFree(shape, own) && !its.Bare.Contains(there) && !(kind.Decoration && LeavesFree(its, there)))
                return true;
        }

        return false;
    }

    private int FreeWorkers(HavenWorld world) => FirstWorkers + world.Buildings.Select(building => _catalog!.Kind(building.Kind)).Sum(kind => (kind?.Brings ?? 0) - (kind?.Keeps ?? 0));

    private bool HasWhatItNeeds(HavenWorld world, HavenBuildingKind kind) => _catalog!.EntryOf(kind).Needs.All(need =>
        world.Buildings.Count(building => _catalog.Kind(building.Kind) is { } there && _catalog.IsDone(there) && _catalog.DoesFor(there, need.Type)) >= need.Count);

    /// <summary>Takes what a building costs, all or nothing.</summary>
    private async Task<(HavenProblem Problem, HavenWorld World)> PayForAsync(WakfuConnection client, HavenWorld world, HavenBuildingKind kind)
    {
        if (kind.Keeps > FreeWorkers(world))
            return (HavenProblem.NoWorkers, world);
        if (!HasWhatItNeeds(world, kind))
            return (HavenProblem.NoBuildings, world);
        var resources = (int)Left(world, kind.Resources, ForResources);
        if (resources > world.Resources)
            return (HavenProblem.NoResources, world);
        long kamas = Left(world, kind.Kamas, ForKamas);
        return kamas > 0 && !await items.PayAsync(client, -kamas) ? (HavenProblem.NoMoney, world) : (HavenProblem.None, world with { Resources = world.Resources - resources });
    }

    private async Task<HavenProblem> BuildAsync(WakfuConnection client, HavenWorld world, HavenChange change)
    {
        if (_catalog!.Kind(change.Kind) is not { } kind || !_catalog.IsBeginning(kind) || _catalog.EntryOf(kind) is not { CanBeBought: true } entry)
            return HavenProblem.UnknownKind;
        if (world.Buildings.Count >= MostBuildings
            || entry.Most > 0 && world.Buildings.Count(building => _catalog.EndOf(building.Kind) == _catalog.EndOf(kind.Id)) >= entry.Most)
            return HavenProblem.TooMany;
        if (PlaceFor(world, kind, 0, change.X, change.Y) is var where and not HavenProblem.None)
            return where;
        (HavenProblem problem, world) = await PayForAsync(client, world, kind);
        if (problem != HavenProblem.None)
            return problem;
        var building = new HavenBuilding(world.LastUid + 1, kind.Id, change.X, change.Y, clock.GetUtcNow());
        await MadeAsync(client, world.With(building), change with { Uid = building.Uid, Since = building.Sheet.Since },
            [new HavenBuilt(building.Sheet), .. PutOf(building), new HavenResources(world.Guild, world.Resources)]);
        if (!kind.Decoration)
            await TellGuildAsync(world.Guild, new HavenBuildingBegun(kind.Id));
        return HavenProblem.None;
    }

    private async Task<HavenProblem> RaiseAsync(WakfuConnection client, HavenWorld world, HavenChange change)
    {
        if (world.Building(change.Uid) is not { } building || _catalog!.Kind(building.Kind) is not { } was)
            return HavenProblem.UnknownBuilding;
        if (!_catalog.IsDone(was))
            return HavenProblem.NotFinished;
        if (_catalog.Next(was.Id) is not { } next || _catalog.Kind(next.To) is not { } kind)
            return HavenProblem.CannotBeRaised;
        (HavenProblem problem, world) = await PayForAsync(client, world, kind);
        if (problem != HavenProblem.None)
            return problem;
        HavenBuilding after = building with { Kind = kind.Id, Since = clock.GetUtcNow() };
        await MadeAsync(client, world.With(after), change with { Kind = kind.Id, Since = after.Sheet.Since }, [.. Become(building, after), new HavenResources(world.Guild, world.Resources)]);
        await TellGuildAsync(world.Guild, new HavenBuildingBegun(kind.Id));
        return HavenProblem.None;
    }

    /// <summary>One cannot destroy what another building needs, nor what brings workers who are busy.</summary>
    private async Task<HavenProblem> DestroyAsync(WakfuConnection client, HavenWorld world, HavenChange change)
    {
        if (world.Building(change.Uid) is not { } building || _catalog!.Kind(building.Kind) is not { } kind)
            return HavenProblem.UnknownBuilding;
        HavenWorld after = world.Without(building.Uid);
        if (!kind.CanBeDestroyed || !kind.Decoration && (FreeWorkers(after) < Math.Min(0, FreeWorkers(world))
            || after.Buildings.Any(each => _catalog.Kind(each.Kind) is { } other && HasWhatItNeeds(world, other) && !HasWhatItNeeds(after, other))))
            return HavenProblem.CannotBeDestroyed;
        if (building.Skin != 0)
            await items.GiveAsync(client, building.Skin, 1);
        await MadeAsync(client, after, change, [new HavenBuildingGone(building.Uid), .. GoneOf(building)]);
        if (!kind.Decoration)
            await TellGuildAsync(world.Guild, new HavenBuildingDestroyed(kind.Id));
        return HavenProblem.None;
    }

    /// <summary>Puts the front that an item makes on a building, or its own; the one it had comes back.</summary>
    private async Task<HavenProblem> DressAsync(WakfuConnection client, HavenWorld world, HavenChange change)
    {
        if (world.Building(change.Uid) is not { } building || _catalog!.Kind(building.Kind) is not { } kind)
            return HavenProblem.UnknownBuilding;
        if (change.Kind == building.Skin)
            return HavenProblem.Nothing;
        if (change.Kind != 0 && !kind.Skins.ContainsKey(change.Kind))
            return HavenProblem.WrongItem;
        if (change.Kind != 0 && !await items.TakeAsync(client, change.Kind, 1))
            return HavenProblem.NoItem;
        if (building.Skin != 0)
            await items.GiveAsync(client, building.Skin, 1);
        return await MadeAsync(client, world.With(building with { Skin = change.Kind }), change, new HavenBuildingDressed(building.Uid, change.Kind));
    }

    private async Task<HavenProblem> MoveAsync(WakfuConnection client, HavenWorld world, HavenChange change)
    {
        if (world.Building(change.Uid) is not { } building || _catalog!.Kind(building.Kind) is not { } kind)
            return HavenProblem.UnknownBuilding;
        if (PlaceFor(world, kind, building.Skin, change.X, change.Y, building.Uid) is var where and not HavenProblem.None)
            return where;
        HavenBuilding after = building with { X = change.X, Y = change.Y };
        return await MadeAsync(client, world.With(after), change, [.. Become(building, after)]);
    }

    /// <summary>What a client has to be told of a building that was one way and is another: it has no other way to change one.</summary>
    private IEnumerable<IToClient> Become(HavenBuilding before, HavenBuilding after) => [new HavenBuildingGone(before.Uid), .. GoneOf(before), new HavenBuilt(after.Sheet), .. PutOf(after)];

    private IEnumerable<IToClient> PutOf(HavenBuilding building) => PiecesOf(building).ToList() is { Count: > 0 } pieces ? [Put(pieces)] : [];

    private IEnumerable<IToClient> GoneOf(HavenBuilding building) => PiecesOf(building).ToList() is { Count: > 0 } pieces ? [new ElementsGone([.. pieces.Select(piece => piece.Element.Id)])] : [];

    /// <summary>What has been long enough being built is done, however many steps that is.</summary>
    private async Task FinishAsync(HavenWorld world)
    {
        DateTimeOffset now = clock.GetUtcNow();
        foreach (HavenBuilding was in world.Buildings)
        {
            HavenBuilding building = was;
            while (_catalog!.Next(building.Kind) is { Takes: { } takes } next && building.Since + TimeSpan.FromTicks(Left(world, takes.Ticks, ForTime)) is var done && done <= now)
            {
                HavenBuilding after = building with { Kind = next.To, Since = done };
                Keep(world = world.With(after));
                await TellAsync(world, [.. Become(building, after)]);
                await TellGuildAsync(world.Guild, new HavenBuildingFinished(building.Kind, after.Kind));
                building = after;
            }
        }
    }

    // Resources

    /// <summary>Turns items into what the buildings are made of: as much as the level of each.</summary>
    private async Task CollectAsync(WakfuConnection client, HavenCollectRequest asked)
    {
        if (items.IsBusy(client) || client.Belongings is null || !IsBeside(client, HavenWorld.Collector))
            return;
        await _turn.WaitAsync();
        try
        {
            if (Around(client) is not { } world || !IsOf(guilds.Of(client), world))
                return;
            int before = world.Resources;
            List<ItemChange> news = [];
            foreach (var (uid, quantity) in asked.Items)
            {
                if (items.With(client, uid) is not { } belongings || belongings.Find(uid) is not { Bag: > 0, Locked: false } item || belongings.KindOf(item) is not { CanBeTraded: true } kind)
                    continue;
                int worth = Math.Max(1, kind.Level), taken = Math.Min(Math.Min(quantity, item.Quantity), (HavenWorld.MostResources - world.Resources) / worth);
                if (taken <= 0)
                    continue;
                news.AddRange(belongings.Remove(uid, taken));
                world = world with { Resources = world.Resources + taken * worth };
            }

            if (news.Count > 0)
            {
                Keep(world);
                await client.SendAsync(new InventoryChanges(news, Announced: false));
                await TellAsync(world, new HavenResources(world.Guild, world.Resources));
                log($"character {client.Character!.Id} brings {world.Resources - before} resources to the haven world of guild {world.Guild}");
            }

            await client.SendAsync(new HavenCollector(world.Resources));
        }
        finally
        {
            _turn.Release();
        }
    }
}
