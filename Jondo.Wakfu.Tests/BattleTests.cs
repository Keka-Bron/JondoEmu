using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Battles;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Prizes;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The battles of the nations for the territories.</summary>
public sealed class BattleTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long World = 504;

    private readonly CharacterStore _store = new();
    private readonly HandClock _clock = new() { Ahead = TimeSpan.FromHours(12) - DateTime.Now.TimeOfDay }; // far from the battles of each day, at 21:00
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
    public void The_client_says_which_territories_are_fought_for_and_how()
    {
        if (MapTests.Client is not { } client)
            return;
        IReadOnlyList<BattleTerritory> all = BattleTerritory.All(client);
        Assert.True(all.Count > 40);
        Assert.All(all.Where(each => each.Fields.Count > 0), each =>
        {
            Assert.Equal([BattleKind.Escort, BattleKind.Flowers, BattleKind.Brawl], each.Fields.Select(field => field.Kind).Order());
            Assert.NotEmpty(each.Levels);
        });
        HashSet<int> places = [.. Protector.All(client).Select(protector => protector.Zone)];
        Assert.True(all.Count(each => places.Contains(each.Place)) > 40, "most have somebody who looks after them");
    }

    [Theory]
    [InlineData(BattleKind.Escort)]
    [InlineData(BattleKind.Flowers)]
    [InlineData(BattleKind.Brawl)]
    public async Task A_citizen_goes_into_a_battle_and_out_of_its_camp(BattleKind kind)
    {
        if (MapTests.Client is not { } folder)
            return;
        WorldElement entrance = new WorldElements(folder).Of(World).Values.First(element => element.Kind == ElementKind.BattleEntrance);
        Place beside = new WorldMaps(folder).Nearest(World, entrance.X, entrance.Y + 1, 2)!.Value;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], beside) { IsNew = false, Nation = 31, Experience = 90_000_000 })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".battle {(int)kind}").ToArray());
            await _clock.UntilAsync(client.WaitForAsync("BattleBegins"), TimeSpan.FromSeconds(1));
            await client.WaitForAsync("BattleHere");
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(entrance.Id).Short(0).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("BattleJoined");
            await client.WaitForAsync("WorldEffect");
            await client.WaitForAsync("ActorSpawnPhase");

            Place inside = _store.Storage.Characters.Find(id)!.Place;
            WorldElement door = new WorldElements(folder).Of(inside.World).Values.Where(element => element.Parameter is "1339" or "1340")
                .MinBy(element => Math.Abs(element.X - inside.X) + Math.Abs(element.Y - inside.Y))!;
            Place atIt = new WorldMaps(folder).Nearest(inside.World, door.X + Math.Sign(inside.X - door.X), door.Y + Math.Sign(inside.Y - door.Y), 1)!.Value;
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {atIt.World} {atIt.X} {atIt.Y}").ToArray());
            await client.WaitForAsync("ActorTeleport");
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(door.Id).Short(0).ToArray());
            WireReader out1 = await client.WaitForAsync("ActorTeleport");
            Assert.Equal(id, out1.Long());
            (int x, int y) = (out1.Int(), out1.Int());
            Assert.True(Math.Abs(x - door.X) + Math.Abs(y - door.Y) <= 4 && (x, y) != (atIt.X, atIt.Y), "through the door");

            await client.SayAsync("BattleLeaveRequest", WorldChannel, []);
            await client.WaitForAsync("EnterWorld");
            Assert.Equal(World, _store.Storage.Characters.Find(id)!.Place.World);
        }
    }

    [Fact]
    public async Task Those_who_attack_and_make_more_points_take_the_territory()
    {
        if (MapTests.Client is not { } folder)
            return;
        WorldElement entrance = new WorldElements(folder).Of(World).Values.First(element => element.Kind == ElementKind.BattleEntrance);
        Place beside = new WorldMaps(folder).Nearest(World, entrance.X, entrance.Y + 1, 2)!.Value;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], beside) { IsNew = false, Nation = 30, Experience = 90_000_000 })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            int merit = _store.Storage.Nations.ScoresOf(id).GetValueOrDefault(30);
            Task Says(string text) => client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(text).ToArray());
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await Says($".battle {(int)BattleKind.Brawl}");
            await _clock.UntilAsync(client.WaitForAsync("BattleBegins"), TimeSpan.FromSeconds(1));
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(entrance.Id).Short(0).ToArray());
            await client.WaitForAsync("BattleJoined");
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("WorldEffect");

            long field = _store.Storage.Characters.Find(id)!.Place.World;
            WorldElement depot = new WorldElements(folder).Of(field).Values.First(element => element.Parameter == "1464");
            await Says($".goto {field} {depot.X} {depot.Y + 1}");
            await client.WaitForAsync("ActorTeleport");
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(depot.Id).Short(0).ToArray());
            await Says(".battle 0");
            Task<WireReader> over = client.WaitForAsync("BattleOver");
            await _clock.UntilAsync(over, TimeSpan.FromSeconds(1));
            Assert.Equal(40, (await over).Long());               // the points of the depot: its client gives the mark by them
            Assert.Equal(merit + 200, _store.Storage.Nations.ScoresOf(id).GetValueOrDefault(30));      // the law of conquest (36), which is always in force
        }

        Assert.Equal(30, Assert.Single(_store.Storage.Nations.Conquests()).Value);
        Assert.Empty(_store.Storage.Prizes.Of(id));              // a stage below the first chest
    }

    /// <summary>What players have been shown by the game at the end of a battle; the brackets change only which chest it is.</summary>
    [Theory]
    [InlineData(230, 1300, true, 27991, 2_800, 2_240)]
    [InlineData(140, 1300, true, 24749, 2_800, 2_240)]
    [InlineData(245, 700, true, 32329, 2_000, 1_680)]
    [InlineData(110, 700, false, 24743, 1_000, 720)]
    public void The_prizes_are_those_the_game_gives(int bracket, int score, bool won, int chest, int merit, int orbs)
    {
        Prize prize = BattlePrizes.For(bracket, 7, new BattlePlayer(5, 0, 30) { Score = score, Level = 245 }, won);
        Assert.Equal((chest, 2), Assert.Single(prize.Items));
        Assert.Equal((merit, orbs), (prize.Merit, prize.Orbs));
        if (score == 1300)
            Assert.Equal(int.MaxValue, prize.Experience);                    // the client cannot tell more
        foreach (int less in new[] { 50, 300 })                              // each mark is worth less than the one above, and a defeat less than a victory
        {
            Prize low = BattlePrizes.For(bracket, 7, new BattlePlayer(5, 0, 30) { Score = less, Level = 245 }, won), lost = BattlePrizes.For(bracket, 7, new BattlePlayer(5, 0, 30) { Score = less, Level = 245 }, false);
            Assert.True(low.Merit < prize.Merit && low.Orbs < prize.Orbs && low.Experience <= prize.Experience);
            Assert.True(lost.Merit > 0 && lost.Merit <= low.Merit && lost.Orbs <= low.Orbs && lost.Experience <= low.Experience);
        }
    }

    /// <summary>The prizes are for those who are there when it ends: who has left gets none, and who was cut off and is back by then does.</summary>
    [Theory]
    [InlineData("stays", true)]
    [InlineData("leaves", false)]
    [InlineData("is cut off", false)]
    [InlineData("comes back", true)]
    public async Task Only_who_is_there_until_the_end_gets_a_prize(string what, bool paid)
    {
        if (MapTests.Client is not { } folder)
            return;
        WorldElement entrance = new WorldElements(folder).Of(World).Values.First(element => element.Kind == ElementKind.BattleEntrance);
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new WorldMaps(folder).Nearest(World, entrance.X, entrance.Y + 1, 2)!.Value)
            { IsNew = false, Nation = 30, Experience = 90_000_000 })!.Id;
        FakeClient client = await ComeAsync();
        try
        {
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".battle {(int)BattleKind.Brawl}").ToArray());
            await _clock.UntilAsync(client.WaitForAsync("BattleBegins"), TimeSpan.FromSeconds(1));
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(entrance.Id).Short(0).ToArray());
            await client.WaitForAsync("BattleJoined");
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("WorldEffect");
            WakfuConnection player = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            for (int fight = 0; fight < 3; fight++)              // 20 points each, and the first chest is for 50
                await _server.Parts.Warfare.FoughtAsync([player], []);
            if (what == "leaves")
            {
                await client.SayAsync("BattleLeaveRequest", WorldChannel, []);
                await client.WaitForAsync("EnterWorld");
                await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
                await client.WaitForAsync("ActorSpawnPhase");
            }
            else if (what != "stays")
            {
                client.Dispose();
                while (_server.Parts.Population.Everybody().Any(each => each.Character?.Id == id))
                    await Task.Delay(20);
                if (what == "comes back")
                {
                    client = await ComeAsync();
                    Assert.Equal(1219, _store.Storage.Characters.Find(id)!.Place.World);       // in its camp, and not put out of the field
                }
            }

            _clock.Ahead += BattleHandler.Lasts;
            for (int second = 0; second < 5; second++)
            {
                _clock.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(50);
            }
        }
        finally
        {
            client.Dispose();
        }

        Assert.Equal(paid ? 1 : 0, _store.Storage.Prizes.Of(id).Count);

        async Task<FakeClient> ComeAsync()
        {
            (FakeClient comes, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
            await comes.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await comes.WaitForAsync("EnterWorld");
            await comes.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await comes.WaitForAsync("ActorSpawnPhase");
            return comes;
        }
    }

    /// <summary>Whoever attacks a chief of the militia is heard of by all in the battle, with where it is.</summary>
    [Fact]
    public async Task An_attack_on_a_chief_of_the_militia_is_told_to_all_in_the_battle()
    {
        if (MapTests.Client is not { } folder)
            return;
        WorldElement entrance = new WorldElements(folder).Of(World).Values.First(element => element.Kind == ElementKind.BattleEntrance);
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new WorldMaps(folder).Nearest(World, entrance.X, entrance.Y + 1, 2)!.Value)
            { IsNew = false, Nation = 30, Experience = 90_000_000 })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".battle {(int)BattleKind.Escort}").ToArray());
            await _clock.UntilAsync(client.WaitForAsync("BattleBegins"), TimeSpan.FromSeconds(1));
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(entrance.Id).Short(0).ToArray());
            await client.WaitForAsync("BattleJoined");
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("WorldEffect");

            const int supply = 694, scene = 2311, comes = 19208, attacked = 19406, attackers = 0, defenders = 1;
            WakfuConnection player = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            var supplies = new Server.Crafts.GrowingResource(Resource.All(folder)[supply], player.Character!.Place, Resource.Taken);
            for (int time = 0; time < 2; time++)                 // ten of them bring the first chief
                await _server.Parts.Warfare.CollectedAsync(player, supplies);
            WireReader came = await MomentAsync(comes);
            (long chief, long side) = (came.Long(), came.Long());
            MonsterGroup group = _server.Parts.Population.Monsters!.With(player.Character.Place, fighting: true).Single(each => each.Id == chief);
            await _server.Parts.Fights.Begun(group);
            WireReader told = await MomentAsync(attacked);
            Assert.Equal(side == attackers ? defenders : attackers, told.Long());      // the scene says whose the chief is by who attacks it
            long where = told.Long();
            var cell = ((int)((where >> 28 & 262143) - 131071), (int)((where >> 10 & 262143) - 131071));
            Assert.Equal((group.Monsters[0].Place.X, group.Monsters[0].Place.Y), cell);

            async Task<WireReader> MomentAsync(int moment)
            {
                while (true)
                {
                    WireReader heard = await client.WaitForAsync("SceneMoment");
                    heard.Bool();
                    if ((heard.Int(), heard.Int()) == (moment, scene) && heard.Byte() > 0)
                        return heard;
                }
            }
        }
    }

    [Theory]
    [InlineData(49, 0, 0)]
    [InlineData(50, 24369, 1)]
    [InlineData(1300, 24372, 4)]
    public async Task A_better_mark_gives_a_better_chest_and_more_of_all_that_the_client_promises(int score, int chest, int times)
    {
        const int level = 90;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Nation = 30, Experience = Experience.Of(level) })!.Id;
        Prize prize = BattlePrizes.For(80, 7, new BattlePlayer(id, 0, 30) { Score = score, Level = level }, won: true);
        Assert.Equal(times > 0 ? [(chest, 2)] : [], prize.Items);
        Assert.Equal(times == 0, prize.IsEmpty);
        if (times == 0)
            return;
        Prize one = BattlePrizes.For(80, 7, new BattlePlayer(id, 0, 30) { Score = 50, Level = level }, won: true);
        Assert.Equal(one.Orbs * times, prize.Orbs);
        Assert.True(prize.Merit > 0 && prize.Orbs > 0 && prize.Experience > 0);

        // It waits as it is, and all of it comes with the button that takes everything.
        _store.Storage.Prizes.Add(prize);
        Assert.Equal((prize.Merit, prize.Orbs, prize.Experience), Assert.Single(_store.Storage.Prizes.Of(id)) is var kept ? (kept.Merit, kept.Orbs, kept.Experience) : default);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("PrizesRequest", WorldChannel, new WireWriter().Long(id).Int(0).Int(0).ToArray());
            await client.WaitForAsync("PrizesWaiting");
        }

        Assert.Empty(_store.Storage.Prizes.Of(id));
        Assert.Equal(prize.Orbs, _store.Storage.Items.Orbs(id));
        Assert.Equal(prize.Merit, _store.Storage.Pacts.Ladder().Single(each => each.Character == id).Merit);
        Assert.Equal(Experience.Of(level) + prize.Experience, _store.Storage.Characters.Find(id)!.Experience);
    }
}
