using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The haven places: fences, buildings and the creatures that live in them.</summary>
public sealed class RanchTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    /// <summary>The key of the first ranch, a fence, a feeder and a creature, and the items that give them.</summary>
    private const int KeyOfTheFirst = 32864, Fence = 6, FenceItem = 33111, CreatureItem = 33032, Feeder = 58;

    private readonly CharacterStore _store = new();
    private readonly LaterClock _clock = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
        if (MapTests.Client is { } client)
            _server.UseClient(client);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Fact]
    public void Fences_close_what_cannot_be_left()
    {
        (int, int)[] island = [.. Enumerable.Range(0, 100).Select(cell => (cell % 10, cell / 10))];
        HashSet<(int, int)> ring = [.. island.Where(cell => cell is (>= 2 and <= 5, 2 or 5) or (2 or 5, >= 2 and <= 5))];
        PaddockSheet paddock = Assert.Single(Paddocks.Of(1, island, ring));
        Assert.Equal([(3, 3), (3, 4), (4, 3), (4, 4)], paddock.Inside.Order());
        Assert.Equal(ring.Count, paddock.Border.Count);
        Assert.Equal(paddock.Uid, Paddocks.Of(1, island, ring).Single().Uid);
        ring.Remove((2, 3));
        Assert.Empty(Paddocks.Of(1, island, ring));
        Assert.Equal(0b00100010, Paddocks.Joints(3, 2, cell => cell is (2 or 4, 2)));
    }

    [Fact]
    public void The_client_says_what_there_is_to_breed_and_to_build()
    {
        if (MapTests.Client is not { } client)
            return;
        IReadOnlyDictionary<int, BuildingShape> shapes = BuildingShape.All(client);
        IReadOnlyDictionary<int, RanchBuilding> buildings = RanchBuilding.All(client);
        Assert.Equal(594, shapes.Count);
        Assert.All(buildings.Values.SelectMany(building => building.Versions).SelectMany(version => version.Turned.Values.Concat(version.Joined.Values)), shape => Assert.True(shapes.ContainsKey(shape)));
        Assert.Equal(6, RanchKind.All(client).Count);
        IReadOnlyDictionary<int, LootList> loot = LootList.All(client);
        Assert.All(RanchCreature.All(client).Values, creature => Assert.True(loot.ContainsKey(creature.LootList) && creature.Cycle > 0));
        RanchBuildingVersion fence = buildings[Fence].VersionFor();
        Assert.Equal((85, 119, 255), (fence.JointFor(0), fence.JointFor(0b00100010), fence.JointFor(255)));
    }

    [Fact]
    public void A_creature_that_lacks_nothing_gives_more()
    {
        Assert.Equal(0, WellBeing.Of(null, false, false, false));
        Assert.Equal(1, WellBeing.Of(null, true, true, true));
        Assert.Equal(1, WellBeing.Of(0, false, false, false));
        Assert.Equal(WellBeing.Best, WellBeing.Of(2, true, true, true));
        if (MapTests.Client is not { } client)
            return;
        LootList list = LootList.All(client)[4126];
        Assert.Empty(WellBeing.Gifts(list, 0, new Random(1)));
        Assert.InRange(WellBeing.Gifts(list, 1, new Random(1)).Single().Quantity, 25, 50);
        Assert.InRange(WellBeing.Gifts(list, 3, new Random(1)).Single().Quantity, 75, 100);
    }

    [Fact]
    public async Task One_fences_a_paddock_breeds_in_it_and_collects()
    {
        if (MapTests.Client is not { } folder)
            return;
        long account = FakeAccounts.Staff.Length;
        var outside = new Place(527, 8, 53, 0);
        long id = _store.Add(new WakfuCharacter(0, account, "Belnador", 8, [1, 2], outside) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            await client.SayAsync("RanchEnterRequest", WorldChannel, new WireWriter().Int(1).ToArray());
            Assert.False((await client.WaitForAsync("RanchOpened")).Bool());
            foreach (int item in new[] { KeyOfTheFirst, FenceItem, CreatureItem })
            {
                await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {item} 1").ToArray());
                await client.WaitForAsync("InventoryChanges");
            }

            async Task UseAsync(int item) => await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(new ItemBook(folder).Items[item].Actions[0].Id).Long(_store.Storage.Items.Of(id).Single(each => each.Kind == item).Uid).ToArray());
            await UseAsync(FenceItem);
            WireReader learnt = await client.WaitForAsync("BuildingsLearnt");
            Assert.Equal((1, Fence), (learnt.Int(), learnt.Int()));
            await UseAsync(CreatureItem);
            Assert.True((await client.WaitForAsync("CreaturesChange")).Bool());
            Creature creature = Assert.Single(_store.Storage.Ranches.Of(account).Creatures);
            Assert.NotEqual("", creature.Name);

            await client.SayAsync("RanchEnterRequest", WorldChannel, new WireWriter().Int(1).ToArray());
            WireReader coming = await client.WaitForAsync("RanchComing");
            Assert.Equal((account, 1440L, true, 4), (coming.Long(), coming.Long(), coming.Bool(), coming.Int()));
            await client.WaitForAsync("EnterWorld");
            Assert.True((await client.WaitForAsync("RanchOpened")).Bool());
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            var maps = new WorldMaps(folder);
            HashSet<(int, int)> litter = [.. _store.Storage.Ranches.Of(account).Ranches[1].Growing.Select(each => (each.X, each.Y))];
            Assert.InRange(litter.Count, 100, 160);
            bool IsFree(int x, int y) => maps.At(1440, x, y).Any(ground => ground.Walkable) && !litter.Contains((x, y));
            RanchSector island = RanchKind.All(folder)[1].Sectors.First(sector => sector.Cells.Any(cell => Square(cell).All(each => sector.Has(each.X, each.Y) && IsFree(each.X, each.Y) && each != (28, 6))));
            (int X, int Y) corner = island.Cells.First(cell => Square(cell).All(each => island.Has(each.X, each.Y) && IsFree(each.X, each.Y) && each != (28, 6)));
            (int X, int Y)[] ring = [.. Square(corner).Where(cell => cell.X == corner.X || cell.Y == corner.Y || cell.X == corner.X + 4 || cell.Y == corner.Y + 4)];
            WireWriter build = new WireWriter().Int(Fence).Byte(1).Int(0).Short(ring.Length);
            foreach (var (x, y) in ring)
                build.Int(x).Int(y);
            await client.SayAsync("RanchBuildRequest", WorldChannel, build.ToArray());
            WireReader built = await client.WaitForAsync("RanchBuilt");
            Assert.Equal((1440L, island.Id, (short)ring.Length), (built.Long(), built.Int(), built.Short()));
            WireReader paddocks = await client.WaitForAsync("PaddocksChange");
            Assert.Equal((1440L, island.Id, 1, (short)1), (paddocks.Long(), paddocks.Int(), paddocks.Int(), paddocks.Short()));

            await client.SayAsync("CreaturePutRequest", WorldChannel, new WireWriter().Long(creature.Uid).Int(corner.X + 2).Int(corner.Y + 2).ToArray());
            await client.WaitForAsync("CreaturePut");
            await client.SayAsync("RanchDestroyRequest", WorldChannel, new WireWriter().Long(_store.Storage.Ranches.Of(account).Ranches[1].Buildings[0].Uid).ToArray());
            WireReader refused = await client.WaitForAsync("RanchBuildingGone");
            refused.Long();
            Assert.False(refused.Bool());

            RanchCare brush = RanchCreature.All(folder)[creature.Kind].Cares.First(care => care is { Label: 480 });
            await client.SayAsync("CreatureCareRequest", WorldChannel, new WireWriter().Long(creature.Uid).Int(brush.Id).ToArray());
            await client.WaitForAsync("CreatureCare");

            await client.SayAsync("RanchLeaveRequest", WorldChannel, new WireWriter().Bool(false).ToArray());
            await client.WaitForAsync("EnterWorld");
            Assert.Equal(outside, _store.Of(account).Single().Place);
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            // Ten days alone: it lives three cycles, the first of them with somebody's care, and then waits for its owner.
            _clock.Later = TimeSpan.FromDays(10);
            await client.SayAsync("RanchEnterRequest", WorldChannel, new WireWriter().Int(1).ToArray());
            await client.WaitForAsync("RanchComing");
            await client.WaitForAsync("EnterWorld");
            creature = _store.Storage.Ranches.Of(account).Creatures.Single();
            Assert.Equal((3, 0, true), (creature.Cycles, creature.Mood, creature.Alive));
            Ranch ranch = _store.Storage.Ranches.Of(account).Ranches[1];
            Assert.All(ranch.Rewards, reward => Assert.Equal(creature.Uid, reward.Creature));
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            if (ranch.Rewards.Count > 0)
            {
                await client.SayAsync("RanchCollectRequest", WorldChannel, new WireWriter().Bool(false).Long(0).ToArray());
                await client.WaitForAsync("RanchRewards");
                Assert.Empty(_store.Storage.Ranches.Of(account).Ranches[1].Rewards);
            }
        }
    }

    [Fact]
    public void Each_food_is_for_a_diet_and_shows_in_the_feeder()
    {
        if (MapTests.Client is not { } folder)
            return;
        RanchBuilding feeder = RanchBuilding.All(folder)[Feeder];
        Assert.Equal([3, 4, 5, 6, 7, 8], feeder.Supplies.Select(supply => supply.Diet).Distinct().Order());
        Assert.Equal([0, 1, 2], feeder.Supplies.Select(supply => supply.Quality).Distinct().Order());
        Assert.All(feeder.Supplies, supply => Assert.NotEmpty(feeder.VersionFor(supply.Slot).Parts));
        Assert.Equal(feeder.First, feeder.VersionFor().Id);
    }

    private static IEnumerable<(int X, int Y)> Square((int X, int Y) corner) => Enumerable.Range(0, 25).Select(cell => (corner.X + cell % 5, corner.Y + cell / 5));
}
