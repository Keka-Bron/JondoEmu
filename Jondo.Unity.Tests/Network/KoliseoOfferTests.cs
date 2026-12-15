using System;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Network
{
    /// <summary>
    /// The match-found pop-up, against the bytes of the two captures.
    /// </summary>
    /// <remarks>
    /// Both are from the real server and of different modes, which is what allows comparing
    /// them: «koliseo completo con invitacion-koli 2vs2…» and «koliseo 3 vs 3 recibir mensaje
    /// aceptar koliseo-esperar timeout-comprobar sancion».
    /// </remarks>
    [Collection("MapManager")]
    public class KoliseoOfferTests
    {
        private static string Payload(GamePayload message)
        {
            var wire = new GameCodec();
            var bytes = wire.Encode(new(message, message is GameResponse ? 0 : null));
            return Convert.ToHexString(wire.ReadEnvelope(bytes).Content.Value.Span).ToLowerInvariant();
        }

        [Fact]
        public void El_cartel_lleva_el_plazo_en_segundos()
        {
            // «103b» in BOTH captures: f2 = 59. That they are seconds is said by the clock of the
            // 3 versus 3 one, where 60,014 ms pass between the pop-up and the expiry.
            Assert.Equal("103b", Payload(ArenaMessages.Offer()));
            Assert.Equal(59, KoliseoOffers.Segundos);
        }

        [Fact]
        public void El_acuse_de_aceptar_es_un_booleano()
        {
            // «1001» from the 2 versus 2 capture. The lth's field 2 is a bool, not an index:
            // the client's own schema says so, lth { bool gdak = 1; bool gdal = 2; }.
            Assert.Equal("1001", Payload(new ArenaFightAnswerResponse(true)));

            // And a proto3 false does not travel, so saying no is zero bytes.
            Assert.Empty(Payload(new ArenaFightAnswerResponse(false)));
        }

        [Fact]
        public void La_sancion_es_la_de_la_captura()
        {
            // «080110f703220a31373838323136393936»: f1 = 1, f2 = 503, and f4 the timestamp
            // in seconds AS A STRING — 1788216996.
            Assert.Equal("080110f703220a31373838323136393936",
                Payload(ArenaMessages.Sanction(1788216996L)));
        }

        [Fact]
        public void Reintentar_castigado_dice_los_minutos()
        {
            // «0801108205220134»: f1 = 1, f2 = 642, f4 = «4».
            Assert.Equal("0801108205220134",
                Payload(ArenaMessages.StillBanned(4)));
        }

        [Fact]
        public void Una_oferta_solo_arranca_cuando_han_dicho_que_si_todos()
        {
            KoliseoOffers.ForgetEverything();
            var oferta = KoliseoOffers.Open(1, 2, new long[] { 1, 2 }, new long[] { 3, 4 });

            Assert.False(KoliseoOffers.Accept(oferta, 1));
            Assert.False(KoliseoOffers.Accept(oferta, 2));
            Assert.False(KoliseoOffers.Accept(oferta, 3));
            Assert.True(KoliseoOffers.Accept(oferta, 4));

            // And once closed, a yes arriving late does not start it again.
            Assert.False(KoliseoOffers.Accept(oferta, 4));
        }

        [Fact]
        public void El_vencimiento_no_pisa_una_aceptacion_que_llego_por_los_pelos()
        {
            KoliseoOffers.ForgetEverything();
            var oferta = KoliseoOffers.Open(0, 1, new long[] { 7 }, new long[] { 8 });

            KoliseoOffers.Accept(oferta, 7);
            Assert.True(KoliseoOffers.Accept(oferta, 8));   // full: it stays closed

            // The clock arrives afterwards and has to find it closed, or it would set up the fight and
            // undo it at the same time.
            Assert.False(KoliseoOffers.Close(oferta));
        }

        [Fact]
        public void Quien_no_contesta_es_el_que_se_lleva_el_castigo()
        {
            KoliseoOffers.ForgetEverything();
            var oferta = KoliseoOffers.Open(2, 3, new long[] { 1, 2, 3 }, new long[] { 4, 5, 6 });

            KoliseoOffers.Accept(oferta, 1);
            KoliseoOffers.Accept(oferta, 4);

            Assert.Equal(new long[] { 2, 3, 5, 6 }, KoliseoOffers.WhoDidNotAnswer(oferta));
        }

        [Fact]
        public void Los_minutos_que_faltan_se_redondean_hacia_arriba()
        {
            KoliseoOffers.ForgetEverything();

            // Exactly five minutes: five are left, not four and a bit.
            KoliseoOffers.Ban(11, DateTime.UtcNow.AddMinutes(5));
            Assert.Equal(5, KoliseoOffers.MinutesLeft(11));

            // Three and a half minutes read as four, which is what the capture shows.
            KoliseoOffers.Ban(12, DateTime.UtcNow.AddSeconds(210));
            Assert.Equal(4, KoliseoOffers.MinutesLeft(12));

            // And an expired penalty is not a penalty.
            KoliseoOffers.Ban(13, DateTime.UtcNow.AddSeconds(-1));
            Assert.Equal(0, KoliseoOffers.MinutesLeft(13));
            Assert.Null(KoliseoOffers.BannedUntil(13));
        }

        [Fact]
        public void Both_players_share_the_active_offer_until_it_closes()
        {
            KoliseoOffers.ForgetEverything();
            var offer = KoliseoOffers.Open(2, 1, [21], [22]);
            Assert.Same(offer, KoliseoOffers.Of(21));
            Assert.Same(offer, KoliseoOffers.Of(22));
            Assert.True(KoliseoOffers.Close(offer));
            Assert.Null(KoliseoOffers.Of(21));
            Assert.Null(KoliseoOffers.Of(22));
        }
    }
}
