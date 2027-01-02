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

        /// <summary>
        /// «Le combat peut se faire à plusieurs» (Dofus pour les noobs): of two friends who beat him
        /// together, the one who has given Nowa the password is credited, and the one who has not still
        /// has it all to do, and can: he used to be credited too and be left with a visit (13853) Nowa
        /// would no longer hear of (GitHub issue 531).
        /// </summary>
        [Fact]
        public async Task A_friend_who_has_not_talked_to_him_yet_does_it_all_himself_afterwards()
        {
            Prepare();
            await using var leader = await ClientPipe.OpenAsync(Character, Character, NowaMap);
            await using var friend = await ClientPipe.OpenAsync(Friend, Friend, NowaMap);
            try
            {
                Restore(leader, 13851, 13852, Visit);
                Restore(friend, 13851, 13852);
                await WinAsync(leader, friend);

                Assert.True(leader.Session.State.Quests!.ObjectiveDone(Beaten));
                var log = friend.Session.State.Quests!;
                Assert.False(log.ObjectiveDone(Beaten));
                Assert.False(log.ObjectiveDone(Visit));

                using var context = SessionContext.Push(friend.Session);
                Assert.True(Npcs.VisibleNow(Assert.Single(Npcs.Of(NowaMap), n => n.NpcId == Nowa)));
                await SayThePasswordAsync(friend);
                Assert.True(log.ObjectiveDone(Visit));
                await WinAsync(friend);
                Assert.True(log.ObjectiveDone(Beaten));
                await DeliverAsync(friend);
                Assert.True(log.ObjectiveDone(HandedOver));
                await QuestEngine.CompleteByReplyAsync(friend.Session, Quest, Told);
                Assert.True(log.Finished(Quest));
            }
            finally
            {
                ClearCharacter();
            }
        }

        [Fact]
        public async Task Two_friends_who_have_both_talked_to_him_are_both_credited()
        {
            Prepare();
            await using var leader = await ClientPipe.OpenAsync(Character, Character, NowaMap);
            await using var friend = await ClientPipe.OpenAsync(Friend, Friend, NowaMap);
            try
            {
                Restore(leader, 13851, 13852, Visit);
                Restore(friend, 13851, 13852, Visit);
                await WinAsync(leader, friend);
                Assert.True(leader.Session.State.Quests!.ObjectiveDone(Beaten));
                Assert.True(friend.Session.State.Quests!.ObjectiveDone(Beaten));
            }
            finally
            {
                ClearCharacter();
            }
        }

        /// <summary>
        /// Those already left with the visit open, as their row in the database has it: Nowa is on his
        /// spot again and hears the password, which is what was missing, and nothing is given for it.
        /// </summary>
        [Theory]
        [InlineData("13851,13852,13854")]
        [InlineData("13851,13852,13854,13855")]
        [InlineData("13851,13852,13854,13855,13856")]
        public async Task Whoever_was_left_with_the_visit_open_can_still_make_it(string done)
        {
            Prepare();
            DatabaseManager.SaveQuestProgress(Character, new DatabaseManager.QuestRow(Quest, StepId, done, false));
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, NowaMap);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 30;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                Assert.False(log.ObjectiveDone(Visit));
                var spot = Assert.Single(Npcs.Of(NowaMap), n => n.NpcId == Nowa);
                Assert.True(Npcs.VisibleNow(spot));

                await SayThePasswordAsync(pipe);
                await NpcHandler.CloseAsync(pipe.Session);
                Assert.True(done.Contains("13856") ? log.Finished(Quest) : log.ObjectiveDone(Visit) && !log.ObjectiveDone(Told));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, Follower));
                // And with the visit made he is where the rest of the quest has him.
                Assert.Equal(!done.Contains("13855"), Npcs.VisibleNow(spot));
            }
            finally
            {
                ClearCharacter();
            }
        }

        /// <summary>
        /// And so he can with Nowa still following him, whom he handed over or never took to the militia: he was
        /// kept off his spot for good, as his place asks that nobody has him along.
        /// </summary>
        [Theory]
        [InlineData("13851,13852,13854")]
        [InlineData("13851,13852,13854,13855,13856")]
        public async Task Whoever_was_left_with_the_visit_open_can_make_it_with_Nowa_still_along(string done)
        {
            Prepare();
            DatabaseManager.SaveQuestProgress(Character, new DatabaseManager.QuestRow(Quest, StepId, done, false));
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, NowaMap);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 30;
                QuestEngine.LoadFrom(Character);
                Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, Follower, 1));
                var spot = Assert.Single(Npcs.Of(NowaMap), n => n.NpcId == Nowa);
                Assert.True(Npcs.VisibleNow(spot));
                await SayThePasswordAsync(pipe);
                await NpcHandler.CloseAsync(pipe.Session);
                Assert.True(QuestEngine.Log!.ObjectiveDone(Visit) || QuestEngine.Log.Finished(Quest));
                Assert.Equal(done.Contains("13856"), QuestEngine.Log.Finished(Quest));
                // The visit made, he is with the character and nowhere else.
                Assert.False(Npcs.VisibleNow(spot));
            }
            finally
            {
                ClearCharacter();
            }
        }

        /// <summary>In his cell he has no password to hear: he hangs his head, whatever was left open.</summary>
        [Fact]
        public async Task In_his_cell_Nowa_does_not_go_back_to_the_password()
        {
            Prepare();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, NowaMap);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                Restore(pipe, 13851, 13852, Beaten, HandedOver);
                await TalkAsync(pipe, PrisonMap, Nowa, 30686);
                Assert.DoesNotContain((long)Password, pipe.Session.State.LastNpcReplies);
            }
            finally
            {
                ClearCharacter();
            }
        }

        private const long Friend = Character + 1;
        private const int Visit = 13853, Told = 13856, Password = 37056;

        private static void Restore(ClientPipe pipe, params int[] done)
        {
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 30;
            QuestEngine.LoadFrom(pipe.Session.CharacterId);
            QuestEngine.Log!.Restore(Quest, StepId, string.Join(",", done), false);
        }

        private static async Task SayThePasswordAsync(ClientPipe pipe)
        {
            await TalkAsync(pipe, NowaMap, Nowa, 30689);
            await ChooseAsync(pipe, Password);
        }

        private static async Task DeliverAsync(ClientPipe pipe)
        {
            await TalkAsync(pipe, NowaMap, Nowa, GivesUp);
            await ChooseAsync(pipe, Escort);
            await TalkAsync(pipe, MilitiaMap, Bajofrente, MilitiaWelcome);
            await ChooseAsync(pipe, Deliver);
        }

        /// <summary>Nowa beaten by all of them in one fight, through the real victory path.</summary>
        private static async Task WinAsync(params ClientPipe[] side)
        {
            using var context = SessionContext.Push(side[0].Session);
            var encounter = Assert.IsType<NpcFights.Fight>(NpcFights.For(Nowa, NowaMap, Attack));
            var fight = new FightInstance(side[0].Session.CharacterId, NowaMap, encounter.ArenaMapId);
            foreach (var pipe in side)
            {
                pipe.Session.State.FightId = fight.FightId;
                pipe.Session.State.IsInFight = true;
                fight.AddPlayer(new Fighter { Id = pipe.Session.CharacterId, Level = 30, MaxHP = 100, CurrentHP = 100 });
            }
            fight.AddMonster(new Fighter { Id = -1, MonsterId = encounter.Monsters[0].Monster, IsMonster = true, MaxHP = 30, CurrentHP = 0, Level = 15 });
            Assert.True(await FightHandler.CheckFightOverAsync(side[0].ToClient, fight));
            foreach (var pipe in side) (pipe.Session.State.FightId, pipe.Session.State.IsInFight) = (0, false);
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
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId IN ($id, $friend); " +
                                  "DELETE FROM CharacterItems WHERE CharacterId IN ($id, $friend); " +
                                  "DELETE FROM CharacterAchievementCounters WHERE CharacterId IN ($id, $friend);";
            command.Parameters.AddWithValue("$id", Character);
            command.Parameters.AddWithValue("$friend", Friend);
            command.ExecuteNonQuery();
        }
    }
}
