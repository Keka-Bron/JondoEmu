using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>The haven bags: going in, coming out, and the gems that open their rooms.</summary>
public sealed class HavenBagHandler(IWakfuHavenBags store, WorldEntry worlds, ItemHandler items, Population population, Action<string> log)
{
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
            : [.. store.Of(-place.Copy).Growing.Select(each => fields.Restore(each.Kind, place with { X = each.X, Y = each.Y, Altitude = 0 }, each.Step, each.GrowsAt, each.Planted)).OfType<GrowingResource>()];
        fields.Changed = (place, all) =>
        {
            if (IsBag(place))
                lock (_gate)
                    store.Save(store.Of(-place.Copy) with { Growing = [.. all.Select(each => new RanchGrowth(each.Kind.Id, each.Step, each.Place.X, each.Place.Y, each.GrowsAt, each.Planted))] });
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
        handlers["VisitHavenBagRequest"] = (client, body) => EnterAsync(client, body.Long());
        handlers["LeaveHavenBagRequest"] = (client, _) => LeaveAsync(client);
        handlers["HavenBagKickRequest"] = (client, body) =>
        {
            long guest = body.Long();
            return IsAtHome(client) && guest != client.Character!.Id && population.Everybody().FirstOrDefault(each => each.Character?.Id == guest) is { } visitor
                && visitor.Character!.Place.IsWith(client.Character.Place) ? LeaveAsync(visitor) : Task.CompletedTask;
        };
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
        new(owner.AccountId, owner.Id, owner.Name, bag.Rooms) { Guild = guild, Locked = bag.Locked, Stays = bag.Stays, Look = bag.Look, Tune = bag.Tune };

    /// <summary>The bag somebody is in; null when it is in none.</summary>
    private HavenBag? Around(WakfuConnection client) =>
        client.Character?.Place is { World: HavenBag.World, Copy: < 0 and var copy } ? store.Of(-copy) : null;

    /// <summary>Whether a cell of a bag has floor, which the client's own map does not say.</summary>
    public bool? HasFloor(WakfuConnection client, Place cell) =>
        cell.World == HavenBag.World && HavenBag.RoomAt(cell.X, cell.Y) is not null ? cell.Altitude == 0 && Around(client)?.HasFloor(cell.X, cell.Y) == true : null;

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
        WakfuConnection? host = own ? client : population.Everybody().FirstOrDefault(each => each.Character?.Id == owner);
        if (items.IsBusy(client) || IsAway(client) || client.Run is not null || character.Place.World == HavenBag.World || host?.Character is not { } master
            || (store.Of(master.Id) is var bag && !own && (bag.Locked || host.Character.Place is not { World: HavenBag.World } there || there.Copy != HavenBag.CopyOf(master.Id))))
        {
            await client.SendAsync(new HavenBagRefused(own));
            return;
        }

        lock (_gate)
            store.Save(store.Of(character.Id) with { Outside = character.Place with { Copy = 0 } });
        await client.SendAsync(new HavenBagEntered(bag.Stays, own ? null : SheetOf(bag, master, host.Guild.Id)));
        await worlds.TravelAsync(client, bag.Inside);
        log($"character {character.Id} goes into the haven bag of {master.Id}");
    }

    /// <summary>Somebody goes out; whoever was in the bag with its owner goes too.</summary>
    private async Task LeaveAsync(WakfuConnection client)
    {
        if (Around(client) is not { } bag || client.Character is not { } character)
            return;
        List<WakfuConnection> going = bag.Owner == character.Id
            ? [.. population.Everybody().Where(each => each.Character?.Place is { World: HavenBag.World } place && place.Copy == HavenBag.CopyOf(bag.Owner))] : [client];
        foreach (WakfuConnection each in going)
        {
            Place outside = store.Of(each.Character!.Id).Outside ?? new WakfuSettings().Start;
            await each.SendAsync(new HavenBagLeft());
            await worlds.TravelAsync(each, outside);
        }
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
    }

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

    /// <summary>A gem opens a closed room, or goes with another like it.</summary>
    private async Task PutAsync(WakfuConnection client, long uid, int place)
    {
        if (!IsAtHome(client) || place >= HavenBag.RoomCount || items.With(client, uid) is not { } belongings || belongings.Find(uid) is not { Bag: > 0, Quantity: 1 } gem || !HavenBag.IsGem(gem.Kind))
            return;
        await ChangeAsync(client, bag =>
        {
            HavenRoom room = bag.Rooms[place];
            room = room.Gem == 0 ? new HavenRoom(gem.Kind, uid)
                : room.Second == 0 && room.Gem == gem.Kind ? room with { Second = gem.Kind, SecondUid = uid } : room;
            if (room == bag.Rooms[place])
                return null;
            belongings.Remove(uid);
            return bag.With(place, room);
        }, new HavenGemPut(uid, place));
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
