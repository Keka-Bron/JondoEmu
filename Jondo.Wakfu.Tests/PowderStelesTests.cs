using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The four steles of the dungeons of one room: what each costs, what it makes of the boss, what he leaves for it, and when they have to be paid again.</summary>
public sealed class PowderStelesTests : IAsyncLifetime
{
    private const int Powder = 27093;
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

    private static SteleSets All => SteleSets.Load(new WakfuSettings().ContentFolder);

    /// <summary>Every stone is in its map, the moments are in its scene with those very prizes, its states are the ones the client has the texts of, and its boss or who is with him leaves each prize.</summary>
    [Fact]
    public void They_are_those_of_the_client()
    {
        if (MapTests.Client is not { } folder)
            return;
        var elements = new WorldElements(folder);
        var kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder);
        using var scripts = System.IO.Compression.ZipFile.OpenRead(Path.Combine(folder, "contents", "scripts", "scripts.jar"));
        Assert.Equal(13, All.Steles.Count);
        List<string> wrong = [];
        foreach (SteleSet set in All.Steles)
        {
            void Say(bool right, string what) { if (!right) wrong.Add($"world {set.World}: {what}"); }
            Say(set.Elements.Count == 4 && set.States.Count == 4 && set.Prizes.Count == 4, "not four");
            Say(set.Elements.All(each => elements.Of(set.World).GetValueOrDefault(each) is { Kind: ElementKind.Activable, Parameter: "1444" }), "a stone that is not in the map");
            using var reader = new StreamReader(scripts.GetEntry($"scenario/{set.Scene}.lua")!.Open());
            string scene = reader.ReadToEnd();
            foreach (int moment in new[] { set.Look, set.Use })
            {
                int at = scene.IndexOf($"function event_{set.Scene}_{moment}(", StringComparison.Ordinal);
                Say(at >= 0, $"no moment {moment}");
                string body = scene[at..(scene.IndexOf("\nend", at, StringComparison.Ordinal) is var end and >= 0 ? end : scene.Length)];
                Say(set.Prizes.SelectMany(each => each).All(item => body.Contains($"{item}")), $"moment {moment} has not its prizes");
                Say(moment == set.Look || body[..body.IndexOf(')')].Contains("steleStateId") == set.TellsState, "its use is told something else");
            }

            MonsterArea area = dungeons.AreasOf(set.World)[^1];
            HashSet<int> leaves = [.. area.Monsters.SelectMany(kind => kinds[kind].Drops).Select(drop => drop.Item)];
            Say(set.Prizes.SelectMany(each => each).All(leaves.Contains), $"nobody leaves {string.Join(" ", set.Prizes.SelectMany(each => each).Where(item => !leaves.Contains(item)))}");
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    /// <summary>Agony leaves the four things of the first step with one of them, those of the second too with two; and the Shards of Pandora go by rows.</summary>
    [Fact]
    public void The_more_are_awake_the_more_the_boss_may_leave()
    {
        if (MapTests.Client is not { } folder)
            return;
        var kinds = Monster.All(folder);
        foreach (var (world, boss) in new[] { (1159L, 4651), (1256L, 5046) })
        {
            SteleSet set = All.Steles.Single(each => each.World == world);
            int[] prizes = [.. set.Prizes.SelectMany(each => each).Distinct()];
            int all = kinds[boss].Drops.Count(drop => !prizes.Contains(drop.Item));
            for (int awake = 0; awake <= 4; awake++)
            {
                var left = new AwakeSteles(awake, [], set.Prizes).Of(kinds[boss]).Drops;
                Assert.Equal(all, left.Count(drop => !prizes.Contains(drop.Item)));
                Assert.Equal(set.Prizes.Take(awake).SelectMany(each => each).Order(), left.Where(drop => prizes.Contains(drop.Item)).Select(drop => drop.Item).Order());
            }
        }
    }

    [Fact]
    public async Task One_wakes_for_Powder_and_sleeps_when_the_fight_is_lost()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long tower = 1159;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(546, -49, 18, -1)) { IsNew = false, Experience = Experience.Of(40) })!.Id;
        (FakeClient arrived, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using FakeClient client = arrived;
        await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
        await client.SayAsync("VicinityChatRequest", 3, new WireWriter().Text($".goto {tower} 7 8").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
        WakfuConnection me = null!;
        MonsterGroups monsters = _server.Parts.Population.Monsters!;
        for (int left = 400; left > 0 && ((me = _server.Parts.Population.Everybody().SingleOrDefault()!)?.Character?.Place is not { World: tower, Copy: not 0 } place || monsters.OfBoss(place) is null); left--)
            await Task.Delay(25);
        MonsterGroup group = monsters.OfBoss(me.Character!.Place)!;
        SteleSet set = All.Steles.Single(each => each.World == tower);
        var things = new WorldElements(folder).Of(tower);
        var ways = Activable.All(folder)[1444].Actions;
        PowderSteles steles = _server.Steles;
        int Left() => me.Belongings!.Count(Powder);
        Task UseAsync(int which, int way = 1) => steles.UseAsync(me, things[set.Elements[which]], ways[way].Id);
        async Task<long[]> MomentAsync(int moment)
        {
            while (true)
            {
                WireReader body = await client.WaitForAsync("SceneMoment");
                body.Bool();
                if ((body.Int(), body.Int()) == (moment, set.Scene))
                    return [.. Enumerable.Range(0, body.Byte()).Select(_ => body.Long())];
            }
        }

        await _server.Items.GiveAsync(me, Powder, 35);
        me.Run = new DungeonRun(monsters.Dungeons!.Of(tower)!, 1, true);
        await UseAsync(1);                                                 // from the second stasis on
        Assert.Equal((35, 0), (Left(), steles.For(group)!.Awake));
        me.Run = me.Run with { Level = 2 };
        await UseAsync(1);
        Assert.Equal(new[] { 1L }, await MomentAsync(set.Use));
        await UseAsync(1);                                                 // once is all
        await UseAsync(3);
        Assert.Equal(new[] { 2L }, await MomentAsync(set.Use));
        Assert.Equal(15, Left());
        Assert.Equal([4025, 4026, 6549, 6551], steles.For(group)!.States);
        var looks = new ElementLooks(folder);
        Assert.All(Enumerable.Range(0, 4), which => Assert.True(looks.HasItsOwn(things[set.Elements[which]], (short)(2 + which))));
        Assert.Equal((3, false), (steles.StateOf(me.Character.Place, things[set.Elements[1]])!.State, steles.StateOf(me.Character.Place, things[set.Elements[1]])!.Usable));
        Assert.True(steles.StateOf(me.Character.Place, things[set.Elements[0]])!.Usable);
        await UseAsync(0, way: 0);                                         // to look costs nothing
        Assert.Equal(new[] { 2L, 6548L }, await MomentAsync(set.Look));

        // The boss is in those states, and each of those that count gives the players twenty of each.
        group.Steles = steles.For(group);
        var challengers = Challengers.From(folder);
        MonsterArea area = group.Area;
        var fight = new Fight(1, monsters.Dungeons.FieldOf(area)!, [new Challenger(1, ActorKind.Player, 8, 36, area.Placement!.Start) { Health = 5_000 }], challengers.Of(group), new HandClock(), _ => Task.CompletedTask, placement: area.Placement)
            { Against = group, Being = challengers.BeingIn, Lots = new Random(1) };
        foreach (Fighter member in fight.Fighters.ToArray())
            foreach (var passive in member.Who.Passives)
                new SpellRun(fight, passive).Stand(member);
        Fighter player = fight.Fighters[0], agony = fight.Fighters.Single(each => each.Who.Breed == 4651);
        int before = player.Stat(FighterStat.Prospecting), wise = player.Stat(FighterStat.Wisdom);
        fight.Broadcast(FightEvent.FightStart);
        Assert.All(new[] { 4025, 4026, 6549, 6551 }, state => Assert.NotNull(agony.InState(state)));
        Assert.Equal((before + 40, wise + 40), (player.Stat(FighterStat.Prospecting), player.Stat(FighterStat.Wisdom)));

        // Lost: they have to be paid again.
        Assert.True(monsters.Take(group));
        await monsters.FreeAsync(group);
        Assert.Equal(0, steles.For(group)!.Awake);
        await UseAsync(1);
        Assert.Equal((5, 1), (Left(), steles.For(group)!.Awake));
        await UseAsync(0);                                                 // there is not enough
        Assert.Equal((5, 1), (Left(), steles.For(group)!.Awake));
        await steles.StasisChangedAsync(me.Character.Place);
        Assert.Equal(0, steles.For(group)!.Awake);

        // Won: there is nothing else to wake them for.
        await _server.Items.GiveAsync(me, Powder, 20);
        Assert.True(monsters.Take(group));
        await monsters.BeatenAsync(group);
        await UseAsync(2);
        Assert.Equal(25, Left());
    }
}
