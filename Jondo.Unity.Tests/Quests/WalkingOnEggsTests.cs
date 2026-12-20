using System.Threading.Tasks;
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

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// «On marche sur des œufs» (1959): beaten, Nowa gives himself up and «Escoltar al pandawa
    /// hasta el jefe de la milicia» makes him the character's follower (19653), who walks him to
    /// Bajofrente. The reply did nothing: he never followed, and Bajofrente took a prisoner that
    /// was not there.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class WalkingOnEggsTests
    {
        private const long Character = 8_900_100_959;
        private const int Quest = 1959, StepId = 2629, Beaten = 13854, HandedOver = 13855;
        private const int Nowa = 4379, Bajofrente = 4323, Follower = 19653;
        private const long NowaMap = 188744199, MilitiaMap = 192413706, PrisonMap = 192414730;
        private const long GivesUp = 30687, MilitiaWelcome = 30380;
        private const int Attack = 37050, Escort = 37049, Deliver = 37062;

        [Fact]
        public async Task Beaten_Nowa_follows_the_character_to_Bajofrente()
        {
            Prepare();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, NowaMap);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                var log = await BeatNowaAsync(pipe);

                var spot = Assert.Single(Npcs.Of(NowaMap), n => n.NpcId == Nowa);
                var cell = Assert.Single(Npcs.Of(PrisonMap), n => n.NpcId == Nowa);
                Assert.True(Npcs.VisibleNow(spot));
                Assert.False(Npcs.VisibleNow(cell));

                // No prisoner to hand over yet.
                await TalkAsync(pipe, MilitiaMap, Bajofrente, MilitiaWelcome);
                Assert.DoesNotContain((long)Deliver, pipe.Session.State.LastNpcReplies);
                await NpcHandler.CloseAsync(pipe.Session);

                await TalkAsync(pipe, NowaMap, Nowa, GivesUp);
                await ChooseAsync(pipe, Escort);
                Assert.Equal(1, Equipment.HowMany(pipe.Session, Follower));
                Assert.False(Npcs.VisibleNow(spot));

                await TalkAsync(pipe, MilitiaMap, Bajofrente, MilitiaWelcome);
                await ChooseAsync(pipe, Deliver);
                Assert.True(log.ObjectiveDone(HandedOver));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, Follower));
                Assert.False(Npcs.VisibleNow(spot));
                Assert.True(Npcs.VisibleNow(cell));
            }
            finally
            {
                ClearCharacter();
            }
        }

        /// <summary>
        /// A fight on the way loses the follower («811: 1 fight left»): Nowa is back on his spot and
        /// gives himself up again, so the quest never stalls.
        /// </summary>
        [Fact]
        public async Task Nowa_lost_on_the_way_waits_on_his_spot_again()
        {
            Prepare();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, NowaMap);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                await BeatNowaAsync(pipe);
                var spot = Assert.Single(Npcs.Of(NowaMap), n => n.NpcId == Nowa);

                await TalkAsync(pipe, NowaMap, Nowa, GivesUp);
                await ChooseAsync(pipe, Escort);
                Assert.False(Npcs.VisibleNow(spot));

                Assert.True(await QuestFollowers.TakeAsync(pipe.ToClient, Follower, 1));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, Follower));
                Assert.True(Npcs.VisibleNow(spot));

                await TalkAsync(pipe, NowaMap, Nowa, GivesUp);
                await ChooseAsync(pipe, Escort);
                Assert.Equal(1, Equipment.HowMany(pipe.Session, Follower));
            }
            finally
            {
                ClearCharacter();
            }
        }

        private static void Prepare()
        {
            if (MapManager.GetMapInfo(NowaMap) == null) MapManager.Initialize();
            QuestEngine.Load();
            Npcs.Initialize();
            DatabaseManager.EnsureProgressionTables();
            ClearCharacter();
        }

        /// <summary>
        /// The quest in hand up to the visit (13853), then the fight Nowa starts on «Soy
        /// incorruptible.» won through the real victory path, which closes 13854.
        /// </summary>
        private static async Task<QuestLog> BeatNowaAsync(ClientPipe pipe)
        {
            pipe.Session.State.CharacterLevel = 30;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, StepId, null, false).Done.UnionWith(new[] { 13851, 13852, 13853 });
            Assert.False(log.ObjectiveDone(Beaten));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, Follower));

            var encounter = Assert.IsType<NpcFights.Fight>(NpcFights.For(Nowa, NowaMap, Attack));
            var fight = new FightInstance(Character, NowaMap, encounter.ArenaMapId);
            fight.AddPlayer(new Fighter { Id = Character, Level = 30, MaxHP = 100, CurrentHP = 100 });
            long id = -1;
            foreach (var member in encounter.Monsters)
                fight.AddMonster(new Fighter
                {
                    Id = id--, MonsterId = member.Monster, GradeIndex = member.Grade,
                    IsMonster = true, MaxHP = 30, CurrentHP = 0, Level = 15,
                });
            Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));

            Assert.True(log.ObjectiveDone(Beaten));
            Assert.False(log.ObjectiveDone(HandedOver));
            return log;
        }

        private static async Task TalkAsync(ClientPipe pipe, long map, int npc, long line)
        {
            pipe.Session.State.MapId = map;
            var spawn = Assert.Single(Npcs.Of(map), n => n.NpcId == npc);
            await NpcHandler.InteractAsync(pipe.Session, new(Npcs.Talk, map, checked((int)spawn.ContextualId)));
            Assert.Equal(line, pipe.Session.State.OpenDialogueMessage);
        }

        private static async Task ChooseAsync(ClientPipe pipe, int reply)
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
                                  "DELETE FROM CharacterItems WHERE CharacterId = $id; " +
                                  "DELETE FROM CharacterAchievementCounters WHERE CharacterId = $id;";
            command.Parameters.AddWithValue("$id", Character);
            command.ExecuteNonQuery();
        }
    }
}
