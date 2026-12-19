using System.IO;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Content;
using Microsoft.Data.Sqlite;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// A reply that hands over several items at once names the last of its objectives in «completes»; the
    /// later ones open only as the earlier are marked, so the reply must be offered once the first is due.
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class MultiBringReplyTests
    {
        private const long Character = 8_900_100_201;
        private const int Quest = 704, Step = 1319, FirstBring = 4559, LastBring = 4560;
        private const long Map = 192414728;

        [Fact]
        public async Task A_multi_bring_reply_is_offered_once_its_first_objective_is_due()
        {
            await WithQuestAsync(async () =>
            {
                var run = QuestEngine.Log!.Run(Quest)!;
                run.Done.UnionWith(new[] { 4557, 4558 });
                var reply = new DialogueChoice
                {
                    Quest = Quest,
                    Completes = LastBring,
                    CompletesAll = new[] { FirstBring, LastBring },
                };
                var single = new DialogueChoice { Quest = Quest, Completes = LastBring };

                Assert.False(QuestEngine.NotYetRevealed(FirstBring));
                Assert.False(NpcHandler.NotItsTurnYet(reply));
                Assert.Equal(QuestEngine.NotYetRevealed(LastBring), NpcHandler.NotItsTurnYet(single));
            });
        }

        [Fact]
        public async Task A_reply_whose_completes_is_left_out_of_its_list_is_offered_when_that_one_is_due()
        {
            await WithQuestAsync(async () =>
            {
                var run = QuestEngine.Log!.Run(Quest)!;
                run.Done.UnionWith(new[] { 4557, 4558 });
                var reply = new DialogueChoice
                {
                    Quest = Quest,
                    Completes = FirstBring,
                    CompletesAll = new[] { LastBring },
                };

                Assert.False(QuestEngine.NotYetRevealed(FirstBring));
                Assert.False(NpcHandler.NotItsTurnYet(reply));
                await Task.CompletedTask;
            });
        }

        /// «Des étoiles dans l'estomac» (1824): five crab pincers and ten powders in one reply, whose
        /// «completes» names the first of the two. The powders wait for the pincers, and both go.
        [Fact]
        public async Task A_reply_that_closes_with_the_first_of_its_objectives_does_those_behind_it_too()
        {
            const int stars = 1824, pincers = 12023, powders = 12024, joelle = 3666, pincer = 379, powder = 18470;
            await WithQuestAsync(async pipe =>
            {
                QuestEngine.Log!.Restore(stars, 2462, packed: null, finished: false);
                Assert.True(await Equipment.GiveAsync(pipe.Session, pincer, 5));
                Assert.True(await Equipment.GiveAsync(pipe.Session, powder, 10));
                pipe.Session.State.OpenDialogueNpcId = joelle;
                pipe.Session.State.OpenDialogueMapId = 91751941;
                pipe.Session.State.OpenDialogueMessage = 26396;

                await NpcHandler.ReplyAsync(pipe.Session, new Game.NpcDialogReplyRequest(31671));

                Assert.True(QuestEngine.Log!.ObjectiveDone(pincers));
                Assert.True(QuestEngine.Log!.ObjectiveDone(powders));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, pincer));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, powder));
            });
        }

        /// A character who gave the pincers and was left with the powders is still offered the reply.
        [Fact]
        public async Task A_reply_done_by_half_is_still_offered_for_the_rest()
        {
            const int stars = 1824, pincers = 12023, powders = 12024;
            await WithQuestAsync(() =>
            {
                QuestEngine.Log!.Restore(stars, 2462, packed: null, finished: false);
                var run = QuestEngine.Log!.Run(stars)!;
                var reply = new DialogueChoice { Quest = stars, Completes = pincers, CompletesAll = new[] { pincers, powders } };
                bool Offered() => DialogueLine.Shows(reply, _ => true, _ => false, (_, _) => true, (_, o) => run.Done.Contains(o));

                Assert.True(Offered());
                run.Done.Add(pincers);
                Assert.True(Offered());
                run.Done.Add(powders);
                Assert.False(Offered());
                return Task.CompletedTask;
            });
        }

        private static Task WithQuestAsync(Func<Task> test) => WithQuestAsync(_ => test());

        private static async Task WithQuestAsync(Func<ClientPipe, Task> test)
        {
            if (!File.Exists(Paths.WorldDb)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            DatabaseManager.EnsureProgressionTables();

            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map);
            using var context = SessionContext.Push(pipe.Session);
            try
            {
                QuestEngine.LoadFrom(Character);
                QuestEngine.Log!.Restore(Quest, Step, packed: null, finished: false);
                await test(pipe);
            }
            finally
            {
                using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $character";
                command.Parameters.AddWithValue("$character", Character);
                command.ExecuteNonQuery();
            }
        }
    }
}
