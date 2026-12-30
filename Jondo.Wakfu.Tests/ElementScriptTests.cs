using System.Net;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>What the things of the world show when they are used: the client has a script for it and waits for the server to ask for it.</summary>
public sealed class ElementScriptTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    private readonly CharacterStore _store = new();
    private readonly HandClock _clock = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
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

    private async Task<(FakeClient Client, WakfuConnection Side)> StandAsync(Place place, QuestLog? journal = null, string account = "one", int owner = 3)
    {
        string name = owner == 3 ? "Belnador" : "Ramildor";
        long id = _store.Add(new WakfuCharacter(0, owner, name, 8, [1, 2], place) { IsNew = false, Experience = Experience.Of(200) })!.Id;
        if (journal is not null)
            _store.Storage.Quests.Save(id, journal);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, account);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettleAsync(client);
        return (client, _server.Parts.Population.Everybody().Single(each => each.Character!.Id == id));
    }

    /// <summary>All that was said before has been answered.</summary>
    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    private static async Task UseAsync(FakeClient client, long element, short group = 0)
    {
        client.Heard.Clear();
        await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(element).Short(group).ToArray());
        await SettleAsync(client);
    }

    private static List<(long Element, int Step, long User)> ScriptsOf(FakeClient client)
    {
        List<(long, int, long)> all = [];
        foreach (var (_, body) in client.Heard.ToList().Where(each => each.Name == "ElementScript"))
        {
            var script = new WireReader(body);
            (long element, int step) = (script.Long(), script.Int());
            Assert.Equal(1, script.Byte());
            var named = new Dictionary<string, long>();
            for (int left = script.Int(); left > 0; left--)
                named[script.LongText()] = script.Long();
            Assert.Equal(element, named["elementId"]);
            all.Add((element, step, named.GetValueOrDefault("userId")));
        }

        return all;
    }

    private static Place Beside(string folder, long world, long element, int reach = 4) =>
        new WorldElements(folder).Of(world)[element] is var thing ? new WorldMaps(folder).Nearest(world, thing.X, thing.Y, reach)!.Value : default;

    [Theory]
    [InlineData(711, 20474, 0, 481)]                   // a bubble over who plays
    [InlineData(346, 35964, 1, 3588)]                  // the second page of a guide
    [InlineData(554, 19587, 0, 342)]                   // a sound
    [InlineData(553, 19470, 0, 340)]                   // sparks
    [InlineData(1024, 26252, 0, 2493)]                 // a gesture and what one thinks
    [InlineData(1368, 33808, 0, 3418)]                 // a bubble over who uses it, by its number
    public async Task What_a_thing_shows_is_asked_of_the_client(long world, long element, short group, int step)
    {
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, WakfuConnection side) = await StandAsync(Beside(folder, world, element));
        using (client)
        {
            await UseAsync(client, element, group);
            Assert.Equal([(element, step, side.Character!.Id)], ScriptsOf(client));
        }
    }

    /// <summary>The client's table says of each script whether it is broadcast around: one slides for all, and only its own client stops taking orders.</summary>
    [Fact]
    public async Task Only_what_the_table_says_is_shown_to_those_near()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long world = 1135, slide = 25371;
        const int stops = 2389, slides = 2388;
        Place beside = Beside(folder, world, slide);
        (FakeClient client, WakfuConnection side) = await StandAsync(beside);
        (FakeClient other, _) = await StandAsync(beside, account: "four", owner: 4);
        using (client)
        using (other)
        {
            other.Heard.Clear();
            await UseAsync(client, slide);
            await SettleAsync(other);
            long who = side.Character!.Id;
            Assert.Equal([(slide, slides, who), (slide, stops, who)], ScriptsOf(client).Order());
            Assert.Equal([(slide, slides, who)], ScriptsOf(other));
        }
    }

    /// <summary>A cannon: its script hides the player and shows it fly for as long as the row of the journey says.</summary>
    [Fact]
    public async Task A_journey_is_shown_before_it_is_made()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long world = 1124, cannon = 35210;
        const int flight = 3549;
        Place beside = Beside(folder, world, cannon);
        (FakeClient client, WakfuConnection side) = await StandAsync(beside);
        using (client)
        {
            await UseAsync(client, cannon);
            Assert.Equal([flight], ScriptsOf(client).Select(script => script.Step));
            _clock.Advance(TimeSpan.FromMilliseconds(3400));
            await UseAsync(client, cannon);                // it is on its way: once more does nothing
            Assert.Empty(ScriptsOf(client));
            Assert.Equal(beside, side.Character!.Place);
            _clock.Advance(TimeSpan.FromMilliseconds(200));
            for (int tries = 0; tries < 500 && side.Character!.Place == beside; tries++)
                await Task.Delay(20);
            Assert.Equal((world, 3, -20), (side.Character!.Place.World, side.Character.Place.X, side.Character.Place.Y));
        }
    }

    /// <summary>The barrier of the Wild Camp: the goal of who crosses it inwards comes with the crossing, three seconds after it is used.</summary>
    [Fact]
    public async Task A_goal_of_a_journey_waits_for_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long world = 1118, barrier = 27540;
        const int crosses = 3583, goal = 6741, sceptre = 18384;
        int quest = Quest.All(folder).Values.Single(each => each.Goals.Any(of => of.Id == goal)).Id;
        (FakeClient client, WakfuConnection side) = await StandAsync(new Place(world, 3, -99, 10), new QuestLog { Started = { [quest] = 1 } });
        using (client)
        {
            side.Belongings!.Add(sceptre, 1, out _);
            await UseAsync(client, barrier);
            Assert.Equal([crosses], ScriptsOf(client).Select(script => script.Step));
            Assert.DoesNotContain(goal, side.Quests!.Goals);
            _clock.Advance(TimeSpan.FromSeconds(3));
            WireReader done = await client.WaitForAsync("QuestGoalDone");
            Assert.Equal((side.Character!.Id, goal), (done.Long(), done.Int()));
            Assert.Equal((1, -99), (side.Character.Place.X, side.Character.Place.Y));
        }
    }

    /// <summary>What a story does with a thing is done once, and the client still shows how the thing is used.</summary>
    [Fact]
    public async Task A_story_keeps_the_gesture_of_what_it_is_told_with()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long world = 943, element = 25169;
        const int quest = 2557, goal = 5060, gesture = 2239;
        (FakeClient client, WakfuConnection side) = await StandAsync(Beside(folder, world, element), new QuestLog { Started = { [quest] = 1 } });
        using (client)
        {
            await UseAsync(client, element);
            Assert.Equal([gesture], ScriptsOf(client).Select(script => script.Step));
            Assert.Single(client.Heard.ToList(), each => each.Name == "QuestGoalDone");
            Assert.True(side.Quests!.Goals.Contains(goal) || side.Quests.Finished.ContainsKey(quest));
        }
    }

    [Fact]
    public async Task A_step_without_a_script_of_the_client_asks_for_none()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long world = 844, element = 22364;
        const int step = 1027;
        Assert.DoesNotContain(step, Activable.Scripts(folder));
        (FakeClient client, _) = await StandAsync(Beside(folder, world, element));
        using (client)
        {
            await UseAsync(client, element);
            Assert.Empty(ScriptsOf(client));
        }
    }

    /// <summary>All of the table: the ones with a script are for one or for all, and a journey waits as long as its row says.</summary>
    [Fact]
    public void The_table_says_who_sees_each_script()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlySet<int> scripts = Activable.Scripts(folder);
        ActivableStep[] steps = [.. Activable.All(folder).Values.SelectMany(each => each.Actions).SelectMany(action => action.Groups).SelectMany(group => group.Steps)];
        ActivableStep[] shown = [.. steps.Where(step => step.Effect == ActivableEffect.Script && scripts.Contains(step.Id)).DistinctBy(step => step.Id)];
        Assert.True(shown.Length > 1200, $"{shown.Length}");
        Assert.InRange(shown.Count(step => step.IsForAll), 200, 230);
        Assert.Contains(steps, step => step.Delay == TimeSpan.FromSeconds(3));
        Assert.All(steps.Where(step => step.Effect != ActivableEffect.Teleport), step => Assert.Equal(TimeSpan.Zero, step.Delay));
    }

    /// <summary>The map asks for it as it opens, to colour the territories by the nation of who looks after each.</summary>
    [Fact]
    public async Task The_map_is_told_who_looks_after_each_territory()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long astrub = 527;
        int all = _server.Parts.Residents.ProtectorsIn(astrub).Count;
        Assert.True(all > 1);
        (FakeClient client, _) = await StandAsync(new WorldMaps(folder).Nearest(astrub, 0, 0)!.Value);
        using (client)
        {
            await client.SayAsync("MapRefreshRequest", WorldChannel, []);
            WireReader list = await client.WaitForAsync("ProtectorList");
            Assert.Equal((list.Left - sizeof(short), all), (list.Short(), list.Short()));
        }
    }

    /// <summary>The fireworks: everybody near sees them, and one is used up; the flag of a pioneer is only for who has it, and stays.</summary>
    [Theory]
    [InlineData(9724, 904, true, true)]
    [InlineData(9724, 904, true, false)]
    [InlineData(11285, 1570, false, false)]
    public async Task A_firework_goes_off_where_it_is_thrown(int item, int use, bool all, bool thrown)
    {
        if (MapTests.Client is not { } folder)
            return;
        Place at = new WorldMaps(folder).Nearest(527, 0, 0)!.Value;
        (FakeClient client, WakfuConnection side) = await StandAsync(at);
        (FakeClient other, _) = await StandAsync(at, account: "four", owner: 4);
        using (client)
        using (other)
        {
            long uid = side.Belongings!.Add(item, 2, out _)[0].Uid;
            (other.Heard, client.Heard).Item1.Clear();
            Place off = thrown ? at with { X = at.X + 3, Altitude = (short)(at.Altitude + 1) } : at;
            var body = new WireWriter().Int(use).Long(uid);
            await client.SayAsync("ItemUseRequest", WorldChannel, (thrown ? body.Bool(true).Int(off.X).Int(off.Y).Short(off.Altitude) : body).ToArray());
            var script = new WireReader((await client.WaitForAsync("ItemScript")).Rest());
            Assert.Equal((0L, use, 0, 4), (script.Long(), script.Int(), script.Byte(), script.Int()));
            var named = Enumerable.Range(0, 4).ToDictionary(_ => script.LongText(), _ => script.Long());
            Assert.Equal((side.Character!.Id, off.X, off.Y, off.Altitude), (named["user"], (int)named["castCellX"], (int)named["castCellY"], (short)named["castCellZ"]));
            await SettleAsync(client);
            await SettleAsync(other);
            Assert.Equal(all ? 1 : 0, other.Heard.ToList().Count(each => each.Name == FakeClient.HeardAs("ItemScript")));
            Assert.Equal(all ? 1 : 2, side.Belongings.Count(item));
        }
    }

    [Fact]
    public async Task What_puts_a_state_puts_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long world = 603, element = 19651;
        const int state = 2027;
        (FakeClient client, WakfuConnection side) = await StandAsync(Beside(folder, world, element));
        using (client)
        {
            await UseAsync(client, element);
            Assert.Contains(state, side.States.Keys);
        }
    }
}
