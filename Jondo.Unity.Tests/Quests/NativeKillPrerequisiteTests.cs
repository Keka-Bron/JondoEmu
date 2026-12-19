using System;
using System.Linq;
using System.Threading.Tasks;
using System.Reflection;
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

namespace Jondo.Unity.Tests.Quests;

/// <summary>Actual native-monster credit path on an isolated fixture character, never Main.</summary>
[Collection(ReplacedServerTables.Name)]
public sealed class NativeKillPrerequisiteTests
{
    private const long Character = 8_906_246_601, BossMap = 224137216;
    private const int Quest = 2466, Step = 3124, BossObjective = 18657, Prerequisite = 18656;

    [Fact]
    public async Task Native_dungeon_kill_waits_for_explicit_talk_prerequisite_then_credits_once()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent();
        if (MapManager.GetMapInfo(BossMap) == null) MapManager.Initialize();
        DungeonManager.Initialize(); Npcs.Initialize();
        Assert.True(DungeonManager.IsRoom(BossMap));
        var originalBindings = QuestEngine.Bindings;
        var bindingProperty = typeof(QuestEngine).GetProperty(nameof(QuestEngine.Bindings),
            BindingFlags.Static | BindingFlags.Public)!;
        // The real proposed2466 order row is installed in memory only. This test
        // does not require the unfinished quest's authored content to be published.
        var fixtureBindings = new QuestBindingBook();
        fixtureBindings.Add(new QuestBinding
        {
            QuestId = Quest, ObjectiveId = BossObjective, Kind = QuestBindingKind.Order,
            MapId = BossMap, AfterObjectives = new[] { Prerequisite }
        });
        bindingProperty.SetValue(null, fixtureBindings);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, BossMap, "NativeKillPrerequisite");
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            var log = new QuestLog(QuestEngine.Book!, () => 200, () => pipe.Session.State.MapId);
            pipe.Session.State.Quests = log;
            Assert.Equal(QuestCatalogue.GoToSee, QuestEngine.Book!.Objective(18655)!.TypeId);
            Assert.Equal(QuestCatalogue.GoToSee, QuestEngine.Book.Objective(Prerequisite)!.TypeId);
            Assert.Equal(7197, QuestEngine.Book.Objective(BossObjective)!.MonsterId);
            Assert.True(QuestEngine.Book.Objective(BossObjective)!.DungeonOnly);

            // The repair is done but the two talks are not. Generic previous-work
            // logic deliberately skips talks; the explicit dependency must still hold.
            log.Restore(Quest, Step, EarlierThrough(18654), false);
            await QuestWatcher.FightEndedAsync(pipe.Session, BossFight(), won:true);
            Assert.False(log.ObjectiveDone(BossObjective));
            Assert.False(log.ObjectiveDone(18655));
            Assert.False(log.ObjectiveDone(Prerequisite));

            log.Restore(Quest, Step, EarlierThrough(18655), false);
            await QuestWatcher.FightEndedAsync(pipe.Session, BossFight(), won:true);
            Assert.False(log.ObjectiveDone(BossObjective));

            // Once the instruction was actually heard, other native protections
            // still apply: neither defeat nor a soul-stone replay is a dungeon win.
            log.Restore(Quest, Step, EarlierThrough(Prerequisite), false);
            await QuestWatcher.FightEndedAsync(pipe.Session, BossFight(), won:false);
            Assert.False(log.ObjectiveDone(BossObjective));
            await QuestWatcher.FightEndedAsync(pipe.Session, BossFight(soulStone:true), won:true);
            Assert.False(log.ObjectiveDone(BossObjective));

            await QuestWatcher.FightEndedAsync(pipe.Session, BossFight(), won:true);
            Assert.True(log.ObjectiveDone(BossObjective));
            Assert.False(log.ObjectiveDone(18658));
            string after = QuestLog.Pack(log.Run(Quest)!);
            await QuestWatcher.FightEndedAsync(pipe.Session, BossFight(), won:true);
            Assert.Equal(after, QuestLog.Pack(log.Run(Quest)!));

            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.ObjectiveDone(BossObjective));
            Assert.False(QuestEngine.Log.Finished(Quest));
            Assert.Equal(after, QuestLog.Pack(QuestEngine.Log.Run(Quest)!));
        }
        finally
        {
            bindingProperty.SetValue(null, originalBindings);
            Clean();
        }
    }

    private static string EarlierThrough(int last)
        => string.Join(",", Enumerable.Range(18646, last - 18646 + 1));

    private static FightInstance BossFight(bool soulStone = false)
    {
        var fight = new FightInstance(Character, BossMap, 0) { SoulStoneFight = soulStone };
        fight.AddPlayer(new Fighter { Id = Character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
        fight.AddMonster(new Fighter
        {
            Id = -1, MonsterId = 7197, IsMonster = true, GradeIndex = 0,
            Level = 50, MaxHP = 100, CurrentHP = 0
        });
        return fight;
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character);
        cmd.ExecuteNonQuery();
    }
}
