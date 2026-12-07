using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// Companion quests that have no giver, launch automatically when one of a configured set of
    /// quests starts (once per daily cycle), and finish when one of those quests finishes — e.g.
    /// Frigost's «Le calendrier des récoltes» (1268) and «J'aurais voulu être un artisan» (1269).
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class DailyCompanionQuestTests
    {
        private const int HarvestMeta = 1268, HarvestObjective = 7044;
        private const int CraftMeta = 1269, CraftObjective = 7045;
        private const int HarvestQuestA = 530, HarvestObjectiveA = 3656;
        private const int HarvestQuestB = 531, HarvestObjectiveB = 3657;
        private const int HarvestQuestC = 532;
        private const int CraftQuestA = 1270;

        [Fact]
        public async Task First_village_harvest_quest_of_the_day_starts_1268_and_finishing_it_closes_1268()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();

            var codec = new RecordingCodec();
            var session = Session(codec);
            var log = session.State.Quests!;
            var previousClock = QuestLog.Clock;
            QuestLog.Clock = () => new DateTime(2026, 12, 7, 10, 0, 0);
            try
            {
                Assert.True(await QuestEngine.StartAsync(session, HarvestQuestA));
                Assert.True(log.Active(HarvestQuestA));
                Assert.True(log.Active(HarvestMeta), "Starting village harvest quest 530 must start 1268.");
                Assert.False(log.Active(CraftMeta));

                Assert.Contains(codec.Frames, f => f.Content is QuestStartedEvent e && e.QuestId == HarvestQuestA);
                Assert.Contains(codec.Frames, f => f.Content is QuestStartedEvent e && e.QuestId == HarvestMeta);

                await QuestEngine.TickAsync(session, HarvestQuestA, HarvestObjectiveA);
                Assert.True(log.Finished(HarvestQuestA));
                Assert.True(log.Finished(HarvestMeta), "Finishing village harvest quest 530 must finish 1268.");
                Assert.Contains(codec.Frames, f => f.Content is QuestValidatedEvent e && e.QuestId == HarvestMeta);
            }
            finally
            {
                QuestLog.Clock = previousClock;
            }
        }

        [Fact]
        public async Task Second_village_harvest_quest_same_day_does_not_restart_1268_until_next_daily_reset()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();

            var codec = new RecordingCodec();
            var session = Session(codec);
            var log = session.State.Quests!;
            var previousClock = QuestLog.Clock;
            var now = new DateTime(2026, 12, 7, 10, 0, 0);
            QuestLog.Clock = () => now;
            try
            {
                // First quest starts 1268; second quest while 1268 is still active does not re-emit a start.
                Assert.True(await QuestEngine.StartAsync(session, HarvestQuestA));
                Assert.True(log.Active(HarvestMeta));
                Assert.True(await QuestEngine.StartAsync(session, HarvestQuestB));
                Assert.Equal(1, codec.Frames.Count(f => f.Content is QuestStartedEvent e && e.QuestId == HarvestMeta));

                // Finishing either active village harvest quest closes 1268.
                await QuestEngine.TickAsync(session, HarvestQuestB, HarvestObjectiveB);
                Assert.True(log.Finished(HarvestMeta));

                // Launching another village harvest quest later the same day must NOT start 1268 again.
                now = new DateTime(2026, 12, 7, 23, 30, 0);
                Assert.True(await QuestEngine.StartAsync(session, HarvestQuestC));
                Assert.False(log.Active(HarvestMeta));
                Assert.Equal(1, codec.Frames.Count(f => f.Content is QuestStartedEvent e && e.QuestId == HarvestMeta));

                // Finishing the earlier quest afterwards leaves 1268 finished without a second validation.
                await QuestEngine.TickAsync(session, HarvestQuestA, HarvestObjectiveA);
                Assert.Equal(1, codec.Frames.Count(f => f.Content is QuestValidatedEvent e && e.QuestId == HarvestMeta));

                // Next day at 07:00 daily reset: launching a village harvest quest starts 1268 anew.
                now = new DateTime(2026, 12, 8, 7, 0, 0);
                Assert.True(await QuestEngine.StartAsync(session, HarvestQuestA));
                Assert.True(log.Active(HarvestMeta));
                Assert.Equal(2, codec.Frames.Count(f => f.Content is QuestStartedEvent e && e.QuestId == HarvestMeta));

                await QuestEngine.TickAsync(session, HarvestQuestA, HarvestObjectiveA);
                Assert.True(log.Finished(HarvestMeta));
                Assert.Equal(2, codec.Frames.Count(f => f.Content is QuestValidatedEvent e && e.QuestId == HarvestMeta));
            }
            finally
            {
                QuestLog.Clock = previousClock;
            }
        }

        [Fact]
        public async Task Village_craft_quest_starts_and_finishes_1269_independently_of_1268()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();

            var codec = new RecordingCodec();
            var session = Session(codec);
            var log = session.State.Quests!;
            var previousClock = QuestLog.Clock;
            QuestLog.Clock = () => new DateTime(2026, 12, 7, 10, 0, 0);
            try
            {
                Assert.True(await QuestEngine.StartAsync(session, CraftQuestA));
                Assert.True(log.Active(CraftQuestA));
                Assert.True(log.Active(CraftMeta), "Starting village craft quest 1270 must start 1269.");
                Assert.False(log.Active(HarvestMeta));

                var objectives = QuestEngine.Book!.Of(CraftQuestA)!.Steps[0].Objectives;
                for (int i = 0; i < objectives.Count - 1; i++)
                {
                    await QuestEngine.TickAsync(session, CraftQuestA, objectives[i].Id);
                    Assert.True(log.Active(CraftMeta), "1269 must stay active until 1270 finishes.");
                }
                await QuestEngine.TickAsync(session, CraftQuestA, objectives[^1].Id);
                Assert.True(log.Finished(CraftQuestA));
                Assert.True(log.Finished(CraftMeta), "Finishing village craft quest 1270 must finish 1269.");
            }
            finally
            {
                QuestLog.Clock = previousClock;
            }
        }

        [Fact]
        public void Client_cannot_self_claim_the_companion_meta_quest_objectives()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();

            Assert.False(QuestClaims.ClientMayClaim(
                QuestEngine.Book!.Objective(HarvestObjective),
                QuestEngine.Bindings.Of(HarvestObjective)));
            Assert.False(QuestClaims.ClientMayClaim(
                QuestEngine.Book!.Objective(CraftObjective),
                QuestEngine.Bindings.Of(CraftObjective)));
        }

        [Fact]
        public void Quests_binding_kind_parses_and_indexes_start_and_close_triggers()
        {
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
            File.WriteAllText(path, """
            { "bindings": [
              { "objective": 1001, "quest": 2001, "kind": "quests", "starts": 2001, "quests": [3001, 3002, 3001] },
              { "objective": 1002, "quest": 2002, "kind": "quests", "quests": [3002, 3003] }
            ] }
            """);
            try
            {
                var book = QuestBindingContent.Load(path);
                var withStart = book.Of(1001)!;
                Assert.Equal(QuestBindingKind.Quests, withStart.Kind);
                Assert.Equal(2001, withStart.Starts);
                Assert.Equal(new[] { 3001, 3002, 3001 }, withStart.Quests);

                Assert.Same(withStart, Assert.Single(book.StartedByQuest(3001)));
                Assert.Same(withStart, Assert.Single(book.ClosedByQuest(3001)));
                Assert.Same(withStart, Assert.Single(book.StartedByQuest(3002)));
                Assert.Equal(2, book.ClosedByQuest(3002).Count);
                Assert.Empty(book.StartedByQuest(3003));
                Assert.Equal(1002, Assert.Single(book.ClosedByQuest(3003)).ObjectiveId);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static GameSession Session(RecordingCodec codec)
        {
            var session = new GameSession(codec, _ => Task.CompletedTask);
            session.State.CharacterLevel = 200;
            // Level 200 in all harvest and craft jobs, Frigost switch (Sc=703) active.
            session.State.Quests = new QuestLog(
                QuestEngine.Book!,
                () => session.State.CharacterLevel,
                () => session.MapId,
                count: (op, _, _) => op switch
                {
                    "PJ" or "Pj" => 200,
                    "Sc" => 1,
                    _ => null,
                });
            return session;
        }

        private sealed class RecordingCodec : IGameCodec
        {
            internal readonly List<GameFrame> Frames = [];
            public byte[] Encode(GameFrame frame) { Frames.Add(frame); return [0x01]; }
            public GameFrame Decode(ReadOnlySpan<byte> packet) => throw new NotSupportedException();
        }
    }
}
