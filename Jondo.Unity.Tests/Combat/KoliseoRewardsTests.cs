using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// What the winner of a koliseo is paid, against the capture's jyg.
    /// </summary>
    /// <remarks>
    /// The four entries of the jyg of «koliseo completo con invitacion-koli 2vs2», measured:
    ///
    ///   win      level 227  3,400 kamas  260 × 12736  2 × 34478  4,722,600 experience
    ///            level 290  2,800 kamas  230 × 12736  2 × 34478  7,496,344 experience
    ///   lose     level 354 and level 447, empty loot and no experience earned
    ///
    /// No formula comes out of two winners, so the kamas and the coins are constants and the
    /// experience is a part of the level's band. What these tests pin is that the
    /// constants stay the measured ones and that the experience keeps falling where it fell at the two
    /// points there are: between 6 % and 7.3 % of the band.
    /// </remarks>
    public class KoliseoRewardsTests
    {
        [Fact]
        public void Estimates_are_bounded_and_overrides_win()
        {
            Assert.Equal(196, KoliseoRewards.Estimate(0, -1).Tokens);
            Assert.Equal(new KoliseoRewards.Payout(), KoliseoRewards.Estimate(1, -1));
            Assert.Equal(184, KoliseoRewards.Estimate(0, 0).Tokens);
            Assert.Equal(230, KoliseoRewards.Estimate(1, 0).Tokens);
            Assert.Equal(260, KoliseoRewards.Estimate(1, 25).Tokens);
            Assert.Equal(312, KoliseoRewards.Estimate(2, 25).Tokens);
            Assert.Equal(722, KoliseoRewards.Estimate(2, 25).XpBasisPoints);
            Assert.Equal(3, KoliseoRewards.Estimate(2, 10).Ovatons);
            var t = new System.Collections.Generic.Dictionary<string, KoliseoRewards.PayoutRow>
                { ["1:4"] = new() { Kamas = 1 } };
            Assert.Equal(1, KoliseoRewards.Resolve(t, 1, 4, true).Kamas);
            Assert.Equal(new KoliseoRewards.Payout(), KoliseoRewards.Resolve(t, 3, 4, true));
        }

        [Fact]
        public void Partial_rows_inherit_the_mode_then_the_wildcard_and_preserve_explicit_zero()
        {
            var settings = ServerSettings.Read("""
                {"KoliseoPayouts":{"0:*":{"Kamas":42},"0:-1":{"Tokens":0},"2:*":{"Tokens":123}}}
                """);
            var rows = settings.KoliseoPayouts;
            var solo = KoliseoRewards.Estimate(0, -1) with { Kamas = 42, Tokens = 0 };
            Assert.Equal(solo, KoliseoRewards.Resolve(rows, 0, -1, true));
            var trio = KoliseoRewards.Estimate(2, -1) with { Tokens = 123 };
            Assert.Equal(trio, KoliseoRewards.Resolve(rows, 2, -1, true));
            Assert.Equal(new KoliseoRewards.Payout { Tokens = 123 }, KoliseoRewards.Resolve(rows, 2, -1));
            var saved = System.Text.Json.JsonSerializer.Serialize(new { KoliseoPayouts = rows });
            Assert.Equal(solo, KoliseoRewards.Resolve(ServerSettings.Read(saved).KoliseoPayouts, 0, -1, true));
        }

        [Fact]
        public void Configuration_reads_a_placement_row_without_changing_other_modes()
        {
            var settings = ServerSettings.Read("""
                {"KoliseoPayouts":{"0:-1":{"Tokens":100,"Kamas":1230,"Ovatons":0,"XpBasisPoints":0}}}
                """);
            var row = KoliseoRewards.Resolve(settings.KoliseoPayouts, 0, -1);
            Assert.Equal(100, row.Tokens);
            Assert.Equal(1230, row.Kamas);
            Assert.Equal(0, row.Ovatons);
            Assert.Equal(0, row.XpBasisPoints);
            Assert.Equal(new KoliseoRewards.Payout(), KoliseoRewards.Resolve(settings.KoliseoPayouts, 1, -1));
        }

        [Fact]
        public void Payouts_are_scoped_by_mode_then_league_with_safe_defaults()
        {
            var t = new System.Collections.Generic.Dictionary<string, KoliseoRewards.PayoutRow>
            {
                ["1:*"] = new() { Tokens = 99 },
                ["1:4"] = new() { Kamas = 3, Tokens = 0, Ovatons = 0, XpBasisPoints = 0 },
                ["1:5"] = new() { Tokens = -1 },
                ["3:*"] = new() { Tokens = 1 }
            };
            Assert.Equal(99, KoliseoRewards.Resolve(t, 1, -1).Tokens);
            Assert.Equal(new KoliseoRewards.Payout { Kamas = 3, Tokens = 0, Ovatons = 0, XpBasisPoints = 0 },
                KoliseoRewards.Resolve(t, 1, 4));
            Assert.Equal(99, KoliseoRewards.Resolve(t, 1, 5).Tokens);
            Assert.Equal(new KoliseoRewards.Payout(), KoliseoRewards.Resolve(t, 2, 4));
            Assert.Equal(new KoliseoRewards.Payout(), KoliseoRewards.Resolve(t, 3, 4));
            Assert.Equal(0, KoliseoRewards.Experiencia(120, 0));
        }

        [Fact]
        public void Las_monedas_son_las_de_la_captura()
        {
            Assert.Equal(12736, KoliseoRewards.Kolicha);
            Assert.Equal(34478, KoliseoRewards.Vitoricha);

            var botin = KoliseoRewards.Botin();
            Assert.Equal(KoliseoRewards.KolichasPorVictoria, botin[KoliseoRewards.Kolicha]);
            Assert.Equal(2, botin[KoliseoRewards.Vitoricha]);

            // The measured kolichas are 260 and 230; the constant has to stay between the two.
            Assert.InRange(KoliseoRewards.KolichasPorVictoria, 230, 260);
            Assert.InRange(KoliseoRewards.KamasPorVictoria, 2800, 3400);
        }

        [Theory]
        [InlineData(227)]
        [InlineData(290)]
        [InlineData(1)]
        [InlineData(200)]
        public void La_experiencia_cae_donde_la_medida(int nivel)
        {
            // The table loads itself the first time it is asked, so here it no longer has to be
            // started: before it was needed, and starting it from here emptied it under
            // FightResultsTests, which reads it through FightProtocol and runs in parallel.
            long suelo = ExperienceTable.LevelFloor(nivel);
            long banda = ExperienceTable.NextLevelFloor(nivel) - suelo;
            Assert.True(banda > 0, $"level {nivel} has no band");

            long gana = KoliseoRewards.Experiencia(nivel);

            // 7.22 % and 6.12 % are the two measured points. Just the right margin is left around them.
            Assert.InRange(gana, banda * 60 / 10000, banda * 730 / 10000);
        }

        [Fact]
        public void Solo_el_koliseo_paga_kolichas()
        {
            Assert.True(FightRules.Koliseo.PagaElKoliseo);
            Assert.False(FightRules.Desafio.PagaElKoliseo);
            Assert.False(FightRules.ContraMonstruos.PagaElKoliseo);

            // And that does not make it hand out the monsters' tables: there are no monsters opposite.
            Assert.False(FightRules.Koliseo.ReparteBotin);
        }
    }
}
