using System;
using System.IO;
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
using Offering = Jondo.Unity.Server.Handlers.AlmanaxOfferingHandler;

namespace Jondo.Unity.Tests.Quests
{
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class AlmanaxAuxiliaryFlowTests
    {
        private const long Character = 8_900_100_384;
        private static bool Available => File.Exists(Paths.WorldDb) && File.Exists(Paths.QuestsJson)
                                         && File.Exists(Paths.AlmanaxJson);

        private static void Prepare()
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            Almanax.Load();
            NpcDialogues.Reload();
            if (Npcs.TemplateOf(Almanax.Giver) == null) Npcs.Initialize();
            DatabaseManager.EnsureProgressionTables();
            Clean();
        }

        private static void Clean()
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c; " +
                                  "DELETE FROM CharacterItems WHERE CharacterId = $c; " +
                                  "DELETE FROM CharacterAchievementCounters WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Character);
            command.ExecuteNonQuery();
        }

        private static void Talk(GameSession session, int npc, long message)
        {
            session.State.OpenDialogueNpcId = npc;
            session.State.OpenDialogueMapId = session.MapId;
            session.State.OpenDialogueMessage = message;
        }

        private static Task Reply(ClientPipe pipe, long reply)
            => NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(checked((int)reply)));

        private static async Task Arrive(ClientPipe pipe, long map)
        {
            pipe.Session.State.MapId = map;
            await QuestEngine.OnMapEnteredAsync(pipe.Session, map, 178);
        }

        [Fact]
        public async Task Mage_Ax_starts_only_on_acceptance_and_all_four_seasons_finish_the_introduction()
        {
            if (!Available) return;
            Prepare();
            var clock = Almanax.Clock;
            Almanax.Clock = () => new DateTime(2026, 12, 13, 12, 0, 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, 192937988, "AlmanaxIntro");
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                Assert.Contains(953, QuestEngine.OfferedRightNowBy(726, 192937988));

                Talk(pipe.Session, 726, 2967);
                foreach (long reply in new long[] { 13543, 13546, 13545, 13544 }) await Reply(pipe, reply);
                Assert.Equal(12042, pipe.Session.State.OpenDialogueMessage);
                Assert.Null(QuestEngine.Log!.Run(953));
                await Reply(pipe, 13548);
                Assert.Null(QuestEngine.Log.Run(953));

                Talk(pipe.Session, 726, 2967);
                foreach (long reply in new long[] { 13543, 13546, 13545, 13544, 13547 }) await Reply(pipe, reply);
                Assert.True(QuestEngine.Log.Active(953));

                await Arrive(pipe, 84806401);
                await Arrive(pipe, AlmanaxTemple.Sanctuary);
                // A room reached before meeting the family does not skip those conversations.
                await Arrive(pipe, AlmanaxTemple.AsleepRoomOf(AlmanaxTemple.Season.Winter));
                Assert.False(QuestEngine.Log.ObjectiveDone(5768));
                await Arrive(pipe, AlmanaxTemple.Sanctuary);
                foreach (int npc in new[] { 1625, 1628, 1626 }) await QuestEngine.OnTalkingToAsync(pipe.Session, npc);

                long xp = pipe.Session.State.Experience, kamas = pipe.Session.State.Kamas;
                // Reverse catalogue order, including today's lit room and sleeping other seasons.
                await Arrive(pipe, AlmanaxTemple.AsleepRoomOf(AlmanaxTemple.Season.Winter));
                await Arrive(pipe, AlmanaxTemple.RoomOf(Almanax.Clock()));
                await Arrive(pipe, AlmanaxTemple.AsleepRoomOf(AlmanaxTemple.Season.Summer));
                Assert.True(QuestEngine.Log.Active(953));
                Assert.Equal(xp, pipe.Session.State.Experience);
                Assert.Equal(kamas, pipe.Session.State.Kamas);
                await Arrive(pipe, AlmanaxTemple.AsleepRoomOf(AlmanaxTemple.Season.Spring));
                Assert.True(QuestEngine.Log.Finished(953));
                Assert.True(pipe.Session.State.Experience > xp);
                Assert.True(pipe.Session.State.Kamas > kamas);
                Assert.False(QuestEngine.MayTake(953));

                xp = pipe.Session.State.Experience;
                kamas = pipe.Session.State.Kamas;
                await Arrive(pipe, AlmanaxTemple.AsleepRoomOf(AlmanaxTemple.Season.Spring));
                Assert.Equal(xp, pipe.Session.State.Experience);
                Assert.Equal(kamas, pipe.Session.State.Kamas);
            }
            finally
            {
                Almanax.Clock = clock;
                Almanax.Reset();
                Offering.Reset();
                Clean();
            }
        }

        [Fact]
        public async Task Cylinders_require_acceptance_pay_once_each_and_never_consume_the_Dolmanax_pages()
        {
            if (!Available) return;
            Prepare();
            var clock = Almanax.Clock;
            Almanax.Clock = () => new DateTime(2026, 12, 13, 12, 0, 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, AlmanaxTemple.Sanctuary, "AlmanaxCylinder");
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                Assert.True(await Equipment.GiveAsync(pipe.Session, Offering.PlertiCylinder, 2));
                Assert.True(await Equipment.GiveAsync(pipe.Session, 13345, 365));
                Assert.True(await QuestEngine.StartAsync(pipe.Session, 954));
                Assert.Contains(1066, QuestEngine.OfferedRightNowBy(1625, AlmanaxTemple.Sanctuary));

                pipe.Session.State.CharacterLevel = 1;
                Assert.Equal(Offering.Welcome, Offering.Opening().Question);
                Assert.Contains(Offering.ShowCylinder, Offering.Opening().Replies);
                pipe.Session.State.CharacterLevel = 200;
                long xp = pipe.Session.State.Experience, kamas = pipe.Session.State.Kamas;

                // An unsolicited Accept, or showing and refusing, consumes and grants nothing.
                Talk(pipe.Session, 1625, Offering.Welcome);
                await Reply(pipe, Offering.Accept);
                Assert.Equal(365, Equipment.HowMany(pipe.Session, 13345));
                Talk(pipe.Session, 1625, Offering.Welcome);
                await Reply(pipe, Offering.ShowCylinder);
                Assert.Equal(Offering.CylinderProposal, pipe.Session.State.OpenDialogueMessage);
                await Reply(pipe, Offering.Refuse);
                Assert.Null(QuestEngine.Log!.Run(1066));
                Assert.Equal(2, Equipment.HowMany(pipe.Session, Offering.PlertiCylinder));
                Assert.Equal(xp, pipe.Session.State.Experience);
                Assert.Equal(kamas, pipe.Session.State.Kamas);

                // Also resume an old unfinished run: merely greeting Théodoran cannot hand it in.
                Assert.True(await QuestEngine.StartAsync(pipe.Session, 1066));
                await QuestEngine.OnTalkingToAsync(pipe.Session, 1625);
                Assert.True(QuestEngine.Log.Active(1066));
                Assert.Equal(2, Equipment.HowMany(pipe.Session, Offering.PlertiCylinder));

                Talk(pipe.Session, 1625, Offering.Welcome);
                await Reply(pipe, Offering.ShowCylinder);
                await Reply(pipe, Offering.Accept);
                Assert.Equal(Offering.CylinderRewarded, pipe.Session.State.OpenDialogueMessage);
                Assert.True(QuestEngine.Log.Finished(1066));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, Offering.PlertiCylinder));
                Assert.Equal(17, Equipment.HowMany(pipe.Session, 13330));
                Assert.Equal(365, Equipment.HowMany(pipe.Session, 13345));
                Assert.True(QuestEngine.Log.Active(954));
                Assert.True(pipe.Session.State.Experience > xp);
                Assert.Equal(kamas, pipe.Session.State.Kamas);

                xp = pipe.Session.State.Experience;
                await Reply(pipe, Offering.Accept); // stale network reply after the receipt
                Assert.Equal(xp, pipe.Session.State.Experience);
                Assert.Equal(1, Equipment.HowMany(pipe.Session, Offering.PlertiCylinder));
                Assert.Equal(17, Equipment.HowMany(pipe.Session, 13330));
                Assert.Equal(365, Equipment.HowMany(pipe.Session, 13345));

                // A second cylinder is accepted immediately, including its quest marker.
                Assert.Contains(1066, QuestEngine.OfferedRightNowBy(1625, AlmanaxTemple.Sanctuary));
                Talk(pipe.Session, 1625, Offering.Welcome);
                await Reply(pipe, Offering.ShowCylinder);
                await Reply(pipe, Offering.Accept);
                Assert.True(QuestEngine.Log.Finished(1066));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, Offering.PlertiCylinder));
                Assert.Equal(34, Equipment.HowMany(pipe.Session, 13330));
                Assert.Equal(365, Equipment.HowMany(pipe.Session, 13345));
                Assert.True(pipe.Session.State.Experience > xp);
                Assert.Equal(kamas, pipe.Session.State.Kamas);
                Assert.DoesNotContain(Offering.ShowCylinder, Offering.Opening().Replies);

                // The shared Accept reply still hands over pages only from their own proposal.
                Talk(pipe.Session, 1625, Offering.Welcome);
                await Reply(pipe, Offering.ShowThePages);
                Assert.Equal(Offering.Proud, pipe.Session.State.OpenDialogueMessage);
                await Reply(pipe, Offering.Accept);
                Assert.True(QuestEngine.Log.Finished(954));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, 13345));
                Assert.Equal(34, Equipment.HowMany(pipe.Session, 13330));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, Almanax.Dolmanax));
            }
            finally
            {
                Almanax.Clock = clock;
                Almanax.Reset();
                Offering.Reset();
                Clean();
            }
        }
    }
}
