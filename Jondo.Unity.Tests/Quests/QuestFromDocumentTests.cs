using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// A wanted poster's «start the quest» button (ido): the quest starts as from an NPC, and
    /// pressed again it answers what the real server did on the three posters of Astrub.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class QuestFromDocumentTests
    {
        private const long Character = 8_890_100_001, Account = 8_890_000_001;
        private const int Poster = 1565;

        private static void Forget()
        {
            FollowedQuests.Unfollow(Character, Poster);
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Character);
            try { command.ExecuteNonQuery(); } catch (SqliteException) { }
        }

        /// <summary>«Consult the Compendium» asks for a click, and that click opens a book: it has to count.</summary>
        [Fact]
        public async Task A_book_that_opens_on_the_click_ticks_the_objective_asking_for_it()
        {
            if (!File.Exists(Paths.WorldDb) || !File.Exists(Paths.QuestsJson)) return;
            const int quest = 1612, step = 2232, book = 486831;
            const long museum = 146146562;
            DatabaseManager.EnsureProgressionTables();
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            Interactives.Initialize();
            InteractiveMessages.Load();
            InteractiveRegistry.Initialize();
            Forget();
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, museum, "Reader");
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 200;
                    QuestEngine.LoadFrom(Character);
                    var log = QuestEngine.Log!;
                    Task Click() => InteractiveActionHandler.UseAsync(pipe.Session,
                        new Game.InteractiveUseRequest(Interactives.SkillInstanceOf(book), book, null));

                    // Its turn has not come: the book opens and nothing is ticked.
                    log.Restore(quest, step, null, false);
                    await Click();
                    Assert.True(pipe.Session.State.DocumentOpen);
                    Assert.False(log.ObjectiveDone(9472));

                    log.Restore(quest, step, "9471", false);
                    await Click();
                    Assert.True(pipe.Session.State.DocumentOpen);
                    Assert.True(log.ObjectiveDone(9472));
                }
            }
            finally { Forget(); }
        }

        [Fact]
        public async Task A_poster_starts_its_quest_once()
        {
            if (!File.Exists(Paths.WorldDb) || !File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            Forget();
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, 191105026, "Reader");
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 150;
                    QuestEngine.LoadFrom(Character);

                    // No document open: the button does not exist, nothing starts.
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                    var start = new Jondo.Unity.Protocol.Game.QuestStartRequest(Poster);
                    await pipe.DispatchAsync(start, entry);
                    Assert.False(QuestEngine.Log!.Active(Poster));

                    pipe.Session.State.DocumentOpen = true;
                    await pipe.DispatchAsync(start, entry);
                    // «Nueva misión» (lqn 54) goes before every ief of the tutorial capture.
                    await pipe.NextEvent<Game.TextInformationEvent>();
                    Assert.Equal(new Game.QuestStartedEvent(Poster), await pipe.NextEvent<Game.QuestStartedEvent>());
                    Assert.True(QuestEngine.Log!.Active(Poster));
                    await pipe.NextEvent<Game.QuestStepInformationEvent>();
                    await pipe.NextEvent<Game.NpcsMapQuestStatusUpdateEvent>();

                    // Again: «No puedes empezar una misión ya empezada», as the capture answers.
                    await pipe.DispatchAsync(start, entry);
                    var warning = await pipe.NextEvent<Game.TextInformationEvent>();
                    Assert.Equal(Game.TextInformationType.TextInformationError, warning.MessageType);
                    Assert.Equal(QuestHandler.AlreadyStarted, warning.MessageId);

                    // Followed (iec), the box comes back with it on entering the world (iel); no
                    // longer followed (idv), it does not.
                    await pipe.DispatchAsync(new Game.QuestObjectiveFollowRequest(Poster, -1), entry);
                    await pipe.NextEvent<Game.QuestStepInformationEvent>();
                    await QuestEngine.SendJournalAsync(pipe.Session, box: true);
                    await pipe.NextEvent<Game.QuestsEvent>();
                    Assert.Equal(Poster, Assert.Single((await pipe.NextEvent<Game.QuestsFollowedEvent>()).Quests).QuestId);

                    await pipe.DispatchAsync(new Game.QuestObjectiveUnfollowRequest(Poster, 12), entry);
                    Assert.Contains(Poster, FollowedQuests.Of(Character));
                    await pipe.DispatchAsync(new Game.QuestObjectiveUnfollowRequest(Poster, -1), entry);
                    Assert.DoesNotContain(Poster, FollowedQuests.Of(Character));
                }
            }
            finally
            {
                Forget();
            }
        }
    }
}
