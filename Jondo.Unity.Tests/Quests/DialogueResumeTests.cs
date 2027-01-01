using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// A conversation left half way goes on the next time (<see cref="DialogueResume"/>), and the
    /// greeting of one quest does not cover what the NPC has to say about another.
    /// </summary>
    [Collection("NpcDialogueFees")]
    public sealed class DialogueResumeTests
    {
        private const long Character = 8_906_181_541L;

        [Fact]
        public Task A_talk_closed_half_way_goes_on_the_next_time() => TalkingAs(async session =>
        {
            const int skull = 2478, quest = 1541;
            const long map = 134218754, firstQuestion = 22292, secondQuestion = 22297;
            InHand(session, quest);

            await TalkAsync(session, skull, map);
            Assert.Contains(firstQuestion, session.State.LastNpcReplies);
            await SayAsync(session, firstQuestion);
            Assert.True(session.State.Quests!.ObjectiveDone(8766));
            Assert.Contains(secondQuestion, session.State.LastNpcReplies);
            await NpcHandler.CloseAsync(session);

            // The first question is spent, and it was the only way to the second one.
            await TalkAsync(session, skull, map);
            Assert.Contains(firstQuestion, session.State.LastNpcReplies);
            await SayAsync(session, firstQuestion);
            Assert.Contains(secondQuestion, session.State.LastNpcReplies);
            await SayAsync(session, secondQuestion);
            Assert.True(session.State.Quests!.ObjectiveDone(8767));
            await NpcHandler.CloseAsync(session);

            // And with both done there is nothing to go back for.
            await TalkAsync(session, skull, map);
            Assert.DoesNotContain(firstQuestion, session.State.LastNpcReplies);
        });

        [Fact]
        public Task A_scene_of_two_closed_when_the_second_comes_in_goes_on_the_next_time() => TalkingAs(async session =>
        {
            const int first = 3003, second = 3009, quest = 1665;
            const long map = 212598790, passesTheWord = 26207;
            InHand(session, quest, 10137);

            await TalkAsync(session, first, map);
            Assert.Contains(passesTheWord, session.State.LastNpcReplies);
            await SayAsync(session, passesTheWord);
            Assert.Equal(second, session.State.OpenDialogueNpcId);
        });

        private const int Smith = 2540, Ingot = 15463, Meeting = 8712, Smiths = 1530;
        private const long SmithsPlace = 99090947, AboutTheIngot = 22354, HandsTheIngot = 22353, AfterTheIngot = 18707;

        [Fact]
        public Task What_he_took_before_the_talk_was_closed_is_not_asked_for_again() => TalkingAs(async session =>
        {
            InHand(session, Smiths, Meeting);
            await Equipment.GiveAsync(session, Ingot, 1);
            await TalkAsync(session, Smith, SmithsPlace);
            await SayAsync(session, AboutTheIngot);
            await SayAsync(session, HandsTheIngot);
            Assert.Equal(0, Equipment.HowMany(session, Ingot));
            await NpcHandler.CloseAsync(session);

            // The ingot is his already: he goes on from there, and three lines later the visit is done.
            await TalkAsync(session, Smith, SmithsPlace);
            Assert.Equal(AfterTheIngot, session.State.OpenDialogueMessage);
            foreach (long reply in new long[] { 22352, 22351, 22350 }) await SayAsync(session, reply);
            Assert.True(session.State.Quests!.ObjectiveDone(8719));
        });

        [Fact]
        public Task Whoever_had_handed_it_over_before_any_of_this_was_kept_goes_on_too() => TalkingAs(async session =>
        {
            InHand(session, Smiths, Meeting);
            await TalkAsync(session, Smith, SmithsPlace);
            Assert.Equal(AfterTheIngot, session.State.OpenDialogueMessage);
            await NpcHandler.CloseAsync(session);

            // But not who has still to be given it.
            InHand(session, Smiths);
            await TalkAsync(session, Smith, SmithsPlace);
            Assert.NotEqual(AfterTheIngot, session.State.OpenDialogueMessage);
        });

        /// <summary>The ransom (1738): a jewel from each of three, and not three from the first.</summary>
        [Fact]
        public Task Each_jewel_of_the_ransom_comes_from_its_own_giver() => TalkingAs(async session =>
        {
            const int shani = 4349, azra = 52, jewels = 17942, iou = 17941;
            const long shop = 192937990, bank = 99356672;
            InHand(session, 1738, 11047);
            await Equipment.GiveAsync(session, iou, 3);
            async Task FromAsync(int npc, long map, long hand, long take)
            {
                await TalkAsync(session, npc, map);
                await SayAsync(session, hand);
                // Left before taking it, and it is there on coming back.
                await NpcHandler.CloseAsync(session);
                await TalkAsync(session, npc, map);
                Assert.Contains(take, session.State.LastNpcReplies);
                await SayAsync(session, take);
                await NpcHandler.CloseAsync(session);
                await TalkAsync(session, npc, map);
                Assert.DoesNotContain(take, session.State.LastNpcReplies);
                await NpcHandler.CloseAsync(session);
            }
            await FromAsync(shani, shop, 37905, 37904);
            Assert.Equal(1, Equipment.HowMany(session, jewels));
            await FromAsync(azra, bank, 28657, 28656);
            Assert.Equal(2, Equipment.HowMany(session, jewels));

            // The treasurer is shown the three, and adds her box of pearls and no more jewels.
            const int nicole = 3280, pearls = 17943;
            await Equipment.GiveAsync(session, jewels, 1);
            InHand(session, 1738, 11052);
            await TalkAsync(session, nicole, 170133512);
            await SayAsync(session, 28672);
            await SayAsync(session, 28671);
            Assert.Equal(3, Equipment.HowMany(session, jewels));
            Assert.Equal(1, Equipment.HowMany(session, pearls));
        });

        [Fact]
        public Task Who_chose_how_long_to_wait_is_not_asked_again() => TalkingAs(async session =>
        {
            const int pandarin = 5596, quest = 2156, certificate = 23218;
            const long map = 207623168, afterTheCertificate = 41360;
            session.State.Kamas = 10_000;
            InHand(session, quest, 16359);
            await Equipment.GiveAsync(session, certificate, 1);
            await TalkAsync(session, pandarin, map);
            await SayAsync(session, 53860);
            await SayAsync(session, 53859);
            await NpcHandler.CloseAsync(session);
            await TalkAsync(session, pandarin, map);
            Assert.Equal(afterTheCertificate, session.State.OpenDialogueMessage);

            foreach (long reply in new long[] { 53858, 53863, 53862, 53861, 53857, 53866 }) await SayAsync(session, reply);
            Assert.Equal(0, session.State.Kamas);
            await NpcHandler.CloseAsync(session);
            await TalkAsync(session, pandarin, map);
            Assert.NotEqual(afterTheCertificate, session.State.OpenDialogueMessage);
            Assert.Contains(53874L, session.State.LastNpcReplies);
        });

        /// <summary>
        /// Those left half way before any of it was kept, by somebody with the earlier replies said and nothing to
        /// show for it: the oil Estefan Dor sells, the jewels of the ransom, the certificate behind a payment, and
        /// the bag of Meriana's ritual.
        /// </summary>
        [Theory]
        [InlineData(1318, 2021, 54790159, 14637, 17132, 7217)]
        [InlineData(1738, 3280, 170133512, 23859, 28671, 11053)]
        [InlineData(2156, 5596, 207623168, 41360, 53858, 16359)]
        [InlineData(1523, 2205, 122421248, 16694, 21918, 8668)]
        public Task Who_was_stuck_half_way_goes_on(int quest, int npc, long map, long line, long reply, int upTo) => TalkingAs(async session =>
        {
            InHand(session, quest, upTo);
            // The ransom's three jewels he has from the others: what he lacks is the box of pearls.
            if (quest == 1738) await Equipment.GiveAsync(session, 17942, 3);
            await TalkAsync(session, npc, map);
            Assert.Equal(line, session.State.OpenDialogueMessage);
            Assert.Contains(reply, session.State.LastNpcReplies);
        });

        [Fact]
        public Task A_draw_won_is_kept_and_one_lost_is_not_won_by_coming_back() => TalkingAs(async session =>
        {
            const int god = 6637, quest = 2441;
            const long map = 17048580, pays = 66961, won = 50206, lost = 50207;
            session.State.Kamas = 10_000_000;
            InHand(session, quest, 18432);
            await TalkAsync(session, god, map);
            await SayAsync(session, 66956);
            bool hasWon = false, hasLost = false;
            for (int draw = 0; draw < 400 && !(hasWon && hasLost); draw++)
            {
                await SayAsync(session, pays);
                long drawn = session.State.OpenDialogueMessage;
                Assert.Contains(drawn, new[] { won, lost });
                await NpcHandler.CloseAsync(session);
                await TalkAsync(session, god, map);
                if (drawn == won) { hasWon = true; Assert.Equal(won, session.State.OpenDialogueMessage); }
                else { hasLost = true; Assert.DoesNotContain(session.State.OpenDialogueMessage, new[] { won, lost }); }
                await NpcHandler.CloseAsync(session);
                Clean();
                await TalkAsync(session, god, map);
                await SayAsync(session, 66956);
            }
            Assert.True(hasWon && hasLost);
        });

        [Fact]
        public Task The_greeting_of_one_quest_does_not_cover_the_replies_of_another() => TalkingAs(async session =>
        {
            const int eric = 1260, quest = 634;
            const long map = 54531089, afterHisFlowers = 8304, aboutTheOther = 8034;
            for (int favour = 571; favour <= 575; favour++) Finish(session, favour);

            await TalkAsync(session, eric, map);
            Assert.Equal(afterHisFlowers, session.State.OpenDialogueMessage);
            Assert.DoesNotContain(aboutTheOther, session.State.LastNpcReplies);
            await NpcHandler.CloseAsync(session);

            InHand(session, quest, step: 1);
            await TalkAsync(session, eric, map);
            Assert.Equal(afterHisFlowers, session.State.OpenDialogueMessage);
            Assert.Contains(aboutTheOther, session.State.LastNpcReplies);
            await SayAsync(session, aboutTheOther);
            Assert.True(session.State.Quests!.ObjectiveDone(3936));
        });

        /// <summary>
        /// Ramane Hitoo gives the leather case two lines after the visit («De vrais rats de
        /// bibliothèque», 1990): whoever closed the window between the two had nothing to show Aisling
        /// and no way to get it.
        /// </summary>
        [Fact]
        public Task A_quest_item_not_handed_over_in_a_talk_already_had_is_handed_over_the_next_time() => TalkingAs(async session =>
        {
            const int ramane = 4414, quest = 1990, beaten = 14006, visit = 14007, shown = 14008, leatherCase = 19690;
            const long map = 101717512, owes = 31238, hands = 37729;
            InHand(session, quest, beaten);
            await TalkAsync(session, ramane, map);
            Assert.NotEqual(owes, session.State.OpenDialogueMessage);
            await SayAsync(session, 37731);
            Assert.True(session.State.Quests!.ObjectiveDone(visit));
            await NpcHandler.CloseAsync(session);

            await TalkAsync(session, ramane, map);
            Assert.Equal(owes, session.State.OpenDialogueMessage);
            await SayAsync(session, hands);
            await NpcHandler.CloseAsync(session);
            Assert.Equal(1, Equipment.HowMany(session, leatherCase));

            // Not while he carries it, nor once nothing asks for it.
            await TalkAsync(session, ramane, map);
            Assert.NotEqual(owes, session.State.OpenDialogueMessage);
            await NpcHandler.CloseAsync(session);
            Assert.True(await Equipment.TakeAsync(session, leatherCase, 1));
            InHand(session, quest, shown);
            await TalkAsync(session, ramane, map);
            Assert.NotEqual(owes, session.State.OpenDialogueMessage);
        });

        /// <summary>The same case from Ramane to Aisling: she is shown it first, and it is handed over to her in the next reply.</summary>
        [Theory]
        [InlineData(14006)]
        [InlineData(14007)]
        public Task Ramane_returns_one_case_even_if_the_old_dialogue_already_ticked_his_objective(int done)
            => TalkingAs(async session =>
            {
                const int quest = 1990, leatherCase = 19690;
                InHand(session, quest, done);
                await TalkAsync(session, 4414, 101717512);
                if (done == 14006)
                {
                    await SayAsync(session, 37731);
                    await SayAsync(session, 37730);
                }
                Assert.Contains(37729, session.State.LastNpcReplies);
                await SayAsync(session, 37729);
                Assert.True(session.State.Quests!.ObjectiveDone(14007));
                Assert.Equal(1, Equipment.HowMany(session, leatherCase));
                await NpcHandler.CloseAsync(session);
                await TalkAsync(session, 4414, 101717512);
                Assert.DoesNotContain(37729, session.State.LastNpcReplies);
                await NpcHandler.CloseAsync(session);
                await TalkAsync(session, 4310, 192415748);
                await SayAsync(session, 37756);
                Assert.True(session.State.Quests.ObjectiveDone(14008));
                Assert.Equal(1, Equipment.HowMany(session, leatherCase));
                Assert.Contains(37755, session.State.LastNpcReplies);
                await SayAsync(session, 37755);
                Assert.Equal(0, Equipment.HowMany(session, leatherCase));
                Assert.Equal(31256, session.State.OpenDialogueMessage);
                await NpcHandler.CloseAsync(session);
                await TalkAsync(session, 4414, 101717512);
                Assert.DoesNotContain(37729, session.State.LastNpcReplies);
            });

        private static async Task TalkingAs(Func<GameSession, Task> talk)
        {
            DatabaseManager.EnsureProgressionTables();
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            Npcs.Initialize();
            Clean();
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, 191105026, "HalfWayFixture");
                using var context = SessionContext.Push(pipe.Session);
                var state = pipe.Session.State;
                state.CharacterLevel = 200;
                state.Quests = new QuestLog(QuestEngine.Book!, () => state.CharacterLevel, () => state.MapId);
                await talk(pipe.Session);
            }
            finally { Clean(); }
        }

        private static void InHand(GameSession session, int quest, int upTo = 0, int step = 0)
        {
            var at = QuestEngine.Book!.Of(quest)!.Steps[step];
            var done = upTo == 0 ? Array.Empty<int>() : at.Objectives.Select(o => o.Id).TakeWhile(id => id != upTo).Append(upTo).ToArray();
            session.State.Quests!.Restore(quest, at.Id, string.Join(",", done), finished: false);
        }

        private static void Finish(GameSession session, int quest)
            => session.State.Quests!.Restore(quest, QuestEngine.Book!.Of(quest)!.Steps[^1].Id, "", finished: true);

        private static async Task TalkAsync(GameSession session, int npc, long map)
        {
            session.State.MapId = map;
            var spawn = Npcs.OnMap(map).First(one => one.NpcId == npc);
            await NpcHandler.InteractAsync(session, new Game.NpcGenericActionRequest(Npcs.Talk, map, checked((int)spawn.ContextualId)));
        }

        private static Task SayAsync(GameSession session, long reply)
            => NpcHandler.ReplyAsync(session, new Game.NpcDialogReplyRequest(checked((int)reply)));

        private static void Clean()
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c; DELETE FROM CharacterElements WHERE CharacterId = $c; DELETE FROM CharacterItems WHERE CharacterId = $c; DELETE FROM CharacterTalksLeft WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Character);
            try { command.ExecuteNonQuery(); } catch (Microsoft.Data.Sqlite.SqliteException) { }
        }
    }
}
