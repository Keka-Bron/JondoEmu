using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.IO;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection("WantedPosters")]
public sealed class WantedNoticeHandInTests
{
    [Fact]
    public async Task Wanted_catalogue_captures_and_hands_in_each_regular_bounty_once()
    {
        DatabaseManager.EnsureProgressionTables();
        MapManager.Initialize();
        Npcs.Initialize();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        using var data = JsonDocument.Parse(File.ReadAllText(Paths.WantedJson));
        WantedPosters.LoadFrom(data.RootElement);

        Assert.Equal(81, WantedPosters.All.Count);
        var flasho = WantedPosters.ByQuest(552)!;
        Assert.Contains(Npcs.AllSpawns, spawn => spawn.MapId == flasho.Map && spawn.NpcId == 1281);
        Assert.Equal(2358, Assert.Single(WantedPosters.ByQuest(1714)!.Jailers).Npc);
        Assert.DoesNotContain(WantedPosters.All.SelectMany(wanted => wanted.Jailers)
            .Where(report => report.Deliver != 0)
            .GroupBy(report => (report.Npc, report.Deliver)), replies => replies.Count() > 1);
        foreach (var wanted in WantedPosters.All.OrderBy(wanted => wanted.Quest))
        {
            var step = Assert.Single(QuestEngine.Book!.Of(wanted.Quest)!.Steps);
            Assert.Equal(new[] { wanted.Catch, wanted.Deliver }, step.Objectives.Select(objective => objective.Id));
            var jailer = wanted.Jailers.First(j => j.Deliver != 0);
            var map = wanted.Map != 0
                ? wanted.Map
                : Npcs.AllSpawns.First(spawn => spawn.NpcId == jailer.Npc).MapId;

            long character = 8_906_500_000 + wanted.Quest;
            Clear(character);
            try
            {
                var session = CreateSession(character, map);
                using var scope = SessionContext.Push(session);
                QuestEngine.LoadFrom(character);
                var log = QuestEngine.Log!;
                // Start with an accepted notice so the test isolates the capture and hand-in handlers.
                log.Restore(wanted.Quest, step.Id, null, false);
                Assert.DoesNotContain((long)jailer.Deliver, WantedHandler.OpeningReplies(session, jailer.Npc, map));

                var fight = new FightInstance(character, map, 0);
                fight.AddPlayer(new Fighter { Id = character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
                fight.AddMonster(new Fighter { Id = -1, MonsterId = wanted.Monster, IsMonster = true, Level = 1, MaxHP = 100, CurrentHP = 0 });

                await WantedHandler.FightEndedAsync(session.Stream!, fight, won: false);
                Assert.False(log.ObjectiveDone(wanted.Catch));
                await WantedHandler.FightEndedAsync(session.Stream!, fight, won: true);
                Assert.True(log.ObjectiveDone(wanted.Catch), $"Missing capture: quest {wanted.Quest}");
                Assert.Equal(1, Equipment.HowMany(session, wanted.Follower));
                Assert.Contains((long)jailer.Deliver, WantedHandler.OpeningReplies(session, jailer.Npc, map));

                var rewards = step.Rewards.Where(reward => reward.For(200))
                    .SelectMany(reward => reward.Items)
                    .GroupBy(item => item.Item)
                    .ToDictionary(group => group.Key, group => group.Sum(item => item.Count));
                var before = rewards.Keys.ToDictionary(item => item, item => Equipment.HowMany(session, item));
                var beforeKamas = session.State.Kamas;
                await WantedHandler.ReplyAsync(session, jailer.Npc, map, jailer.Deliver);
                Assert.True(log.Finished(wanted.Quest), $"Missing delivery: quest {wanted.Quest}");
                Assert.Equal(0, Equipment.HowMany(session, wanted.Follower));
                Assert.DoesNotContain((long)jailer.Deliver, WantedHandler.OpeningReplies(session, jailer.Npc, map));
                foreach (var reward in rewards)
                    Assert.Equal(before[reward.Key] + reward.Value, Equipment.HowMany(session, reward.Key));
                long firstKamas = session.State.Kamas;
                Assert.True(firstKamas >= beforeKamas);
                await WantedHandler.ReplyAsync(session, jailer.Npc, map, jailer.Deliver);
                Assert.Equal(firstKamas, session.State.Kamas);
                foreach (var reward in rewards)
                    Assert.Equal(before[reward.Key] + reward.Value, Equipment.HowMany(session, reward.Key));
            }
            finally
            {
                Clear(character);
            }
        }
    }

    [Fact]
    public async Task Wanted_loot_omits_the_captive_and_hand_in_removes_legacy_copies()
    {
        const int Quest = 1686, Monster = 4275, Captive = 17481;
        const long Character = 8_906_500_086, Map = 73534465;
        DatabaseManager.EnsureProgressionTables();
        MapManager.Initialize();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        using var data = JsonDocument.Parse(File.ReadAllText(Paths.WantedJson));
        WantedPosters.LoadFrom(data.RootElement);
        Assert.Contains(DatabaseManager.GetMonsterDrops(Monster, 0), drop => drop.ObjectId == Captive);

        Clear(Character);
        try
        {
            var session = CreateSession(Character, Map);
            using var scope = SessionContext.Push(session);
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, 2321, null, false);

            var fight = new FightInstance(Character, Map, 0);
            fight.AddPlayer(new Fighter { Id = Character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
            fight.AddMonster(new Fighter { Id = -1, MonsterId = Monster, IsMonster = true, Level = 80, MaxHP = 100, CurrentHP = 0 });

            var roll = typeof(FightHandler).GetMethod("RollLoot", BindingFlags.Static | BindingFlags.NonPublic)!;
            var loot = Assert.IsType<Dictionary<int, int>>(roll.Invoke(null, new object?[] { fight, 10000, null, null }));
            Assert.DoesNotContain(Captive, loot.Keys);
            Assert.Contains(JondoCoin.TemplateId, loot.Keys);

            await WantedHandler.FightEndedAsync(session.Stream!, fight, won: true);
            Assert.True(BonusSlots.IsBonusSlot(Assert.Single(Equipment.All(session), item => item.Template == Captive).Position));
            Assert.Empty(session.State.PendingSlotItems);

            // Model an existing character that had already received a duplicate as loot.
            Assert.True(await Equipment.GiveAsync(session, Captive, 1));
            Assert.Equal(2, Equipment.HowMany(session, Captive));
            var jailer = WantedPosters.ByQuest(Quest)!.To(3064)!;
            session.State.MapId = 217449476;
            await WantedHandler.ReplyAsync(session, jailer.Npc, session.State.MapId, jailer.Deliver);
            Assert.True(log.Finished(Quest));
            Assert.Equal(0, Equipment.HowMany(session, Captive));

            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var query = db.CreateCommand();
            query.CommandText = "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$character AND Gid=$captive";
            query.Parameters.AddWithValue("$character", Character);
            query.Parameters.AddWithValue("$captive", Captive);
            Assert.Equal(0L, query.ExecuteScalar());
        }
        finally
        {
            Clear(Character);
        }
    }

    private static GameSession CreateSession(long character, long map)
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        session.BindAccount(character, 1);
        session.State.CharacterId = character;
        session.State.CharacterLevel = 200;
        session.State.MapId = map;
        return session;
    }

    private static void Clear(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var statement = db.CreateCommand();
        statement.CommandText =
            "DELETE FROM CharacterQuests WHERE CharacterId=$id; " +
            "DELETE FROM CharacterItems WHERE CharacterId=$id; " +
            "DELETE FROM CharacterAchievementCounters WHERE CharacterId=$id;";
        statement.Parameters.AddWithValue("$id", character);
        statement.ExecuteNonQuery();
    }
}
