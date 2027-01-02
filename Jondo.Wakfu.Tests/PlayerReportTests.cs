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
    /// a strip three wide and five deep, until a wall.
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

        Npc[] people = [.. NpcContent.Load(new WakfuSettings().ContentFolder).Npcs];
        Assert.True(people.Length > 400);
        Assert.DoesNotContain(people, npc => npc.Direction % 2 == 1 && !onPurpose.Contains((npc.World, npc.X, npc.Y))
            && RoomTo(npc, npc.Direction) <= 2 && new[] { 1, 3, 5, 7 }.Max(way => RoomTo(npc, way)) >= 7);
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
}
