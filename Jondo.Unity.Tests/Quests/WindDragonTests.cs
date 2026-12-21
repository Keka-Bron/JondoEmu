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

/// <summary>«Le dragon des vents» (1788): Yova's scales, the guardian of the winds and the bottled storm.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class WindDragonTests
{
    const long Character = 8_900_178_802;
    const int Quest = 1788, Step = 2425;
    const long Peak = 133170178, Summit = 171182086, Promontory = 171181062, Dinghy = 154272257, Storms = 171183620;
    const long Camp = 165154317, Chief = 165153296, Grave = 165152259, Crate = 165152771, Spearhead = 165152774, Treechnid = 147981059;
    const int Ticket = 30328, Scale = 18281, MistyKey = 18283, CloudyKey = 18284, Cage = 18285, Leaf = 18286, Point = 18287, Potato = 18288,
        Branch = 18289, Conductor = 18290, Storm = 18291, Blood = 18264;
    const string ToThePeak = "11593,11594,11595,11596";
    const string ToTheGuardian = ToThePeak + ",11597,11598,11599";
    const string ToAerafal = ToTheGuardian + ",11600,11601,11602,11603,11604";
    const string ToTheFair = ToAerafal + ",11605,11606";
    const string ToTheStorm = ToTheFair + ",11607,11608,11609,11610,11611,11612,11613,11614,11615,11616";

    [Fact]
    public Task Yova_wants_a_ticket_and_the_three_scales() => With(139992583, "", async (p, log) =>
    {
        await Open(p, 393);
        Assert.DoesNotContain(25557L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);

        // Wherever they lie, they can be found in any order, and one each.
        foreach (var (map, crate) in new[] { (28049920L, 509474), (163053568L, 509472), (168166912L, 509473) })
        {
            At(p, map);
            await QuestEngine.OnInteractiveUsedAsync(p.Session, map, crate);
            await QuestEngine.OnInteractiveUsedAsync(p.Session, map, crate);
        }
        Assert.All(new[] { 11593, 11594, 11595 }, o => Assert.True(log.ObjectiveDone(o)));
        Assert.Equal(3, Equipment.HowMany(p.Session, Scale));
    });

    [Fact]
    public Task The_guardian_of_the_winds_gives_way_for_two_keys() => With(Summit, ToTheGuardian, async (p, log) =>
    {
        Assert.Contains(Seen(Peak), n => n.NpcId == 3480);
        At(p, 153880835);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, 153880835, 509478);
        At(p, 221249538);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, 221249538, 524309);
        Assert.Equal((1, 1), (Equipment.HowMany(p.Session, MistyKey), Equipment.HowMany(p.Session, CloudyKey)));
        Assert.False(log.ObjectiveDone(11600));                // handed over, not only found

        Assert.Null(NpcFights.For(3481, Summit, 31218));
        log.Restore(Quest, Step, ToTheGuardian + ",11600,11601", finished: false);
        var fight = NpcFights.For(3481, Summit, 31218);
        Assert.NotNull(fight);
        Assert.Equal((4648, true), (fight!.Monsters.Single().Monster, fight.Solo));
    });

    [Fact]
    public Task Nobody_climbs_to_Aerafal_before_the_guardian_is_beaten() => With(Summit, ToTheGuardian + ",11600,11601", async (p, log) =>
    {
        await Open(p, 3481);
        Assert.DoesNotContain(30916L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        log.Restore(Quest, Step, ToTheGuardian + ",11600,11601,11602", finished: false);
        await Talk(p, 3481, 30916);
        Assert.Equal(Promontory, p.Session.MapId);
        await QuestEngine.OnMapEnteredAsync(p.Session, Promontory, 416);
        Assert.True(log.ObjectiveDone(11603));
        await Talk(p, 3482, 30954, 30953, 30957, 30956, 30955);
        Assert.True(log.ObjectiveDone(11604));
    });

    [Fact]
    public Task Mama_Ayuto_and_Violette_explain_how_to_catch_a_storm() => With(14551301, ToAerafal, async (p, log) =>
    {
        await Talk(p, 389, 30964, 30963, 30962, 30961);
        Assert.True(log.ObjectiveDone(11605));
        Assert.Equal((Dinghy, 190), (p.Session.MapId, p.Session.State.CellId));
        await Talk(p, 3483, 30972, 30971, 30970, 30969);
        Assert.True(log.ObjectiveDone(11606));
        await NpcHandler.CloseAsync(p.Session);
        await Open(p, 3483);
        Assert.Empty(p.Session.State.LastNpcReplies);          // nothing of what she asked for yet
    });

    [Fact]
    public Task Nobir_has_a_bwork_headache_that_a_leaf_cures() => With(Camp, ToTheFair + ",11607", async (p, log) =>
    {
        await Open(p, 3400);
        Assert.DoesNotContain(31000L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        await Talk(p, 2956, 30985, 30984);
        Assert.True(log.ObjectiveDone(11608));
        await Talk(p, 3400, 31000, 30999, 30998);
        Assert.True(log.ObjectiveDone(11609));
        At(p, Chief);
        await Talk(p, 3369, 31003, 31002, 31001);
        Assert.True(log.ObjectiveDone(11610));
        At(p, 165154826);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, 165154826, 509480);
        Assert.Equal(1, Equipment.HowMany(p.Session, Leaf));
        At(p, Camp);
        await Talk(p, 2956, 30997, 30996, 30995, 30994, 30993, 30992);
        Assert.True(log.ObjectiveDone(11612));
        Assert.Equal((0, 1), (Equipment.HowMany(p.Session, Leaf), Equipment.HowMany(p.Session, Cage)));
    });

    /// <summary>500 kamas for a spearhead she sells once; who has not got them only hears the price.</summary>
    [Theory]
    [InlineData(499, 31008, 0)]
    [InlineData(500, 31007, 1)]
    public Task Jennifer_sells_one_antique_spearhead(long kamas, int reply, int points) => With(Spearhead, ToTheFair + ",11607", async (p, log) =>
    {
        p.Session.State.Kamas = kamas;
        await Talk(p, 3626, 31010, 31009);
        Assert.Equal(new[] { (long)reply }, p.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(p.Session, new(reply));
        Assert.Equal(points, Equipment.HowMany(p.Session, Point));
        Assert.Equal(points == 0 ? 499 : 0, p.Session.State.Kamas);
        await NpcHandler.CloseAsync(p.Session);
        await Talk(p, 3626, 31010);
        Assert.Equal(points == 0, p.Session.State.LastNpcReplies.Contains(31009L));
    });

    [Fact]
    public Task The_potato_is_taken_while_a_wabbit_stands_in_for_Albert() => With(Crate, ToTheFair + ",11607", async (p, log) =>
    {
        await Talk(p, 3485, 31006, 31005, 31004);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, Crate, 509481);
        Assert.Equal(0, Equipment.HowMany(p.Session, Potato));
        Assert.DoesNotContain(Seen(Crate), n => n.NpcId == 3484);

        At(p, Grave);
        Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session, Grave, 509482));
        p.Session.State.ElementsUsed.Add(509482);
        Assert.Equal(new[] { 3484 }, Seen(Crate).Select(n => n.NpcId).Where(n => n is 3484 or 3485));
        At(p, Crate);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, Crate, 509481);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, Crate, 509481);
        Assert.Equal(1, Equipment.HowMany(p.Session, Potato));
        Assert.Equal(new[] { 3485 }, Seen(Crate).Select(n => n.NpcId).Where(n => n is 3484 or 3485));
    });

    [Fact]
    public Task The_Treechnid_stands_there_until_his_branch_is_taken() => With(Treechnid, ToTheFair + ",11607", (p, log) =>
    {
        Assert.Contains(Seen(Treechnid), n => n.NpcId == 3644);
        Assert.Equal(4649, NpcFights.For(3644, Treechnid, 31175)!.Monsters.Single().Monster);
        Add(Branch, 1);
        Assert.DoesNotContain(Seen(Treechnid), n => n.NpcId == 3644);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Violette_builds_the_conductor_but_wants_to_see_the_cage() => With(Dinghy, ToTheFair + ",11607", async (p, log) =>
    {
        foreach (int part in new[] { Point, Potato, Branch }) Add(part, 1);
        await Talk(p, 3483, 30974, 30973);
        Assert.Equal(1, Equipment.HowMany(p.Session, Conductor));
        Assert.All(new[] { Point, Potato, Branch }, part => Assert.Equal(0, Equipment.HowMany(p.Session, part)));
        Assert.Equal(new[] { 30977L }, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);

        log.Restore(Quest, Step, ToTheStorm[..^6], finished: false);
        Add(Cage, 1);
        await Talk(p, 3483, 30979, 30978);
        Assert.Equal(Storms, p.Session.MapId);
        Assert.True(log.ObjectiveDone(11616));
    });

    [Fact]
    public Task The_storm_is_only_faced_with_the_conductor_in_hand() => With(Storms, ToTheStorm, async (p, log) =>
    {
        Add(Conductor, 1); Add(Cage, 1);
        await Open(p, 3483);
        Assert.DoesNotContain(30965L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        Empty(Conductor); Add(Conductor, 1, 1);
        await Open(p, 3483);
        Assert.Contains(30965L, p.Session.State.LastNpcReplies);
        Assert.Equal(4708, NpcFights.For(3483, Storms, 30965)!.Monsters.Single().Monster);
    });

    [Fact]
    public Task Aerafal_gives_his_blood_for_the_storm() => With(Promontory, ToTheStorm + ",11617", async (p, log) =>
    {
        await Open(p, 3482);
        Assert.Empty(p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        Add(Storm, 1);
        await Talk(p, 3482, 30960, 30959, 30958);
        Assert.True(log.Run(Quest)!.Finished);
        Assert.Equal((0, 1), (Equipment.HowMany(p.Session, Storm), Equipment.HowMany(p.Session, Blood)));
    });

    /// <summary>Jennifer names her hair and her eyes; the rest is her breed's, not grey.</summary>
    [Fact]
    public void A_look_takes_from_its_breed_the_colours_it_does_not_name()
    {
        var jennifer = Npcs.Variantes("{1|1438,2233|2=2039583,6=#B4A76F|52}").Single();
        Assert.Equal(new[] { 0x1ED9F6AL, 0x21F1F1F, 0x34A3623, 0x41C5150, 0x5B4A76F, 0x6B4A76F }, jennifer.Colors);
        Assert.Equal(6, Npcs.Variantes("{1|1405,2209||53}").Single().Colors.Length);
        Assert.Empty(Npcs.Variantes("{3744|||130}").Single().Colors);
        Assert.Equal(new[] { 0x24C1B1DL }, Npcs.Variantes("{702||2=#4C1B1D}").Single().Colors);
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
