using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The young Iop that fights at the side of a player: in Grandmeow's House, and where he is whistled for.</summary>
public sealed class StoryAllyTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long Player = 3;
    private const int Iop = 4691, BowMeow = 2616, Encounter = 5568, Whistled = 5381, Heroes = 5;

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

    private async Task<(FakeClient Client, WakfuConnection Side)> EnterAsync(Place place)
    {
        long id = _store.Add(new WakfuCharacter(0, Player, "Belnador", 8, [1, 2], place) { IsNew = false, Experience = 3_000 })!.Id;
        _store.Storage.Quests.Save(id, new QuestLog { Started = { [Encounter] = 1 }, Goals = { 11508, 11509, 11510 } });
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        WakfuConnection? side = null;
        for (int left = 500; (side = _server.Parts.Population.Everybody().SingleOrDefault(each => each.Character?.Id == id)) is null && left > 0; left--)
            await Task.Delay(10);
        return (client, Assert.IsType<WakfuConnection>(side));
    }

    /// <summary>A side of the players has room for six of them, and the client lets two more in when the server plays them.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(Heroes)]
    public async Task He_is_in_the_first_fight_with_however_many_heroes(int heroes)
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(new Place(312, 2, 1, 0));
        using (client)
        {
            Challengers challengers = _server.Parts.Fights.Challengers!;
            _server.Parts.Fights.FollowersOf = _ => [.. Enumerable.Range(1, heroes).Select(which =>
                challengers.Of(side.Character! with { Id = side.Character.Id + which }, side) with { Hero = side.Character with { Id = side.Character.Id + which } })];
            MonsterGroup? cats = null;
            for (int left = 500; cats is null && left > 0; left--)
            {
                cats = _server.Parts.Population.Monsters!.With(side.Character!.Place).FirstOrDefault(group => group.Area.Ally == Iop && group.Monsters.All(each => each.Kind.Id == BowMeow));
                await Task.Delay(10);
            }

            Assert.NotNull(cats);
            side.Character = side.Character! with { Place = cats.Monsters[0].Place };
            await _server.Parts.Fights.AttackAsync(side, cats.Monsters[0].Id);
            Fight fight = _server.Parts.Fights.Of(side)!;
            Fighter[] ours = [.. fight.Fighters.Where(each => each.Team == 0)];
            Assert.Equal(1 + heroes + 1, ours.Length);
            Fighter ally = Assert.Single(ours, each => each.Who.Breed == Iop);
            Assert.True(ally.IsPlayedByServer);
            Assert.Equal(ours.Length, ours.Select(each => each.Cell).Distinct().Count());
        }
    }

    /// <summary>What the whistle puts on who blows it asks for the usual fight against monsters, in Astrub, when it begins.</summary>
    [Fact]
    public async Task He_comes_to_the_next_fight_of_who_whistles()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int whistle = 25012, training = 3969;
        (FakeClient client, WakfuConnection side) = await EnterAsync(new Place(527, 8, 53, 0));
        using (client)
        {
            side.Quests!.Started[training] = WakfuServer.DefaultClock.GetUtcNow().ToUnixTimeMilliseconds();     // it is of today, or it would be gone
            side.Belongings!.Add(whistle, 1, out _);
            long uid = side.Belongings.Bags.SelectMany(bag => side.Belongings.In(bag.Uid)).Single(item => item.Kind == whistle).Uid;
            await client.SayAsync("ItemEffectsRequest", WorldChannel, new WireWriter().Long(uid).Byte(0).ToArray());
            await client.WaitForAsync("WorldEffect");
            Assert.Contains(Whistled, side.States.Keys);

            await _server.Parts.Fights.MeetAsync(side, [Server.Data.Monster.All(folder).Values.First(kind => kind.MinLevel is > 0 and <= 5).Id], new Ordeal(), (_, _) => Task.CompletedTask);
            await client.WaitForAsync("FightCreationEnd");
            Fight fight = _server.Parts.Fights.Of(side)!;
            Assert.DoesNotContain(fight.Fighters, each => each.Who.Breed == Iop);
            await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
            await client.WaitForAsync("FightStart");
            await client.WaitForAsync("FightRound");
            Fighter ally = Assert.Single(fight.Fighters, each => each.Who.Breed == Iop);
            Assert.Equal((0, true), (ally.Team, ally.Who.Level > 0 && ally.IsPlayedByServer));
        }
    }
}
