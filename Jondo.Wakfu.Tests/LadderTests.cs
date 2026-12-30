using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Ladders;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Who has done each dungeon harder and faster.</summary>
public sealed class LadderTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Ladder = 12;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Fact]
    public async Task Chests_that_were_left_to_give_reach_the_character_once()
    {
        if (MapTests.Client is not { } folder)
            return;
        _server.UseClient(folder);
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        var member = new FeatMember(id, 3, 0, 8, 1, "Belnador");
        // By the calendar of the game: a month before the night of the 30th of December is already the 1st of December in Paris.
        var before = GameCalendar.StartOf(GameCalendar.Month(DateTimeOffset.UtcNow)).AddDays(-3);
        _store.Storage.Feats.Add(new DungeonFeat(0, 90, 3, before, 7, 2, [member]));
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("PrizesWaiting");
            Prize prize = Assert.Single(_store.Storage.Prizes.Of(id));    // the shards of the first place of that month
            Assert.Equal(PrizeOrigin.DungeonLadder, prize.Origin);
            Assert.Equal(27083, Assert.Single(prize.Items).Item);
            Assert.Equal(3, _store.Storage.Items.Of(id).Where(item => item.Kind == 30032).Sum(item => item.Quantity));
            for (int attempt = 0; attempt < 2; attempt++)
            {
                await client.SayAsync("PrizeRequest", WorldChannel, new WireWriter().Text(prize.Name).Text("").Long(id).ToArray());
                await client.WaitForAsync("PrizesWaiting");
            }
            Assert.Empty(_store.Storage.Prizes.Of(id));
            Assert.Equal(3, _store.Storage.Items.Of(id).Where(item => item.Kind == 30032).Sum(item => item.Quantity));
        }
    }

    [Fact]
    public async Task A_run_with_heroes_is_kept_told_and_paid_for_each_of_them()
    {
        if (MapTests.Client is not { } folder)
            return;
        _server.UseClient(folder);
        WakfuCharacter leader = Keep("Belnador", 8), hero = Keep("Tilvena", 9);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(leader.Id).LongText(leader.Name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(hero.Id).ToArray());
            Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
            WakfuConnection side = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == leader.Id);
            Dungeon dungeon = Server.Data.Dungeon.All(folder)[90];

            async Task<(int, int)> RunAsync(int stasis)
            {
                await _server.Parts.Fights.DungeonDone(
                    [new Challenger(leader.Id, 0, 8, 20, Here) { Client = side }, new Challenger(hero.Id, 0, 9, 20, Here) { Client = side, Hero = hero }], new DungeonRun(dungeon, stasis, Competitive: true), 3);
                int Chests(long id) => _store.Storage.Items.Of(id).Where(item => item.Kind == 30032).Sum(item => item.Quantity);
                return (Chests(leader.Id), Chests(hero.Id));
            }

            client.Heard.Clear();
            Assert.Equal((3, 3), await RunAsync(3));
            await client.WaitForAsync("LadderEntered");
            Assert.Equal((leader.Id, 1, 90), await DoneAsync());
            Assert.Equal((leader.Id, 90, 3), await RecordAsync());
            Assert.Equal((hero.Id, 1, 90), await DoneAsync());
            Assert.Equal((hero.Id, 90, 3), await RecordAsync());
            WireReader won = await client.WaitForAsync("DungeonChestsWon");
            Assert.Equal((90, 2, leader.Id, 0, 3, hero.Id, 0, 3), (won.Int(), (int)won.Byte(), won.Long(), won.Int(), won.Int(), won.Long(), won.Int(), won.Int()));

            Assert.Equal((3, 3), await RunAsync(3));
            Assert.Equal((5, 5), await RunAsync(5));
            await client.SayAsync("LadderPageRequest", WorldChannel, new WireWriter().Byte(0).Int(90).Int(0).ToArray());
            WireReader page = await client.WaitForAsync("LadderPage");
            ProtoReader all = new(page.Block()), own = new(page.Block());
            Assert.Equal((2L, 1, 1), (all.Number(2), all.Messages(4).Count(), own.Messages(4).Count()));

            async Task<(long, int, int)> DoneAsync() => await client.WaitForAsync("DungeonsDone") is var body ? (body.Long(), (int)body.Short(), body.Int()) : default;
            async Task<(long, int, int)> RecordAsync() => await client.WaitForAsync("DungeonRecord") is var body ? (body.Long(), body.Int(), body.Int()) : default;
        }
    }

    [Fact]
    public async Task A_hero_with_another_build_or_level_is_still_the_same_company()
    {
        if (MapTests.Client is not { } folder)
            return;
        _server.UseClient(folder);
        WakfuCharacter leader = Keep("Belnador", 8), hero = Keep("Tilvena", 9);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(leader.Id).LongText(leader.Name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(hero.Id).ToArray());
            Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
            WakfuConnection side = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == leader.Id);
            var dungeons = _server.Parts.Population.Monsters!.Dungeons!;
            await _server.World.TravelAsync(side, dungeons.PlanOf(1086)!.Door!.Value, 3, competitive: true);
            Assert.Equal((true, false, 3), (side.Run!.Competitive, side.Run.Unranked, side.Run.Level));    // both have been lowered to level 20
        }
    }

    private static readonly Place Here = new(527, 8, 53, 0);

    private WakfuCharacter Keep(string name, int breed) =>
        _store.Add(new WakfuCharacter(0, 3, name, breed, [1, 2], Here) { IsNew = false, Experience = Experience.Of(100) })!;

    private DungeonFeat Add(int stasis, int turns, params FeatMember[] members) =>
        _store.Storage.Feats.Add(new DungeonFeat(0, Ladder, stasis, DateTimeOffset.UtcNow, turns, 2, members));

    private static FeatMember Other(int id) => new(1000 + id, 90, 0, 1, 0, $"Other-{id}");

    [Fact]
    public async Task The_harder_and_the_faster_go_first_and_each_player_counts_once()
    {
        long staff = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, staff, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        var me = new FeatMember(id, staff, 0, 8, 1, "Belnador");
        DungeonFeat slow = Add(5, 20, me, Other(1)), fast = Add(5, 10, me, Other(2)), hard = Add(6, 30, Other(1), Other(3));
        Add(4, 1, me);                                   // nobody's best: it is in no ladder
        for (int more = 10; more < 20; more++)
            Add(2, more, Other(more));

        Assert.Equal([hard.Id, fast.Id, slow.Id], _store.Storage.Feats.Of(Ladder, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1)).Take(3).Select(each => each.Id));
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            WireReader done = await client.WaitForAsync("DungeonsDone");
            Assert.Equal((id, 1, Ladder), (done.Long(), (int)done.Short(), done.Int()));

            async Task<(ProtoReader Page, ProtoReader Own)> AskAsync(int start)
            {
                await client.SayAsync("LadderPageRequest", WorldChannel, new WireWriter().Byte((int)LadderTime.ThisMonth).Int(Ladder).Int(start).ToArray());
                WireReader page = await client.WaitForAsync("LadderPage");
                return (new ProtoReader(page.Block()), new ProtoReader(page.Block()));
            }

            (ProtoReader first, ProtoReader own) = await AskAsync(0);
            Assert.Equal((0L, 14L), (first.Number(1) ?? 0, first.Number(2) ?? 0));      // four in two teams, and ten alone
            Assert.Equal(10, first.Messages(4).Count());
            Assert.Equal(2, Assert.Single(own.Messages(4)).Number(1));                 // third, for the harder ones are two
            (ProtoReader second, _) = await AskAsync(12);
            Assert.Equal((12L, 2), (second.Number(1), second.Messages(4).Count()));

            await client.SayAsync("LadderSearchRequest", WorldChannel, new WireWriter().Byte((int)LadderTime.AllTime).Int(Ladder).LongText("other-3").ToArray());
            Assert.Equal(1003, (await client.WaitForAsync("PlayerLadder")).Long());
            await client.SayAsync("LadderSearchRequest", WorldChannel, new WireWriter().Byte((int)LadderTime.LastMonth).Int(Ladder).LongText("other-3").ToArray());
            Assert.Equal(0, (await client.WaitForAsync("PlayerLadder")).Long());
        }
    }
}
