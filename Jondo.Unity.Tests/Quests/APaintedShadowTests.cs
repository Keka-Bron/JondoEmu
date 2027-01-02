using System;
using System.Linq;
using System.Threading.Tasks;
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

/// <summary>«Une ombre au tableau» (1785): Nabrisa's escort, the soul, the voice in the dark and Meriana.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class APaintedShadowTests
{
    const long Character = 8_900_178_502;
    const int Quest = 1785, Step = 2422;
    const long Temple = 163055361, FirstRoom = 123207680, ExitRoom = 123213824, Dark = 171182337, Laboratory = 88604676;
    const string ToTheSoul = "11529,11530,11531,11532,11533";

    [Fact]
    public Task Nabrisa_follows_to_the_pyramid_and_waits_again_when_lost() => With(Temple, "11529", async (p, log) =>
    {
        await Talk(p, 3445, 30624, 30623, 30622);
        Assert.True(log.ObjectiveDone(11530));
        Assert.Equal(1, Equipment.HowMany(p.Session, 18256));
        Assert.False(ItemCriteria.Holds(Assert.Single(Npcs.Of(Temple), n => n.NpcId == 3445).Criterion));

        await QuestFollowers.TakeAsync(p.Session.Stream!, 18256, 1);
        await QuestEngine.OnMapEnteredAsync(p.Session, FirstRoom, 814);
        Assert.False(log.ObjectiveDone(11531));

        await Talk(p, 3445, 30625);
        Assert.Equal(1, Equipment.HowMany(p.Session, 18256));
        p.Session.State.MapId = FirstRoom;
        await QuestEngine.OnMapEnteredAsync(p.Session, FirstRoom, 814);
        Assert.True(log.ObjectiveDone(11531));
        Assert.Equal(0, Equipment.HowMany(p.Session, 18256));
    });

    /// <summary>The client's own drop of the soul (18258) asks for the stone worn, so the capture does too.</summary>
    [Fact]
    public Task The_soul_is_only_captured_with_the_elemental_stone_worn() => With(ExitRoom, ToTheSoul, async (p, log) =>
    {
        var fight = new FightInstance(9_100_785, ExitRoom);
        fight.AddPlayer(new Fighter { Id = Character, TeamId = 0, MaxHP = 500, CurrentHP = 500 });
        fight.AddMonster(new Fighter { Id = -1, TeamId = 1, IsMonster = true, MonsterId = 4636, MaxHP = 1, CurrentHP = 0 });
        await QuestWatcher.FightEndedAsync(p.Session, fight, won: true);
        Assert.False(log.ObjectiveDone(11534));

        Add(18241, 1, 1);
        await QuestWatcher.FightEndedAsync(p.Session, fight, won: true);
        Assert.True(log.ObjectiveDone(11534));
        Assert.All(new[] { 3446, 3432, 3433 }, npc => Assert.Single(Npcs.OnMap(ExitRoom), n => n.NpcId == npc));
        Assert.Equal(200, Npcs.OnMap(ExitRoom).Single(n => n.NpcId == 3446).Cell);
    });

    [Fact]
    public Task The_voice_only_tears_the_veil_from_the_cell_before_her() => With(Dark, ToTheSoul + ",11534,11535", async (p, log) =>
    {
        p.Session.State.CellId = 424;
        await Open(p, 3447);
        Assert.Equal(new[] { 30649L }, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);

        p.Session.State.CellId = 425;
        await Talk(p, 3447, 30646);
        Assert.True(log.ObjectiveDone(11536));
        Assert.Equal(ExitRoom, p.Session.MapId);
        Assert.Equal(213, Npcs.OnMap(ExitRoom).Single(n => n.NpcId == 3446).Cell);   // Kalisto has stepped closer
    });

    [Fact]
    public Task Meriana_takes_the_soul_and_Otomai_hears_the_rest() => With(ExitRoom, ToTheSoul + ",11534,11535,11536", async (p, log) =>
    {
        Add(18258, 1);
        await Talk(p, 2205, 30306, 30305);
        Assert.True(log.ObjectiveDone(11537));
        await Talk(p, 3446, 30645, 30644, 30643);
        Assert.True(log.ObjectiveDone(11538));
        await Talk(p, 2205, 30309, 30308, 30307, 30314, 30313, 30312);
        Assert.Equal(0, Equipment.HowMany(p.Session, 18258));
        await NpcHandler.CloseAsync(p.Session);
        // Left with the soul handed over: she still sends the character on.
        await Talk(p, 2205, 30309, 30308, 30307, 30314, 30313, 30312, 30311);
        Assert.True(log.ObjectiveDone(11539));
        Assert.Equal(Laboratory, p.Session.MapId);

        await Talk(p, 914, 30367, 30366);
        Assert.True(log.Finished(Quest));
        Assert.Contains(30365L, p.Session.State.LastNpcReplies);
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
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c; DELETE FROM CharacterTalksLeft WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
