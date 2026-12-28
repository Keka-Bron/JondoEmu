using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The players of the world of each version, brought to one database for all of them.</summary>
public sealed class WakfuMoveTests : IDisposable
{
    private const int Hat = 2021, Ore = 1716;

    private readonly string _folder = Directory.CreateTempSubdirectory("wakfu-move").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, true);
    }

    private string At(string file) => "Data Source=" + Path.Combine(_folder, file).Replace('\\', '/');

    /// <summary>A world with a character who has something of everything.</summary>
    private (string World, WakfuStorage Storage, long Id) World(string file, long account, string name, long kamas = 0)
    {
        WakfuStorage storage = WakfuStorage.In(At(file));
        long id = storage.Characters.Add(new WakfuCharacter(0, account, name, 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = 5000 })!.Id;
        long bag = storage.Items.NextUid(), hat = storage.Items.NextUid(), ore = storage.Items.NextUid(), stored = storage.Items.NextUid();
        storage.Items.Save(
        [
            new OwnedItem(bag, id, 1) { Bag = OwnedItem.IsBag }, new OwnedItem(hat, id, Hat) { Bag = OwnedItem.Worn, Place = 0 },
            new OwnedItem(ore, id, Ore) { Bag = bag, Place = 3, Quantity = 7 }, new OwnedItem(stored, -account, Ore) { Bag = 5, Place = 1, Quantity = 2 },
        ], []);
        storage.Builds.Save(id, new Build(1, "Mine") { Worn = new Dictionary<int, long> { [0] = hat } });
        storage.Quests.Save(id, new QuestLog { Variables = new() { ["steps"] = 4 } });
        storage.Traits.Set(id, "state:7", 9);
        storage.HavenBags.Save(new HavenBag(id) { Look = 3 });
        storage.Furniture.Save(HavenBag.World, HavenBag.CopyOf(id), [new PlacedFurniture(900, 31, 1, 1, 0, 0)]);
        if (kamas > 0)
            storage.Items.Pay(account, kamas);
        return (At(file), storage, id);
    }

    [Fact]
    public void The_first_world_comes_as_it_is_and_only_once()
    {
        (string world, _, long id) = World("world.db", 3, "Belnador", 50);

        Assert.Equal(1, WakfuMove.Bring(world, At("wakfu.db")));
        Assert.Equal(0, WakfuMove.Bring(world, At("wakfu.db")));

        WakfuStorage now = WakfuStorage.In(At("wakfu.db"));
        Assert.Equal((id, "Belnador"), (now.Characters.Of(3).Single().Id, now.Characters.Of(3).Single().Name));
        Assert.Equal(3, now.Items.Of(id).Count);
        Assert.Equal(50, now.Items.Kamas(3));
        Assert.Equal(3, now.HavenBags.Of(id).Look);
        Assert.Single(WakfuStorage.In(world).Characters.Of(3));    // and stays where it was
    }

    [Fact]
    public void A_world_with_nobody_brings_nothing_and_is_asked_again()
    {
        WakfuStorage.In(At("world.db"));
        Assert.Equal(0, WakfuMove.Bring(At("world.db"), At("wakfu.db")));
        World("world.db", 3, "Belnador");
        Assert.Equal(1, WakfuMove.Bring(At("world.db"), At("wakfu.db")));
    }

    [Fact]
    public void The_players_of_a_second_world_join_those_of_the_first()
    {
        (string first, _, long before) = World("a.db", 3, "Belnador", 50);
        (string second, _, _) = World("b.db", 3, "Belnador", 20);
        WakfuMove.Bring(first, At("wakfu.db"));
        WakfuStorage.In(At("wakfu.db"));

        Assert.Equal(1, WakfuMove.Bring(second, At("wakfu.db")));
        Assert.Equal(0, WakfuMove.Bring(second, At("wakfu.db")));

        WakfuStorage now = WakfuStorage.In(At("wakfu.db"));
        Assert.Equal(["Belnador", "Belnador-b"], now.Characters.Of(3).Select(each => each.Name).Order());
        Assert.Equal(70, now.Items.Kamas(3));
        foreach (WakfuCharacter each in now.Characters.Of(3))
        {
            IReadOnlyList<OwnedItem> items = now.Items.Of(each.Id);
            Assert.Equal(3, items.Count);
            OwnedItem bag = items.Single(item => item.Bag == OwnedItem.IsBag), hat = items.Single(item => item.Kind == Hat), ore = items.Single(item => item.Kind == Ore);
            Assert.Equal((bag.Uid, 3, 7), (ore.Bag, ore.Place, ore.Quantity));
            Assert.Equal(hat.Uid, now.Builds.Of(each.Id).Builds.Single().Worn[0]);
            Assert.Equal(4, now.Quests.Of(each.Id).Variables["steps"]);
            Assert.Equal(9, now.Traits.Of(each.Id, "state:7"));
            Assert.Equal((each.Id, 3), (now.HavenBags.Of(each.Id).Owner, now.HavenBags.Of(each.Id).Look));
            Assert.Single(now.Furniture.Of(HavenBag.World, HavenBag.CopyOf(each.Id)));
        }

        // The place in the chest was taken by the first: the other waits for the one who came.
        Assert.Equal(2, now.Items.Of(-3).Single().Quantity);
        Assert.Equal(2, now.Items.Waiting(now.Characters.Of(3).Single(each => each.Id != before).Id).Single().Quantity);
    }
}
