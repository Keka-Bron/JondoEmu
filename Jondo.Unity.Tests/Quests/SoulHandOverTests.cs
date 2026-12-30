using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using WorldQuest = Jondo.Unity.World.Quests.Quest;
using ObjectAddedEvent = Jondo.Unity.Protocol.Game.ObjectAddedEvent;
using ObjectModifiedEvent = Jondo.Unity.Protocol.Game.ObjectModifiedEvent;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// «Le voleur d'âmes» (1465): Tungusa asks for five souls, and her «Toma Tungusa, aquí tienes lo
    /// que me pediste» is a partial hand-over. It is offered once one of them is carried and takes
    /// only what is brought; a partial reply used to weigh items alone, so a soul never counted.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class SoulHandOverTests
    {
        private const long Character = 8_900_100_146;
        private const int Previous = 1464, Quest = 1465, Step = 2085;
        private const long Tierradala = 205261570;
        private static readonly int[] Souls = { 8128, 8129, 8130, 8131, 8132 };
        private const int Dragenerys = 5823;

        [Fact]
        public void Quest_items_command_collects_current_and_future_steps_from_all_active_quests()
        {
            var first = new WorldQuest
            {
                Id = 1,
                Steps = new[]
                {
                    new QuestStep { Id = 9, Objectives = new[] {
                        new QuestObjective { Id = 1, TypeId = QuestCatalogue.BringItems, Parameters = new[] { 1, 999, 1 } } } },
                    new QuestStep { Id = 10, Objectives = new[] {
                        new QuestObjective { Id = 2, TypeId = QuestCatalogue.BringItems, Parameters = new[] { 1, 100, 2 } },
                        new QuestObjective { Id = 3, TypeId = QuestCatalogue.ShowItems, Parameters = new[] { 1, 200, 3 } },
                        new QuestObjective { Id = 4, TypeId = QuestCatalogue.BringSouls, Parameters = new[] { 1, Dragenerys, 2 } } } },
                    new QuestStep { Id = 11, Objectives = new[] {
                        new QuestObjective { Id = 5, TypeId = QuestCatalogue.ShowItems, Parameters = new[] { 1, 100, 3 } },
                        new QuestObjective { Id = 6, TypeId = QuestCatalogue.BringSouls, Parameters = new[] { 1, 123, 1 } } } },
                },
            };
            var second = new WorldQuest
            {
                Id = 2,
                Steps = new[] { new QuestStep { Id = 20, Objectives = new[] {
                    new QuestObjective { Id = 7, TypeId = QuestCatalogue.CraftItem, Parameters = new[] { 300, 2 } },
                    new QuestObjective { Id = 8, TypeId = QuestCatalogue.BringSouls, Parameters = new[] { 1, 456, 1 } } } } },
            };
            var run = new QuestRun(1, 10);
            run.Done.Add(3);
            var (items, stone) = CommandHandler.QuestItemsFor(new[] { (run, first), (new QuestRun(2, 20), second) });

            Assert.Equal(new[] { (100, 5), (300, 2) }, items);
            Assert.NotNull(stone);
            Assert.Equal(SoulCapture.FullStone, stone!.Item);
            Assert.Equal(new long[] { Dragenerys, Dragenerys, 123, 456 }, stone.Effects.Select(SoulCapture.MonsterOf));
        }

        [Fact]
        public void Quest_items_command_handles_no_quests_and_reports_a_missing_current_step()
        {
            var empty = CommandHandler.QuestItemsFor(Array.Empty<(QuestRun, WorldQuest)>());
            Assert.Empty(empty.Items);
            Assert.Null(empty.Stone);

            var quest = new WorldQuest { Id = 1, Steps = new[] { new QuestStep { Id = 10 } } };
            var error = Assert.Throws<InvalidOperationException>(() =>
                CommandHandler.QuestItemsFor(new[] { (new QuestRun(1, 99), quest) }));
            Assert.Contains("99", error.Message);
        }

        [Fact]
        public void Quest_items_command_does_not_include_finished_quests()
        {
            var book = new QuestCatalogue();
            Assert.True(book.Ready);
            var log = new QuestLog(book, () => 200, () => Tierradala);
            log.Restore(Quest, Step, null, true);
            var plan = CommandHandler.QuestItemsFor(log.Doing().Select(run => (run, book.Of(run.QuestId)!)));
            Assert.Empty(plan.Items);
            Assert.Null(plan.Stone);
        }

        private static void Clean()
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c; " +
                                  "DELETE FROM CharacterItems WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Character);
            try { command.ExecuteNonQuery(); } catch (SqliteException) { }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public async Task Soul_handovers_keep_other_souls_and_split_stacks(int quantity)
        {
            if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.WorldDb)) return;
            QuestEngine.Load();
            DatabaseManager.EnsureProgressionTables();
            Clean();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Tierradala, "Almas");
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 80;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                log.Restore(Quest, Step, null, false);
                int secondMonster = QuestEngine.Book!.Objective(Souls[1])!.SoulMonster;
                var effects = new[]
                {
                    new Equipment.ItemEffect(SoulCapture.SoulEffect, Dragenerys, 1, 0),
                    new Equipment.ItemEffect(SoulCapture.NamedSoulEffect, secondMonster, 1, 0),
                    new Equipment.ItemEffect(705, 100, 1, 0),
                };
                var original = Equipment.Create(pipe.Session, SoulCapture.FullStone, quantity, effects)!;
                Assert.NotNull(original);

                Assert.True(await QuestEngine.CompleteByReplyAsync(pipe.Session, Quest, Souls[0]));
                Assert.IsType<ObjectModifiedEvent>(await pipe.NextEvent<ObjectModifiedEvent>());
                var remaining = Equipment.All(pipe.Session).Single(i => i.Effects.Count(SoulCapture.IsSoulEffect) == 1);
                Assert.Equal(secondMonster, SoulCapture.MonsterOf(remaining.Effects.Single(SoulCapture.IsSoulEffect)));
                Assert.Contains(remaining.Effects, e => e.Effect == 705);
                var legacy = pipe.Session.State.GetInventoryItem(remaining.Uid)!;
                Assert.Equal(secondMonster, SoulCapture.MonsterOf(
                    Equipment.ParseEffects(legacy.RawEffects).Single(SoulCapture.IsSoulEffect)));
                if (quantity == 2)
                {
                    Assert.IsType<ObjectAddedEvent>(await pipe.NextEvent<ObjectAddedEvent>());
                    Assert.Equal(1, original.Quantity);
                    Assert.Equal(2, original.Effects.Count(SoulCapture.IsSoulEffect));
                    Assert.NotEqual(original.Uid, remaining.Uid);
                }

                using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
                {
                    db.Open();
                    using var read = db.CreateCommand();
                    read.CommandText = "SELECT Quantity, Effects FROM CharacterItems WHERE CharacterId=$c AND Uid=$u";
                    read.Parameters.AddWithValue("$c", Character);
                    read.Parameters.AddWithValue("$u", remaining.Uid);
                    using var row = read.ExecuteReader();
                    Assert.True(row.Read());
                    Assert.Equal(1, row.GetInt32(0));
                    Assert.Equal(secondMonster, SoulCapture.MonsterOf(
                        Equipment.ParseEffects(row.GetString(1)).Single(SoulCapture.IsSoulEffect)));
                }

                Assert.True(await QuestEngine.CompleteByReplyAsync(pipe.Session, Quest, Souls[1]));
                Assert.Null(Equipment.ByUid(pipe.Session, remaining.Uid));
                Assert.Null(pipe.Session.State.GetInventoryItem(remaining.Uid));
                Assert.Equal(quantity - 1, Equipment.All(pipe.Session).Count());
                using var verify = new SqliteConnection(DatabaseManager.WorldConnectionString);
                verify.Open();
                using var count = verify.CreateCommand();
                count.CommandText = "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c AND Uid=$u";
                count.Parameters.AddWithValue("$c", Character);
                count.Parameters.AddWithValue("$u", remaining.Uid);
                Assert.Equal(0L, (long)count.ExecuteScalar()!);
            }
            finally { Clean(); }
        }

        [Fact]
        public async Task Soul_handover_rolls_back_if_a_later_stone_has_changed()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            DatabaseManager.EnsureProgressionTables();
            Clean();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Tierradala, "Almas");
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                var effects = new[] { new Equipment.ItemEffect(SoulCapture.SoulEffect, Dragenerys, 1, 0) };
                var first = Equipment.Create(pipe.Session, SoulCapture.FullStone, 1, effects)!;
                var second = Equipment.Create(pipe.Session, SoulCapture.FullStone, 1, effects)!;
                var plan = SoulCapture.PlanHandOver(new[] { first, second }, Dragenerys, 2, DatabaseManager.NextItemUid)!;
                Assert.True(DatabaseManager.UpdateCharacterItem(Character, second.Uid, 1, "[]"));
                Assert.False(DatabaseManager.ApplySoulStoneChanges(Character, plan));

                using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
                db.Open();
                using var read = db.CreateCommand();
                read.CommandText = "SELECT Effects FROM CharacterItems WHERE CharacterId=$c AND Uid=$u";
                read.Parameters.AddWithValue("$c", Character);
                read.Parameters.AddWithValue("$u", first.Uid);
                var stored = Assert.IsType<string>(read.ExecuteScalar());
                Assert.Equal(Dragenerys, SoulCapture.MonsterOf(Assert.Single(Equipment.ParseEffects(stored))));
            }
            finally { Clean(); }
        }

        [Fact]
        public async Task A_partial_hand_over_is_offered_for_one_soul_and_takes_only_that_one()
        {
            if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.WorldDb)) return;
            QuestEngine.Load();
            DatabaseManager.EnsureProgressionTables();
            Clean();

            await using var pipe = await ClientPipe.OpenAsync(8_900_100_146, Character, Tierradala, "Almas");
            try
            {
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 80;
                    QuestEngine.LoadFrom(Character);
                    var log = QuestEngine.Log!;
                    log.Restore(Previous, QuestEngine.Book!.Of(Previous)!.Steps[^1].Id, null, true);
                    log.Restore(Quest, Step, null, false);
                    Assert.True(log.Active(Quest));

                    // Empty-handed: neither the whole hand-over nor a part of it.
                    Assert.False(QuestEngine.HandsOverEnough(Souls, partial: false));
                    Assert.False(QuestEngine.HandsOverEnough(Souls, partial: true));

                    // Dragenerys' soul alone: the partial reply is offered, the whole one is not.
                    var stone = new SoulCapture.Stone(SoulCapture.FullStone,
                        new[] { new SoulCapture.Soul(Dragenerys, 1, 0, false, false) });
                    Assert.True(await SoulCaptureHandler.GrantAsync(pipe.Session, stone));
                    Assert.True(QuestEngine.HandsOverEnough(Souls, partial: true));
                    Assert.False(QuestEngine.HandsOverEnough(Souls, partial: false));

                    // Choosing it does the soul brought and leaves the other four to do; the stone goes.
                    foreach (int objective in Souls)
                        await QuestEngine.CompleteByReplyAsync(pipe.Session, Quest, objective);
                    Assert.True(log.ObjectiveDone(Souls[0]));
                    Assert.All(Souls.Skip(1), objective => Assert.False(log.ObjectiveDone(objective)));
                    Assert.DoesNotContain(Equipment.All(pipe.Session), item => item.Effects.Any(e => e.Effect == SoulCapture.SoulEffect));
                    Assert.False(QuestEngine.HandsOverEnough(Souls, partial: true));
                }
            }
            finally
            {
                Clean();
            }
        }
    }
}
