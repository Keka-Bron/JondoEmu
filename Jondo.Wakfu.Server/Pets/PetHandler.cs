using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Pets;

/// <summary>Looking after the pets and the mounts, and riding.</summary>
public sealed class PetHandler(ItemHandler items, LooksHandler looks, Population population, TimeProvider clock, Action<string> log)
{
    private const int GivesLevels = 46, GivesHealth = 47, LongestName = 50;

    /// <summary>Tells everybody what somebody wears and how well it is, after something of that has changed.</summary>
    public Func<WakfuConnection, Task> DressedAsync { get; set; } = _ => Task.CompletedTask;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["PetFeedRequest"] = (client, body) => FeedAsync(client, PetFeedRequest.Read(body));
        handlers["PetNameRequest"] = (client, body) =>
        {
            PetNameRequest asked = PetNameRequest.Read(body);
            return ChangeAsync(client, asked.Pet, (_, pet) => asked.Name.Trim() is { Length: > 0 and <= LongestName } name ? pet with { Name = name } : null);
        };
        handlers["PetDyeRequest"] = (client, body) => DyeAsync(client, PetLookRequest.Read(body));
        handlers["PetDressRequest"] = (client, body) =>
        {
            PetLookRequest asked = PetLookRequest.Read(body);
            return ChangeAsync(client, asked.Pet, (kind, pet) =>
                asked.Item == 0 || looks.Knows(client, kind.IsMount ? CosmeticKind.Mount : CosmeticKind.Pet, asked.Item) ? pet with { Worn = asked.Item } : null);
        };
        handlers["RideRequest"] = (client, _) => RideAsync(client);
        handlers["RideEndRequest"] = (client, _) => GetOffAsync(client);
    }

    /// <summary>The pet and the mount somebody has with it.</summary>
    public static (OwnedItem? Pet, OwnedItem? Mount) Of(WakfuConnection client) => Of(client.Builds);

    public static (OwnedItem? Pet, OwnedItem? Mount) Of(Builds.CharacterBuilds? builds)
    {
        OwnedItem? At(WornAt place) => builds?.Worn.Where(each => each.Position == (int)place && each.Item.Pet is not null).Select(each => each.Item).FirstOrDefault();
        return (At(WornAt.Pet), At(WornAt.Mount));
    }

    /// <summary>What time has done to those that came in with their master.</summary>
    public Task ArriveAsync(WakfuConnection client) => EachAsync(client, (kind, pet) => PetCare.Later(kind, pet, clock.GetUtcNow()), hungry: true);

    /// <summary>Its master has fallen in a fight, and they suffer it.</summary>
    public Task FellAsync(WakfuConnection client) => EachAsync(client, (kind, pet) => PetCare.IsFit(pet) ? PetCare.Harm(kind, pet, PetHarm.MasterFell) : pet, hungry: false);

    /// <summary>The player and those around see what it goes with now; nobody rides what it does not have on.</summary>
    public async Task ShowAsync(WakfuConnection client)
    {
        if (client.Character is not { } character)
            return;
        (OwnedItem? pet, OwnedItem? mount) = Of(client);
        if (client.Rides && (mount is null || !PetCare.IsFit(mount.Pet!)))
            await GetOffAsync(client);
        var seen = new PetsSeen(character.Id, pet?.Pet, mount?.Pet);
        await client.SendAsync(seen);
        await population.TellAroundAsync(client, seen);
    }

    public async Task GetOffAsync(WakfuConnection client)
    {
        if (!client.Rides || client.Character is not { } character)
            return;
        client.Rides = false;
        await client.SendAsync(new RideEnds(character.Id));
        await population.TellAroundAsync(client, new RideEnds(character.Id));
    }

    private async Task RideAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || client.Rides)
            return;
        RideResult result = Of(client).Mount is not { Pet: { } mount } ? RideResult.Failed : mount.Health <= 0 ? RideResult.MountDead
            : !PetCare.IsFit(mount) ? RideResult.MountAsleep : items.IsBusy(client) ? RideResult.Busy : RideResult.Fine;
        var news = new RideBegins(character.Id, result);
        client.Rides = result == RideResult.Fine;
        await client.SendAsync(news);
        if (client.Rides)
            await population.TellAroundAsync(client, news);
    }

    private async Task EachAsync(WakfuConnection client, Func<PetKind, PetSheet, PetSheet> how, bool hungry)
    {
        (OwnedItem? pet, OwnedItem? mount) = Of(client);
        foreach (OwnedItem each in new[] { pet, mount }.OfType<OwnedItem>())
            await ChangeAsync(client, each.Uid, how, hungry);
    }

    private async Task FeedAsync(WakfuConnection client, PetFeedRequest asked)
    {
        if (items.IsBusy(client) || client.Belongings is not { } belongings || belongings.Find(asked.Food) is not { Bag: > 0 } food || food.Uid == asked.Pet
            || belongings.KindOf(food) is not { } kind || asked.Quantity <= 0 || asked.Quantity > food.Quantity)
            return;
        int Gives(int use) => kind.Actions.FirstOrDefault(action => action.Kind == use) is { Values: [var value, ..] } && int.TryParse(value, out int number) ? number : 0;
        int taken = 0;
        await ChangeAsync(client, asked.Pet, (its, pet) =>
        {
            if (PetCare.Give(its, pet, kind.Id, asked.Quantity, Gives(GivesLevels), Gives(GivesHealth), clock.GetUtcNow()) is not { } fed)
                return null;
            taken = fed.Taken;
            return fed.Pet;
        });
        if (taken > 0)
            await client.SendAsync(new InventoryChanges(belongings.Remove(food.Uid, taken), Announced: false));
        else
            log($"character {belongings.Owner}: its pet does not want item {kind.Id}");
    }

    private async Task DyeAsync(WakfuConnection client, PetLookRequest asked)
    {
        // A dye is used up, but for the one it was born with.
        bool Has(PetKind kind) => kind.Dyes.Count > 0 && (asked.Item == 0 || asked.Item == kind.Dyes[0] || (kind.Dyes.Contains(asked.Item) && client.Belongings?.Count(asked.Item) > 0));
        int spent = 0;
        await ChangeAsync(client, asked.Pet, (kind, pet) =>
        {
            int dye = asked.Item == 0 && kind.Dyes.Count > 0 ? kind.Dyes[0] : asked.Item;
            if (!Has(kind) || pet.Dye == dye)
                return null;
            spent = dye == kind.Dyes[0] ? 0 : dye;
            return pet with { Dye = dye };
        });
        if (spent != 0)
            await items.TakeAsync(client, spent, 1);
    }

    private async Task ChangeAsync(WakfuConnection client, long uid, Func<PetKind, PetSheet, PetSheet?> how, bool hungry = false)
    {
        if (client.Character is not { } character || client.Belongings is not { } belongings || belongings.Find(uid) is not { Pet: { } before } item
            || items.Book?.Pets.GetValueOrDefault(item.Kind) is not { } kind || how(kind, before) is not { } now || now == before)
            return;
        belongings.Change(uid, each => each with { Pet = now });
        await client.SendAsync(new PetChanged(character.Id, uid, before, now, hungry && now.LastHungry != before.LastHungry && now.AsleepWith == 0));
        (OwnedItem? pet, OwnedItem? mount) = Of(client);
        if (pet?.Uid != uid && mount?.Uid != uid)
            return;
        await ShowAsync(client);
        if (kind.LevelOf(before) != kind.LevelOf(now) || PetCare.IsFit(before) != PetCare.IsFit(now))
            await DressedAsync(client);
    }
}
