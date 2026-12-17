using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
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

/// <summary>«Les sables du temps» (1601): the dagger that is not there, and Elvis Hir, its thief.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class SandsOfTimeTests
{
    const long Character = 8_900_160_101;
    const int Quest = 1601, Step = 2221, Elvis = 3877;
    const long Outpost = 145229323, Building = 144442368, DaggerRoom = 145753601, ReportRoom = 143397377, EyeOfVortex = 144445702, Hideout = 144965632;
    const int Chamaran = 2693, Farah = 2694, Guard = 2695, ElvisHir = 2687, Chief = 2697, Archduk = 2732, Tessie = 2662, Pedestal = 486726;

    static string UpTo(int last) => string.Join(',', Enumerable.Range(9208, last - 9208 + 1));

    /// <summary>The empty pedestal says so, and only then do the five guards stand around the character.</summary>
    [Fact]
    public Task The_empty_pedestal_brings_the_guards() => With(DaggerRoom, UpTo(9211), async (p, log) =>
    {
        Assert.Empty(Seen(DaggerRoom));
        await Press(p, Pedestal);
        Assert.Equal(ConnectionProtocol.BuildSystemMessage(515), await p.Next(Op.Lqn));
        Assert.True(log.ObjectiveDone(9212));
        Assert.Equal(5, Seen(DaggerRoom).Count(n => n.NpcId == Guard));
        await Reply(p, Seen(DaggerRoom).First(), 23161);
        Assert.True(log.ObjectiveDone(9213));
        Assert.Equal(Building, p.Session.MapId);
    });

    /// <summary>Farah leaves with the character, and is only back at the outpost once the past has changed.</summary>
    [Theory]
    [InlineData(9208, false, true)]
    [InlineData(9212, false, true)]
    [InlineData(9213, false, false)]
    [InlineData(9226, false, false)]
    [InlineData(9227, true, false)]
    public Task Farah_is_where_the_story_has_her(int last, bool outpost, bool building) => With(Outpost, UpTo(last), (p, log) =>
    {
        Assert.Equal(outpost, Seen(Outpost).Any(n => n.NpcId == Farah));
        Assert.Equal(building, Seen(Building).Any(n => n.NpcId == Farah));
        return Task.CompletedTask;
    });

    /// <summary>Elvis tells it all before the fight; whoever loses it is offered the same fight again (23174).</summary>
    [Fact]
    public Task Elvis_is_fought_again_after_a_defeat() => With(ReportRoom, UpTo(9222), async (p, log) =>
    {
        Assert.Equal(new[] { ElvisHir, Chief, Archduk }, Seen(ReportRoom).Select(n => n.NpcId).OrderBy(n => n));
        await Reply(p, Seen(ReportRoom).Single(n => n.NpcId == Chief), 23169, 23168);
        Assert.True(log.ObjectiveDone(9223));
        Assert.DoesNotContain(Seen(ReportRoom), n => n.NpcId == Chief);

        try { await Reply(p, Seen(ReportRoom).Single(n => n.NpcId == ElvisHir), 23173, 23172, 23171, 23170); Assert.True(p.Session.State.IsInFight); }
        finally { FightHandler.LeaveFight(); }
        Assert.True(log.ObjectiveDone(9224));
        Assert.False(log.ObjectiveDone(9225));

        At(p, ReportRoom);
        try { await Reply(p, Seen(ReportRoom).Single(n => n.NpcId == ElvisHir), 23174); Assert.True(p.Session.State.IsInFight); }
        finally { FightHandler.LeaveFight(); }
        Assert.Equal(Elvis, Assert.Single(NpcFights.For(ElvisHir, ReportRoom, 23174)!.Monsters).Monster);
    });

    /// <summary>He is fought in the report room itself, one start cell a side, as the guide's picture shows.</summary>
    [Theory]
    [InlineData(9223, 23170)]
    [InlineData(9224, 23174)]
    public Task Elvis_is_fought_around_the_column(int last, int reply) => With(ReportRoom, UpTo(last), (p, log) =>
    {
        var fight = NpcFights.For(ElvisHir, ReportRoom, reply)!;
        Assert.Equal((ReportRoom, 443, 298), (fight.ArenaMapId, fight.PlayerCell, Assert.Single(fight.MonsterCells)));
        return Task.CompletedTask;
    });

    /// <summary>A defeat leaves him outside: Tessie and Vortex lead back to the report room until Elvis is done with.</summary>
    [Theory]
    [InlineData(9221, false)]
    [InlineData(9222, true)]
    [InlineData(9224, true)]
    [InlineData(9225, true)]
    [InlineData(9226, false)]
    public Task The_way_back_to_the_report_room_stays_open(int last, bool open) => With(EyeOfVortex, UpTo(last), async (p, log) =>
    {
        await NpcHandler.InteractAsync(p.Session, new Game.NpcGenericActionRequest(Npcs.Talk, EyeOfVortex, (int)Seen(EyeOfVortex).Single(n => n.NpcId == Tessie).ContextualId));
        Assert.Equal(open, p.Session.State.LastNpcReplies.Contains(23520L));
        if (!open) return;
        await NpcHandler.ReplyAsync(p.Session, new(23520));
        Assert.Equal(ReportRoom, p.Session.MapId);
    });

    /// <summary>The trackers and the travellers they catch are only there while the character hides.</summary>
    [Theory]
    [InlineData(9216, 0)]
    [InlineData(9217, 4)]
    [InlineData(9218, 0)]
    public Task The_trackers_come_to_the_hiding_place_and_leave(int last, int there) => With(Hideout, UpTo(last), (p, log) =>
    {
        Assert.Equal(there, Seen(Hideout).Count());
        return Task.CompletedTask;
    });

    /// <summary>The sands take the character back to the outpost, where Chamaran has not lived any of it.</summary>
    [Fact]
    public Task The_sands_lead_back_to_Chamaran() => With(ReportRoom, UpTo(9225), async (p, log) =>
    {
        await Reply(p, Assert.Single(Seen(ReportRoom)), 23175);
        Assert.True(log.ObjectiveDone(9226));
        Assert.Equal(Outpost, p.Session.MapId);
        await Reply(p, Seen(Outpost).Single(n => n.NpcId == Chamaran), 23177, 23176);
        Assert.True(log.ObjectiveDone(9227));
        Assert.False(log.Finished(Quest));
        await Reply(p, Seen(Outpost).Single(n => n.NpcId == Chamaran), 23178);
        Assert.True(log.Finished(Quest));
    });

    static async Task Reply(ClientPipe p, Npcs.Spawn npc, params int[] replies)
    {
        await NpcHandler.InteractAsync(p.Session, new Game.NpcGenericActionRequest(Npcs.Talk, p.Session.MapId, (int)npc.ContextualId));
        foreach (int reply in replies)
        {
            Assert.Contains((long)reply, p.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(p.Session, new(reply));
        }
    }

    static IEnumerable<Npcs.Spawn> Seen(long map) => Npcs.OnMap(map).Where(n => ItemCriteria.Holds(n.Criterion));

    static void At(ClientPipe p, long map) => p.Session.State.MapId = map;

    static Task Press(ClientPipe p, int element) =>
        InteractiveActionHandler.UseAsync(p.Session, new Game.InteractiveUseRequest(Interactives.SkillInstanceOf(element), element, null));

    static async Task With(long map, string done, Func<ClientPipe, QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); TeleportManager.Initialize(); Npcs.Initialize(); NpcFights.Forget();
        Interactives.Initialize(); InteractiveMessages.Load(); InteractiveRegistry.Initialize();
        if (MobSpawnManager.GetMonsterData(Elvis) == null) MobSpawnManager.InitializeAndSpawnAll();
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

    static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
