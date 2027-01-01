using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The challenges of the territories: that all of them are read, belong somewhere and have somebody or something in them.</summary>
public sealed class ChallengeTests
{
    [Fact]
    public void Every_challenge_has_its_place_and_something_to_do()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Challenge> all = Challenge.All(folder);
        Assert.Equal(1238, all.Count);
        Assert.True(all.Values.Count(each => each.Kind != ChallengeKind.Archmonster && !(each.Steps.Count == 1 && each.Rewards.Count > 0 && each.Variables.Count > 0)) <= 1);

        IReadOnlyDictionary<int, IReadOnlyList<int>> groups = Challenge.GroupsIn(new WakfuSettings().ContentFolder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        Assert.All(groups.Values.SelectMany(group => group), kind => Assert.True(kinds.ContainsKey(kind), $"{kind}"));
        IReadOnlyDictionary<int, Resource> resources = Resource.All(folder);
        int[] empty = [.. all.Values.Where(each => each.Of("ressourceRefId") is > 0 and var resource
            ? !resources.ContainsKey(resource)
            : each.Breeds.Count == 0 && each.Of("specialBreedId") == 0 && each.Of("userGroupTemplateId") != 0 && !groups.ContainsKey(each.Of("userGroupTemplateId"))).Select(each => each.Id)];
        Assert.True(empty.Length <= 4, string.Join(" ", empty));

        IReadOnlyDictionary<int, IReadOnlyList<(int Challenge, string When)>> lists = Challenge.Lists(folder);
        Assert.All(lists.Values.SelectMany(list => list), each => Assert.True(all.ContainsKey(each.Challenge)));
        Assert.True(Protector.All(folder).Count(each => lists.ContainsKey(each.Challenges)) > 90);
    }

    /// <summary>
    /// The environmental quests come by themselves, as the client and its news of 1.90 and 1.92 have them, unless who runs the server does
    /// not want it: then only what a quest somebody has been given asks for does.
    /// </summary>
    [Fact]
    public async Task Without_the_setting_only_what_a_quest_waits_for_comes_up()
    {
        if (MapTests.Client is not { } folder)
            return;
        Assert.True(new WakfuRules().EnvironmentalQuests);
        var rules = new WakfuRules { EnvironmentalQuests = false };
        var clock = new LaterClock();
        using var store = new CharacterStore();
        var said = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0, Rules = () => rules }, new FakeAccounts(), store.Storage, said.Enqueue, clock);
        server.UseClient(folder);
        IReadOnlyDictionary<int, Challenge> all = Challenge.All(folder);
        var lists = Challenge.Lists(folder);
        QuestBook book = server.Parts.Quests.Book!;
        // A land, one that can come up there, and the quest that asks for it.
        Territories lands = server.Parts.Population.Monsters!.Territories!;
        (Protector land, Place place, int goal, int challenge) = (
            from world in lands.All.Where(each => lists.GetValueOrDefault(each.Protector.Challenges)?.Any(entry => book.ByChallenge.Contains(entry.Challenge)) == true).Select(each => each.World).Distinct()
            from each in lands.Of(world)
            where each.Ground.Count > 0 && lists.ContainsKey(each.Protector.Challenges)
            from entry in lists[each.Protector.Challenges]
            where entry.When.Trim().Length == 0 && all[entry.Challenge].Kind is not (ChallengeKind.Archmonster or ChallengeKind.Hordes) && all[entry.Challenge].Of("ressourceRefId") > 0 && lands.At(each.Ground[0])?.Id == each.Protector.Id
            from wanted in book.ByChallenge[entry.Challenge]
            orderby each.Protector.Id, entry.Challenge
            select (each.Protector, each.Ground[0], wanted, entry.Challenge)).First();
        long id = store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], place) { IsNew = false, Experience = Experience.Of(Math.Max(1, all[challenge].MinLevel)) })!.Id;
        server.Start();
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, "one");
        using FakeClient closes = client;
        await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        // Whoever says nothing for long is taken for gone.
        async Task LaterAsync(double minutes)
        {
            clock.Later += TimeSpan.FromMinutes(minutes);
            await client.SayAsync("PlayedTimeRequest", 3, []);
            await client.WaitForAsync("PlayedTime");
            await server.Challenges.StepAsync();
            Assert.Single(server.Parts.Population.Everybody());
        }

        async Task<bool> ComesAsync()
        {
            for (int turn = 0; turn < 12; turn++)
            {
                await LaterAsync(1.1);
                if (server.Challenges.IsRunning(land.Id))
                    return true;
            }

            return false;
        }

        Assert.False(await ComesAsync());
        WakfuConnection side = server.Parts.Population.Everybody().Single();
        QuestLog log = side.Quests!;
        log.Started[book.OfGoal[goal].Id] = clock.GetUtcNow().ToUnixTimeMilliseconds();
        Assert.True(server.Parts.Quests.WantsChallenge(side, challenge));
        Assert.Equal(land.Id, lands.At(side.Character!.Place)?.Id);
        Assert.True(await ComesAsync(), $"challenge {challenge} of {land.Id} at {place}, level {all[challenge].MinLevel}: {string.Join(" | ", said.TakeLast(6))}");

        // It is over, the quest too, and with the setting back they come as always.
        log.Goals.UnionWith(book.OfGoal[goal].Goals.Select(each => each.Id));
        log.Finished[book.OfGoal[goal].Id] = 1;
        while (server.Challenges.IsRunning(land.Id))
            await LaterAsync(1.1);

        Assert.False(await ComesAsync());
        rules = rules with { EnvironmentalQuests = true };
        Assert.True(await ComesAsync());
    }

    /// <summary>Told by a player: 80 in 100 of what there is, and a fifth of that where the server makes it easier.</summary>
    [Theory]
    [InlineData(100, 5, false, 80)]
    [InlineData(100, 5, true, 16)]
    [InlineData(61, 5, false, 49)]
    [InlineData(61, 5, true, 10)]
    [InlineData(20, 5, true, 5)]             // never less than each has to do
    [InlineData(3, 5, false, 3)]             // nor more than there is
    [InlineData(0, 5, false, 1)]
    public void Together_they_do_most_of_what_there_is(int there, int each, bool easier, int goal) =>
        Assert.Equal(goal, ChallengeHandler.Together(there, each, easier));

    /// <summary>What the client is told of a collaborative quest, with and without the setting, and who hears of an invasion.</summary>
    [Theory]
    [InlineData(ChallengeKind.Beat, false)]
    [InlineData(ChallengeKind.Touch, true)]
    [InlineData(ChallengeKind.Invasion, false)]
    public async Task The_shared_goal_goes_by_what_there_is_and_an_invasion_is_told_of(ChallengeKind kind, bool easier)
    {
        if (MapTests.Client is not { } folder)
            return;
        Assert.False(new WakfuRules().EasierCollaboration);
        var rules = new WakfuRules { EasierCollaboration = easier };
        // In a year that is not that of the clock of its client, which is told when an invasion began and until when it goes on (ClockWatch).
        var clock = new LaterClock { Later = new DateTimeOffset(2027, 3, 10, 12, 0, 0, TimeSpan.Zero) - DateTimeOffset.UtcNow };
        using var store = new CharacterStore();
        IReadOnlyDictionary<int, Challenge> all = Challenge.All(folder);
        await using var server = new WakfuServer(new WakfuSettings { Port = 0, Rules = () => rules }, new FakeAccounts(), store.Storage, _ => { }, clock);
        bool Fits(Challenge each) => each.Kind == kind && each.Rivalry == Rivalry.Collaborative && (each.Breeds.Count > 0 || each.Of("ressourceRefId") > 0);
        bool ready = false;                                          // none begins before the client is where the test wants it
        server.Challenges.Prefer = each => ready && Fits(each);
        server.UseClient(folder);
        Territories lands = server.Parts.Population.Monsters!.Territories!;
        var lists = Challenge.Lists(folder);
        (Protector land, Place place) = (
            from world in lands.Worlds
            from each in lands.Of(world)
            where each.Ground.Count > 0 && lists.TryGetValue(each.Protector.Challenges, out var some) && some.Any(entry => entry.When.Trim().Length == 0 && Fits(all[entry.Challenge]))
            let spot = each.Ground.FirstOrDefault(cell => lands.At(cell)?.Id == each.Protector.Id)
            where spot.World == world
            orderby lists[each.Protector.Challenges].Count, each.Protector.Id
            select (each.Protector, spot)).First();
        long id = store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], place) { IsNew = false, Experience = Experience.Of(lists[land.Challenges].Select(entry => all[entry.Challenge]).First(Fits).MinLevel) })!.Id;
        server.Start();
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, "one");
        using FakeClient closes = client;
        await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        async Task LaterAsync()
        {
            clock.Later += TimeSpan.FromMinutes(1.1);                // whoever says nothing for long is taken for gone
            await client.SayAsync("PlayedTimeRequest", 3, []);
            await client.WaitForAsync("PlayedTime");
            await server.Challenges.StepAsync();
        }

        await client.SayAsync("PlayedTimeRequest", 3, []);           // answered in turn, when the arrival is done with
        await client.WaitForAsync("PlayedTime");
        // It begins while the client is still loading, when it hears nothing.
        WakfuConnection player = server.Parts.Population.Everybody().Single(each => !each.IsSimulated);
        player.AwaitingWorldLoad = true;
        ready = true;
        await server.Challenges.StepAsync();
        for (int turn = 0; turn < 60 && server.Challenges.GoalOf(land.Id) is not { There: > 0 }; turn++)
            await LaterAsync();
        (Challenge now, int wanted, int there) = server.Challenges.GoalOf(land.Id)!.Value;
        Assert.True(Fits(now));
        Assert.True(there >= 10, $"challenge {now.Id} has {there}");
        Assert.Equal(ChallengeHandler.Together(there, now.Of("nbMobForReward") + now.Of("nbResourceForReward"), easier), wanted);
        Assert.InRange(wanted, easier ? there * 16 / 100 : there * 80 / 100, there);
        if (kind != ChallengeKind.Invasion)
            return;
        const int crier = 2184, comes = 17788;
        // The other lands of the world may have one of their own.
        long[][] Calls() => [.. client.Heard.Where(each => each.Name == "SceneMoment").Select(each => new WireReader(each.Body))
            .Where(scene => scene.Byte() == 0 && scene.Int() == comes && scene.Int() == crier).Select(scene => Enumerable.Range(0, scene.Byte()).Select(_ => scene.Long()).ToArray())
            .Where(each => each[0] == land.Zone)];
        async Task LookAsync()
        {
            await server.Challenges.StepAsync();
            await client.SayAsync("PlayedTimeRequest", 3, []);       // what was sent before its answer has come by then
            await client.WaitForAsync("PlayedTime");
        }

        await LookAsync();
        Assert.Empty(Calls());
        player.AwaitingWorldLoad = false;
        server.Challenges.IsShowingFight = each => each == player;
        await LookAsync();
        Assert.Empty(Calls());                                       // in a fight its scene would be lost
        server.Challenges.IsShowingFight = _ => false;
        await LookAsync();
        await LookAsync();
        long[] given = Assert.Single(Calls());                       // as soon as it is there, and once
        for (int turn = 0; turn < 10; turn++)
            await LaterAsync();
        await LookAsync();
        Assert.True(Calls().Length > 1);                             // and again every ten minutes
        Assert.Equal(4, given.Length);
        Assert.Equal(now.Lasts.TotalMilliseconds, given[2] - given[1]);
        Assert.InRange(given[3], given[1], given[2]);
    }

    [Fact]
    public async Task Hordes_take_their_turn_where_nobody_is()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { });
        server.UseClient(folder);
        var monsters = server.Parts.Population.Monsters!;
        var lists = Challenge.Lists(folder);
        var all = Challenge.All(folder);
        var (world, protector) = monsters.Territories!.All.First(each => each.World == 527 && lists[each.Protector.Challenges].Any(entry => all[entry.Challenge].Kind == ChallengeKind.Hordes));
        Assert.False(monsters.IsKept(world, 0));
        Assert.Equal(Satisfaction.All, server.Challenges.Mood(protector));
        Assert.False(monsters.IsKept(world, 0));         // to ask has filled nothing

        // And whoever comes finds as many monsters as the protector wants, for the quest not to go with the first look.
        foreach (Protector each in monsters.Territories.Of(world).Select(land => land.Protector))
            foreach (Wanted wanted in each.Monsters)
            {
                MonsterArea area = monsters.Territories.AreasOf(world).Single(some => some.Name == $"Territory {each.Id}, family {wanted.Family}");
                Assert.InRange((int)Math.Round(area.Groups * Territories.Average(area.Biggest)), wanted.Fewest, wanted.Most);
            }
    }

    /// <summary>Everybody begins alone and at level 1 on the Celestial Island, among groups of up to seven that nobody of that level can beat.</summary>
    [Fact]
    public void Where_everybody_begins_the_groups_are_small_and_as_many_live_there()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        var kinds = Monster.All(folder);
        var territories = new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds));
        IReadOnlyList<MonsterArea> areas = territories.AreasOf(new WakfuSettings().Start.World);
        Assert.NotEmpty(areas);
        Assert.All(areas, area => Assert.InRange(area.SizeFor(new HighestDice()), 1, 2));
        foreach (Protector each in territories.Of(new WakfuSettings().Start.World).Select(land => land.Protector))
            foreach (Wanted wanted in each.Monsters.Where(wanted => areas.Any(area => area.Name.EndsWith($"family {wanted.Family}"))))
                Assert.InRange((int)Math.Round(areas.Single(area => area.Name == $"Territory {each.Id}, family {wanted.Family}") is var own ? own.Groups * Territories.Average(own.Biggest) : 0), wanted.Fewest, wanted.Most);
    }

    private sealed class HighestDice : Random
    {
        public override int Next(int maxValue) => maxValue - 1;
    }

    [Fact]
    public void Groups_of_a_territory_are_of_one_to_seven_as_often_as_the_game_says()
    {
        Assert.Equal(100, Territories.Sizes.Sum());
        Assert.Equal((2.16, 3.85), (Math.Round(Territories.Average(3), 2), Math.Round(Territories.Average(7), 2)));
        MonsterArea all = new(1, 0, 0, 5, 1, [1]) { Biggest = 7, Sizes = Territories.Sizes }, few = all with { Biggest = 3, Sizes = [.. Territories.Sizes.Take(3)] };
        Random dice = new(7);
        int[] drawn = new int[8];
        for (int time = 0; time < 20_000; time++)
        {
            drawn[all.SizeFor(dice)]++;
            Assert.InRange(few.SizeFor(dice), 1, 3);
        }
        Assert.Equal(0, drawn[0]);
        for (int size = 1; size <= 7; size++)
            Assert.InRange(drawn[size] / 200.0, Territories.Sizes[size - 1] - 1.5, Territories.Sizes[size - 1] + 1.5);
    }

    [Fact]
    public void All_horde_conditions_are_evaluated_against_the_current_ecosystem()
    {
        if (MapTests.Client is not { } folder)
            return;
        var protector = new Protector(1, 1, 0, 0, 0) { Monsters = [new(5, 2, 4)], Resources = [new(6, 3, 5)] };
        Satisfaction Mood(int animals, int plants) => HarvestConditions.MoodOf(protector,
            new Ecosystem(1, new Dictionary<int, int> { [5] = animals }, new Dictionary<int, int> { [6] = plants }));
        var all = Challenge.All(folder);
        var hordes = Challenge.Lists(folder).Values.SelectMany(list => list)
            .Where(entry => all[entry.Challenge].Kind == ChallengeKind.Hordes).ToArray();
        Assert.Equal(96, hordes.Select(entry => entry.Challenge).Distinct().Count());
        foreach (var (id, when) in hordes)
        {
            var horde = all[id];
            int leader = horde.Of("specialBreedId");
            var pack = ChallengeHandler.Pack(527, protector, [], horde, [leader, 88, leader, 99]);
            Assert.Equal(leader, pack.Leader);
            Assert.DoesNotContain(leader, pack.Monsters);
            Assert.Equal([88, 99], pack.Monsters);
            if (leader == 5020)
                Assert.Equal(6, horde.Of("userGroupQuantityToSpawn"));
            Assert.False(ChallengeHandler.MayOffer(horde, when.Trim(), () => Mood(1, 3)));
            Assert.False(ChallengeHandler.MayOffer(horde, when.Trim(), () => Mood(2, 6)));
            Assert.True(ChallengeHandler.MayOffer(horde, when.Trim(), () => Mood(2, 5)));
            Assert.True(ChallengeHandler.MayOffer(horde, when.Trim(), () => Mood(4, 3)));
            Assert.False(ChallengeHandler.MayOffer(horde, "other condition", () => Mood(4, 3)));
        }
    }

    [Fact]
    public void A_horde_counts_once_but_every_party_member_meets_the_minimum()
    {
        var territory = new ChallengeHandler.Score();
        var a = new ChallengeHandler.Score();
        var b = new ChallengeHandler.Score();
        ChallengeHandler.Credit(territory, [a, b, b], new ChallengeHandler.Score { Groups = 1, Monsters = 6 });
        Assert.All(new[] { territory, a, b }, score => Assert.Equal((1, 6), (score.Groups, score.Monsters)));
        if (MapTests.Client is not { } folder)
            return;
        var all = Challenge.All(folder);
        var horde = all.Values.First(c => c.Kind == ChallengeKind.Hordes && c.Of("nbGroupForReward") == 1);
        Assert.True(ChallengeHandler.Reaches(horde, a.Monsters, a.Groups, 0));
        Assert.False(ChallengeHandler.Reaches(horde, a.Monsters, 0, 0));
    }

    [Fact]
    public async Task A_challenge_result_keeps_the_scoring_character_when_the_connection_changes()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        using var socket = new TcpClient();
        await socket.ConnectAsync((IPEndPoint)server.LocalEndpoint);
        using var accepted = await server.AcceptTcpClientAsync();
        var visitor = new WakfuConnection(accepted, ProtocolProfile.For("1.94.3"));
        Assert.Empty(ChallengeHandler.Players([visitor]));
        visitor.Character = new WakfuCharacter(7, 9, "Quenaris", 8, [], new Place(527, 1, 1, 0));
        var player = Assert.Single(ChallengeHandler.Players([visitor, visitor]));
        visitor.Character = visitor.Character with { Id = 11 };
        Assert.NotEqual(player.Character.Id, player.Client.Character!.Id);
        visitor.Character = null;
        Assert.Equal(7, player.Character.Id);
        Assert.Empty(ChallengeHandler.Players([visitor]));
    }

    [Fact]
    public void Astrub_gold_rush_pays_the_selected_tier_regardless_of_table_order()
    {
        if (MapTests.Client is not { } folder)
            return;
        var challenges = Challenge.All(folder);
        var rewards = challenges[-963].Rewards;
        for (int rank = 0; rank <= 2; rank++)
            Assert.Equal(rank, ChallengeHandler.RewardIndex(rewards, rank));
        Assert.Equal(4117, Experience.FixedQuest(challenges[-961].Rewards.Single().Experience));
        Assert.Equal(16878, Experience.FixedQuest(rewards[0].Experience));
        foreach (var list in new[] { rewards, rewards.Reverse().ToArray() })
        {
            Assert.Equal(8, list[ChallengeHandler.RewardIndex(list, 0)].Quantity);
            Assert.Equal(4, list[ChallengeHandler.RewardIndex(list, 1)].Quantity);
            Assert.Equal(0, list[ChallengeHandler.RewardIndex(list, 2)].Quantity);
            Assert.Equal(0, list[ChallengeHandler.RewardIndex(list, 12)].Quantity);
        }
        Assert.Equal(-1, ChallengeHandler.RewardIndex([], 0));
    }

    [Fact]
    public void Competition_requires_its_minimum_and_ties_share_the_same_rank()
    {
        var ranks = ChallengeHandler.Ranks([9, 5, 7, 9]);
        Assert.Equal((0, 2, 3), (ranks[9], ranks[7], ranks[5]));
        if (MapTests.Client is not { } folder)
            return;
        var challenge = Challenge.All(folder).Values.First(c => c.Rivalry == Rivalry.Competitive && c.Of("nbMobForReward") == 5);
        Assert.False(ChallengeHandler.Reaches(challenge, 4, 0, 0));
        Assert.True(ChallengeHandler.Reaches(challenge, 5, 0, 0));
    }

    [Fact]
    public void A_natural_archmonster_obeys_the_client_limit_and_its_spawn_clock()
    {
        if (MapTests.Client is not { } folder)
            return;
        var entries = Challenge.Lists(folder).Values.SelectMany(list => list).ToArray();
        var rule = entries.First(e => e.Challenge == -1497).When;
        Assert.True(ChallengeHandler.NaturalSpawn(rule, 4220, 3));
        Assert.False(ChallengeHandler.NaturalSpawn(rule, 4220, 4));
        Assert.False(ChallengeHandler.NaturalSpawn(rule, 4752, 0));
        Assert.False(ChallengeHandler.NaturalSpawn(rule + " and False", 4220, 0));
        Assert.Equal(TimeSpan.FromHours(4), ChallengeHandler.RareDelay(4220));
    }

    [Fact]
    public void All_natural_archmonster_breeds_have_a_documented_timer()
    {
        if (MapTests.Client is not { } folder)
            return;
        var entries = Challenge.Lists(folder).Values.SelectMany(list => list);
        var all = Challenge.All(folder);
        var groups = Challenge.GroupsIn(new WakfuSettings().ContentFolder);
        var natural = entries.Where(e => all[e.Challenge].Kind == ChallengeKind.Archmonster)
            .Select(e => (e.When, Kinds: groups.GetValueOrDefault(all[e.Challenge].Of("userGroupTemplateId")) ?? all[e.Challenge].Breeds))
            .Where(e => e.Kinds is [int breed] && ChallengeHandler.NaturalSpawn(e.When, breed, 0))
            .Select(e => e.Kinds[0]).Distinct().ToArray();
        Assert.Equal(60, natural.Length);
        var timers = natural.ToLookup(ChallengeHandler.RareDelay);
        Assert.Equal(8, timers[TimeSpan.FromHours(1)].Count());
        Assert.Equal(32, timers[TimeSpan.FromMinutes(150)].Count());
        Assert.Equal(20, timers[TimeSpan.FromHours(4)].Count());
        Assert.Contains(1632, timers[TimeSpan.FromHours(1)]);
        Assert.Contains(4752, timers[TimeSpan.FromMinutes(150)]);
        Assert.Contains(4330, timers[TimeSpan.FromHours(4)]);
    }

    [Fact]
    public void Spawn_times_are_local_to_a_breed()
    {
        var at = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.FromHours(1)).AddTicks(123);
        var next = at + ChallengeHandler.RareDelay(4220);
        var timers = new Dictionary<int, DateTimeOffset> { [4220] = next, [4752] = at + ChallengeHandler.RareDelay(4752) };
        Assert.False(ChallengeHandler.Ready(timers, 4220, next.AddTicks(-1)));
        Assert.True(ChallengeHandler.Ready(timers, 4220, next));
        Assert.True(ChallengeHandler.Ready(timers, 4752, at.AddMinutes(150)));
        Assert.True(ChallengeHandler.Ready(new Dictionary<int, DateTimeOffset>(), 4220, at));
    }

    [Fact]
    public void The_ground_of_a_territory_is_that_of_its_protector()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var territories = new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds));
        const long Astrub = 527;
        foreach (var (protector, ground) in territories.Of(Astrub).Where(each => each.Ground.Count > 0))
            foreach (Place place in ground.Where((_, index) => index % 997 == 0))
                Assert.Equal(protector.Id, territories.At(place)?.Id);
    }
}
