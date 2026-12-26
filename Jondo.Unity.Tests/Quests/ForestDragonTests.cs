using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

/// <summary>«Le dragon des forêts» (1791): Terrakourial's dream, the three keys of the polter and the three trees to plant.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class ForestDragonTests
{
    const long Character = 8_900_179_102;
    const int Quest = 1791, Step = 2428;
    const long Lake = 160513, Lilies = 171181058, Flowers = 171182082, Clearing = 171181313, Lair = 171182084;
    const long Rosal = 171180032, Desert = 173540867, Frigost = 60035076, Barren = 172753921;
    const int Follower = 18301, Earthy = 18306, Muddy = 18307, Lush = 18308, Root = 18309, Fertiliser = 18310, Blood = 18266;
    const string ToTheSkull = "11640,11641";
    const string ToTheDream = ToTheSkull + ",11642";
    const string ToOtomai = ToTheDream + ",11643,11644,11645,11646";
    const string ToTheKeys = ToOtomai + ",11647,11648";
    const string ToTheQuestions = ToTheKeys + ",11649,11650";
    const string ToTheRoots = ToTheQuestions + ",11651,11652,11653";
    const string ToRosal = ToTheRoots + ",11654";
    const string ToThePlanting = ToRosal + ",11655";
    const string Planted = ToThePlanting + ",11656,11657,11658,11659,11660,11661";

    /// <summary>Toungousa only waits by the skull once she has been escorted there, and stays afterwards.</summary>
    [Fact]
    public Task Toungousa_is_escorted_to_the_skull_and_opens_the_dream() => With(Lake, ToTheSkull, async (p, log) =>
    {
        Assert.DoesNotContain(Seen(Lake), n => n.NpcId == 2218);
        await QuestEngine.OnMapEnteredAsync(p.Session, Lake, 271);
        Assert.False(log.ObjectiveDone(11642));                // she is not following

        Add(Follower);
        await QuestEngine.OnMapEnteredAsync(p.Session, Lake, 271);
        Assert.True(log.ObjectiveDone(11642));
        Assert.Equal(0, Equipment.HowMany(p.Session, Follower));

        await Talk(p, 2218, 31271, 31270, 31269, 31268, 31267);
        Assert.Equal((Lilies, 357), (p.Session.MapId, p.Session.State.CellId));
        Assert.True(log.ObjectiveDone(11643));
    });

    /// <summary>The four flowers answer in one order only, and their perfumes open the tree, which keeps them.</summary>
    [Fact]
    public Task The_tree_opens_to_the_four_perfumes_smelt_in_order() => With(Flowers, ToTheDream + ",11643,11644", async (p, log) =>
    {
        int[] flowers = { 509488, 509489, 509490, 509491 }, perfumes = { 18302, 18303, 18304, 18305 };
        foreach (int early in flowers.Skip(1)) await Press(p, early);
        await Press(p, 509429);
        Assert.All(perfumes, i => Assert.Equal(0, Equipment.HowMany(p.Session, i)));
        Assert.Equal(Flowers, p.Session.MapId);

        for (int k = 0; k < flowers.Length; k++)
        {
            await Press(p, flowers[k]);
            await Press(p, flowers[k]);
            Assert.Equal(1, Equipment.HowMany(p.Session, perfumes[k]));
        }
        await Press(p, 509429);
        Assert.Equal(Clearing, p.Session.MapId);
        Assert.All(perfumes, i => Assert.Equal(0, Equipment.HowMany(p.Session, i)));
    });

    /// <summary>The polter wants the earthy key first, then the other two together, whichever is found first.</summary>
    [Fact]
    public Task The_polter_takes_the_three_keys() => With(Clearing, ToOtomai, async (p, log) =>
    {
        await Offers(p, 3498, 31280, not: new[] { 31282, 31283, 31310, 31311 });
        log.Restore(Quest, Step, ToOtomai + ",11647", finished: false);
        Add(Earthy);
        await Offers(p, 3498, 31282, not: new[] { 31283 });
        await Talk(p, 3498, 31282);
        Assert.True(log.ObjectiveDone(11648));
        Assert.Equal(0, Equipment.HowMany(p.Session, Earthy));

        foreach (var (map, element, key) in new[] { (156500481L, 509487, Lush), (161543L, 509486, Muddy) })
        {
            At(p, map);
            await QuestEngine.OnInteractiveUsedAsync(p.Session, map, element);
            await QuestEngine.OnInteractiveUsedAsync(p.Session, map, element);
            Assert.Equal(1, Equipment.HowMany(p.Session, key));
            if (key == Lush) { At(p, Clearing); await Offers(p, 3498, 31280, not: new[] { 31283 }); }
        }
        Assert.False(log.ObjectiveDone(11649) || log.ObjectiveDone(11650));   // handed over, not only found
        At(p, Clearing);
        await Talk(p, 3498, 31283);
        Assert.True(log.ObjectiveDone(11649) && log.ObjectiveDone(11650));
        Assert.Equal((0, 0), (Equipment.HowMany(p.Session, Muddy), Equipment.HowMany(p.Session, Lush)));
    });

    /// <summary>A wrong answer closes the talk and the polter asks again; the way stays open once he has led on.</summary>
    [Fact]
    public Task The_polter_asks_again_after_a_wrong_answer() => With(Clearing, ToTheQuestions, async (p, log) =>
    {
        await Offers(p, 3498, 31310, not: new[] { 31283, 31311 });
        await Offers(p, 3498, 31310);
        Assert.False(log.ObjectiveDone(11651));
        log.Restore(Quest, Step, ToTheQuestions + ",11651,11652", finished: false);
        await Talk(p, 3498, 31311, 47464);
        Assert.Equal((Lair, 354), (p.Session.MapId, p.Session.State.CellId));
        await Talk(p, 3498, 31273);
        Assert.Equal(Clearing, p.Session.MapId);
    });

    [Fact]
    public Task The_roots_and_the_fertiliser_come_from_the_polter_and_from_Rosal() => With(Lair, ToTheRoots, async (p, log) =>
    {
        await Talk(p, 3498, 31275, 31274);
        Assert.True(log.ObjectiveDone(11654));
        Assert.Equal(3, Equipment.HowMany(p.Session, Root));
        Assert.Equal(Clearing, p.Session.MapId);

        At(p, Rosal);
        await Talk(p, 3456, 31209, 31208);
        Assert.True(log.ObjectiveDone(11655));
        Assert.Equal(1, Equipment.HowMany(p.Session, Fertiliser));
    });

    /// <summary>Each tree takes a root and the fertiliser, and is there to be defended until its spirit is beaten.</summary>
    [Theory]
    [InlineData(Desert, 509492, 11656, 4658)]
    [InlineData(Frigost, 509493, 11658, 4659)]
    [InlineData(Barren, 511032, 11660, 4660)]
    public Task A_planted_tree_has_to_be_defended(long map, int element, int plant, int spirit) => With(map, ToThePlanting, async (p, log) =>
    {
        Add(Root);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, map, element);
        Assert.False(log.ObjectiveDone(plant));                // no fertiliser
        Assert.DoesNotContain(Seen(map), n => n.NpcId == 3500);

        Add(Fertiliser);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, map, element);
        Assert.True(log.ObjectiveDone(plant));
        Assert.Equal((0, 1), (Equipment.HowMany(p.Session, Root), Equipment.HowMany(p.Session, Fertiliser)));

        await Offers(p, 3500, 31320);
        var row = NpcFights.For(3500, map, 31320);
        Assert.NotNull(row);
        Assert.Equal((spirit, false), (row!.Monsters.Single().Monster, row.Solo));

        var fight = new FightInstance(9_179_101, map);
        fight.AddPlayer(new Fighter { Id = Character, TeamId = 0, MaxHP = 500, CurrentHP = 500 });
        fight.AddMonster(new Fighter { Id = -1, TeamId = 1, IsMonster = true, MonsterId = spirit, MaxHP = 1, CurrentHP = 0 });
        await QuestWatcher.FightEndedAsync(p.Session, fight, won: true);
        Assert.True(log.ObjectiveDone(plant + 1));
        Assert.DoesNotContain(Seen(map), n => n.NpcId == 3500);
        Assert.Null(NpcFights.For(3500, map, 31320));
    });

    [Fact]
    public Task Terrakourial_gives_his_blood_for_the_three_trees() => With(Lair, Planted.Replace(",11661", ""), async (p, log) =>
    {
        await Open(p, 3499);
        Assert.DoesNotContain(31319L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        log.Restore(Quest, Step, Planted, finished: false);
        await Talk(p, 3499, 31319, 31318, 31317);
        Assert.True(log.Run(Quest)!.Finished);
        Assert.Equal(1, Equipment.HowMany(p.Session, Blood));
    });

    /// <summary>The same dream serves «La colère de Terrakourial» (2082): Toungousa shows the way to whoever helped her.</summary>
    [Fact]
    public Task The_dream_stays_open_for_the_anger_of_Terrakourial() => With(Lake, Planted, async (p, log) =>
    {
        log.Restore(Quest, Step, Planted, finished: true);
        log.Restore(2082, 2738, "", finished: false);
        await Talk(p, 2218, 31272);
        Assert.Equal(Lilies, p.Session.MapId);
        Assert.True(log.ObjectiveDone(15042));

        At(p, Clearing);
        await Talk(p, 3498, 31311, 47464);
        Assert.Equal(Lair, p.Session.MapId);
        log.Restore(2082, 2738, "15042,15043", finished: false);
        await Talk(p, 3499, 47468, 47467, 47466, 47465);
        Assert.True(log.ObjectiveDone(15044));
    });

    static IEnumerable<Npcs.Spawn> Seen(long map) => Npcs.OnMap(map).Where(n => ItemCriteria.Holds(n.Criterion));

    static void At(ClientPipe p, long map) => p.Session.State.MapId = map;

    static Task Press(ClientPipe p, int element) =>
        InteractiveActionHandler.UseAsync(p.Session, new Game.InteractiveUseRequest(Interactives.SkillInstanceOf(element), element, null));

    static async Task With(long map, string done, Func<ClientPipe, QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        // The houses first, as the server does: another test loading them halfway would have their doors declared twice.
        Houses.Initialize();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); TeleportManager.Initialize(); Npcs.Initialize(); NpcFights.Forget();
        Interactives.Initialize(); InteractiveMessages.Load(); InteractiveRegistry.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(1785, 2422, "", finished: true);
            log.Restore(1786, 2423, "11552,11553,11554,11555", finished: false);   // Rosal waits for the four bloods
            foreach (var (other, step) in new[] { (1787, 2424), (1788, 2425), (1789, 2426) }) log.Restore(other, step, "", finished: true);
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

    static async Task Offers(ClientPipe p, int npc, int reply, int[]? not = null)
    {
        await Open(p, npc);
        Assert.Contains((long)reply, p.Session.State.LastNpcReplies);
        Assert.All(not ?? Array.Empty<int>(), hidden => Assert.DoesNotContain((long)hidden, p.Session.State.LastNpcReplies));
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

    static void Add(int template)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, 1, Equipment.Bag, ""));
        Equipment.Add(SessionContext.Current, uid, template, 1, Equipment.Bag, "");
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
