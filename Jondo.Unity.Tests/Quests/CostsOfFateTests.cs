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

/// <summary>«Les coûts du sort» (1784): the parchment, Yado's soup, the receptacle and the prismatic essence.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class CostsOfFateTests
{
    const long Character = 8_900_178_402;
    const int Quest = 1784, Step = 2421;
    const long Library = 207622148, Yado = 135688, Receptacle = 207619080, LitReceptacle = 207621128, Spirits = 171180038, Dean = 163054594;
    const string ToTheSwamps = "11500,11501,11502,11505,11506,11507,11508,11509";
    const string ToTheReceptacle = ToTheSwamps + ",11510,11511,11512,11744,11513,11514,11503,11504,11515,11516,11517";
    const string ToTheOrbs = ToTheReceptacle + ",11518,11519,11520,11521,11522,11523,11524,11525";
    static readonly int[] ElementalDofus = { 737, 694, 739, 7754 };

    /// <summary>A reply can open one of the client's documents: Tonam's parchment is read in the library and stays there.</summary>
    [Fact]
    public Task The_librarian_hands_the_parchment_over_to_be_read() => With(Library, "11500", async (p, log) =>
    {
        await Talk(p, 704, 30521, 30520, 30519);
        Assert.True(log.ObjectiveDone(11501));
        Assert.True(p.Session.State.DocumentOpen);
        Assert.Equal(477, await Opened(p));
        Assert.True(await ReadingItemHandler.CloseAsync(p.Session));

        await Talk(p, 704, 30523);
        Assert.True(p.Session.State.DocumentOpen);
    });

    [Fact]
    public Task Four_roots_make_a_bowl_for_each_of_the_three() => With(Yado, ToTheSwamps, async (p, log) =>
    {
        foreach (var (map, plant) in new[] { (135687L, 509449), (135175L, 509450), (135176L, 509451), (135177L, 509452) })
        {
            p.Session.State.MapId = map;
            await QuestEngine.OnInteractiveUsedAsync(p.Session, map, plant);
            await QuestEngine.OnInteractiveUsedAsync(p.Session, map, plant);
        }
        Assert.Equal(4, Equipment.HowMany(p.Session, 18245));
        Assert.False(log.ObjectiveDone(11510));
        p.Session.State.MapId = Yado;
        await Talk(p, 3439, 30557, 30556);
        Assert.True(log.ObjectiveDone(11510));
        await QuestEngine.OnInteractiveUsedAsync(p.Session, Yado, 509453);
        Assert.True(log.ObjectiveDone(11511));
        Assert.Equal(0, Equipment.HowMany(p.Session, 18245));
        Assert.Equal(3, Equipment.HowMany(p.Session, 18247));

        await Talk(p, 3436, 30538, 30537);
        Assert.False(log.ObjectiveDone(11512));
        await Talk(p, 3439, 30560);
        Assert.DoesNotContain(30559L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        // Left before the soup was tasted: he is back on the same line.
        await Talk(p, 3439, 30558);
        Assert.True(log.ObjectiveDone(11512));
    });

    [Fact]
    public Task The_statue_lights_up_for_whoever_wears_the_four_elemental_Dofus() => With(Receptacle, ToTheReceptacle, async (p, log) =>
    {
        Add(18248, 1);
        await QuestEngine.OnWalkedAsync(p.Session, Receptacle, 356);
        Assert.False(log.ObjectiveDone(11519));
        await QuestEngine.OnInteractiveUsedAsync(p.Session, Receptacle, 519729);
        Assert.True(log.ObjectiveDone(11518));
        Assert.Equal(0, Equipment.HowMany(p.Session, 18248));

        p.Session.State.CellId = 356;
        await QuestEngine.OnWalkedAsync(p.Session, Receptacle, 356);
        Assert.False(log.ObjectiveDone(11519));
        int slot = 9;
        foreach (int dofus in ElementalDofus) Add(dofus, 1, slot++);
        p.Session.State.CellId = 355;
        await QuestEngine.OnWalkedAsync(p.Session, Receptacle, 355);
        Assert.False(log.ObjectiveDone(11519));
        p.Session.State.CellId = 356;
        await QuestEngine.OnWalkedAsync(p.Session, Receptacle, 356);
        Assert.True(log.ObjectiveDone(11519));
        Assert.True(TeleportManager.TryGetCellTrigger(Receptacle, 356, out var way));
        while (way is { Criterion.Length: > 0 } && !ItemCriteria.Holds(way.Criterion)) way = way.Otherwise;
        Assert.Equal(LitReceptacle, way!.DestinationMapId);
    });

    [Fact]
    public Task Each_elemental_turns_one_orb_and_the_flames_take_the_four() => With(Spirits, ToTheOrbs, async (p, log) =>
    {
        Add(18249, 4);
        foreach (var (spirit, raise, orb) in new[] { (3440, 30581, 18250), (3441, 30588, 18251), (3443, 30595, 18252), (3442, 30602, 18253) })
        {
            await QuestEngine.OnInteractiveUsedAsync(p.Session, Spirits, 509506);
            Assert.False(log.ObjectiveDone(11526));
            await Talk(p, spirit, raise);
            Assert.Equal(1, Equipment.HowMany(p.Session, orb));
            await Open(p, spirit);
            Assert.DoesNotContain((long)raise, p.Session.State.LastNpcReplies);
            await NpcHandler.CloseAsync(p.Session);
        }
        Assert.Equal(0, Equipment.HowMany(p.Session, 18249));
        await QuestEngine.OnInteractiveUsedAsync(p.Session, Spirits, 509506);
        Assert.True(log.ObjectiveDone(11526));
        Assert.All(new[] { 18250, 18251, 18252, 18253 }, orb => Assert.Equal(0, Equipment.HowMany(p.Session, orb)));
        Assert.True(ItemCriteria.Holds(Assert.Single(Npcs.Of(Spirits), n => n.NpcId == 3444).Criterion));
    });

    [Fact]
    public Task A_wrong_answer_about_the_essence_means_a_pause() => With(Dean, ToTheOrbs + ",11526,11527", async (p, log) =>
    {
        Add(18254, 1);
        await Talk(p, 3428, 30405, 30404, 30400, 30399);
        Assert.Equal(1, Equipment.HowMany(p.Session, 18254));
        Assert.True(NpcSulks.Sulking(Character, 3428));
        await Open(p, 3428);
        Assert.Empty(p.Session.State.LastNpcReplies);
        NpcSulks.Forget();

        await Talk(p, 3428, 30405, 30404, 30401, 30411, 30417, 30420);
        Assert.Equal(0, Equipment.HowMany(p.Session, 18254));
        Assert.Equal(1, Equipment.HowMany(p.Session, 18255));
        Assert.True(log.Finished(Quest));
    });

    static async Task With(long map, string done, Func<ClientPipe, QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); TeleportManager.Initialize(); Npcs.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, done, finished: false);
            await play(p, log);
        }
        finally { Clean(); }
    }

    /// <summary>The document the client was told to open, past the conversation's own messages.</summary>
    static async Task<int> Opened(ClientPipe p)
    {
        var codec = new Game.Wire.GameCodec();
        while (true)
        {
            var frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(p.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
            if (ConnectionProtocol.ReadOpcode(frame) == "kkt")
                return Assert.IsType<Game.DocumentReadingBeginEvent>(codec.Decode(frame).Content).DocumentId;
        }
    }

    static async Task Open(ClientPipe p, int npc)
    {
        var spawn = Assert.Single(Npcs.OnMap(p.Session.MapId), x => x.NpcId == npc);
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

    static void Clean()
    {
        NpcSulks.Forget();
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
