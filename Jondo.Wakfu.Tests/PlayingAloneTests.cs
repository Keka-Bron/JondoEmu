using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Ladders;
using Jondo.Wakfu.Server.Shop;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What makes a server of a few people easier to play: all of it off by default, and chosen by who runs it.</summary>
public sealed class PlayingAloneTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Tears = -1574;
    private readonly CharacterStore _store = new();
    private readonly LaterClock _clock = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _said = new();
    private WakfuServer _server = null!;
    private WakfuRules _rules = new();

    public Task InitializeAsync()
    {
        var shop = new ShopWallet(_store.Connection, simulateReloads: true);
        _server = new WakfuServer(new WakfuSettings { Port = 0, Rules = () => _rules, Store = shop }, new FakeAccounts(), _store.Storage, _said.Enqueue, _clock);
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

    private async Task<(FakeClient Client, WakfuConnection Side)> EnterAsync(string account = "one", string name = "Belnador", Place? at = null)
    {
        long id = (_store.Of(account.Length).FirstOrDefault(each => each.Name == name)
            ?? _store.Add(new WakfuCharacter(0, account.Length, name, 8, [1, 2], at ?? new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(40) })!).Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, account);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettleAsync(client);
        return (client, _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id));
    }

    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    private static async Task SayAsync(FakeClient client, string text)
    {
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(text).ToArray());
        await SettleAsync(client);
    }

    [Fact]
    public void All_is_as_in_the_game_until_somebody_changes_it()
    {
        var rules = new WakfuRules();
        Assert.Equal((100, false, false, false), (rules.GatheringSpeedPercent, rules.OgrestCalm, rules.RegenerationPotion, rules.EasierCollaboration));
        Assert.Equal([3000, 6000, 1500, 300], new[] { 100, 50, 200, 1000 }.Select(speed => WakfuRules.At(3000, speed)));
        Assert.Equal((WakfuRules.SlowestGathering, WakfuRules.FastestGathering),
            (new WakfuRules { GatheringSpeedPercent = 0 }.Sound().GatheringSpeedPercent, new WakfuRules { GatheringSpeedPercent = 99999 }.Sound().GatheringSpeedPercent));
    }

    [Fact]
    public async Task Ogrest_is_calm_while_the_server_says_so()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, _) = await EnterAsync();
        using (client)
        {
            async Task<long> BarAsync()
            {
                await client.SayAsync("ProgrestRequest", WorldChannel, new WireWriter().Byte(2).Int(131).ToArray());
                WireReader bar = await client.WaitForAsync("ProgrestBar");
                Assert.Equal(131, bar.Int());
                return bar.Long();
            }

            Assert.Equal(0, await BarAsync());
            Assert.False(_server.Parts.Quests.Calm(_clock.GetUtcNow()));
            _rules = new WakfuRules { OgrestCalm = true };
            Assert.Equal(SqliteFeats.Target, await BarAsync());
            Assert.True(_server.Parts.Quests.Calm(_clock.GetUtcNow()));
            Assert.Contains(_server.ChallengeLands("en"), each => each.Challenges.Any(one => one.Id == Tears));      // the staff can begin it at any time
        }
    }

    /// <summary>One for each account, that is not spent, and with it nobody comes back weak from the dead.</summary>
    [Fact]
    public async Task The_endless_potion_is_given_once_and_keeps_the_weakness_away()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync();
        using (client)
            Assert.Equal(0, side.Belongings!.Count(DeathHandler.EndlessPotion));
        while (_server.Parts.Population.Everybody().Any())
            await Task.Delay(20);

        _rules = new WakfuRules { RegenerationPotion = true };
        foreach (string name in new[] { "Belnador", "Belnador", "Toralin" })
        {
            (client, side) = await EnterAsync(name: name);
            using (client)
            {
                Assert.Equal(1, side.Belongings!.Count(DeathHandler.EndlessPotion));
                if (name == "Toralin")
                {
                    MonsterArea area = new(527, side.Character!.Place.X, side.Character.Place.Y, 1, 1, [Monster.All(MapTests.Client).Values.First(kind => kind.MinLevel is > 0 and < 5).Id]);
                    MonsterGroup group = (await _server.Parts.Population.Monsters!.BringAsync(area))[0];
                    await client.SayAsync("FightWithActorRequest", WorldChannel, new WireWriter().Long(group.Monsters[0].Id).Bool(false).ToArray());
                    await client.WaitForAsync("FightCreationEnd");
                    await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
                    await client.WaitForAsync("FightReport");
                    await client.SayAsync("FightLeft", WorldChannel, []);
                    await client.WaitForAsync("Dead");
                    await client.SayAsync("RespawnRequest", WorldChannel, []);
                    await client.WaitForAsync("Dead");
                    await SettleAsync(client);
                    Assert.False(side.States.ContainsKey(DeathHandler.Weakness));
                    Assert.Equal(1, side.Belongings!.Count(DeathHandler.EndlessPotion));
                }
            }

            while (_server.Parts.Population.Everybody().Any())
                await Task.Delay(20);
        }
    }

    [Fact]
    public async Task The_staff_begins_the_challenge_that_it_names()
    {
        if (MapTests.Client is null)
            return;
        const int land = 300;
        Place place = _server.Parts.Population.Monsters!.Territories!.Of(527).Single(each => each.Protector.Id == land).Ground[0];
        (FakeClient other, _) = await EnterAsync(at: place);
        IReadOnlyList<ChallengeChoice> all = _server.ChallengeLands("en").Single(each => each.Id == land).Challenges;
        Assert.True(all.Count > 3);
        using (other)
        {
            await SayAsync(other, ".challenge 2");
            Assert.NotEqual(all[1].Id, _server.Challenges.RunningIn(land));
        }

        (FakeClient staff, _) = await EnterAsync(FakeAccounts.Staff, "Quenaris", place);
        using (staff)
        {
            await SayAsync(staff, ".challenge 2");
            Assert.True(all[1].Id == _server.Challenges.RunningIn(land), string.Join(" | ", _said.TakeLast(5)));
            ChallengeChoice named = all.First(each => each != all[1] && all.Count(one => one.Name.StartsWith(each.Name, StringComparison.OrdinalIgnoreCase)) == 1);
            await SayAsync(staff, ".challenge " + named.Name.ToUpperInvariant());
            Assert.Equal(named.Id, _server.Challenges.RunningIn(land));
            await SayAsync(staff, ".challenge 999");
            Assert.Equal(named.Id, _server.Challenges.RunningIn(land));
        }

        Assert.False(await _server.BeginChallengeAsync(land, 123456789));
        Assert.True(await _server.BeginChallengeAsync(land, all[0].Id));
    }

    /// <summary>It waits among the gifts of the account, whoever of it comes and whether it is there or not, and the shop does not have to be open.</summary>
    [Fact]
    public async Task What_the_server_sends_waits_among_the_gifts()
    {
        if (MapTests.Client is null)
            return;
        const int item = DeathHandler.EndlessPotion;
        string name = _server.ItemsCalled($"{item}", "en").Single().Name;
        Assert.Contains((item, name), _server.ItemsCalled(name.ToUpperInvariant(), "en"));
        Assert.Empty(_server.ItemsCalled("there is nothing called so", "en"));
        Assert.Empty(_server.ItemsCalled("", "en"));
        Assert.False(await _server.SendGiftAsync(3, 999999999, 1));
        Assert.True(await _server.SendGiftAsync(3, item, 2));
        (FakeClient client, WakfuConnection side) = await EnterAsync();
        using (client)
        {
            Assert.Equal(3, _server.AccountOf("belnador"));
            Assert.Null(_server.AccountOf("Nobody"));
            Assert.True(await _server.SendGiftAsync(3, item, 5));
            string list = Shown(await client.WaitForAsync("GiftList"));      // with the one that came while nobody was there
            Assert.Equal(2, list.Split($"{item} ").Length - 1);
            Assert.Equal(0, side.Belongings!.Count(item));
        }

        static string Shown(WireReader list)
        {
            var text = new System.Text.StringBuilder();
            for (int left = list.Short(); left > 0; left--)
            {
                Assert.NotEmpty(list.Text());
                Assert.NotEmpty(list.Text());
                for (int things = list.Short(); things > 0; things--)
                    text.Append(list.Text()).Append(':').Append(list.Int()).Append(" x").Append((int)list.Short()).Append(' ');
            }

            return text.ToString();
        }
    }
}
