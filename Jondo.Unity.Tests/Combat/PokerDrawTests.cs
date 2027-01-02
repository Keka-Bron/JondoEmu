using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Ecaflip's poker: what is drawn, and when nothing is. By the client's rows a random draw (29746) is one of
    /// sixteen cards, each with the same share, and the one that is already in the hand is not drawn: it gives an AP
    /// instead. So with one, two or three cards in the hand, one draw in sixteen, two or three bring no card.
    /// </summary>
    [Collection("MapManager")]
    public class PokerDrawTests
    {
        private const int GoodDraw = 12843, HeadsOrTails = 12841, JackOfDiamonds = 5452, FullHand = 5464, GivesAp = 120;
        private static readonly int[] Cards = [5440, 5442, 5443, 5457, 5444, 5446, 5447, 5458, 5448, 5450, 5451, 5459, 5452, 5454, 5455, 5460];

        private static (FightInstance Fight, Fighter Ecaflip, Fighter Enemy) Table()
        {
            var ecaflip = new Fighter
            {
                Id = 9_970_399, Name = "E", Level = 200, MaxHP = 3000, CurrentHP = 3000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 6,
            };
            var enemy = new Fighter
            {
                Id = -1, Name = "M", IsMonster = true, Level = 50, MaxHP = 90_000, CurrentHP = 90_000,
                MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, MonsterId = 494,
            };
            // A board of its own, with no ground data.
            var fight = new FightInstance(4106, 990_004_199);
            fight.AddPlayer(ecaflip);
            fight.AddMonster(enemy);
            (ecaflip.CellId, enemy.CellId) = (300, 301);
            return (fight, ecaflip, enemy);
        }

        private static int[] Hand(Fighter ecaflip) => Cards.Where(ecaflip.Buffs.TieneEstado).ToArray();

        /// <summary>Casts a spell, and says how many AP it gives its caster.</summary>
        private static int Cast(FightInstance fight, Fighter caster, int spell, int grade, Fighter target, bool critical = false)
            => EffectEngine.Resolver(fight, caster, spell, grade, target, EffectEngine.AlLanzar, fight.RoundNumber,
                                     celdaApuntada: target.CellId, critico: critical)
                           .Where(o => o.Efecto.EffectId == GivesAp && o.Sobre == caster).Sum(o => Math.Abs(o.Cuanto));

        /// <summary>The die that picks the n-th of the sixteen cards.</summary>
        private static void Pick(int card) => EffectEngine.DadoDelSorteo = () => (card + 0.5) / Cards.Length;

        [Theory]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(3, false)]
        [InlineData(3, true)]
        public void Good_Draw_misses_only_the_cards_already_in_the_hand_and_pays_an_ap_for_them(int grade, bool critical)
        {
            try
            {
                for (int held = 0; held <= 4; held++)
                    for (int card = 0; card < Cards.Length; card++)
                    {
                        var (fight, ecaflip, _) = Table();
                        for (int i = 0; i < held; i++)
                        {
                            Pick(i);
                            Cast(fight, ecaflip, GoodDraw, grade, ecaflip, critical);
                        }
                        Assert.Equal(Cards.Take(held), Hand(ecaflip));
                        Assert.Equal(held == 4, ecaflip.Buffs.TieneEstado(FullHand));

                        Pick(card);
                        int ap = Cast(fight, ecaflip, GoodDraw, grade, ecaflip, critical);
                        // A full hand is played first, and then whatever comes is drawn.
                        bool nothing = held < 4 && card < held;
                        Assert.Equal(held == 4 ? [Cards[card]] : Cards.Take(held).Append(Cards[card]).Distinct(), Hand(ecaflip));
                        Assert.Equal(nothing ? 2 : 1, ap);
                    }
            }
            finally { EffectEngine.DadoDelSorteoPorDefecto(); }
        }

        /// <summary>The same with the fight's own dice, over some hundreds of casts from each hand.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void Hundreds_of_draws_miss_as_often_as_the_client_s_shares_say(int held)
        {
            const int casts = 800;
            int missed = 0;
            for (int i = 0; i < casts; i++)
            {
                var (fight, ecaflip, _) = Table();
                while (Hand(ecaflip).Length < held) Cast(fight, ecaflip, GoodDraw, 3, ecaflip);
                Cast(fight, ecaflip, GoodDraw, 3, ecaflip);
                if (Hand(ecaflip).Length == held) missed++;
            }
            double share = held / 16.0, spread = Math.Sqrt(casts * share * (1 - share));
            Assert.InRange(missed, casts * share - 5 * spread, casts * share + 5 * spread);
        }

        /// <summary>
        /// Heads or Tails draws one card and no other, the Jack of Diamonds (29679, with the mask «e5452,e5464»): not
        /// while it is in the hand already, and not into a full hand.
        /// </summary>
        [Theory]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(3, false)]
        [InlineData(3, true)]
        public void Heads_or_Tails_draws_the_jack_of_diamonds_unless_it_is_held(int grade, bool critical)
        {
            var (fight, ecaflip, enemy) = Table();
            for (int cast = 0; cast < 3; cast++)
            {
                Cast(fight, ecaflip, HeadsOrTails, grade, enemy, critical);
                Assert.Equal([JackOfDiamonds], Hand(ecaflip));
            }
        }
    }
}
