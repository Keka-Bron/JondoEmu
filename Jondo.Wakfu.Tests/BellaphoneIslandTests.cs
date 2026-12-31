using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The island of the Bellaphones: who is there, and what its quests let one do.</summary>
public sealed class BellaphoneIslandTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long Player = 3;
    private const int Island = 1478, Ship = 1496, Prologue = 1505, Arrival = 5800, Path = 5766, LilyPad = 33715, Hair = 33627, Scale = 33628, Feather = 33629;
    private const int Convolvula = 5936, Hellebore = 5938, Rosehip = 5937;
    private const long FirstNpc = -1_000_001;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } folder)
            _server.UseClient(folder);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private static NpcContent Content => NpcContent.Load(new WakfuSettings().ContentFolder);

    /// <summary>
    /// The doors of the temple's hall have the egg of a dragon above each, in the order of the lineages. Whoever goes through one finds its
    /// spirit in the chamber behind, and nobody was there: the lineages could only be begun in the monuments of other lands.
    /// </summary>
    [Fact]
    public void Behind_each_door_of_the_hall_is_the_spirit_of_its_dragon()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int hall = 1495;
        var maps = new WorldMaps(folder);
        (int Kind, int Dialog, int X, int Y)[] chambers =
            [(5981, 7552, 44, -24), (5982, 7553, 10, -25), (5983, 7554, -25, -24), (5984, 7555, -61, -26), (5985, 7556, -50, 11), (5986, 7557, -50, 47)];
        foreach (var (kind, dialog, x, y) in chambers)
        {
            Npc spirit = Assert.Single(Content.Npcs, npc => npc.World == hall && npc.Kind == kind);
            Assert.Contains(dialog, spirit.Dialogs);
            Assert.InRange(Math.Max(Math.Abs(spirit.X - x), Math.Abs(spirit.Y - y)), 1, 13);
            Assert.True(maps.CanStand(new Place(hall, spirit.X, spirit.Y, spirit.Altitude)));
        }
    }

    /// <summary>The number of somebody of ours, as the client is told.</summary>
    private static long Actor(int kind, long world) => FirstNpc - Content.Npcs.Index().First(npc => npc.Item.Kind == kind && npc.Item.World == world).Index;

    private async Task<(FakeClient Client, WakfuConnection Side)> EnterAsync(Place place, params int[] things)
    {
        long id = _store.Add(new WakfuCharacter(0, Player, "Belnador", 8, [1, 2], place) { IsNew = false, Experience = Server.Data.Experience.Of(60) })!.Id;
        _store.Storage.Quests.Save(id, new QuestLog { Started = { [Arrival] = 1 }, Finished = { [Arrival] = 1 }, Goals = [11848, 11849, 11850] });
        long owner = OwnedItem.OwnerOfShared(Player);
        _store.Storage.Items.Save([.. things.Select(thing => new OwnedItem(_store.Storage.Items.NextUid(), owner, thing) { Bag = OwnedItem.ForQuests, Quantity = 1 })], []);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        await client.WaitForAsync("ActorSpawnPhase");             // once it is all told
        await SettleAsync(client);
        return (client, _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id));
    }

    private async Task TravelAsync(FakeClient client, WakfuConnection side, params int[] place)
    {
        await _server.Parts.Residents.DoAsync(side, new Deed { Travel = place });
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        await SettleAsync(client);
    }

    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    /// <summary>How many properties of the world it has been told that it has.</summary>
    private static int PropertiesTold(FakeClient client) => client.Heard.Count(each =>
    {
        if (each.Name != FakeClient.HeardAs("WorldEffect"))
            return false;
        var body = new WireReader(each.Body);
        body.Int();
        body.Int();
        body.Bool();
        body.Bool();
        return body.Int() == 449;
    });

    /// <summary>"A random NPC in the same cell": a keeper of ours was put on top of whoever already stood in the place of the client's protector.</summary>
    [Fact]
    public void Nobody_is_put_on_top_of_who_looks_after_a_territory()
    {
        if (MapTests.Client is null)
            return;
        Assert.Equal(new[] { Actor(Convolvula, Island), Actor(Hellebore, Island) }.OrderDescending(),
            _server.Parts.Residents.ProtectorsIn(Island).Select(protector => protector.Creature).OrderDescending());
    }

    [Fact]
    public async Task The_path_begins_after_the_prologue_and_its_things_open_the_ways()
    {
        if (MapTests.Client is null)
            return;
        var (client, side) = await EnterAsync(new Place(Island, -79, -153, -16), LilyPad);
        using (client)
        {
            Assert.Contains(Path, _store.Storage.Quests.Of(side.Character!.Id).Started.Keys);
            Assert.Equal(0, PropertiesTold(client));
            foreach (var (goal, thing, told) in new[] { (11853, Hair, 1), (11854, Scale, 2), (11855, Feather, 3) })
            {
                await _server.Parts.Residents.DoAsync(side, new Deed { Goals = [goal] });
                await SettleAsync(client);
                Assert.Equal((1, told), (side.Belongings!.Count(thing), PropertiesTold(client)));
            }

            client.Heard.Clear();                        // the client forgets them with each world
            await TravelAsync(client, side, 1500, 1, 6, 0);
            Assert.Equal(3, PropertiesTold(client));
        }
    }

    /// <summary>Whoever had gone on before those things were given does not stay at the foot of the cliff.</summary>
    [Fact]
    public async Task Whoever_should_have_them_gets_them_on_coming_back()
    {
        if (MapTests.Client is null)
            return;
        var (client, side) = await EnterAsync(new Place(Island, -79, -153, -16), LilyPad);
        using (client)
        {
            await _server.Parts.Residents.DoAsync(side, new Deed { Goals = [11777, 11851] });
            Assert.Equal(0, side.Belongings!.Count(Hair));
            await TravelAsync(client, side, 1500, 1, 6, 0);
            await TravelAsync(client, side, Island, -79, -153, -16);
            Assert.Equal((1, 0, 0), (side.Belongings.Count(Hair), side.Belongings.Count(Scale), side.Belongings.Count(Feather)));
        }
    }

    [Fact]
    public void Each_of_those_things_goes_with_a_row_of_its_own()
    {
        Assert.Equal((10, 11, 9), (WorldStates.Relics[Hair], WorldStates.Relics[Scale], WorldStates.Relics[Feather]));
        Assert.Equal(WorldStates.Relics.Count, WorldStates.PropertyRows.Distinct().Count());
    }

    /// <summary>The client shows nothing of the words of a kind of people that come from nobody.</summary>
    [Fact]
    public async Task What_follows_a_scene_is_said_by_whom_the_client_says()
    {
        if (MapTests.Client is null)
            return;
        const int awake = 7466;
        var (client, side) = await EnterAsync(new Place(Island, -79, -153, -16));
        using (client)
        {
            await TravelAsync(client, side, Prologue, 98, 106, 6);
            await _server.Parts.Residents.DoAsync(side, new Deed { Dialog = awake });
            await SettleAsync(client);
            Assert.True(client.HasHeard(FakeClient.HeardAs("DialogOpen"), Actor(Rosehip, Prologue)));
        }
    }

    /// <summary>The scenes of the client that tell the story are all there, and each goes on to the next.</summary>
    [Fact]
    public void The_story_is_told_by_the_scenes_of_the_client()
    {
        NpcContent content = Content;
        IEnumerable<Deed> all = content.Welcomes.Where(each => each.World is Island or Ship or 1495).Select(each => each.Deed)
            .Concat(content.Snares.Where(each => each.World is Island or Prologue).Select(each => each.Deed))
            .Concat(new[] { 15763, 15837 }.Select(reply => content.Deeds[reply])).Concat(content.Touches.Where(each => each.Element is 36453 or 36468).Select(each => each.Deed));
        Assert.Equal([24575, 24603, 24606, 24613, 24614, 24615, 24622, 24627, 24629, 24631, 24633],
            all.SelectMany(deed => deed.All).Where(deed => deed.Scene.Count == 2).Select(deed => deed.Scene[1]).Distinct().Order());
    }
}
