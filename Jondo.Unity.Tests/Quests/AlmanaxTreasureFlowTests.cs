using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class AlmanaxTreasureFlowTests
    {
        private const long Character = 8_900_100_385;
        private static bool Available => File.Exists(Paths.WorldDb) && File.Exists(Paths.QuestsJson)
                                         && File.Exists(Paths.AlmanaxJson);

        private static void Prepare()
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            Almanax.Load();
            LootBoxes.Forget();
            if (Npcs.TemplateOf(TreasureQuests.Dhain) == null) Npcs.Initialize();
            DatabaseManager.EnsureProgressionTables();
            Clean();
        }

        private static void Clean()
        {
            TreasureHunts.End(Character, TreasureHunts.Classic);
            TreasureHunts.Forget(Character);
            foreach (int quest in new[] { 2540, 2541, 2542, 2543 })
                TreasureQuests.ReleaseDay(Character, quest, TreasureQuests.HuntedOn(Character, quest));
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c; " +
                                  "DELETE FROM CharacterItems WHERE CharacterId = $c; " +
                                  "DELETE FROM CharacterAchievementCounters WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Character);
            command.ExecuteNonQuery();
        }

        private static async Task<long> GiveChest(ClientPipe pipe, int chest)
        {
            Assert.True(await Equipment.GiveAsync(pipe.Session, chest, 1));
            return Assert.Single(Equipment.All(pipe.Session), item => item.Template == chest).Uid;
        }

        private static Task OpenChest(ClientPipe pipe, long uid)
            => ItemUseHandler.UseAsync(pipe.Session, new ObjectUseRequest(checked((int)uid)));

        [Theory]
        [InlineData(2540, 32383, 467, 19526, 2, 15, 29634, 3, 32427, 32431, 32432)]
        [InlineData(2541, 32385, 466, 19527, 4, 21, 29635, 1, 32474, 32475, 32476)]
        [InlineData(2542, 32386, 465, 19528, 9, 28, 29636, 2, 32477, 32478, 32479)]
        [InlineData(2543, 32384, 464, 19529, 12, 24, 29637, 2, 32480, 32483, 32484)]
        public async Task A_saints_chest_pays_its_contents_and_closes_only_its_active_quest_once(
            int quest, int chest, int group, int objective, int month, int day,
            int guaranteed, int quantity, int thought1, int thought2, int thought3)
        {
            if (!Available) return;
            Prepare();
            var clock = Almanax.Clock;
            var feast = new DateTime(2026, month, day, 12, 0, 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, TreasureQuests.Room, "AlmanaxChest");
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);

                Almanax.Clock = () => feast.AddDays(1);
                Assert.False(QuestEngine.MayTake(quest));
                Almanax.Clock = () => feast;
                Assert.True(await QuestEngine.StartAsync(pipe.Session, quest));
                Assert.Equal(new[] { objective }, ItemUseHandler.QuestObjectivesOf(chest));
                var box = LootBoxes.BoxOf(chest);
                Assert.NotNull(box);
                Assert.Equal(group, box.Value.Group.Id);

                long uid = await GiveChest(pipe, chest);
                long xp = pipe.Session.State.Experience, kamas = pipe.Session.State.Kamas;
                Assert.True(QuestEngine.Log!.Active(quest));
                await OpenChest(pipe, uid);

                Assert.True(QuestEngine.Log.Finished(quest));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, chest));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, 32387));
                Assert.Equal(quantity, Equipment.HowMany(pipe.Session, guaranteed));
                var possible = new[] { thought1, thought2, thought3, 32406 };
                var extra = Assert.Single(Equipment.All(pipe.Session), item => possible.Contains(item.Template));
                Assert.Equal(1, extra.Quantity);
                Assert.Equal(3, Equipment.All(pipe.Session).Count());
                Assert.Equal(xp + 1_574_999, pipe.Session.State.Experience);
                Assert.Equal(kamas, pipe.Session.State.Kamas);
                Assert.False(QuestEngine.MayTake(quest));

                // The hunting-day boundary is not the annual reset. In particular, a hunt
                // completed before 7:00 must not be offered again later on the same saint's day.
                TreasureQuests.MarkHunted(Character, quest, TreasureQuests.DayOf(DateTimeOffset.UtcNow.AddDays(-1)));
                TreasureHuntHandler.BeforeTalkingTo(TreasureQuests.Dhain);
                Assert.True(QuestEngine.Log.Finished(quest));
                Assert.False(QuestEngine.MayTake(quest));

                // A stale request for the consumed UID pays neither loot nor quest XP again.
                await OpenChest(pipe, uid);
                Assert.Equal(1, Equipment.HowMany(pipe.Session, 32387));
                Assert.Equal(xp + 1_574_999, pipe.Session.State.Experience);

                // A separately owned chest still opens, but its effect 30 cannot pay the finished quest twice.
                await OpenChest(pipe, await GiveChest(pipe, chest));
                Assert.Equal(2, Equipment.HowMany(pipe.Session, 32387));
                Assert.Equal(xp + 1_574_999, pipe.Session.State.Experience);
                Assert.Equal(kamas, pipe.Session.State.Kamas);
            }
            finally
            {
                Almanax.Clock = clock;
                Almanax.Reset();
                Clean();
            }
        }

        [Theory]
        [InlineData(3, 5, 0)]
        [InlineData(4, 4, 1)]
        [InlineData(5, 5, 1)]
        public async Task Milivars_medal_uses_the_points_held_before_opening(
            int before, int pointsAfter, int medalsAfter)
        {
            if (!Available) return;
            Prepare();
            var clock = Almanax.Clock;
            Almanax.Clock = () => new DateTime(2026, 12, 24, 12, 0, 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, TreasureQuests.Room, "MilivarChest");
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                Assert.True(await QuestEngine.StartAsync(pipe.Session, 2543));
                Assert.True(await Equipment.GiveAsync(pipe.Session, TreasureQuests.MilivarPoint, before));
                await OpenChest(pipe, await GiveChest(pipe, TreasureQuests.MilivarChest));

                Assert.True(QuestEngine.Log!.Finished(2543));
                Assert.Equal(pointsAfter, Equipment.HowMany(pipe.Session, TreasureQuests.MilivarPoint));
                Assert.Equal(medalsAfter, Equipment.HowMany(pipe.Session, TreasureQuests.MilivarMedal));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, 32387));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, TreasureQuests.MilivarChest));
            }
            finally
            {
                Almanax.Clock = clock;
                Almanax.Reset();
                Clean();
            }
        }

        [Theory]
        [InlineData(2540, 2, 15)]
        [InlineData(2541, 4, 21)]
        [InlineData(2542, 9, 28)]
        [InlineData(2543, 12, 24)]
        public async Task Losing_the_last_try_releases_the_saints_quest_and_its_reserved_day(
            int quest, int month, int day)
        {
            if (!Available) return;
            Prepare();
            var clock = Almanax.Clock;
            Almanax.Clock = () => new DateTime(2026, month, day, 12, 0, 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, TreasureQuests.Room, "AlmanaxRetry");
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                Assert.True(await QuestEngine.StartAsync(pipe.Session, quest));
                var started = DateTimeOffset.UtcNow;
                string reserved = TreasureQuests.DayOf(started);
                TreasureQuests.MarkHunted(Character, quest, reserved);
                TreasureHunts.Save(new TreasureHunts.Hunt
                {
                    CharacterId = Character, Type = TreasureHunts.Classic, Quest = quest,
                    StartedMs = started.ToUnixTimeMilliseconds(), StartMap = TreasureQuests.Room,
                    Stages = 1, StepsPerStage = 1, Retries = 1,
                    Steps = new List<TreasureHunts.Step>
                    {
                        new() { Target = TreasureHunts.MeasuredStart, Direction = TreasureHunts.East, Maps = 1 }
                    },
                    Flags = new List<TreasureHunts.Flag>
                    {
                        new() { MapId = TreasureQuests.Room, State = TreasureHunts.FlagUnknown }
                    }
                });
                long xp = pipe.Session.State.Experience;
                await TreasureHuntHandler.DigAsync(pipe.Session, TreasureHuntType.Classic);

                Assert.Null(TreasureHunts.Get(Character, TreasureHunts.Classic));
                Assert.Null(QuestEngine.Log!.Run(quest));
                Assert.Equal("", TreasureQuests.HuntedOn(Character, quest));
                Assert.Equal(xp, pipe.Session.State.Experience);
                Assert.Equal(0, Equipment.HowMany(pipe.Session, TreasureQuests.OfQuest(quest)!.Chest));
                Assert.True(QuestEngine.MayTake(quest));
                Assert.True(await QuestEngine.StartAsync(pipe.Session, quest));
            }
            finally
            {
                Almanax.Clock = clock;
                Almanax.Reset();
                Clean();
            }
        }
    }
}
