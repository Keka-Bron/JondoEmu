using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Dreams' shop: the Rey Gob, who is an NPC and not a new protocol.
    /// </summary>
    /// <remarks>
    /// Measured in «sueño infinito largo». The fountain sends no message of its own: the player talks
    /// to npc 7850 like to anyone, and what he buys goes INSIDE the reply.
    ///
    ///   C->S iov  the npc, contextual -157447 on map 237783053
    ///   S->C ios  08c0d203 1204088b8305                  «¡REY GOB!» + one reply
    ///   C->S ioy  088b8305
    ///   S->C ios  08d4d403 120e088a83051a0308c51f1a0308c31f 1204088c8305
    ///   C->S ioy  088a8305
    ///   S->C kld  0801
    ///
    /// And that long reply is the key: f2 { f1: 82314, f3 { f1: 4037 }, f3 { f1: 4035 } }. The
    /// two f3 are numbers the client puts in its own text, «Multiplicar los puntos de
    /// sueño por 1,5».
    /// </remarks>
    [Collection("MapManager")]
    public class DreamShopTests
    {
        [Fact]
        public void El_rey_gob_ofrece_lo_que_dice_la_captura()
        {
            Npcs.Initialize();

            var charla = NpcDialogues.For(Dreams.ReyGob, 0);
            Assert.NotNull(charla);
            Assert.Equal(59712, charla!.Opening);

            // One greets, and that leads to the sentence that offers.
            var saludo = charla.Line(59712);
            Assert.NotNull(saludo);
            Assert.Equal(59988, Assert.Single(saludo!.Choices).Next);

            var oferta = charla.Line(59988);
            Assert.NotNull(oferta);
            Assert.Equal(2, oferta!.Choices.Count);

            // «Multiplicar los puntos de sueño por 1,5», with its two parameters.
            var bono = oferta.Choice(82314);
            Assert.NotNull(bono);
            Assert.Equal(150, bono!.DreamPointsPercent);
            Assert.Equal(new long[] { 4037, 4035 }, bono.Parameters.ToArray());

            // And «Huir», which does nothing.
            var huir = oferta.Choice(82316);
            Assert.NotNull(huir);
            Assert.Equal(0, huir!.DreamPointsPercent);
        }

        [Fact]
        public async Task El_ios_lleva_los_parametros_de_la_respuesta()
        {
            // The capture's exact shape: f2 { f1: 82314, f3 { f1: 4037 }, f3 { f1: 4035 } }.
            var parametros = new System.Collections.Generic.Dictionary<long, System.Collections.Generic.IReadOnlyList<long>>
            {
                [82314] = new long[] { 4037, 4035 },
            };

            var capture = new EventCapture();
            await NpcHandler.SendQuestionAsync(capture.Session, 59988, [82314, 82316], parametros);
            var question = capture.Single<NpcDialogQuestionEvent>();
            Assert.Empty(question.DialogParams);
            Assert.Equal(new[] { 82314, 82316 }, question.VisibleReplies.Select(r => r.ReplyId));
            Assert.Equal(new[] { 4037, 4035 }, question.VisibleReplies[0].Actions.Select(a => a.Id));
            Assert.Empty(question.VisibleReplies[1].Actions);
        }

        [Fact]
        public void La_tienda_esta_en_la_fuente_y_solo_alli()
        {
            // Corrected after measuring: the shop is not spread over the middle rows. The 529
            // rooms of rows 1, 2 and 3 are ALL fights, and the guide clinches it —the Favours do not
            // appear in the first palier—. The only room without a fight is the Fountain at the end.
            Interactives.Initialize();
            Dreams.OlvidarTodo();
            var s = Dreams.Crear(1, "Prueba", 200, 5, 100, 200);

            var fuente = Assert.Single(s.Salas, x => x.EsFuente);
            Assert.Empty(fuente.Miembros);
            Assert.Equal(s.Salas.Max(x => x.Fila), fuente.Fila);
        }
    }
}
