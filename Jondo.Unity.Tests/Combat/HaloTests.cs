using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The halos and counters of client 3.8 (a Beliade's belaura) read off a fighter's rows the way
    /// the client reads them (its EntityHaloInfo), and the conditions and triggers that ask about them.
    /// </summary>
    public class HaloTests
    {
        private static Fighter Person(long id, int team, int cell) => new()
        {
            Id = id, TeamId = team, CellId = cell, MaxHP = 2000, CurrentHP = 2000, Level = 200,
            MaxAP = 8, CurrentAP = 8, MaxMP = 4, CurrentMP = 4,
        };

        private static int _uid;

        private static Buff Row(Fighter on, int effect, int dice, int side, int value, long caster, int spell = 33262)
            => on.Buffs.Poner(new Buff
            {
                EffectId = effect, EffectUid = ++_uid, MaxStacks = -1, Quien = caster, HechizoOrigen = spell, NivelOrigen = 1,
                CaducaEnRonda = -1, Dado = dice, Cara = side, Valor = value,
            }, () => ++_uid);

        [Fact]
        public void A_halo_is_on_with_its_shape_and_its_highest_status_counts()
        {
            var beliade = Person(1, 0, 300);
            Row(beliade, Halos.Shape, 13, 1, 0, beliade.Id);
            Assert.Equal(new Halos.Halo(13, 1, 1), Assert.Single(Halos.Of(beliade.Buffs, 1)));

            // Her size set to 4 (shape index 3), whatever the 403 said.
            Row(beliade, Halos.SetShape, 13, 3, 0, beliade.Id, 33268);
            Assert.Equal(3, Assert.Single(Halos.Of(beliade.Buffs, 1)).ShapeIndex);

            // Handed over (Discordia): off on her, and on again with a 408.
            var off = Row(beliade, Halos.Off, 13, 0, 0, beliade.Id, 33268);
            Assert.Empty(Halos.Of(beliade.Buffs, 1));
            Row(beliade, Halos.On, 13, 0, 0, beliade.Id, 33268);
            Assert.Single(Halos.Of(beliade.Buffs, 1));

            // Another caster's halo of the same number is another halo.
            Row(beliade, Halos.Shape, 13, 0, 0, 2);
            Assert.Equal(2, Halos.Of(beliade.Buffs, 1).Count);
            Assert.NotNull(off);
        }

        /// <summary>
        /// The client keeps a halo's highest status (403 = 1, 404 = 2, 408 = 3, 409 = 4), not its last
        /// row: a 403 after a 404 leaves it off at both ends, and only the 404 going or a 408 brings it
        /// back. Read as the last row, the server had it on while the client drew nothing.
        /// </summary>
        [Fact]
        public void After_a_404_only_a_408_or_the_404_going_switches_the_halo_back_on()
        {
            var beliade = Person(1, 0, 300);
            Row(beliade, Halos.Shape, 14, 1, 0, beliade.Id, 33264);
            var off = Row(beliade, Halos.Off, 14, 0, 0, beliade.Id, 33268);
            Row(beliade, Halos.Shape, 14, 1, 0, beliade.Id, 33264);
            Assert.Empty(Halos.Of(beliade.Buffs, 1));

            beliade.Buffs.QuitarFila(off);
            Assert.Equal(new Halos.Halo(14, 1, 1), Assert.Single(Halos.Of(beliade.Buffs, 1)));

            // Held (409) beats on again (408), whichever came first.
            var held = Row(beliade, Halos.Held, 14, 0, 0, beliade.Id, 33268);
            Row(beliade, Halos.On, 14, 0, 0, beliade.Id, 33268);
            Assert.Empty(Halos.Of(beliade.Buffs, 1));
            beliade.Buffs.QuitarFila(held);
            Assert.Single(Halos.Of(beliade.Buffs, 1));
        }

        /// <summary>
        /// A 403 or a 404 counts only in force (the client's ebs.vkj): one still waiting for its round
        /// neither draws nor switches off. Each 403 in force draws its own zone, and a 434 sets the
        /// shape of all of them.
        /// </summary>
        [Fact]
        public void Only_rows_in_force_switch_a_halo_and_each_403_has_its_zone()
        {
            var beliade = Person(1, 0, 300);
            Row(beliade, Halos.Shape, 14, 1, 0, beliade.Id, 33264);
            var waiting = Row(beliade, Halos.Off, 14, 0, 0, beliade.Id, 33268);
            waiting.EmpiezaEnRonda = 3;
            Assert.Single(Halos.Of(beliade.Buffs, 1));
            Assert.Empty(Halos.Of(beliade.Buffs, 3));
            beliade.Buffs.QuitarFila(waiting);

            var later = Row(beliade, Halos.Shape, 14, 2, 0, beliade.Id, 33268);
            later.EmpiezaEnRonda = 3;
            Assert.Equal(new[] { 1 }, Halos.Of(beliade.Buffs, 1).Select(h => h.ShapeIndex));
            Assert.Equal(new[] { 1, 2 }, Halos.Of(beliade.Buffs, 3).Select(h => h.ShapeIndex));

            Row(beliade, Halos.SetShape, 14, 0, 0, beliade.Id, 33268);
            Assert.Equal(new Halos.Halo(14, 1, 0), Assert.Single(Halos.Of(beliade.Buffs, 3)));
        }

        /// <summary>
        /// The client draws a belaura and counts a counter only off rows in force; a row of the
        /// hidden family (7) is one still waiting for its trigger, and it skips it.
        /// </summary>
        [Theory]
        [InlineData(403)]
        [InlineData(404)]
        [InlineData(408)]
        [InlineData(409)]
        [InlineData(432)]
        [InlineData(433)]
        [InlineData(434)]
        [InlineData(4070)]
        [InlineData(4071)]
        [InlineData(4072)]
        [InlineData(4073)]
        public void Halo_and_counter_rows_travel_in_force(int effect)
            => Assert.Equal(0, FightProtocol.FamiliaDelEmbrujo(effect, 0, 0));

        [Fact]
        public void Other_rows_with_no_boost_keep_the_hidden_family()
        {
            Assert.Equal(FightProtocol.HiddenFamily, FightProtocol.FamiliaDelEmbrujo(1160, 0, 0));
            Assert.Equal(2, FightProtocol.FamiliaDelEmbrujo(950, 0, 0));
        }

        [Fact]
        public void A_counter_starts_where_it_opens_and_stays_within_its_bounds()
        {
            var beliade = Person(1, 0, 300);
            var opened = Row(beliade, Counters.Open, 2, 1, 4, beliade.Id, 33276);
            Assert.Equal(2, Counters.Of(beliade.Buffs, 33276, 1));
            Assert.Null(Counters.Of(beliade.Buffs, 33277, 1));

            Assert.Equal(3, Counters.After(opened, 2, Counters.Add, 0, 1));
            Assert.Equal(4, Counters.After(opened, 4, Counters.Add, 0, 1));
            Assert.Equal(1, Counters.After(opened, 1, Counters.Take, 0, 3));
            // Extensión's 4073 33276/0/1: to its top. Its 33276/8: back to where it started.
            Assert.Equal(4, Counters.After(opened, 1, Counters.Reset, 0, 1));
            Assert.Equal(1, Counters.After(opened, 3, Counters.Reset, 1, 0));
            Assert.Equal(2, Counters.After(opened, 4, Counters.Reset, 0, 0));

            // The sum so far is one row, and the value reads through it.
            Row(beliade, Counters.Add, 33276, 0, 1, beliade.Id, 33234);
            Assert.Equal(3, Counters.Of(beliade.Buffs, 33276, 1));

            // A counter written with no bounds (33277: allies in the belaura) goes from -10000 to 10000.
            var unbounded = Row(beliade, Counters.Open, 0, 0, 0, beliade.Id, 33277);
            Assert.Equal(-3, Counters.After(unbounded, 0, Counters.Take, 0, 3));
        }

        [Fact]
        public void The_conditions_read_halos_and_counters_of_the_caster_and_of_the_target()
        {
            var fight = new FightInstance(1, 1);
            var beliade = Person(1, 0, 300);
            var enemy = Person(-2, 1, 301);
            fight.AddPlayer(beliade); fight.AddOpponent(enemy);
            Row(beliade, Counters.Open, 2, 1, 4, beliade.Id, 33276);
            Row(enemy, Halos.Shape, 12, 0, 0, beliade.Id);
            fight.HasHalosOrCounters = true;

            Assert.True(SpellHalos.CasterMeets(fight, beliade, "a,A,*Ct33276=2"));
            Assert.False(SpellHalos.CasterMeets(fight, beliade, "a,*Ct33276>2"));
            Assert.True(SpellHalos.CasterMeets(fight, beliade, "*ct33408"));
            Assert.False(SpellHalos.CasterMeets(fight, beliade, "*Ct33408"));
            // Not the caster's to answer: a condition of the target's.
            Assert.True(SpellHalos.CasterMeets(fight, beliade, "A,HCH{11,12}"));

            Assert.True(SpellHalos.TargetMeets(fight, beliade, enemy, "A,HCH{11,12}"));
            Assert.False(SpellHalos.TargetMeets(fight, beliade, enemy, "A,hch12"));
            Assert.False(SpellHalos.TargetMeets(fight, enemy, enemy, "A,HCH12"));

            // Without a halos table (client 3.6) nobody stands in any.
            Assert.False(SpellHalos.TargetMeets(fight, beliade, beliade, "a,ICH12"));
        }

        [Theory]
        [InlineData("CTT33276>0", "CTT33276=2", true)]
        [InlineData("CTT33276>0", "CTT33276=0", false)]
        [InlineData("CTT33276=4", "CTT33276=4", true)]
        [InlineData("CTT33276>0", "CTT33277=2", false)]
        [InlineData("TB", "CTT33276=2", false)]
        public void A_counter_trigger_answers_by_its_comparison(string row, string wentOff, bool answers)
            => Assert.Equal(answers, SpellHalos.AnswersTheCounter(row, wentOff));

        [Theory]
        [InlineData("ICH{11", true)]
        [InlineData("16}", true)]
        [InlineData("*Ct33276=2", true)]
        [InlineData("ich11", true)]
        [InlineData("a", false)]
        [InlineData("E7288", false)]
        public void The_pieces_of_a_condition_are_known_as_such(string piece, bool isOne)
            => Assert.Equal(isOne, SpellHalos.IsPartOfACondition(piece));

        [Fact]
        public void A_lineage_level_comes_from_what_its_experience_reaches()
        {
            var lineage = new Lineages.Info(4, 21, "Aerafal", 6, 9894, 6272, [],
                [0, 253073, 4049173, 20498937, 64786764, 158170810],
                [new(1, 33267, 1, true, true), new(2, 33202, 1, false, false), new(3, 33202, 2, false, false)]);
            Assert.Equal(1, lineage.LevelAt(0));
            Assert.Equal(2, lineage.LevelAt(253073));
            Assert.Equal(6, lineage.LevelAt(999999999));
            Assert.Equal([(33267, 1)], Lineages.StartingAt(lineage, 3));
            Assert.Equal([(33202, 2)], Lineages.CastableAt(lineage, 3));
            Assert.Empty(Lineages.CastableAt(lineage, 1));
        }
    }
}
