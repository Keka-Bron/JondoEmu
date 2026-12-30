using System.Collections.Generic;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Spells whose first rows take off the state their blows ask for: the game picks whom every row
    /// reaches as the cast lands, so the blow still finds it. Strengthstorm (13121) marks its target
    /// (590, then 591 after a second cast on the same enemy) and hits the marked one again when it is
    /// cast on somebody else, harder with 591; Flecha Voraz (32446) hits harder with each cast on the
    /// same enemy; a Drala's mark (3042) hits by the mark it puts and takes off.
    /// </summary>
    public class StatesAsTheCastLandsTests
    {
        private const int Strengthstorm = 13121, FlechaVoraz = 32446, MarcaDeAiredala = 3042;

        private static Fighter One(long id, int breed = 0) => new()
        {
            Id = id, Breed = breed, MaxHP = 9000, CurrentHP = 9000, Level = 200,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
        };

        private sealed record Table(FightInstance Fight, Fighter Caster, Fighter A, Fighter B, Fighter Ally);

        private static Table Board()
        {
            var fight = new FightInstance(1, 1);
            Fighter caster = One(1, 8), ally = One(2, 8), a = One(-1), b = One(-2);
            fight.AddPlayer(caster); fight.AddPlayer(ally); fight.AddOpponent(a); fight.AddOpponent(b);
            caster.CellId = 300; ally.CellId = 330; a.CellId = 303; b.CellId = 272;
            return new Table(fight, caster, a, b, ally);
        }

        /// <summary>One cast, and what A, B and the ally lost to it.</summary>
        private static async Task<(int A, int B, int Ally)> Cast(Table t, int spell, Fighter on, int grade, bool critical = false)
        {
            int a = t.A.CurrentHP, b = t.B.CurrentHP, ally = t.Ally.CurrentHP;
            await FightHandler.CastEffectsAsync(null, t.Fight, t.Caster, spell, grade, on, on.CellId, critical,
                                                EffectEngine.EfectosSorteados(spell, grade, critical));
            return (a - t.A.CurrentHP, b - t.B.CurrentHP, ally - t.Ally.CurrentHP);
        }

        public static IEnumerable<object[]> GradesAndCriticals()
        {
            for (int grade = 1; grade <= 3; grade++) { yield return new object[] { grade, false }; yield return new object[] { grade, true }; }
        }

        [Theory, MemberData(nameof(GradesAndCriticals))]
        public async Task Strengthstorm_on_another_enemy_hits_the_first_one_too(int grade, bool critical)
        {
            var t = Board();
            var first = await Cast(t, Strengthstorm, t.A, grade, critical);
            Assert.True(first.A > 0 && first.B == 0, $"first cast: {first}");
            var second = await Cast(t, Strengthstorm, t.B, grade, critical);
            Assert.True(second.A > 0 && second.B > 0, $"second cast: {second}");
            // The mark has gone over to B: back on A, both again; and never the ally.
            var third = await Cast(t, Strengthstorm, t.A, grade, critical);
            Assert.True(third.A > 0 && third.B > 0, $"third cast: {third}");
            Assert.Equal(9000, t.Ally.CurrentHP);
        }

        [Theory, MemberData(nameof(GradesAndCriticals))]
        public async Task Strengthstorm_rebounds_harder_after_two_casts_on_the_same_enemy(int grade, bool critical)
        {
            var t = Board();
            await Cast(t, Strengthstorm, t.A, grade, critical);
            var second = await Cast(t, Strengthstorm, t.A, grade, critical);
            var other = await Cast(t, Strengthstorm, t.B, grade, critical);
            Assert.True(second.A > 0 && other.A > second.A && other.A > other.B, $"twice on A {second}, then on B {other}");
        }

        [Fact]
        public async Task Strengthstorm_rebounds_from_an_ally_far_away_and_off_an_unseen_enemy_but_not_from_the_dead()
        {
            // The spell is cast on an ally too («g,A»), and the first enemy is hit wherever he went.
            var t = Board();
            await Cast(t, Strengthstorm, t.A, 3);
            t.A.CellId = 5;
            var onAlly = await Cast(t, Strengthstorm, t.Ally, 3);
            Assert.True(onAlly.A > 0 && onAlly.Ally > 0, $"on the ally: {onAlly}");
            // The ally is given no mark, and the enemy's is spent: nobody but B now.
            var after = await Cast(t, Strengthstorm, t.B, 3);
            Assert.True(after.A == 0 && after.B > 0, $"after the ally: {after}");

            t = Board();
            await Cast(t, Strengthstorm, t.A, 3);
            t.A.Buffs.Poner(new Buff { EffectId = Jondo.Unity.World.Combat.EffectSupport.Visibility, Quien = t.A.Id, CaducaEnRonda = 99 }, () => 1);
            Assert.True(MonsterTactics.IsInvisible(t.A));
            Assert.True((await Cast(t, Strengthstorm, t.B, 3)).A > 0, "an unseen first target was not hit");

            t = Board();
            await Cast(t, Strengthstorm, t.A, 3);
            t.A.CurrentHP = 0;
            var dead = await Cast(t, Strengthstorm, t.B, 3);
            Assert.True(dead.B > 0 && t.A.CurrentHP == 0, $"with A dead: {dead}");
        }

        [Theory, InlineData(1, false), InlineData(1, true), InlineData(2, false), InlineData(2, true)]
        public async Task Flecha_Voraz_takes_more_with_each_cast_on_the_same_enemy_and_rebounds(int grade, bool critical)
        {
            var t = Board();
            int first = (await Cast(t, FlechaVoraz, t.A, grade, critical)).A;
            int second = (await Cast(t, FlechaVoraz, t.A, grade, critical)).A;
            int third = (await Cast(t, FlechaVoraz, t.A, grade, critical)).A;
            Assert.True(first > 0 && second > first && third > second, $"{first}, {second}, {third}");
            var other = await Cast(t, FlechaVoraz, t.B, grade, critical);
            Assert.True(other.A > 0 && other.B > 0, $"on the other: {other}");
        }

        [Fact]
        public async Task A_monsters_mark_hits_by_the_state_it_puts_and_takes_off_in_its_own_order()
        {
            var t = Board();
            t.Caster.IsMonster = true; t.Caster.MonsterId = 494;
            var lost = new List<int>();
            for (int cast = 0; cast < 3; cast++)
            {
                int before = t.A.CurrentHP;
                await FightHandler.LanzarPorOrdenAsync(null, t.Fight, t.Caster, MarcaDeAiredala, 1, t.A, t.A.CellId,
                    EffectEngine.AlLanzar, EffectEngine.EfectosSorteados(MarcaDeAiredala, 1, false));
                lost.Add(before - t.A.CurrentHP);
            }
            // «6 to 10» without a mark, «9 to 13» with the first, «13 to 17» with the second.
            Assert.True(lost[0] is >= 6 and <= 10 && lost[1] is >= 9 and <= 13 && lost[2] is >= 13 and <= 17, string.Join(", ", lost));
        }
    }
}
