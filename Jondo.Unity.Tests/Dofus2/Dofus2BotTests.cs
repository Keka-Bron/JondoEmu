using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// The simulated players of the 2.07 world, through the server's real ports: seen from another character's connection,
/// walking, fighting, answering, and gone when the operator turns them off. Without that client's files nothing is checked.
/// </summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2BotTests(ITestOutputHelper output) : IAsyncLifetime
{
    private readonly (TimeSpan, TimeSpan) _pace = Dofus2Bots.Pace, _breath = Dofus2Bots.Breath;

    public Task InitializeAsync()
    {
        Dofus2Bots.Pace = Dofus2Bots.Breath = (TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(300));
        Dofus2Bots.Orders = (_, _) => Task.CompletedTask;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        TurnOff();
        await UntilAsync(() => Dofus2Bots.Count == 0, 20, "they are all gone");
        Dofus2Rules.Settings.HoldForTests(null);
        (Dofus2Bots.Pace, Dofus2Bots.Breath, Dofus2Bots.Orders) = (_pace, _breath, null);
    }

    private static void Set(Dofus2Rules rules)
    {
        Dofus2Rules.Settings.HoldForTests(rules);
        Dofus2Bots.Refresh();
    }

    private const long GiftForPeople = 777_777;

    private static void TurnOff() => Set(new Dofus2Rules());

    private static async Task UntilAsync(Func<bool> so, int seconds, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!so())
        {
            Assert.True(clock.Elapsed.TotalSeconds < seconds, $"after {seconds} s it is not so: {what}");
            await Task.Delay(50);
        }
    }

    private static async Task<(Dofus2Bot Bot, Dofus2Player Me)> OneAsync()
    {
        DatabaseManager.EnsureAuthDatabase(); // A fresh base, as the CI's, has no auth.db yet.
        Set(new Dofus2Rules { SimulatedPlayers = true, SimulatedPlayersMax = 1, StartingKamas = GiftForPeople, StartingLevel = 60 });
        await UntilAsync(() => Dofus2Bots.All is [{ Me.InWorld: true }], 40, "one is in the world");
        var bot = Dofus2Bots.All[0];
        return (bot, bot.Me!);
    }

    /// <summary>What the seat hears until it has heard that.</summary>
    private static async Task<T> HearsAsync<T>(MsgsSeat seat, Func<T, bool> like, int seconds, List<NetworkMessage>? all = null) where T : NetworkMessage
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var heard = await seat.HeardAsync();
            all?.AddRange(heard);
            if (heard.OfType<T>().FirstOrDefault(like) is { } found) return found;
            Assert.True(clock.Elapsed.TotalSeconds < seconds, $"no {typeof(T).Name} in {seconds} s");
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task With_the_setting_off_there_are_none()
    {
        if (!await Dofus2FrontendTests.StartAsync()) return;
        TurnOff();
        await Task.Delay(500);
        Assert.Equal(0, Dofus2Bots.Count);
        Assert.DoesNotContain(Dofus2World.Online, p => p.Connection.Simulated);
    }

    [Fact]
    public async Task One_comes_in_is_seen_walks_and_leaves_when_it_is_turned_off()
    {
        if (!await Dofus2FrontendTests.StartAsync()) return;
        var (bot, me) = await OneAsync();
        Assert.True(me.Connection.Simulated);
        Assert.StartsWith(Dofus2Bots.NamePrefix, me.Character.Name);
        Assert.NotEqual(GiftForPeople, me.Progress.Kamas);                         // what a new character is given is for people
        Assert.DoesNotContain(me, Dofus2World.People);

        using var seat = await MsgsSeat.ComeAsync(me.MapId, enter: false);
        await seat.EnterAsync();
        var map = (await seat.HeardAsync()).OfType<MapComplementaryInformationsDataMessage>().Last();
        var actor = Assert.IsAssignableFrom<GameRolePlayCharacterInformations>(Assert.Single(map.Actors, a => a.ContextualId == me.ActorId));
        Assert.Equal(me.Character.Name, actor.Name);
        Assert.False(seat.Player.Connection.Simulated);

        int from = me.CellId;
        Dofus2Bots.Orders = (b, p) => b.StrollAsync(p);
        await HearsAsync<GameMapMovementMessage>(seat, m => m.ActorId == me.ActorId, 20);
        await UntilAsync(() => me.CellId != from, 20, "it has got somewhere");

        // Its points are spent, on what it lives by.
        await UntilAsync(() => me.Progress.StatsPoints < 5, 20, "its points are spent");
        output.WriteLine($"level {me.Level}, breed {me.Character.Breed}, map {me.MapId}, wears " +
            string.Join(' ', me.Inventory.Where(i => i.Position != Dofus2Items.Bag).Select(i => $"{i.Position}:{i.Gid}({Dofus2Items.Template(i.Gid)!.Level})")));

        Dofus2Bots.Orders = (_, _) => Task.CompletedTask;
        TurnOff();
        await UntilAsync(() => Dofus2Bots.Count == 0 && Dofus2World.Playing(me.Character.Id) is null, 10, "it is out of the world");
        Assert.Contains(await seat.HeardAsync(), m => m is GameContextRemoveElementMessage gone && gone.Id == me.ActorId);
    }

    [Fact]
    public async Task It_crosses_to_the_next_map()
    {
        if (!await Dofus2FrontendTests.StartAsync()) return;
        var (_, me) = await OneAsync();
        long first = me.MapId;
        Dofus2Bots.Orders = async (b, p) => { if (!await b.TravelAsync(p)) await b.StrollAsync(p); };
        await UntilAsync(() => me.MapId != first && me.InWorld, 180, $"it is on another map than {first}, where it stood on {me.CellId}, "
            + $"with ways out to {string.Join(", ", Dofus2BotPaths.WaysOut(first).Select(w => $"{w.To} by {w.Cells.Count(Dofus2Maps.Reachable(first, me.CellId).Contains)}"))}");
        Assert.True(Dofus2Maps.IsWalkable(me.MapId, me.CellId));
    }

    [Fact]
    public async Task It_fights_a_group_to_its_end()
    {
        if (!await Dofus2FrontendTests.StartAsync()) return;
        var (bot, me) = await OneAsync();
        // Something a third of its level, where it stands.
        var kind = Enumerable.Range(1, 3000).Select(Dofus2Monsters.Kind).OfType<Dofus2MonsterKind>().Where(k => k.Look.BonesId > 0 && !k.Boss)
            .Select(k => (Kind: k, k.Grades[0].Level)).Where(k => k.Level <= Math.Max(8, me.Level * 12 / 10) && k.Level >= me.Level / 4)
            .MinBy(k => Math.Abs(k.Level - me.Level / 3)).Kind;
        var groups = Dofus2Monsters.On(me.MapId);
        int cell = Dofus2Maps.Reachable(me.MapId, me.CellId).First(c => c != me.CellId && Dofus2BotPaths.MayStop(me.MapId, c));
        var group = new Dofus2MonsterGroup { Id = -987_654, MapId = me.MapId, CellId = cell, Monsters = [(kind, kind.Grades[0].Grade)] };
        Assert.True(Dofus2Bot.IsMatch(group, me.Level));
        lock (groups)
        {
            groups.Clear();
            groups.Add(group);
        }
        output.WriteLine($"level {me.Level} breed {me.Character.Breed} against {kind.Id} of level {kind.Grades[0].Level}");
        var clock = Stopwatch.StartNew();
        Dofus2Bots.Orders = (b, p) => b.Fights > 0 ? Task.CompletedTask : b.HuntAsync(p);
        await UntilAsync(() => me.Fight is not null, 25, "it has attacked");
        Assert.Equal(0, Dofus2World.CountOn(me.MapId));
        // It is played in real time with whatever class and element it has been given, and some take their time.
        var board = me.Fight;
        try { await UntilAsync(() => bot.Fights == 1 && me.Fight is null && me.InWorld, 300, "it is back on its map"); }
        catch { output.WriteLine($"map {me.MapId}, {board?.Standing}"); throw; }
        output.WriteLine($"level {me.Level} against {kind.Id} of level {kind.Grades[0].Level}: {clock.Elapsed.TotalSeconds:0} s, life {me.Life}/{me.MaxLife}, energy {Dofus2Souls.EnergyOf(me)}");
    }

    [Fact]
    public async Task It_accepts_a_duel_plays_it_and_gives_it_up_when_they_are_turned_off()
    {
        if (!await Dofus2FrontendTests.StartAsync()) return;
        var (_, me) = await OneAsync();
        using var seat = await MsgsSeat.ComeAsync(me.MapId);
        await seat.DoAsync(new GameRolePlayPlayerFightRequestMessage { TargetId = (uint)me.ActorId, Friendly = true });
        var all = new List<NetworkMessage>();
        Assert.True((await HearsAsync<GameRolePlayPlayerFightFriendlyAnsweredMessage>(seat, _ => true, 15, all)).Accept);
        if (!all.OfType<GameFightStartingMessage>().Any()) await HearsAsync<GameFightStartingMessage>(seat, _ => true, 10, all);
        await seat.DoAsync(new GameContextReadyMessage { MapId = (uint)me.MapId });
        await seat.DoAsync(new GameFightReadyMessage { IsReady = true });
        Assert.True(me.Fight!.HasPeople);

        // The seat only lets its turns go by; the other one plays its own and ends it.
        bool ended = false;
        var clock = Stopwatch.StartNew();
        while (!ended && clock.Elapsed.TotalSeconds < 40)
        {
            foreach (var message in await seat.HeardAsync())
            {
                if (message is GameFightTurnStartMessage turn && turn.Id == seat.Id) await seat.DoAsync(new GameFightTurnFinishMessage());
                if (message is GameFightTurnReadyRequestMessage) await Dofus2World.HandleAsync(seat.Player.Connection, new GameFightTurnReadyMessage { IsReady = true });
                ended |= message is GameFightTurnEndMessage over && over.Id == me.ActorId || message is GameFightEndMessage;
            }
            await Task.Delay(50);
        }
        Assert.True(ended, "it has not played a turn");

        TurnOff();
        // A character of level one may have fallen to its first blow: then the end has been heard already.
        await UntilAsync(() => Dofus2Bots.Count == 0 && seat.Player.Fight is null, 12, "nobody is left waiting in the fight");
        Assert.True(seat.Player.InWorld || seat.Player.Fight is null);
    }

    [Fact]
    public async Task It_says_no_to_parties_and_trades_in_the_others_language()
    {
        if (!await Dofus2FrontendTests.StartAsync()) return;
        var (_, me) = await OneAsync();
        using var seat = await MsgsSeat.ComeAsync(me.MapId);
        seat.Player.Connection.Language = "pt";
        var all = await seat.DoAsync(new PartyInvitationRequestMessage { Name = me.Character.Name });
        Assert.Equal(Dofus2BotTexts.Get("pt", "party"), (await HearsAsync<ChatServerMessage>(seat, m => m.SenderId == me.ActorId, 10, all)).Content);
        Assert.Contains(all, m => m is PartyInvitationCancelledForGuestMessage or PartyRefuseInvitationNotificationMessage or PartyDeletedMessage or PartyLeaveMessage);
        Assert.Single(Dofus2Parties.MembersOf(seat.Player));

        await seat.DoAsync(new ExchangePlayerRequestMessage { ExchangeType = 1, Target = (uint)me.ActorId });
        await HearsAsync<ExchangeLeaveMessage>(seat, _ => true, 10);
        Assert.False(Dofus2Trades.Busy(seat.Player));
    }

    [Fact]
    public async Task There_are_never_more_than_the_most_nor_two_of_one()
    {
        if (!await Dofus2FrontendTests.StartAsync()) return;
        DatabaseManager.EnsureAuthDatabase();
        Set(new Dofus2Rules { SimulatedPlayers = true, SimulatedPlayersMax = 4 });
        int seen = 0;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 12)
        {
            var there = Dofus2World.Online.Where(p => p.Connection.Simulated).ToList();
            Assert.True(there.Count <= 4 && Dofus2Bots.Count <= 4);
            Assert.Equal(there.Count, there.Select(p => p.Character.Name).Distinct().Count());
            seen = Math.Max(seen, there.Count);
            await Task.Delay(50);
        }
        Assert.InRange(seen, 2, 4);

        Set(new Dofus2Rules { SimulatedPlayers = true, SimulatedPlayersMax = 1 });
        await UntilAsync(() => Dofus2Bots.Count <= 1, 20, "those over the new most have gone");
    }

    [Fact]
    public void Their_names_are_their_own_and_their_words_are_in_four_languages()
    {
        var names = Enumerable.Range(1, 200).Select(Dofus2Bots.NameOf).ToList();
        Assert.Equal(200, names.Distinct().Count());
        Assert.All(names, n => Assert.Matches(new Regex("^[A-Z][a-z]{2,19}(-[A-Z]?[a-z]{2,19})?$"), n));
        Assert.Empty(names.Intersect(Enumerable.Range(1, 200).Select(Jondo.Unity.Server.Bots.SimulatedPlayers.NameOf)));
        foreach (string key in Dofus2BotTexts.Keys)
            Assert.Equal(4, new[] { "es", "en", "fr", "pt" }.Select(l => Dofus2BotTexts.Get(l, key)).Where(t => t.Length > 0).Distinct().Count());
    }

    [Fact]
    public async Task Their_walks_are_ones_the_server_takes()
    {
        if (!await Dofus2FrontendTests.StartAsync()) return;
        var dice = new Random(207);
        int walks = 0;
        foreach (var (map, _) in Dofus2Interactives.Zaaps.Take(12))
        {
            int from = Dofus2Maps.NearestWalkable(map, 300);
            var cells = Dofus2Maps.Reachable(map, from).ToList();
            for (int i = 0; i < 10; i++)
            {
                var path = Dofus2BotPaths.Find(map, from, cells[dice.Next(cells.Count)]);
                if (path.Count < 2) continue;
                walks++;
                Assert.Equal(path, Dofus2Maps.WalkOf(map, [.. Dofus2BotPaths.Corners(path).Select(k => (int)(k & 0xFFF))]));
            }
        }
        Assert.True(walks > 50, $"{walks} walks");
    }

    [Fact]
    public async Task Every_class_and_level_has_a_place_and_something_to_wear()
    {
        if (!await Dofus2FrontendTests.StartAsync()) return;
        var dice = new Random(7);
        foreach (int level in new[] { 1, 8, 20, 45, 80, 120, 160, 200 })
        {
            var clock = Stopwatch.StartNew();
            var grounds = Dofus2Monsters.GroundsFor(level, dice);
            Assert.NotEmpty(grounds);
            // Never where there is no street to leave by: in a cave it stayed for good.
            for (int time = 0; time < 60; time++)
            {
                var (map, cell) = Assert.NotNull(Dofus2BotKit.PlaceFor(level, dice));
                var reached = Dofus2Maps.Reachable(map, cell);
                Assert.True(Dofus2BotPaths.WaysOut(map).Any(way => way.Cells.Any(reached.Contains)), $"no way out of {map} from {cell}");
            }
            int matches = grounds.Take(30).Count(m => { var g = Dofus2Monsters.On(m); lock (g) return g.Any(x => Dofus2Bot.IsMatch(x, level)); });
            output.WriteLine($"level {level}: {grounds.Count} maps, {matches} of the first {Math.Min(30, grounds.Count)} with a group for it, {clock.ElapsedMilliseconds} ms");
        }
        for (int breed = 1; breed <= 14; breed++)
            output.WriteLine($"breed {breed}: " + string.Join(' ', Enumerable.Range(1, 12).Select(n => Dofus2BotKit.ElementOf(breed, n).Name).GroupBy(n => n).Select(g => $"{g.Key} x{g.Count()}")));
    }
}
