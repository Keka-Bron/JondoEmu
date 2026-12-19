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
using Xunit;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Content
{
    // Synthetic map-zero sessions share the global achievement broadcast registry.
    [CollectionDefinition("NpcDialogueFees", DisableParallelization = true)]
    public sealed class NpcDialogueFeesCollection { }

    /// <summary>
    /// End-to-end checks for dialogue replies that charge kamas through <see cref="NpcHandler.ReplyAsync"/>
    /// and for quest 1868's authored paid reply (Mulic Bere's 2000-kama ointment) and useless-fight reply
    /// (Imaguni partisan reply 33255).
    /// </summary>
    [Collection("NpcDialogueFees")]
    public sealed class DialogueReplyKamasTests
    {
        private const long Character = 8_900_100_761;
        private const int MarkedFeeNpc = 5596;
        private const long MarkedFeeLine = 41365;
        private const int MarkedFeeReply = 53866;
        private const long MarkedFeeNextLine = 41366;
        private const int MarkedFeeMark = -2156001;

        [Fact]
        public async Task An_unpaid_fee_reply_does_not_leave_its_mark()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            long character = Character;
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(character, character, 0);
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.Kamas = 9999;
                pipe.Session.State.OpenDialogueNpcId = MarkedFeeNpc;
                pipe.Session.State.OpenDialogueMapId = 0;
                pipe.Session.State.OpenDialogueMessage = MarkedFeeLine;

                await NpcHandler.ReplyAsync(pipe.Session, new Game.NpcDialogReplyRequest(MarkedFeeReply));

                Assert.Equal(9999, pipe.Session.State.Kamas);
                Assert.DoesNotContain(MarkedFeeMark, pipe.Session.State.ElementsUsed);
                Assert.Equal(0, pipe.Session.State.OpenDialogueNpcId);
                Assert.Equal(ConnectionProtocol.BuildInfoMessage(InfoMessages.Warning, InfoMessages.NotEnoughKamas),
                             await pipe.Next(Op.Lqn));
                await pipe.Next("kld");
                await pipe.Quiet();
            }
            finally
            {
                DatabaseManager.ForgetElements(character, MarkedFeeMark, MarkedFeeMark);
            }
        }

        [Fact]
        public async Task A_paid_fee_reply_deducts_kamas_records_its_mark_and_advances()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            long character = Character + 1;
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(character, character, 0);
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.Kamas = 10000;
                pipe.Session.State.OpenDialogueNpcId = MarkedFeeNpc;
                pipe.Session.State.OpenDialogueMapId = 0;
                pipe.Session.State.OpenDialogueMessage = MarkedFeeLine;

                await NpcHandler.ReplyAsync(pipe.Session, new Game.NpcDialogReplyRequest(MarkedFeeReply));

                Assert.Equal(0, pipe.Session.State.Kamas);
                Assert.Contains(MarkedFeeMark, pipe.Session.State.ElementsUsed);
                Assert.Equal(MarkedFeeNextLine, pipe.Session.State.OpenDialogueMessage);
                Assert.Equal(0, (await pipe.NextEvent<Game.KamasUpdateEvent>()).Quantity);
                var paid = await pipe.NextEvent<Game.TextInformationEvent>();
                Assert.Equal(Game.TextInformationType.TextInformationMessage, paid.MessageType);
                Assert.Equal(InfoMessages.KamasLost, paid.MessageId);
                Assert.Equal("10000", Assert.Single(paid.Parameters));
                await pipe.NextEvent<Game.NpcDialogQuestionEvent>();
                await pipe.Quiet();
            }
            finally
            {
                DatabaseManager.ForgetElements(character, MarkedFeeMark, MarkedFeeMark);
            }
        }

        [Fact]
        public async Task Mulic_Bere_ointment_reply_charges_2000_kamas_and_refuses_when_short()
        {
            if (!File.Exists(Paths.WorldDb)) return;

            var choice = NpcDialogues.For(365, 0)?.Line(27771)?.Choice(33327);
            Assert.NotNull(choice);
            Assert.Equal(2000, choice!.BuysPrice);
            Assert.Equal(18829, choice.Gives);
            Assert.Equal(12473, choice.Completes);

            await using (var shortPipe = await ClientPipe.OpenAsync(Character + 2, Character + 2, 0))
            {
                using var context = SessionContext.Push(shortPipe.Session);
                shortPipe.Session.State.Kamas = 1999;
                shortPipe.Session.State.OpenDialogueNpcId = 365;
                shortPipe.Session.State.OpenDialogueMapId = 0;
                shortPipe.Session.State.OpenDialogueMessage = 27771;

                await NpcHandler.ReplyAsync(shortPipe.Session, new Game.NpcDialogReplyRequest(33327));

                Assert.Equal(1999, shortPipe.Session.State.Kamas);
                Assert.Equal(0, shortPipe.Session.State.OpenDialogueNpcId);
                Assert.Equal(ConnectionProtocol.BuildInfoMessage(InfoMessages.Warning, InfoMessages.NotEnoughKamas),
                             await shortPipe.Next(Op.Lqn));
                await shortPipe.Next("kld");
                await shortPipe.Quiet();
            }

            await using (var paidPipe = await ClientPipe.OpenAsync(Character + 3, Character + 3, 0))
            {
                using var context = SessionContext.Push(paidPipe.Session);
                paidPipe.Session.State.Kamas = 2500;
                paidPipe.Session.State.OpenDialogueNpcId = 365;
                paidPipe.Session.State.OpenDialogueMapId = 0;
                paidPipe.Session.State.OpenDialogueMessage = 27771;

                await NpcHandler.ReplyAsync(paidPipe.Session, new Game.NpcDialogReplyRequest(33327));

                Assert.Equal(500, paidPipe.Session.State.Kamas);
                Assert.Equal(0, paidPipe.Session.State.OpenDialogueNpcId);
                Assert.Equal(ConnectionProtocol.BuildKamas(500), await paidPipe.Next(Op.Ivf));
                Assert.Equal(ConnectionProtocol.BuildSystemMessage(InfoMessages.KamasLost, "2000"),
                             await paidPipe.Next(Op.Lqn));
                await paidPipe.Next("kld");
                await paidPipe.Quiet();
            }
        }

        [Fact]
        public void Quest_1868_partisan_threat_reply_33255_is_offered_and_starts_solo_fight()
        {
            var tree = NpcDialogues.For(3914, 172098570);
            Assert.NotNull(tree);
            Assert.Equal(27705, tree!.Opening);

            var ask = tree.Line(27705)?.Choice(33257);
            Assert.NotNull(ask);
            Assert.Equal(27706, ask!.Next);

            var secondLine = tree.Line(27706);
            Assert.NotNull(secondLine);
            Assert.NotNull(secondLine!.Choice(33255));
            Assert.NotNull(secondLine.Choice(33256));

            var fight = NpcFights.For(3914, 172098570, 33255);
            Assert.NotNull(fight);
            Assert.True(fight!.Solo);
            Assert.True(fight.ByLevel);
            var monster = Assert.Single(fight.Monsters);
            Assert.Equal(4931, monster.Monster);
        }
    }
}
