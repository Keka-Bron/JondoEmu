using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>The furniture of the haven bags and the ranches: put, moved, turned and taken away by whoever they belong to.</summary>
public sealed class FurnitureHandler(IWakfuFurniture store, HavenBagHandler bags, RanchHandler ranches, LooksHandler looks, ItemHandler items, Population population, Action<string> log)
{
    /// <summary>What the client lets a room have: effects, and everything else; ours for an island.</summary>
    private const int EffectsInARoom = 1, InARoom = 127, InAnIsland = 300, TeleportersInARanch = 2;

    /// <summary>The two ways that furniture looks.</summary>
    private const byte OneWay = 1, OtherWay = 3;

    private const ElementKind Effects = (ElementKind)79;

    /// <summary>The kinds that are there only to be looked at or worked with, and those that say what they look like.</summary>
    private static readonly HashSet<int> Plain = [28, 29, 33, 43, 79], Looking = [28, 43, 79];

    private readonly Lock _gate = new();
    private IReadOnlyDictionary<int, ElementModel> _models = new Dictionary<int, ElementModel>();
    private IReadOnlyDictionary<int, int> _byItem = new Dictionary<int, int>();

    public void UseClient(string folder)
    {
        _models = ElementModel.All(folder);
        _byItem = ItemUses.FurnitureOf(items.Book?.Items.Values ?? []);
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["FurniturePutRequest"] = (client, body) =>
        {
            var asked = FurniturePutRequest.Read(body);
            return PutAsync(client, asked.Item, asked.X, asked.Y, asked.Turn);
        };
        handlers["RanchFurnishRequest"] = (client, body) =>
        {
            var asked = RanchFurnishRequest.Read(body);
            return PutAsync(client, asked.Item, asked.X, asked.Y, asked.Turn);
        };
        handlers["FurnitureMoveRequest"] = (client, body) => MoveAsync(client, FurnitureMoveRequest.Read(body));
    }

    private ElementModel? ModelOf(int item) => _byItem.TryGetValue(item, out int model) ? _models.GetValueOrDefault(model) : null;

    private static bool IsHome(Place place) => place.Copy < 0;

    private bool IsMine(WakfuConnection client) => bags.IsAtHome(client) || ranches.IsMine(client);

    private IEnumerable<(PlacedFurniture Piece, ElementModel Model)> At(long world, long copy)
    {
        foreach (PlacedFurniture piece in store.Of(world, copy))
            if (ModelOf(piece.Item) is { } model)
                yield return (piece, model);
    }

    private static ElementState StateOf(PlacedFurniture piece, ElementModel model, long copy) => new(piece.Uid, model.State)
    {
        Visible = model.Visible, Usable = model.Usable, Blocks = model.Blocks, Hides = model.Hides, Direction = piece.Turn, Sitter = model.Kind == ElementKind.Stool ? 0 : null,
        Spot = new FurnitureSpot(piece.X, piece.Y, piece.Altitude, piece.Turn, -copy, Plain.Contains((int)model.Kind), Looking.Contains((int)model.Kind)),
    };

    private static ElementsPut Put(IEnumerable<(PlacedFurniture Piece, ElementModel Model)> all, long copy) =>
        new([.. all.Select(each => (StateOf(each.Piece, each.Model, copy), (long)each.Model.Id, each.Piece.X, each.Piece.Y, each.Piece.Altitude))]);

    private static RanchPiece PieceOf(PlacedFurniture piece, ElementModel model) => new(piece.Uid, model.Id, null, piece.Turn, piece.X, piece.Y, piece.Altitude);

    /// <summary>The furniture of a ranch, as its sheet has it.</summary>
    public IReadOnlyList<RanchPiece> InRanch(long world, long copy) => [.. At(world, copy).Select(each => PieceOf(each.Piece, each.Model))];

    /// <summary>The furniture that is in some of the cells of a home.</summary>
    public IEnumerable<IToClient> In(Place around, Func<Place, bool> where)
    {
        if (!IsHome(around) || At(around.World, around.Copy).Where(each => where(around with { X = each.Piece.X, Y = each.Piece.Y })).ToList() is not { Count: > 0 } all)
            return [];
        return [Put(all, around.Copy)];
    }

    /// <summary>The furniture of the home a player is in that it could use.</summary>
    public IEnumerable<WorldElement> Usable(WakfuConnection client) => client.Character is not { Place: var place } || !IsHome(place) ? []
        : At(place.World, place.Copy).Select(each => new WorldElement(each.Piece.Uid, KindOf(each.Model), each.Piece.X, each.Piece.Y, each.Piece.Altitude)
        {
            Parameter = each.Model.Parameter, State = each.Model.State, Visible = each.Model.Visible, Usable = each.Model.Usable, Blocks = each.Model.Blocks, Direction = each.Piece.Turn,
        });

    /// <summary>The tables one can carry work as the others.</summary>
    private static ElementKind KindOf(ElementModel model) => (int)model.Kind == 33 ? ElementKind.CraftTable : model.Kind;

    /// <summary>False for a cell of a home with something in the way; null for all the others.</summary>
    public bool? HasFloor(Place cell) => IsHome(cell) && At(cell.World, cell.Copy).Any(each => each.Model.Blocks && (each.Piece.X, each.Piece.Y) == (cell.X, cell.Y)) ? false : null;

    private Task TellAsync(Place home, params IToClient[] news) => Population.TellAsync(
        [.. population.Everybody().Where(each => each.Character?.Place.IsWith(home) == true).SelectMany(each => news.Select(what => (each, what)))]);

    /// <summary>The floor of a cell where something can be put; null when it cannot.</summary>
    private short? FloorFor(Place cell, ElementModel model, long except)
    {
        short? floor = cell.World == HavenBag.World ? bags.FloorAt(cell) : ranches.FreeFloorAt(cell);
        return floor is null || At(cell.World, cell.Copy).Any(each => each.Piece.Uid != except && (each.Piece.X, each.Piece.Y) == (cell.X, cell.Y))
            || (model.Blocks && population.Everybody().Any(each => each.Character?.Place is { } place && place.IsWith(cell) && (place.X, place.Y) == (cell.X, cell.Y))) ? null : floor;
    }

    /// <summary>Whether there is room for one more of a kind around a cell.</summary>
    private bool HasRoom(Place cell, ElementModel model)
    {
        var all = At(cell.World, cell.Copy).ToList();
        if (cell.World != HavenBag.World)
            return all.Count(each => ranches.IslandAt(cell with { X = each.Piece.X, Y = each.Piece.Y }) == ranches.IslandAt(cell)) < InAnIsland
                && (model.Kind != ElementKind.HavenTeleporter || all.Count(each => each.Model.Kind == ElementKind.HavenTeleporter) < TeleportersInARanch);
        int most = model.Kind == Effects ? EffectsInARoom : InARoom;
        return all.Count(each => each.Model.Kind == model.Kind && HavenBag.RoomAt(each.Piece.X, each.Piece.Y) == HavenBag.RoomAt(cell.X, cell.Y)) < most;
    }

    private static byte TurnOf(int asked) => asked == OtherWay ? OtherWay : OneWay;

    private async Task PutAsync(WakfuConnection client, int item, int x, int y, int turn)
    {
        if (client.Character is not { Place: var here } character || !IsMine(client) || ModelOf(item) is not { } model || !looks.KnowsFurniture(client, item))
            return;
        Place cell = here with { X = x, Y = y };
        PlacedFurniture piece;
        lock (_gate)
        {
            if (FloorFor(cell, model, 0) is not { } floor || !HasRoom(cell, model))
            {
                log($"character {character.Id} cannot put furniture {item} at {x},{y}");
                return;
            }

            piece = new PlacedFurniture(items.FreeUid(store.Of(here.World, here.Copy).Select(each => each.Uid).ToHashSet()), item, x, y, floor, TurnOf(turn));
            store.Save(here.World, here.Copy, [.. store.Of(here.World, here.Copy), piece]);
        }

        await TellAsync(here, [Put([(piece, model)], here.Copy), .. ranches.IslandAt(cell) is { } island ? [new RanchFurnished(here.World, island, PieceOf(piece, model))] : Array.Empty<IToClient>()]);
    }

    private Task MoveAsync(WakfuConnection client, FurnitureMoveRequest asked) =>
        ChangeAsync(client, asked.Uid, piece => piece with { X = asked.X, Y = asked.Y, Turn = TurnOf(asked.Turn) });

    /// <summary>One has another place or looks another way; when it cannot, everybody hears that it is as it was.</summary>
    private async Task ChangeAsync(WakfuConnection client, long uid, Func<PlacedFurniture, PlacedFurniture> how)
    {
        if (client.Character is not { Place: var here } || !IsMine(client))
            return;
        PlacedFurniture piece;
        ElementModel model;
        bool done;
        lock (_gate)
        {
            if (At(here.World, here.Copy).FirstOrDefault(each => each.Piece.Uid == uid) is not { Piece: { } old, Model: { } kind })
                return;
            (piece, model) = (how(old), kind);
            Place cell = here with { X = piece.X, Y = piece.Y };
            short? floor = (piece.X, piece.Y) == (old.X, old.Y) ? old.Altitude : FloorFor(cell, model, uid);
            done = floor is not null;
            piece = done ? piece with { Altitude = floor!.Value } : old;
            if (done)
                store.Save(here.World, here.Copy, [.. store.Of(here.World, here.Copy).Select(each => each.Uid == uid ? piece : each)]);
        }

        IToClient change = new ElementChanges(StateOf(piece, model, here.Copy));
        await TellAsync(here, [change, .. ranches.IslandAt(here with { X = piece.X, Y = piece.Y }) is { } island
            ? [new RanchFurnitureMoved(here.World, island, uid, done ? PieceOf(piece, model) : null)] : Array.Empty<IToClient>()]);
    }

    /// <summary>What the owner of a piece does with it, wherever it stands.</summary>
    /// <returns>False when it is something else.</returns>
    public async Task<bool> UseAsync(WakfuConnection client, long uid, int action)
    {
        const int stepsOn = 5, takes = 23, turns = 29;
        if (action is not (stepsOn or takes or turns) || client.Character is not { Place: var here } || !IsHome(here)
            || At(here.World, here.Copy).FirstOrDefault(each => each.Piece.Uid == uid) is not { Piece: { } piece, Model: { } model })
            return false;
        switch (action)
        {
            case turns:
                await ChangeAsync(client, uid, old => old with { Turn = old.Turn == OneWay ? OtherWay : OneWay });
                return true;
            case takes when IsMine(client):
                lock (_gate)
                    store.Save(here.World, here.Copy, [.. store.Of(here.World, here.Copy).Where(each => each.Uid != uid)]);
                await TellAsync(here, [new ElementsGone([uid]), .. ranches.IslandAt(here with { X = piece.X, Y = piece.Y }) is { } island
                    ? [new RanchFurnitureGone(here.World, island, uid)] : Array.Empty<IToClient>()]);
                return true;
            case stepsOn when model.Kind == ElementKind.HavenTeleporter:
                if (At(here.World, here.Copy).FirstOrDefault(each => each.Piece.Uid != uid && each.Model.Kind == ElementKind.HavenTeleporter) is { Piece: { } other })
                {
                    client.Character = client.Character with { Place = here with { X = other.X, Y = other.Y, Altitude = other.Altitude } };
                    await TellAsync(here, new ActorTeleport(client.Character.Id, other.X, other.Y, other.Altitude));
                }

                return true;
            default:
                return false;
        }
    }
}
