using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class EcaflipusTests
{
    [Theory]
    [InlineData(1689, 161353986, 3128, 10388, 27072, 27073, 4317,
        new[] { 4291, 4292, 4292, 4293, 4293, 4294, 4294, 4352 })]
    [InlineData(1690, 160958466, 3129, 10395, 27083, 27084, 4318,
        new[] { 4296, 4297, 4297, 4298, 4298, 4299, 4299, 4353 })]
    [InlineData(1691, 161485066, 3130, 10403, 27115, 27116, 4319,
        new[] { 4283, 4284, 4284, 4285, 4285, 4286, 4286, 4354 })]
    public async Task Only_accepting_the_fight_starts_the_eight_attackers(
        int quest, long map, int npc, int firstObjective, int accept, int decline, int agent, int[] enemies)
    {
        long character = 8_906_800_000L + firstObjective;
        QuestEngine.Load();
        DatabaseManager.EnsureProgressionTables();
        await using var pipe = await ClientPipe.OpenAsync(character, character, map);
        using var context = SessionContext.Push(pipe.Session);
        QuestEngine.LoadFrom(character);
        var step = QuestEngine.Book!.Objective(firstObjective)!.StepId;
        var run = QuestEngine.Log!.Restore(quest, step, null, false);
        Assert.Null(NpcFights.For(npc, map, accept));
        run.Done.Add(firstObjective);
        Assert.Null(NpcFights.For(npc, map, decline));
        var fight = Assert.IsType<NpcFights.Fight>(NpcFights.For(npc, map, accept));
        Assert.Equal(agent, Assert.Single(fight.Allies).Monster);
        if (quest == 1689) Assert.Equal(agent, fight.ProtectedAlly);
        if (quest == 1691) Assert.True(fight.AlliesMustLive);
        Assert.Equal(enemies, fight.Monsters.Select(m => m.Monster).Order());
        run.Done.Add(firstObjective + 1);
        Assert.Null(NpcFights.For(npc, map, accept));
    }

    [Fact]
    public Task Zeurg_offers_the_mouse_clue_in_the_Osamodas_temple()
    {
        const long character = 8_906_810_569, map = 183762946;
        return WithAgent(character, map, async pipe =>
        {
            var log = QuestEngine.Log!;
            var run = log.Restore(1693, 2329, null, false);
            run.Done.Add(10415);
            var zeurg = Assert.Single(Npcs.OnMap(map), npc => npc.NpcId == 42);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)zeurg.ContextualId));
            foreach (int reply in new[] { 27414, 27413, 27412, 27411, 27410 })
            {
                Assert.False(log.ObjectiveDone(10569));
                Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new(reply));
            }
            Assert.True(log.ObjectiveDone(10569));
            Assert.False(log.ObjectiveDone(10570));
        });
    }

    [Fact]
    public Task Tais_excuse_does_not_replace_searching_the_next_map()
    {
        const long character = 8_906_810_399, map = 160957954;
        return WithAgent(character, map, async pipe =>
        {
            var log = QuestEngine.Log!;
            var run = log.Restore(1690, 2326, null, false);
            run.Done.UnionWith([10395, 10396, 10397]);
            Assert.DoesNotContain(Npcs.OnMap(map), npc => npc.NpcId == 3156);
            run.Done.Add(10398);
            var channen = Assert.Single(Npcs.OnMap(map), npc => npc.NpcId == 3156);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)channen.ContextualId));
            Assert.Contains(27102L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.ObjectiveDone(10399));
            await NpcHandler.ReplyAsync(pipe.Session, new(27102));
            Assert.True(log.ObjectiveDone(10399));
            Assert.False(log.ObjectiveDone(10400));
            Assert.DoesNotContain(Npcs.OnMap(map), npc => npc.NpcId == 3156);
        });
    }

    [Fact]
    public Task Only_searching_the_nest_after_Leon_gives_one_pair_of_sandals()
    {
        const long character = 8_906_810_391, map = 161220618;
        return WithAgent(character, map, async pipe =>
        {
            var log = QuestEngine.Log!;
            var run = log.Restore(1689, 2325, null, false);
            run.Done.UnionWith([10388, 10389]);
            static int Sandals() => GameState.GetInventoryCopy().Where(i => i.ItemId == 17600).Sum(i => i.Quantity);
            Assert.DoesNotContain(Npcs.OnMap(map), npc => npc.NpcId == 3159);
            Assert.Equal(0, Sandals());
            run.Done.Add(10390);
            var nest = Assert.Single(Npcs.OnMap(map), npc => npc.NpcId == 3159);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)nest.ContextualId));
            Assert.Contains(27076L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.ObjectiveDone(10391));
            await NpcHandler.ReplyAsync(pipe.Session, new(27076));
            Assert.True(log.ObjectiveDone(10391));
            Assert.DoesNotContain(Npcs.OnMap(map), npc => npc.NpcId == 3159);
            Assert.False(log.ObjectiveDone(10392));
            Assert.Equal(1, Sandals());
            await NpcHandler.ReplyAsync(pipe.Session, new(27076));
            Assert.Equal(1, Sandals());
        });
    }

    private static async Task WithAgent(long character, long map, Func<ClientPipe, Task> test)
    {
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        if (MapManager.Maps.Count == 0) MapManager.Initialize();
        Npcs.Initialize();
        NpcDialogues.Reload();

        void Clean()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$id; " +
                              "DELETE FROM CharacterItems WHERE CharacterId=$id;";
            cmd.Parameters.AddWithValue("$id", character);
            cmd.ExecuteNonQuery();
        }

        Clean();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, map);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(character);
            await test(pipe);
        }
        finally { Clean(); }
    }
}
