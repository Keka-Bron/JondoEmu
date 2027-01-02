using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>Zaaps, dragos, boats and teleporters: where each leads is in the client's own tables, and the player only says which way.</summary>
public sealed partial class Travels(WorldEntry worlds, WalkHandler walks, Scenery scenery, Action<string> log)
{
    /// <summary>How far from something a player can still be using it; the client walks up to it first.</summary>
    private const int Reach = 6;

    private readonly Dictionary<ElementKind, IReadOnlyDictionary<int, Station>> _stations = [];

    private IReadOnlyList<BoatLink> _sailings = [];

    /// <summary>What takes money, and things, from a player: for each of those that it leads.</summary>
    public Items.ItemHandler? Items { get; init; }

    /// <summary>Whether somebody meets a condition of the client's tables.</summary>
    public Func<WakfuConnection, string, bool> Meets { get; set; } = (_, _) => true;

    /// <summary>Told of whoever goes through a teleporter, by its number.</summary>
    public Func<WakfuConnection, long, Task>? UsedAsync { get; set; }
    private IReadOnlyDictionary<int, Teleporter> _teleporters = new Dictionary<int, Teleporter>();

    public void UseClient(string folder)
    {
        _stations[ElementKind.Zaap] = Station.Zaaps(folder).ToDictionary(station => station.Id);
        _stations[ElementKind.Drago] = Station.Dragos(folder).ToDictionary(station => station.Id);
        _stations[ElementKind.Boat] = Station.Boats(folder).ToDictionary(station => station.Id);
        _sailings = [.. BoatLink.All(folder)];
        _teleporters = Teleporter.All(folder);
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["TeleporterUseRequest"] = GoThroughAsync;
        handlers["DungeonDifficultyRequest"] = MakeHarderAsync;
        handlers["TravelRequest"] = TravelAsync;
    }

    /// <summary>Whether somebody is at something that takes it elsewhere when it ends.</summary>
    public Func<WakfuConnection, long, Task<bool>>? StoryExitAsync { get; set; }

    /// <summary>Somebody has come out of a door into another place of the same world.</summary>
    public Func<WakfuConnection, Task> JumpedAsync { get; set; } = _ => Task.CompletedTask;
    public Func<WakfuConnection, Place, bool> HasStoryReturn { get; set; } = (_, _) => false;
    public Func<WakfuConnection, string, bool> MayTakeExit { get; set; } = (_, _) => true;
    public Func<WakfuConnection, bool> IsHeld { get; set; } = _ => false;

    /// <summary>Whether a teleporter can be used by now; those of the dungeons open one after another.</summary>
    public Func<WakfuConnection, WorldElement, bool> IsOpen { get; set; } = (_, _) => true;

    /// <summary>Ours: every zaap and every drago is known from the start. Nobody has to learn of the boats.</summary>
    public Task ArriveAsync(WakfuConnection client) => _stations.Count == 0
        ? Task.CompletedTask
        : client.SendAsync(new KnownTravels(new Dictionary<TravelKind, IReadOnlyList<int>>
        {
            [TravelKind.Zaap] = [.. _stations[ElementKind.Zaap].Keys],
            [TravelKind.Drago] = [.. _stations[ElementKind.Drago].Keys],
        }));

    public static bool CanBeUsed(WorldElement element) => element.Kind switch
    {
        ElementKind.Phoenix or ElementKind.Zaap or ElementKind.Drago or ElementKind.Boat or ElementKind.Teleporter or ElementKind.Activable or ElementKind.CraftTable or ElementKind.MarketBoard or ElementKind.EnchantingTable or ElementKind.AccountChest or ElementKind.GuildCounter or ElementKind.GuildChest or ElementKind.NationBoard
            or ElementKind.ExchangeMachine or ElementKind.BattleEntrance or ElementKind.HavenEntrance or ElementKind.HavenBoard or ElementKind.HavenExit or ElementKind.HavenCollector or ElementKind.ZaapOutOnly or ElementKind.PactBoard or ElementKind.PactAltar or ElementKind.LootChest or ElementKind.StreetLight or ElementKind.Stool
            or ElementKind.RecycleMachine or ElementKind.PictureBoard or ElementKind.GuildLadder or ElementKind.RewardDisplay or ElementKind.ArtisansBook or ElementKind.RiftEntrance or ElementKind.Stele or ElementKind.RanchChest or ElementKind.RanchDoor or ElementKind.RanchZaap or ElementKind.HavenTeleporter => true,
        _ => false,
    };

    internal IEnumerable<(WorldElement Door, TeleporterExit Exit)> Doors(long world)
    {
        if (scenery.Elements is { } elements)
            foreach (var element in elements.Of(world).Values)
                if (element.Kind == ElementKind.Teleporter && int.TryParse(element.Parameter, out int id) && _teleporters.TryGetValue(id, out var teleporter))
                    foreach (var exit in teleporter.Exits)
                        yield return (element, exit);
    }

    /// <summary>Where players come to in a world: what takes them from place to place, and where each teleporter leaves them.</summary>
    public IEnumerable<Place> ArrivalsIn(long world) =>
    [
        .. scenery.Elements?.Of(world).Values.Where(each => each.Kind is ElementKind.Zaap or ElementKind.ZaapOutOnly or ElementKind.Drago or ElementKind.Boat or ElementKind.Teleporter or ElementKind.Phoenix)
            .Select(each => new Place(world, each.X, each.Y, each.Altitude)) ?? [],
        .. _teleporters.Values.SelectMany(each => each.Exits).Where(exit => exit.World == world).Select(exit => new Place(world, exit.X, exit.Y, (short)exit.Altitude)),
    ];

    private async Task GoThroughAsync(WakfuConnection client, WireReader body)
    {
        TeleporterUseRequest request = TeleporterUseRequest.Read(body);
        if (IsHeld(client))
            return;
        if (AtHand(client, request.ElementId) is not { Kind: ElementKind.Teleporter } element
            || !int.TryParse(element.Parameter, out int id) || !_teleporters.TryGetValue(id, out Teleporter? teleporter)
            || teleporter.Exits.FirstOrDefault(exit => exit.Id == request.ExitId) is not { } exit)
        {
            log($"character {client.Character?.Id} cannot go through {request.ElementId} by {request.ExitId}");
            return;
        }

        if (!IsOpen(client, element))
        {
            log($"character {client.Character?.Id} cannot go through {request.ElementId} yet");
            await StaffCommands.SayAsync(client, Texts.RoomNotDone(client.Language));
            return;
        }

        var asked = exit is { Item: > 0, Quantity: > 0 } ? Items?.ForAll(client, exit.Item, exit.Quantity) : [];
        if (asked is null)
        {
            log($"character {client.Character?.Id} has no {exit.Quantity} of item {exit.Item} to go through {request.ElementId}");
            await RefuseAsync(client, id, ItemName(exit.Item, client.Language) is { Length: > 0 } name ? Texts.DoorAsksForItem(client.Language, name) : null);
            return;
        }

        if (StoryExitAsync is { } story && await story(client, element.Id))
            return;

        // A story can intercept the door before the regular exit becomes available.
        if (exit.Criterion.Length > 0 && !MayTakeExit(client, exit.Criterion))
        {
            await RefuseAsync(client, id, WhyNot(client, [exit]));
            return;
        }
        var destination = new Place(exit.World, exit.X, exit.Y, (short)exit.Altitude);
        if (walks.Maps?.Exists(exit.World) == false)
        {
            await StaffCommands.SayAsync(client, Texts.NoWorld(client.Language));
            return;
        }
        if (exit.World != client.Character!.Place.World && !HasWayOut(exit.World) && !HasStoryReturn(client, destination))
        {
            await StaffCommands.SayAsync(client, Texts.NoWayBack(client.Language));
            return;
        }
        if (exit.Kamas > 0 && Items is { } purse && !await purse.PayAsync(client, -exit.Kamas * Math.Max(1, purse.AllOf(client).Count())))
            return;
        if (exit.TakesItem && Items is { } items)
            await items.TakeAsync(client, asked);
        if (UsedAsync is { } used)
            await used(client, element.Id);
        await LandAsync(client, destination, request);
    }

    /// <summary>Whether somebody decides for those it goes with; its client only lets the leader choose.</summary>
    public Func<WakfuConnection, bool> Fighting { get; set; } = _ => false;
    public Func<WakfuConnection, bool> Leads { get; set; } = _ => true;

    /// <summary>Told when a copy of a dungeon is harder or easier than it was.</summary>
    public Func<Place, Task> StasisChanged { get; set; } = _ => Task.CompletedTask;

    /// <summary>A dungeon is as hard for all those of a party that are in it.</summary>
    private async Task MakeHarderAsync(WakfuConnection client, WireReader body)
    {
        if (client is not { Run: { } run, Character: { } character } || !Leads(client))
            return;
        int stasis = DungeonDifficultyRequest.Read(body).Stasis;
        var group = worlds.Copies.PartyOf(client).Where(each => each.Run?.Dungeon.Id == run.Dungeon.Id
            && each.Character?.Place.IsWith(character.Place) == true).ToArray();
        if (group.Any(Fighting) || !DungeonRun.MayChange(group.Select(each => each.Run!), stasis))
            return;
        foreach (var each in group)
            each.ChangeRun(own => own.Dungeon.Id == run.Dungeon.Id ? own.Changed(stasis) : null);
        bool changed = client.Run?.Level != run.Level;
        await Population.TellAsync(group.Where(each => each is { Character: not null, Run: not null }).Select(each => (each, (IToClient)new DungeonDifficulty(each.Character!.Id, each.Run!.Sheet))));
        if (changed)
            await StasisChanged(character.Place);
    }

    private Task TravelAsync(WakfuConnection client, WireReader body)
    {
        TravelRequest request = TravelRequest.Read(body);
        if (AtHand(client, request.FromId) is not { } from || !_stations.TryGetValue(from.Kind == ElementKind.ZaapOutOnly ? ElementKind.Zaap : from.Kind, out var stations)
            || !stations.TryGetValue((int)request.ToId, out Station? to))
        {
            log($"character {client.Character?.Id} cannot travel from {request.FromId} to {request.ToId}");
            return Task.CompletedTask;
        }

        if (!MayTravel(client, from, stations.GetValueOrDefault((int)from.Id), to))
        {
            log($"character {client.Character?.Id} may not travel from {request.FromId} to {request.ToId}");
            return Task.CompletedTask;
        }

        long world = to.World ?? client.Character!.Place.World;
        if (scenery.Elements?.Of(world).GetValueOrDefault(to.Id) is not { } station)
        {
            log($"there is no {from.Kind} {to.Id} in world {world}");
            return Task.CompletedTask;
        }

        return LandAsync(client, new Place(world, to.X, to.Y, station.Altitude));
    }

    /// <summary>
    /// Whether somebody can make a trip, as its client has it (bUa, bUd and bUf): there are only boats between those that a link joins, which
    /// has its conditions; a zaap asks whoever comes to it, and a drago whoever leaves from it, and takes nobody with a pact.
    /// </summary>
    private bool MayTravel(WakfuConnection client, WorldElement from, Station? here, Station to) => from.Kind switch
    {
        ElementKind.Boat => _sailings.Any(link => link.Joins(from.Id, to.Id) && Meets(client, link.Criterion) && Meets(client, link.Shown)),
        ElementKind.Drago => client.Pact == Pact.None && Meets(client, here?.Criterion ?? ""),
        _ => Meets(client, to.Criterion),
    };

    /// <summary>Ours: a few worlds of games and quests only let out by their own rules, so nobody is let in for now.</summary>
    private bool HasWayOut(long world) => scenery.Elements!.Of(world).Values.Any(element => element.Kind is not (ElementKind.Activable or ElementKind.CraftTable or ElementKind.Phoenix) && Scenery.IsShown(element) && CanBeUsed(element));

    /// <summary>Takes somebody by a teleporter that is somewhere else.</summary>
    public Task ThroughAsync(WakfuConnection client, int teleporter) => _teleporters.GetValueOrDefault(teleporter)?.Exits.FirstOrDefault() is { } exit
        ? LandAsync(client, new Place(exit.World, exit.X, exit.Y, (short)exit.Altitude)) : Task.CompletedTask;

    /// <summary>Takes somebody to another place, as a door would.</summary>
    internal Task GoToAsync(WakfuConnection client, Place place) => LandAsync(client, place);

    /// <summary>Whether the account of somebody can play dungeons in the competition yet.</summary>
    public Func<WakfuCharacter, bool> Competes { get; set; } = _ => true;

    /// <summary>The tables are not always exact about the floor, so it is the nearest one to what they say.</summary>
    private async Task LandAsync(WakfuConnection client, Place place, TeleporterUseRequest? into = null)
    {
        if (walks.Maps is { } maps && !maps.CanStand(place))
        {
            if (await Task.Run(() => maps.Nearest(place.World, place.X, place.Y)) is not { } near)
            {
                log($"there is nowhere to stand at {place}");
                return;
            }

            place = near;
        }

        log($"character {client.Character!.Id} travels to {place}");
        Place? from = client.Character?.Place;
        await (into is null ? worlds.TravelAsync(client, place)
            : worlds.TravelAsync(client, place, into.Stasis == 0 ? Stasis.Normal : into.Stasis, into.Competitive && Competes(client.Character!)));
        // Teleporter data has no copy number. Compare the resolved landing with the origin.
        // A jump inside a private instance does not send another PlayerLanguage.
        if (client.Character is { Place: var landed } && from?.IsWith(landed) == true
            && (landed.World, landed.X, landed.Y) == (place.World, place.X, place.Y) && !client.AwaitingWorldLoad)
            await JumpedAsync(client);
    }

    /// <summary>What there is to use around a player besides the things of the map.</summary>
    public Func<WakfuConnection, IEnumerable<WorldElement>> More { get; set; } = _ => [];

    /// <summary>All there is around a player that it could use.</summary>
    public IEnumerable<WorldElement> Near(WakfuConnection client) => client.Character is not { Place: var place } || scenery.Elements is not { } elements ? []
        : elements.Of(place.World).Values.Concat(More(client)).Where(element => Math.Abs(element.X - place.X) <= Reach && Math.Abs(element.Y - place.Y) <= Reach);

    /// <summary>What a player wants to use, if it is there and near.</summary>
    public WorldElement? AtHand(WakfuConnection client, long id) =>
        client.Character is { } character
        && (scenery.Elements?.Of(character.Place.World).GetValueOrDefault(id) ?? More(client).FirstOrDefault(each => each.Id == id)) is { } element
        && scenery.Allows(client, character.Place.World, element.Id)
        && Math.Abs(element.X - character.Place.X) <= Reach && Math.Abs(element.Y - character.Place.Y) <= Reach
            ? element
            : null;
}
