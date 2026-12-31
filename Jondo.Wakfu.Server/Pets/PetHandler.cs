using Jondo.Unity.Core;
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
            return ChangeAsync(client, asked.Pet, (_, pet) => asked.Name.Trim() is { Length: > 0 and <= LongestName } name && NameLetters.IsOneAlphabet(name) ? pet with { Name = name } : null);
        };
        handlers["PetDyeRequest"] = (client, body) => DyeAsync(client, PetLookRequest.Read(body));
        handlers["PetDressRequest"] = (client, body) =>
        {
            PetLookRequest asked = PetLookRequest.Read(body);
            return ChangeAsync(client, asked.Pet, (kind, pet) =>
                asked.Item == 0 || looks.Knows(client, kind.IsMount ? CosmeticKind.Mount : CosmeticKind.Pet, asked.Item) ? pet with { Worn = asked.Item } : null);
        };
        handlers["RideRequest"] = async (client, _) =>
        {
            await RideAsync(client);
            client.LikesToRide |= client.Rides;
        };
        handlers["RideEndRequest"] = (client, _) =>
        {
            client.LikesToRide = false;
            return GetOffAsync(client);
        };
    }

    // Apply the active cosmetic preset to the wire image only, never to the pet saved in inventory.
    internal static CharacterSheet WithPets(CharacterSheet sheet, Builds.CharacterBuilds? builds)
    {
        var visible = Visible(builds, sheet.Worn);
        return sheet with { Pet = visible.Pet, Mount = visible.Mount };
    }

    public static (PetSheet? Pet, PetSheet? Mount) Visible(Builds.CharacterBuilds? builds, IReadOnlyList<WornPiece>? worn = null)
    {
        var (pet, mount) = Of(builds);
        if (pet is null && mount is null) return default;
        var pieces = worn ?? builds?.Seen;
        PetSheet? Dress(OwnedItem? item, WornAt slot) =>
            item?.Pet is { } sheet && pieces?.FirstOrDefault(p => p.Position == (int)slot).Look is > 0 and var look
                ? sheet with { Worn = look } : item?.Pet;
        return (Dress(pet, WornAt.Pet), Dress(mount, WornAt.Mount));
    }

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
        var visible = Visible(client.Builds);
        var seen = new PetsSeen(character.Id, visible.Pet, visible.Mount);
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

    /// <summary>Whoever had to get off, for a fight or to become another of its characters, rides again when it has a mount that can.</summary>
    public Task RideAgainAsync(WakfuConnection client) =>
        client is { LikesToRide: true, Rides: false } && Of(client).Mount is { Pet: { } mount } && PetCare.IsFit(mount) && !items.IsBusy(client) ? RideAsync(client) : Task.CompletedTask;

    private async Task RideAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || client.Rides)
            return;
        await ArriveAsync(client);
        if (client.Character?.Id != character.Id)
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
        if (items.IsBusy(client) || items.With(client, asked.Food) is not { } belongings || belongings.Find(asked.Food) is not { Bag: > 0 } food || food.Uid == asked.Pet
            || belongings.KindOf(food) is not { } kind || asked.Quantity <= 0 || asked.Quantity > food.Quantity)
            return;
        int Gives(int use) => kind.Actions.FirstOrDefault(action => action.Kind == use) is { Values: [var value, ..] } && int.TryParse(value, out int number) ? number : 0;
        if (items.With(client, asked.Pet)?.Find(asked.Pet)?.Pet is null)
            return;
        await ChangeAsync(client, asked.Pet, (its, pet) => PetCare.Later(its, pet, clock.GetUtcNow()), hungry: true);
        if (items.With(client, food.Uid) is not { } still || still.Owner != belongings.Owner || still.Find(food.Uid) != food)
            return;
        int taken = 0;
        await ChangeAsync(client, asked.Pet, (its, pet) =>
        {
            if (PetCare.Give(its, pet, kind.Id, asked.Quantity, Gives(GivesLevels), Gives(GivesHealth), clock.GetUtcNow()) is not { } fed)
                return null;
            taken = fed.Taken;
            return fed.Pet;
        }, cost: () => (food, taken), from: () => still);
        if (taken == 0)
            log($"character {belongings.Owner}: its pet does not want item {kind.Id}");
    }

    private async Task DyeAsync(WakfuConnection client, PetLookRequest asked)
    {
        if (items.IsBusy(client))
            return;
        OwnedItem? spent = null;
        Belongings? of = null;
        await ChangeAsync(client, asked.Pet, (kind, pet) =>
        {
            if (kind.Dyes.Count == 0)
                return null;
            int dye = asked.Item == 0 ? kind.Dyes[0] : asked.Item;
            if (pet.Dye == dye || !kind.Dyes.Contains(dye))
                return null;
            if (dye != kind.Dyes[0])
            {
                (of, spent) = items.AllOf(client).Select(bags => (bags, bags.Bags.SelectMany(b => bags.In(b.Uid)).Where(i => i.Kind == dye).MinBy(i => i.Locked))).FirstOrDefault(each => each.Item2 != null);
                if (spent == null)
                    return null;
            }
            return pet with { Dye = dye };
        }, cost: () => (spent, spent == null ? 0 : 1), from: () => of);
    }

    private async Task ChangeAsync(WakfuConnection client, long uid, Func<PetKind, PetSheet, PetSheet?> how, bool hungry = false,
        Func<(OwnedItem? Supply, int Count)>? cost = null, Func<Belongings?>? from = null)
    {
        if (client.Character is not { } character || items.With(client, uid) is not { } belongings || belongings.Find(uid) is not { Pet: { } before } item
            || items.Book?.Pets.GetValueOrDefault(item.Kind) is not { } kind || how(kind, before) is not { } now || now == before)
            return;
        var (supply, count) = cost?.Invoke() ?? (null, 0);
        if (!belongings.Care(item, now, supply, count, out var changes, from?.Invoke()))
            return;
        await client.SendAsync(new PetChanged(belongings.Owner, uid, before, now, hungry && now.LastHungry != before.LastHungry && now.AsleepWith == 0));
        if (changes.Count > 0)
            await client.SendAsync(new InventoryChanges(changes, Announced: false));
        if (client.Character?.Id != character.Id)
            return;
        (OwnedItem? pet, OwnedItem? mount) = Of(client);
        if (pet?.Uid != uid && mount?.Uid != uid)
            return;
        await ShowAsync(client);
        if (kind.LevelOf(before) != kind.LevelOf(now) || PetCare.IsFit(before) != PetCare.IsFit(now))
            await DressedAsync(client);
    }
}
