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

/// <summary>«Missicitudes» (1792): from Meriana to the two Misses, who only fight whoever wears a black bow wow.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class MissesTests
{
    const long Character = 8_900_179_202;
    const int Quest = 1792, Step = 2429;
    const long Cabin = 122421248, Swamp = 134402, Sufokia = 90705410, Club = 130811393, PalaceExit = 169612288, Ecaflipus = 160957441;
    const int Norris = 3433, Teek = 3432, MonsterTeek = 4555, MonsterNorris = 4556, BlackBowWow = 7415, OtherBlackDog = 6717, Pet = 8;
    const string ToTheClub = "11663,11664,11665,11666,11667";
    const string ToTheExit = ToTheClub + ",11668,11669,11670";
    const string ToTheMisses = ToTheExit + ",11671,11672,11673";

    [Fact]
    public Task Meriana_and_Incognita_put_the_traveller_on_the_way() => With(Cabin, "", async (p, log) =>
    {
        await Talk(p, 2205, 31321, 31326, 31325, 31324, 31323, 31322);
        Assert.True(log.ObjectiveDone(11663));
        At(p, Swamp);
        await Talk(p, 3502, 31391, 31396, 31395, 31394, 31393, 31392);
        Assert.True(log.ObjectiveDone(11664));
        Assert.DoesNotContain(Seen(Swamp), n => n.NpcId == 3502);
    });

    /// <summary>The intruder has to be beaten alone before he talks, and whoever lost can challenge him again.</summary>
    [Fact]
    public Task The_intruder_talks_once_beaten() => With(Sufokia, "11663,11664", async (p, log) =>
    {
        await Offers(p, 3503, 31399, not: new[] { 31400, 31403 });
        await Talk(p, 3503, 31399, 31398);
        Assert.True(log.ObjectiveDone(11665));
        await NpcHandler.CloseAsync(p.Session);
        await Offers(p, 3503, 31400, not: new[] { 31399, 31403 });
        foreach (int reply in new[] { 31397, 31400 })
        {
            var row = NpcFights.For(3503, Sufokia, reply);
            Assert.Equal((4661, true), (row!.Monsters.Single().Monster, row.Solo));
        }

        await Won(p, Sufokia, 4661);
        Assert.True(log.ObjectiveDone(11666));
        Assert.Null(NpcFights.For(3503, Sufokia, 31400));
        await Talk(p, 3503, 31403, 31402, 31401);
        Assert.True(log.ObjectiveDone(11667));
        At(p, Club);
        await Talk(p, 3504, 31407, 31406, 31405, 31404);
        Assert.True(log.ObjectiveDone(11668));
    });

    /// <summary>The objective carries the map of the door; any room of Dantinea's dungeon is her palace.</summary>
    [Theory]
    [InlineData(169607168)]
    [InlineData(169611264)]
    public Task The_palace_is_entered_in_any_of_its_rooms(long room) => With(Club, ToTheClub, async (p, log) =>
    {
        await QuestEngine.OnMapEnteredAsync(p.Session, room, 300);
        Assert.False(log.ObjectiveDone(11669));                // nobody has spoken of it
        log.Restore(Quest, Step, ToTheClub + ",11668", finished: false);
        await QuestEngine.OnMapEnteredAsync(p.Session, Sufokia, 300);
        Assert.False(log.ObjectiveDone(11669));                // none of her rooms
        At(p, room);
        await QuestEngine.OnMapEnteredAsync(p.Session, room, 300);
        Assert.True(log.ObjectiveDone(11669));
    });

    /// <summary>Two of the three answers get nothing out of Lorn: another reason, or out of the palace.</summary>
    [Theory]
    [InlineData(31410, 31408, 31409)]
    [InlineData(31412, 31413, 31414)]
    public Task Only_the_threat_gets_the_weak_point_out_of_Lorn(int wrong, int again, int leave) => With(PalaceExit, ToTheExit, async (p, log) =>
    {
        await Talk(p, 3505, 31411, wrong, again, wrong, leave);
        Assert.NotEqual(PalaceExit, p.Session.MapId);
        Assert.False(log.ObjectiveDone(11671));
        At(p, PalaceExit);
        await Talk(p, 3505, 31411, 31417, 31416, 31415);
        Assert.True(log.ObjectiveDone(11671));
    });

    /// <summary>The two Misses are fought together, with either black dog on and not merely in the bag.</summary>
    [Theory]
    [InlineData(BlackBowWow)]
    [InlineData(OtherBlackDog)]
    public Task The_Misses_only_fight_the_owner_of_a_black_dog(int dog) => With(Ecaflipus, ToTheMisses, async (p, log) =>
    {
        Add(dog);
        await Offers(p, Teek, 31332, not: new[] { 31330, 31331 });
        await Offers(p, Norris, 31337, not: new[] { 31335, 31336 });
        Assert.Null(NpcFights.For(Teek, Ecaflipus, 31331));

        Add(dog, Pet);
        await Offers(p, Teek, 31331);
        await Offers(p, Norris, 31336);
        foreach (var (npc, reply) in new[] { (Teek, 31331), (Norris, 31336) })
        {
            var row = NpcFights.For(npc, Ecaflipus, reply);
            Assert.Equal(new[] { MonsterTeek, MonsterNorris }, row!.Monsters.Select(m => m.Monster));
            Assert.False(row.Solo);
        }
    });

    /// <summary>Beaten, Norris tells where Kalisthe went; both stay until the next quest is taken from her.</summary>
    [Fact]
    public Task Beaten_they_talk_and_send_on_to_Cornelia() => With(Ecaflipus, ToTheMisses, async (p, log) =>
    {
        await Won(p, Ecaflipus, MonsterTeek, MonsterNorris);
        Assert.True(log.ObjectiveDone(11674));
        Assert.False(log.Run(Quest)!.Finished);

        await Talk(p, Teek, 31334, 31333);
        await Talk(p, Norris, 31341, 31340, 31339);
        Assert.True(log.Run(Quest)!.Finished);
        await NpcHandler.CloseAsync(p.Session);

        Assert.Contains(Seen(Ecaflipus), n => n.NpcId == Teek);
        await Talk(p, Norris, 31341, 31340, 31339, 31338, 31514);
        Assert.NotNull(log.Run(1793));
        Assert.DoesNotContain(Seen(Ecaflipus), n => n.NpcId is Teek or Norris);
    });

    static async Task Won(ClientPipe p, long map, params int[] monsters)
    {
        var fight = new FightInstance(9_179_201, map);
        fight.AddPlayer(new Fighter { Id = Character, TeamId = 0, MaxHP = 500, CurrentHP = 500 });
        for (int k = 0; k < monsters.Length; k++)
            fight.AddMonster(new Fighter { Id = -1 - k, TeamId = 1, IsMonster = true, MonsterId = monsters[k], MaxHP = 1, CurrentHP = 0 });
        await QuestWatcher.FightEndedAsync(p.Session, fight, won: true);
    }

    static IEnumerable<Npcs.Spawn> Seen(long map) => Npcs.OnMap(map).Where(n => ItemCriteria.Holds(n.Criterion));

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
            log.Restore(1791, 2428, "", finished: true);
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

    static void Add(int template, int position = Equipment.Bag)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, 1, position, ""));
        Equipment.Add(SessionContext.Current, uid, template, 1, position, "");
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
