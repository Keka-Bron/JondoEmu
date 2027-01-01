using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The things to use, the ways to travel and those who talk; what reads the client is skipped without it.</summary>
public sealed class TravelTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long FloatingStones = 26540, IncarnamZaap = 26730, AstrubZaap = 19249;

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

    [Fact]
    public void An_element_travels_as_the_part_the_client_reads()
    {
        var writer = new WireWriter();
        new ElementsAppear([new ElementState(7, 2) { Usable = false, Blocks = true, Direction = 3 }]).Write(writer);
        var body = new WireReader(writer.ToArray());
        Assert.Equal(((short)1, 7L), (body.Short(), body.Long()));
        byte[] state = SerialParts.Unpack(body.Raw(body.Short()))[2];
        Assert.Equal([0, 2, 1, 0, 0, 1, 0, 3, 0, 0, 0, 0], state);
        Assert.Equal(0, body.Left);
    }

    [Fact]
    public void Somebody_to_talk_to_takes_the_bytes_the_clients_own_class_writes()
    {
        // One byte of form, then every part of it as the client's own writer leaves them for an empty NPC.
        int[] parts = [8, 9, 2, 2, 38, 1, 4, 1, 10, 1, 10, 4, 2, 2, 16, 2, 1];
        Assert.Equal(1 + parts.Sum(), new NpcSheet(-1, 4272, 1).ToBytes().Length);
    }

    [Fact]
    public void Every_zaap_drago_and_boat_is_something_to_use_in_its_world()
    {
        if (MapTests.Client is not { } client)
            return;
        var elements = new WorldElements(client);
        foreach (Station zaap in Station.Zaaps(client))
            Assert.Equal(ElementKind.Zaap, elements.Of(zaap.World!.Value)[zaap.Id].Kind);
        foreach (Station boat in Station.Boats(client))
            Assert.Equal(ElementKind.Boat, elements.Of(boat.World!.Value)[boat.Id].Kind);
        HashSet<long> dragos = [.. elements.Worlds().SelectMany(world => elements.Of(world).Values)
            .Where(element => element.Kind == ElementKind.Drago).Select(element => element.Id)];
        Assert.True(Station.Dragos(client).Count(drago => dragos.Contains(drago.Id)) > 100);
    }

    /// <summary>
    /// Whoever is moved again while its client still loads the world it goes to was told of what there is around it twice, there and then and
    /// once it had loaded: its client writes a fault for each resource that it has already.
    /// </summary>
    [Fact]
    public async Task What_is_around_is_told_once_to_who_is_moved_again_before_its_client_has_loaded()
    {
        if (MapTests.Client is null)
            return;
        WorldMaps maps = _server.Parts.World.Maps!;
        Place away = maps.Nearest(1136, 10, 11)!.Value, first = maps.Nearest(527, 0, 0)!.Value, fields = maps.Nearest(527, -75, -66)!.Value;
        long id = _store.Add(new WakfuCharacter(0, 5, "Belnador", 8, [1, 2], away) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "other");
        using (client)
        {
            async Task LoadsAsync()
            {
                await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
                await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
                await client.WaitForAsync("PlayedTime");
            }

            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await LoadsAsync();
            WakfuConnection me = _server.Parts.Population.Everybody().Single();
            client.Heard.Clear();
            await _server.Parts.World.TravelAsync(me, first);
            await _server.Parts.World.TravelAsync(me, fields);
            await LoadsAsync();
            var told = client.Heard.Where(each => each.Name == "ResourcesAppear").SelectMany(each => new ProtoReader(each.Body).Messages(3))
                .Select(each => (each.Number(2), each.Number(3))).ToList();
            Assert.NotEmpty(told);
            Assert.Equal(told.Count, told.Distinct().Count());
            // And its client is where the server has it, which it had been told before it could take it.
            string[] order = [.. client.Heard.Select(each => each.Name).Where(name => name is "EnterWorld" or "ActorSpawnPhase" or "ActorTeleport")];
            Assert.Equal(["EnterWorld", "ActorSpawnPhase", "ActorTeleport"], order.Take(3));
            Assert.Equal(fields, me.Character!.Place);
        }
    }

    /// <summary>
    /// Whoever left the game in a world whose story is over, and that nothing leads out of, came in there again, and so for ever; the same
    /// on top of a wall that nobody gets to. Everywhere else one comes in where one was.
    /// </summary>
    [Fact]
    public async Task Nobody_comes_in_where_there_is_no_way_out()
    {
        if (MapTests.Client is null)
            return;
        const long astrub = 527, shut = 9, road = 947, village = 1157, house = 312;
        const int attackedOnTheRoad = 2537;
        WorldMaps maps = _server.World.Maps!;
        async Task<Place> ComesInAsync(Place place, int quest = 0)
        {
            string name = $"Belnador{(char)('a' + _store.Of(3).Count)}";
            long id = _store.Add(new WakfuCharacter(0, 3, name, 8, [1, 2], place) { IsNew = false })!.Id;
            if (quest != 0)
                _store.Storage.Quests.Save(id, new Server.Quests.QuestLog { Started = { [quest] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() } });
            (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
            using (client)
            {
                await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
                await client.WaitForAsync("EnterWorld");
                return _store.Find(id)!.Place;
            }
        }

        Place onTheRoad = maps.Nearest(road, -8, -4)!.Value, inTheVillage = maps.Nearest(village, -31, -27)!.Value, hall = maps.Nearest(house, 4, 1)!.Value, indoors = new(astrub, -53, 34, 8);
        Assert.Equal(astrub, (await ComesInAsync(maps.Nearest(shut, 0, 0)!.Value)).World);
        Assert.Equal(onTheRoad, await ComesInAsync(onTheRoad));                   // one walks back from it, whatever its story says
        Assert.Equal(onTheRoad, await ComesInAsync(onTheRoad, attackedOnTheRoad));
        Assert.Equal(inTheVillage, await ComesInAsync(inTheVillage));             // nothing leads out but who keeps its gate
        Assert.Equal(hall, await ComesInAsync(hall));
        Assert.Equal(indoors, await ComesInAsync(indoors));

        Place wall = (from x in Enumerable.Range(-60, 60) from y in Enumerable.Range(0, 60) from ground in maps.At(astrub, x, y) where ground.Walkable select new Place(astrub, x, y, ground.Altitude)).First(maps.IsNook);
        Place beside = await ComesInAsync(wall);
        Assert.True(maps.IsReached(beside) && beside.World == astrub, $"{wall} to {beside}");
        Assert.InRange(Math.Max(Math.Abs(beside.X - wall.X), Math.Abs(beside.Y - wall.Y)), 0, 6);
    }

    /// <summary>The kingdom of Shhhudoku of an older version: the client has its maps but not the world in its list, and stays black in it. The one of now is another.</summary>
    private const int OldKingdom = 444, Kingdom = 1295;

    [Fact]
    public void Every_way_that_players_have_leads_to_a_world_that_the_client_opens()
    {
        if (MapTests.Client is not { } client)
            return;
        WorldMaps maps = new(client);
        WorldElements elements = new(client);
        IReadOnlyDictionary<long, ListedWorld> listed = Territory.Listed(client);
        Assert.Equal(742, listed.Count);
        Assert.Equal(Territory.All(client).Count, listed.Values.Sum(world => world.Lands.Count));
        Assert.False(maps.Exists(OldKingdom));
        Assert.True(maps.Exists(Kingdom));
        Assert.Equal([1161, 1203, 1217, 1218, 1219, 1277, 1279], listed.Keys.Where(maps.IsField).Order());

        IReadOnlyDictionary<int, Teleporter> doors = Teleporter.All(client);
        List<(string Way, long World)> ways =
        [
            .. from world in listed.Keys from element in elements.Of(world).Values where element.Kind == ElementKind.Teleporter && Scenery.IsShown(element)
               where int.TryParse(element.Parameter, out int id) && doors.ContainsKey(id)
               from exit in doors[int.Parse(element.Parameter)].Exits select ($"door {element.Id} of {world}", (long)exit.World),
            .. Station.Zaaps(client).Concat(Station.Boats(client)).Where(way => elements.Of(way.World!.Value).ContainsKey(way.Id)).Select(way => ($"zaap or boat {way.Id}", (long)way.World!.Value)),
            .. Dungeon.All(client).Values.Where(dungeon => listed.ContainsKey(dungeon.Entry)).Select(dungeon => ($"dungeon {dungeon.Id}", dungeon.World)),
        ];
        Assert.True(ways.Count > 2000, $"{ways.Count}");
        Assert.Equal([OldKingdom], ways.Where(way => !maps.Exists(way.World)).Select(way => way.World).Distinct());     // a door of a world that nothing leads to
    }

    [Fact]
    public async Task Nobody_is_left_in_a_world_that_the_client_does_not_open()
    {
        if (MapTests.Client is null)
            return;
        const long before = 552, door = 18996, field = 1218;
        const int exit = 1088;
        // Who was left in it comes in somewhere else.
        WakfuCharacter lost = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Toralin", 8, [1, 2], new Place(OldKingdom, 6, 14, -80)) { IsNew = false })!;
        (FakeClient staff, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (staff)
        {
            await staff.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(lost.Id).LongText(lost.Name).ToArray());
            await staff.WaitForAsync("EnterWorld");
            Place now = _store.Find(lost.Id)!.Place;
            Assert.NotEqual(OldKingdom, now.World);
            await staff.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());

            async Task RefusedAsync(string what, byte[] body, string? why = null)
            {
                Place from = _store.Find(lost.Id)!.Place;
                await staff.SayAsync(what, WorldChannel, body);
                string said;
                do
                {
                    WireReader line = await staff.WaitForAsync("VicinityChat");
                    line.ShortText();
                    said = System.Text.Encoding.UTF8.GetString(line.Rest());
                }
                while (!said.Contains(why ?? Server.Texts.NoWorld("en")));
                Assert.Equal(from, _store.Find(lost.Id)!.Place);
            }

            await RefusedAsync("VicinityChatRequest", new WireWriter().Text($".goto {OldKingdom}").ToArray());
            await RefusedAsync("VicinityChatRequest", new WireWriter().Text($".goto {field}").ToArray(), Server.Texts.OnlyInBattle("en"));
            WakfuConnection client = _server.Parts.Population.Everybody().Single();
            await _server.World.TravelAsync(client, new Place(before, 2, -37, _server.World.Maps!.Nearest(before, 2, -37)!.Value.Altitude));
            await staff.WaitForAsync("EnterWorld");
            await staff.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await RefusedAsync("TeleporterUseRequest", new WireWriter().Long(door).Int(Teleporter.All(MapTests.Client)[exit].Exits.Single().Id).Bool(false).Int(2).ToArray());
        }
    }

    [Fact]
    public void Teleporters_lead_to_ground()
    {
        if (MapTests.Client is not { } client)
            return;
        var maps = new WorldMaps(client);
        List<TeleporterExit> exits =
            [.. Teleporter.All(client).Values.SelectMany(teleporter => teleporter.Exits).Where(exit => maps.Exists(exit.World))];
        int solid = exits.Count(exit => maps.CanStand(new Place(exit.World, exit.X, exit.Y, (short)exit.Altitude)));
        Assert.True(solid > exits.Count * 0.99, $"{solid} of {exits.Count}");
    }

    [Fact]
    public void Our_npcs_stand_somewhere_and_every_reply_of_theirs_leads_on_or_out()
    {
        if (MapTests.Client is not { } client)
            return;
        NpcContent content = NpcContent.Load(new WakfuSettings().ContentFolder);
        IReadOnlyDictionary<int, Dialog> dialogs = Dialog.All(client);
        var maps = new WorldMaps(client);
        Assert.NotEmpty(content.Npcs);
        foreach (Deed deed in content.Deeds.Values.Concat(content.Welcomes.Select(each => each.Deed)).Concat(content.Snares.Select(each => each.Deed)).SelectMany(deed => deed.All))
            if (deed.Travel is [var world, var x, var y, var altitude])
                Assert.True(maps.CanStand(new Place(world, x, y, (short)altitude)), $"{world} {x} {y} {altitude}");
        NpcContent[] stories = [.. NpcContent.Stories(new WakfuSettings().ContentFolder).Select(NpcContent.Read)];   // StoryTests looks at theirs
        HashSet<int> told = [.. stories.SelectMany(story => (story.Replies ?? new Dictionary<int, int>()).Values.Concat((story.Npcs ?? []).SelectMany(npc => npc.Dialogs.Append(npc.Dialog).Concat(npc.Says.Select(each => each.Dialog)))))];
        foreach (Npc npc in content.Npcs.Where(npc => !stories.SelectMany(story => story.Npcs ?? []).Any(theirs => theirs.Name == npc.Name && theirs.World == npc.World)))
        {
            Assert.True(maps.CanStand(new Place(npc.World, npc.X, npc.Y, npc.Altitude)), $"{npc}");
            HashSet<int> seen = [.. npc.Dialogs.Append(npc.Dialog).Concat(npc.Actions.Values).Where(dialog => dialog != 0)];
            Queue<int> left = new(seen);
            while (left.TryDequeue(out int id))
                foreach (DialogReply reply in told.Contains(id) ? [] : dialogs[id].Replies)
                {
                    bool leads = content.Replies.TryGetValue(reply.Id, out int next);
                    Assert.True(leads != content.Endings.Contains(reply.Id) || stories.Any(story => story.Replies?.ContainsKey(reply.Id) == true || story.Deeds.ContainsKey(reply.Id)), $"reply {reply.Id} of {id}");
                    if (leads && next != 0 && seen.Add(next))
                        left.Enqueue(next);
                }
        }
    }

    [Fact]
    public async Task From_the_arrival_of_incarnam_one_gets_to_astrub_by_oneself()
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterAsync(new Place(1071, 34, 0, -33));
        await client.WaitForAsync("KnownTravels");
        Assert.Contains(FloatingStones, Elements(await client.WaitForAsync("ElementsAppear")));
        int exit = Teleporter.All(MapTests.Client)[2238].Exits.Single().Id;
        await client.SayAsync("TeleporterUseRequest", WorldChannel,
            new WireWriter().Long(FloatingStones).Int(exit).Bool(false).Int(2).ToArray());
        await client.WaitForAsync("EnterWorld");
        Assert.Equal(1076, _store.Of(3).Single().Place.World);

        // The zaap is still far: asking for it from here is refused, and beside it it takes the player.
        await client.SayAsync("TravelRequest", WorldChannel, new WireWriter().Long(IncarnamZaap).Long(AstrubZaap).ToArray());
        client.Dispose();
        _store.Save(_store.Of(3).Single() with { Place = new Place(1076, 44, -1, -40) });
        using FakeClient again = await EnterAsync(null);
        await again.SayAsync("TravelRequest", WorldChannel, new WireWriter().Long(IncarnamZaap).Long(AstrubZaap).ToArray());
        await again.WaitForAsync("EnterWorld");
        Assert.Equal(new Place(527, 0, 32, 0), _store.Of(3).Single().Place);
    }

    [Fact]
    public async Task A_gate_opens_to_what_its_client_keeps_apart_for_quests()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int compass = 18722, mist = 1905, forItself = 9614, pile = 10;
        var book = new ItemBook(folder);
        WorldElement gate = new WorldElements(folder).Of(527).Values.First(element => element.Kind == ElementKind.Teleporter && element.Parameter == $"{mist}");
        // In the bags, where all of it went once, the client does not look for it.
        long id = _store.Add(new WakfuCharacter(0, 3, "Nerivan", 1, [1, 2], new Place(527, gate.X, gate.Y, gate.Altitude)) { IsNew = false, Experience = Experience.Of(60) })!.Id;
        long pocket = new Belongings(id, _store.Storage.Items, book).Bags.First().Uid;
        _store.Storage.Items.Save([new OwnedItem(_store.Storage.Items.NextUid(), id, compass) { Bag = pocket, Quantity = 2 }], []);
        using FakeClient client = await EnterAsync(null);
        WireReader known;
        do                                               // all that the account has comes in the same kind of message, its characters and its companions in one
            known = await client.WaitForAsync("KnownAccountItems");
        while (known.Int() != 1 || known.Int() != 4);
        Assert.Equal(new ProtoWriter().Message(1, new ProtoWriter().Number(1, compass).Number(2, 2)).ToArray(), known.Block());
        var mine = new Belongings(id, _store.Storage.Items, book, 3);
        Assert.Equal(2, mine.Count(compass));
        Assert.Equal(2, new Belongings(id + 1, _store.Storage.Items, book, 3).Count(compass));       // another one of the account
        Assert.Equal(0, new Belongings(id + 1, _store.Storage.Items, book, 4).Count(compass));
        Assert.Equal([new QuestItemChange(forItself, 3, IsNew: true)], mine.Add(forItself, 3, out int left));
        Assert.Equal(0, left);
        Assert.Equal([new QuestItemChange(forItself, pile)], mine.Add(forItself, 20, out _));          // no more than a pile
        Assert.Empty(mine.Add(forItself, 1, out left));
        Assert.Equal(0, left);
        Assert.Equal([new QuestItemChange(forItself, 1)], mine.Take(forItself, pile - 1)!);
        Assert.Equal([new QuestItemChange(forItself, 0)], mine.Take(forItself, 1)!);
        Assert.Null(mine.Take(forItself, 1));

        int exit = Teleporter.All(folder)[mist].Exits.Single().Id;
        await client.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(gate.Id).Int(exit).Bool(false).Int(2).ToArray());
        await client.WaitForAsync("EnterWorld");
        Assert.Equal(913, _store.Of(3).Single().Place.World);
        Assert.Equal(2, mine.Count(compass));            // the gate only looks at it
    }

    [Fact]
    public async Task Walking_into_another_square_moves_the_map_and_tells_what_is_new()
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterAsync(new Place(527, 8, 53, 0));
        await client.WaitForAsync("MapCenter");
        HashSet<long> known = [.. Elements(await client.WaitForAsync("ElementsAppear"))];
        const byte south = 3;
        var walk = new WireWriter().Int(1);
        new WalkPath(8, 53, 0, [new Step(south, 0), new Step(south, 0)]).Write(walk);
        await client.SayAsync("WalkRequest", WorldChannel, walk.ToArray());
        WireReader center = await client.WaitForAsync("MapCenter");
        Assert.Equal((8, 54), (center.Int(), center.Int()));
        Assert.All(Elements(await client.WaitForAsync("ElementsAppear")), id => Assert.DoesNotContain(id, known));
    }

    [Fact]
    public async Task Somebody_answers_and_says_goodbye()
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterAsync(new Place(1071, 11, 1, -13));
        long npc;
        do                                               // the monsters around come by the same message
        {
            WireReader spawn = await client.WaitForAsync("ActorSpawn");
            Assert.Equal((false, ActorKind.Npc), (spawn.Bool(), spawn.Byte() > 0 ? spawn.Byte() : -1));
            npc = spawn.Long();
        } while (npc < -1_999_999);

        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(npc).Long(850).ToArray());
        WireReader open = await client.WaitForAsync("DialogOpen");
        Assert.Equal((3486, (byte)2, npc), (open.Int(), open.Byte(), open.Long()));
        Assert.Equal(3489, await ReplyAsync(client, 3486, 8704));
        Assert.Equal(DialogStep.End, await ReplyAsync(client, 3486, 8707));
        Assert.Equal(DialogStep.End, await ReplyAsync(client, 3486, 5914));   // a reply of another conversation
    }

    private static async Task<int> ReplyAsync(FakeClient client, int dialog, int reply)
    {
        await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(dialog).Int(reply).ToArray());
        return (await client.WaitForAsync("DialogStep")).Int();
    }

    private static List<long> Elements(WireReader body)
    {
        List<long> ids = [];
        for (int left = body.Short(); left > 0; left--)
        {
            ids.Add(body.Long());
            body.Raw(body.Short());
        }

        return ids;
    }

    /// <summary>Comes in with a new character at a place, or with the one there already is.</summary>
    private async Task<FakeClient> EnterAsync(Place? place)
    {
        WakfuCharacter character = place is { } start
            ? _store.Add(new WakfuCharacter(0, 3, "Belnador", 1, [8, 1], start))!
            : _store.Of(3).Single();
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel,
            new WireWriter().Long(character.Id).LongText(character.Name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "es"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        return client;
    }
}
