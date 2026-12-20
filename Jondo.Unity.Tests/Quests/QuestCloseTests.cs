using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// A quest done closes as the captures close one: «misión terminada» (lqn 56) and ied. Without
    /// them the client kept «Vaya par» in its followed box, and the recruiters' question marks with it.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class QuestCloseTests
    {
        private const long Character = 8_900_100_082;
        private const int Pair = 1994;
        private const int BontaRecruiter = 735, BrakmarRecruiter = 734;
        private const long BontaRecruiterMap = 188743684, BrakmarRecruiterMap = 188746757;
        private const int BontaObjective = 13793, BrakmarObjective = 13794;

        private static void Clean()
        {
            foreach (int quest in FollowedQuests.Of(Character)) FollowedQuests.Unfollow(Character, quest);
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c; " +
                                  "DELETE FROM CharacterItems WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Character);
            try { command.ExecuteNonQuery(); } catch (SqliteException) { }
        }

        [Theory]
        [InlineData(1471)]
        [InlineData(2502)]
        public async Task Admin_objective_repositions_and_persists_the_journal_without_replaying_rewards(int quest)
        {
            QuestEngine.Load();
            DatabaseManager.EnsureProgressionTables();
            Clean();
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, 1, "QuestPosition");
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                var definition = QuestEngine.Book!.Of(quest)!;
                var objectives = definition.Steps.SelectMany(step => step.Objectives).ToArray();
                var initial = log.Restore(quest, 0, null, true, DateTime.Now);
                initial.Seed = 42;
                var unrelated = log.Restore(Pair, QuestEngine.Book.Of(Pair)!.Steps[0].Id, null, false);
                long xp = pipe.Session.State.Experience, kamas = pipe.Session.State.Kamas;
                var inventory = Equipment.All(pipe.Session).Select(item => (item.Uid, item.Quantity)).ToArray();

                Assert.False(await QuestAdmin.SetObjectiveAsync(pipe.Session, quest, BontaObjective));
                Assert.Same(initial, log.Run(quest));
                pipe.Session.State.IsInFight = true;
                Assert.False(await QuestAdmin.SetObjectiveAsync(pipe.Session, quest, objectives[0].Id));
                Assert.Same(initial, log.Run(quest));
                pipe.Session.State.IsInFight = false;

                foreach (int index in new[] { 0, objectives.Length - 1, objectives.Length / 2, 0 })
                {
                    var target = objectives[index];
                    log.Run(quest)!.Counted[target.Id] = 1;
                    log.Run(quest)!.DoneAt[target.Id] = DateTime.Now;
                    pipe.Session.State.QuestElementsTaken.Add((8200, 484174));
                    Assert.True(await QuestAdmin.SetObjectiveAsync(pipe.Session, quest, target.Id));
                    var run = log.Run(quest)!;
                    Assert.Equal(target.StepId, run.StepId);
                    Assert.False(run.Finished);
                    Assert.Equal(default, run.FinishedAt);
                    Assert.Equal(42, run.Seed);
                    Assert.Empty(run.Counted);
                    Assert.Empty(run.DoneAt);
                    for (int i = 0; i < objectives.Length; i++)
                        Assert.Equal(i < index, log.ObjectiveDone(objectives[i].Id));
                    Assert.Same(unrelated, log.Run(Pair));
                    if (quest == 1471) Assert.DoesNotContain((8200, 484174), pipe.Session.State.QuestElementsTaken);

                    QuestEngine.LoadFrom(Character);
                    var saved = QuestEngine.Log!;
                    Assert.Equal(target.StepId, saved.Run(quest)!.StepId);
                    Assert.Equal(42, saved.Run(quest)!.Seed);
                    for (int i = 0; i < objectives.Length; i++)
                        Assert.Equal(i < index, saved.ObjectiveDone(objectives[i].Id));
                    pipe.Session.State.Quests = log;
                }
                Assert.Equal(xp, pipe.Session.State.Experience);
                Assert.Equal(kamas, pipe.Session.State.Kamas);
                Assert.Equal(inventory, Equipment.All(pipe.Session).Select(item => (item.Uid, item.Quantity)).ToArray());
            }
            finally { Clean(); }
        }

        [Fact]
        public async Task Seeing_both_recruiters_closes_the_pair_with_lqn_56_and_ied()
        {
            if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.WorldDb)) return;
            QuestEngine.Load();
            DatabaseManager.EnsureProgressionTables();
            Clean();

            await using var pipe = await ClientPipe.OpenAsync(8_900_100_082, Character, BontaRecruiterMap, "Recluta");
            try
            {
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 30;
                    QuestEngine.LoadFrom(Character);
                    var wrong = GameSession.SinSocket();
                    wrong.State.CharacterId = Character + 1;
                    using var unrelated = SessionContext.Push(wrong);
                    Assert.True(await QuestEngine.StartAsync(pipe.Session, Pair));
                    FollowedQuests.Follow(Character, Pair);

                    // Each recruiter's objective is done by her talk's last reply («Gracias por la
                    // explicación»), as content/npcs/dialogues.json writes it.
                    await QuestEngine.CompleteByReplyAsync(pipe.Session, Pair, BontaObjective);
                    Assert.True(pipe.Session.State.Quests!.Active(Pair));

                    pipe.Session.State.MapId = BrakmarRecruiterMap;
                    await QuestEngine.CompleteByReplyAsync(pipe.Session, Pair, BrakmarObjective);
                    Assert.False(pipe.Session.State.Quests!.Active(Pair));
                    Assert.DoesNotContain(Pair, FollowedQuests.Of(Character));
                    Assert.Same(wrong, SessionContext.Actual);
                    Assert.Null(wrong.State.Quests);
                }

                // Read on to the close: the starts, the steps and the reward come before it.
                byte[] finished = ConnectionProtocol.BuildInfoMessage(InfoMessages.Info, QuestEngine.QuestFinishedMessage, "1994");
                bool saidFinished = false;
                while (true)
                {
                    var (opcode, payload) = await pipe.NextAny();
                    if (opcode == Op.Lqn && payload.SequenceEqual(finished)) saidFinished = true;
                    if (opcode != "ied") continue;

                    Assert.True(saidFinished, "ied came before «misión terminada»");
                    Assert.Equal("08ca0f", Convert.ToHexString(payload).ToLowerInvariant());
                    break;
                }

                // And the journal sent on entering the world carries the followed box even empty: it replaces the client's.
                using (SessionContext.Push(pipe.Session)) await QuestEngine.SendJournalAsync(pipe.Session, box: true);
                (string Opcode, byte[] Payload) last = default;
                while (true)
                {
                    var frame = await pipe.NextAny();
                    if (frame.Opcode != Op.Iel) continue;
                    last = frame;
                    break;
                }
                Assert.Empty(last.Payload);
            }
            finally
            {
                Clean();
            }
        }
    }
}
