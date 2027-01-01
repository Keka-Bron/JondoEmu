using System.Linq;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// «Le guerrier noir» (1914): the book at the back of Gisgul's room (511310) is a document and the
    /// Bwork bibliophile's (5004) fight at once. The fight comes first and marks its chain done, so the
    /// second click, after the win, reads the book.
    /// </summary>
    [Collection("MapManager")]
    public sealed class GisgulBookFightTests
    {
        private const long Room = 176817155;
        private const int Book = 511310;

        [Fact]
        public async Task Clicking_the_guarded_book_enters_the_fight_before_recording_any_read()
        {
            const long character = 8_853_201_006;
            QuestEngine.Load();
            MapManager.Initialize();
            Interactives.Initialize();
            InteractiveRegistry.Initialize();
            if (MobSpawnManager.GetMonsterData(5004) == null) MobSpawnManager.InitializeAndSpawnAll();
            await using var pipe = await ClientPipe.OpenAsync(character, character, Room);
            using var scope = SessionContext.Push(pipe.Session);
            QuestEngine.LoadFrom(character);
            var step = QuestEngine.Book!.Step(QuestEngine.Book.Objective(13165)!.StepId)!;
            var run = QuestEngine.Log!.Restore(1914, step.Id, null, false);
            run.Done.Add(13164);
            Assert.NotNull(NpcFights.ForElement(Room, Book, pipe.Session.State.ElementsUsed.Contains));
            var request = new InteractiveUseRequest(Interactives.SkillInstanceOf(Book), Book, null);
            var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
            try
            {
                await pipe.DispatchAsync(request, entry);
                Assert.True(pipe.Session.State.IsInFight);
                Assert.DoesNotContain(Book, pipe.Session.State.ElementsUsed);
                Assert.False(pipe.Session.State.DocumentOpen);
            }
            finally { FightHandler.LeaveFight(pipe.Session); }
            pipe.Session.State.ElementsUsed.Add(-1914165); // the fight's win mark
            await pipe.DispatchAsync(request, entry);
            Assert.False(pipe.Session.State.IsInFight);
            Assert.True(pipe.Session.State.DocumentOpen);
            Assert.Contains(Book, pipe.Session.State.ElementsUsed);
        }

        [Fact]
        public void The_book_is_read_only_after_its_fight()
        {
            var fight = NpcFights.OnMap(Room).FirstOrDefault(f => f.ElementId == Book);
            if (fight == null) return;   // no quest data
            Assert.NotNull(Readables.Of(Room, Book));
            Assert.Contains(fight.Monsters, m => m.Monster == 5004);
            Assert.NotEqual(0, fight.Final.Marks);
            // Once its mark is there, the element no longer starts it and the reading takes over.
            Assert.True(fight.Done(mark => mark == fight.Final.Marks));
            Assert.Null(NpcFights.ForElement(Room, Book, mark => mark == fight.Final.Marks));
        }
    }
}
