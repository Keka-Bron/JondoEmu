using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Bots;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Jondo.Wakfu.Server.Trade;
using Jondo.Wakfu.Server.Nations;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The players that the server plays by itself, who come in by its port and need the client's folder to know where to be.</summary>
public sealed class SimulatedPlayerTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    // The generated names include Sel + ma + ris. Reserve a name outside their syllable pool.
    private const string Person = "Quenaris";

    private static (TimeSpan, TimeSpan) Within(double least, double most) => (TimeSpan.FromSeconds(least), TimeSpan.FromSeconds(most));

    /// <summary>In a hurry, and always in a town with nobody to fight.</summary>
    private static readonly BotPace Hurried = new()
    {
        Towns = 100, Coming = Within(0.05, 0.1), Idling = Within(0.05, 0.1), Thinking = Within(0.05, 0.1), Placing = Within(0.05, 0.1), Resting = Within(0.05, 0.1), BetweenFights = Within(900, 901),
    };

    private readonly CharacterStore _store = new();
    private readonly ConcurrentQueue<string> _said = new();
    private static readonly WakfuRules Busy = new() { SimulatedPlayers = true, SimulatedTrade = true, SimulatedPolitics = true, SimulatedPatrols = true, SimulatedBattles = true };
    private volatile WakfuRules _rules = Busy with { SimulatedPlayersMax = 1 };
    private readonly LaterClock _clock = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0, Rules = () => _rules }, new FakeAccounts(), _store.Storage, _said.Enqueue, _clock);
        _server.Bots.Pace = Hurried;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
        var errors = _said.Where(line => line.Contains("Exception")).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
    }

    private bool Start()
    {
        if (MapTests.Client is not { } folder)
            return false;
        _server.UseClient(folder);
        _server.Start();
        return true;
    }

    private WakfuConnection[] Bots => [.. _server.Parts.Population.Everybody().Where(each => each.IsSimulated)];

    private static async Task UntilAsync(Func<bool> done, string what, int seconds = 30)
    {
        long began = Stopwatch.GetTimestamp();
        while (!done())
        {
            Assert.True(Stopwatch.GetElapsedTime(began).TotalSeconds < seconds, $"not in {seconds} seconds: {what}");
            await Task.Delay(20);
        }
    }

    private async Task<WakfuConnection> BotAsync()
    {
        await UntilAsync(() => Bots.Length > 0, "a simulated player in the world");
        return Bots[0];
    }

    /// <summary>Somebody comes in where the simulated player is.</summary>
    private async Task<(FakeClient Client, long Id)> BesideAsync(WakfuConnection bot)
    {
        long id = _store.Add(new WakfuCharacter(0, Person.Length, Person, 8, [1, 2], bot.Character!.Place) { IsNew = false, Experience = Experience.Of(20) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, Person);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(Person).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        return (client, id);
    }

    private static async Task HearOfAsync(FakeClient client, string name, long actor)
    {
        byte[] wanted = new WireWriter().Long(actor).ToArray();
        for (int left = 300; left > 0; left--)
            if ((await client.WaitForAsync(name)).Rest().AsSpan().IndexOf(wanted) >= 0)
                return;
        Assert.Fail($"{name} of {actor} never came");
    }

    [Fact]
    public void Field_workers_keep_one_patrol_in_each_nation_and_do_not_strip_scarce_stock()
    {
        var roster = Enumerable.Range(1, WorldCrowd.Regular).Select(slot => CitizenProfile.Identity(slot, 36, Busy))
            .Where(CitizenProfile.FieldWorker).Select(CitizenProfile.For).ToArray();
        Assert.Equal(8, roster.Length);
        foreach (int nation in NationHandler.All)
        {
            Assert.Single(roster, p => p.Nation == nation && p.Job == Vocation.Ranger);
            Assert.Single(roster, p => p.Nation == nation && p.Job is Vocation.Poacher or Vocation.Grower);
        }
        var target = new Jondo.Wakfu.Server.Crafts.HarvestConditions(31, default, new Wanted(1, 10, 25), 26);
        Assert.True(SimulatedPlayer.MayCut(target, false, 0, 98));
        Assert.False(SimulatedPlayer.MayCut(target with { Count = 25 }, false, 0, 0));
        Assert.False(SimulatedPlayer.MayCut(target with { Count = 10 }, false, 0, 0));
        Assert.True(SimulatedPlayer.MayCut(target with { Count = 10 }, true, -50, 0));
        Assert.False(SimulatedPlayer.MayCut(target with { Count = 10 }, true, -60, 0));
        Assert.False(SimulatedPlayer.MayCut(target with { Count = 5 }, true, 0, 0));
        Assert.False(SimulatedPlayer.MayCut(target with { Wish = null }, true, 0, 0));
    }

    [Fact]
    public void Delegates_do_not_scale_with_crowd_size_and_respond_to_the_mandate()
    {
        var roster = Enumerable.Range(1, WorldCrowd.Regular).Select(slot => CitizenProfile.Identity(slot, 36, Busy)).ToArray();
        Assert.Equal(36, roster.Distinct().Count());
        var citizens = roster.Where(CitizenProfile.Delegate).Select(CitizenProfile.For).ToArray();
        foreach (int nation in NationHandler.All)
        {
            Assert.Equal(3, citizens.Count(c => c.Nation == nation));
            Assert.Equal(2, citizens.Count(c => c.Nation == nation && c.Ambition >= 80));
        }
        var standard = Enumerable.Range(1, 20).Select(slot => CitizenProfile.Identity(slot, 20, Busy)).ToArray();
        Assert.Equal(4, standard.Count(CitizenProfile.Merchant));
        Assert.Equal(4, standard.Where(CitizenProfile.Delegate).Select(CitizenProfile.For).Select(p => p.Nation).Distinct().Count());
        var voter = citizens.First(c => c.Job == Vocation.Grower);
        int Rank(bool incumbent, int likes, int dislikes, int stability) =>
            NationHandler.Appeal(voter, 707, 44, 1000, incumbent, new(30, 10, likes, dislikes), stability, 10);
        Assert.True(Rank(true, 9, 0, 100) > Rank(false, 0, 0, 0));
        Assert.True(Rank(true, 0, 9, 0) < Rank(false, 0, 0, 100));
    }

    [Fact]
    public async Task Delegates_pay_once_vote_late_and_take_office_only_after_the_poll()
    {
        if (MapTests.Client is null) return;
        var start = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        _clock.Later = start.AddHours(8) - DateTimeOffset.UtcNow;
        _rules = _rules with { SimulatedPlayersMax = 201 };
        _server.Bots.Pace = Hurried with { Idling = Within(2, 4) };
        Start();
        var store = _store.Storage.Nations;
        var nations = _server.Parts.Nations;
        WakfuConnection[] Delegates() => Bots.Where(c => c.InWorld && CitizenProfile.Delegate(c.Account!.Id)).ToArray();
        await UntilAsync(() => Delegates().Length == 12, "campaigners arrive", 60);
        var delegates = Delegates();
        foreach (var voter in delegates) await nations.ParticipateAsync(voter);
        foreach (var nation in NationHandler.All)
        {
            var candidates = store.Candidates(nation, start);
            Assert.Equal(2, candidates.Count);
            Assert.All(candidates, c => Assert.Equal(0, c.Votes));
            Assert.Null(store.Governor(nation));
        }
        foreach (var bot in delegates.Where(c => CitizenProfile.For(c.Account!.Id).Ambition >= 80))
            Assert.Equal(300, _store.Storage.Items.Kamas(bot.Account!.Id));
        var excluded = delegates.First(c => CitizenProfile.For(c.Account!.Id).Ambition < 80).Character!;
        store.AddScore(excluded.Id, excluded.Nation, -51);
        _clock.Later += TimeSpan.FromHours(32);
        await Task.WhenAll(delegates.Concat(delegates).Select(nations.ParticipateAsync));
        foreach (var nation in NationHandler.All)
            Assert.Equal(nation == excluded.Nation ? 2 : 3, store.Candidates(nation, start).Sum(c => c.Votes));
        _clock.Later += TimeSpan.FromHours(12);
        await nations.SettleAsync();
        foreach (var voter in delegates) await nations.ParticipateAsync(voter);
        foreach (var nation in NationHandler.All)
        {
            var winner = store.Governor(nation)!;
            Assert.Equal(store.Candidates(nation, start)[0].CharacterId, winner.CharacterId);
            Assert.NotEmpty(winner.Speech);
            Assert.True(store.Ministers(nation).ContainsKey(Minister.Deputy));
            Assert.True(store.Links(nation, false).Count <= 1);
            foreach (var ally in store.Links(nation, false).Keys)
                Assert.Equal(1, store.Links(ally, false)[nation]);
        }
    }

    [Fact]
    public void Traders_react_to_sales_and_supply_with_price_guards()
    {
        Assert.Equal(11, MarketHandler.Quote(10, [], null, 0, 50));
        Assert.Equal(8, MarketHandler.Quote(10, [], null, 10, 50));
        Assert.Equal(13, MarketHandler.Quote(10, [13, long.MaxValue, 10], null, 1, 65));
        Assert.InRange(MarketHandler.Quote(10, [long.MaxValue], long.MaxValue, 0, 99), 5, 30);
        Assert.InRange(MarketHandler.Quote(10, [1], 1, 90, 0), 5, 30);
    }

    [Fact]
    public async Task Merchants_restock_a_missing_staple_once_and_pay_for_it()
    {
        if (MapTests.Client is null) return;
        _rules = _rules with { SimulatedPlayersMax = 36 };
        // They come in and then do nothing by themselves: what is ordered is what the test orders, however slow the machine is.
        _server.Bots.Pace = Hurried with { Idling = Within(3600, 3601) };
        Start();
        var store = _store.Storage;
        WakfuConnection? Trader() => Bots.FirstOrDefault(b => b is { InWorld: true, Changes: false, Belongings: not null, Character: { Place: var at } }
            && CitizenProfile.Merchant(b.Account!.Id) && _server.Bots.Ground!.ToMarket(at) is { Steps.Count: 0 });
        await UntilAsync(() => Trader() is not null, "a trader at a board", 90);
        var bot = Trader()!;
        long account = bot.Account!.Id;
        var market = _server.Bots.Market!;
        var missing = MarketHandler.Staples[0];
        long before = store.Items.Kamas(account);
        var attempts = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() => market.OrderAsync(bot, missing.Kind, missing.Anchor))));
        Assert.Equal(1, attempts.Count(x => x));
        var order = Assert.Single(store.Deals.All().OfType<Entry>(), e => e.OrderedAt > 0 && e.Account == account);
        Assert.Equal(6, order.Left);
        Assert.True(before - store.Items.Kamas(account) >= 6 * (missing.Anchor / 2));
        Assert.False(await market.OrderAsync(bot, -1, 1));
        var sold = order with { Left = 0, Open = false };
        Assert.False(MarketHandler.CanOrder(order.OrderedAt + 599999, account, missing.Kind, [sold]));
        Assert.True(MarketHandler.CanOrder(order.OrderedAt + 600000, account, missing.Kind, [sold]));
        Assert.False(MarketHandler.CanOrder(order.OrderedAt + 600000, account + 1, missing.Kind, [order]));
        Assert.Empty(store.Deals.All().OfType<Sale>());
    }

    [Fact]
    public async Task Volunteers_enter_both_camps_through_the_active_nation_gates()
    {
        if (MapTests.Client is null) return;
        var saturday = new DateTimeOffset(2027, 1, 2, 9, 59, 54, TimeSpan.Zero);
        _clock.Later = saturday - DateTimeOffset.UtcNow;
        _rules = _rules with { SimulatedPlayersMax = 201 };
        Start();
        var battles = _server.Bots.Battles!;
        Assert.Null(battles.Volunteer(-1));
        _clock.Later += TimeSpan.FromMinutes(1);
        await UntilAsync(() => battles.Volunteer(0) != null, "Saturday battle opens");
        var defenders = battles.Volunteer(0)!;
        var attackers = battles.Volunteer(1)!;
        Assert.Equal(defenders.BattleId, attackers.BattleId);
        Assert.NotEqual(defenders.Nation, attackers.Nation);
        Assert.NotEqual(defenders.Account, attackers.Account);
        Assert.Null(battles.Volunteer(8));
        bool Inside(long account) => Bots.Any(b => b.Account?.Id == account && battles.IsIn(b));
        await UntilAsync(() => Inside(defenders.Account) && Inside(attackers.Account), "both sides enter", 60);
        await UntilAsync(() => Bots.Any(b => b.Account?.Id == defenders.Account && battles.Objective(b, defenders) is { Door: 0, Leave: false }),
            "walk out of the defenders' camp", 40);
    }

    [Fact]
    public async Task Traders_list_real_stock_once_and_do_not_trade_with_each_other()
    {
        if (MapTests.Client is null) return;
        _rules = _rules with { SimulatedPlayersMax = 36 };
        Start();
        var store = _store.Storage;
        await UntilAsync(() => store.Deals.All().OfType<Entry>().Any(each => !MarketHandler.IsStall(each.Account)), "a listing at a real board");
        var entry = store.Deals.All().OfType<Entry>().First(each => !MarketHandler.IsStall(each.Account));
        Assert.True(CitizenProfile.Merchant(entry.Account));
        Assert.InRange(entry.Left, 3, 10);
        Assert.InRange(store.Items.Kamas(entry.Account), 0, 900);
        var trader = _store.Of(entry.Account).Single();
        int remaining = store.Items.Of(trader.Id).Where(i => i.Kind == entry.Item.Kind).Sum(i => i.Quantity);
        Assert.InRange(remaining + entry.Left, 12, 30);
        _server.Bots.Maker!.Of(entry.Account, trader.Place, new Random(2));
        Assert.Equal(remaining, store.Items.Of(trader.Id).Where(i => i.Kind == entry.Item.Kind).Sum(i => i.Quantity));
        Assert.Empty(store.Deals.All().OfType<Purchase>());
    }

    [Fact]
    public void Citizens_have_stable_schedules_and_all_four_capitals()
    {
        var accounts = Enumerable.Range(0, 10000).Select(i => SimulatedAccounts.First + WorldCrowd.First + i);
        var profiles = accounts.Select(CitizenProfile.For).ToArray();
        Assert.Equal(profiles, accounts.Select(CitizenProfile.For).ToArray());
        Assert.Equal(6, profiles.Select(p => p.Job).Distinct().Count());
        Assert.Equal(4, profiles.Select(p => p.Capital).Distinct().Count());
        Assert.All(profiles, p =>
        {
            var day = Enumerable.Range(0, 24).Select(p.At).Distinct().ToList();
            Assert.Contains(Destination.Market, day);
            Assert.Contains(Destination.Home, day);
            Assert.Contains(Destination.Transit, day);
        });
    }

    [Theory]
    [InlineData(201)]
    [InlineData(1200)]
    public async Task Large_populations_share_a_bounded_pool_of_sessions(int total)
    {
        _rules = _rules with { SimulatedPlayersMax = total };
        _server.Bots.Pace = new BotPace();
        if (!Start())
            return;
        var bots = _server.Bots;
        await UntilAsync(() => bots.Count == 48 && bots.Walking == total - 48 && Bots.Length == 48, $"{total} players", 240);
        await UntilAsync(() => bots.Walks > total / 5, "they walk about", 60);
        var all = Enumerable.Range(0, total - WorldCrowd.Regular).Select(index => _store.Of(SimulatedAccounts.First + WorldCrowd.First + index).Single()).ToArray();
        Assert.Equal(total - WorldCrowd.Regular, all.Select(each => each.Name).Distinct().Count());
        Assert.True(all.Select(each => each.Place.World).Distinct().Count() >= 20);
        Assert.True(all.Select(each => bots.Looks.OutfitOf(each.AccountId, each.Id).Costume).Distinct().Count() > 40);
        var clothes = all.Select(each => string.Join(",", bots.Seen(each).Select(piece => piece.Kind))).ToHashSet();
        Assert.True(clothes.Count > all.Length * 3 / 4, $"{clothes.Count} combinations");
        // Where most of them are together: one by itself may stand still for a minute, or go to play.
        var middle = all.MaxBy(one => all.Count(other => Population.InSight(one.Place, other.Place)))!;
        var ids = all.Select(each => each.Id).ToHashSet();
        long id = _store.Add(new WakfuCharacter(0, Person.Length, Person, 8, [1, 2], middle.Place) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, Person);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(Person).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            // Count elapsed time, not unrelated monster walks in a crowded area.
            long until = Environment.TickCount64 + 90000;
            while (Environment.TickCount64 < until)
            {
                long moving = (await client.WaitForAsync("ActorWalk")).Long();
                if (ids.Contains(moving) && client.HasHeard("ActorSpawn", moving))
                    return;
            }
            Assert.Fail("No lightweight walker seen by a player");
        }
    }

    [Fact]
    public async Task A_recruit_enters_the_leaders_copy_at_the_chosen_difficulty()
    {
        if (!Start())
            return;
        long id = _store.Add(new WakfuCharacter(0, Person.Length, Person, 8, [1, 2], new Place(796, -71, 97, 20))
            { IsNew = false, Experience = Experience.Of(130) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, Person);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(Person).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".bots 1").ToArray());
            await client.WaitForAsync("PartyUpdate");
            var leader = _server.Parts.Population.Everybody().Single(each => !each.IsSimulated);
            var recruit = Assert.Single(_server.Bots.Parties.With(leader), each => each.IsSimulated);
            Assert.Equal(130, Experience.LevelAt(recruit.Character!.Experience));
            await client.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(21779).Int(1502).Bool(false).Int(5).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await UntilAsync(() => recruit.Run?.Level == 5 && recruit.InWorld, "the recruit in the dungeon", 12);
            Assert.True(leader.Character!.Place.IsWith(recruit.Character!.Place));
            Assert.NotEqual(0, recruit.Character.Place.Copy);
            Assert.Equal(1, _server.Bots.Count);
            var target = _server.Parts.Population.Monsters!.With(leader.Character.Place).SelectMany(group => group.Monsters)
                .MinBy(monster => BotGround.Far(monster.Place, leader.Character.Place))!;
            Assert.InRange(BotGround.Far(target.Place, leader.Character.Place), 0, 25);
            await client.SayAsync("FightAttackRequest", WorldChannel, new WireWriter().Long(target.Id).Int(target.Place.X).Int(target.Place.Y).Short(target.Place.Altitude).ToArray());
            await UntilAsync(() => _server.Parts.Fights.Of(recruit) is { } fight && fight == _server.Parts.Fights.Of(leader), "the recruit in its leader's fight", 8);
        }
    }

    [Fact]
    public async Task An_adventurer_meets_Otomai_and_trains_in_the_dojo()
    {
        _server.Bots.Pace = Hurried with { Coming = Within(120, 120), PerCell = TimeSpan.FromMilliseconds(10) };
        _rules = _rules with { SimulatedPlayersMax = 5 };
        if (!Start())
            return;
        await UntilAsync(() => Bots.Any(each => each.Account!.Id == SimulatedAccounts.First + 5), "an adventurer");
        var bot = Bots.Single(each => each.Account!.Id == SimulatedAccounts.First + 5);
        long id = bot.Character!.Id;
        await UntilAsync(() => _store.Storage.Quests.Of(id).Goals.Contains(10574), "the first dojo exercise", 45);
        Assert.True(_store.Storage.Quests.Of(id).Goals.IsSupersetOf([10613, 10596, 10614, 10606]));
        Assert.Contains(5160, _store.Storage.Quests.Of(id).Started.Keys);
    }

    [Fact]
    public async Task With_the_setting_off_there_is_nobody_and_nothing_is_kept()
    {
        _rules = new WakfuRules();
        if (!Start())
            return;
        await Task.Delay(1000);
        Assert.Equal(0, _server.Bots.Count);
        Assert.Empty(_server.Parts.Population.Everybody());
        Assert.Empty(_store.Of(SimulatedAccounts.First + 1));
        Assert.Empty(_said);
    }

    [Fact]
    public async Task One_comes_in_is_seen_walking_and_goes_when_the_setting_does()
    {
        if (!Start())
            return;
        WakfuConnection bot = await BotAsync();
        WakfuCharacter character = bot.Character!;
        Assert.True(CharacterNames.IsValid(character.Name));
        Assert.True(bot.Account!.Id > SimulatedAccounts.First);
        Assert.Contains(character.Breed, Enumerable.Range(1, 20).Except([17]));
        (FakeClient client, _) = await BesideAsync(bot);
        using (client)
        {
            await HearOfAsync(client, "ActorSpawn", character.Id);
            await HearOfAsync(client, "ActorWalk", character.Id);
            _rules = _rules with { SimulatedPlayers = false };
            long began = Stopwatch.GetTimestamp();
            await HearOfAsync(client, "ActorDespawn", character.Id);
            Assert.True(Stopwatch.GetElapsedTime(began).TotalSeconds < 10);  // with the whole suite running beside it
            await UntilAsync(() => _server.Bots.Count == 0, "all of them gone");
            Assert.False(_server.IsHere(bot.Account.Id));

            _rules = _rules with { SimulatedPlayers = true };
            Assert.Equal(character.Id, (await BotAsync()).Character!.Id);        // the same one, as anybody would come back
        }

        Assert.DoesNotContain(_said, line => line.Contains($"character {character.Id} ") || line.Contains($"account {SimulatedAccounts.First + 1}"));
    }

    [Fact]
    public async Task It_fights_monsters_to_the_end_and_goes_on()
    {
        if (MapTests.Client is null)
            return;
        _server.Bots.Pace = Hurried with { Towns = 0, BetweenFights = Within(0.05, 0.1), Thinking = Within(0.01, 0.02) };
        _rules = _rules with { SimulatedPlayersMax = 4 };
        Start();
        await UntilAsync(() => _server.Bots.Record.Fought >= 3, "three fights over", seconds: 100);
        await UntilAsync(() => Bots.Any(bot => !_server.Parts.Fights.IsFighting(bot) && !_server.Parts.Fights.IsDead(bot)), "one of them out of its fight and alive");
    }

    [Fact]
    public async Task It_takes_a_friendly_duel_and_does_not_keep_anybody_waiting()
    {
        // A duel is off when one of both has gone far: it stays a while where it is.
        _server.Bots.Pace = Hurried with { Idling = Within(5, 6) };
        if (!Start())
            return;
        WakfuConnection bot = await BotAsync();
        (FakeClient client, long own) = await BesideAsync(bot);
        using (client)
        {
            await HearOfAsync(client, "ActorSpawn", bot.Character!.Id);
            await client.SayAsync("DuelRequest", WorldChannel, new WireWriter().Long(bot.Character.Id).Int(0).Int(0).Short(0).Bool(false).Byte(DuelRequest.Friendly).ToArray());
            await client.WaitForAsync("FightCreation");
            Fight fight = _server.Parts.Fights.Of(bot)!;
            Assert.Equal(FightKind.Duel, fight.Kind);
            fight.Fighters.Single(each => each.Id == own).SetHealth(10_000_000, most: true);      // it may be of any level, and beat it at once
            await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
            long its = 0;
            Fighter? called = null;                      // what obeys whoever has called it: that is its to play too
            bool obeyed = false;
            for (int turns = 0; turns < 9 && !fight.Over; turns++)
            {
                WireReader turn = await client.WaitForAsync("FighterTurnStart");
                turn.Raw(turn.Left - 2 * sizeof(long));
                long whose = turn.Long();
                obeyed |= whose == called?.Id;
                if (whose == own)
                {
                    if (called is null)
                    {
                        const int blackBowMeow = 7944;
                        Fighter master = fight.Fighters.Single(each => each.Who.Client == bot);
                        FightSpell card = new FightSpells(new SpellBook(MapTests.Client!), Monster.All(MapTests.Client!)).Of([blackBowMeow], 40)[0];
                        Fighter[] before = [.. fight.Fighters];              // it may have called one of its own already
                        new SpellRun(fight, card).Go(master, fight.Arena.Nearest(master.Cell).First(fight.IsFree));
                        called = fight.Fighters.Except(before).Single(each => each.Summoner == master && each.ActsAlone == false);
                    }

                    await client.SayAsync("FighterTurnEndRequest", WorldChannel, new WireWriter().Long(own).Short(fight.Round).ToArray());
                }
                else
                {
                    long began = Stopwatch.GetTimestamp();
                    its++;
                    await client.WaitForAsync("FighterTurnEnd");
                    Assert.True(Stopwatch.GetElapsedTime(began).TotalSeconds < 3);
                }
            }

            Assert.True(its > 0 && (obeyed || fight.Over));
            await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
            await UntilAsync(() => !_server.Parts.Fights.IsFighting(bot), "the duel over");
            await UntilAsync(() => bot.Walk.Count > 0, "it walks again");
        }
    }

    /// <summary>
    /// Its client shows who gets ready only once it has drawn the ground, and the server's players said it long before: they seemed not to come. It
    /// is the same for whoever they are fought by, with their leave or without it.
    /// </summary>
    [Theory]
    [InlineData(FightKind.Duel)]
    [InlineData(FightKind.Players)]
    public async Task It_gets_ready_when_a_person_can_see_it_and_fights_back(FightKind kind)
    {
        const double least = 1.5;
        // It stays where it is: on a slow machine it had walked too far away for a fight by the time it was asked.
        _server.Bots.Pace = Hurried with { Idling = Within(180, 181), Placing = Within(least, least + 0.3) };
        if (!Start())
            return;
        _server.Parts.Fights.MayAttack = (_, _) => true;
        WakfuConnection bot = await BotAsync();
        (FakeClient client, long own) = await BesideAsync(bot);
        using (client)
        {
            await HearOfAsync(client, "ActorSpawn", bot.Character!.Id);
            Place at = bot.Character.Place;
            if (kind == FightKind.Duel)
                await client.SayAsync("DuelRequest", WorldChannel, new WireWriter().Long(bot.Character.Id).Int(0).Int(0).Short(0).Bool(false).Byte(DuelRequest.Friendly).ToArray());
            else
                await client.SayAsync("FightAttackRequest", WorldChannel, new WireWriter().Long(bot.Character.Id).Int(at.X).Int(at.Y).Short(at.Altitude).ToArray());
            await client.WaitForAsync("FightCreationEnd");
            long began = Stopwatch.GetTimestamp();
            WireReader ready = await client.WaitForAsync("FighterReady");
            Assert.InRange(Stopwatch.GetElapsedTime(began).TotalSeconds, least / 2, 10);
            ready.Int();
            Assert.Equal((bot.Character.Id, true), (ready.Long(), ready.Bool()));
            Fight fight = _server.Parts.Fights.Of(bot)!;
            Assert.Equal(kind, fight.Kind);
            Fighter person = fight.Fighters.Single(each => each.Id == own);
            person.SetHealth(10_000_000, most: true);
            int most = person.Health;
            await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
            for (int turns = 0; turns < 40 && person.Health >= most && !fight.Over; turns++)
            {
                WireReader turn = await client.WaitForAsync("FighterTurnStart");
                turn.Raw(turn.Left - 2 * sizeof(long));
                if (turn.Long() == own)
                    await client.SayAsync("FighterTurnEndRequest", WorldChannel, new WireWriter().Long(own).Short(fight.Round).ToArray());
                else
                    await client.WaitForAsync("FighterTurnEnd");
            }

            Assert.True(person.Health < most, $"it never hurt anybody: round {fight.Round}, over {fight.Over}, {string.Join(", ", fight.Fighters.Select(each => $"{each.Id} breed {each.Who.Breed} at {each.Cell} health {each.Health} away {fight.IsAbsent(each.Who.Client!)}"))}");
        }
    }

    [Fact]
    public async Task One_that_is_not_wanted_any_more_ends_its_fight_with_a_person_first()
    {
        _server.Bots.Pace = Hurried with { Idling = Within(5, 6) };
        if (!Start())
            return;
        WakfuConnection bot = await BotAsync();
        (FakeClient client, _) = await BesideAsync(bot);
        using (client)
        {
            await HearOfAsync(client, "ActorSpawn", bot.Character!.Id);
            await client.SayAsync("DuelRequest", WorldChannel, new WireWriter().Long(bot.Character.Id).Int(0).Int(0).Short(0).Bool(false).Byte(DuelRequest.Friendly).ToArray());
            await client.WaitForAsync("FightCreationEnd");
            Fight fight = _server.Parts.Fights.Of(bot)!;
            foreach (Fighter each in fight.Fighters)
                each.SetHealth(10_000_000, most: true);
            await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
            await client.WaitForAsync("FighterTurnStart");
            _rules = _rules with { SimulatedPlayers = false };
            await Task.Delay(1_500);
            Assert.True(!fight.Over && fight.Fighters.Any(each => each.Who.Client == bot) && !fight.IsAbsent(bot), "it has left the fight");
            await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
            await UntilAsync(() => Bots.Length == 0, "gone once the fight is over");
        }
    }

    [Fact]
    public async Task It_says_no_to_parties_exchanges_and_other_duels()
    {
        if (!Start())
            return;
        WakfuConnection bot = await BotAsync();
        (FakeClient client, _) = await BesideAsync(bot);
        using (client)
        {
            await HearOfAsync(client, "ActorSpawn", bot.Character!.Id);
            await client.SayAsync("PartyInviteRequest", WorldChannel, new WireWriter().Byte(1).Long(0).Long(0).Byte(0).ShortText(bot.Character.Name).ToArray());
            WireReader error = await client.WaitForAsync("PartyError");
            error.Byte();
            Assert.Equal(PartyError.Refused, error.Int());

            await client.SayAsync("DuelRequest", WorldChannel, new WireWriter().Long(bot.Character.Id).Int(0).Int(0).Short(0).Bool(false).Byte(DuelRequest.InArena).ToArray());
            Assert.Equal(DuelAnswer.Refused, (await client.WaitForAsync("DuelAnswer")).Byte());

            WakfuConnection me = _server.Parts.Population.Everybody().Single(each => !each.IsSimulated);
            me.Character = me.Character! with { Place = bot.Character.Place };           // it may have gone too far for that
            await client.SayAsync("ExchangeRequest", WorldChannel, new WireWriter().Long(bot.Character.Id).ToArray());
            List<byte> answers = [];
            while (answers.Count == 0 || answers[^1] == ExchangeAnswer.Asked)
            {
                WireReader answer = await client.WaitForAsync("ExchangeAnswer");
                answer.Long();
                answers.Add(answer.Byte());
            }

            Assert.Equal([ExchangeAnswer.Asked, ExchangeAnswer.Refused], answers);
        }
    }

    [Fact]
    public async Task There_are_never_more_than_the_most_and_they_say_goodbye_when_the_server_stops()
    {
        _rules = _rules with { SimulatedPlayersMax = 6 };
        if (!Start())
            return;
        await UntilAsync(() => Bots.Length >= 3, "half of them at least");
        for (int left = 60; left > 0; left--)
        {
            Assert.InRange(_server.Bots.Count, 1, 6);
            await Task.Delay(50);
        }

        // A rotating session may leave between two reads of its character.
        // Count and compare the same snapshot of characters in the world.
        var positions = Bots.Select(bot => bot.Character).OfType<WakfuCharacter>().Select(who => who.Place).ToArray();
        Assert.InRange(positions.Length, 2, 6);
        Assert.True(positions.Distinct().Count() > 1);
        _rules = _rules with { SimulatedPlayersMax = 2 };
        await UntilAsync(() => _server.Bots.Count <= 2, "only two of them");

        long began = Stopwatch.GetTimestamp();
        await _server.DisposeAsync();
        Assert.True(Stopwatch.GetElapsedTime(began).TotalSeconds < 10);  // with the whole suite running beside it
        Assert.Equal(0, _server.Bots.Count);
        Assert.Empty(_server.Parts.Population.Everybody());
        await InitializeAsync();                                 // for the end of the test, which stops it again
    }

    [Fact]
    public void Each_is_of_some_breed_and_dressed_for_its_level()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyList<BreedLook> looks = BreedLook.All(folder);
        Assert.Equal(19, looks.Select(look => look.Breed).Distinct().Count());
        Assert.All(looks, look => Assert.True(look is { Heads: > 0, Clothes.Count: > 0 } && look.Clothes[0].ContainsKey(BreedLook.Skin)));

        _server.UseClient(folder);
        var dice = new Random(1);
        for (int number = 1; number <= 30; number++)
        {
            WakfuCharacter made = _server.Bots.Maker!.Of(SimulatedAccounts.First + number, new Place(527, 0, 32, 0), dice)!;
            var preset = Assert.Single(_store.Storage.Looks.Presets(made.AccountId));
            Assert.NotNull(preset.First(CosmeticKind.Costume));
            Assert.Equal(preset.Id, _store.Storage.Looks.InUse(made.AccountId)[made.Id]);
            int level = Experience.LevelAt(made.Experience);
            BreedLook[] own = [.. looks.Where(look => look.Breed == made.Breed)];
            Assert.Equal(own.Length, own.Select(look => look.Sex).Distinct().Count());
            Assert.Equal((byte)(new ProtoReader(made.Appearance).Number(12) ?? 9), made.Sex);
            var (builds, _) = _store.Storage.Builds.Of(made.Id);
            var items = _store.Storage.Items.Of(made.Id);
            var kinds = new ItemBook(folder).Items;
            Assert.Equal(builds.Single().Worn.Values.Order(), items.Select(item => item.Uid).Order());
            Assert.All(items, item => Assert.InRange(kinds[item.Kind].Level, 0, level));
            Assert.True(new AbilityBook(folder).Allows(builds.Single().Points, level));
            Assert.True(level < 30 || items.Count >= 8, $"level {level} with {items.Count}");
        }
    }
}
