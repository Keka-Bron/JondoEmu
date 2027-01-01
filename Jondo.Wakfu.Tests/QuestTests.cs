using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The quests of the client with our own content for them.</summary>
public sealed class QuestTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Meeting = 5568, House = 895, Level10 = 60_000;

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

    private static QuestBook Book(string client) => new(Quest.All(client), Quest.Variables(client), QuestContent.Load(new WakfuSettings().ContentFolder));

    [Fact]
    public void Compensation_requires_the_token_and_the_basement_machine()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = Book(client);
        Assert.Contains("GetItemQuantity(20025)", book.Quests[2798].When);
        Assert.DoesNotContain(5651, book.ByWorld[527]);
        Assert.Contains(5651, book.ByWorld[544]);
        Assert.Equal(1, book.Content.Goals[5651].Reach);
        Assert.Equal(ElementKind.ExchangeMachine, new WorldElements(client).Of(544)[19078].Kind);
    }

    [Fact]
    public void Rii_class_change_reminder_ends_at_level_thirty_without_a_fight()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = Book(client);
        var reminder = book.Quests[5144];
        Assert.True(reminder.StartsActive);
        int goal = Assert.Single(reminder.Goals).Id;
        Assert.Contains(goal, book.ByLevel);
        Assert.Equal(30, book.Content.Goals[goal].Level);
        Assert.False(book.Content.Goals[goal].Win);
    }

    [Fact]
    public void Bwork_temple_exit_requires_the_artefact_and_the_death_corridor()
    {
        if (MapTests.Client is not { } client)
            return;
        QuestBook book = Book(client);
        Assert.DoesNotContain(3166, book.ByLeaving);
        Assert.DoesNotContain(3166, book.ByUse[20568]);
        Assert.DoesNotContain(3166, book.ByUse[20686]);
        Assert.Contains(3166, book.ByUse[20685]);
        Assert.Equal(3164, book.Content.Goals[3165].RequiresGoal);
        Assert.Equal(3165, book.Content.Goals[3166].RequiresGoal);
        var exit = new WorldElements(client).Of(718)[20685];
        var place = Assert.Single(book.Goals[3166].Places);
        Assert.Equal((place.X, place.Y), ((int)exit.X, (int)exit.Y));
    }

    [Fact]
    public void Our_content_only_speaks_of_what_the_client_has()
    {
        if (MapTests.Client is not { } client)
            return;
        QuestBook book = Book(client);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(client);
        IReadOnlyDictionary<int, Item> items = new ItemBook(client).Items;
        HashSet<int> replies = [.. Dialog.All(client).Values.SelectMany(dialog => dialog.Replies).Select(reply => reply.Id)];
        Assert.True(book.Quests.Count > 3000 && book.Content.Goals.Count > 2000);
        Assert.All(book.Content.Goals, goal =>
        {
            Assert.Contains(goal.Key, book.Goals.Keys);
            Assert.All(goal.Value.Talk.Concat(goal.Value.Kill), kind => Assert.Contains(kind, kinds.Keys));
            Assert.All(goal.Value.Items.Keys.Concat(goal.Value.Make), item => Assert.Contains(item, items.Keys));
            Assert.True(goal.Value.Quest == 0 || book.Quests.ContainsKey(goal.Value.Quest));
            Assert.True(goal.Value.Reach == 0 || book.Goals[goal.Key].Places.Count > 0);
        });
        Assert.All(book.Content.Starts, start => Assert.True(replies.Contains(start.Key) && (start.Value == 0 || book.Quests.ContainsKey(start.Value))));
        Assert.All(book.Content.Ends, end => Assert.True(replies.Contains(end.Key) && (end.Value == 0 || book.Goals.ContainsKey(end.Value))));
    }

    [Fact]
    public void Some_quests_are_new_again_each_day_or_after_a_rest()
    {
        DateTimeOffset monday = new(2026, 1, 5, 0, 0, 0, TimeSpan.Zero);
        var daily = new Quest(1, 1, true, false, "", [], []) { Repeats = true, Period = TimeSpan.FromDays(1), PeriodsFrom = monday.AddDays(-400) };
        DateTimeOffset given = monday.AddHours(20), done = monday.AddHours(21);
        Assert.False(daily.IsReadyAgain(given, done, monday.AddHours(23)));
        Assert.True(daily.IsReadyAgain(given, done, monday.AddHours(25)));
        Assert.False(daily.IsTooLate(given, monday.AddHours(23)));
        Assert.True(daily.IsTooLate(given, monday.AddHours(25)));
        Assert.False((daily with { Repeats = false }).IsReadyAgain(given, done, monday.AddDays(9)));

        var rests = new Quest(1, 1, true, false, "", [], []) { Repeats = true, Rests = TimeSpan.FromHours(1), Lasts = TimeSpan.FromDays(4) };
        Assert.False(rests.IsReadyAgain(given, done, done.AddMinutes(59)));
        Assert.True(rests.IsReadyAgain(given, done, done.AddMinutes(60)));
        Assert.True(rests.IsTooLate(given, given.AddDays(5)));
    }

    [Fact]
    public async Task The_first_quest_begins_in_its_house_and_goes_on_by_talking_and_leaving()
    {
        if (MapTests.Client is null)
            return;
        _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(House, 0, 1, 0)) { Experience = Level10, IsNew = false });
        long id = _store.Of(3).Single().Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient me = client;
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        WireReader started = await me.WaitForAsync("QuestStarted");
        Assert.Equal((id, Meeting), (started.Long(), started.Int()));

        async Task MomentAsync(int expected, bool respond = true)
        {
            WireReader scene = await me.WaitForAsync("SceneMoment");
            Assert.False(scene.Bool());
            Assert.Equal((expected, 2120), (scene.Int(), scene.Int()));
            if (respond)
                await me.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(expected).ToArray());
        }
        Task LeaveAsync() => me.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(23625).Int(4767).Bool(false).Int(0).ToArray());
        await MomentAsync(23936);
        await MomentAsync(17022);
        await LeaveAsync();
        await MomentAsync(23937, false);
        Assert.DoesNotContain(11509, _store.Storage.Quests.Of(id).Goals);

        const int welcome = 7115, last = 7118;
        long mammy = -1_000_001 - NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index().First(npc => npc.Item.World == House).Index;
        await me.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(mammy).Long(1).ToArray());
        Assert.Equal(welcome, (await me.WaitForAsync("DialogOpen")).Int());
        foreach (var (dialog, reply, next) in new[] { (welcome, 15205, 7116), (7116, 15208, 7117), (7117, 15209, last), (last, 15210, DialogStep.End) })
        {
            await me.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(dialog).Int(reply).ToArray());
            Assert.Equal(next, (await me.WaitForAsync("DialogStep")).Int());
        }

        WireReader goal = await me.WaitForAsync("QuestGoalDone");
        Assert.Equal((id, 11508), (goal.Long(), goal.Int()));
        QuestLog log = _store.Storage.Quests.Of(id);
        Assert.True(log.Started.ContainsKey(Meeting) && log.Goals.Contains(11508) && log.Followed.Contains(Meeting));

        await LeaveAsync();
        await MomentAsync(23938);
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        WireReader gone = await me.WaitForAsync("QuestGoalDone");
        Assert.Equal((id, 11509), (gone.Long(), gone.Int()));
        Assert.Equal(new Place(527, 12, 156, 0), _store.Of(3).Single().Place);
        Assert.DoesNotContain(1612, _store.Storage.Quests.Of(id).Started.Keys);
        var replies = NpcContent.Load(new WakfuSettings().ContentFolder).Replies;
        Assert.Equal(7122, replies[15215]);
        Assert.Equal(7122, replies[15223]);
    }

    [Fact]
    public void An_early_cook_hand_in_can_be_replayed_without_losing_the_hunt()
    {
        if (MapTests.Client is null)
            return;
        long id = _store.Add(new WakfuCharacter(0, 3, "Coralin", 8, [1, 2], new Place(House, 0, 0, 0)))!.Id;
        QuestLog log = new();
        log.Started[1640] = 1;
        log.Goals.Add(3086);
        log.Progress[3085] = 6;
        _store.Storage.Quests.Save(id, log);
        _server.Parts.Quests.SheetOf(id, 50);
        var repaired = _store.Storage.Quests.Of(id);
        Assert.DoesNotContain(3086, repaired.Goals);
        Assert.Equal(6, repaired.Progress[3085]);
        log.Finished[1640] = 2;
        _store.Storage.Quests.Save(id, log);
        _server.Parts.Quests.SheetOf(id, 50);
        Assert.Contains(3086, _store.Storage.Quests.Of(id).Goals);
    }

    [Fact]
    public void An_early_wild_estate_invitation_is_withdrawn_only_before_any_progress()
    {
        if (MapTests.Client is null)
            return;
        long id = _store.Add(new WakfuCharacter(0, 3, "Maloren", 8, [1, 2], new Place(House, 0, 0, 0)))!.Id;
        QuestLog log = new() { Followed = [1612, Meeting] };
        log.Started[1612] = log.Started[Meeting] = 1;
        _store.Storage.Quests.Save(id, log);
        _server.Parts.Quests.SheetOf(id, 50);
        Assert.Contains(1612, _store.Storage.Quests.Of(id).Followed);
        _server.Parts.Quests.SheetOf(id, 7);
        Assert.Equal([Meeting], _store.Storage.Quests.Of(id).Followed);
        log.Goals.Add(3012);
        _store.Storage.Quests.Save(id, log);
        _server.Parts.Quests.SheetOf(id, 7);
        Assert.Contains(3012, _store.Storage.Quests.Of(id).Goals);
        Assert.Contains(1612, _store.Storage.Quests.Of(id).Started.Keys);
    }

    [Fact]
    public void Ogrests_camp_is_not_the_sewer_marker_and_only_its_breaker_drops_the_key()
    {
        if (MapTests.Client is not { } client)
            return;
        string folder = new WakfuSettings().ContentFolder;
        var book = Book(client);
        var people = NpcContent.Load(folder);
        Assert.Equal(2751, people.Replies[15270]);
        Assert.Equal(11546, book.Content.Ends[6655]);
        Assert.DoesNotContain(6649, book.Content.Ends.Keys);
        Assert.DoesNotContain(4286, book.ByWorld[527]);
        Assert.Contains(4286, book.ByWorld[546]);
        Assert.Contains(2166, book.After[2165]);
        Assert.Contains(2170, book.After[2166]);
        Assert.Contains(5569, book.After[5568]);
        Assert.DoesNotContain(11516, book.ByTalk[1134]);
        Assert.DoesNotContain(5319, book.ByTalk[1134]);
        Assert.Contains(11374, book.ByQuest[2170]);
        Assert.Contains(11375, book.ByQuest[5569]);
        Assert.DoesNotContain(4329, book.ByWorld[527]);
        Assert.Contains(4329, book.ByArriving[610]);
        Assert.Contains(4274, book.ByArriving[888]);
        Assert.DoesNotContain(4274, book.ByWorld[527]);
        Assert.DoesNotContain(4275, book.ByUse[23616]);
        Assert.DoesNotContain(4278, book.ByWorld[527]);
        Assert.DoesNotContain(4282, book.ByTalk[4057]);
        Assert.Contains(4328, book.ByKill[1710]);
        Assert.DoesNotContain(4328, book.ByKill[1787]);
        Assert.Contains(11516, book.ByQuest[1721]);
        Assert.Contains(11516, book.ByQuest[1726]);
        Assert.Contains(11517, book.ByQuest[1695]);
        Assert.Contains(11518, book.ByQuest[1708]);
        Assert.Equal(5319, book.Content.Ends[7949]);
        Assert.Equal([3200, 3201, 3202, 3203, 0], new[] { 7944, 7946, 7947, 7948, 7949 }.Select(id => people.Replies[id]));
        var groups = MonsterArea.Load(folder);
        var breaker = Assert.Single(book.Content.Goals[4298].Kill);
        var camp = Assert.Single(groups.Where(group => group.Monsters.Contains(breaker)));
        Assert.Equal(747, camp.World);
        var scene = Assert.Single(people.Snares.Where(s => s.World == camp.World && s.Deed.CastGroup == breaker));
        Assert.Equal([1729, 14356], scene.Deed.Scene);
        Assert.Equal([breaker], scene.Deed.Cast);
        Assert.Equal(14380, scene.Deed.SceneEnd);
        Assert.Equal(breaker, scene.Deed.Then!.AttackGroup);
        Assert.Contains(4286, book.ByUse[21367]);
        var gate = new WorldElements(client).Of(747)[Assert.Single(book.Content.Goals[4288].Use)];
        var temple = Assert.Single(Teleporter.All(client)[int.Parse(gate.Parameter)].Exits);
        Assert.Contains(Monster.All(client)[breaker].Drops, d => d.Item == temple.Item && d.Rate == 1 && d.Fewest >= temple.Quantity);
        var boss = Assert.Single(book.Content.Goals[4291].Kill);
        Assert.Equal(temple.World, Assert.Single(groups.Where(group => group.Monsters.Contains(boss))).World);
    }

    [Fact]
    public void Melmac_requires_the_introduction_and_the_enclosure_requires_entry()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = Book(folder);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        foreach (int goal in new[] { 4073, 11547 })
        {
            Assert.DoesNotContain(goal, book.ByTalk[2622]);
            Assert.Contains(goal, people.Deeds[6483].Goals);
        }
        Assert.DoesNotContain(4103, book.ByTalk[2622]);
        var gate = new WorldElements(folder).Of(527)[22995];
        var exit = Assert.Single(Teleporter.All(folder)[int.Parse(gate.Parameter)].Exits);
        Assert.Contains(4103, book.ByArriving[exit.World]);
        Assert.DoesNotContain(4074, book.ByArriving[exit.World]);
        // Residents run before arrival objectives on the first visit.
        var training = Assert.Single(people.Snares, s => s.World == exit.World && s.Arriving);
        Assert.DoesNotContain("4103", training.When);
    }

    [Fact]
    public void Bologno_requires_the_reserve_then_the_cellar_then_a_report()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = Book(folder);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        var elements = new WorldElements(folder);
        var doors = Teleporter.All(folder);
        var outside = elements.Of(527)[23030];
        var reserve = Assert.Single(doors[int.Parse(outside.Parameter)].Exits);
        Assert.DoesNotContain(4079, book.ByWorld[527]);
        Assert.DoesNotContain(4140, book.ByWorld[527]);
        Assert.Contains(4079, book.ByArriving[reserve.World]);
        var stairs = elements.Of(reserve.World)[23180];
        var cellar = Assert.Single(doors[int.Parse(stairs.Parameter)].Exits);
        var rats = Assert.Single(people.Snares, s => s.When.Contains("IsAchievementRunning(2016)"));
        Assert.True(rats.Arriving);
        Assert.Equal(((long)cellar.World, cellar.X, cellar.Y), (rats.World, rats.X, rats.Y));
        Assert.True(Math.Abs(reserve.Y - rats.Y) > rats.Reach);
        Assert.Contains(4084, rats.Deed.Won!.Goals);
        Assert.Equal(4140, book.Content.Ends[6541]);
        Assert.Contains(4077, people.Deeds[6541].Goals);
    }

    [Fact]
    public async Task Only_the_nest_counts_as_entry_and_the_nanny_waits_for_both_galleries()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
            { Character = new WakfuCharacter(1, 1, "Belnador", 8, [], new Place(728, 0, 51, 0)) { Experience = Level10 } };
        var book = Book(folder);
        Assert.DoesNotContain(4283, book.ByUse[23622]);
        Assert.DoesNotContain(4284, book.ByUse[23622]);
        Assert.Contains(4283, book.ByArriving[728]);
        Assert.DoesNotContain(6688, book.Content.Ends.Keys);
        Assert.Contains(4285, book.ByKill[2819]);
        Assert.Equal(4299, book.Content.Ends[15269]);
        var log = new QuestLog();
        var questions = new PlayerQuestions(client, book, log, () => 0, DateTime.UtcNow, DateTime.UtcNow);
        string content = new WakfuSettings().ContentFolder;
        var people = NpcContent.Load(content);
        var rooms = MonsterArea.Load(content).Where(area => area.World == 728).ToList();
        var scenery = new Scenery { Elements = new WorldElements(folder), Holds = (_, condition) => questions.Holds(condition) };
        scenery.Stages(people.Reveals);
        Assert.False(scenery.Allows(client, 546, 20653));
        log.Started[2162] = 1;
        Assert.True(scenery.Allows(client, 546, 20653));
        Assert.DoesNotContain(rooms, room => questions.Holds(room.When));
        log.Goals.Add(4283);
        foreach (int kind in new[] { 123, 125 })
        {
            Assert.Equal(kind == 123 ? 2 : 1, scenery.Barriers(client, 728)!.Count);
            Assert.Contains(kind, Assert.Single(rooms, room => questions.Holds(room.When)).Monsters);
            var feat = Assert.Single(people.Feats, f => f.World == 728 && questions.Holds(f.When));
            Assert.Contains(kind, feat.Monsters);
            foreach (var pair in feat.Deed.Notes)
                log.Variables[pair.Key] = pair.Value;
            log.Goals.UnionWith(feat.Deed.Goals);
        }
        Assert.Contains(4284, log.Goals);
        Assert.Null(scenery.Barriers(client, 728));
        foreach (long door in new[] { 24969, 24971 })
            Assert.Equal((short)0, scenery.SeenBy(client, client.Character!.Place, scenery.Elements!.Of(728)[door])!.State); // open, and still there
        Assert.Equal([2819], Assert.Single(rooms, room => questions.Holds(room.When)).Monsters);
        Assert.False(scenery.Allows(client, 728, 26431));
        log.Goals.Add(4285);
        Assert.True(scenery.Allows(client, 728, 26431));
        Assert.DoesNotContain(rooms, room => questions.Holds(room.When));
    }

    [Fact]
    public async Task Crypt_exploration_requires_three_encounters_and_opens_the_shortcut_last()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
            { Character = new WakfuCharacter(1, 1, "Belnador", 8, [], new Place(889, 0, 14, 0)) { Experience = Level10 } };
        var book = Book(folder);
        Assert.DoesNotContain(4280, book.ByUse[19411]);
        var log = new QuestLog();
        var questions = new PlayerQuestions(client, book, log, () => 0, DateTime.UtcNow, DateTime.UtcNow);
        string folderOfStories = new WakfuSettings().ContentFolder;
        var people = NpcContent.Load(folderOfStories);
        var rooms = MonsterArea.Load(folderOfStories).Where(area => area.World == 889).ToList();
        var scenery = new Scenery { Elements = new WorldElements(folder), Holds = (_, condition) => questions.Holds(condition) };
        scenery.Stages(people.Reveals);
        Assert.False(scenery.Allows(client, 527, 19411));
        log.Finished[2160] = 1;
        log.Started[2161] = 1;
        Assert.True(scenery.Allows(client, 527, 19411));
        foreach (var (stage, enemy) in new[] { (0, 3252), (1, 3250), (2, 3511) })
        {
            Assert.Equal(3 - stage, scenery.Barriers(client, 889)!.Count);
            Assert.True(scenery.Allows(client, 889, 23602));
            var area = Assert.Single(rooms, room => questions.Holds(room.When));
            Assert.Contains(enemy, area.Monsters);
            var feat = Assert.Single(people.Feats, f => f.World == 889 && questions.Holds(f.When));
            Assert.Contains(enemy, feat.Monsters);
            if (stage < 2)
            {
                Assert.Empty(feat.Deed.Goals);
                log.Variables["astrubCrypt"] = feat.Deed.Notes["astrubCrypt"];
            }
            else
                Assert.True(log.Goals.Add(Assert.Single(feat.Deed.Goals)));
        }
        Assert.Contains(4280, log.Goals);
        Assert.Null(scenery.Barriers(client, 889));
        // The doors are still there, open, and nobody walks into them.
        foreach (long door in new long[] { 23600, 23601, 23602 })
            Assert.Equal((0, false, false), scenery.SeenBy(client, client.Character!.Place, scenery.Elements!.Of(889)[door]) is { } seen ? (seen.State, seen.Blocks, seen.Usable) : default);
        Assert.DoesNotContain(rooms, room => questions.Holds(room.When));
    }

    [Fact]
    public async Task Temple_gates_keep_the_keys_in_order_and_prevent_pushback_through_closed_doors()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        var place = new Place(887, 0, -12, 0);
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
            { Character = new WakfuCharacter(1, 1, "Belnador", 8, [], place) { Experience = Level10 } };
        var log = new QuestLog();
        log.Started[2170] = 1;
        var questions = new PlayerQuestions(client, Book(folder), log, () => 0, DateTime.UtcNow, DateTime.UtcNow);
        string folderOfStories = new WakfuSettings().ContentFolder;
        var people = NpcContent.Load(folderOfStories);
        var rooms = MonsterArea.Load(folderOfStories).Where(area => area.World == place.World).ToList();
        var scenery = new Scenery { Elements = new WorldElements(folder), Holds = (_, condition) => questions.Holds(condition) };
        scenery.Stages(people.Reveals);
        var maps = new WorldMaps(folder);
        Server.Fights.Arena Arena() => new(place, maps, shut: (x, y) => scenery.Barriers(client, place.World)?.Any(gate => (gate.X, gate.Y) == (x, y)) == true);
        bool Visible(long id) => scenery.Allows(client, place.World, id);
        // What has been used stays there with its other look: pulled, opened or lowered. The client has a picture of its own for each.
        var looks = new ElementLooks(folder);
        void Seen(long id, short state, bool blocks = false)
        {
            WorldElement element = scenery.Elements!.Of(place.World)[id];
            ElementState now = Assert.IsType<ElementState>(scenery.SeenBy(client, place, element));
            Assert.Equal((state, blocks), (now.State, now.Blocks));
            Assert.True(state == element.State || looks.HasItsOwn(element, state));
        }

        Seen(23403, 1, blocks: true);
        Seen(23422, 1, blocks: true);
        Seen(23450, 0);
        Assert.Null(Arena().At(0, -13));
        Assert.Null(Arena().At(0, -14));
        Assert.False(Visible(23399));
        void Advance(Deed deed) => log.Variables["cultTemple"] = deed.Notes["cultTemple"];
        void Fight(params int[] monsters)
        {
            var room = Assert.Single(rooms.Where(room => questions.Holds(room.When)));
            Assert.Equal(monsters, room.Monsters);
            Assert.True(room.Together);
            var feat = Assert.Single(people.Feats.Where(f => f.World == 887 && questions.Holds(f.When)));
            Assert.All(feat.Monsters, kind => Assert.Contains(kind, monsters));
            Advance(feat.Deed);
        }
        void Use(int element)
        {
            Assert.True(Visible(element));
            var action = Assert.Single(people.Touches.Where(t => t.Element == element && questions.Holds(t.When)));
            Advance(action.Deed);
            Assert.False(Visible(element));
        }
        Fight(3236, 3236);
        Assert.True(Visible(23400));
        Use(23399);
        Use(23400);
        Seen(23399, 3, blocks: true);
        Seen(23400, 2);
        Assert.NotNull(Arena().At(0, -14));
        Fight(3235, 3235, 3237);
        Assert.False(Visible(23403));
        Use(23405);
        var trap = people.Reveals.First(r => r.Element == 23450).Trap!;
        Assert.True(Visible(23450));
        Assert.False(trap.Catches(0, TimeSpan.FromMilliseconds(300), 1));
        Assert.True(trap.Catches(trap.HalfPeriodMs - 450, TimeSpan.FromMilliseconds(300), 1));
        Assert.True(trap.Catches(trap.HalfPeriodMs, TimeSpan.FromMilliseconds(300), 1));
        Assert.True(Visible(23424));
        Assert.False(Visible(23402));
        Seen(23424, 1, blocks: true);
        Seen(23460, 1, blocks: true);
        Use(23422);
        Seen(23422, 2, blocks: true);
        Seen(23450, 0);
        Seen(23424, 0);
        Assert.False(Visible(23424));
        Assert.False(Visible(23450));
        Assert.True(Visible(23590));
        Use(23456);
        Seen(23456, 2, blocks: true);
        Seen(23460, 0);
        Assert.True(Visible(23402));
        Fight(3237, 3235, 3236, 3236);
        Assert.True(Visible(23406));
        Use(23401);
        Use(23406);
        Assert.Empty(rooms.Where(room => questions.Holds(room.When)));
        var boss = Assert.Single(people.Snares.Where(snare => snare.World == 887 && questions.Holds(snare.When)));
        Assert.True(boss.AlongPath);
        Assert.Equal(2, boss.Deed.SceneEnd);
        Assert.Equal(3234, boss.Deed.Then!.AttackGroup);
        log.Variables["metSchredderche"] = 1;
        Assert.False(questions.Holds(boss.When));
        Assert.Contains(3234, Assert.Single(rooms.Where(room => questions.Holds(room.When))).Monsters);
        log.Started[1721] = 2;
        var cage = people.Touches.Where(t => t.Element == 23583);
        Assert.Empty(cage.Where(t => questions.Holds(t.When)));
        log.Finished[2170] = 3;
        log.Variables.Remove("cultTemple");
        Seen(23422, 2, blocks: true);
        Seen(23406, 2);
        Assert.True(Visible(23582));
        Assert.Contains(3292, Assert.Single(cage.Where(t => questions.Holds(t.When))).Deed.Goals);
        log.Started.Remove(1721);
        log.Started[1726] = 4;
        Assert.Contains(3299, Assert.Single(cage.Where(t => questions.Holds(t.When))).Deed.Goals);
        log.Finished[1726] = 5;
        Assert.False(Visible(23583));
        var chest = Assert.Single(people.Touches.Where(t => t.Element == 23405));
        Assert.True(chest.Deed.OnlyMissing);
        var encounter = Assert.Single(people.Snares.Where(s => s.World == 898 && s.Arriving && questions.Holds(s.When)));
        Assert.Equal([1731, 14387], encounter.Deed.Scene);
        Assert.True(encounter.Deed.SceneDurationMs >= 39000);
        Assert.Equal([527, 44, -54, 8], encounter.Deed.Then!.Travel);
        var farewell = Assert.Single(people.Snares.Where(s => s.Deed.Scene.SequenceEqual([1731, 14388])));
        Assert.False(questions.Holds(farewell.When));
        log.Variables["returnFromUllu"] = 1;
        Assert.True(questions.Holds(farewell.When));
        Assert.Equal(0, farewell.Deed.Notes["returnFromUllu"]);
    }

    [Theory]
    [InlineData(24, -10, -11, true, false)]
    [InlineData(186, 104, 0, false, false)]
    [InlineData(148, 125, 0, false, true)]
    public async Task Grandmeows_exit_in_a_private_copy_returns_to_public_Astrub(int x, int y, short z, bool useDoor, bool interrupted)
    {
        if (MapTests.Client is null) return;
        _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(312, x, y, z)) { Experience = Level10, IsNew = false });
        long id = _store.Of(3).Single().Id;
        var log = new QuestLog();
        log.Started[Meeting] = 1;
        log.Goals.UnionWith([11508, 11509, 11510, 11511, 11512, 11513]);
        if (interrupted) log.Goals.Add(11514); // Disconnected before the end signal.
        _store.Storage.Quests.Save(id, log);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient me = client;
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        if (useDoor)
            await me.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(14514).Int(4769).Bool(false).Int(0).ToArray());
        var scene = await me.WaitForAsync("SceneMoment");
        Assert.False(scene.Bool());
        Assert.Equal((23928, 1340), (scene.Int(), scene.Int()));
        Assert.Contains(11514, _store.Storage.Quests.Of(id).Goals);
        Assert.DoesNotContain(11515, _store.Storage.Quests.Of(id).Goals);
        // A delayed signal from the preceding scene must not open the exit.
        await me.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(23926).ToArray());
        await me.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await me.WaitForAsync("PlayedTime");
        Assert.DoesNotContain(11515, _store.Storage.Quests.Of(id).Goals);
        Assert.Equal(312, _store.Of(3).Single().Place.World);
        // The native skip button sends the same moment as normal playback.
        await me.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(23928).ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await me.WaitForAsync("ActorSpawn");
        Assert.Contains(11515, _store.Storage.Quests.Of(id).Goals);
        Assert.Equal(new Place(527, 12, 156, 0), _store.Of(3).Single().Place);
    }

    [Fact]
    public void The_hamlet_has_the_pupil_from_the_Astrub_map_not_his_dungeon_fighter()
    {
        var people = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Where(n => n.World == 527).ToArray();
        Assert.Single(people, n => n.Kind == 4688);
        var pupil = Assert.Single(people, n => n.Kind == 4687);
        Assert.Equal((11, 159, 0), (pupil.X, pupil.Y, (int)pupil.Altitude)); // poi/527/map.poi, marker 7175
        Assert.DoesNotContain(people, n => n.Kind == 4691);
        if (MapTests.Client is not { } folder) return;
        Assert.True(new WorldMaps(folder).CanStand(new Place(527, pupil.X, pupil.Y, pupil.Altitude)));
        var dialogs = Dialog.All(folder);
        Assert.Equal(pupil.Kind, dialogs[7125].Speaker);
        var content = NpcContent.Load(new WakfuSettings().ContentFolder);
        foreach (var greeting in pupil.Says)
        {
            Assert.Equal(dialogs[greeting.Dialog].When, greeting.When);
            int current = greeting.Dialog;
            foreach (int next in new[] { 6136, 6137, 6138, 6139, 6140 })
            {
                var reply = Assert.Single(dialogs[current].Replies, r => r.Kind == 1);
                Assert.Equal(next, content.Replies[reply.Id]);
                current = next;
            }
            Assert.Contains(Assert.Single(dialogs[current].Replies).Id, content.Endings);
        }
    }

    [Fact]
    public async Task Grandmeows_rooms_follow_the_prologue_and_only_the_boss_unlocks_the_waterfront()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
            { Character = new WakfuCharacter(1, 1, "Belnador", 8, [], new Place(312, 0, 0, 0)) { Experience = Level10 } };
        var log = new QuestLog();
        log.Started[Meeting] = 1;
        log.Goals.UnionWith([11508, 11509, 11510]);
        var questions = new PlayerQuestions(client, Book(folder), log, () => 0, DateTime.UtcNow, DateTime.UtcNow);
        string content = new WakfuSettings().ContentFolder;
        var rooms = MonsterArea.Load(content).Where(room => room.World == 312 && room.Ally == 4691).OrderBy(room => room.X).ToArray();
        Assert.Equal(3, rooms.Length);
        Assert.All(rooms, room => Assert.True(room.Together && questions.Holds(room.AllyWhen)));
        Assert.Equal([2616, 2616, 2616], rooms[0].Monsters);
        Assert.Equal([2617, 2616, 2616], rooms[1].Monsters);
        Assert.Equal([1816, 2616, 2617], rooms[2].Monsters);
        var people = NpcContent.Load(content);
        var fights = people.Feats.Where(feat => feat.What == "fight" && feat.World == 312).ToArray();
        var elements = new WorldElements(folder);
        var doors = Teleporter.All(folder);
        void CheckDoor(long world, int door, int expected)
        {
            var exits = doors[int.Parse(elements.Of(world)[door].Parameter)].Exits;
            Assert.Equal(expected, Assert.Single(exits.Where(exit => questions.AllowsStoryExit(exit.Criterion))).Id);
        }

        CheckDoor(527, 18736, 713);
        CheckDoor(312, 14513, 704);
        for (int i = 0; i < rooms.Length; i++)
        {
            var room = rooms[i];
            Assert.True(questions.Holds(room.When));
            Assert.All(rooms.Skip(i + 1), later => Assert.False(questions.Holds(later.When)));
            var step = Assert.Single(fights.Where(feat => questions.Holds(feat.When) && feat.Monsters.Any(room.Monsters.Contains))).Deed;
            Assert.Equal([1340, 23922 + i * 2], step.Scene);
            Assert.Contains(11511 + i, step.Goals);
            log.Goals.UnionWith(step.Goals);
        }
        CheckDoor(527, 18736, 4770);
        CheckDoor(312, 14514, 4769);
        Assert.All(rooms, room => Assert.False(questions.Holds(room.AllyWhen)));
        var pier = Assert.Single(people.Snares.Where(snare => snare.World == 312 && snare.X == 148 && snare.Deed.Scene.Count > 0 && questions.Holds(snare.When)));
        Assert.Equal([11514], pier.Deed.Goals);
        Assert.Equal([1340, 23928], pier.Deed.Scene);
        Assert.Equal([11515], pier.Deed.Then!.Goals);
        Assert.Equal([527, 12, 156, 0], pier.Deed.Then.Travel);
        log.Goals.UnionWith([11514, 11515]);
        Assert.False(questions.Holds(pier.When));
        CheckDoor(527, 18736, 713);
        CheckDoor(312, 14514, 704);
    }

    [Fact]
    public void Things_of_the_world_say_which_goals_they_are_for()
    {
        var step = new ActivableStep(ActivableEffect.Script, "IsAchievementRunning(12) and !IsAchievementObjectiveComplete(34) and not  IsAchievementObjectiveComplete(56) and IsAchievementObjectiveComplete(78)", []);
        Assert.Equal([34, 56], step.Goals);
        if (MapTests.Client is not { } client)
            return;
        QuestBook book = Book(client);
        IReadOnlyDictionary<int, Activable> all = Activable.All(client);
        List<int> goals = [.. all.Values.SelectMany(each => each.Actions).SelectMany(action => action.Groups).SelectMany(group => group.Steps).SelectMany(each => each.Goals).Distinct()];
        Assert.True(all.Count > 1000 && goals.Count(book.Goals.ContainsKey) > 400, $"{all.Count} things, {goals.Count} goals");
        Assert.All(goals.Intersect(book.Content.Goals.Keys), goal => Assert.True(book.Content.Goals[goal].Reach == 0, $"{goal} is also done by getting near"));
        IReadOnlyDictionary<int, LootList> lists = LootList.All(client);
        Assert.Contains(lists.Values, list => list.Entries.Any(entry => entry.Rate is > 0 and <= 1));
    }

    [Fact]
    public void Contracts_come_from_their_boards_and_the_tour_of_astrub_after_the_arrival()
    {
        if (MapTests.Client is not { } client)
            return;
        QuestBook book = Book(client);
        var stories = NpcContent.Load(new WakfuSettings().ContentFolder);
        foreach (var (request, answer, goal) in new[] { (6833, 2817, 4232), (6834, 2818, 4233), (6836, 2819, 4234),
            (6835, 2820, 4336), (6853, 2821, 4242), (6858, 2822, 4243), (6863, 2823, 4244), (6866, 2824, 4245) })
        {
            Assert.Equal(answer, stories.Replies[request]);
            Assert.Equal(goal, book.Content.Ends[request]);
            Assert.Equal(0, stories.Replies[6841 + answer - 2817]);
        }
        Assert.DoesNotContain(stories.Snares.Where(s => s.World == 527).SelectMany(s => s.Deed.All).SelectMany(d => d.Quests),
            id => book.Quests[id].ContractRank > 0);
        foreach (int category in new[] { 237, 238, 239 })
        {
            Quest[] contracts = [.. book.Quests.Values.Where(quest => quest.Category == category).OrderBy(quest => quest.ContractRank)];
            Assert.Equal(new sbyte[] { 1, 1, 2, 2, 3 }, contracts.Select(quest => quest.ContractRank));
            Assert.DoesNotContain(book.Around.SelectMany(each => each), each => each.Quest.Category == category);
            var done = new QuestLog();
            foreach (var rank in contracts.GroupBy(quest => quest.ContractRank))
            {
                Assert.All(contracts, quest => Assert.Equal(quest.ContractRank <= rank.Key, book.Unlocked(quest.Id, done)));
                foreach (Quest quest in rank)
                    done.Finished[quest.Id] = 1;
            }
        }

        Assert.Contains(book.Around.SelectMany(each => each), each => each.Quest.Id == 4693);     // one that comes up in the middle of a contract is on no board
        const int arrival = 5568, tour = 5569;
        var log = new QuestLog();
        Assert.False(book.Unlocked(tour, log));
        Assert.False(book.Unlocked(1676, log));
        log.Finished[arrival] = 1;
        Assert.True(book.Unlocked(tour, log));
        log.Finished[2170] = 1;
        Assert.True(book.Unlocked(1676, log));
    }

    /// <summary>What the disciples of Otomai ask for is handed over by each character, and the server knows them by the category of their lists.</summary>
    [Fact]
    public void The_lists_of_the_disciples_are_all_of_one_category()
    {
        if (MapTests.Client is not { } client)
            return;
        QuestBook book = Book(client);
        using var story = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(new WakfuSettings().ContentFolder, "stories", "disciples_otomai.json")));
        int[] goals = [.. story.RootElement.GetProperty("goals").EnumerateObject().Select(each => int.Parse(each.Name))];
        Assert.Contains(goals, goal => book.Content.Goals[goal].Items.Count > 0);
        Assert.All(goals, goal => Assert.True(book.OfGoal[goal].Category == 516, $"{goal} is of category {book.OfGoal[goal].Category}"));
    }

    [Fact]
    public async Task Resuming_the_tour_recognizes_the_rescue_but_does_not_skip_to_the_boat()
    {
        if (MapTests.Client is null)
            return;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(527, 39, 2, 5))
            { Experience = Level10, IsNew = false })!.Id;
        var log = new QuestLog();
        log.Finished[Meeting] = log.Finished[2170] = log.Finished[1721] = 1;
        log.Started[2675] = 2;
        _store.Storage.Quests.Save(id, log);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient me = client;
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        WireReader goal = await me.WaitForAsync("QuestGoalDone");
        Assert.Equal((id, QuestHandler.OffTheFirstIslands), (goal.Long(), goal.Int()));
        goal = await me.WaitForAsync("QuestGoalDone");
        Assert.Equal((id, 11516), (goal.Long(), goal.Int()));
        await me.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(3203).Int(7949).ToArray());
        await me.WaitForAsync("DialogStep");
        await me.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(2745).Int(15271).ToArray());
        await me.WaitForAsync("DialogStep");
        var saved = _store.Storage.Quests.Of(id);
        Assert.Contains(5569, saved.Started.Keys);
        Assert.Contains(11374, saved.Goals);
        Assert.DoesNotContain(5491, saved.Finished.Keys);
        Assert.DoesNotContain(2675, saved.Started.Keys);
        Assert.DoesNotContain(2676, saved.Started.Keys);
        Assert.DoesNotContain(5319, saved.Goals);
        Assert.DoesNotContain(11519, saved.Goals);
    }

    /// <summary>By the paddocks of Amakna there are several quests that nobody gives: they are for whoever goes up to where each begins.</summary>
    [Theory]
    [InlineData(99, false)]
    [InlineData(92, true)]
    public async Task Walking_past_where_a_quest_begins_does_not_begin_it(int x, bool begins)
    {
        const int inspection = 4254, broken = 4263;
        if (MapTests.Client is not { } folder)
            return;
        Place here = new WorldMaps(folder).Nearest(1134, x, 80, reach: 1)!.Value;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], here) { Experience = 20_000L * Level10, IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient me = client;
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        var begun = _store.Storage.Quests.Of(id).Started.Keys;
        for (int wait = 0; wait < (begins ? 100 : 6) && !begun.Contains(inspection); wait++)
        {
            await Task.Delay(250);
            begun = _store.Storage.Quests.Of(id).Started.Keys;
        }

        Assert.Equal(begins, begun.Contains(inspection));
        Assert.DoesNotContain(broken, begun);
    }

    [Fact]
    public async Task Sidimote_factory_corridor_opens_on_entry_and_stays_open_after_the_office()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        var place = new Place(1080, -30, -2, 0);
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
            { Character = new WakfuCharacter(1, 1, "Belnador", 8, [], place) };
        var book = Book(folder);
        var log = new QuestLog { Started = { [2771] = 1 } };
        var questions = new PlayerQuestions(client, book, log, () => 0, DateTime.UtcNow, DateTime.UtcNow);
        var scenery = new Scenery { Elements = new WorldElements(folder), Holds = (_, condition) => questions.Holds(condition) };
        scenery.Stages(NpcContent.Load(new WakfuSettings().ContentFolder).Reveals);
        var gate = scenery.Elements.Of(place.World)[27090];
        bool Blocked() => scenery.TakenUp(client, place).Any(cell => cell.X == gate.X && cell.Y == gate.Y);
        Assert.True(Blocked());
        Assert.Contains(6042, book.ByArriving[place.World]);
        log.Goals.Add(6042);
        Assert.False(Blocked());
        log.Goals.Clear();
        log.Started.Clear();
        log.Finished[2771] = 1;
        Assert.False(Blocked());
    }

    [Theory]
    [InlineData(25603)]
    [InlineData(25604)]
    [InlineData(25605)]
    public void Temple_door_switches_to_the_open_island_after_the_cinematic(int element)
    {
        var stories = NpcContent.Load(new WakfuSettings().ContentFolder);
        var touch = Assert.Single(stories.Touches, t => t.Element == element && t.When.Contains("IsAchievementRunning(2930)"));
        Assert.Equal(new[] { 6105 }, touch.Deed.Goals);
        Assert.Equal(new[] { 2202, 17972 }, touch.Deed.Scene);
        Assert.Empty(touch.Deed.Travel);
        Assert.Equal(new[] { 1003, -9, -166, -15 }, touch.Deed.Then!.Travel);
        if (MapTests.Client is not { } folder) return;
        var gate = new WorldElements(folder).Of(1003)[27296];
        var exit = Assert.Single(Teleporter.All(folder)[int.Parse(gate.Parameter)].Exits);
        Assert.Equal(1095, exit.World);
    }

    [Theory]
    [InlineData(20008, "rest", "sit")]
    [InlineData(20007, "fear", "sit")]
    [InlineData(20015, "fear", "rest")]
    public void Last_temple_plate_raises_the_final_bridge_in_any_order(int emote, string first, string second)
    {
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        var plate = Assert.Single(people.Snares, s => s.World == 1095 && s.Emote == emote);
        var deed = plate.Deed;
        Assert.Contains($"GetAchievementVariable(\"temple.{first}\") == 1", deed.When);
        Assert.Contains($"GetAchievementVariable(\"temple.{second}\") == 1", deed.When);
        Assert.Equal(new[] { 2200, 18090 }, deed.Scene);
        Assert.Equal(new[] { 0, 0, 4151, 4149, 4165 }, deed.Cast);
        Assert.Equal(new[] { 6311 }, deed.Goals);
        Assert.Empty(deed.Instead!.Scene);
        Assert.Equal(deed.Goals, deed.Instead.Goals);
    }

    [Fact]
    public void Sakapuss_ambush_matches_the_four_raiders_and_Amelia()
    {
        var deed = NpcContent.Load(new WakfuSettings().ContentFolder).Deeds[9393];
        Assert.Equal(4160, deed.Fight);
        Assert.Equal(new[] { 4158, 4159, 4159 }, deed.With);
        Assert.Equal(4190, deed.Ally);
        Assert.Empty(deed.Goals);
        Assert.Equal(new[] { 6318, 6316 }, deed.Won!.Goals);
        Assert.Equal(new[] { 2201, 17963 }, deed.Won.Scene);
    }

    [Fact]
    public void Diving_pool_requires_a_return_on_both_outcomes()
    {
        var pool = Assert.Single(NpcContent.Load(new WakfuSettings().ContentFolder).Snares,
            s => s.World == 1103 && s.Arriving && s.X == 0 && s.Y == 0);
        Assert.Contains("IsAchievementObjectiveComplete(6320)", pool.When);
        var deed = pool.Deed;
        Assert.True(Residents.ReturnsFrom(deed, pool.World));
        Assert.False(Residents.ReturnsFrom(deed with { Won = null }, pool.World));
        Assert.False(Residents.ReturnsFrom(deed with { Lost = null }, pool.World));
        Assert.False(Residents.ReturnsFrom(deed with { Lost = new Deed { Travel = [1103, 0, 0, 0] } }, pool.World));
        Assert.False(Residents.ReturnsFrom(deed with { Puzzle = null }, pool.World));
    }

    [Fact]
    public void Nautilor_requires_the_royal_pasture_boss_in_its_level_bracket()
    {
        if (MapTests.Client is not { } folder) return;
        var book = Book(folder);
        var goal = book.Content.Goals[6355];
        Assert.Equal(137, goal.Dungeon);
        Assert.Empty(goal.Kill);
        var pasture = Dungeon.All(folder)[goal.Dungeon];
        Assert.Equal(pasture.HighestLevel, goal.AtLevel);
        Assert.Contains(6355, book.ByDungeon[pasture.Id]);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        Assert.DoesNotContain(9383, people.Deeds.Keys);
        Assert.True(book.Content.Goals[6324].IndividualHandIn);
        Assert.Equal(1, book.Content.Goals[6324].Items[20802]);
        Assert.Equal(2, people.Deeds[9386].SceneEnd);
        var milk = Assert.Single(people.Finds, f => f.Item == 20802);
        Assert.Equal(new[] { 4758 }, milk.Monsters);
        Assert.Contains(4758, pasture.Monsters);
        Assert.Equal(100, milk.Percent);
        Assert.Contains($"GetInstanceId() == {pasture.World}", milk.When);
        Assert.Contains($"GetEffectiveLevel() <= {goal.AtLevel}", milk.When);
        Assert.Contains("GetItemQuantity(20802) == 0", milk.When);
    }

    [Fact]
    public void Nemotilus_stages_the_banquet_and_the_prison_in_their_own_rooms()
    {
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        var banquet = people.Deeds[9390];
        Assert.Equal(new[] { 1098, -16, 4, -11 }, banquet.Travel);
        Assert.Equal(new[] { 2194, 18001 }, banquet.Scene);
        Assert.NotNull(banquet.Then);
        Assert.Equal(new[] { 1098, 23, -2, -11 }, banquet.Then.Travel);
        Assert.Equal(new[] { 2194, 18065 }, banquet.Then.Scene);
    }

    [Fact]
    public void The_lever_only_starts_the_defence_and_the_hatch_needs_a_victory()
    {
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        var lever = Assert.Single(people.Touches, t => t.Element == 27258);
        Assert.Equal(new[] { 6331 }, lever.Deed.Goals);
        Assert.Equal(new[] { 2194, 17917 }, lever.Deed.Scene);
        var fight = Assert.IsType<Deed>(lever.Deed.Then);
        Assert.Equal(4152, fight.Ally);
        Assert.Equal(5, fight.Rounds);
        Assert.Empty(fight.Goals);
        Assert.Null(fight.Lost);
        Assert.NotNull(fight.Won);
        Assert.Equal(new[] { 6332 }, fight.Won.Goals);
        Assert.Equal(new[] { 2194, 17930 }, fight.Won.Scene);
        if (MapTests.Client is { } folder)
            Assert.Empty(Book(folder).Content.Goals[6332].Use);
    }

    [Fact]
    public void The_hatch_closes_the_subgoal_before_the_parent_and_only_victory_reaches_Merkator()
    {
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        var captain = Assert.Single(people.Npcs, n => n.World == 1099 && n.Dialog == 3711);
        Assert.Equal(4183, captain.Kind);
        var deck = Assert.Single(people.Snares, s => s.World == 1099 && s.Arriving);
        Assert.Equal(new[] { 6333, 6329 }, deck.Deed.Goals);
        Assert.Equal(new[] { 2193, 18219 }, deck.Deed.Scene);
        var fight = Assert.IsType<Deed>(deck.Deed.Then);
        Assert.Equal(4135, fight.Fight);
        Assert.NotNull(fight.Won);
        Assert.Equal(new[] { 6334 }, fight.Won.Goals);
        Assert.Equal(new[] { 1099, -4, -108, 0 }, fight.Won.Travel);
        Assert.NotNull(fight.Lost);
        Assert.Empty(fight.Lost.Goals);
        Assert.Equal(1098, fight.Lost.Travel[0]);
    }

    [Fact]
    public async Task Sanctuary_stairs_open_after_Mimi_and_stay_open_after_the_artefact()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        var place = new Place(1102, -18, -60, 24);
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
            { Character = new WakfuCharacter(1, 1, "Belnador", 8, [], place) };
        var book = Book(folder);
        var log = new QuestLog { Started = { [3013] = 1 } };
        var questions = new PlayerQuestions(client, book, log, () => 0, DateTime.UtcNow, DateTime.UtcNow);
        var scenery = new Scenery { Elements = new WorldElements(folder), Holds = (_, condition) => questions.Holds(condition) };
        scenery.Stages(NpcContent.Load(new WakfuSettings().ContentFolder).Reveals);
        int Blocked() => scenery.TakenUp(client, place)
            .Count(cell => cell.Y == -61 && cell.X is >= -19 and <= -17);
        Assert.Equal(3, Blocked());
        log.Goals.Add(6346);
        Assert.Equal(0, Blocked());
        log.Goals.Clear();
        log.Started.Clear();
        log.Finished[3013] = 1;
        Assert.Equal(0, Blocked());
        log.Started[3014] = 1;
        bool MachineReady() => scenery.Allows(client, place.World, 27426);
        bool ExitReady() => scenery.Allows(client, place.World, 27402);
        Assert.False(MachineReady());
        Assert.False(ExitReady());
        log.Goals.Add(6348);
        Assert.True(MachineReady());
        Assert.True(ExitReady());
        log.Goals.Clear();
        log.Started.Clear();
        log.Finished[3014] = 1;
        Assert.True(MachineReady());
        Assert.True(ExitReady());
    }

    [Fact]
    public void Ullu_waits_for_the_answer_and_Otomai_for_the_end_of_the_scene()
    {
        if (MapTests.Client is not { } folder) return;
        var book = Book(folder);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        Assert.Equal(6402, book.Content.Ends[9442]);
        Assert.Equal(6350, book.Content.Ends[9373]);
        Assert.Equal(3714, people.Replies[9373]);
        Assert.Equal(3801, people.Replies[9640]);
        Assert.DoesNotContain(9640, book.Content.Ends.Keys);
        Assert.Equal(6447, book.Content.Ends[9639]);
        var encounter = Assert.Single(people.Snares, s => s.World == 1118 && s.Deed.Goals.Contains(6448));
        Assert.True(encounter.Arriving);
        Assert.Equal(new[] { 2235, 18319 }, encounter.Deed.Scene);
        Assert.Equal(2, encounter.Deed.SceneEnd);
        Assert.DoesNotContain(6449, encounter.Deed.Goals);
        Assert.Contains(6449, Assert.IsType<Deed>(encounter.Deed.Then).Goals);
    }

    [Fact]
    public void Excavation_needs_two_different_passages_and_the_guarding_skeletons()
    {
        QuestLog log = new();
        Place first = new(713, 11, 3, 0), second = new(713, 18, 7, 0), exit = new(713, 29, 2, 0);
        Assert.False(QuestHandler.NextRubble(log, first));
        log.Variables["BontaGallery"] = 1;
        Assert.True(QuestHandler.NextRubble(log, first));
        Assert.False(QuestHandler.NextRubble(log, second));
        log.Progress[3041] = 1;
        Assert.False(QuestHandler.NextRubble(log, first));
        Assert.False(QuestHandler.NextRubble(log, second));
        log.Variables["BontaGallery"] = 2;
        Assert.True(QuestHandler.NextRubble(log, second));
        Assert.False(QuestHandler.NextRubble(log, second with { World = 711 }));
        Assert.False(Server.Crafts.CraftHandler.CanClear(log, exit, 1347));
        log.Variables["BontaGallery"] = 3;
        Assert.True(Server.Crafts.CraftHandler.CanClear(log, exit, 1347));
    }

    [Fact]
    public void The_trail_starts_only_after_all_camp_clues()
    {
        if (MapTests.Client is not { } folder) return;
        var book = Book(folder);
        var log = new QuestLog();
        Assert.False(book.Unlocked(1617, log));
        Assert.Contains(1617, book.After[1616]);
        log.Finished[1616] = 1;
        Assert.True(book.Unlocked(1617, log));
        foreach (var (next, previous) in new[] { (1618, 1617), (1631, 1618), (1632, 1631), (1620, 1632), (1621, 1620), (1622, 1621), (1623, 1622), (1677, 1623), (1678, 1677), (1679, 1678) })
        {
            Assert.False(book.Unlocked(next, log));
            Assert.Contains(next, book.After[previous]);
            log.Finished[previous] = 1;
            Assert.True(book.Unlocked(next, log));
        }
    }

    [Theory]
    [InlineData(3017, 20393)]
    [InlineData(3018, 20405)]
    [InlineData(3024, 20390)]
    [InlineData(3025, 20389)]
    [InlineData(3026, 20377)]
    [InlineData(3030, 20395)]
    [InlineData(3031, 20398)]
    [InlineData(3032, 20380)]
    public void Wild_Estate_inspections_require_the_correct_clue(int goal, int clue)
    {
        if (MapTests.Client is not { } folder) return;
        var step = Book(folder).Content.Goals[goal];
        Assert.Equal(0, step.Reach);
        Assert.Equal(clue, Assert.Single(step.Use));
        Assert.Equal(ElementKind.Activable, new WorldElements(folder).Of(goal == 3018 ? 713 : 711)[clue].Kind);
    }

    [Fact]
    public void Mollusky_requires_the_boss_then_a_personal_egg_for_Coqueline()
    {
        if (MapTests.Client is not { } folder) return;
        var content = Book(folder).Content;
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        Assert.Equal(4240, Assert.Single(content.Goals[6731].Kill));
        Assert.DoesNotContain(9672, content.Ends.Keys);
        // She thanks for the egg, tells of Kali and says what she wants next: there it is handed over.
        Assert.Equal([3820, 3821, 3822, 3823, 3806], new[] { 9648, 9677, 9678, 9679, 9680 }.Select(reply => people.Replies[reply]));
        Assert.Equal(3807, people.Replies[9651]);
        Assert.Equal(3826, people.Replies[9656]);
        Assert.Equal(3808, people.Replies[9687]);
        Assert.Equal(3829, people.Replies[9657]);
        Assert.DoesNotContain(9682, content.Ends.Keys);
        Assert.DoesNotContain(6741, content.Goals.Keys);
        Assert.DoesNotContain(6745, content.Goals.Keys);
        var cave = Assert.Single(people.Snares, s => s.World == 1138 && s.Zone == 27577);
        Assert.True(cave.AlongPath);
        Assert.Equal(4303, cave.Deed.Fight);
        Assert.Contains(6745, cave.Deed.Won!.Goals);
        Assert.Equal(6732, content.Ends[9649]);
        Assert.True(content.Goals[6732].IndividualHandIn);
        Assert.Equal(1, content.Goals[6732].Items[21600]);
    }

    [Fact]
    public void Kelba_convoy_requires_both_escorts_and_explicit_return_steps()
    {
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        foreach (int world in new[] { 946, 947 })
        {
            var exit = Assert.Single(people.Snares, s => s.World == world && s.WalkBack);
            Assert.True(exit.IsWalkBack);
            Assert.False((exit with { When = "False" }).IsWalkBack);
            Assert.False((exit with { Arriving = true }).IsWalkBack);
            Assert.False((exit with { Deed = exit.Deed with { Travel = [world, 1, 2, 0] } }).IsWalkBack);
            Assert.False((exit with { Deed = exit.Deed with { Pays = 1 } }).IsWalkBack);
        }
        var departure = Assert.Single(people.Npcs, n => n.World == 946 && n.Kind == 3588).Acts[687];
        Assert.Contains(5035, departure.Goals);
        var first = Assert.Single(people.Npcs, n => n.World == 947 && n.Kind == 3589).Acts[686];
        var second = Assert.Single(people.Npcs, n => n.World == 947 && n.Kind == 3711).Acts[692];
        foreach (var fight in new[] { first, second })
        {
            Assert.Equal(3700, fight.Ally);
            Assert.Equal(6, fight.With.Count);
            Assert.Empty(fight.Lost!.Goals);
        }
        Assert.Empty(first.Won!.Goals);
        Assert.Equal(1, first.Won.Notes["kelbaConvoy"]);
        Assert.Contains(5036, second.Won!.Goals);
    }

    [Fact]
    public void Miranda_requires_the_map_question_then_an_explicit_convoy_agreement()
    {
        if (MapTests.Client is not { } folder) return;
        var content = Book(folder).Content;
        Assert.Empty(content.Goals[5088].Talk);
        Assert.Empty(content.Goals[5092].Talk);
        Assert.Equal(5088, content.Ends[7671]);
        Assert.Equal(5092, content.Ends[7843]);
        Assert.DoesNotContain(7666, content.Ends.Keys);
        var replies = Dialog.All(folder)[3081].Replies;
        Assert.Equal("IsAchievementRunning(2570)", replies.Single(r => r.Id == 7671).Criterion);
        Assert.Equal("IsAchievementRunning(2573)", replies.Single(r => r.Id == 7843).Criterion);
    }

    [Fact]
    public void Mishell_requires_the_royal_shark_and_an_egg_from_each_hero()
    {
        if (MapTests.Client is not { } folder) return;
        var content = Book(folder).Content;
        Assert.Equal(4244, Assert.Single(content.Goals[6736].Kill));
        Assert.Empty(content.Goals[6736].Use);
        Assert.Contains(Monster.All(folder)[4244].Drops, d => d.Item == 21694 && d.Rate == 1);
        Assert.Empty(content.Goals[6737].Talk);
        Assert.DoesNotContain(9674, content.Ends.Keys);
        Assert.DoesNotContain(9658, content.Ends.Keys);
        Assert.Equal(6737, content.Ends[9659]);
        Assert.True(content.Goals[6737].IndividualHandIn);
        Assert.Equal(1, content.Goals[6737].Items[21694]);
    }

    [Theory]
    [InlineData(4140, 18034, 18029)]
    [InlineData(4171, 18035, 18235)]
    public void Sanctuary_victories_release_the_client_after_the_final_scene_signal(int enemy, int scene, int release)
    {
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        var encounter = Assert.Single(people.Snares, s => s.World == 1102 && s.Deed.Fight == enemy);
        var won = Assert.IsType<Deed>(encounter.Deed.Won);
        Assert.Equal(new[] { 2203, scene }, won.Scene);
        Assert.Equal(0, won.SceneDurationMs);
        Assert.Equal(0, won.SceneEnd);
        var cleanup = Assert.IsType<Deed>(won.Then);
        Assert.Equal(new[] { 2203, release }, cleanup.Scene);
        Assert.Empty(cleanup.Goals);
    }

    [Fact]
    public void Mineral_tower_requires_the_captain_at_the_client_marker()
    {
        if (MapTests.Client is not { } folder) return;
        var book = Book(folder);
        var tower = NpcContent.Load(new WakfuSettings().ContentFolder);
        Assert.Contains(tower.Npcs, n => n.Kind == 4669 && n.World == 1201 && n.Dialog == 4108);
        Assert.DoesNotContain(8323, book.ByTalk[4669]);
        for (int reply = 10275; reply < 10281; reply++)
        {
            Assert.Equal(4109 + reply - 10275, tower.Replies[reply]);
            Assert.DoesNotContain(reply, book.Content.Ends.Keys);
        }
        Assert.Equal(8323, book.Content.Ends[10281]);
        Assert.True(book.Content.Goals[8322].TalkAtMarker);
        Assert.Contains(8322, book.ByTalk[4671]);
        var marker = Assert.Single(book.Goals[8322].Places);
        Assert.Equal(1134, marker.World);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        Assert.Contains(people.Npcs, n => n.Kind == 4671 && n.World == marker.World
            && n.X == marker.X && n.Y == marker.Y && n.Altitude == marker.Altitude);
        Assert.Contains(people.Npcs, n => n.Kind == 4671 && n.World == 1096);
    }

    [Fact]
    public void Palace_exit_uses_the_client_teleporter_after_defeating_the_boss()
    {
        if (MapTests.Client is not { } folder) return;
        var gate = new WorldElements(folder).Of(1084)[26828];
        var exit = Assert.Single(Teleporter.All(folder)[int.Parse(gate.Parameter)].Exits);
        Assert.Single(gate.Cells);
        Assert.Equal(1083, exit.World);
        var stories = NpcContent.Load(new WakfuSettings().ContentFolder);
        var rule = Assert.Single(stories.Reveals, r => r.World == 1084 && r.Element == gate.Id);
        Assert.Equal("IsAchievementComplete(2928)", rule.When);
    }

    [Fact]
    public void Stadium_return_uses_the_geyser_exit_after_the_cup()
    {
        if (MapTests.Client is not { } folder)
            return;
        var gate = new WorldElements(folder).Of(1035)[26313];
        var exit = Assert.Single(Teleporter.All(folder)[int.Parse(gate.Parameter)].Exits);
        var stories = NpcContent.Load(new WakfuSettings().ContentFolder);
        var pad = Assert.Single(stories.Snares, s => s.World == 1035 && s.X == gate.X && s.Y == gate.Y);
        Assert.Equal(0, pad.Reach);
        Assert.Equal("IsAchievementComplete(2769)", pad.When);
        Assert.Equal(new[] { (int)exit.World, exit.X, exit.Y, (int)exit.Altitude }, pad.Deed.Travel);
    }

    [Fact]
    public async Task Stadium_cup_checks_Khans_defeat_for_each_hero()
    {
        if (MapTests.Client is null)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        static QuestLog Stadium() => new() { Started = { [2769] = 1 }, Finished = { [2768] = 1 } };
        var leader = new WakfuCharacter(1, 1, "Belnador", 8, [], new Place(1035, -19, -154, -30)) { Experience = 100 * Level10 };
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
            { Character = leader, Account = new(1, "test", "test"), Quests = Stadium() };
        _server.Parts.Quests.HeroesOf = _ => [leader with { Id = 2 }, leader with { Id = 3 }];
        _store.Storage.Quests.Save(2, Stadium());
        _store.Storage.Quests.Save(3, Stadium());
        await _server.Parts.Quests.UsedAsync(client, 26217);
        Assert.DoesNotContain(5578, client.Quests.Goals);
        await _server.Parts.Quests.DoneAsync(client, [5577], id => id != 3);
        await _server.Parts.Quests.UsedAsync(client, 26217);
        Assert.Contains(2769, client.Quests.Finished.Keys);
        Assert.Contains(2769, _store.Storage.Quests.Of(2).Finished.Keys);
        Assert.DoesNotContain(5578, _store.Storage.Quests.Of(3).Goals);
        Assert.Contains(2769, _store.Storage.Quests.Of(3).Started.Keys);
    }

    [Theory]
    [InlineData(36356, 3633, 3634, 11810)]             // the three of Bellaphone Island
    [InlineData(36357, 3635, 3636, 11811)]
    [InlineData(36358, 3637, 3638, 11812)]
    [InlineData(22249, 648, 647, 3906)]                // and one of the hundred and seventy of the rest of the world
    public async Task A_treasure_of_the_world_opens_once_and_is_found(long chest, int empty, int opens, int goal)
    {
        if (MapTests.Client is not { } folder)
            return;
        const int shipwreck = 5800, treasureHunter = 1848;
        long world = goal > 11000 ? 1478 : 527;
        WorldElement treasure = new WorldElements(folder).Of(world)[chest];
        Activable made = Activable.All(folder)[int.Parse(treasure.Parameter)];
        Assert.Equal((empty, opens), (made.Actions[0].Groups[0].Steps[0].Id, made.Actions[0].Groups[0].Steps[1].Id));
        Place beside = new WorldMaps(folder).Nearest(world, treasure.X, treasure.Y, 2)!.Value;
        _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], beside) { Experience = 25 * Level10, IsNew = false });
        long id = _store.Of(3).Single().Id;
        var log = new QuestLog();
        log.Finished[shipwreck] = 1;                       // whoever comes to the island for the first time is taken to its scene
        log.Finished[treasureHunter] = 1;                  // and the old chests want it
        _store.Storage.Quests.Save(id, log);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient me = client;
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        async Task<int> OpenAsync()
        {
            await me.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(chest).Short((short)made.Actions[0].Id).Short(0).ToArray());
            WireReader script = await me.WaitForAsync("ElementScript");
            Assert.Equal(chest, script.Long());
            return script.Int();
        }

        Assert.Equal(opens, await OpenAsync());
        WireReader done = await me.WaitForAsync("QuestGoalDone");
        Assert.Equal((id, goal), (done.Long(), done.Int()));
        Assert.Equal(empty, await OpenAsync());
    }

    /// <summary>All of them, by the client's own table: each is an achievement with nothing else to do.</summary>
    [Fact]
    public void Every_treasure_of_the_world_has_its_achievement()
    {
        if (MapTests.Client is not { } folder)
            return;
        QuestBook book = Book(folder);
        int[] treasures = [.. Activable.All(folder).Values.SelectMany(each => each.Actions).SelectMany(action => action.Groups).Select(group => group.Treasure).Where(each => each > 0)];
        Assert.Equal(172, treasures.Length);
        Assert.Equal([1190], treasures.Where(each => book.Quests[each].Goals.Count != 1));                       // a door with three keys
    }

    /// <summary>The client says "never" of the goals that only remember what has been read, for the talks to ask about.</summary>
    [Fact]
    public async Task What_a_board_tells_is_remembered_although_its_goal_says_never()
    {
        const int stele = 34936, prophecy = 11015;
        const short uses = 0;                            // what the client sends for a board
        if (MapTests.Client is null)
            return;
        _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(1211, 8541, 8541, 0)) { Experience = 25 * Level10, IsNew = false });
        long id = _store.Of(3).Single().Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient me = client;
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());

        await me.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(stele).Short(uses).Short(0).ToArray());
        (long Who, int What) done = default;             // coming in has done one already
        for (int seen = 0; seen < 5 && done.What != prophecy; seen++)
        {
            WireReader goal = await me.WaitForAsync("QuestGoalDone");
            done = (goal.Long(), goal.Int());
        }

        Assert.Equal((id, prophecy), done);
    }

    [Fact]
    public async Task A_grave_is_honoured_by_using_it()
    {
        const int spirits = 2142, soldier = 4236;
        const short honour = 561;
        if (MapTests.Client is not { } folder)
            return;
        WorldElement grave = new WorldElements(folder).Of(527).Values.First(element => element.Kind == ElementKind.Activable && Math.Max(Math.Abs(element.X - 24), Math.Abs(element.Y - 113)) <= 1);
        _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(527, 25, 115, 0)) { Experience = 25 * Level10, IsNew = false });
        long id = _store.Of(3).Single().Id;
        // Already accepted at the board, not by walking up to this grave.
        var log = new QuestLog();
        log.Finished[5144] = log.Finished[5165] = 1; // Already past the level 30 class change reminder, and off the first islands.
        log.Started[spirits] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _store.Storage.Quests.Save(id, log);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient me = client;
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());

        await me.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(grave.Id).Short(honour).Short(0).ToArray());
        WireReader goal = await me.WaitForAsync("QuestGoalDone");
        Assert.Equal((id, soldier), (goal.Long(), goal.Int()));
    }

    [Fact]
    public async Task Zinit_reef_victory_replaces_the_three_heaps_without_completing_the_crossing()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
            { Character = new WakfuCharacter(1, 1, "Belnador", 8, [], new Place(980, -15, -44, -6)) };
        var book = Book(folder);
        var log = new QuestLog();
        log.Finished[2684] = 1;
        log.Started[2687] = 1;
        var questions = new PlayerQuestions(client, book, log, () => 0, DateTime.UtcNow, DateTime.UtcNow);
        string content = new WakfuSettings().ContentFolder;
        var people = NpcContent.Load(content);
        var elements = new WorldElements(folder);
        var scenery = new Scenery { Elements = elements, Holds = (_, condition) => questions.Holds(condition) };
        scenery.Stages(people.Reveals);

        void CheckShore(bool cleared)
        {
            foreach (var (heap, portal) in new[] { (25421, 25403), (25422, 25404), (25423, 25405) })
            {
                var debris = elements.Of(980)[heap];
                var gate = elements.Of(980)[portal];
                Assert.Equal((debris.X, debris.Y, debris.Altitude), (gate.X, gate.Y, gate.Altitude));
                Assert.Equal(ElementKind.Teleporter, gate.Kind);
                Assert.Equal(!cleared, scenery.Allows(client, 980, heap));
                Assert.Equal(cleared, scenery.Allows(client, 980, portal));
            }
        }

        CheckShore(false);
        var group = Assert.Single(MonsterArea.Load(content), a => a.World == 980 && a.Monsters.Contains(3768));
        Assert.True(group.Staged && questions.Holds(group.When));
        var win = Assert.Single(people.Feats, f => f.World == 980 && f.What == "fight" && f.Monsters.Contains(3768));
        Assert.True(questions.Holds(win.When));
        Assert.Empty(win.Deed.Goals);
        client.Account = new(1, "test", "test");
        client.Quests = log;
        var ready = client.Character! with { Id = 2 };
        var waiting = client.Character! with { Id = 3 };
        _server.Parts.Quests.HeroesOf = _ => [ready, waiting];
        _store.Storage.Quests.Save(ready.Id, new QuestLog { Started = { [2687] = 1 }, Finished = { [2684] = 1 } });
        await _server.Parts.Residents.DoneAsync(client, "fight", group.Monsters);
        Assert.Equal(1, _store.Storage.Quests.Of(ready.Id).Variables["zinitShore"]);
        Assert.False(_store.Storage.Quests.Of(waiting.Id).Variables.ContainsKey("zinitShore"));
        Assert.DoesNotContain(5306, log.Goals);
        CheckShore(true);
        Assert.False(questions.Holds(group.When));
        Assert.False(questions.Holds(win.When));
        Assert.Equal(986, book.Content.Goals[5306].World);
    }

    [Theory]
    [InlineData(2137, 4229, 89)]
    [InlineData(2138, 4230, 27)]
    [InlineData(2139, 4231, 65)]
    public void Astrub_dungeon_contracts_require_each_lower_contract_on_the_same_board(int id, int goal, int dungeon)
    {
        if (MapTests.Client is not { } client)
            return;
        QuestBook book = Book(client);
        Quest contract = book.Quests[id];
        Assert.Equal(3, contract.ContractRank);
        Assert.Equal(goal, Assert.Single(contract.Goals).Id);
        Assert.Equal(dungeon, book.Content.Goals[goal].Dungeon);

        var log = new QuestLog();
        foreach (Quest quest in book.Quests.Values.Where(q => q.Category is 237 or 238 or 239 && q.Id != id))
            log.Finished[quest.Id] = 1;
        Assert.True(book.Unlocked(id, log));
        foreach (Quest required in book.Quests.Values.Where(q => q.Category == contract.Category && q.Id != id))
        {
            log.Finished.Remove(required.Id);
            Assert.False(book.Unlocked(id, log));
            log.Finished[required.Id] = 1;
        }
    }

    [Fact]
    public void Tati_requires_the_saddle_dialogue_then_one_shared_powder_delivery()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = Book(folder);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        Assert.DoesNotContain(4087, book.ByWorld[527]);
        Assert.Equal(4087, book.Content.Ends[6510]);
        Assert.DoesNotContain(4099, book.ByTalk[2777]);
        var delivery = people.Deeds[6514];
        Assert.Equal(5, delivery.Takes[8414]);
        Assert.Equal(4099, Assert.Single(delivery.Goals));
        Assert.Equal(4101, book.Content.Ends[6517]);
    }

    [Fact]
    public void Jenrys_book_requires_returning_the_satchel_before_learning_credit()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = Book(folder);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        Assert.Contains(4135, book.ByUse[23033]);
        Assert.DoesNotContain(6534, book.Content.Ends.Keys);
        var delivery = people.Deeds[6534];
        Assert.Equal(1, delivery.Takes[18689]);
        Assert.Equal(4136, Assert.Single(delivery.Goals));
        Assert.Contains(4076, book.ByQuest[2048]);
    }

    [Fact]
    public async Task Temple_lever_only_updates_heroes_at_the_same_step()
    {
        if (MapTests.Client is null)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        static QuestLog Temple(int step) => new()
        {
            Started = { [2170] = 1 }, Finished = { [2166] = 1 }, Variables = { ["cultTemple"] = step }
        };
        var leader = new WakfuCharacter(1, 1, "Belnador", 8, [], new Place(887, 0, -7, 0));
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
            { Character = leader, Account = new(1, "test", "test"), Quests = Temple(1) };
        _server.Parts.Quests.HeroesOf = _ => [leader with { Id = 2 }, leader with { Id = 3 }];
        _store.Storage.Quests.Save(2, Temple(1));
        _store.Storage.Quests.Save(3, Temple(4));
        Assert.True(await _server.Parts.Residents.TouchAsync(client, 23399));
        Assert.Equal(2, client.Quests.Variables["cultTemple"]);
        Assert.Equal(2, _store.Storage.Quests.Of(2).Variables["cultTemple"]);
        Assert.Equal(4, _store.Storage.Quests.Of(3).Variables["cultTemple"]);
    }

    [Fact]
    public void Zinit_return_waits_for_the_last_reply_in_both_conversations()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = Book(folder);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        Assert.DoesNotContain(5310, book.ByTalk[1134]);
        Assert.Equal(0, book.Content.Goals[5311].Reach);
        Assert.Equal(3217, people.Replies[7993]);
        Assert.Equal(5310, book.Content.Ends[7994]);
        Assert.Equal([2786, 2787, 2788, 2789, 2790, 2791],
            new[] { 6743, 6744, 6749, 6750, 6751, 6752 }.Select(id => people.Replies[id]));
        Assert.Equal(5311, book.Content.Ends[6753]);
        Assert.Equal([2031, 16090], people.Deeds[6753].Scene);
        Assert.Contains(11376, book.ByQuest[2691]);
        Assert.Equal(5492, book.OfGoal[11376].Id);
    }

    [Fact]
    public async Task Cult_gallery_requires_the_drill_and_boss_before_the_Ullu_scene()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
            { Character = new WakfuCharacter(1, 1, "Belnador", 8, [], new Place(987, 18, -8, 0)) };
        var book = Book(folder);
        var log = new QuestLog();
        log.Finished[2688] = 1;
        log.Started[2689] = 1;
        var questions = new PlayerQuestions(client, book, log, () => 0, DateTime.UtcNow, DateTime.UtcNow);
        string content = new WakfuSettings().ContentFolder;
        var people = NpcContent.Load(content);
        var rooms = MonsterArea.Load(content).Where(area => area.World == 987).ToList();
        var scenery = new Scenery { Elements = new WorldElements(folder), Holds = (_, condition) => questions.Holds(condition) };
        scenery.Stages(people.Reveals);
        var drill = Assert.Single(people.Touches, t => t.Element == 25374);
        for (int step = 0; step < 4; step++)
        {
            Assert.False(scenery.Allows(client, 987, 25430));
            Assert.Equal(step == 2, questions.Holds(drill.When));
            if (step == 2)
            {
                Assert.DoesNotContain(rooms, room => questions.Holds(room.When));
                log.Variables["cultDrill"] = drill.Deed.Notes["cultDrill"];
                continue;
            }
            var room = Assert.Single(rooms, r => questions.Holds(r.When));
            var win = Assert.Single(people.Feats, f => f.World == 987 && questions.Holds(f.When));
            Assert.All(win.Monsters, m => Assert.Contains(m, room.Monsters));
            if (step == 3)
            {
                Assert.Equal(3780, room.Monsters.First());
                Assert.Equal(7, room.Monsters.Count());
            }
            log.Variables["cultDrill"] = win.Deed.Notes["cultDrill"];
        }
        Assert.True(scenery.Allows(client, 987, 25430));
        var exit = Assert.Single(people.Snares, s => s.World == 987 && questions.Holds(s.When));
        Assert.Equal([989, -6, -7, 0], exit.Deed.Travel);
        Assert.Equal(5308, Assert.Single(exit.Deed.Goals));
        log.Goals.Add(5308);
        var scene = Assert.Single(people.Snares, s => s.World == 989 && s.Arriving && questions.Holds(s.When));
        Assert.Equal([2029, 16087], scene.Deed.Scene);
        Assert.Equal([986, -6, -8, 0], scene.Deed.Then!.Travel);
        Assert.DoesNotContain(5309, scene.Deed.Then.Goals);
    }

    [Fact]
    public void Amakna_archaeology_requires_a_victory_then_Lauras_last_answer()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = Book(folder);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        var laura = Assert.Single(people.Npcs, npc => npc.World == 1134 && npc.Kind == 3814);
        Assert.Contains(book.Goals[5313].Places, p => p.World == laura.World && p.X == laura.X
            && p.Y == laura.Y && p.Altitude == laura.Altitude);
        Assert.DoesNotContain(5313, book.ByWorld[1134]);
        Assert.Contains(new Saying(3219, "IsAchievementObjectiveComplete(5312)"), laura.Says);
        Assert.Equal([3226, 3228, 3229, 3230], new[] { 8010, 8011, 8015, 8016 }.Select(id => people.Replies[id]));
        Assert.Equal(5313, book.Content.Ends[8017]);
        Assert.Contains(2698, book.After[2692]);
    }

    [Fact]
    public void The_temple_door_plays_the_archaeologists_scene_and_only_their_final_answers_count()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = Book(folder);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        foreach (long element in new long[] { 25603, 25604, 25605 })
            Assert.DoesNotContain(5335, book.ByUse[element]);
        var door = Assert.Single(people.Touches, t => t.Element == 25603 && t.Deed.Scene.FirstOrDefault() == 2055);
        Assert.Equal("IsAchievementRunning(2701)", door.When);
        Assert.Equal([2055, 16299], door.Deed.Scene);
        Assert.Equal([5335], door.Deed.Then!.Goals);
        Assert.Equal([3827, 3828, 3829, 3831, 3830], door.Deed.Cast);
        foreach (int kind in door.Deed.Cast)
            Assert.Single(people.Npcs, npc => npc.World == 1003 && npc.Kind == kind);
        Assert.Equal(3293, people.Replies[8068]);
        Assert.Equal(5336, book.Content.Ends[8073]);
        Assert.Equal(5337, book.Content.Ends[8119]);
        Assert.Equal(5338, book.Content.Ends[8072]);
        Assert.DoesNotContain(5337, book.ByTalk[3829]);
        Assert.DoesNotContain(5338, book.ByTalk[3827]);
    }

    [Fact]
    public void Magnum_requires_the_last_reply_and_Mimi_waits_for_the_lair()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = Book(folder);
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        Assert.Equal(3225, Assert.Single(people.Npcs, npc => npc.World == 1134 && npc.Kind == 3819).Dialog);
        Assert.Equal([3275, 3276, 3277, 3278, 3279, 3280, 3281, 3282],
            new[] { 8008, 8074, 8075, 8080, 8083, 8084, 8086, 8088 }.Select(id => people.Replies[id]));
        Assert.Equal([5339, 5342, 5344, 5347, 5348],
            new[] { 8078, 8081, 8085, 8087, 8089 }.Select(id => book.Content.Ends[id]));
        foreach (int goal in new[] { 5339, 5342, 5344, 5347 })
            Assert.DoesNotContain(goal, book.ByTalk[3819]);
        Assert.DoesNotContain(5348, book.ByWorld[1134]);
        var log = new QuestLog();
        Assert.False(book.Unlocked(2711, log));
        log.Finished[2710] = 1;
        Assert.True(book.Unlocked(2711, log));
        Assert.Contains(2711, book.After[2710]);
    }

    [Fact]
    public void The_well_uses_the_observe_action_and_requires_victory_after_the_scene()
    {
        if (MapTests.Client is not { } folder)
            return;
        var people = NpcContent.Load(new WakfuSettings().ContentFolder);
        var well = Assert.Single(people.Touches, t => t.Element == 25457);
        Assert.Equal(1134L, well.World);
        Assert.Equal(1, well.Action); // The UI sends 0 for use and 1 for inspect, not the table row number.
        Assert.Contains("IsAchievementRunning(2706)", well.When);
        Assert.Contains("not IsAchievementObjectiveComplete(5340)", well.When);
        Assert.Equal([2040, 16118], well.Deed.Scene);
        Assert.Empty(well.Deed.Goals);
        var battle = well.Deed.Then!;
        Assert.Empty(battle.Goals);
        Assert.Equal(3812, battle.Fight);
        Assert.Equal([3811], battle.With);
        Assert.Equal([5340], battle.Won!.Goals);
        Assert.DoesNotContain(5340, Book(folder).ByUse[25457]);
    }

    /// <summary>The client shows four quests at the side of the screen and lets the oldest go for a fifth; those that had more keep the last ones.</summary>
    [Fact]
    public void No_more_than_four_quests_are_followed()
    {
        var log = new QuestLog();
        Assert.All(new[] { 1, 2, 3, 4 }, quest => Assert.Equal([], log.Follow(quest)!));
        Assert.Null(log.Follow(2));
        Assert.Equal([1], log.Follow(5)!);
        Assert.Equal([2, 3, 4, 5], log.Followed);
        Assert.Equal([6, 7, 8, 9], new QuestLog { Followed = [1, 2, 3, 4, 5, 6, 7, 8, 9] }.Followed);
    }

    /// <summary>The number in "Defeat Dandel (real level > 34)" is that of a level, and not how many times.</summary>
    [Theory]
    [InlineData(6716, 1636)]
    [InlineData(8711, 4664)]
    [InlineData(8712, 4651)]
    public void A_level_in_the_text_of_a_goal_is_not_how_many_to_beat(int goal, int kind)
    {
        var action = QuestContent.Load(new WakfuSettings().ContentFolder).Goals[goal];
        Assert.Contains(kind, action.Kill);
        Assert.Equal(1, action.Times);
    }
}
