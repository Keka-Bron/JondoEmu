using System.Net;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Who dies while it is on the quest of its arrival, A Fateful Encounter, comes back beside Goultard, and the others at their statue.</summary>
public sealed class ArrivalDeathTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long Player = 3, Astrub = 527, Grandmeow = 312;
    private const int Encounter = 5568, Statue = 31374;

    private readonly CharacterStore _store = new();
    private readonly HandClock _clock = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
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

    private long Add(string name, bool given, bool done, Place at)
    {
        long id = _store.Add(new WakfuCharacter(0, Player, name, 8, [1, 2], at) { IsNew = false, Nation = 31, Experience = Experience.Of(20) })!.Id;
        var log = new QuestLog();
        if (given)
        {
            log.Started[Encounter] = 1;
            log.Goals.UnionWith([11508, 11509, 11510]);              // up to Grandmeow's House
        }

        if (done)
            log.Finished[Encounter] = 2;
        _store.Storage.Quests.Save(id, log);
        return id;
    }

    private async Task<(FakeClient Client, WakfuConnection Side)> EnterAsync(long id, string name)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettleAsync(client);
        return (client, _server.Parts.Population.Everybody().Single());
    }

    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    private async Task FightAsync(FakeClient client, WakfuConnection side)
    {
        if (side.Character!.Place.World == Grandmeow)            // the first fight of the story, with Percedal
        {
            MonsterGroup? cats = null;
            for (int left = 500; (cats = _server.Parts.Population.Monsters!.With(side.Character.Place).FirstOrDefault(group => group.Area.Ally != 0)) is null && left > 0; left--)
                await Task.Delay(10);
            side.Character = side.Character with { Place = cats!.Monsters[0].Place };
            await _server.Parts.Fights.AttackAsync(side, cats.Monsters[0].Id);
            await client.WaitForAsync("FightCreationEnd");
            return;
        }

        MonsterArea area = new(side.Character!.Place.World, side.Character.Place.X, side.Character.Place.Y, 6, 1, [Monster.All(MapTests.Client!).Values.First(kind => kind.MinLevel is > 0 and < 5).Id]);
        MonsterGroup group = (await _server.Parts.Population.Monsters!.BringAsync(area))[0];
        await client.SayAsync("FightWithActorRequest", WorldChannel, new WireWriter().Long(group.Monsters[0].Id).Bool(false).ToArray());
        await client.WaitForAsync("FightCreationEnd");
    }

    private async Task DieAsync(FakeClient client, WakfuConnection side)
    {
        await FightAsync(client, side);
        await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
        await client.WaitForAsync("FightReport");
        await client.SayAsync("FightLeft", WorldChannel, []);
        await client.WaitForAsync("Dead");
    }

    private void AssertBesideGoultard(Place back)
    {
        Place he = new(Astrub, 11, 155, 0);              // as he stands in quest_npcs.json
        Assert.Equal(Astrub, back.World);
        Assert.InRange(Math.Max(Math.Abs(back.X - he.X), Math.Abs(back.Y - he.Y)), 1, 4);
        Assert.Contains(_server.Parts.World.Maps!.At(back.World, back.X, back.Y), ground => ground.Walkable && ground.Altitude == back.Altitude);
        Assert.True(_server.Parts.World.Maps.IsReached(back));
    }

    [Theory]
    [InlineData(true, false, Grandmeow)]
    [InlineData(true, false, Astrub)]
    [InlineData(true, true, Astrub)]
    [InlineData(false, false, Astrub)]
    public async Task Who_dies_goes_back_to_Goultard_only_while_its_first_quest_goes_on(bool given, bool done, long world)
    {
        if (MapTests.Client is null)
            return;
        long id = Add("Belnador", given, done, world == Astrub ? new Place(Astrub, 8, 53, 0) : new Place(Grandmeow, 2, 1, 0));
        _store.Storage.Traits.Set(id, Trait.Phoenix, Statue);    // a soul that is linked to the statue of Bonta makes no difference
        (FakeClient client, WakfuConnection side) = await EnterAsync(id, "Belnador");
        using (client)
        {
            await DieAsync(client, side);
            await client.SayAsync("RespawnRequest", WorldChannel, []);
            await client.WaitForAsync("Dead");
            await SettleAsync(client);
            Place back = side.Character!.Place;
            if (given && !done)
                AssertBesideGoultard(back);
            else
                Assert.Equal(1136, back.World);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task With_heroes_it_is_the_quest_of_the_one_that_leads(bool leader)
    {
        if (MapTests.Client is null)
            return;
        Place here = new(Astrub, 8, 53, 0);
        long first = Add("Belnador", true, !leader, here), hero = Add("Tilvena", true, leader, here);
        (FakeClient client, WakfuConnection side) = await EnterAsync(first, "Belnador");
        using (client)
        {
            await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(hero).ToArray());
            await client.WaitForAsync("FollowerAnswer");
            await DieAsync(client, side);
            await client.SayAsync("RespawnRequest", WorldChannel, []);
            await client.WaitForAsync("Dead");
            await SettleAsync(client);
            Assert.Equal(hero, Assert.Single(_server.HeroesOf(side)).Id);
            if (leader)
                AssertBesideGoultard(side.Character!.Place);
            else
                Assert.InRange(side.Character!.Place.Y, 0, 30);          // the statue of Astrub, by the zaap
        }
    }

    /// <summary>When the link of somebody is cut.</summary>
    public enum Cut
    {
        LyingDead,
        ReadingTheReport,
        Fighting,
    }

    [Theory]
    [InlineData(Cut.LyingDead)]
    [InlineData(Cut.ReadingTheReport)]
    [InlineData(Cut.Fighting)]
    public async Task Who_is_cut_off_as_it_dies_is_there_when_it_comes_again(Cut when)
    {
        if (MapTests.Client is null)
            return;
        long id = Add("Belnador", true, false, new Place(Astrub, 8, 53, 0));
        (FakeClient client, WakfuConnection side) = await EnterAsync(id, "Belnador");
        using (client)
        {
            if (when == Cut.LyingDead)
                await DieAsync(client, side);
            else
                await FightAsync(client, side);
            if (when == Cut.ReadingTheReport)
            {
                await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
                await client.WaitForAsync("FightReport");
                await SettleAsync(client);
            }
        }

        for (int left = 200; left > 0 && (!side.Lost || when == Cut.Fighting && _server.Parts.Population.Everybody().Any()); left--)
            await Task.Delay(20);
        for (int left = 100; left > 0 && _store.Storage.Characters.Find(id)!.Place.Y < 150; left--)
        {
            if (when == Cut.Fighting)
                _clock.Advance(FightHandler.Keeping);        // nobody comes back to its place in the fight
            await Task.Delay(20);
        }

        AssertBesideGoultard(_store.Storage.Characters.Find(id)!.Place);
        (FakeClient again, WakfuConnection now) = await EnterAsync(id, "Belnador");
        using (again)
            AssertBesideGoultard(now.Character!.Place);
    }
}
