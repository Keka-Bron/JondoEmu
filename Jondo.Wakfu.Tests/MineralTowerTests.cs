using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The Mineral Tower of level 36: its one room, the door that asks for an Incantation, the crystals and the rules that change from one run to the next.</summary>
public sealed class MineralTowerTests : IAsyncLifetime
{
    private const long Tower = 1159, Lock = 33366;
    private const int Agony = 4651, Incantation = 28028, Crystals = 1282;
    private static readonly (int X, int Y)[] Marks = [(22, -3), (22, 3), (29, -2), (29, 4)];

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, new HandClock());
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

    private static (Dungeons Dungeons, MonsterArea Area) Load(string folder)
    {
        var dungeons = new Dungeons(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder);
        return (dungeons, Assert.Single(dungeons.AreasOf(Tower)));
    }

    [Fact]
    public void Its_room_is_the_one_of_the_game()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (dungeons, area) = Load(folder);
        Arena arena = dungeons.FieldOf(area)!;
        Assert.NotNull(arena.Share(area.Placement!));
        Assert.Equal((161, 38, 6, 6), (arena.Count, arena.All.Count(arena.IsEdge), arena.All.Count(cell => arena.SideOf(cell) == 0), arena.All.Count(cell => arena.SideOf(cell) == 1)));
        Assert.Equal(Marks.Select(cell => (Crystals, cell.X, cell.Y)).Order(), area.Laid.Order());
        Assert.True(area.Placement!.Roams);
    }

    /// <summary>On the first turn there is a crystal of each element, always on the same four cells, and not always the same one on each.</summary>
    [Fact]
    public async Task The_four_crystals_come_to_their_cells_and_change_places()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (dungeons, area) = Load(folder);
        var challengers = Challengers.From(folder);
        HashSet<string> orders = [], rules = [];
        for (int seed = 0; seed < 24; seed++)
        {
            await using var groups = new MonsterGroups(new WorldMaps(folder), Monster.All(folder), [], new HandClock(), new Random(seed));
            MonsterGroup group = Assert.Single(await groups.BringAsync(area));
            Assert.Equal([5279, 5280, 5281], group.Rules.Select(rule => rule.State));
            Assert.All(group.Rules, rule => Assert.InRange(rule.Level, 1, 2));
            rules.Add(string.Join(" ", group.Rules.Select(rule => rule.Level)));
            var fight = new Fight(1, dungeons.FieldOf(area)!, [.. Enumerable.Range(1, 3).Select(id => new Challenger(id, ActorKind.Player, 8, 36, area.Placement!.Start) { Health = 5_000 })],
                challengers.Of(group), new HandClock(), _ => Task.CompletedTask, placement: area.Placement)
                { Against = group, Being = challengers.BeingIn, Laid = challengers.LaidIn(group), Lots = new Random(seed) };
            fight.LayWhatWasThere();
            foreach (Fighter member in fight.Fighters.ToArray())
                foreach (var passive in member.Who.Passives)
                    new SpellRun(fight, passive).Stand(member);
            typeof(Fight).GetField("_round", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(fight, (short)1);
            fight.Broadcast(FightEvent.FightStart);
            fight.Broadcast(FightEvent.RoundStart);
            Fighter agony = fight.Fighters.Single(each => each.Who.Breed == Agony);
            Assert.All(group.Rules, rule => Assert.Equal(rule.Level, agony.InState(rule.State)?.Level));
            Assert.Equal(1, new[] { 5295, 5296 }.Count(state => agony.InState(state) is not null));
            Fighter[] crystals = [.. fight.Fighters.Where(each => each.Who.Breed is >= 4657 and <= 4660).OrderBy(each => each.Cell.X).ThenBy(each => each.Cell.Y)];
            Assert.Equal(Marks, crystals.Select(each => (each.Cell.X, each.Cell.Y)));
            Assert.Equal(4, crystals.Select(each => each.Who.Breed).Distinct().Count());
            orders.Add(string.Join(" ", crystals.Select(each => each.Who.Breed)));
        }

        Assert.True(orders.Count > 4, $"{orders.Count} orders");
        Assert.True(rules.Count > 4, $"{rules.Count} rules");
    }

    /// <summary>Nobody gets to her without an Imperfect Feca Incantation, which the door keeps. She waits with the same rules for whoever has lost, and has others in another run.</summary>
    [Fact]
    public async Task Its_door_opens_for_an_Incantation()
    {
        if (MapTests.Client is not { } folder)
            return;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(546, -49, 18, -1)) { IsNew = false, Experience = Experience.Of(40) })!.Id;
        (FakeClient arrived, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using FakeClient client = arrived;
        await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
        WakfuConnection me = null!;
        async Task EnterAsync()
        {
            await client.SayAsync("VicinityChatRequest", 3, new WireWriter().Text($".goto {Tower} 10 0").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
            for (int left = 400; left > 0 && (me = _server.Parts.Population.Everybody().SingleOrDefault()!)?.Character?.Place is not { World: Tower, Copy: not 0 }; left--)
                await Task.Delay(25);
            for (int left = 400; left > 0 && _server.Parts.Population.Monsters!.OfBoss(me.Character!.Place) is null; left--)
                await Task.Delay(25);
        }

        await EnterAsync();
        MonsterGroup group = _server.Parts.Population.Monsters!.OfBoss(me.Character!.Place)!;
        var things = new WorldElements(folder).Of(Tower);
        WireReader shown = await client.WaitForAsync("SceneMoment");
        shown.Bool();
        Assert.Equal((21140, 2441), (shown.Int(), shown.Int()));
        Task UseAsync() => client.SayAsync("ElementActionRequest", 3, new WireWriter().Long(Lock).Short(0).ToArray());
        async Task SettleAsync()
        {
            await client.SayAsync("ServerPingRequest", 3, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
            await client.WaitForAsync("PingResult");
        }

        await UseAsync();
        await SettleAsync();
        Assert.False(_server.Parts.Fights.MayHunt(me, group));
        Assert.Equal("This door is shut. What opens it: Imperfect Feca Incantation.", _server.Keyed.Asks(me));
        Assert.True(_server.Doors.StateOf(me.Character.Place, things[33367])!.Blocks);

        await _server.Items.GiveAsync(me, Incantation, 2);
        await UseAsync();
        await SettleAsync();
        Assert.Equal(1, me.Belongings!.Count(Incantation));
        Assert.True(_server.Parts.Fights.MayHunt(me, group));
        Assert.Null(_server.Keyed.Asks(me));
        Assert.False(_server.Doors.StateOf(me.Character.Place, things[33367])!.Blocks);
        await UseAsync();                                                  // it is open already
        await SettleAsync();
        Assert.Equal(1, me.Belongings.Count(Incantation));

        Assert.True(_server.Parts.Population.Monsters.Take(group));
        await _server.Parts.Population.Monsters.FreeAsync(group);
        Assert.Same(group, _server.Parts.Population.Monsters.OfBoss(me.Character.Place));
    }
}
