using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>A player plays one of its heroes instead of the one it was playing, and goes back.</summary>
public sealed partial class HeroTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long Player = 3, Neighbour = 5;
    private const int Errand = 4242, WhoPart = 0;

    private static readonly Place Here = new(527, 8, 53, 0);

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;
    private WakfuRules _rules = new();
    private long _first, _hero, _other;

    public Task InitializeAsync()
    {
        _first = Keep(Player, "Belnador", 8, 100_000, Here);
        _hero = Keep(Player, "Tilvena", 9, 50_000, Here with { World = 1071 });
        _other = Keep(Neighbour, "Selmaris", 1, 0, Here);
        _store.Storage.Quests.Save(_hero, new QuestLog { Started = { [Errand] = 1 } });
        _store.Storage.Guilds.Save(new Guild(1, "The Loose Cogs", 7)
        {
            Ranks = [new(1, "Master", -1, 0), new(2, "Novice", 0, 1)], Members = [new(_hero, Player, "Tilvena", 1, 0, 0, 9, false)],
        });
        _server = new WakfuServer(new WakfuSettings { Port = 0, Rules = () => _rules }, new FakeAccounts(), _store.Storage, _ => { });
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

    private long Keep(long account, string name, int breed, long experience, Place place) =>
        _store.Add(new WakfuCharacter(0, account, name, breed, [1, 2], place) { IsNew = false, Experience = experience })!.Id;

    private async Task<FakeClient> EnterAsync(string login, long id, string name)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        await SettleAsync(client);
        return client;
    }

    /// <summary>Once this is answered, so is all that was said before.</summary>
    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    private async Task<FakeClient> EnterWithHeroAsync()
    {
        FakeClient client = await EnterAsync("one", _first, "Belnador");
        await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(_hero).ToArray());
        Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
        return client;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Grandmeow_exit_credits_each_eligible_hero_only_after_the_correct_scene(bool allReady)
    {
        if (MapTests.Client is null) return;
        long leader = Keep(Player, "Lanoria", 8, 100_000, new Place(312, 24, -10, -11));
        foreach (long id in new[] { leader, _first, _hero })
        {
            var log = new QuestLog { Started = { [5568] = 1 } };
            log.Goals.UnionWith([11508, 11509, 11510, 11511, 11512]);
            if (id != _hero || allReady) log.Goals.Add(11513);
            _store.Storage.Quests.Save(id, log);
        }

        using var client = await EnterAsync("one", leader, "Lanoria");
        foreach (long id in new[] { _first, _hero })
        {
            await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(id).ToArray());
            Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
        }
        await client.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(14514).Int(4769).Bool(false).Int(0).ToArray());
        var scene = await client.WaitForAsync("SceneMoment");
        Assert.False(scene.Bool());
        Assert.Equal((23928, 1340), (scene.Int(), scene.Int()));
        await client.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(23926).ToArray());
        await SettleAsync(client);
        foreach (long id in new[] { leader, _first, _hero })
        {
            var goals = _store.Storage.Quests.Of(id).Goals;
            Assert.Equal(id != _hero || allReady, goals.Contains(11514));
            Assert.DoesNotContain(11515, goals);
        }

        await client.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(23928).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawn");
        await SettleAsync(client);
        foreach (long id in new[] { leader, _first, _hero })
            Assert.Equal(id != _hero || allReady, _store.Storage.Quests.Of(id).Goals.Contains(11515));

        var goultard = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
            .Single(pair => pair.Item.World == 527 && pair.Item.Kind == 4688);
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - goultard.Index).Long(1).ToArray());
        Assert.Equal(7129, (await client.WaitForAsync("DialogOpen")).Int());
        int[] replies = [allReady ? 15226 : 15227, 15228, 15229, 15230, 15231, allReady ? 15232 : 15233, 15234, 15235, 15236];
        var before = _store.Of(Player).ToDictionary(c => c.Id, c => c.Experience);
        foreach (var (index, reply) in replies.Index())
        {
            foreach (long id in before.Keys)
                Assert.False(_store.Storage.Quests.Of(id).Finished.ContainsKey(5568));
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(7129 + index).Int(reply).ToArray());
            Assert.Equal(reply == 15236 ? DialogStep.End : 7130 + index, (await client.WaitForAsync("DialogStep")).Int());
        }
        await SettleAsync(client);
        foreach (var character in _store.Of(Player))
        {
            bool eligible = character.Id != _hero || allReady;
            Assert.Equal(eligible, _store.Storage.Quests.Of(character.Id).Finished.ContainsKey(5568));
            Assert.Equal(eligible, character.Experience > before[character.Id]);
        }
        var paid = _store.Of(Player).ToDictionary(c => c.Id, c => c.Experience);
        await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(7137).Int(15236).ToArray());
        await SettleAsync(client);
        client.Dispose();
        for (int wait = 0; wait < 100 && _server.Parts.Population.Everybody().Any(each => each.Account?.Id == Player); wait++)
            await Task.Delay(20);
        using var back = await EnterAsync("one", leader, "Lanoria");
        foreach (var character in _store.Of(Player))
        {
            bool eligible = character.Id != _hero || allReady;
            Assert.Equal(eligible, _store.Storage.Quests.Of(character.Id).Finished.ContainsKey(5568));
            Assert.Equal(paid[character.Id], character.Experience);
            // Client reward 10366 (35,000 fixed XP). Tilvena has two higher-level characters on the account.
            long expected = character.Id == _hero ? (allReady ? 3 * 40_383 : 0) : 40_383;
            Assert.Equal(expected, character.Experience - before[character.Id]);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1721)]
    [InlineData(1695)]
    [InlineData(1708)]
    [InlineData(5568)]
    public async Task Astrub_tour_restores_party_history_before_Goultards_reply(int missing)
    {
        if (MapTests.Client is null) return;
        long leader = Keep(Player, "Lanoria", 8, 100_000, new Place(527, 12, 156, 0));
        long[] party = [leader, _first, _hero];
        foreach (long id in party)
        {
            var log = new QuestLog();
            _store.Save(Kept(id) with { Experience = Server.Data.Experience.Of(35) });
            if (id != _hero || missing != 5568) log.Finished[5568] = 1;
            foreach (int previous in new[] { 1721, 1695, 1708 })
                if (id != _hero || previous != missing)
                    log.Finished[previous == 1721 && id == _first ? 1726 : previous] = 2;
            _store.Storage.Quests.Save(id, log);
        }
        using var client = await EnterAsync("one", leader, "Lanoria");
        foreach (long id in party.Skip(1))
        {
            await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(id).ToArray());
            Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
        }
        await SettleAsync(client);
        foreach (long id in party)
        {
            var log = _store.Storage.Quests.Of(id);
            if (id == _hero && missing == 5568)
            {
                Assert.DoesNotContain(5569, log.Started.Keys);
                continue;
            }
            Assert.Contains(5569, log.Started.Keys);
            foreach (var (quest, goal) in new[] { (1721, 11516), (1695, 11517), (1708, 11518) })
                Assert.Equal(id != _hero || quest != missing, log.Goals.Contains(goal));
            Assert.DoesNotContain(11519, log.Goals);
        }
        var goultard = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
            .Single(pair => pair.Item.World == 527 && pair.Item.Kind == 4688);
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - goultard.Index).Long(1).ToArray());
        Assert.Equal(7142, (await client.WaitForAsync("DialogOpen")).Int());
        long before = _store.Storage.Items.Kamas(Player);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(7142).Int(15246).ToArray());
            await SettleAsync(client);
            CheckRewards();
        }
        client.Dispose();
        for (int wait = 0; wait < 100 && _server.Parts.Population.Everybody().Any(each => each.Account?.Id == Player); wait++)
            await Task.Delay(20);
        using var back = await EnterAsync("one", leader, "Lanoria");
        CheckRewards();

        void CheckRewards()
        {
            foreach (long id in party)
            {
                bool eligible = id != _hero || missing == 0;
                Assert.Equal(eligible, _store.Storage.Quests.Of(id).Finished.ContainsKey(5569));
                Assert.Equal(Server.Data.Experience.Of(35) + (eligible ? 57_690 : 0), Kept(id).Experience);
            }
            Assert.Equal(before + 500, _store.Storage.Items.Kamas(Player));
            // The permit goes in shared storage but reward 10402 is per character.
            Assert.Equal(missing == 0 ? 3 : 2, Of(Player).Belongings!.Count(32777));
        }
    }

    [Fact]
    public async Task Astrub_tour_waits_for_the_party_to_reach_Astrub()
    {
        if (MapTests.Client is null) return;
        _store.Save(Kept(_first) with { Place = new Place(1094, -18, -91, 30) });
        _store.Save(Kept(_hero) with { Place = Here });
        _store.Storage.Quests.Save(_hero, new QuestLog { Finished = { [5568] = 1 } });
        using var client = await EnterWithHeroAsync();
        await SettleAsync(client);
        Assert.DoesNotContain(5569, _store.Storage.Quests.Of(_hero).Started.Keys);
    }

    /// <summary>Who comes into the game has with it the heroes it had when it left, told as when they were taken along, and none that it had left.</summary>
    [Fact]
    public async Task The_heroes_one_had_are_there_on_coming_back()
    {
        if (MapTests.Client is null)
            return;
        long third = Keep(Player, "Reselda", 7, 100_000, Here);
        using (FakeClient client = await EnterWithHeroAsync())
        {
            await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(third).ToArray());
            Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
        }

        await GoneAsync();
        using (FakeClient client = await EnterAsync("one", _first, "Belnador"))
        {
            Assert.Equal([_hero, third], With());
            Assert.Equal(2, client.Heard.Count(each => each.Name == "HeroInformation"));
            Assert.Contains(client.Heard, each => each.Name == "PartyUpdate");
            await client.SayAsync("PartyExcludeRequest", WorldChannel, new WireWriter().Long(0).Long(_hero).ToArray());
            await SettleAsync(client);
            Assert.Equal([third], With());
        }

        await GoneAsync();
        using (await EnterAsync("one", _first, "Belnador"))
            Assert.Equal([third], With());
        await GoneAsync();
        using (await EnterAsync("one", third, "Reselda"))           // the hero, played by itself, had nobody
            Assert.Empty(_server.Parts.Population.Everybody().Where(each => each.Character?.Id == third).SelectMany(_server.Parts.Fights.FollowersOf));

        long[] With() => [.. _server.Parts.Fights.FollowersOf(_server.Parts.Population.Everybody().Single(each => each.Character?.Id == _first)).Select(each => each.Id)];
        async Task GoneAsync()
        {
            for (int wait = 0; wait < 100 && _server.Parts.Population.Everybody().Any(each => each.Account?.Id == Player); wait++)
                await Task.Delay(20);
        }
    }

    /// <summary>One that was cut off with its player in a dungeon of a lower level is not of that level any more when it comes along again outside.</summary>
    [Fact]
    public async Task A_hero_that_was_lowered_has_its_own_level_again_when_it_comes_along()
    {
        if (MapTests.Client is null)
            return;
        var builds = _store.Storage.Builds;
        builds.Save(_hero, new Build(0, "Tilvena"));
        builds.Save(_hero, new Build(1, "") { Level = 20, IsFixed = true });
        builds.Use(_hero, 1);
        builds.Remember(_hero, 0);
        using FakeClient client = await EnterWithHeroAsync();
        await SettleAsync(client);
        Assert.Null(builds.Before(_hero));
        Assert.Equal(0, builds.Of(_hero).InUse);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Board_contracts_use_each_following_heros_level_and_journal(bool eligible)
    {
        if (MapTests.Client is null)
            return;
        const int contract = 2143;
        var leader = _store.Of(Player).Single(c => c.Id == _first);
        _store.Save(leader with { Place = new Place(527, 16, 47, 0) });
        if (!eligible)
            _store.Save(_store.Of(Player).Single(c => c.Id == _hero) with { Experience = 0 });
        long absent = Keep(Player, "Reselda", 8, 100_000, Here);
        using var client = await EnterWithHeroAsync();
        await client.SayAsync("QuestTakeRequest", WorldChannel, new WireWriter().Int(contract).Long(_first).Bool(true).ToArray());
        var received = new HashSet<long>();
        while (received.Count < (eligible ? 2 : 1))
        {
            var started = await client.WaitForAsync("QuestStarted");
            long who = started.Long();
            if (started.Int() == contract)
                Assert.True(received.Add(who));
        }
        await SettleAsync(client);
        Assert.Contains(_first, received);
        Assert.Equal(eligible, received.Contains(_hero));
        Assert.True(_store.Storage.Quests.Of(_first).Started.ContainsKey(contract));
        var journal = _store.Storage.Quests.Of(_hero);
        Assert.Equal(eligible, journal.Started.ContainsKey(contract));
        Assert.True(journal.Started.ContainsKey(Errand));
        Assert.False(_store.Storage.Quests.Of(absent).Started.ContainsKey(contract));
    }

    [Theory]
    [InlineData(21, true, true)]
    [InlineData(20, true, false)]
    [InlineData(21, false, false)]
    public async Task Hullcatz_departure_only_completes_ready_journals(int level, bool spokeInSewers, bool eligible)
    {
        if (MapTests.Client is null)
            return;
        foreach (long id in new[] { _first, _hero })
        {
            var who = _store.Of(Player).Single(c => c.Id == id);
            _store.Save(who with { Place = new Place(527, 108, -20, 0), Experience = Server.Data.Experience.Of(id == _first ? 21 : level) });
            var journal = new QuestLog { Started = { [2676] = 1 }, Finished = { [2170] = 1, [2675] = 1 },
                Goals = { 8330, 8331, 8332, 8333, 8334 } };
            if (id == _first || spokeInSewers)
                journal.Goals.Add(8336);
            _store.Storage.Quests.Save(id, journal);
        }
        using var client = await EnterWithHeroAsync();
        var skipper = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
            .Single(pair => pair.Item.World == 527 && pair.Item.Dialog == 1729);
        async Task OfferAsync()
        {
            await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - skipper.Index).Long(1).ToArray());
            Assert.Equal(1729, (await client.WaitForAsync("DialogOpen")).Int());
            await AnswerAsync(1729, 7990, 3206);
        }
        async Task AnswerAsync(int dialog, int reply, int next)
        {
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(dialog).Int(reply).ToArray());
            Assert.Equal(next, (await client.WaitForAsync("DialogStep")).Int());
        }

        await AnswerAsync(3206, 7954, DialogStep.End);
        await OfferAsync();
        await AnswerAsync(3206, 7955, DialogStep.End);
        await AnswerAsync(3206, 7954, DialogStep.End);
        await SettleAsync(client);
        Assert.False(_store.Storage.Quests.Of(_first).Finished.ContainsKey(2676));
        Assert.Equal(527, Of(Player).Character!.Place.World);
        await OfferAsync();
        await AnswerAsync(3206, 7954, DialogStep.End);
        await SettleAsync(client);
        Assert.True(_store.Storage.Quests.Of(_first).Finished.ContainsKey(2676));
        Assert.Equal(eligible, _store.Storage.Quests.Of(_hero).Finished.ContainsKey(2676));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_a_conversation_on_the_ship_completes_the_crossing_for_ready_heroes(bool ready)
    {
        if (MapTests.Client is null)
            return;
        foreach (long id in new[] { _first, _hero })
        {
            _store.Save(_store.Of(Player).Single(c => c.Id == id) with { Place = new Place(980, 3, -3, 0),
                Experience = Server.Data.Experience.Of(21) });
            if (id == _first || ready)
                _store.Storage.Quests.Save(id, new QuestLog { Started = { [2684] = 1 }, Finished = { [2676] = 1 } });
        }
        using var client = await EnterWithHeroAsync();
        var skipper = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
            .Single(pair => pair.Item.World == 980 && pair.Item.Dialog == 3212);
        async Task ReplyAsync()
        {
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(3212).Int(7974).ToArray());
            await SettleAsync(client);
        }
        await ReplyAsync();
        Assert.DoesNotContain(5305, _store.Storage.Quests.Of(_first).Goals);
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - skipper.Index).Long(1).ToArray());
        Assert.Equal(3212, (await client.WaitForAsync("DialogOpen")).Int());
        await ReplyAsync();
        Assert.Contains(2684, _store.Storage.Quests.Of(_first).Finished.Keys);
        Assert.Equal(ready, _store.Storage.Quests.Of(_hero).Finished.ContainsKey(2684));
        Assert.Equal(ready, _store.Storage.Quests.Of(_hero).Started.ContainsKey(2687));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Lachaise_requires_acceptance_and_a_report_from_the_party(bool returning)
    {
        if (MapTests.Client is null)
            return;
        var post = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
            .Single(pair => pair.Item.World == 527 && pair.Item.Kind == 4067);
        long[] party = [_first, _hero];
        foreach (long id in party)
        {
            _store.Save(_store.Of(Player).Single(c => c.Id == id) with { Place = new Place(527, 41, 87, 4),
                Experience = Server.Data.Experience.Of(42) });
            if (returning)
                _store.Storage.Quests.Save(id, new QuestLog { Started = { [2161] = 1 }, Finished = { [2160] = 1 },
                    Goals = { 4280 } });
        }
        using var client = await EnterWithHeroAsync();
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - post.Index).Long(1).ToArray());
        Assert.Equal(3617, (await client.WaitForAsync("DialogOpen")).Int());
        await Reply(3617, returning ? 15264 : 15263);
        Assert.Equal(returning ? 7153 : 7151, (await client.WaitForAsync("DialogStep")).Int());
        if (!returning)
        {
            await Reply(7151, 15261);
            Assert.Equal(7152, (await client.WaitForAsync("DialogStep")).Int());
        }
        await SettleAsync(client);
        foreach (long id in party)
        {
            var log = _store.Storage.Quests.Of(id);
            Assert.DoesNotContain(2161, log.Finished.Keys);
            if (!returning)
                Assert.DoesNotContain(2160, log.Started.Keys);
        }
        await Reply(returning ? 7153 : 7152, returning ? 15265 : 15262);
        await SettleAsync(client);
        foreach (long id in party)
        {
            var log = _store.Storage.Quests.Of(id);
            if (returning)
                Assert.Contains(2161, log.Finished.Keys);
            else
                Assert.Contains(2160, log.Started.Keys);
        }

        async Task Reply(int dialog, int reply) =>
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(dialog).Int(reply).ToArray());
    }

    [Fact]
    public async Task Astrub_croupier_uses_only_the_selected_active_heros_tokens_and_bag()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int tokens = 12686, feather = 12827, exchange = 10176;
        const long element = 34600;
        int machine = int.Parse(new Server.Data.WorldElements(folder).Of(527)[element].Parameter);
        var here = new Place(527, 0, 27, 0);
        _store.Save(_store.Of(Player).Single(c => c.Id == _first) with { Place = here });
        long absent = Keep(Player, "Reselda", 8, 100_000, here);
        using var client = await EnterWithHeroAsync();
        var owner = Of(Player);
        var hero = Assert.Single(_server.Parts.Quests.HeroesOf(owner));
        var inactive = _store.Of(Player).Single(c => c.Id == absent);
        foreach (var character in new[] { owner.Character!, hero, inactive, _store.Of(Neighbour).Single() })
        {
            (character.Id == _first ? owner.Belongings! : _server.Items.Of(character)!).Add(tokens, 31, out int left);
            Assert.Equal(0, left);
        }

        async Task BuyAsync(long id)
        {
            await client.SayAsync("MachineExchangeRequest", WorldChannel,
                new WireWriter().Int(machine).Long(element).Int(exchange).Short(1).Long(id).ToArray());
            await SettleAsync(client);
        }

        await BuyAsync(absent);
        await BuyAsync(_other);
        await BuyAsync(_hero);
        await BuyAsync(_hero); // the remaining tokens cannot come from the leader
        foreach (var character in new[] { owner.Character!, hero, inactive, _store.Of(Neighbour).Single() })
        {
            var bag = _server.Items.Of(character)!;
            Assert.Equal(character.Id == _hero ? 1 : 31, bag.Count(tokens));
            Assert.Equal(character.Id == _hero ? 1 : 0, bag.Count(feather));
        }
    }

    [Fact]
    public async Task Piokito_supplies_five_handles_once_for_the_shared_delivery()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var client = await EnterWithHeroAsync();
        var owner = Of(Player);
        var handler = _server.Parts.Quests;
        var hero = Assert.Single(handler.HeroesOf(owner));
        var recipe = Server.Data.Recipe.All(folder)[3599];
        var book = handler.Book!;
        Assert.DoesNotContain(6504, book.Content.Ends.Keys);
        Assert.Contains(4078, book.ByQuest[2017]);
        var delivery = Server.World.NpcContent.Load(new Server.WakfuSettings().ContentFolder).Deeds[6504];
        Assert.Equal(5, delivery.Takes[18782]);
        Assert.Contains(4083, delivery.Goals);
        await handler.RepliedAsync(owner, 6502);
        Assert.DoesNotContain(2017, handler.LogOf(_first).Started.Keys);
        await handler.RepliedAsync(owner, 6503);
        await handler.RepliedAsync(owner, 6503);
        foreach (long id in new[] { _first, _hero })
            Assert.Contains(2017, handler.LogOf(id).Started.Keys);
        foreach (var (wood, quantity) in recipe.Ingredients)
        {
            Assert.Equal(5 * quantity, owner.Belongings!.Count(wood));
            Assert.Equal(0, _server.Items.Of(hero)!.Count(wood));
        }
    }

    [Fact]
    public async Task Airynas_pupil_fights_alone_but_the_party_learns_together()
    {
        if (MapTests.Client is null)
            return;
        long[] team = [_first, _hero];
        foreach (long id in team)
            _store.Save(_store.Of(Player).Single(c => c.Id == id) with { Place = new Place(1388, 3, -17, 0) });
        using var client = await EnterWithHeroAsync();
        var owner = Of(Player);
        var deeds = NpcContent.Load(new WakfuSettings().ContentFolder).Deeds;
        var residents = _server.Parts.Residents;
        await residents.DoAsync(owner, deeds[13258]);
        foreach (long id in team)
            Assert.Contains(5143, _store.Storage.Quests.Of(id).Started.Keys);
        await residents.DoAsync(owner, deeds[13322]);
        await client.WaitForAsync("FightCreationEnd");
        var fight = _server.Parts.Fights.Of(owner)!;
        Assert.Equal(_first, Assert.Single(fight.Fighters, f => f.Team == 0).Id);
        var outcome = fight.Against!.After!;
        await outcome(owner, false);
        foreach (long id in team)
            Assert.DoesNotContain(10574, _store.Storage.Quests.Of(id).Goals);
        await outcome(owner, true);
        foreach (long id in team)
            Assert.Contains(10574, _store.Storage.Quests.Of(id).Goals);
        foreach (int reply in Enumerable.Range(13323, 6))
            await residents.DoAsync(owner, deeds[reply].Won!, afterFight: true);
        foreach (long id in team)
            Assert.Contains(5143, _store.Storage.Quests.Of(id).Finished.Keys);
    }

    [Fact]
    public async Task City_contract_counts_both_outdoor_territories_but_not_Grandmeows_house()
    {
        if (MapTests.Client is null)
            return;
        using var client = await EnterWithHeroAsync();
        var owner = Of(Player);
        var handler = _server.Parts.Quests;
        // Where they live is in one of the two that the contract names, and in no other.
        var territories = _server.Parts.Population.Monsters!.Territories!;
        Assert.Equal([66701, 76201], territories.AreasOf(527).Where(area => area.Monsters.Contains(2616)).Select(area => territories.At(new Place(527, area.X, area.Y, 0))!.Zone).Distinct().Order());
        await handler.StartAsync(owner, 2135);
        await handler.BeatenAsync(owner, [2616, 2616, 2616], new FightFacts());
        await handler.BeatenAsync(owner, [2616], new FightFacts { Territory = 76101 });
        await handler.BeatenAsync(owner, [2616, 2616], new FightFacts { Territory = 66701 });
        foreach (long id in new[] { _first, _hero })
        {
            var journal = handler.LogOf(id);
            Assert.Equal(2, journal.Variables["nbChachasKilled"]);
            Assert.DoesNotContain(2135, journal.Finished.Keys);
        }
        await handler.BeatenAsync(owner, [2616], new FightFacts { Territory = 76201 });
        foreach (long id in new[] { _first, _hero })
            Assert.Contains(2135, handler.LogOf(id).Finished.Keys);
    }

    [Fact]
    public async Task Mineral_Tower_clears_and_stasis_progress_stay_in_the_right_bracket_for_both_heroes()
    {
        if (MapTests.Client is not { } folder) return;
        using var client = await EnterWithHeroAsync();
        var owner = Of(Player);
        var handler = _server.Parts.Quests;
        var dungeons = Server.Data.Dungeon.All(folder);
        async Task Clear(int dungeon, int stasis, bool competitive)
        {
            owner.Run = new DungeonRun(dungeons[dungeon], stasis, competitive);
            await handler.ClearedAsync(owner, dungeon, false, true, new FightFacts());
        }

        await Clear(134, 5, false);
        foreach (long id in new[] { _first, _hero })
        {
            var journal = handler.LogOf(id);
            Assert.Contains(9953, journal.Goals);
            Assert.Equal(1, journal.Progress[8410]);
            Assert.DoesNotContain(8412, journal.Goals);
            Assert.DoesNotContain(9952, journal.Goals);
            Assert.DoesNotContain(9955, journal.Goals);
        }
        await Clear(133, 3, true);
        await Clear(134, 4, true);
        await Clear(164, 5, true);
        foreach (long id in new[] { _first, _hero })
        {
            var journal = handler.LogOf(id);
            Assert.Equal(1, journal.Progress[8411]);
            Assert.Equal(2, journal.Progress[8410]);
            Assert.Equal(1, journal.Progress[9954]);
            foreach (int goal in new[] { 9952, 9953, 9955, 8415, 8412, 8413, 9958, 9959, 9960 })
                Assert.Contains(goal, journal.Goals);
            foreach (int goal in new[] { 8416, 8417, 8414 })
                Assert.DoesNotContain(goal, journal.Goals);
        }
    }

    [Fact]
    public async Task The_Giant_Moon_hunt_requires_dungeon_47_for_the_party()
    {
        if (MapTests.Client is null) return;
        using var client = await EnterWithHeroAsync();
        var owner = Of(Player);
        var handler = _server.Parts.Quests;
        Assert.True(await handler.StartAsync(owner, 4175));
        await handler.BeatenAsync(owner, [5361, 4006], new FightFacts());
        await handler.ClearedAsync(owner, 46, false, true, new FightFacts());
        foreach (long id in new[] { _first, _hero })
            Assert.DoesNotContain(8662, handler.LogOf(id).Goals);
        await handler.ClearedAsync(owner, 47, false, true, new FightFacts());
        foreach (long id in new[] { _first, _hero })
            Assert.Contains(4175, handler.LogOf(id).Finished.Keys);
    }

    [Fact]
    public async Task Disciple_remembers_prior_boss_kills_without_replaying_loot_or_crediting_the_daily_hunt()
    {
        if (MapTests.Client is null)
            return;
        using var client = await EnterWithHeroAsync();
        var owner = Of(Player);
        var handler = _server.Parts.Quests;
        await handler.BeatenAsync(owner, [44, 44, 2157], new FightFacts());
        Assert.DoesNotContain(6189, _store.Storage.Quests.Of(_first).Goals);
        Assert.All(new[] { _first, _hero }, id => Assert.Contains(6189, handler.LogOf(id).DiscipleVictories));
        await handler.StartAsync(owner, 1695);
        await handler.StartAsync(owner, 4140);
        owner.Quests = handler.LogOf(_first);            // both as the database has them
        owner.HeroQuests.Clear();
        await handler.RestoreHuntsAsync(owner);
        await handler.RestoreHuntsAsync(owner);
        foreach (long id in new[] { _first, _hero })
        {
            var journal = handler.LogOf(id);
            Assert.Contains(6189, journal.Goals);
            Assert.Contains(3201, journal.Goals);
            Assert.DoesNotContain(6187, journal.Goals);
            Assert.DoesNotContain(6190, journal.Goals);
            Assert.DoesNotContain(8627, journal.Goals);
            Assert.Empty(journal.DiscipleVictories);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Each_disciple_hands_over_its_own_resource_once(int quantity)
    {
        if (MapTests.Client is null)
            return;
        foreach (long id in new[] { _first, _hero })
        {
            _store.Save(_store.Of(Player).Single(c => c.Id == id) with { Place = new Place(527, -96, -47, 4),
                Experience = Server.Data.Experience.Of(21) });
            _store.Storage.Quests.Save(id, new QuestLog { Started = { [1695] = 1 } });
        }
        using var client = await EnterWithHeroAsync();
        var owner = Of(Player);
        var handler = _server.Parts.Quests;
        owner.Belongings!.Add(9256, 2, out int left);
        Assert.Equal(0, left);
        if (quantity > 0)
        {
            Assert.Equal(quantity, await Items.GiveToAsync(owner, _hero, 9256, quantity, announced: false));
            Assert.Equal(quantity, Has(_hero).Count(9256));
        }
        var post = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
            .Single(pair => pair.Item.World == 527 && pair.Item.Kind == 2873);
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - post.Index).Long(467).ToArray());
        Assert.Equal(2408, (await client.WaitForAsync("DialogOpen")).Int());
        for (int i = 0; i < 2; i++)
        {
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(2408).Int(9021).ToArray());
            await SettleAsync(client);
        }
        Assert.Contains(6190, _store.Storage.Quests.Of(_first).Goals);
        Assert.Equal(1, owner.Belongings.Count(9256));
        Assert.Equal(quantity > 0, _store.Storage.Quests.Of(_hero).Goals.Contains(6190));
        Assert.Equal(Math.Max(0, quantity - 1), Has(_hero).Count(9256));
    }

    [Theory]
    [InlineData(21, false)]
    [InlineData(5, false)]
    [InlineData(21, true)]
    public async Task Hunters_assign_one_target_to_eligible_heroes_without_replacing_daily_hunts(int level, bool assigned)
    {
        if (MapTests.Client is null)
            return;
        var post = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
            .Single(pair => pair.Item.World == 546 && pair.Item.Kind == 5818);
        foreach (long id in new[] { _first, _hero })
            _store.Save(_store.Of(Player).Single(c => c.Id == id) with { Place = new Place(546, -8, 15, 0),
                Experience = Server.Data.Experience.Of(id == _first ? 21 : level) });
        if (assigned)
            _store.Storage.Quests.Save(_hero, new QuestLog { Started = { [4140] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() } });
        using var client = await EnterWithHeroAsync();
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - post.Index).Long(1).ToArray());
        Assert.Equal(3561, (await client.WaitForAsync("DialogOpen")).Int());
        await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(3561).Int(8951).ToArray());
        await SettleAsync(client);
        var leader = _store.Storage.Quests.Of(_first).Started;
        var partner = _store.Storage.Quests.Of(_hero).Started;
        Assert.Contains(3766, leader.Keys);
        Assert.Equal(level >= 6, partner.ContainsKey(3766));
        int target = Assert.Single(leader.Keys.Where(k => k is >= 4140 and <= 4143));
        Assert.NotEqual(4143, target);
        var daily = partner.Keys.Where(k => k is >= 4140 and <= 4143);
        if (level < 6)
            Assert.Empty(daily);
        else
            Assert.Equal(assigned ? 4140 : target, Assert.Single(daily));
    }

    [Theory]
    [InlineData(527, -90, -43, 4, 8332)]
    [InlineData(546, -8, 14, 0, 8336)]
    [InlineData(1134, 56, -15, 7, 0)]
    public async Task Hunters_only_count_at_the_requested_Astrub_post(int world, int x, int y, short altitude, int goal)
    {
        if (MapTests.Client is null)
            return;
        var post = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
            .Single(pair => pair.Item.World == world && pair.Item.Kind == 5818 && pair.Item.X == x && pair.Item.Y == y);
        foreach (long id in new[] { _first, _hero })
        {
            _store.Save(_store.Of(Player).Single(c => c.Id == id) with { Place = new Place(world, x, y + 1, altitude),
                Experience = Server.Data.Experience.Of(21) });
            _store.Storage.Quests.Save(id, new QuestLog { Started = { [2676] = 1 }, Finished = { [2170] = 1, [2675] = 1 },
                Goals = { 8330 } });
        }
        using var client = await EnterWithHeroAsync();
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - post.Index).Long(1).ToArray());
        await client.WaitForAsync("DialogOpen");
        await SettleAsync(client);
        foreach (long id in new[] { _first, _hero })
        {
            var journal = _store.Storage.Quests.Of(id);
            Assert.Equal(goal == 8332, journal.Goals.Contains(8332));
            Assert.Equal(goal == 8336, journal.Goals.Contains(8336));
        }
    }

    [Theory]
    [InlineData(527, 12, 48, 3275, 8331, 2805, 6772, 2807, 6779, 6773, 2808, 6781)]
    [InlineData(546, -26, 15, 3293, 8333, 2825, 6872, 2828, 6881, 6873, 2829, 6883)]
    public async Task Mercenary_posts_follow_the_client_markers_and_explain_both_options(
        int world, int x, int y, int kind, int goal, int welcome, int noWork, int conditions, int back,
        int explain, int ranks, int again)
    {
        if (MapTests.Client is null)
            return;
        var post = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
            .Single(pair => pair.Item.World == world && pair.Item.Kind == kind);
        Assert.Equal((x, y, (short)8), (post.Item.X, post.Item.Y, post.Item.Altitude));
        foreach (long id in new[] { _first, _hero })
        {
            var who = _store.Of(Player).Single(c => c.Id == id);
            _store.Save(who with { Place = new Place(world, x, y + 1, 8), Experience = Server.Data.Experience.Of(21) });
            var journal = new QuestLog { Started = { [2676] = 1 }, Finished = { [2170] = 1, [2675] = 1 } };
            if (id == _first)
                journal.Goals.Add(8330);
            _store.Storage.Quests.Save(id, journal);
        }
        using var client = await EnterWithHeroAsync();
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - post.Index).Long(1).ToArray());
        Assert.Equal(welcome, (await client.WaitForAsync("DialogOpen")).Int());
        foreach (var (dialog, reply, next) in new[] { (welcome, noWork, conditions), (conditions, back, welcome),
                     (welcome, explain, ranks), (ranks, again, welcome) })
        {
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(dialog).Int(reply).ToArray());
            Assert.Equal(next, (await client.WaitForAsync("DialogStep")).Int());
        }
        await SettleAsync(client);
        Assert.Contains(goal, _store.Storage.Quests.Of(_first).Goals);
        Assert.DoesNotContain(goal, _store.Storage.Quests.Of(_hero).Goals);
    }

    [Theory]
    [InlineData(24104, 592, -63, 106, 4252)]
    [InlineData(24113, 598, -63, 111, 4254)]
    [InlineData(24114, 590, -56, 114, 4256)]
    [InlineData(24143, 608, -48, 43, 4270)]
    [InlineData(24141, 606, 38, 64, 4268)]
    [InlineData(24139, 604, 59, -31, 4266)]
    [InlineData(24126, 545, -29, -52, 4682)]
    [InlineData(23936, 601, 97, -25, 4235)]
    [InlineData(23912, 558, 27, 93, 4237)]
    [InlineData(23913, 559, 42, 78, 4239)]
    [InlineData(23914, 560, 79, 79, 4241)]
    public async Task Guarded_contract_objectives_require_winning_the_ambush(long element, short action, int x, int y, int goal)
    {
        if (MapTests.Client is null)
            return;
        var leader = _store.Of(Player).Single(c => c.Id == _first);
        int quest = goal switch { 4235 => 2141, < 4251 => 2142, 4682 => 2150, >= 4265 => 2151, _ => 2146 };
        _store.Save(leader with { Place = new Place(quest is 2150 or 2151 ? 546 : 527, x, y + 1, (short)(goal == 4682 ? 3 : 0)) });
        long[] team = [_first, _hero];
        foreach (long id in team)
            _store.Storage.Quests.Save(id, new QuestLog { Started = { [quest] = 1 },
                Finished = { [2143] = 1, [2144] = 1, [2147] = 1, [2149] = 1, [2135] = 1, [2140] = 1 } });
        using var client = await EnterWithHeroAsync();
        await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(element).Short(action).Short(0).ToArray());
        if (goal is 4235 or 4252 or 4254 or 4256 or 4266 or 4268 or 4270)
        {
            var animation = await client.WaitForAsync("ElementScript");
            Assert.Equal(element, animation.Long());
        }
        await client.WaitForAsync("FightCreationEnd");
        var owner = Of(Player);
        var fight = _server.Parts.Fights.Of(owner)!;
        if (goal == 4235)
        {
            Assert.Single(fight.Fighters, actor => actor.Who.Breed == 3277);
            Assert.Equal(2, fight.Fighters.Count(actor => actor.Who.Breed == 3278));
        }
        var outcome = fight.Against!.After!;
        Assert.All(team, id => Assert.DoesNotContain(goal, _store.Storage.Quests.Of(id).Goals));
        await outcome(owner, false);
        Assert.All(team, id => Assert.DoesNotContain(goal, _store.Storage.Quests.Of(id).Goals));
        await outcome(owner, true);
        Assert.All(team, id => Assert.Contains(goal, _store.Storage.Quests.Of(id).Goals));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Arcade_kitchen_win_rewards_only_party_members_with_the_contract_once(bool accepted)
    {
        if (MapTests.Client is null)
            return;
        const int xp = 135_638;
        foreach (long id in new[] { _first, _hero })
        {
            _store.Save(_store.Of(Player).Single(c => c.Id == id) with { Place = new Place(885, 1, 0, 0), Experience = xp });
            if (id == _first || accepted)
                _store.Storage.Quests.Save(id, new QuestLog { Started = { [2149] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() } });
        }
        using var client = await EnterWithHeroAsync();
        await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(23620).Short(542).Short(0).ToArray());
        await client.WaitForAsync("FightCreationEnd");
        var owner = Of(Player);
        var outcome = _server.Parts.Fights.Of(owner)!.Against!.After!;
        await outcome(owner, false);
        foreach (long id in new[] { _first, _hero })
            Assert.DoesNotContain(4261, _store.Storage.Quests.Of(id).Goals);
        await outcome(owner, true);
        await outcome(owner, true);
        foreach (long id in new[] { _first, _hero })
        {
            bool eligible = id == _first || accepted;
            Assert.Equal(eligible, _store.Storage.Quests.Of(id).Finished.ContainsKey(2149));
            Assert.Equal(eligible ? xp + 8_851 : xp, _store.Of(Player).Single(c => c.Id == id).Experience);
        }
    }

    [Fact]
    public async Task Whoever_leaves_the_kitchen_is_where_its_client_shows_it()
    {
        if (MapTests.Client is null)
            return;
        _store.Save(_store.Of(Player).Single(c => c.Id == _first) with { Place = new Place(885, 1, 0, 0) });
        using var client = await EnterWithHeroAsync();
        await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(23619).Short(541).Short(0).ToArray());
        await client.WaitForAsync("FightCreationEnd");
        var chef = _server.Parts.Fights.Of(Of(Player))!.FighterOf(Of(Player))!;
        await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
        await SettleAsync(client);
        Place left = Of(Player).Character!.Place;
        Assert.Equal((chef.Cell.X, chef.Cell.Y), (left.X, left.Y));
        Assert.NotEqual((1, 0), (left.X, left.Y));
    }

    [Fact]
    public async Task Inspecting_a_guard_post_shows_one_bubble_and_rewards_each_eligible_hero_once()
    {
        if (MapTests.Client is null)
            return;
        const int contract = 2144;
        var leader = _store.Of(Player).Single(c => c.Id == _first);
        _store.Save(leader with { Place = new Place(527, 73, -1, 0), Experience = 65_450 });
        _store.Save(_store.Of(Player).Single(c => c.Id == _hero) with { Experience = 65_450 });
        foreach (long id in new[] { _first, _hero })
            _store.Storage.Quests.Save(id, new QuestLog
            {
                Started = { [contract] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
                Goals = { 4247, 4248, 4249 }
            });
        using var client = await EnterWithHeroAsync();
        async Task InspectAsync(int script)
        {
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(24075).Short(573).Short(0).ToArray());
            WireReader message = await client.WaitForAsync("ElementScript");
            Assert.Equal((24075L, script), (message.Long(), message.Int()));
            await SettleAsync(client);
        }

        await InspectAsync(1506);
        foreach (long id in new[] { _first, _hero })
        {
            QuestLog journal = _store.Storage.Quests.Of(id);
            Assert.Contains(4246, journal.Goals);
            Assert.True(journal.Finished.ContainsKey(contract));
        }
        var rewarded = _store.Of(Player).ToDictionary(c => c.Id, c => c.Experience);
        Assert.Equal(65_450 + 8_851, rewarded[_first]);
        Assert.Equal(rewarded[_first], rewarded[_hero]);
        await InspectAsync(2638);
        foreach (var character in _store.Of(Player))
            Assert.Equal(rewarded[character.Id], character.Experience);
    }

    private static Task AskAsync(FakeClient client, long id) => client.SayAsync("HeroLeadRequest", WorldChannel, new WireWriter().Long(id).ToArray());

    private static async Task<int> AnswerAsync(FakeClient client, long id)
    {
        WireReader answer = await client.WaitForAsync("HeroLeadAnswer");
        int error = answer.Byte();
        Assert.Equal(id, answer.Long());
        return error;
    }

    /// <summary>What the client does: it asks, and once it has the new one on screen it asks for the challenge there.</summary>
    private static async Task ChangeAsync(FakeClient client, long id)
    {
        await AskAsync(client, id);
        Assert.Equal(id, (await client.WaitForAsync("OwnGuild")).Long());                          // its screen stays dark without it
        Assert.Equal(HeroLeadAnswer.Ok, await AnswerAsync(client, id));
        await client.SayAsync("ChallengeRequest", WorldChannel, new WireWriter().Long(id).ToArray());
        await SettleAsync(client);
    }

    [Theory]
    [InlineData(20, 20)]
    [InlineData(40, -1)]
    [InlineData(60, -1)]
    [InlineData(null, -1)]
    public void Party_updates_can_set_and_clear_the_lower_level(int? effective, int expected)
    {
        var member = new PartyMember(Player, 1, "Belnador", 8) { Level = 40, EffectiveLevel = effective };
        foreach (byte[] sheet in new[] { member.Pack(), member.PackNews() })
        {
            var parts = SerialParts.Unpack(sheet);
            Assert.Equal(40, new WireReader(parts[3]).Short());
            Assert.Equal(expected, new WireReader(parts[7]).Short());
        }
    }

    /// <summary>The client has one body for a member of the party and for the fighter: the health of the world would fill it up in the middle of the fight.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_news_of_a_party_leave_alone_the_health_of_those_who_fight(bool fights)
    {
        const int healthPart = 5;
        var member = new PartyMember(Player, 1, "Belnador", 8) { Level = 40, Fights = fights, Health = 700, MostHealth = 900 };
        Assert.Equal(!fights, SerialParts.Unpack(member.PackNews()).ContainsKey(healthPart));
        Assert.Equal(700, new WireReader(SerialParts.Unpack(member.Pack())[healthPart]).Int());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Party_members_keep_their_own_level_alongside_the_lower_build(bool lowerHero)
    {
        long lowered = lowerHero ? _hero : _first;
        _store.Storage.Builds.Save(lowered, new Build(0, "Lower") { Level = 1 });
        using FakeClient client = await EnterAsync("one", _first, "Belnador");
        await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(_hero).ToArray());
        var update = await client.WaitForAsync("PartyUpdate");
        update.Long();
        Assert.True(update.Bool());
        update.Raw(update.Short());
        Assert.Equal(2, update.Short());
        for (int i = 0; i < 2; i++)
        {
            long id = update.Long();
            var parts = SerialParts.Unpack(update.Raw(update.Short()));
            int level = Server.Data.Experience.LevelAt(Kept(id).Experience);
            Assert.True(level > 1);
            Assert.Equal(level, new WireReader(parts[3]).Short());
            Assert.Equal(id == lowered ? 1 : -1, new WireReader(parts[7]).Short());
        }
    }

    [Fact]
    public async Task Party_refreshes_the_following_hero_after_a_build_change()
    {
        if (MapTests.Client is null)
            return;
        _store.Save(Kept(_hero) with { Experience = Server.Data.Experience.Of(30) });
        _store.Storage.Builds.Save(_hero, new Build(1, "Hero"));
        _store.Storage.Builds.Use(_hero, 1);
        using FakeClient client = await EnterWithHeroAsync();
        foreach (int level in new[] { 20, BuildSheet.OwnLevel })
        {
            var sheet = new ProtoWriter().Number(1, 1).Text(2, "Hero").Number(3, level);
            await client.SayAsync("BuildSaveRequest", WorldChannel, new WireWriter().Long(_hero)
                .Block(sheet.ToArray()).Block([]).Block([]).Block([]).ToArray());
            var reply = await client.WaitForAsync("BuildNow");
            Assert.Equal((_hero, 1, BuildSaved.Ok), (reply.Long(), reply.Int(), (BuildSaved)reply.Byte()));
            WireReader update;
            int remaining = 3;
            do
            {
                Assert.True(remaining-- > 0, "Missing full party update after a hero build change");
                update = await client.WaitForAsync("PartyUpdate");
                update.Long();
            } while (!update.Bool()); // periodic position updates may arrive first
            update.Raw(update.Short());
            Dictionary<long, byte[]> members = [];
            for (int left = update.Short(); left > 0; left--)
                members.Add(update.Long(), update.Raw(update.Short()));
            Assert.Equal(level, new WireReader(SerialParts.Unpack(members[_hero])[7]).Short());
        }
    }

    /// <summary>The whole of a party, and who of it is a hero.</summary>
    private static async Task<(long Leader, Dictionary<long, bool> IsHero)> PartyAsync(FakeClient client)
    {
        WireReader update;
        do
        {
            update = await client.WaitForAsync("PartyUpdate");
            update.Long();
        } while (!update.Bool());

        update.Short();
        long leader = update.Long();
        Dictionary<long, bool> members = [];
        for (int left = update.Short(); left > 0; left--)
        {
            long id = update.Long();
            var who = new WireReader(SerialParts.Unpack(update.Raw(update.Short()))[WhoPart]);
            who.Long();
            Assert.Equal(id, who.Long());
            who.ShortText();
            who.Short();
            members[id] = who.Bool();
        }

        return (leader, members);
    }

    private WakfuConnection Of(long account) => _server.Parts.Population.Everybody().Single(each => each.Account?.Id == account);

    private WakfuCharacter Kept(long id) => _store.Find(id)!;

    /// <summary>The next one that goes out of sight.</summary>
    private static async Task<long> GoneAsync(FakeClient client)
    {
        WireReader gone = await client.WaitForAsync("ActorDespawn");
        gone.Raw(2);
        Assert.Equal((1, ActorKind.Player), (gone.Byte(), gone.Byte()));
        return gone.Long();
    }

    /// <summary>The next one that comes into sight.</summary>
    private static async Task<long> ComesAsync(FakeClient client)
    {
        WireReader spawn = await client.WaitForAsync("ActorSpawn");
        spawn.Bool();
        Assert.Equal((1, ActorKind.Player), (spawn.Byte(), spawn.Byte()));
        return spawn.Long();
    }

    private static byte[] Walk(Place from, byte direction)
    {
        var writer = new WireWriter().Int(1);
        new WalkPath(from.X, from.Y, from.Altitude, [new Step(direction, 0)]).Write(writer);
        return writer.ToArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nearby_players_see_the_lower_level_of_the_current_leader_only(bool lowerHero)
    {
        _store.Storage.Builds.Save(lowerHero ? _hero : _first, new Build(0, "Lower") { Level = 1 });
        long otherId = lowerHero ? _first : _hero;
        int ownLevel = Server.Data.Experience.LevelAt(Kept(otherId).Experience);
        _store.Storage.Builds.Save(otherId, new Build(0, "Other") { Level = lowerHero ? ownLevel : ownLevel + 1 });
        using FakeClient near = await EnterAsync("other", _other, "Selmaris");
        using FakeClient client = await EnterWithHeroAsync();
        async Task CheckAsync(long expectedId, bool lowered)
        {
            WireReader spawn = await near.WaitForAsync("ActorSpawn");
            spawn.Bool();
            Assert.Equal((1, ActorKind.Player, expectedId), (spawn.Byte(), spawn.Byte(), spawn.Long()));
            byte[] data = spawn.Raw(spawn.Short());
            var tail = new WireReader(data[^3..]);
            Assert.Equal(lowered ? 1 : Server.Data.Experience.LevelAt(Kept(expectedId).Experience), tail.Short());      // its own too: they have no other
            Assert.False(tail.Bool());
        }

        await CheckAsync(_first, !lowerHero);
        await ChangeAsync(client, _hero);
        await CheckAsync(_hero, lowerHero);
        await ChangeAsync(client, _first);
        await CheckAsync(_first, !lowerHero);
    }

    [Fact]
    public async Task A_hero_takes_the_place_of_the_one_played_and_gives_it_back_many_times()
    {
        using FakeClient near = await EnterAsync("other", _other, "Selmaris");
        using FakeClient client = await EnterWithHeroAsync();
        Assert.Equal(_first, await ComesAsync(near));
        for (int times = 0; times < 3; times++)
            foreach ((long goes, long comes) in new[] { (_first, _hero), (_hero, _first) })
            {
                await AskAsync(client, comes);
                Assert.Equal(comes, (await client.WaitForAsync("OwnGuild")).Long());
                (long leader, Dictionary<long, bool> isHero) = await PartyAsync(client);
                Assert.Equal((comes, 2, false, true), (leader, isHero.Count, isHero[comes], isHero[goes]));
                Assert.Equal(HeroLeadAnswer.Ok, await AnswerAsync(client, comes));
                Assert.True(Of(Player).Changes);
                await client.SayAsync("ChallengeRequest", WorldChannel, new WireWriter().Long(comes).ToArray());
                await SettleAsync(client);
                Assert.False(Of(Player).Changes);
                Assert.Equal((goes, comes), (await GoneAsync(near), await ComesAsync(near)));
                Assert.Equal(comes, Of(Player).Character!.Id);
            }
    }

    [Fact]
    public async Task All_that_is_of_the_hero_comes_with_it()
    {
        using FakeClient client = await EnterWithHeroAsync();
        await ChangeAsync(client, _hero);
        WakfuConnection player = Of(Player);
        Assert.Equal((_hero, Here, 50_000L), (player.Character!.Id, player.Character.Place, player.Character.Experience));
        Assert.Contains(Errand, player.Quests!.Started.Keys);
        Assert.Equal(1, player.Guild.Id);
        Assert.True(_store.Storage.Guilds.All().Single().Member(_hero)!.Online);
        if (MapTests.Client is not null)
            Assert.Equal((_hero, _hero), (player.Belongings!.Owner, _server.Parts.Fights.HealthOf(player) > 0 ? _hero : 0));

        await ChangeAsync(client, _first);
        Assert.DoesNotContain(Errand, player.Quests!.Started.Keys);
        Assert.Equal(0, player.Guild.Id);
        Assert.False(_store.Storage.Guilds.All().Single().Member(_hero)!.Online);
    }

    [Fact]
    public async Task What_waited_for_room_waits_for_the_one_it_was_given_to()
    {
        using FakeClient client = await EnterWithHeroAsync();
        Of(Player).Waiting.Add(new Server.Items.OwnedItem(77, _first, 4278));
        await ChangeAsync(client, _hero);
        Assert.Empty(Of(Player).Waiting);
        await ChangeAsync(client, _first);
        Assert.Equal(77, Of(Player).Waiting.Single().Uid);
    }

    [Fact]
    public async Task Changing_leaders_keeps_the_destination_but_ends_the_old_walk()
    {
        using FakeClient client = await EnterWithHeroAsync();
        await client.SayAsync("WalkRequest", WorldChannel, Walk(Here, 1));
        await SettleAsync(client);
        var player = Of(Player);
        Place destination = player.Character!.Place;
        Assert.NotEqual(Here, destination);
        Assert.Contains(Here, player.Walk);

        await ChangeAsync(client, _hero);
        Assert.Equal(destination, player.Character!.Place);
        Assert.Empty(player.Walk);
        await client.SayAsync("WalkRequest", WorldChannel, Walk(Here, 1));
        Assert.Equal(_hero, (await client.WaitForAsync("ActorTeleport")).Long());
        Assert.Equal(destination, player.Character!.Place);
    }

    [Fact]
    public async Task Returning_to_character_selection_forgets_the_last_dialogue_target()
    {
        using FakeClient client = await EnterAsync("one", _first, "Belnador");
        var player = Of(Player);
        player.TalksTo = Here;
        await client.SayAsync("LeaveWorldRequest", WorldChannel, [0]);
        await client.WaitForAsync("CharacterList");
        Assert.Null(player.Character);
        Assert.Equal(default, player.TalksTo);
    }

    [Fact]
    public async Task The_hero_walks_and_both_are_right_after_the_connection_is_lost()
    {
        using FakeClient near = await EnterAsync("other", _other, "Selmaris");
        using (FakeClient client = await EnterWithHeroAsync())
        {
            await ChangeAsync(client, _hero);
            Assert.Equal(_first, await GoneAsync(near));
            await client.SayAsync("WalkRequest", WorldChannel, Walk(Here, 1));
            await SettleAsync(client);
            Assert.Equal(_hero, (await near.WaitForAsync("ActorWalk")).Long());
        }

        Assert.Equal(_hero, await GoneAsync(near));
        Place walked = Kept(_hero).Place;
        Assert.Equal((Here.World, 1), (walked.World, Math.Abs(walked.X - Here.X) + Math.Abs(walked.Y - Here.Y)));
        Assert.Equal((Here, 100_000L, 50_000L), (Kept(_first).Place, Kept(_first).Experience, Kept(_hero).Experience));

        using FakeClient again = await EnterAsync("one", _hero, "Tilvena");
        Assert.Equal((_hero, walked), (Of(Player).Character!.Id, Of(Player).Character!.Place));
    }

    [Fact]
    public async Task A_connection_lost_before_the_hero_is_on_screen_loses_nothing()
    {
        using (FakeClient client = await EnterWithHeroAsync())
        {
            await AskAsync(client, _hero);
            Assert.Equal(HeroLeadAnswer.Ok, await AnswerAsync(client, _hero));
        }

        using FakeClient again = await EnterAsync("one", _first, "Belnador");
        Assert.Equal((Here, Here), (Kept(_first).Place, Kept(_hero).Place));
        Assert.Equal((100_000L, 50_000L), (Kept(_first).Experience, Kept(_hero).Experience));
    }

    [Fact]
    public async Task It_is_refused_where_the_client_says_so()
    {
        using FakeClient client = await EnterWithHeroAsync();
        async Task RefusedAsync(long id, int error)
        {
            await AskAsync(client, id);
            Assert.Equal(error, await AnswerAsync(client, id));
            Assert.Equal((_first, false), (Of(Player).Character!.Id, Of(Player).Changes));
        }

        await RefusedAsync(_first, HeroLeadAnswer.AlreadyLeads);
        await RefusedAsync(_other, HeroLeadAnswer.AlreadyLeads);                                   // not one of its own
        WakfuCharacter character = Of(Player).Character!;
        Of(Player).Character = character with { Place = Here with { World = Server.Homes.HavenBag.World, Copy = -_first } };
        await RefusedAsync(_hero, HeroLeadAnswer.InHavenBag);
        Of(Player).Character = character with { Place = Here with { Copy = 7 } };
        await RefusedAsync(_hero, HeroLeadAnswer.WrongPlace);
        Of(Player).Character = character with { Place = Here with { World = -1 } };                // the haven world of a guild
        await RefusedAsync(_hero, HeroLeadAnswer.WrongPlace);
        Of(Player).Character = character;
        await ChangeAsync(client, _hero);
    }

    [Fact]
    public async Task Asking_for_two_at_once_leaves_the_first_one_and_the_client_knows()
    {
        using FakeClient client = await EnterWithHeroAsync();
        await AskAsync(client, _hero);
        await AskAsync(client, _first);
        Assert.Equal(HeroLeadAnswer.Ok, await AnswerAsync(client, _hero));
        await client.SayAsync("ChallengeRequest", WorldChannel, new WireWriter().Long(_hero).ToArray());
        Assert.Equal(HeroLeadAnswer.AlreadyLeads, await AnswerAsync(client, _hero));
        Assert.Equal(_hero, (await client.WaitForAsync("OwnGuild")).Long());
        await SettleAsync(client);
        await ChangeAsync(client, _first);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Placement_changes_only_the_selected_hero_deck(bool passive, bool participating)
    {
        if (MapTests.Client is not { } folder)
            return;
        var hero = _store.Of(Player).Single(each => each.Id == _hero) with { Experience = Server.Data.Experience.Of(60) };
        _store.Save(hero);
        using FakeClient client = await EnterWithHeroAsync();
        var owner = Of(Player);
        if (!participating)
            _server.Parts.Fights.FollowersOf = _ => [];
        await _server.Parts.Fights.MeetAsync(owner, [Server.Data.Monster.All(folder).Values.First(kind => kind.MinLevel <= 5).Id], new Server.Fights.Ordeal(), (_, _) => Task.CompletedTask);
        await client.WaitForAsync("FightCreationEnd");
        var fight = _server.Parts.Fights.Of(owner)!;
        var book = new Server.Data.SpellBook(folder);
        var leader = owner.Builds!.Current;
        var deck = SpellDeck.Of(book, hero.Breed, 60, new Server.Builds.Build(0, hero.Name));
        var slots = passive ? deck.Passive : deck.Active;
        int move = slots[1];
        byte[] Put(long id) => new WireWriter().Int(move).Long(id).Int(0).Int(0).ToArray();
        await client.SayAsync("DeckSpellRequest", WorldChannel, Put(_other));
        await SettleAsync(client);
        Assert.Empty(_store.Storage.Builds.Of(_other).Builds);
        await client.SayAsync("DeckSpellRequest", WorldChannel, Put(_hero));
        if (!participating)
        {
            await client.WaitForAsync("DeckRefused");
            Assert.All(_store.Storage.Builds.Of(_hero).Builds, build => Assert.True(build.IsFixed && build.Active is null));
            Assert.Same(leader, owner.Builds.Current);
            return;
        }
        WireReader now = await client.WaitForAsync("DeckNow");
        Assert.Equal((_hero, 0, BuildSheet.OwnLevel), (now.Long(), now.Int(), now.Short()));
        var (saved, _) = _store.Storage.Builds.Of(_hero);
        var updated = saved.Single(build => build.Index == 0);
        var changed = passive ? updated.Passive : updated.Active;
        Assert.NotNull(changed);
        Assert.Equal((move, 0), (changed[0], changed[1]));
        var fighter = fight.Fighters.Single(each => each.Id == _hero);
        var spells = passive ? fighter.Who.Passives : fighter.Castable;
        Assert.Contains(spells, spell => spell.Id == move);
        Assert.DoesNotContain(spells, spell => spell.Id == slots[0]);
        Assert.Same(leader, owner.Builds.Current);
    }

    [Fact]
    public async Task The_previous_leader_keeps_its_own_items_as_a_follower_in_combat()
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterWithHeroAsync();
        var owner = Of(Player);
        const int balm = 9748;
        owner.Belongings!.Add(balm, 3, out int left);
        Assert.Equal(0, left);
        await ChangeAsync(client, _hero);
        Assert.Equal(0, owner.Belongings!.Count(balm));
        await _server.Parts.Fights.MeetAsync(owner, [Server.Data.Monster.All(folder).Values.First(kind => kind.MinLevel <= 5).Id],
            new Server.Fights.Ordeal(), (_, _) => Task.CompletedTask);
        await client.WaitForAsync("FightCreationEnd");
        var fight = _server.Parts.Fights.Of(owner)!;
        var follower = fight.Fighters.Single(each => each.Id == _first);
        var leader = fight.Fighters.Single(each => each.Id == _hero);
        var spell = SpellRunTests.Spell() with { Criterion = $"GetItemQuantity({balm}) == 3" };
        Assert.True(fight.MeetsCondition(follower, spell, leader.Cell));
        Assert.False(fight.MeetsCondition(leader, spell, follower.Cell));
    }

    [Fact]
    public async Task The_hero_fights_with_the_other_beside_it_and_nobody_changes_meanwhile()
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterWithHeroAsync();
        await ChangeAsync(client, _hero);
        await _server.Parts.Fights.MeetAsync(Of(Player), [Server.Data.Monster.All(folder).Values.First(kind => kind.MinLevel <= 5).Id], new Server.Fights.Ordeal(), (_, _) => Task.CompletedTask);
        await client.WaitForAsync("FightCreationEnd");
        var side = _server.Parts.Fights.Of(Of(Player))!.Fighters.Where(each => each.Team == 0).ToList();
        Assert.Equal((2, _hero, _first), (side.Count, side.Single(each => each.Who.IsPlayer).Id, side.Single(each => each.Who.Hero is not null).Id));

        await AskAsync(client, _first);
        Assert.Equal(HeroLeadAnswer.InFight, await AnswerAsync(client, _first));
    }

    /// <summary>A defeat teaches nothing, and what a hero learns was the only thing that told of its health: one that fell stayed at nothing.</summary>
    [Fact]
    public async Task Heroes_are_whole_again_after_a_defeat_too()
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterWithHeroAsync();
        await _server.Parts.Fights.MeetAsync(Of(Player), [Server.Data.Monster.All(folder).Values.First(kind => kind.MinLevel <= 5).Id], new Server.Fights.Ordeal(), (_, _) => Task.CompletedTask);
        await client.WaitForAsync("FightCreationEnd");
        await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
        await client.WaitForAsync("FightEnd");
        await client.SayAsync("FightLeft", WorldChannel, []);
        foreach (long who in new[] { _first, _hero })
        {
            WireReader health = await client.WaitForAsync("HealthNow");
            Assert.Equal(who, health.Long());
            int now = health.Int();
            Assert.True(now > 1);
            Assert.Equal(now, health.Int());
        }
    }

    /// <summary>The client changes by itself to its first three heroes only: the rest are led from the chat.</summary>
    [Fact]
    public async Task A_hero_is_led_from_the_chat_by_its_name()
    {
        using FakeClient client = await EnterWithHeroAsync();
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".hero Nobody").ToArray());
        await client.WaitForAsync("VicinityChat");
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".HERO tilvena").ToArray());
        Assert.Equal(_hero, (await client.WaitForAsync("OwnGuild")).Long());
        Assert.Equal(HeroLeadAnswer.Ok, await AnswerAsync(client, _hero));
        await client.SayAsync("ChallengeRequest", WorldChannel, new WireWriter().Long(_hero).ToArray());
        Assert.Equal(HeroLeadAnswer.AlreadyLeads, await AnswerAsync(client, _hero));     // so that it notes who leads now, which its own buttons do before
        Assert.Equal(_hero, (await client.WaitForAsync("OwnGuild")).Long());              // and only then does it take this, without which it stays dark
        await SettleAsync(client);
        Assert.Equal(_hero, Of(Player).Character!.Id);
    }

    /// <summary>
    /// The client gives a hero its place when it hears of it in the party, and puts the bags and the builds in order of place when it
    /// hears all about it: the party has to come first.
    /// </summary>
    [Fact]
    public async Task Heroes_stand_in_the_order_in_which_they_were_taken()
    {
        long last = Keep(Player, "Reselda", 7, 100_000, Here);
        using FakeClient client = await EnterAsync("one", _first, "Belnador");
        foreach (long hero in new[] { last, _hero })
        {
            int before = client.Heard.Count;
            await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(hero).ToArray());
            Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
            byte[] id = new WireWriter().Long(hero).ToArray();
            string[] told = [.. client.Heard.Skip(before).Where(each => each.Name is "PartyUpdate" or "HeroInformation" && each.Body.AsSpan().IndexOf(id) >= 0).Select(each => each.Name)];
            // The news of a party go out by the clock, and may fall beside either of the two.
            Assert.Equal(["PartyUpdate", "HeroInformation", "PartyUpdate"], told.Where((name, at) => at == 0 || told[at - 1] != name));
        }

        Assert.Equal(["Reselda", "Tilvena"], _server.HeroesOf(Of(Player)).Select(each => each.Name));
        await ChangeAsync(client, _hero);
        Assert.Equal(["Reselda", "Belnador"], _server.HeroesOf(Of(Player)).Select(each => each.Name));
    }

    /// <summary>
    /// With more heroes than its client has a click for, whoever takes them is told how to lead the rest, by the places they have at the top:
    /// the newest character first, whatever order they were taken in.
    /// </summary>
    [Fact]
    public async Task Whoever_takes_many_heroes_is_told_how_to_lead_them_and_leads_them_by_their_place()
    {
        _rules = new WakfuRules { HeroesTogether = 5 };
        long third = Keep(Player, "Reselda", 7, 100_000, Here), fourth = Keep(Player, "Tarvos", 7, 100_000, Here);
        using FakeClient client = await EnterAsync("one", _first, "Belnador");
        async Task<string?> TakeAsync(long hero)
        {
            int before = client.Heard.Count;
            await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(hero).ToArray());
            await SettleAsync(client);
            return client.Heard.Skip(before).Where(each => each.Name == "VicinityChat").Select(each => System.Text.Encoding.UTF8.GetString(each.Body)).SingleOrDefault();
        }

        Assert.Null(await TakeAsync(_hero));
        Assert.Null(await TakeAsync(fourth));
        Assert.Contains("2 Tarvos, 3 Reselda, 4 Tilvena", await TakeAsync(third));
        async Task SaysAsync(string text) => await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(text).ToArray());
        await SaysAsync(".hero 4");
        await client.SayAsync("ChallengeRequest", WorldChannel, new WireWriter().Long(_hero).ToArray());
        await SettleAsync(client);
        Assert.Equal(_hero, Of(Player).Character!.Id);
        await SaysAsync(".hero bel");
        await client.SayAsync("ChallengeRequest", WorldChannel, new WireWriter().Long(_first).ToArray());
        await SettleAsync(client);
        Assert.Equal(_first, Of(Player).Character!.Id);

        IReadOnlyList<WakfuCharacter> top = WakfuServer.AtTheTop(_server.HeroesOf(Of(Player)));
        Assert.Equal([fourth, third, _hero], top.Select(each => each.Id));
        Assert.Null(WakfuServer.Pick(top, "1"));         // it leads already
        Assert.Null(WakfuServer.Pick(top, "5"));
        Assert.Null(WakfuServer.Pick(top, "t"));         // of two
        Assert.Equal(fourth, WakfuServer.Pick(top, "ta")?.Id);
    }

    [Fact]
    public async Task Those_of_its_party_see_who_leads_and_who_is_a_hero()
    {
        using FakeClient near = await EnterAsync("other", _other, "Selmaris");
        using FakeClient client = await EnterWithHeroAsync();
        await client.SayAsync("PartyInviteRequest", WorldChannel, new WireWriter().Byte(1).Long(0).Long(0).Byte(0).ShortText("Selmaris").ToArray());
        await near.WaitForAsync("PartyInvitation");
        await near.SayAsync("PartyAnswerRequest", WorldChannel, new WireWriter().Byte(1).Bool(true).ShortText("Belnador").ShortText("Selmaris").Long(_first).ToArray());
        Assert.Equal((_first, true), await PartyAsync(near) is var before ? (before.Leader, before.IsHero[_hero]) : default);

        await ChangeAsync(client, _hero);
        (long leader, Dictionary<long, bool> isHero) = await PartyAsync(near);
        Assert.Equal((_hero, 3, false, true), (leader, isHero.Count, isHero[_hero], isHero[_first]));
    }
}
