using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What players told of the journal, the music and the people of the worlds.</summary>
public sealed class PlayerReportTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    private readonly CharacterStore _store = new();
    private readonly HandClock _clock = new();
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

    /// <summary>Somebody who is in a place with some quests, and has just come into the game.</summary>
    private async Task<(FakeClient Client, long Id)> EnterAsync(Place place, int level, Action<QuestLog>? before = null)
    {
        _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], place) { Experience = Experience.Of(level), IsNew = false });
        long id = _store.Of(3).Single().Id;
        if (before is not null)
        {
            QuestLog log = _store.Storage.Quests.Of(id);
            before(log);
            _store.Storage.Quests.Save(id, log);
        }

        (FakeClient me, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        return (me, id);
    }

    [Fact]
    public async Task The_chapters_of_the_saga_are_shown_to_whoever_is_in_the_World_of_Twelve()
    {
        if (MapTests.Client is not { } folder)
            return;
        var quests = Quest.All(folder);
        Assert.Equal(QuestHandler.OffTheFirstIslands, Assert.Single(quests[5165].Goals).Id);
        (FakeClient me, long id) = await EnterAsync(new Place(527, 86, 8, 10), 40);
        using FakeClient client = me;
        while (true)
        {
            WireReader done = await client.WaitForAsync("QuestGoalDone");
            if ((done.Long(), done.Int()) == (id, QuestHandler.OffTheFirstIslands))
                break;
        }
    }

    /// <summary>
    /// The client does not say which way the people look. By our rule it is where there is room in front of them, east when there is as much: cells to stand on in
    /// a strip three wide and five deep, until a wall. Only the sides from which the client can draw them count: nobody would see them from another.
    /// </summary>
    [Fact]
    public void Nobody_looks_at_a_wall_with_room_on_another_side()
    {
        if (MapTests.Client is not { } folder)
            return;
        // Two archaeologists caught in a trap, whoever the traveller comes upon from behind, and the two who listen to a speech.
        HashSet<(long, int, int)> onPurpose = [(718, 16, 12), (718, 12, -36), (718, -54, -14), (1092, -21, 2), (864, 146, 1), (864, 146, -5)];
        var maps = new WorldMaps(folder);
        int RoomTo(Npc npc, int way)
        {
            (int dx, int dy) = new Step((byte)way, 0).Way;
            int room = 0;
            for (int side = -1; side <= 1; side++)
            {
                int at = npc.Altitude;
                for (int far = 1, shut = 0; far <= 5 && shut < 2; far++)
                {
                    Ground[] there = [.. maps.At(npc.World, npc.X + dx * far + (dx == 0 ? side : 0), npc.Y + dy * far + (dy == 0 ? side : 0))
                        .Where(ground => ground.Walkable && Math.Abs(ground.Altitude - at) <= 3)];
                    if (there.Length == 0)
                    {
                        shut++;
                        continue;
                    }
                    at = there.MinBy(ground => Math.Abs(ground.Altitude - at)).Altitude;
                    room++;
                }
            }

            return room;
        }

        string content = new WakfuSettings().ContentFolder;
        Npc[] people = [.. NpcContent.Load(content).Npcs];
        Assert.True(people.Length > 400);
        var drawn = DrawnSides.Load(content);
        IEnumerable<int> WaysOf(Npc npc) => new[] { 1, 3, 5, 7 }.Where(way => drawn.GetValueOrDefault(npc.Kind) is not { Length: > 0 } sides || sides.Contains((char)('0' + way)));
        Assert.DoesNotContain(people, npc => npc.Direction % 2 == 1 && !onPurpose.Contains((npc.World, npc.X, npc.Y))
            && RoomTo(npc, npc.Direction) <= 2 && WaysOf(npc).Max(way => RoomTo(npc, way)) >= 7);
    }

    [Fact]
    public void The_two_voyagers_wait_where_the_client_says_and_its_portal_leads_there()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long hall = 436, antechamber = 1289, portal = 22367;
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        foreach (int kind in new[] { 5209, 5210 })       // "in the Osamosa Antechamber", by the goals 9965 and 9966
            Assert.Equal(antechamber, Assert.Single(people.Npcs, npc => npc.Kind == kind).World);
        Assert.DoesNotContain(people.Npcs, npc => npc.World == hall && npc.Kind != 2805);
        var maps = new WorldMaps(folder);
        Assert.All(people.Npcs.Where(npc => npc.World == antechamber), npc => Assert.True(maps.CanStand(new Place(npc.World, npc.X, npc.Y, (short)npc.Altitude))));
        // With that quest the client sends it there by itself (Activable 390): nothing of ours may take whoever has it to Ingloriom.
        Assert.All(people.Touches.Where(touch => touch.Element == portal && touch.Deed.Travel.Count > 0), touch => Assert.Contains("not IsAchievementActive(4750)", touch.When));
        int[] goals = [.. people.Snares.Where(snare => snare.World == antechamber && snare.Deed.Scene.FirstOrDefault() == 2422).SelectMany(snare => new[] { snare.Deed.Then, snare.Deed.Then?.Won?.Then })
            .OfType<Deed>().SelectMany(deed => deed.Goals).Distinct().Order()];
        Assert.Equal([9863, 9866], goals);
    }

    private static QuestBook Book(string client) => new(Quest.All(client), Quest.Variables(client), QuestContent.Load(new WakfuSettings().ContentFolder));

    /// <summary>A quest that goes on from another, by its own condition or by what its name and its words say, never begins by walking past the place of its first goal.</summary>
    [Fact]
    public void What_goes_on_from_another_quest_does_not_begin_by_walking_past()
    {
        if (MapTests.Client is not { } client)
            return;
        QuestBook book = Book(client);
        Assert.NotEmpty(book.Content.Follows);
        int[] passing = [.. book.Around.SelectMany(world => world).Select(each => each.Quest.Id)];
        Assert.NotEmpty(passing);
        foreach (var (quest, before) in book.Content.Follows)
        {
            Assert.True(book.Quests.ContainsKey(quest) && book.Quests.ContainsKey(before), $"{quest} or {before} is no quest of the client");
            Assert.DoesNotContain(quest, passing);
            Assert.Contains(quest, book.After[before]);
            Assert.Contains(book.Owed, each => each.Quest.Id == quest && each.From.Contains(before));
            Assert.False(book.Unlocked(quest, new QuestLog()));
        }

        // The Big Dig asks for the one before in its own condition; Anguished Mineral only for a goal of another.
        Assert.DoesNotContain(2700, passing);
        Assert.Contains(book.Owed, each => each.Quest.Id == 2700 && each.From.Contains(2699));
        Assert.All(book.AfterGoal, each => Assert.All(each, quest => Assert.Contains($"({each.Key})", book.Quests[quest].When)));
        Assert.NotEmpty(book.AfterGoal);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task The_second_part_comes_wherever_one_is_once_the_first_is_done(bool first)
    {
        if (MapTests.Client is not { } folder)
            return;
        const int second = 4836;                         // Tundra Sundered II, which only asks for a level
        QuestBook book = Book(folder);
        int before = book.Content.Follows[second];
        var (x, y, altitude, world) = book.Quests[second].Goals.First(goal => goal.Places.Count > 0).Places[0];
        Place there = first ? new Place(527, 86, 8, 10) : new Place((int)world, x, y, (short)altitude);
        (FakeClient me, long id) = await EnterAsync(there, 245, log =>
        {
            if (first)
                log.Started[before] = log.Finished[before] = 1;
        });
        using FakeClient client = me;
        for (int i = 0; i < 40 && !_store.Storage.Quests.Of(id).Started.ContainsKey(second) && (first || i < 15); i++)
            await Task.Delay(100);
        Assert.Equal(first, _store.Storage.Quests.Of(id).Started.ContainsKey(second));
    }

    /// <summary>What asks for one goal of another quest comes by itself too, and not before that goal is done.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_a_goal_opens_comes_once_it_is_done(bool done)
    {
        if (MapTests.Client is null)
            return;
        const int next = 4662, goal = 9588;              // the end of the first chapter of the Eliocalypse
        (FakeClient me, long id) = await EnterAsync(new Place(527, 86, 8, 10), 245, log =>
        {
            if (done)
                log.Goals.Add(goal);
        });
        using FakeClient client = me;
        for (int i = 0; i < 40 && !_store.Storage.Quests.Of(id).Started.ContainsKey(next) && (done || i < 15); i++)
            await Task.Delay(100);
        Assert.Equal(done, _store.Storage.Quests.Of(id).Started.ContainsKey(next));
    }

    /// <summary>Pandora has to offer the Whisperers' Melody also to who already has the other quests of that chapter, which come by themselves.</summary>
    [Fact]
    public async Task Pandora_offers_the_melody_whatever_else_is_under_way()
    {
        if (MapTests.Client is null)
            return;
        const int offers = 4969;
        (FakeClient me, _) = await EnterAsync(new Place(1295, -230, -45, -80), 245, log =>
        {
            log.Started[4771] = log.Finished[4771] = 1;
            foreach (int other in new[] { 4827, 4828, 4829, 4830 })
                log.Started[other] = 1;
        });
        using FakeClient client = me;
        await client.WaitForAsync("ActorSpawnPhase");
        int pandora = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index().Single(pair => pair.Item is { World: 1295, X: -231, Y: -45 }).Index;
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - pandora).Long(1).ToArray());
        Assert.Equal(offers, (await client.WaitForAsync("DialogOpen")).Int());
    }

    /// <summary>
    /// The crossing to Mount Zinit, as the client's scripts tell it: three stretches on the same ship, each with who comes aboard, and then the reefs. The ship is
    /// another one each time: the cats that a script puts on it stay until its world is loaded again.
    /// </summary>
    [Fact]
    public async Task The_crossing_to_Mount_Zinit_has_its_three_fights_on_the_ship()
    {
        if (MapTests.Client is null)
            return;
        const int ship = 571, reefs = 980, journey = 2684, port = 3206, letsGo = 7954, arrives = 15992;
        const byte world = WorldChannel;
        (FakeClient me, long id) = await EnterAsync(new Place(527, 110, -18, 0), 40, log =>
        {
            log.Started[2676] = log.Finished[2675] = log.Started[2675] = 1;
            log.Goals.UnionWith([8330, 8331, 8332, 8333, 8334, 8336]);
        });
        using FakeClient client = me;
        await client.WaitForAsync("ActorSpawnPhase");
        WakfuConnection player = _server.Parts.Population.Everybody().Single(each => each.Account?.Id == 3);
        int skipper = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index().Single(pair => pair.Item.World == 527 && pair.Item.Dialog == 1729).Index;
        await client.SayAsync("NpcActionRequest", world, new WireWriter().Long(-1_000_001 - skipper).Long(1).ToArray());
        await client.WaitForAsync("DialogOpen");
        await client.SayAsync("DialogReplyRequest", world, new WireWriter().Int(1729).Int(7990).ToArray());
        await client.WaitForAsync("DialogStep");
        await client.SayAsync("DialogReplyRequest", world, new WireWriter().Int(port).Int(letsGo).ToArray());
        HashSet<long> ships = [];
        foreach (var (scene, sails, come, over, seconds, kinds, allies) in new (int, int, int, int, double[], int[], int)[]
            {
                (2015, arrives, 15993, 15995, [7, 3.5, 6.5], [3771, 3771], 1),
                (2018, 16007, 16008, 16010, [7, 5, 4.5], [3783, 3784], 0),
                (2016, 15998, 15999, 16001, [7, 3, 4.5], [3769, 3769, 3770], 0),
            })
        {
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", world, "en"u8.ToArray());
            await ShownAsync(client, scene, sails);
            Assert.Equal(ship, player.Character!.Place.World);
            Assert.True(player.Character.Place.Copy != 0 && ships.Add(player.Character.Place.Copy));
            await PassAsync(seconds[0]);
            await ShownAsync(client, scene, come);
            await PassAsync(seconds[1]);
            await client.WaitForAsync("FightCreationEnd");
            Fight fight = _server.Parts.Fights.Of(player)!;
            Assert.Equal(kinds, fight.Fighters.Where(each => each.Team == 1).Select(each => each.Who.Breed).Order());
            Assert.Equal(1 + allies, fight.Fighters.Count(each => each.Team == 0));
            foreach (int side in new[] { 0, 1 })
                Assert.True(fight.Arena.All.Count(cell => fight.Arena.SideOf(cell) == side) >= 6, $"too little room for side {side}");
            await WinAsync(fight);
            await client.WaitForAsync("FightReport");
            await client.SayAsync("FightLeft", world, []);
            await ShownAsync(client, scene, over);
            await PassAsync(seconds[2]);
        }

        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", world, "en"u8.ToArray());
        await ShownAsync(client, 2021, 16066);
        Assert.Equal(reefs, player.Character!.Place.World);
        Assert.Contains(journey, player.Quests!.Started.Keys);

        async Task PassAsync(double time)
        {
            await Task.Delay(50);                       // for whoever has just been shown something to begin to wait
            _clock.Advance(TimeSpan.FromSeconds(time));
        }

        static async Task ShownAsync(FakeClient client, int scene, int moment)
        {
            while (true)
            {
                WireReader shown = await client.WaitForAsync("SceneMoment");
                shown.Byte();
                if ((shown.Int(), shown.Int()) == (moment, scene))
                    return;
            }
        }

        static Task WinAsync(Fight fight)
        {
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            return (Task)typeof(Fight).GetMethod("DoAsync", any)!.Invoke(fight, [() =>
            {
                foreach (Fighter monster in fight.Fighters.Where(each => each.Team == 1).ToList())
                {
                    monster.Fall();
                    typeof(Fight).GetMethod("Dies", any)!.Invoke(fight, [monster, monster, false]);
                }

                typeof(Fight).GetMethod("Finish", any)!.Invoke(fight, [false]);
            }])!;
        }
    }
}
