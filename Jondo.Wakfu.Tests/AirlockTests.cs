using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The guards of the three airlocks of the factory: each has one weakness of five, and any other way of getting past him is a fight.</summary>
public sealed class AirlockTests
{
    private const byte WorldChannel = 3;
    private const int Guard = 4046, Slums = 1063, Scenes = 2148;
    private const int Bribe = 1, Charm = 2, Eliminate = 3, SlipPast = 4, Threaten = 5;
    private static readonly NpcContent Content = NpcContent.Load(new WakfuSettings().ContentFolder);

    public static IEnumerable<object[]> Guards => from airlock in Enumerable.Range(1, 3) from weakness in Enumerable.Range(1, 5) select new object[] { airlock, weakness };

    /// <summary>What the client asks of the guard when it offers each way is what decides here as well, so the one that it has for the right one is the one that clears him.</summary>
    [Theory]
    [MemberData(nameof(Guards))]
    public void Only_his_weakness_gets_one_past_a_guard(int airlock, int weakness)
    {
        if (MapTests.Client is not { } folder)
            return;
        double Answer(string name, IReadOnlyList<CriterionValue> given) => name switch
        {
            "getachievementvariable" => given[0].Text == "airlock" ? airlock : given[0].Text == $"airlockguard{airlock}" ? weakness : 0,
            "hasstate" => given.Any(each => each.Text == "target") ? given[0].Number == 4343 + airlock && given[1].Number == weakness ? 1 : 0 : 1,   // both services are paid for
            "getkamascount" => 1_000_000,
            _ => throw new InvalidOperationException(name),
        };
        bool Holds(string when) => when.Length == 0 || Criterion.Holds(when, Answer);

        Npc guard = Assert.Single(Content.Npcs, npc => npc.Kind == Guard && npc.World == Slums && Holds(npc.When));
        Assert.Equal(new Dictionary<int, int> { [4343 + airlock] = weakness }, guard.States);
        Assert.True(new WorldMaps(folder).CanStand(new Place(guard.World, guard.X, guard.Y, guard.Altitude)));

        IReadOnlyDictionary<int, Dialog> dialogs = Dialog.All(folder);
        Deed[] OfTalk(long action) => [.. dialogs[guard.Actions[action]].Replies.Where(reply => Holds(reply.Criterion)).Select(reply => Content.Deeds.GetValueOrDefault(reply.Id)).OfType<Deed>()];
        Deed Said(Deed deed) => Holds(deed.When) ? deed : Said(deed.Instead!);
        bool Clears(Deed deed)
        {
            Assert.Equal(Scenes, Said(deed).Scene[0]);
            Deed after = Said(deed).Then!;
            Assert.True(after.Fight == 0 || after is { Fight: Guard, Won: not null, Lost: not null });
            return after.Fight == 0;
        }

        // Of the sums that are offered for a bribe, one alone is right, and only in its own airlock.
        Assert.Equal(weakness == Bribe ? 1 : 0, OfTalk(786).Count(Clears));
        Assert.Equal([1000, 10000, 100000], OfTalk(786).Select(deed => Said(deed).Pays).Order());
        Assert.Equal(weakness == Threaten, Clears(Assert.Single(OfTalk(787))));
        foreach (var (way, right, wrong) in new[] { (Charm, 775, 774), (Eliminate, 773, 772), (SlipPast, 785, 784) })
        {
            Assert.Equal(weakness == way, guard.Acts.ContainsKey(right));
            Assert.Equal(weakness == way, Clears(Assert.Single(guard.Acts, each => each.Key == right || each.Key == wrong).Value));
        }
    }

    /// <summary>A hint tells of the weakness that the guard has: each of the fifteen is heard for one of them.</summary>
    [Fact]
    public void Each_hint_is_of_one_guard_and_one_weakness()
    {
        Pages[] hints = [.. Content.Pages.Values.Where(pages => pages.Note.Length > 0)];
        Assert.Equal(12, hints.Length);
        foreach (var of in hints.GroupBy(pages => pages.Note))
            Assert.Equal(4, of.Count(pages => pages.Dialogs.SequenceEqual(of.First().Dialogs)));
        Assert.Equal(Enumerable.Range(3589, 15), hints.SelectMany(pages => pages.Dialogs).Distinct().Order());
    }

    /// <summary>The door of a guarded airlock has the guard ask who goes there, and it is his weakness that answers are weighed by: the right one clears him, a wrong one is a fight, and who loses it is put out.</summary>
    [Theory]
    [InlineData(Threaten, 8796, 17605)]
    [InlineData(Bribe, 8808, 17604)]
    public async Task The_guard_speaks_at_the_door_and_throws_out_who_loses(int weakness, int reply, int moment)
    {
        if (MapTests.Client is not { } folder)
            return;
        const int who = 3518;
        const long door = 26783;
        await using var server = new StoryServer(folder);
        (FakeClient client, WakfuConnection me) = await EnterAsync(server, new Place(Slums, -165, -14, 0));
        using (client)
        {
            (me.Quests!.Variables["airlock"], me.Quests.Variables["airlockGuard2"]) = (2, weakness);
            await server.Server.Parts.Residents.LookAsync(me);
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(door).Short(0).ToArray());
            WireReader open = await client.WaitForAsync("DialogOpen");
            Assert.Equal(who, open.Int());
            open.Byte();
            Assert.NotEqual(0, open.Long());
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(who).Int(reply).ToArray());
            Assert.Equal(moment, await MomentAsync(client));
            if (weakness == Threaten)
            {
                await Until(() => me.Quests.Variables["airlockGuard2"] == 9, server);
                return;
            }

            await Until(() => server.Server.Parts.Fights.IsFighting(me), server);
            Assert.Equal(weakness, me.Quests.Variables["airlockGuard2"]);
            await client.WaitForAsync("FightCreationEnd");
            await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
            await client.WaitForAsync("FightReport");
            await client.SayAsync("FightLeft", WorldChannel, []);
            Assert.Equal(17406, await MomentAsync(client));
            await Until(() => me.Character!.Place is { World: Slums, X: -62, Y: 1 }, server);
            Assert.Equal(0, me.Quests.Variables["airlock"]);
        }
    }

    /// <summary>A hint is of the guard as he is, each costs more than the one before, and what was told once stays so.</summary>
    [Fact]
    public async Task Tonguetwist_tells_the_weakness_of_the_guard_and_raises_his_price()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int offers = 3520, hints = 4359, first = 3589, bet = 2962;
        const long talk = 767;
        Npc he = Content.Npcs.First(each => each.Kind == 4044 && each.World == Slums);
        await using var server = new StoryServer(folder);
        (FakeClient client, WakfuConnection me) = await EnterAsync(server, new Place(Slums, he.X + 1, he.Y, he.Altitude));
        using (client)
        {
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".kamas 5000").ToArray());
            long Kamas() => (long)server.Server.Parts.Quests.QuestionsOf(me)!.Answer("getkamascount", []);
            await Until(() => Kamas() >= 5000);
            me.Quests!.Started[bet] = 0;
            long before = Kamas();
            int step = 0;
            foreach (var (reply, costs) in new[] { (8813, 100), (8814, 350), (8815, 700), (8816, 1150), (8816, 1150) })
            {
                await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(server.Server.Parts.Residents.IdOf(he.Kind)).Long(talk).ToArray());
                await client.WaitForAsync("DialogOpen");
                await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(offers).Int(reply).ToArray());
                WireReader told = await client.WaitForAsync("DialogStep");
                Assert.Equal(first + (int)me.Quests!.Variables["airlockGuard1"] - 1, told.Int());
                before -= costs;
                Assert.Equal(before, Kamas());
                Assert.Equal(Math.Min(++step + 1, 4), me.States[hints].Level);
            }

            Assert.All(new[] { 1, 2, 3 }, airlock => Assert.InRange(me.Quests!.Variables[$"airlockGuard{airlock}"], 1, 5));
        }
    }

    private static async Task<(FakeClient, WakfuConnection)> EnterAsync(StoryServer server, Place here)
    {
        const string account = "1", name = "Belnador";
        long id = server.Store.Add(new WakfuCharacter(0, 1, name, 9, [1, 2], here) { IsNew = false, Nation = 32, Experience = Experience.Of(50) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Server.Port, account);
        await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        await client.WaitForAsync("ActorSpawnPhase");
        return (client, server.Server.Parts.Population.Everybody().First(each => each.Character?.Id == id));
    }

    /// <summary>The next moment that is played, of the scenes of the factory.</summary>
    private static async Task<int> MomentAsync(FakeClient client)
    {
        WireReader told = await client.WaitForAsync("SceneMoment");
        told.Bool();
        int moment = told.Int();
        Assert.Equal(Scenes, told.Int());
        return moment;
    }

    /// <summary>Waits for something, and with a server lets its scenes go by, a second at a time.</summary>
    private static async Task Until(Func<bool> holds, StoryServer? passes = null)
    {
        for (int left = 400; left > 0 && !holds(); left--)
        {
            await Task.Delay(25);
            passes?.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.True(holds());
    }
}
