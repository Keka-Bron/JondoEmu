using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection("MapManager")]
public sealed class ValoniaHeritageFightOrderTests
{
    private const int Quest = 2479;
    private const int Step = 3136;
    private const int FirstObjective = 18877;

    [Theory]
    [InlineData(18893, 18892, 7264, 224922626)]
    [InlineData(18899, 18898, 7266, 224921606)]
    public async Task Scripted_victory_keeps_the_native_objective_and_its_prerequisite(
        int objective, int prerequisite, int monster, int map)
    {
        long character = 8_906_247_900L + objective;
        // The tables this test writes, not the server's whole start (DatabaseManager.Initialize):
        // that one backs up and verifies the 250 MB world.db, migrates it and clears every pooled
        // connection, with the other collections reading and writing the same base beside it.
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Assert.Equal(monster, QuestEngine.Book!.Objective(objective)!.MonsterId);
        Assert.Equal(QuestBindingKind.Order, QuestEngine.Bindings.Of(objective)!.Kind);

        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, map, "ValoniaFightOrder");
            using var scope = SessionContext.Push(pipe.Session);
            var log = new QuestLog(QuestEngine.Book, () => 200, () => pipe.Session.State.MapId);
            pipe.Session.State.CharacterLevel = 200;
            pipe.Session.State.Quests = log;
            var fight = new FightInstance(character, map, 0);
            fight.AddPlayer(new Fighter { Id = character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
            fight.AddMonster(new Fighter
            {
                Id = -1, MonsterId = monster, IsMonster = true, GradeIndex = 0,
                Level = 200, MaxHP = 100, CurrentHP = 0
            });

            log.Restore(Quest, Step, CompletedThrough(prerequisite - 1), false);
            await QuestWatcher.FightEndedAsync(pipe.Session, fight, won: true);
            Assert.False(log.ObjectiveDone(objective));

            log.Restore(Quest, Step, CompletedThrough(prerequisite), false);
            await QuestWatcher.FightEndedAsync(pipe.Session, fight, won: false);
            Assert.False(log.ObjectiveDone(objective));
            await QuestWatcher.FightEndedAsync(pipe.Session, fight, won: true);
            Assert.True(log.ObjectiveDone(objective));
            string journal = QuestLog.Pack(log.Run(Quest)!);
            await QuestWatcher.FightEndedAsync(pipe.Session, fight, won: true);
            Assert.Equal(journal, QuestLog.Pack(log.Run(Quest)!));
        }
        finally
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$character;";
            command.Parameters.AddWithValue("$character", character);
            command.ExecuteNonQuery();
        }
    }

    private static string CompletedThrough(int last)
        => string.Join(",", Enumerable.Range(FirstObjective, last - FirstObjective + 1));
}
