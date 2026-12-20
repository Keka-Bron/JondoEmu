using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

/// <summary>«S'armer contre le destin» (2049): the Third Eye on one side, the Scissors of Destiny on the other.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class ArmsAgainstDestinyTests
{
    const long Character = 8_900_204_901;
    const int Quest = 2049, Step = 2702;
    const long Shore = 54160716, Reef = 183241225, Inn = 192413698, Hideout = 195300356, HideoutArena = 195302661;
    const long Prison = 195301378, SecondRoom = 195301376, Market = 238683394;
    const long Shoja = 163055618, Temple = 163054594;
    const int Rimanda = 3428;
    const int Barrel = 480557, Ball = 516629;
    const int Badmorva = 2017, GullMaewin = 4080, Maewin = 4081, MansotGalaethiel = 4082, Galaethiel = 4083;
    const int Flake = 20214, WitchEye = 20383, Dust = 20224, Tear = 20225, Sand = 20226, ThirdEye = 20222;
    const int Scissors = 20218, CountsSplinter = 20219, VortexsSplinter = 20220, ScissorsOfDestiny = 20223;
    const int DreamReflection = 32079;

    /// <summary>The ghost only comes once her barrel has been pressed again, and for this quest.</summary>
    [Fact]
    public Task The_barrel_calls_Badmorva_out() => With(Shore, "", async (p, log, sent) =>
    {
        Assert.DoesNotContain(Seen(Shore), n => n.NpcId == Badmorva);
        await Press(p, Barrel);
        Assert.Single(Seen(Shore), n => n.NpcId == Badmorva);

        await Talk(p, Badmorva, 40087, 40086, 40085, 40096, 40095, 40094, 40093);
        Assert.True(log.ObjectiveDone(14647));
        await Offers(p, Badmorva, 40975, not: 40098);      // no flake yet
        Add(Flake);
        await Talk(p, Badmorva, 40098, 40097);
        Assert.True(log.ObjectiveDone(14648));
        Assert.Equal((0, 1), (Equipment.HowMany(p.Session, Flake), Equipment.HowMany(p.Session, WitchEye)));
    });

    /// <summary>The two searches are open from the start: the witch's and Valdi's.</summary>
    [Fact]
    public Task Both_branches_are_open_at_once() => With(Shore, "", (p, log, sent) =>
    {
        Assert.Equal(new[] { 14647, 14661 }, Open(log));
        return Task.CompletedTask;
    });

    /// <summary>The goddess is human as soon as the gull has had its raspberry: the same cell, the two never at once.</summary>
    [Fact]
    public Task Maewin_is_human_once_the_gull_has_its_raspberry() => With(Reef, "14647,14648,14649", async (p, log, sent) =>
    {
        const int raspberry = 20231;
        var gull = Assert.Single(Seen(Reef), n => n.NpcId == GullMaewin);
        Assert.DoesNotContain(Seen(Reef), n => n.NpcId is Maewin or Galaethiel);
        Add(raspberry);
        await Talk(p, GullMaewin, 40015, 34911);
        await NpcHandler.CloseAsync(p.Session);
        Assert.Equal(0, Equipment.HowMany(p.Session, raspberry));
        var woman = Assert.Single(Seen(Reef), n => n.NpcId == Maewin);
        Assert.DoesNotContain(Seen(Reef), n => n.NpcId == GullMaewin);
        Assert.Equal(gull.Cell, woman.Cell);
        Assert.Contains(woman.ContextualId, Drawn(sent));
        Assert.Contains(gull.ContextualId, Gone(sent));

        await Talk(p, Maewin, 40102, 40101, 40100, 40099);
        Assert.True(log.ObjectiveDone(14650));
    });

    /// <summary>Pistou's ball is only his once its keepers are beaten, and no monster walks about in their hideout.</summary>
    [Theory]
    [InlineData(4711, 40111)]
    [InlineData(4712, 40112)]
    [InlineData(4713, 40113)]
    public Task The_ball_is_won_from_its_keepers(int keeper, int reply) => With(Hideout, "14647,14648,14649,14650", async (p, log, sent) =>
    {
        Assert.Contains(Seen(Hideout), n => n.NpcId == keeper);
        await Press(p, Ball);
        Assert.Equal(0, Equipment.HowMany(p.Session, 20337));

        var row = NpcFights.For(keeper, Hideout, reply);
        Assert.NotNull(row);
        Assert.Equal(HideoutArena, MapManager.ResolveArenaMapId(Hideout));
        Assert.Equal(new[] { 5453, 5454, 5455 }, row!.Monsters.Select(m => m.Monster).OrderBy(m => m));
        Assert.False(row.Solo);

        p.Session.State.ElementsUsed.Add(-2049010);
        Assert.DoesNotContain(Seen(Hideout), n => n.NpcId is 4711 or 4712 or 4713);
        Assert.Null(NpcFights.For(keeper, Hideout, reply));
        await Press(p, Ball);
        Assert.Equal(1, Equipment.HowMany(p.Session, 20337));
        Assert.False(log.ObjectiveDone(14651));             // it is rolled on the inn's floor for Pistou
        At(p, Inn);
        await Talk(p, 4399, 40110);
        Assert.Contains(40109L, p.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(p.Session, new(40109));
        Assert.True(log.ObjectiveDone(14651));
        Assert.Equal(0, Equipment.HowMany(p.Session, 20337));
    });

    /// <summary>Two bands, one room after the other, with the warder and nobody else; the second closes the objective.</summary>
    [Fact]
    public Task The_mutineers_are_fought_room_by_room() => With(Prison, "14647,14648,14649,14650,14651,14652,14653", (p, log, sent) =>
    {
        var first = NpcFights.For(4715, Prison, 40132);
        Assert.NotNull(first);
        Assert.Equal((true, 5456, 5458), (first!.Solo, first.Monsters[0].Monster, first.Allies.Single().Monster));
        Assert.Null(NpcFights.For(4716, SecondRoom, 40133));
        p.Session.State.ElementsUsed.Add(-2049011);
        Assert.Null(NpcFights.For(4715, Prison, 40132));
        var second = NpcFights.For(4716, SecondRoom, 40133);
        Assert.NotNull(second);
        Assert.Equal((true, 5457, 4), (second!.Solo, second.Monsters[0].Monster, second.Monsters.Count(m => m.Monster == 5459)));
        return Task.CompletedTask;
    });

    /// <summary>The Sandman's price is 600 reflections, all of them, once his three visitors are beaten.</summary>
    [Fact]
    public Task The_sand_costs_six_hundred_reflections() => With(Market,
        "14647,14648,14649,14650,14651,14652,14653,14654,14655,14656,14657", async (p, log, sent) =>
    {
        Assert.Equal(new[] { 5412, 5412, 5412 }, NpcFights.For(4640, Market, 40135)!.Monsters.Select(m => m.Monster));
        log.Restore(Quest, Step, "14647,14648,14649,14650,14651,14652,14653,14654,14655,14656,14657,14658", finished: false);
        Add(DreamReflection, 599);
        await Talk(p, 4640, 40140);
        Assert.DoesNotContain(40139L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        Add(DreamReflection, 6);
        await Talk(p, 4640, 40140, 40139);
        Assert.True(log.ObjectiveDone(14659));
        Assert.Equal((5, 1), (Equipment.HowMany(p.Session, DreamReflection), Equipment.HowMany(p.Session, Sand)));
    });

    /// <summary>The witch's eye turns into the Third Eye with the three ingredients in the bag, and spends them.</summary>
    [Fact]
    public Task The_witch_s_eye_takes_the_three_ingredients() => With(Shore,
        "14647,14648,14649,14650,14651,14652,14653,14654,14655,14656,14657,14658,14659", async (p, log, sent) =>
    {
        Add(WitchEye); Add(Dust); Add(Tear);
        await QuestEngine.OnItemUsedAsync(p.Session, WitchEye);
        Assert.False(log.ObjectiveDone(14660));
        Assert.Equal(1, Equipment.HowMany(p.Session, WitchEye));
        Add(Sand);
        await QuestEngine.OnItemUsedAsync(p.Session, WitchEye);
        Assert.True(log.ObjectiveDone(14660));
        Assert.Equal(1, Equipment.HowMany(p.Session, ThirdEye));
        Assert.All(new[] { WitchEye, Dust, Tear, Sand }, item => Assert.Equal(0, Equipment.HowMany(p.Session, item)));
    });

    /// <summary>One of each skin to be had in each of three places, and none of them twice.</summary>
    [Theory]
    [InlineData(4719, 104071939, 40153, 5460, -2049021)]
    [InlineData(4719, 104072962, 40154, 5460, -2049022)]
    [InlineData(4719, 104072193, 40155, 5460, -2049023)]
    [InlineData(4718, 104071171, 40150, 5461, -2049024)]
    [InlineData(4718, 104072197, 40151, 5461, -2049025)]
    [InlineData(4718, 104202753, 40152, 5461, -2049026)]
    public Task Each_place_gives_one_skin(int npc, long map, int reply, int monster, int mark) => With(map, "14661", (p, log, sent) =>
    {
        Assert.Single(Seen(map), n => n.NpcId == npc);
        var row = NpcFights.For(npc, map, reply);
        Assert.Equal((monster, true, mark), (row!.Monsters.Single().Monster, row.Solo, row.Marks));
        p.Session.State.ElementsUsed.Add(mark);
        Assert.DoesNotContain(Seen(map), n => n.NpcId == npc);
        Assert.Null(NpcFights.For(npc, map, reply));
        return Task.CompletedTask;
    });

    /// <summary>The two splinters are sought side by side; with both, Maha Shoja makes the Scissors of Destiny.</summary>
    [Fact]
    public Task Maha_Shoja_enchants_the_scissors_with_both_splinters() => With(Shoja, "14661,14662,14663,14664", async (p, log, sent) =>
    {
        Add(Scissors);
        await Talk(p, 3046, 40174, 40173, 40172, 40171);
        Assert.True(log.ObjectiveDone(14665));
        Assert.Equal(1, Equipment.HowMany(p.Session, Scissors));       // she only looks at them
        Assert.Equal(new[] { 14647, 14666, 14668 }, Open(log));

        log.Restore(Quest, Step, "14661,14662,14663,14664,14665,14666,14667,14668", finished: false);
        Add(CountsSplinter);
        await Open(p, 3046);
        Assert.DoesNotContain(40183L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        Add(VortexsSplinter);
        await Talk(p, 3046, 40183, 40182, 40181, 40180, 40179, 40178, 40177, 40176);
        Assert.True(log.ObjectiveDone(14669));
        Assert.True(log.ObjectiveDone(14670));
        Assert.All(new[] { Scissors, CountsSplinter, VortexsSplinter }, item => Assert.Equal(0, Equipment.HowMany(p.Session, item)));
        Assert.Equal(1, Equipment.HowMany(p.Session, ScissorsOfDestiny));
    });

    static IEnumerable<Npcs.Spawn> Seen(long map) => Npcs.OnMap(map).Where(n => ItemCriteria.Holds(n.Criterion));

    static IEnumerable<long> Drawn(RecordingCodec sent) =>
        sent.Frames.Select(f => f.Content).OfType<Game.GameRolePlayShowActorsEvent>().SelectMany(e => e.Actors).Select(a => a.ActorId);

    static IEnumerable<long> Gone(RecordingCodec sent) =>
        sent.Frames.Select(f => f.Content).OfType<Game.ContextRemoveElementEvent>().Select(e => e.ElementId);

    /// <summary>The objectives of the quest still to do whose «afterObjectives» are all done.</summary>
    /// <summary>The eye and the scissors shown, the quest is over and the next one is hers to give.</summary>
    [Fact]
    public Task Rimanda_sees_both_and_hands_over_the_next() => With(Temple, "14647,14648,14649,14650,14651,14652,14653,14654,14655,14656,14657,14658,14659,14660," +
        "14661,14662,14663,14664,14665,14666,14667,14668,14669,14670", async (p, log, sent) =>
    {
        Add(ThirdEye);
        await Open(p, Rimanda);
        Assert.DoesNotContain(40193L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        Add(ScissorsOfDestiny);
        await Talk(p, Rimanda, 40193);
        Assert.True(log.Finished(Quest));
        foreach (int dofus in new[] { 737, 694, 739, 7754, 7115, 7114 }) Add(dofus);
        await NpcHandler.ReplyAsync(p.Session, new(40196));
        Assert.True(log.Active(2050));
        Assert.Equal((1, 1), (Equipment.HowMany(p.Session, ThirdEye), Equipment.HowMany(p.Session, ScissorsOfDestiny)));
    });

    static int[] Open(QuestLog log) => Enumerable.Range(14647, 25)
        .Where(o => log.ObjectivePending(o) && QuestEngine.Bindings.Of(o)!.AfterObjectives.All(log.ObjectiveDone)).ToArray();

    static void At(ClientPipe p, long map) => p.Session.State.MapId = map;

    static Task Press(ClientPipe p, int element) =>
        InteractiveActionHandler.UseAsync(p.Session, new Game.InteractiveUseRequest(Interactives.SkillInstanceOf(element), element, null));

    static async Task With(long map, string done, Func<ClientPipe, QuestLog, RecordingCodec, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); TeleportManager.Initialize(); Npcs.Initialize(); NpcFights.Forget();
        Interactives.Initialize(); InteractiveMessages.Load(); InteractiveRegistry.Initialize();
        try
        {
            var codec = new RecordingCodec();
            await using var p = await ClientPipe.OpenAsync(Character, Character, map, codec: codec);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, done, finished: false);
            await play(p, log, codec);
        }
        finally { Clean(); }
    }

    static async Task Open(ClientPipe p, int npc)
    {
        var spawn = Assert.Single(Seen(p.Session.MapId), x => x.NpcId == npc);
        await NpcHandler.InteractAsync(p.Session, new Game.NpcGenericActionRequest(Npcs.Talk, p.Session.MapId, (int)spawn.ContextualId));
    }

    static async Task Offers(ClientPipe p, int npc, int reply, int not)
    {
        await Open(p, npc);
        Assert.Contains((long)reply, p.Session.State.LastNpcReplies);
        Assert.DoesNotContain((long)not, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
    }

    static async Task Talk(ClientPipe p, int npc, params int[] replies)
    {
        await Open(p, npc);
        foreach (int reply in replies)
        {
            Assert.Contains((long)reply, p.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(p.Session, new(reply));
        }
    }

    static void Add(int template, int count = 1)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, count, Equipment.Bag, ""));
        Equipment.Add(SessionContext.Current, uid, template, count, Equipment.Bag, "");
    }

    static void Clean()
    {
        NpcSulks.Forget();
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }

    sealed class RecordingCodec : Game.IGameCodec
    {
        readonly GameCodec _inner = new();
        public List<Game.GameFrame> Frames { get; } = new();
        public byte[] Encode(Game.GameFrame frame) { Frames.Add(frame); return _inner.Encode(frame); }
        public Game.GameFrame Decode(ReadOnlySpan<byte> bytes) => _inner.Decode(bytes);
    }
}
