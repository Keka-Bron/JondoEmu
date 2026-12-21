using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

/// <summary>«Le dragon des eaux» (1787): the guardian's comb, Saharach's dowser and the water that does not exist.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class WaterDragonTests
{
    const long Character = 8_900_178_702;
    const int Quest = 1787, Step = 2424;
    const long Platform = 154272257, Island = 154272513, Hall = 154142465, Cave = 154143489, Trithons = 168822788;
    const long Port = 173277701, Dowser = 173279744, MotherCactus = 173540356, Well = 173539840;
    const int Comb = 18271, Song = 13846, Pearl = 13847, Wand = 18375, Blessed = 18279, Water = 18280, Blood = 18263;
    const string ToTheSeekers = "11573,11574,11575,11576,11577,11578,11579";
    const string ToTheDowser = ToTheSeekers + ",11580,11581,11582,11583,11584";
    const string ToTheWell = ToTheDowser + ",11585,11586,11587,11588,11943,11589";
    static readonly int[] Roses = { 18274, 18387, 18388, 18389, 18390 };

    /// <summary>The whole way with every fight but the guardian's counted as won.</summary>
    [Fact]
    public Task The_mermaids_comb_opens_the_sanctuary_without_a_fight() => With(Platform, "", async (p, log) =>
    {
        await Talk(p, 383, 25909, 25908);
        Assert.True(log.ObjectiveDone(11573));
        Assert.Equal(Island, p.Session.MapId);

        // The pearl has no effect in the client's data; swallowed, it gives the mermaid's song.
        At(p, Trithons);
        await Open(p, 3463);
        Assert.Equal(new[] { 30843L }, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        Add(Pearl, 1);
        await ItemUseHandler.UseAsync(p.Session, new(checked((int)Equipment.All(p.Session).Single(i => i.Template == Pearl).Uid)));
        Assert.Equal(0, Equipment.HowMany(p.Session, Pearl));
        Assert.True(ItemCriteria.Holds("POE" + Song));
        await Talk(p, 3463, 30845, 30844);
        Assert.Equal(1, Equipment.HowMany(p.Session, Comb));

        log.Restore(Quest, Step, "11573,11574", finished: false);
        At(p, Hall);
        await Talk(p, 3011, 30840, 30841);
        Assert.True(log.ObjectiveDone(11575));
        Assert.Equal(0, Equipment.HowMany(p.Session, Comb));
        Assert.DoesNotContain(Seen(Hall), n => n.NpcId == 3011);
    });

    [Fact]
    public Task The_guardian_without_a_comb_is_fought_or_left() => With(Hall, "11573,11574", async (p, log) =>
    {
        await Open(p, 3011);
        Assert.Equal(new[] { 30839L, 30840L, 30842L }, p.Session.State.LastNpcReplies);
        var fight = NpcFights.For(3011, Hall, 30839);
        Assert.NotNull(fight);
        Assert.Equal((4131, 1), (fight!.Monsters.Single().Monster, fight.Monsters.Single().Grade));
        await NpcHandler.ReplyAsync(p.Session, new(30840));
        Assert.Empty(p.Session.State.LastNpcReplies);
    });

    [Fact]
    public Task Aguabrial_asks_for_the_impossible_and_Girle_knows_where() => With(Cave, "11573,11574,11575", async (p, log) =>
    {
        log.Restore(1653, 0, "", finished: true);
        await Talk(p, 2953, 30850, 30849, 30848, 30847, 30846);
        Assert.True(log.ObjectiveDone(11576));
        await NpcHandler.CloseAsync(p.Session);
        At(p, Island);
        await Talk(p, 383, 25911, 30838, 30837, 30836);
        Assert.True(log.ObjectiveDone(11577));
        Assert.Equal(Platform, p.Session.MapId);
        At(p, Port);
        log.Restore(Quest, Step, "11573,11574,11575,11576,11577,11578", finished: false);
        await Talk(p, 3464, 30857, 30856, 30855);
        Assert.True(log.ObjectiveDone(11579));
    });

    /// <summary>In any order, and each has his way of turning the question down.</summary>
    [Fact]
    public Task Three_water_seekers_point_to_the_dowser() => With(173279234, ToTheSeekers, async (p, log) =>
    {
        // With his own quest in hand he still hears this one first.
        log.Restore(1810, 0, "", finished: false);
        await Talk(p, 3548, 30865, 30864, 30863);
        Assert.True(log.ObjectiveDone(11582));
        await NpcHandler.CloseAsync(p.Session);
        At(p, 173278723);
        await Talk(p, 3608, 30882, 30881, 30880);
        Assert.True(log.ObjectiveDone(11581));
        await NpcHandler.CloseAsync(p.Session);
        At(p, 173278212);
        await Talk(p, 3606, 30877, 30876, 30875);
        Assert.True(log.ObjectiveDone(11580));
    });

    [Fact]
    public Task The_old_cacterres_leave_once_squeezed_and_the_ribs_come_in_turn() => With(173540352, ToTheDowser + ",11585", (p, log) =>
    {
        Assert.Equal(new[] { 3478, 3479 }, Seen(173540352).Select(n => n.NpcId).Where(n => n is 3478 or 3479).OrderBy(n => n));
        foreach (int reply in new[] { 30904, 30905 })
            Assert.Equal(new[] { 4645, 4646 }, NpcFights.For(3478, 173540352, reply)!.Monsters.Select(m => m.Monster).OrderBy(m => m));
        Add(18275, 1); Add(18276, 1);
        Assert.DoesNotContain(Seen(173540352), n => n.NpcId is 3478 or 3479);
        Assert.Contains(Seen(173539841), n => n.NpcId == 3476);
        Assert.Contains(Seen(173540353), n => n.NpcId == 3477);

        Assert.Contains(Seen(173281025), n => n.NpcId == 3475);
        Assert.DoesNotContain(Seen(173280001), n => n.NpcId == 3475);
        Add(18272, 1);
        Assert.DoesNotContain(Seen(173281025), n => n.NpcId == 3475);
        Assert.Contains(Seen(173280001), n => n.NpcId == 3475);
        Add(18272, 1);
        Assert.DoesNotContain(Seen(173280001), n => n.NpcId == 3475);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Five_thorny_plants_give_a_rose_each_and_only_one() => With(173277186, ToTheDowser + ",11585", async (p, log) =>
    {
        var plants = new[] { (173277186L, 509463), (173277698L, 509464), (173278210L, 509465), (173278722L, 509466), (173279234L, 509467) };
        foreach (var (map, plant) in plants)
        {
            At(p, map);
            await QuestEngine.OnInteractiveUsedAsync(p.Session, map, plant);
            await QuestEngine.OnInteractiveUsedAsync(p.Session, map, plant);
        }
        Assert.All(Roses, rose => Assert.Equal(1, Equipment.HowMany(p.Session, rose)));
        Assert.False(log.ObjectiveDone(11588));                // handed over, not only gathered
    });

    [Fact]
    public Task The_dowser_takes_everything_together_and_keeps_his_word() => With(Dowser, ToTheDowser, async (p, log) =>
    {
        await Talk(p, 3465, 30890, 30889, 30888, 30887, 30886, 30885);
        Assert.True(log.ObjectiveDone(11585));
        await NpcHandler.CloseAsync(p.Session);

        Add(18273, 4); Add(18272, 2);
        foreach (int rose in Roses.Skip(1)) Add(rose, 1);
        await Talk(p, 3465, 30891);
        Assert.Equal(new[] { 30895L }, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);

        Add(Roses[0], 1);
        await Talk(p, 3465, 30891, 30892);
        Assert.All(new[] { 11586, 11587, 11588 }, o => Assert.True(log.ObjectiveDone(o)));
        Assert.All(Roses.Concat(new[] { 18272, 18273 }), i => Assert.Equal(0, Equipment.HowMany(p.Session, i)));
        Assert.Equal(0, Equipment.HowMany(p.Session, Wand));
        await NpcHandler.CloseAsync(p.Session);

        // Left before the last word: the wand is still his to give.
        await Talk(p, 3465, 30898, 30897, 30896);
        Assert.True(log.ObjectiveDone(11943));
        Assert.Equal(1, Equipment.HowMany(p.Session, Wand));
    });

    [Fact]
    public Task The_wand_is_blessed_and_the_well_found_with_it_in_hand() => With(MotherCactus, ToTheDowser + ",11585,11586,11587,11588,11943", async (p, log) =>
    {
        Add(Wand, 1);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, MotherCactus, 509470);
        Assert.False(log.ObjectiveDone(11589));
        Empty(Wand); Add(Wand, 1, 1);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, MotherCactus, 509470);
        Assert.True(log.ObjectiveDone(11589));
        Assert.Equal((0, 1), (Equipment.HowMany(p.Session, Wand), Equipment.HowMany(p.Session, Blessed)));

        At(p, Well);
        await Open(p, 3609);
        Assert.Empty(p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        Empty(Blessed); Add(Blessed, 1, 1);
        await Open(p, 3609);
        Assert.Equal(new[] { 30908L }, p.Session.State.LastNpcReplies);
        Assert.Equal(4647, NpcFights.For(3609, Well, 30908)!.Monsters.Single().Monster);
    });

    [Fact]
    public Task Aguabrial_gives_his_blood_for_it() => With(Cave, ToTheWell + ",11590,11591", async (p, log) =>
    {
        await Open(p, 2953);
        Assert.Empty(p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        Add(Water, 1);
        await Talk(p, 2953, 30853, 30852, 30851);
        Assert.True(log.Run(Quest)!.Finished);
        Assert.Equal((0, 1), (Equipment.HowMany(p.Session, Water), Equipment.HowMany(p.Session, Blood)));
    });

    [Fact]
    public void A_gain_that_gives_nothing_or_itself_is_not_read()
    {
        var rows = ItemGains.Parse("""{ "gains": [ { "item": 13847, "gives": 13846 }, { "item": 5 }, { "item": 6, "gives": 6 }, { "item": 7, "gives": 8, "count": 3 } ] }""");
        Assert.Equal(new[] { (7, 8, 3), (13847, 13846, 1) }, rows.Select(r => (r.Key, r.Value.Template, r.Value.Quantity)).OrderBy(r => r.Key));
    }

    static System.Collections.Generic.IEnumerable<Npcs.Spawn> Seen(long map) => Npcs.OnMap(map).Where(n => ItemCriteria.Holds(n.Criterion));

    static void At(ClientPipe p, long map) => p.Session.State.MapId = map;

    static async Task With(long map, string done, Func<ClientPipe, QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); TeleportManager.Initialize(); Npcs.Initialize(); NpcFights.Forget();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(1785, 2422, "", finished: true);
            log.Restore(Quest, Step, done, finished: false);
            await play(p, log);
        }
        finally { Clean(); }
    }

    static async Task Open(ClientPipe p, int npc)
    {
        var spawn = Assert.Single(Seen(p.Session.MapId), x => x.NpcId == npc);
        await NpcHandler.InteractAsync(p.Session, new Game.NpcGenericActionRequest(Npcs.Talk, p.Session.MapId, (int)spawn.ContextualId));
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

    static void Add(int template, int quantity, int position = Equipment.Bag)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, quantity, position, ""));
        Equipment.Add(SessionContext.Current, uid, template, quantity, position, "");
    }

    static void Empty(int template)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterItems WHERE CharacterId=$c AND Gid=$t;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.Parameters.AddWithValue("$t", template); cmd.ExecuteNonQuery();
        Equipment.LoadFrom(SessionContext.Current);
    }

    static void Clean()
    {
        NpcSulks.Forget();
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
