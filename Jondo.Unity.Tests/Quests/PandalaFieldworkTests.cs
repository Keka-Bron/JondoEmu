using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class PandalaFieldworkTests
{
    private const int Quest = 2157, Step = 2813, Reports = 16651, Notebook = 23317;
    private const long Character = 8_900_215_710, SurivitnaMap = 207619072;
    private static readonly int[] Earlier = [16630, 16631, 16632, 16633, 16634, 16636, 16639, 16645];

    [Fact]
    public async Task Original_spirit_actions_reach_the_report_and_pay_once()
    {
        DatabaseManager.Initialize();
        Clean();
        try
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            DungeonManager.Initialize();
            Npcs.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, SurivitnaMap);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, string.Join(",", Earlier), false);
            Add(Notebook, 1);

            var routes = QuestEngine.Book!.Step(Step)!.Objectives
                .Select(o => QuestEngine.Bindings.Of(o.Id))
                .OfType<QuestBinding>()
                .Where(b => b.FieldNote.Length > 0)
                .ToArray();
            Assert.Equal(14, routes.Length);
            Assert.Equal(4, routes.Count(b => b.SpendsRequired));
            Assert.Equal(4, routes.Count(b => b.AllElements));
            Assert.Equal(4, routes.Count(b => b.Alone));
            Assert.Equal(2, routes.Count(b => b.Together));
            Assert.True(await QuestEngine.ReadPandalaFieldNotesAsync(pipe.Session));
            await OpenReport(pipe);
            Assert.DoesNotContain(54488L, pipe.Session.State.LastNpcReplies);

            foreach (var binding in routes)
            {
                if (binding.Kind == QuestBindingKind.Beat)
                {
                    await QuestWatcher.FightEndedAsync(pipe.Session, Fight(binding, binding.Together), false);
                    Assert.False(log.ObjectiveDone(binding.ObjectiveId));
                    await QuestWatcher.FightEndedAsync(pipe.Session, Fight(binding, !binding.Together), true);
                    Assert.False(log.ObjectiveDone(binding.ObjectiveId));
                    await QuestWatcher.FightEndedAsync(pipe.Session, Fight(binding, binding.Together), true);
                }
                else if (binding.SpendsRequired)
                {
                    var (map, element) = Assert.Single(binding.Elements);
                    pipe.Session.State.MapId = map;
                    Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, element));
                    var (item, count) = Assert.Single(binding.Requires);
                    Add(item, count);
                    Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, element));
                    Assert.Equal(0, Equipment.HowMany(item));
                    await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, element);
                    Assert.Equal(0, Equipment.HowMany(item));
                }
                else
                {
                    Assert.True(binding.AllElements);
                    var first = binding.Elements[0];
                    pipe.Session.State.MapId = first.MapId;
                    Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, first.MapId, first.ElementId));
                    Assert.False(log.ObjectiveDone(binding.ObjectiveId));
                    await QuestEngine.OnInteractiveUsedAsync(pipe.Session, first.MapId, first.ElementId);
                    Assert.False(log.ObjectiveDone(binding.ObjectiveId));

                    QuestEngine.LoadFrom(Character);
                    log = QuestEngine.Log!;
                    var second = binding.Elements[1];
                    pipe.Session.State.MapId = second.MapId;
                    Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, second.MapId, second.ElementId));
                }
                Assert.True(log.ObjectiveDone(binding.ObjectiveId), $"Objective {binding.ObjectiveId}");
            }

            Assert.False(await QuestEngine.ReadPandalaFieldNotesAsync(pipe.Session));
            Assert.False(log.Finished(Quest));
            int diploma = Equipment.HowMany(23307);
            long kamas = pipe.Session.State.Kamas;
            await OpenReport(pipe);
            Assert.Contains(54488L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(54488));
            Assert.True(log.Finished(Quest));
            Assert.Equal(diploma + 1, Equipment.HowMany(23307));
            Assert.Equal(kamas + 44760, pipe.Session.State.Kamas);
            Assert.False(await QuestEngine.CompleteByReplyAsync(pipe.Session, Quest, Reports));
            Assert.Equal(diploma + 1, Equipment.HowMany(23307));
        }
        finally { Clean(); }
    }

    private static async Task OpenReport(ClientPipe pipe)
    {
        pipe.Session.State.MapId = SurivitnaMap;
        var npc = Assert.Single(Npcs.OnMap(SurivitnaMap), row => row.NpcId == 5561);
        await NpcHandler.InteractAsync(pipe.Session, new Game.NpcGenericActionRequest(Npcs.Talk, SurivitnaMap, (int)npc.ContextualId));
    }

    private static FightInstance Fight(QuestBinding binding, bool withAlly)
    {
        var fight = new FightInstance(Character, binding.MapId, 0);
        fight.AddPlayer(new Fighter { Id = Character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
        if (withAlly)
            fight.AddPlayer(new Fighter { Id = Character + 1, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
        fight.AddMonster(new Fighter { Id = -1, MonsterId = binding.MonsterId, IsMonster = true,
            GradeIndex = 0, Level = 100, MaxHP = 1000, CurrentHP = 0 });
        return fight;
    }

    private static void Add(int item, int count)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, item, count, Equipment.Bag, ""));
        Equipment.Add(uid, item, count, Equipment.Bag, "");
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", Character);
        command.ExecuteNonQuery();
    }
}
