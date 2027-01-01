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

    private const short OpenDoor = 0;

    /// <summary>What a door for the guild has as its parameter; the others are for everybody.</summary>
    private const string ForGuild = "guild";

    /// <summary>The guild of a character, whether it is about or not; 0 is none.</summary>
    public Func<long, long> GuildOf { get; set; } = _ => 0;

    private readonly Lock _gate = new();
    private IReadOnlyDictionary<int, ElementModel> _models = new Dictionary<int, ElementModel>();
    private IReadOnlyDictionary<int, int> _byItem = new Dictionary<int, int>();

    /// <summary>How many books there are places for in each kind of bookcase.</summary>
    private IReadOnlyDictionary<int, int> _shelves = new Dictionary<int, int>();

    public void UseClient(string folder)
    {
        _models = ElementModel.All(folder);
        _byItem = ItemUses.FurnitureOf(items.Book?.Items.Values ?? []);
        _shelves = GameTable.Open(folder, TableId.Bookcase).Rows(row => (Id: row.Int(), Size: (int)row.Byte())).ToDictionary(row => row.Id, row => row.Size);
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
        handlers["FurnitureContentRequest"] = (client, body) => FillAsync(client, FurnitureContentRequest.Read(body));
        handlers["FurnitureMoveRequest"] = (client, body) => MoveAsync(client, FurnitureMoveRequest.Read(body));
    }

    private ElementModel? ModelOf(int item) => _byItem.TryGetValue(item, out int model) ? _models.GetValueOrDefault(model) : null;

    private static bool IsHome(Place place) => place.Copy < 0;

    private bool IsMine(WakfuConnection client) => bags.IsAtHome(client) || ranches.IsMine(client);

    private IEnumerable<(PlacedFurniture Piece, ElementModel Model)> At(long world, long copy)
    {
        foreach (PlacedFurniture piece in store.Of(world, copy))
            if (ModelOf(piece.Item) is { } model)        // through an open door one goes and sees (bDo.dgu)
                yield return (piece, piece.IsOpen && model.Kind == ElementKind.Door ? model with { State = OpenDoor, Blocks = false, Hides = false } : model);
    }

    private int PlacesOf(ElementModel model) => model.Kind == ElementKind.Bookcase && int.TryParse(model.Parameter, out int id) ? _shelves.GetValueOrDefault(id) : 0;

    private ElementContents? ContentsOf(PlacedFurniture piece, ElementModel model) => model.Kind switch
    {
        ElementKind.Dummy => new DummyContents(piece.Shown?.Sheet),
        ElementKind.Bookcase => new BookcaseContents([.. Enumerable.Range(0, PlacesOf(model)).Select(place => piece.Books?.GetValueOrDefault(place)?.Kind ?? 0)]),
        _ => null,
    };

    private ElementState StateOf(PlacedFurniture piece, ElementModel model, long copy) => new(piece.Uid, model.State)
    {
        Contents = ContentsOf(piece, model),
        Visible = model.Visible, Usable = model.Usable, Blocks = model.Blocks, Hides = model.Hides, Direction = piece.Turn, Sitter = model.Kind == ElementKind.Stool ? 0 : null,
        Spot = new FurnitureSpot(piece.X, piece.Y, piece.Altitude, piece.Turn, -copy, Plain.Contains((int)model.Kind), Looking.Contains((int)model.Kind)),
    };

    private ElementsPut Put(IEnumerable<(PlacedFurniture Piece, ElementModel Model)> all, long copy) =>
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

    /// <summary>Somebody opens a door or shuts it, a visitor too; one for the guild (bDr), only those who are in the guild of the owner.</summary>
    private async Task OpenAsync(WakfuConnection client, Place here, PlacedFurniture door, bool open)
    {
        (PlacedFurniture Piece, ElementModel Model) now;
        lock (_gate)
        {
            if (At(here.World, here.Copy).FirstOrDefault(each => each.Piece.Uid == door.Uid) is not { Piece: { } piece, Model: { } model } || piece.IsOpen == open)
                return;
            bool allowed = model.Parameter != ForGuild || IsMine(client) || (client.Guild.Id != 0 && GuildOf(-here.Copy) == client.Guild.Id);
            bool inTheWay = !open && population.Everybody().Any(each => each.Character?.Place is { } place && place.IsWith(here) && (place.X, place.Y) == (piece.X, piece.Y));
            if (!allowed || inTheWay)
            {
                log($"character {client.Character!.Id} cannot {(open ? "open" : "shut")} door {piece.Uid}");
                return;
            }

            store.Save(here.World, here.Copy, [.. store.Of(here.World, here.Copy).Select(each => each.Uid == piece.Uid ? piece with { IsOpen = open } : each)]);
            now = At(here.World, here.Copy).First(each => each.Piece.Uid == piece.Uid);
        }

        await TellAsync(here, new ElementChanges(StateOf(now.Piece, now.Model, here.Copy)));
    }

    /// <summary>What can be put on a dummy, by the types of the items (dbG.equipItem): emblems and costumes, and none that is bound to somebody.</summary>
    private static readonly HashSet<int> Wearable = [646, 647];

    /// <summary>What makes a book of an item.</summary>
    private const int IsBook = 5;

    /// <summary>
    /// The owner puts something on a dummy or in a bookcase, or takes it. It leaves the bags, and comes back to them as it was. Its client
    /// only shows the change once the element says so.
    /// </summary>
    private async Task FillAsync(WakfuConnection client, FurnitureContentRequest asked)
    {
        if (client.Character is not { Place: var here } character || !IsMine(client) || items.IsBusy(client) || client.Belongings is not { } own)
            return;
        OwnedItem? given = asked.Item > 0 && items.With(client, asked.Item)?.Find(asked.Item) is { Bag: > 0 } found ? found : null, back = null;
        Item? kind = given is null ? null : items.Book?.Items.GetValueOrDefault(given.Kind);
        PlacedFurniture? after = null;
        ElementModel? model = null;
        lock (_gate)
        {
            if (At(here.World, here.Copy).FirstOrDefault(each => each.Piece.Uid == asked.Element) is { Piece: { } piece, Model: { } its })
            {
                model = its;
                Dictionary<int, OwnedItem> books = new(piece.Books ?? new Dictionary<int, OwnedItem>());
                bool IsPlace(int place) => place >= 0 && place < PlacesOf(its);
                switch (asked.Kind)
                {
                    case FurnitureContentRequest.What.Dresses when its.Kind == ElementKind.Dummy && (asked.Item <= 0 || (kind is { CanBeTraded: true } && Wearable.Contains(kind.Type))):
                        (back, after) = (piece.Shown, piece with { Shown = given is null ? null : given with { Quantity = 1 } });
                        break;
                    case FurnitureContentRequest.What.PutsBook when IsPlace(asked.Place) && kind?.Properties.Contains(IsBook) == true && !books.ContainsKey(asked.Place):
                        books[asked.Place] = given! with { Quantity = 1 };
                        break;
                    case FurnitureContentRequest.What.TakesBook when books.Remove(asked.Place, out back):
                        break;
                    case FurnitureContentRequest.What.MovesBook when IsPlace(asked.To) && books.Remove(asked.Place, out OwnedItem? moved):
                        if (books.Remove(asked.To, out OwnedItem? other))
                            books[asked.Place] = other;
                        books[asked.To] = moved;
                        break;
                    default:
                        its = null!;
                        break;
                }

                // Nothing is lost: what comes back needs a place before it does.
                if (its is not null && (back is null || own.HasRoom(back, 1)))
                {
                    after ??= piece with { Books = books.Count == 0 ? null : books };
                    store.Save(here.World, here.Copy, [.. store.Of(here.World, here.Copy).Select(each => each.Uid == piece.Uid ? after : each)]);
                }
                else
                    after = null;
            }
        }

        if (after is null || model is null)
        {
            log($"character {character.Id} cannot do {asked.Kind} with furniture {asked.Element}");
            return;
        }

        if (given is not null && asked.Kind is FurnitureContentRequest.What.Dresses or FurnitureContentRequest.What.PutsBook)
            await client.SendAsync(new InventoryChanges(items.With(client, given!.Uid)!.Remove(given.Uid, 1), Announced: false));
        if (back is not null)
            await items.PutAsync(client, back, 1);
        await TellAsync(here, new ElementChanges(StateOf(after, model, here.Copy)));
    }

    /// <summary>What the owner of a piece does with it, wherever it stands.</summary>
    /// <returns>False when it is something else.</returns>
    public async Task<bool> UseAsync(WakfuConnection client, long uid, int action)
    {
        const int stepsOn = 5, opens = 17, closes = 18, takes = 23, turns = 29;
        if (action is not (stepsOn or opens or closes or takes or turns) || client.Character is not { Place: var here } || !IsHome(here)
            || At(here.World, here.Copy).FirstOrDefault(each => each.Piece.Uid == uid) is not { Piece: { } piece, Model: { } model })
            return false;
        switch (action)
        {
            case opens or closes when model.Kind == ElementKind.Door:
                await OpenAsync(client, here, piece, action == opens);
                return true;
            case turns:
                await ChangeAsync(client, uid, old => old with { Turn = old.Turn == OneWay ? OtherWay : OneWay });
                return true;
            case takes when IsMine(client) && !piece.IsEmpty:
                log($"character {client.Character.Id} cannot take furniture {uid} away: there is something on it");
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
                    if (client.Change(was => was.Place.IsWith(here) ? was with { Place = here with { X = other.X, Y = other.Y, Altitude = other.Altitude } } : null) is { } there)
                        await TellAsync(here, new ActorTeleport(there.Id, other.X, other.Y, other.Altitude));
                }

                return true;
            default:
                return false;
        }
    }
}
