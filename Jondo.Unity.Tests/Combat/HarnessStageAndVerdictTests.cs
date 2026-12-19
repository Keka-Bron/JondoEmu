using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The test harness's stage and verdicts for client 3.8's Beliade: the cell a spell is staged
    /// from is on its lines (CastInLine, CastInDiagonal) and, when its rows ask for it, puts the target
    /// in the caster's belaura; a halo's and a counter's rows are told apart by the number they carry,
    /// and a row whose mask asks about halos or counters is conditional when it does not go off.
    /// </summary>
    public class HarnessStageAndVerdictTests
    {
        private const int Belaura = 14;
        private const int BelauraSize = 33276;

        private static int _uid;

        private static Fighter Person(long id, int team, int cell) => new()
        {
            Id = id, TeamId = team, CellId = cell, MaxHP = 2000, CurrentHP = 2000, Level = 200,
            MaxAP = 8, CurrentAP = 8, MaxMP = 4, CurrentMP = 4, IsMonster = id < 0,
        };

        private static Buff Row(Fighter on, int effect, int spell, long caster, int dice = 0, int side = 0, int value = 0)
            => on.Buffs.Poner(new Buff
            {
                EffectId = effect, EffectUid = ++_uid, MaxStacks = -1, Quien = caster, HechizoOrigen = spell, NivelOrigen = 1,
                CaducaEnRonda = -1, Dado = dice, Cara = side, Valor = value,
            }, () => ++_uid);

        /// <summary>An empty board (a map with no cells of its own: every one walkable) with the caster and his target.</summary>
        private static (FightInstance Fight, Fighter Me, Fighter Foe) Board(long fightId, int target)
        {
            var fight = new FightInstance(fightId, 990_021_000 + fightId % 1000);
            var me = Person(54_000_021_001 + fightId % 1000, 0, 40);
            var foe = Person(-2, 1, target);
            fight.AddPlayer(me);
            fight.AddOpponent(foe);
            return (fight, me, foe);
        }

        private static int Cell(int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        private static bool Straight(int a, int b)
        {
            var (ax, ay) = MapGeometry.CellToPoint(a);
            var (bx, by) = MapGeometry.CellToPoint(b);
            return ax == bx || ay == by;
        }

        /// <summary>The first three shapes of a belaura (datos/spell_halos.json "14": C1, C2, C3), round their bearer.</summary>
        private static bool Covers(Halos.Halo halo, int bearerCell, int cell)
            => MapGeometry.Distance(bearerCell, cell) <= halo.ShapeIndex + 1;

        [Fact]
        public void The_same_row_of_the_cell_numbering_is_a_diagonal_not_a_line()
        {
            // What the stage scored as "a line" (the same cell % 14, the same cell / 14): two of the
            // three are diagonals in Dofus coordinates, and a CastInLine spell is refused from them.
            Assert.False(SpellLevelFlags.OnItsLines(SpellLevelFlags.CastInLine, 301, 300));
            Assert.False(SpellLevelFlags.OnItsLines(SpellLevelFlags.CastInLine, 328, 300));
            Assert.True(SpellLevelFlags.OnItsLines(SpellLevelFlags.CastInDiagonal, 301, 300));
        }

        [Fact]
        public void A_line_spell_is_staged_on_its_lines()
        {
            var (fight, me, foe) = Board(1, 300);
            int best = ControlApi.StageCell(fight, me, 33211, SpellLevelFlags.CastInLine, foe.CellId, 1, 6, 3, _ => true, null);

            Assert.True(SpellLevelFlags.OnItsLines(SpellLevelFlags.CastInLine, best, foe.CellId), $"staged on {best}, off its lines");
            Assert.Equal(3, MapGeometry.Distance(best, foe.CellId));
        }

        [Fact]
        public void A_line_spell_stays_on_its_lines_when_none_of_them_is_free_at_three_cells()
        {
            var (fight, me, foe) = Board(2, 300);
            // Somebody on each of the four cells of its lines three cells away: a cell off them at
            // three would score best, and the engine refuses the cast from it.
            int id = -10;
            foreach (var (dx, dy) in new[] { (3, 0), (-3, 0), (0, 3), (0, -3) })
                fight.AddOpponent(Person(id--, 1, Cell(foe.CellId, dx, dy)));

            int best = ControlApi.StageCell(fight, me, 33224, SpellLevelFlags.CastInLine, foe.CellId, 1, 6, 3, _ => true, null);

            Assert.True(SpellLevelFlags.OnItsLines(SpellLevelFlags.CastInLine, best, foe.CellId), $"staged on {best}, off its lines");
            Assert.Equal(2, MapGeometry.Distance(best, foe.CellId));
        }

        [Fact]
        public void A_diagonal_spell_is_staged_on_a_diagonal_at_its_reach_as_the_cast_counts_it()
        {
            var (fight, me, foe) = Board(3, 300);
            // Three diagonal cells away: 6 by the walking distance, 3 for a CastInDiagonal cast.
            int best = ControlApi.StageCell(fight, me, 1, SpellLevelFlags.CastInDiagonal, foe.CellId, 1, 3, 3, _ => true, null);

            var (bx, by) = MapGeometry.CellToPoint(best);
            var (tx, ty) = MapGeometry.CellToPoint(foe.CellId);
            Assert.Equal(3, Math.Abs(bx - tx));
            Assert.Equal(3, Math.Abs(by - ty));
        }

        [Fact]
        public void A_spell_without_lines_is_still_staged_at_three_cells_on_a_straight_line()
        {
            // As before for every other spell: the wanted distance first, a straight line breaking the tie.
            var (fight, me, foe) = Board(4, 300);
            int best = ControlApi.StageCell(fight, me, 1, 0, foe.CellId, 1, 6, 3, _ => true, null);

            Assert.Equal(3, MapGeometry.Distance(best, foe.CellId));
            Assert.True(Straight(best, foe.CellId));
        }

        [Fact]
        public void A_spell_whose_rows_ask_for_the_belaura_puts_its_target_inside()
        {
            var (fight, me, foe) = Board(5, 300);
            Row(me, Halos.Shape, 33264, me.Id, Belaura, 1);   // a fresh belaura of size 2 (shape C2)
            var rows = new[]
            {
                new SpellEffect { EffectId = 97, TargetMask = "A" },
                new SpellEffect { EffectId = 1079, TargetMask = "A,ICH{11,12,13,14,15,16}" },
            };
            var inside = ControlApi.TargetInsideTheCastersHalo(fight, me, rows, foe.CellId, Covers);
            Assert.NotNull(inside);

            int best = ControlApi.StageCell(fight, me, 33205, 0, foe.CellId, 1, 6, 3, _ => true, inside);

            Assert.Equal(2, MapGeometry.Distance(best, foe.CellId));
            Assert.True(Straight(best, foe.CellId));
        }

        [Fact]
        public void Room_behind_for_a_push_still_comes_before_the_belaura()
        {
            var (fight, me, foe) = Board(6, 300);
            Row(me, Halos.Shape, 33264, me.Id, Belaura, 1);
            var inside = ControlApi.TargetInsideTheCastersHalo(fight, me, new[] { new SpellEffect { EffectId = 5, TargetMask = "a,A,ICH{11,12,13,14,15,16}" } },
                                                               foe.CellId, Covers);

            int best = ControlApi.StageCell(fight, me, 33224, 0, foe.CellId, 1, 6, 3,
                                            cell => MapGeometry.Distance(cell, foe.CellId) >= 3, inside);

            Assert.Equal(3, MapGeometry.Distance(best, foe.CellId));
        }

        [Fact]
        public void Only_a_row_asking_for_a_halo_the_caster_has_on_moves_the_stage()
        {
            var (fight, me, foe) = Board(7, 300);
            var asksForBelaura = new[] { new SpellEffect { EffectId = 1079, TargetMask = "A,ICH{11,12,13,14,15,16}" } };

            // No halo on him, a row that asks for none, one that asks for another halo, one that asks
            // for the target outside (ich), or the halo another caster put: nothing to stage by.
            Assert.Null(ControlApi.TargetInsideTheCastersHalo(fight, me, asksForBelaura, foe.CellId, Covers));
            Row(me, Halos.Shape, 33264, me.Id, Belaura, 1);
            Assert.Null(ControlApi.TargetInsideTheCastersHalo(fight, me, new[] { new SpellEffect { EffectId = 97, TargetMask = "a,A" } }, foe.CellId, Covers));
            Assert.Null(ControlApi.TargetInsideTheCastersHalo(fight, me, new[] { new SpellEffect { EffectId = 97, TargetMask = "A,ICH11" } }, foe.CellId, Covers));
            Assert.Null(ControlApi.TargetInsideTheCastersHalo(fight, me, new[] { new SpellEffect { EffectId = 97, TargetMask = "A,ich14" } }, foe.CellId, Covers));
            var other = Person(-3, 1, 500);
            fight.AddOpponent(other);
            Assert.NotNull(ControlApi.TargetInsideTheCastersHalo(fight, me, asksForBelaura, foe.CellId, Covers));
            Assert.Null(ControlApi.TargetInsideTheCastersHalo(fight, other, asksForBelaura, foe.CellId, Covers));
        }

        [Fact]
        public void A_belaura_handed_over_is_judged_round_its_bearer_wherever_the_caster_stands()
        {
            var (fight, me, foe) = Board(8, 300);
            var ally = Person(54_000_021_099, 0, Cell(300, 1, 0));
            fight.AddPlayer(ally);
            Row(ally, Halos.Shape, 33264, me.Id, Belaura, 0);   // C1 round the ally, put by the caster
            var inside = ControlApi.TargetInsideTheCastersHalo(fight, me, new[] { new SpellEffect { EffectId = 97, TargetMask = "A,ICH14" } },
                                                               foe.CellId, Covers);

            Assert.NotNull(inside);
            Assert.True(inside!(40));
            Assert.True(inside(Cell(300, 0, 5)));
        }

        [Fact]
        public void A_halos_rows_are_told_apart_by_the_halo_they_carry()
        {
            var me = Person(1, 0, 300);
            var off = Row(me, Halos.Off, 33268, me.Id, Belaura);
            var rows = new List<(Fighter, Buff)> { (me, off) };

            // Uroboro's ten 404, one for each halo: only the one of the belaura its caster carries is there.
            Assert.Empty(ControlApi.HaloAndCounterRows(new SpellEffect { EffectId = Halos.Off, DiceNum = 11 }, 33241, rows));
            Assert.Single(ControlApi.HaloAndCounterRows(new SpellEffect { EffectId = Halos.Off, DiceNum = Belaura }, 33241, rows));
            Assert.Empty(ControlApi.HaloAndCounterRows(new SpellEffect { EffectId = Halos.SetShape, DiceNum = Belaura }, 33268, rows));
        }

        [Fact]
        public void A_counters_rows_are_told_apart_by_the_counter_and_its_sum_whatever_its_sign()
        {
            var me = Person(1, 0, 300);
            var allies = Row(me, Counters.Open, 33277, me.Id, 0);
            var enemies = Row(me, Counters.Open, 33278, me.Id, 0);
            // Taken one from a sum of two: the row of the sum left is a 4071 of one.
            var sum = Row(me, Counters.Add, 33234, me.Id, BelauraSize, 0, 1);
            var rows = new List<(Fighter, Buff)> { (me, allies), (me, enemies), (me, sum) };

            Assert.Equal(allies, Assert.Single(ControlApi.HaloAndCounterRows(new SpellEffect { EffectId = Counters.Open }, 33277, rows)).Row);
            Assert.Equal(sum, Assert.Single(ControlApi.HaloAndCounterRows(new SpellEffect { EffectId = Counters.Take, DiceNum = BelauraSize, Value = 1 }, 33218, rows)).Row);
            Assert.Equal(sum, Assert.Single(ControlApi.HaloAndCounterRows(new SpellEffect { EffectId = Counters.Reset, DiceNum = BelauraSize, Value = 1 }, 33237, rows)).Row);
            Assert.Empty(ControlApi.HaloAndCounterRows(new SpellEffect { EffectId = Counters.Add, DiceNum = 33408, Value = 1 }, 33408, rows));
        }

        [Fact]
        public void A_counter_with_no_row_of_its_sum_is_judged_by_where_it_stands()
        {
            var fight = new FightInstance(9, 990_021_009);
            var me = Person(54_000_021_009, 0, 300);
            fight.AddPlayer(me);
            Row(me, Counters.Open, BelauraSize, me.Id, 2, 1, 4);   // opens at 2, bottom 1, top 4
            var before = new HalosFound(fight.Todos, fight.RoundNumber);

            // Back where it opened (Uroboro's reset): no sum row, and that is where it should be.
            var reset = ControlApi.CounterMoves(fight, new SpellEffect { EffectId = Counters.Reset, DiceNum = BelauraSize }, fight.RoundNumber, before);
            Assert.Contains(reset, m => m.Who == me && m.Then == 2 && m.Now == 2 && m.Expected == 2);

            // One added that never came: it should stand at 3.
            var add = ControlApi.CounterMoves(fight, new SpellEffect { EffectId = Counters.Add, DiceNum = BelauraSize, Value = 1 }, fight.RoundNumber, before);
            Assert.DoesNotContain(add, m => m.Expected == m.Now);
        }

        [Theory]
        [InlineData("a,A,HCH{11}", true)]
        [InlineData("A,ICH{11,12,13,14,15,16}", true)]
        [InlineData("g,A,HCH{14},*Ct33276=1", true)]
        [InlineData("a,A,ich14", true)]
        [InlineData("C,*ct33408", true)]
        [InlineData("a,A", false)]
        [InlineData("C,*E7288", false)]
        [InlineData("a,F3958", false)]
        public void A_mask_that_asks_about_halos_or_counters_is_known_as_such(string mask, bool asks)
            => Assert.Equal(asks, ControlApi.AsksForHalosOrCounters(mask));

        [Fact]
        public void A_conditional_row_says_what_its_halos_and_counters_were_judged_by()
        {
            var fight = new FightInstance(10, 990_021_010);
            var me = Person(54_000_021_010, 0, 300);
            fight.AddPlayer(me);
            Row(me, Halos.Shape, 33264, me.Id, Belaura, 1);
            Row(me, Counters.Open, BelauraSize, me.Id, 2, 1, 4);
            var before = new HalosFound(fight.Todos, fight.RoundNumber);

            string found = ControlApi.HalosAndCountersFound(me, "a,A,HCH{11},*Ct33276=2", before, _ => "caster");

            Assert.Contains("halo 14 shape 1 on caster", found);
            Assert.Contains("counter 33276 at 2", found);
            Assert.Contains("not taken", ControlApi.HalosAndCountersFound(me, "a,A,HCH{11}", null, _ => "caster"));
        }

        /// <summary>
        /// Inspiración (33235) holds +80 power at counter 33276 = 2 and +120 at 3. Cast at 2, the
        /// +120 row was read off the +80 its sibling left and reported applied. What a row asks of
        /// its caster's counters and carried halos is judged against the snapshot before the cast.
        /// </summary>
        [Theory]
        [InlineData("C,*Ct33276=2", true)]
        [InlineData("C,*Ct33276=3", false)]
        [InlineData("C,*Ct33276>1,*Ct33276<4", true)]
        [InlineData("C,*Ct33276!2", false)]
        [InlineData("C,*ct33276", false)]
        [InlineData("C,*Ct33408>0", false)]       // a counter he has not got compares as a zero
        [InlineData("C,*HCH{14}", true)]
        [InlineData("C,*HCH{11,12}", false)]
        [InlineData("C,*hch14", false)]
        [InlineData("a,A,ICH{11,12,13,14,15,16}", true)]   // asked of the target: not the caster's
        [InlineData("C,*ICH{11}", true)]           // inside a halo needs the cells: counts as met
        [InlineData("C,*E7288", true)]             // a state: CasterConditionFailed's
        public void What_a_row_asks_of_its_casters_counters_and_halos_is_judged_as_the_cast_found_them(string mask, bool met)
        {
            var fight = new FightInstance(11, 990_021_011);
            var me = Person(54_000_021_011, 0, 300);
            fight.AddPlayer(me);
            Row(me, Halos.Shape, 33264, me.Id, Belaura, 1);
            Row(me, Counters.Open, BelauraSize, me.Id, 2, 1, 4);   // opens at 2
            var before = new HalosFound(fight.Todos, fight.RoundNumber);

            Assert.Equal(met, SpellHalos.CasterMetIn(before, me, mask));
            Assert.True(SpellHalos.CasterMetIn(null, me, mask));
        }
    }
}
