using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// A reply that charges kamas with nothing to hand over («buyPrice» without «buyItem»): Karon
    /// le Trépasseur's 4444 kamas to board his junk in «Jusqu'à leur dernier soupir». Paid, the
    /// client is sent the new purse and «Has perdido 4444 kamas.»; short, nothing is taken and the
    /// client is told it cannot pay. And a reply that kills («dies»), read and written back.
    /// </summary>
    [Collection("NpcDialogueFees")]
    public sealed class DialogueFeeTests
    {
        private const long Character = 8_900_100_701;
        private const long Map = 207094272;
        private static readonly DialogueChoice Fee = new() { Reply = 55665, BuysPrice = 4444 };

        [Fact]
        public async Task A_fee_reply_charges_and_notifies_the_explicit_buyer_even_when_another_session_is_bound()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map);
            var other = GameSession.SinSocket();
            other.State.Kamas = 42;
            using var context = SessionContext.Push(other);
            pipe.Session.State.Kamas = 5000;

            Assert.True(await NpcHandler.ComprarAsync(pipe.Session, Fee));

            Assert.Equal(556, pipe.Session.State.Kamas);
            Assert.Equal(42, other.State.Kamas);
            Assert.Same(other, SessionContext.Actual);
            Assert.Equal(ConnectionProtocol.BuildKamas(556), await pipe.Next(Op.Ivf));
            Assert.Equal(ConnectionProtocol.BuildSystemMessage(InfoMessages.KamasLost, "4444"), await pipe.Next(Op.Lqn));
            await pipe.Quiet();
        }

        [Fact]
        public async Task A_fee_reply_is_refused_when_the_kamas_are_short()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            await using var pipe = await ClientPipe.OpenAsync(Character + 1, Character + 1, Map);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.Kamas = 4443;

            Assert.False(await NpcHandler.ComprarAsync(pipe.Session, Fee));

            Assert.Equal(4443, pipe.Session.State.Kamas);
            Assert.Equal(ConnectionProtocol.BuildInfoMessage(InfoMessages.Warning, InfoMessages.NotEnoughKamas),
                         await pipe.Next(Op.Lqn));
            await pipe.Quiet();
        }

        [Fact]
        public void The_fee_and_the_death_are_read_and_written_back()
        {
            const string tree = @"{ ""dialogues"": [ {
                ""npc"": 5824, ""map"": 207094272, ""opening"": 42744,
                ""lines"": [
                  { ""message"": 42744, ""choices"": [
                    { ""reply"": 55665, ""buyPrice"": 4444, ""refused"": 42743 },
                    { ""reply"": 55667, ""next"": 42745 } ] },
                  { ""message"": 42745, ""choices"": [
                    { ""reply"": 55669, ""dies"": true } ] } ] } ] }";
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, tree);
                var read = NpcDialogueContent.Load(path).Rows.Single().Value.Value;
                NpcDialogueContent.Save(path, new[] { read });
                var again = NpcDialogueContent.Load(path).Rows.Single().Value.Value;

                var pay = again.Lines.Single(l => l.Message == 42744).Choices[0];
                Assert.Equal(4444, pay.BuysPrice);
                Assert.Equal(0, pay.BuysItem);
                Assert.Equal(42743, pay.RefusedNext);
                Assert.False(pay.Dies);
                Assert.True(again.Lines.Single(l => l.Message == 42745).Choices.Single().Dies);
                Assert.Empty(again.Lines.SelectMany(l => l.Choices).SelectMany(c => c.ExtensionFields.Keys));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
