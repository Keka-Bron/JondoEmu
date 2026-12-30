using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The island where every character begins, told by the client's own quests, words and scenes.</summary>
public sealed class FirstIslandTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Island = 5160, Otomai = 5459, CelestialFlower = 825, WodentSprout = 823, Wodent = 5455;
    private const long IslandZaap = 34644, AstrubZaap = 14643;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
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

    private async Task<(FakeClient Client, long Id)> EnterAsync(Place place)
    {
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [], place))!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", Channel, new WireWriter().ShortText("en").ToArray());
        return (client, id);
    }

    [Fact]
    public async Task Whoever_is_born_falls_on_the_island_with_its_quest_and_its_scene()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, long id) = await EnterAsync(new WakfuSettings().Start);
        using (client)
        {
            WireReader scene = await client.WaitForAsync("SceneMoment");
            Assert.Equal((false, 22339, 2536), (scene.Bool(), scene.Int(), scene.Int()));   // the god of its breed on its stand
            scene = await client.WaitForAsync("SceneMoment");
            Assert.Equal((false, 22360, 2536), (scene.Bool(), scene.Int(), scene.Int()));
        }

        Assert.Contains(Island, _store.Storage.Quests.Of(id).Started.Keys);
    }

    [Fact]
    public async Task Each_sanctuary_fresco_displays_its_own_page_even_when_read_again()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, _) = await EnterAsync(new Place(1387, -20, 0, 0));
        using (client)
        {
            foreach (var (element, action, step) in new[] { (26731, 245, 467), (26732, 246, 470), (26733, 247, 471), (26731, 245, 467) })
            {
                await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(element).Short(action).ToArray());
                WireReader page = await client.WaitForAsync("ElementScript");
                Assert.Equal(element, page.Long());
                Assert.Equal(step, page.Int());
                Assert.Equal(1, page.Byte());
                Assert.Equal(2, page.Int());          // and who reads it comes after, which this page makes no use of
                Assert.Equal("elementId", page.LongText());
                Assert.Equal(element, page.Long());
            }
        }
    }

    [Fact]
    public void Trappers_get_seeds_of_a_monster_and_other_things_of_it()
    {
        if (MapTests.Client is not { } client)
            return;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(client);
        IReadOnlyDictionary<int, LootList> loot = LootList.All(client);
        MonsterCollect seed = Assert.Single(kinds[Wodent].Collects);
        Assert.Equal((74, 1, 1500, false), (seed.Craft, seed.Level, seed.Milliseconds, seed.Dead));
        Assert.NotEmpty(loot[seed.LootList].Entries);
        Assert.All(kinds.Values.SelectMany(kind => kind.Collects).Where(each => each.Craft == 74), each => Assert.True(loot.ContainsKey(each.LootList), $"{each}"));
        Assert.Equal(kinds[Wodent].Family, Resource.All(client)[WodentSprout].Family);
        Assert.Equal(0, Resource.All(client)[CelestialFlower].Family);
    }
}
