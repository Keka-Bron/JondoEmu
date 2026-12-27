using System.Net;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Pets;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class PetCareTests
{
    private const int Pet = 15819, Mount = 20812, Meal = 18378;
    private static readonly DateTimeOffset Monday = new(2026, 1, 5, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(Pet, 1, 23)]
    [InlineData(Mount, 1, 23)]
    [InlineData(Pet, 7, 22)]
    [InlineData(Mount, 7, 22)]
    public void Midnight_in_Paris_opens_the_next_meal(int item, int month, int hour)
    {
        if (MapTests.Client is not { } folder)
            return;
        var kind = PetKind.All(folder)[item];
        var midnight = new DateTimeOffset(2026, month, 5, hour, 0, 0, TimeSpan.Zero);
        var first = PetCare.Give(kind, kind.Born, Meal, 10, 0, 0, midnight.AddSeconds(-1))!.Value;
        Assert.Equal(1, first.Taken);
        var second = PetCare.Give(kind, first.Pet, Meal, 10, 0, 0, midnight)!.Value.Pet;
        Assert.Equal(2, kind.LevelOf(second));
        Assert.Equal(kind.Health, second.Health);
        var third = PetCare.Give(kind, second, Meal, 1, 0, 0, midnight.AddHours(2))!.Value.Pet;
        Assert.Equal(second.Experience, third.Experience);
        Assert.Equal(second.LastMeal, third.LastMeal);
    }

    [Fact]
    public void A_late_meal_first_counts_elapsed_hunger_and_a_remedy_does_not_change_the_meal()
    {
        if (MapTests.Client is not { } folder)
            return;
        var kind = PetKind.All(folder)[Pet];
        var first = PetCare.Give(kind, kind.Born, Meal, 1, 0, 0, Monday)!.Value.Pet;
        var later = PetCare.Give(kind, first, Meal, 1, 0, 0, Monday.AddDays(7))!.Value.Pet;
        Assert.Equal(18, later.Health);
        var healed = PetCare.Give(kind, later, 12284, 30, 0, 0, Monday.AddDays(7))!.Value;
        Assert.Equal((20, 2, later.LastMeal), (healed.Pet.Health, healed.Taken, healed.Pet.LastMeal));
        Assert.Equal(healed.Pet, PetCare.Later(kind, healed.Pet, Monday.AddDays(8)));
    }

    [Fact]
    public void An_expired_sleep_is_resolved_without_a_reconnect()
    {
        if (MapTests.Client is not { } folder)
            return;
        var kind = PetKind.All(folder)[Pet];
        var asleep = PetCare.Give(kind, kind.Born, 12228, 1, 0, 0, Monday)!.Value.Pet;
        var wakes = Monday + kind.Sleeps[12228];
        Assert.Null(PetCare.Give(kind, asleep, Meal, 1, 0, 0, wakes.AddMilliseconds(-1)));
        var fed = PetCare.Give(kind, asleep, Meal, 1, 0, 0, wakes)!.Value.Pet;
        Assert.Equal((0, 0L, 1), (fed.AsleepWith, fed.AsleepSince, kind.LevelOf(fed)));
    }

    [Fact]
    public void An_old_pet_is_initialized_once_and_a_changed_supply_rolls_back_care()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var db = store.Storage.Items;
        var book = new ItemBook(folder);
        var bags = new Belongings(9, db, book);
        long bag = bags.Bags.First().Uid;
        db.Save([new OwnedItem(db.NextUid(), 9, Pet) { Bag = bag, Place = 0, Quantity = 1 }], []);
        bags = new Belongings(9, db, book);
        var pet = bags.In(bag).Single();
        Assert.Equal(book.Pets[Pet].Born, db.Of(9).Single(i => i.Kind == Pet).Pet);
        bags.Add(Meal, 3, out _);
        var food = bags.In(bag).Single(i => i.Kind == Meal);
        db.Save([food with { Locked = true }], []);
        Assert.False(bags.Care(pet, pet.Pet! with { Experience = 50 }, food, 1, out _));
        Assert.Equal(0, bags.Find(pet.Uid)!.Pet!.Experience);
        Assert.Equal(0, db.Of(9).Single(i => i.Kind == Pet).Pet!.Experience);
        Assert.True(db.Of(9).Single(i => i.Kind == Meal).Locked);
    }

    [Fact]
    public async Task Feeding_and_dyeing_over_the_wire_change_both_sides_of_the_inventory()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var db = store.Storage.Items;
        var book = new ItemBook(folder);
        var dyed = book.Pets.Values.First(p => p.Dyes.Count > 1 && book.Items.ContainsKey(p.Dyes[1]) && book.Items.ContainsKey(p.Item));
        const string login = "Petkeeper";
        long owner = store.Add(new WakfuCharacter(0, login.Length, login, 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        var bags = new Belongings(owner, db, book);
        foreach (var id in new[] { Pet, dyed.Item, dyed.Dyes[1], Meal }.Distinct())
        {
            bags.Add(id, id == Meal ? 3 : 1, out int left);
            Assert.Equal(0, left);
        }
        OwnedItem Item(int kind) => db.Of(owner).Single(i => i.Kind == kind);
        var food = Item(Meal);
        var pet = Item(Pet);
        var dyeable = Item(dyed.Item);
        await using var server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), store.Storage, _ => { });
        server.UseClient(folder);
        server.Start();
        (FakeClient visitor, _) = await FakeClient.ArriveAsync(server.Port, login);
        using var client = visitor;
        await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(owner).LongText(login).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        async Task Changed(string request, WireWriter body, long uid)
        {
            await client.SayAsync(request, 3, body.ToArray());
            var reply = await client.WaitForAsync("PetChanged");
            Assert.Equal((owner, uid), (reply.Long(), reply.Long()));
        }
        await Changed("PetFeedRequest", new WireWriter().Long(pet.Uid).Long(food.Uid).Int(3), pet.Uid);
        Assert.Equal(2, Item(Meal).Quantity);
        Assert.Equal(50, Item(Pet).Pet!.Experience);
        server.Parts.Population.Everybody().Single().Belongings!.Lock([Item(dyed.Dyes[1]).Uid], true);   // it can be used up all the same
        await Changed("PetDyeRequest", new WireWriter().Long(dyeable.Uid).Int(dyed.Dyes[1]), dyeable.Uid);
        Assert.Equal(dyed.Dyes[1], Item(dyed.Item).Pet!.Dye);
        Assert.DoesNotContain(db.Of(owner), i => i.Kind == dyed.Dyes[1]);
        await Changed("PetDyeRequest", new WireWriter().Long(dyeable.Uid).Int(0), dyeable.Uid);
        Assert.Equal(dyed.Dyes[0], Item(dyed.Item).Pet!.Dye);
    }
}
