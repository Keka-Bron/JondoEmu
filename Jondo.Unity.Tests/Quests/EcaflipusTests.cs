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
    [Fact]
    public async Task Gelik_must_survive_the_eight_attackers()
    {
        const long character = 8_906_810_389, map = 161353986;
        QuestEngine.Load();
        DatabaseManager.EnsureProgressionTables();
        await using var pipe = await ClientPipe.OpenAsync(character, character, map);
        using var context = SessionContext.Push(pipe.Session);
        QuestEngine.LoadFrom(character);
        var run = QuestEngine.Log!.Restore(1689, 2325, null, false);
        Assert.Null(NpcFights.For(3128, map, 27072));
        run.Done.Add(10388);
        var fight = Assert.IsType<NpcFights.Fight>(NpcFights.For(3128, 161353986, 27072));
        Assert.Equal(4317, Assert.Single(fight.Allies).Monster);
        Assert.Equal(4317, fight.ProtectedAlly);
        Assert.Equal(8, fight.Monsters.Count());
        Assert.Equal(new[] { 4291, 4292, 4293, 4294, 4352 },
            fight.Monsters.Select(m => m.Monster).Distinct().Order());
        run.Done.Add(10389);
        Assert.Null(NpcFights.For(3128, map, 27072));
    }

    [Fact]
    public async Task Only_searching_the_nest_after_Leon_gives_one_pair_of_sandals()
    {
        const long character = 8_906_810_391, map = 161220618;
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
        }
        finally { Clean(); }
    }
}
