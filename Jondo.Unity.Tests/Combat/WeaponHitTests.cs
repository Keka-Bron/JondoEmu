using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    public class WeaponHitTests
    {
        /// <summary>The weapon cast includes the hit count and caster, while a punch omits them.</summary>
        [Fact]
        public void A_weapon_blow_counts_its_hits_and_a_punch_does_not()
        {
            string Hex(Jondo.Unity.Server.Network.Pb pb) => System.Convert.ToHexString(pb.Build()).ToLowerInvariant();

            Assert.Equal("10ffffffffffffffffff01220910012099a4afb8c50130e701400150aaf801",
                         Hex(Jondo.Unity.Server.Network.FightProtocol.CastAt(53000000025, -1, 231, 0, 0, false,
                                                                             esteTurno: 1, arma: 31786)));
            Assert.Equal("10ffffffffffffffffff0130830240015000",
                         Hex(Jondo.Unity.Server.Network.FightProtocol.CastAt(53000000026, -1, 259, 0, 0, false)));
        }
    }
}
