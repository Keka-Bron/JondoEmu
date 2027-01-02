using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>
/// The haven worlds of the guilds. A guild gets one with the last thing it can learn; the client makes the ground of it
/// from what it is told, so the server makes the same one to know where one can walk.
/// </summary>
public sealed partial class HavenWorldHandler(
    IWakfuHavenWorlds store, GuildHandler guilds, WorldEntry worlds, ItemHandler items, Population population, Travels travels, TimeProvider clock, Action<string> log) : IAsyncDisposable
{
    /// <summary>Where the client says one comes out, for those who came in before the server last started.</summary>
    private static readonly Place Outside = new(527, 93, -41, 8);

    /// <summary>The only one of the client's creatures with whom one manages a haven world, and the numbers of the model of the way out and of what takes items.</summary>
    internal const int Clerk = 2069;
    private const int ExitModel = 16530, CollectorModel = 19119;
    private const long ClerkId = -999_999, ExitId = -1, CollectorId = -2;

    /// <summary>The things of the buildings are numbered after them, below those of the gate.</summary>
    private const int MostParts = 16;

    internal const byte TowardsTheBridge = 3;

    /// <summary>What the client says when it begins to look into something.</summary>
    private const int Opens = 12;

    /// <summary>Ours: how many the window of an entrance shows at once, how near one has to be to those at the gate, and how often the buildings are looked at.</summary>
    private const int OnePage = 10, Earshot = 6;
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<long, HavenWorld> _worlds = new(store.All().ToDictionary(world => world.Guild));
    private readonly ConcurrentDictionary<long, Place> _outside = new();

    /// <summary>Only one thing changes the haven worlds at a time.</summary>
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Task _living = Task.CompletedTask;
    private HavenCatalog? _catalog;
    private IReadOnlyDictionary<int, HavenGround> _grounds = new Dictionary<int, HavenGround>();
    private IReadOnlyDictionary<int, int> _groundPrices = new Dictionary<int, int>();
    private IReadOnlyDictionary<int, BuildingShape> _shapes = new Dictionary<int, BuildingShape>();
    private IReadOnlyDictionary<int, ElementModel> _models = new Dictionary<int, ElementModel>();

    /// <summary>Something to use in a haven world, and how the client is told of it.</summary>
    private sealed record Piece(WorldElement Element, ElementState State, int Model);

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["HavenWorldListRequest"] = (client, body) => ListAsync(client, HavenWorldListRequest.Read(body));
        handlers["HavenWorldEnterRequest"] = (client, body) => EnterAsync(client, body.Long(), body.Long());
        handlers["HavenWorldLeaveRequest"] = (client, _) => LeaveAsync(client);
        handlers["HavenWorldInformationRequest"] = (client, body) => InformAsync(client, body.Long());
        handlers["HavenWorldLockRequest"] = (client, _) => LockAsync(client);
        handlers["HavenChangeRequest"] = (client, body) => ChangeAsync(client, HavenChange.ReadAll(body));
        handlers["HavenCollectRequest"] = (client, body) => CollectAsync(client, HavenCollectRequest.Read(body));
    }

    public void UseClient(string folder, WorldMaps maps)
    {
        _catalog = new HavenCatalog(folder);
        (_grounds, _groundPrices, _shapes, _models) = (HavenGround.All(folder), HavenGround.Prices(folder), BuildingShape.All(folder), ElementModel.All(folder));
        maps.Made = GroundOf;
        _living = LiveAsync();
    }

    private HavenWorld? At(long world) => HavenWorld.GuildOf(world) is { } guild ? _worlds.GetValueOrDefault(guild) : null;

    /// <summary>The haven world somebody is in.</summary>
    private HavenWorld? Around(WakfuConnection client) => client.Character is { } character ? At(character.Place.World) : null;

    private static bool IsOf(Guild? guild, HavenWorld world) => guild?.Id == world.Guild;

    /// <summary>Whether somebody is let into a haven world, whose guild may have come to its end a moment ago.</summary>
    private bool MayGoIn(WakfuCharacter character, HavenWorld world) => world.GuildOnly ? IsOf(guilds.Of(character.Id), world) : guilds.Find(world.Guild) is not null;

    private IReadOnlyList<WakfuConnection> In(HavenWorld world) => [.. population.Everybody().Where(client => client.Character?.Place.World == world.World)];

    private async Task TellAsync(HavenWorld world, params IToClient[] news)
    {
        IReadOnlyList<WakfuConnection> here = In(world);
        foreach (IToClient what in news)
            await Population.TellAsync(here.Select(client => (client, what)));
    }

    private Task TellGuildAsync(long id, IToClient what) => guilds.Find(id) is not { } guild ? Task.CompletedTask
        : Population.TellAsync(population.Everybody().Where(client => client.Character is { } character && guild.Member(character.Id) is not null).Select(client => (client, what)));

    private void Keep(HavenWorld world)
    {
        _worlds[world.Guild] = world;
        store.Save(world);
    }

    // The ground

    private BuildingShape? ShapeOf(HavenBuilding building) => _catalog?.Kind(building.Kind) is { } kind ? _shapes.GetValueOrDefault(kind.LookWith(building.Skin)) : null;

    /// <summary>The land of a cell, without what is built on it.</summary>
    private Ground? LandAt(HavenWorld world, int x, int y)
    {
        (int column, int line) = (QuarterOf(x), QuarterOf(y));
        return _grounds.GetValueOrDefault(world.GroundAt(column, line))?.At(x - column * HavenGround.Side, y - line * HavenGround.Side);
    }

    private static int QuarterOf(int cell) => (int)Math.Floor(cell / (double)HavenGround.Side);

    private IEnumerable<Ground>? GroundOf(long number, int x, int y)
    {
        if (HavenWorld.GuildOf(number) is null)
            return null;
        if (At(number) is not { } world)
            return [];
        List<Ground> built = [];
        foreach (HavenBuilding building in world.Buildings)
            if (ShapeOf(building)?.Grounds.GetValueOrDefault((x - building.X, y - building.Y)) is { } floors)
                built.AddRange(floors);
        return LandAt(world, x, y) is { } land && !built.Any(floor => floor.Altitude - floor.Height <= land.Altitude && land.Altitude <= floor.Altitude) ? [land, .. built] : built;
    }

    // What there is to use

    private Piece? PieceOf(long id, int number, int x, int y, short altitude, long? building = null)
    {
        if (_models.GetValueOrDefault(number) is not { } model)
            return null;
        var element = new WorldElement(id, model.Kind, x, y, altitude)
        {
            Parameter = model.Parameter, State = model.State, Visible = model.Visible, Usable = model.Usable, Blocks = model.Blocks,
        };
        return new Piece(element, new ElementState(id, model.State)
        {
            Visible = model.Visible, Usable = model.Usable && Travels.CanBeUsed(element), Blocks = model.Blocks, Hides = model.Hides,
            Building = model.Kind == ElementKind.HavenBoard ? building : null,
        }, number);
    }

    private IEnumerable<Piece> PiecesOf(HavenBuilding building) => (_catalog?.Kind(building.Kind)?.Parts ?? [])
        .Select((part, at) => PieceOf(-(building.Uid * MostParts + at), part.Model, building.X + part.X, building.Y + part.Y, part.Altitude, building.Uid)).OfType<Piece>();

    private IEnumerable<Piece> PiecesOf(HavenWorld world) => new[]
    {
        PieceOf(ExitId, ExitModel, HavenWorld.Exit.X, HavenWorld.Exit.Y, HavenWorld.Exit.Altitude),
        PieceOf(CollectorId, CollectorModel, HavenWorld.Collector.X, HavenWorld.Collector.Y, HavenWorld.Collector.Altitude),
    }.OfType<Piece>().Concat(world.Buildings.SelectMany(PiecesOf));

    private static ElementsPut Put(IEnumerable<Piece> pieces) =>
        new([.. pieces.Select(piece => (piece.State, (long)piece.Model, piece.Element.X, piece.Element.Y, piece.Element.Altitude))]);

    /// <summary>What there is to use in some cells of a haven world.</summary>
    public IEnumerable<IToClient> In(Place around, Func<Place, bool> where) =>
        At(around.World) is { } world && PiecesOf(world).Where(piece => where(around with { X = piece.Element.X, Y = piece.Element.Y })).ToList() is { Count: > 0 } pieces ? [Put(pieces)] : [];

    /// <summary>What somebody could use in the haven world it is in.</summary>
    public IEnumerable<WorldElement> Usable(WakfuConnection client) => Around(client) is { } world ? PiecesOf(world).Select(piece => piece.Element) : [];

    /// <summary>Somebody uses something; false when it is nothing of the haven worlds.</summary>
    public async Task<bool> UseAsync(WakfuConnection client, WorldElement element, int action)
    {
        switch (element.Kind)
        {
            case ElementKind.HavenEntrance:              // the client opens its window by itself
                return true;
            case ElementKind.HavenExit:
                await LeaveAsync(client);
                return true;
            case ElementKind.HavenBoard or ElementKind.HavenCollector when Around(client) is { } world:
                if (!IsOf(guilds.Of(client), world))
                    await client.SendAsync(new HavenManaged(HavenProblem.WrongGuild, null));
                else if (element.Kind == ElementKind.HavenBoard)
                    await client.SendAsync(new HavenManaged(HavenProblem.None, PaperOf(world)));
                else if (action == Opens)
                    await client.SendAsync(new HavenCollector(world.Resources));
                return true;
            default:
                return false;
        }
    }

    /// <summary>Somebody does something to a creature; false when it is not the one who runs a haven world.</summary>
    public async Task<bool> TouchAsync(WakfuConnection client, long id)
    {
        if (id != ClerkId || Around(client) is not { } world || !IsBeside(client, HavenWorld.Clerk))
            return false;
        HavenProblem problem = ProblemOf(client, world);
        await client.SendAsync(new HavenManaged(problem, problem == HavenProblem.None ? PaperOf(world) : null));
        return true;
    }

    private static bool IsBeside(WakfuConnection client, Place what) =>
        client.Character is { Place: var place } && Math.Max(Math.Abs(place.X - what.X), Math.Abs(place.Y - what.Y)) <= Earshot;

    // Coming and going

    private HavenWorldSheet? SheetOf(HavenWorld world) => guilds.Find(world.Guild) is { } guild ? new(guild.Id, guild.Blazon, guild.Name, world.Resources, Open: true, world.GuildOnly) : null;

    private HavenWorldPaper? PaperOf(HavenWorld world) => SheetOf(world) is { } sheet ? new(sheet, [.. world.Buildings.Select(building => building.Sheet)], [.. world.Plots]) : null;

    private Task ListAsync(WakfuConnection client, HavenWorldListRequest asked)
    {
        long own = guilds.Of(client)?.Id ?? 0;
        List<HavenWorldSheet> all = [.. _worlds.Values.Select(SheetOf).OfType<HavenWorldSheet>()
            .Where(world => world.Name.Contains(asked.Name, StringComparison.OrdinalIgnoreCase) && (asked.WithGuildOnly || !world.GuildOnly))
            .OrderBy(world => world.Guild != own).ThenBy(world => world.Name, StringComparer.OrdinalIgnoreCase)];
        return client.SendAsync(new HavenWorldList(Math.Max(1, (all.Count + OnePage - 1) / OnePage), [.. all.Skip((Math.Max(1, asked.Page) - 1) * OnePage).Take(OnePage)]));
    }

    private Task InformAsync(WakfuConnection client, long guild) =>
        client.SendAsync(new HavenWorldInformation(_worlds.GetValueOrDefault(guild) is { } world ? PaperOf(world) : null));

    private async Task EnterAsync(WakfuConnection client, long guild, long entrance)
    {
        if (_catalog is null || client.Character is not { } character || items.IsBusy(client) || client.Run is not null || travels.IsHeld(client)
            || travels.AtHand(client, entrance)?.Kind != ElementKind.HavenEntrance)
            return;
        if (_worlds.GetValueOrDefault(guild) is not { } world || !MayGoIn(character, world))
        {
            await client.SendAsync(new HavenWorldClosed(_worlds.ContainsKey(guild) ? HavenEntry.NotOfTheGuild : HavenEntry.Unknown));
            return;
        }

        _outside[character.Id] = character.Place;
        await worlds.TravelAsync(client, HavenWorld.Arrival with { World = world.World });
        log($"character {character.Id} goes into the haven world of guild {guild}");
    }

    private Task LeaveAsync(WakfuConnection client) =>
        client.Character is { } character && HavenWorld.GuildOf(character.Place.World) is not null && !items.IsBusy(client)
            ? worlds.TravelAsync(client, OutsideOf(character)) : Task.CompletedTask;

    private Place OutsideOf(WakfuCharacter character) => _outside.GetValueOrDefault(character.Id, Outside);

    /// <summary>Where somebody who left the game in a haven world comes back to: there, while it is let in.</summary>
    public Place Back(WakfuCharacter character)
    {
        if (HavenWorld.GuildOf(character.Place.World) is null)
            return character.Place;
        return At(character.Place.World) is { } world && _catalog is not null && MayGoIn(character, world)
            ? HavenWorld.Arrival with { World = world.World } : OutsideOf(character);
    }

    /// <summary>Somebody is about to go into a world: its client has to make the ground of a haven world before it is there.</summary>
    public Task ComingAsync(WakfuConnection client, Place place) =>
        At(place.World) is { } world && PaperOf(world) is { } paper ? client.SendAsync(new HavenWorldComing(paper)) : Task.CompletedTask;

    /// <summary>The client of somebody has loaded the world it has gone to.</summary>
    public Task ArriveAsync(WakfuConnection client)
    {
        if (Around(client) is not { } world)
            return Task.CompletedTask;
        var clerk = new NpcSheet(ClerkId, Clerk, 1)
        {
            World = world.World, X = HavenWorld.Clerk.X, Y = HavenWorld.Clerk.Y, Altitude = HavenWorld.Clerk.Altitude, Direction = TowardsTheBridge,
        };
        return client.SendAsync(new ActorSpawn([new SpawnedActor(ActorKind.Npc, ClerkId, clerk.ToBytes())]));
    }

    public Task PartAsync(WakfuConnection client) =>
        client.Character is { } character && HavenWorld.GuildOf(character.Place.World) is not null ? client.SendAsync(new ActorDespawn([(ActorKind.Npc, ClerkId)])) : Task.CompletedTask;

    /// <summary>Keeps a haven world to its guild, and puts the others out, or lets everybody in again.</summary>
    private async Task LockAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || guilds.Of(client) is not { } guild || !guild.May(character.Id, GuildRight.ManageHavenWorld))
            return;
        await _turn.WaitAsync();
        try
        {
            if (_worlds.GetValueOrDefault(guild.Id) is not { } world)
                return;
            Keep(world = world with { GuildOnly = !world.GuildOnly });
            await InformAsync(client, guild.Id);
            foreach (WakfuConnection visitor in In(world).Where(each => !MayGoIn(each.Character!, world)))
                await LeaveAsync(visitor);
        }
        finally
        {
            _turn.Release();
        }
    }

    // As time goes by

    /// <summary>What the buildings of a guild do for it; null when it has no haven world.</summary>
    public IReadOnlyList<HavenBoon>? BoonsOf(long guild) => _worlds.GetValueOrDefault(guild) is { } world && _catalog is not null ? [.. BoonsOf(world)] : null;

    private IEnumerable<HavenBoon> BoonsOf(HavenWorld world) => world.Buildings.SelectMany(building => _catalog!.Kind(building.Kind)?.Boons ?? []);

    private async Task LiveAsync()
    {
        using var often = new PeriodicTimer(Look, clock);
        try
        {
            while (await often.WaitForNextTickAsync(_stop.Token))
                try
                {
                    await LookAsync();
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    log($"haven worlds: {e}");
                }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>The guilds that have learnt to have a haven world get theirs, those that are no more lose it, and what had to be built by now is.</summary>
    public async Task LookAsync()
    {
        if (_catalog is null)
            return;
        await _turn.WaitAsync();
        try
        {
            IReadOnlyList<Guild> all = guilds.All;
            foreach (Guild guild in all.Where(guild => !_worlds.ContainsKey(guild.Id)
                && guild.Bonuses.Any(bonus => bonus.Active > 0 && GuildBonus.All.GetValueOrDefault(bonus.Id)?.Kind == GuildBonusKind.HavenWorld)))
            {
                Keep(HavenWorld.New(guild.Id, clock.GetUtcNow()));
                log($"guild {guild.Id} has a haven world");
            }

            foreach (HavenWorld world in _worlds.Values)
                if (all.Any(guild => guild.Id == world.Guild))
                    await FinishAsync(world);
                else
                    await EndAsync(world);
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task EndAsync(HavenWorld world)
    {
        foreach (WakfuConnection client in In(world))
            if (items.IsBusy(client))
                return;                                  // when its fight is over
        foreach (WakfuConnection client in In(world))
            await LeaveAsync(client);
        _worlds.TryRemove(world.Guild, out _);
        store.Delete(world.Guild);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _living;
        _stop.Dispose();
    }
}
