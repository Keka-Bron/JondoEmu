using System.Linq;
using System.Threading.Tasks;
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
    /// <summary>
    /// Mega Jug'Onh's dungeon series in the Astrub inn. His tree only handed 2005 «La vuelta al
    /// mundo» over, and a written tree hands nothing else: 2006 «Volvamos a nuestros jalatines»
    /// and 153 «El amo de las llaves», which he gives there next, could never be taken.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class MetagRobillTests
    {
        private const long Character = 8_900_100_206;
        private const long Inn = 192413696;
        private const int Metag = 4370;

        [Fact]
        public async Task Handing_2005_in_goes_on_to_the_Royal_Gobbly()
        {
            await using var pipe = await OpenAsync(level: 25);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                var log = QuestEngine.Log!;
                log.Restore(2005, 2619, null, false).Done.UnionWith(new[] { 13795, 13796 });

                await TalkAsync(pipe);
                Assert.Equal(30443L, pipe.Session.State.OpenDialogueMessage);
                await ReplyAsync(pipe, 36703);
                Assert.True(log.Finished(2005));
                Assert.Equal(30444L, pipe.Session.State.OpenDialogueMessage);

                await ReplyAsync(pipe, 36706);
                Assert.True(log.Active(2006));
                Assert.Equal(30445L, pipe.Session.State.OpenDialogueMessage);
                Assert.Equal(new[] { 36704L, 36705L }, pipe.Session.State.LastNpcReplies.OrderBy(r => r));
            }
            finally
            {
                ClearCharacter();
            }
        }

        [Fact]
        public async Task Below_level_20_he_waits_and_offers_it_once_the_character_comes_back_stronger()
        {
            await using var pipe = await OpenAsync(level: 18);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                var log = QuestEngine.Log!;
                log.Restore(2005, 2619, null, false).Done.UnionWith(new[] { 13795, 13796 });

                await TalkAsync(pipe);
                await ReplyAsync(pipe, 36703);
                Assert.True(log.Finished(2005));
                // What the capture shows: the line after the hand-in, nothing to answer.
                Assert.Empty(pipe.Session.State.LastNpcReplies);

                await TalkAsync(pipe);
                Assert.Equal(30437L, pipe.Session.State.OpenDialogueMessage);
                Assert.DoesNotContain(36707L, pipe.Session.State.LastNpcReplies);

                pipe.Session.State.CharacterLevel = 20;
                await TalkAsync(pipe);
                await ReplyAsync(pipe, 36707);
                Assert.Equal(30444L, pipe.Session.State.OpenDialogueMessage);
                await ReplyAsync(pipe, 36706);
                Assert.True(log.Active(2006));
            }
            finally
            {
                ClearCharacter();
            }
        }

        [Fact]
        public async Task Back_from_the_Royal_Gobbly_2006_is_handed_in_and_the_key_master_comes_at_level_30()
        {
            await using var pipe = await OpenAsync(level: 25);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                var log = QuestEngine.Log!;
                log.Restore(2005, 2619, null, true);
                var run = log.Restore(2006, 2620, null, false);

                // The Royal Gobbly not beaten yet: nothing to hand in.
                await TalkAsync(pipe);
                Assert.DoesNotContain(36709L, pipe.Session.State.LastNpcReplies);

                run.Done.UnionWith(new[] { 13798, 13799 });
                await TalkAsync(pipe);
                await ReplyAsync(pipe, 36709);
                Assert.True(log.Finished(2006));
                Assert.Equal(30448L, pipe.Session.State.OpenDialogueMessage);
                Assert.Equal(new[] { 36708L }, pipe.Session.State.LastNpcReplies);

                pipe.Session.State.CharacterLevel = 30;
                await TalkAsync(pipe);
                await ReplyAsync(pipe, 36731);
                Assert.True(log.Active(153));
                Assert.Equal(30463L, pipe.Session.State.OpenDialogueMessage);
                Assert.Equal(new[] { 36729L, 36730L }, pipe.Session.State.LastNpcReplies.OrderBy(r => r));
            }
            finally
            {
                ClearCharacter();
            }
        }

        private static async Task<ClientPipe> OpenAsync(int level)
        {
            if (MapManager.GetMapInfo(Inn) == null) MapManager.Initialize();
            QuestEngine.Load();
            Npcs.Initialize();
            DatabaseManager.EnsureProgressionTables();
            ClearCharacter();

            var pipe = await ClientPipe.OpenAsync(Character, Character, Inn);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = level;
            QuestEngine.LoadFrom(Character);
            return pipe;
        }

        private static async Task TalkAsync(ClientPipe pipe)
        {
            var metag = Assert.Single(Npcs.Of(Inn), n => n.NpcId == Metag);
            await NpcHandler.InteractAsync(pipe.Session, new(Npcs.Talk, Inn, checked((int)metag.ContextualId)));
        }

        private static async Task ReplyAsync(ClientPipe pipe, int reply)
        {
            Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(reply));
        }

        private static void ClearCharacter()
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $id; " +
                                  "DELETE FROM CharacterItems WHERE CharacterId = $id;";
            command.Parameters.AddWithValue("$id", Character);
            command.ExecuteNonQuery();
        }
    }
}
