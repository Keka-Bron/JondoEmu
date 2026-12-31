using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>The haven bags: going in, coming out, and the gems that open their rooms.</summary>
public sealed class HavenBagHandler(IWakfuHavenBags store, WorldEntry worlds, ItemHandler items, Population population, Scenery scenery, Action<string> log)
{
    /// <summary>What the client makes a bag in the street with; it gives it its look by itself. And the first of our numbers for them.</summary>
    private const long StreetModel = 3700, FirstInStreet = 1L << 40;

    /// <summary>The two ways that what locks a bag is.</summary>
    private const short Shut = 0, Open = 1;

    /// <summary>A bag that is out. When it goes the client folds it to 1, and it is there until that has been seen: one already in 1 never goes (cHT).</summary>
    private const short Out = 2;

    /// <summary>How near one has to be to go into a bag; ours, for the client walks up to it.</summary>
    private const int Reach = 2;

    /// <summary>A bag that is where its owner went into it.</summary>
    private sealed record StreetBag(Place At, WakfuCharacter Owner, long Guild)
    {
        public long Id => FirstInStreet + Owner.Id;
    }

    /// <summary>The bags in the street, by their owners.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, StreetBag> _street = new();

    /// <summary>Whether the account of a player may use a look.</summary>
    public Func<WakfuConnection, int, bool> KnowsLook { get; set; } = (_, _) => false;

    /// <summary>Whether somebody is where a haven bag cannot be opened.</summary>
    public Func<WakfuConnection, bool> IsAway { get; set; } = _ => false;

    /// <summary>What the orchestrion can play.</summary>
    public Tunes Tunes { get; set; } = new();

    private readonly Lock _gate = new();
    private ResourceFields? _fields;

    /// <summary>The gardens of the bags are kept with them; the rest is as it was.</summary>
    public void UseFields(ResourceFields fields)
    {
        _fields = fields;
        var (kept, changed) = (fields.Kept, fields.Changed);
        fields.OwnSoil = cell => IsBag(cell) ? store.Of(-cell.Copy).SoilAt(cell.X, cell.Y) : null;
        fields.Kept = place => !IsBag(place) ? kept(place)
            : [.. store.Of(-place.Copy).Growing.Select(each => fields.Restore(each.Kind, place with { X = each.X, Y = each.Y, Altitude = 0 }, each.Step, each.GrowsAt, each.Planted, each.Rolled)).OfType<GrowingResource>()];
        fields.Changed = (place, all) =>
        {
            if (IsBag(place))
                lock (_gate)
                    store.Save(store.Of(-place.Copy) with { Growing = [.. all.Select(each => new RanchGrowth(each.Kind.Id, each.Step, each.Place.X, each.Place.Y, each.GrowsAt, each.Planted, each.Rolled))] });
            else
                changed(place, all);
        };
    }

    private static bool IsBag(Place place) => place is { World: HavenBag.World, Copy: < 0 };

    /// <summary>Whether somebody may plant and gather where it is: in a haven bag, only who it belongs to.</summary>
    public bool MayGarden(WakfuConnection client) => client.Character?.Place is not { } place || !IsBag(place) || IsAtHome(client);

    /// <summary>What there was in the garden of a gem goes with it; its client has asked whether to go on.</summary>
    private Task UprootAsync(WakfuConnection client, params int[] rooms) => _fields is not { } fields || client.Character is not { Place: var here } ? Task.CompletedTask
        : fields.ClearAsync(fields.In(here).Where(each => HavenBag.RoomAt(each.Place.X, each.Place.Y) is { } room && rooms.Contains(room)));

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["EnterHavenBagRequest"] = (client, body) => EnterAsync(client, body.Long());
        // The client says this one to put somebody out as well (cXJ), and goes into the bags of others with the one above.
        handlers["VisitHavenBagRequest"] = (client, body) => IsAtHome(client) ? KickAsync(client, body.Long()) : EnterAsync(client, body.Long());
        handlers["LeaveHavenBagRequest"] = (client, _) => LeaveAsync(client);
        handlers["HavenBagKickRequest"] = (client, body) => KickAsync(client, body.Long());
        handlers["HavenBagLockRequest"] = (client, body) => LockAsync(client, body.Bool());
        handlers["HavenRightsRequest"] = (client, body) => AllowAsync(client, HavenRightsRequest.Read(body).Rights);
        handlers["HavenBagStaysRequest"] = (client, body) =>
        {
            bool stays = body.Bool();
            return ChangeAsync(client, bag => bag with { Stays = stays }, null);
        };
        handlers["HavenBagLookRequest"] = (client, body) => DressAsync(client, body.Int());
        handlers["HavenBagTuneRequest"] = (client, body) => PlayAsync(client, new HavenTune(body.Short(), body.Long()));
        handlers["HavenGemPutRequest"] = (client, body) => PutAsync(client, body.Long(), body.Byte());
        handlers["HavenGemTakeRequest"] = (client, body) => TakeAsync(client, HavenGemTakeRequest.Read(body));
        handlers["HavenGemSwapRequest"] = (client, body) => SwapAsync(client, HavenGemSwapRequest.Read(body));
    }

    public static HavenBagSheet SheetOf(HavenBag bag, WakfuCharacter owner, long guild) =>
        new(owner.AccountId, owner.Id, owner.Name, bag.Rooms) { Guild = guild, Locked = bag.Locked, Rights = bag.Rights ?? HavenRights.Open, Stays = bag.Stays, Look = bag.Look, Tune = bag.Tune };

    /// <summary>The bag somebody is in; null when it is in none.</summary>
    private HavenBag? Around(WakfuConnection client) =>
        client.Character?.Place is { World: HavenBag.World, Copy: < 0 and var copy } ? store.Of(-copy) : null;

    /// <summary>Whether a cell of a bag has floor, which the client's own map does not say.</summary>
    public bool? HasFloor(WakfuConnection client, Place cell) =>
        cell.World != HavenBag.World || HavenBag.RoomAt(cell.X, cell.Y) is null ? null
        : cell.Altitude == 0 && Around(client) is { } bag && bag.HasFloor(cell.X, cell.Y) && (IsAtHome(client) || bag.Lets(client.Character!.Id, IsOfItsGuild(client, bag), cell.X, cell.Y));

    /// <summary>The guild of a character, whether it is about or not; 0 is none.</summary>
    public Func<long, long> GuildOf { get; set; } = _ => 0;

    private bool IsOfItsGuild(WakfuConnection client, HavenBag bag) => client.Guild.Id != 0 && client.Guild.Id == GuildOf(bag.Owner);

    /// <summary>The owner of a bag says in which rooms the others may be, and those who are in it hear of it.</summary>
    private async Task AllowAsync(WakfuConnection client, HavenRights rights)
    {
        const int most = 25;                             // as its window says
        if (!IsAtHome(client) || rights.People.Count > most || !await ChangeAsync(client, bag => bag with { Rights = rights }, null))
            return;
        HavenBag bag = store.Of(client.Character!.Id);
        await Population.TellAsync(population.Everybody().Where(each => each != client && each.Character?.Place.IsWith(bag.Inside) == true)
            .Select(each => (each, (IToClient)new HavenRightsNow(bag.Owner, rights, bag.Locked))));
    }

    /// <summary>The floor of a cell of the rooms of a bag; null when they have none there.</summary>
    public short? FloorAt(Place cell) => store.Of(-cell.Copy) is var bag && bag.HasFloor(cell.X, cell.Y) && !bag.Growing.Any(each => (each.X, each.Y) == (cell.X, cell.Y)) ? (short)0 : null;

    /// <summary>Where a character that was in a bag comes back to the game.</summary>
    public Place Back(WakfuCharacter character) =>
        character.Place.World == HavenBag.World && store.Of(character.Id).Outside is { } outside ? outside : character.Place;

    private async Task EnterAsync(WakfuConnection client, long owner)
    {
        if (client.Character is not { } character)
            return;
        bool own = owner == 0 || owner == character.Id;
        HavenBag bag = store.Of(own ? character.Id : owner);
        StreetBag? street = own ? new StreetBag(character.Place, character, client.Guild.Id) : _street.GetValueOrDefault(owner);
        if (items.IsBusy(client) || IsAway(client) || client.Run is not null || character.Place.World == HavenBag.World || street is null || (!own && (bag.Locked || !IsBeside(character.Place, street.At))))
        {
            await client.SendAsync(new HavenBagRefused(own));
            return;
        }

        lock (_gate)
            store.Save(store.Of(character.Id) with { Outside = character.Place with { Copy = 0 } });
        await client.SendAsync(new HavenBagEntered(bag.Stays, own ? null : SheetOf(bag, street.Owner, street.Guild)));
        if (own)
        {
            // Before its owner goes: the client has it go into the bag by itself.
            _street[character.Id] = street;
            await scenery.TellAroundAsync(street.At, Put(street));
        }

        await worlds.TravelAsync(client, bag.Inside);
        log($"character {character.Id} goes into the haven bag of {street.Owner.Id}");
    }

    private static bool IsBeside(Place one, Place other) => one.IsWith(other) && Math.Max(Math.Abs(one.X - other.X), Math.Abs(one.Y - other.Y)) <= Reach;

    private ElementState StateOf(StreetBag street) => new(street.Id, Out)
    {
        Bag = new HavenBagSpot(street.Id, street.At.X, street.At.Y, street.At.Altitude, SheetOf(store.Of(street.Owner.Id), street.Owner, street.Guild)),
    };

    private ElementsPut Put(params IReadOnlyList<StreetBag> all) => new([.. all.Select(each => (StateOf(each), StreetModel, each.At.X, each.At.Y, each.At.Altitude))]);

    /// <summary>The bags that are in some of the cells of the streets.</summary>
    public IEnumerable<IToClient> In(Place around, Func<Place, bool> where) =>
        _street.Values.Where(each => each.At.IsWith(around) && where(each.At)).ToList() is { Count: > 0 } all ? [Put(all)] : [];

    /// <summary>The bag of somebody is not in the street any more, and nobody is in it.</summary>
    private async Task PutAwayAsync(long owner)
    {
        if (!_street.TryRemove(owner, out StreetBag? gone))
            return;
        await scenery.TellAroundAsync(gone.At, new ElementsGone([gone.Id]));
        foreach (WakfuConnection guest in population.Everybody().Where(each => each.Character is { } inside && inside.Id != owner && Around(each)?.Owner == owner))
            await LeaveAsync(guest);
    }

    /// <summary>Somebody goes out of the world it is in, by its own foot or by whatever takes it elsewhere: its bag goes with it.</summary>
    public Task PartAsync(WakfuConnection client) => IsAtHome(client) ? PutAwayAsync(client.Character!.Id) : Task.CompletedTask;

    /// <summary>Somebody leaves the game: its bag stays only if it has said so.</summary>
    public Task QuitAsync(WakfuConnection client) => Around(client) is { Stays: false } ? PartAsync(client) : Task.CompletedTask;

    /// <summary>Somebody has come into a world: out of its bag when it had left that open, or into it, where the client takes what locks it for shut.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Character is not { } character)
            return;
        if (!IsAtHome(client))
            await PutAwayAsync(character.Id);
        if (Around(client) is { } bag && LockOf(bag) is { } state)
            await client.SendAsync(state);
    }

    private ElementChanges? LockOf(HavenBag bag) => scenery.Elements?.Of(HavenBag.World).Values.FirstOrDefault(each => each.Kind == ElementKind.HavenLock) is { } element
        ? new ElementChanges(Scenery.AsMade(element) with { State = bag.Locked ? Shut : Open, Usable = true }) : null;

    /// <summary>The owner of a bag shuts it to everybody else, or opens it; whoever is in it stays.</summary>
    private async Task LockAsync(WakfuConnection client, bool locks)
    {
        if (!IsAtHome(client) || !await ChangeAsync(client, bag => bag with { Locked = locks }, null))
            return;
        HavenBag bag = store.Of(client.Character!.Id);
        if (LockOf(bag) is { } state)
            await Population.TellAsync(population.Everybody().Where(each => each.Character?.Place.IsWith(bag.Inside) == true).Select(each => (each, (IToClient)state)));
        await ShowAsync(bag.Owner);
    }

    /// <summary>The bag of somebody looks another way, for whoever has it around.</summary>
    private Task ShowAsync(long owner) =>
        _street.TryGetValue(owner, out StreetBag? street) ? scenery.TellAroundAsync(street.At, new ElementChanges(StateOf(street))) : Task.CompletedTask;

    private Task KickAsync(WakfuConnection client, long guest) =>
        IsAtHome(client) && guest != client.Character!.Id && population.Everybody().FirstOrDefault(each => each.Character?.Id == guest) is { } visitor
            && visitor.Character!.Place.IsWith(client.Character.Place) ? LeaveAsync(visitor) : Task.CompletedTask;

    /// <summary>Somebody goes out; whoever was in the bag with its owner goes too.</summary>
    private async Task LeaveAsync(WakfuConnection client)
    {
        if (Around(client) is null || client.Character is not { } character)
            return;
        await client.SendAsync(new HavenBagLeft());
        await worlds.TravelAsync(client, store.Of(character.Id).Outside ?? new WakfuSettings().Start);
    }

    private async Task<bool> ChangeAsync(WakfuConnection client, Func<HavenBag, HavenBag?> how, IToClient? news)
    {
        if (client.Character is not { } character)
            return false;
        lock (_gate)
        {
            if (how(store.Of(character.Id)) is not { } changed)
                return false;
            store.Save(changed);
        }

        if (news is not null)
            await client.SendAsync(news);
        return true;
    }

    /// <summary>Whether somebody is in its own bag.</summary>
    public bool IsAtHome(WakfuConnection client) => client.Character is { } character && Around(client)?.Owner == character.Id;

    /// <summary>Somebody gives its bag another look, for whoever is in it.</summary>
    private async Task DressAsync(WakfuConnection client, int look)
    {
        if (client.Character is not { } character || (look != 0 && !KnowsLook(client, look)) || !await ChangeAsync(client, bag => bag with { Look = look }, null))
            return;
        HavenBag bag = store.Of(character.Id);
        await Population.TellAsync(population.Everybody().Where(each => each == client || each.Character?.Place.IsWith(bag.Inside) == true)
            .Select(each => (each, (IToClient)new HavenBagNow(SheetOf(bag, character, client.Guild.Id)))));
        await ShowAsync(character.Id);
    }

    /// <summary>
    /// The song of a bag, for whoever has come into it. The client forgets it as it clears the world it leaves (aHC.bH) and plays it only when it
    /// is told of it (brn.dFx), and its own music of the place starts after the bag has been entered: that is why this goes last.
    /// </summary>
    internal Task RestoreTuneAsync(WakfuConnection client) =>
        Around(client)?.Tune is { } tune && Tunes.Has(tune.List, tune.Id)
            ? client.SendAsync(new HavenBagTune(tune)) : Task.CompletedTask;

    /// <summary>The owner of a bag has its orchestrion play something, or nothing of its own (-1), for whoever is in it.</summary>
    private async Task PlayAsync(WakfuConnection client, HavenTune asked)
    {
        HavenTune? tune = asked is { List: < 0 } ? null : asked;
        if (!IsAtHome(client) || (tune is not null && !Tunes.Has(tune.List, tune.Id)) || !await ChangeAsync(client, bag => bag with { Tune = tune }, null))
            return;
        Place here = client.Character!.Place;
        await Population.TellAsync(population.Everybody().Where(each => each == client || each.Character?.Place.IsWith(here) == true)
            .Select(each => (each, (IToClient)new HavenBagTune(tune))));
    }

    /// <summary>
    /// A gem opens a closed room, goes with another like it, or takes the place of one of another kind: also of the first, which cannot be
    /// taken out but can be changed (fzH.b). Its client only hears of the new one, and the old one comes to where that was in the bags.
    /// </summary>
    private async Task PutAsync(WakfuConnection client, long uid, int place)
    {
        if (!IsAtHome(client) || place >= HavenBag.RoomCount || items.With(client, uid) is not { } belongings || belongings.Find(uid) is not { Bag: > 0, Quantity: 1 } gem || !HavenBag.IsGem(gem.Kind))
            return;
        ItemChange? back = null;
        bool put = await ChangeAsync(client, bag =>
        {
            HavenRoom room = bag.Rooms[place];
            if (room.Second != 0)
                return null;
            belongings.Remove(uid);
            if (room.Gem != 0 && room.Gem != gem.Kind)
                back = belongings.PutAt(new OwnedItem(room.GemUid != 0 ? room.GemUid : belongings.NextUid(), belongings.Owner, room.Gem), gem.Bag, gem.Place);
            return bag.With(place, room.Gem == gem.Kind ? room with { Second = gem.Kind, SecondUid = uid } : room with { Gem = gem.Kind, GemUid = uid });
        }, new HavenGemPut(uid, place));
        if (!put || back is null)
            return;
        await client.SendAsync(new InventoryChanges([back], Announced: false));
        await UprootAsync(client, place);
    }

    private async Task TakeAsync(WakfuConnection client, HavenGemTakeRequest asked)
    {
        if (!IsAtHome(client) || asked.Room >= HavenBag.RoomCount || client.Belongings is not { } belongings)
            return;
        bool taken = await ChangeAsync(client, bag =>
        {
            HavenRoom room = bag.Rooms[asked.Room];
            (int gem, long uid) = asked.First ? (room.Gem, room.GemUid) : (room.Second, room.SecondUid);
            if (gem == 0 || (asked.First && (room.Locked || room.Second != 0 || IsSomebodyIn(bag.Owner, asked.Room)))
                || belongings.PutAt(new OwnedItem(uid, belongings.Owner, gem), asked.Bag, asked.Place) is not ItemPut)
                return null;
            return bag.With(asked.Room, asked.First ? HavenRoom.Closed : room with { Second = 0, SecondUid = 0 });
        }, new HavenGemTaken(asked.Bag, asked.Place, asked.Room, asked.First));
        if (taken && asked.First)
            await UprootAsync(client, asked.Room);
    }

    private bool IsSomebodyIn(long owner, int room) =>
        population.Everybody().Any(each => each.Character?.Place is { World: HavenBag.World } place && place.Copy == HavenBag.CopyOf(owner) && HavenBag.RoomAt(place.X, place.Y) == room);

    private async Task SwapAsync(WakfuConnection client, HavenGemSwapRequest asked)
    {
        if (!IsAtHome(client) || asked.Room >= HavenBag.RoomCount || asked.Other >= HavenBag.RoomCount || asked.Room == asked.Other || !asked.First || !asked.OtherFirst)
            return;
        bool swapped = await ChangeAsync(client, bag =>
        {
            (HavenRoom one, HavenRoom other) = (bag.Rooms[asked.Room], bag.Rooms[asked.Other]);
            return one.Locked || other.Locked || one.Gem == 0 || IsSomebodyIn(bag.Owner, asked.Room) || IsSomebodyIn(bag.Owner, asked.Other)
                ? null : bag.With(asked.Room, other).With(asked.Other, one);
        }, new HavenGemsSwapped(asked.First, asked.OtherFirst, asked.Room, asked.Other));
        if (swapped)
            await UprootAsync(client, asked.Room, asked.Other);
    }
}
