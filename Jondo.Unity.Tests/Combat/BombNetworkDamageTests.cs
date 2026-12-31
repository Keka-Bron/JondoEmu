using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// What a network of bombs deals: each one its own dice, with the Rogue's characteristics and
    /// fixed damages, and with the combos of ALL of them added up.
    /// </summary>
    /// <remarks>
    /// The figures of the official game are those of the class captures, on targets without
    /// resistance: explosions of 17 to 19 (20 to 22 the earth one) at 100 % of characteristics, so 34,
    /// 36 or 38 (40, 42 or 44) with no combo. The client's preview reckons the same
    /// (<see cref="Combo.PercentOfNetwork"/> names its functions).
    /// </remarks>
    public class BombNetworkDamageTests
    {
        private const int Activate = EffectEngine.ActivarBomba;
        private const int Fire = 3112, Air = 3113, Water = 3114, Earth = 5161;
        private const long RogueId = 54000000141;
        private const int Life = 1_000_000;
        private readonly ITestOutputHelper _out;
        public BombNetworkDamageTests(ITestOutputHelper output) => _out = output;

        private static (FightInstance Fight, Fighter Rogue, Fighter Foe) Board(int characteristic, int flat)
        {
            var fight = new FightInstance(RogueId, 1);
            Fighter Player(long id, int breed) => new()
            {
                Id = id, Breed = breed, Level = 200, MaxHP = Life, CurrentHP = Life, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            var rogue = Player(RogueId, 13);
            rogue.Strength = rogue.Intelligence = rogue.Chance = rogue.Agility = characteristic;
            rogue.FlatDamage = flat;
            var foe = Player(RogueId + 1, 8);
            fight.AddPlayer(rogue); fight.AddOpponent(foe);
            rogue.CellId = 20; foe.CellId = 300;
            return (fight, rogue, foe);
        }

        private static Fighter Lay(FightInstance fight, Fighter rogue, int id, int template, int cell, int combo)
        {
            var bomb = new Fighter
            {
                Id = id, TeamId = rogue.TeamId, CellId = cell, MaxHP = 90, CurrentHP = 90, IsMonster = true, MonsterId = template,
                GradeIndex = 3, Invocador = rogue.Id, SummonCost = 0, JuegaTurno = false,
            };
            fight.AddPlayer(bomb);
            bomb.CellId = cell;
            while (Combo.LevelOf(bomb) < combo)
                EffectEngine.Resolver(fight, bomb, Combo.LadderSpell, 1, bomb, EffectEngine.AlLanzar, fight.RoundNumber, celdaApuntada: cell);
            return bomb;
        }

        private static int Beside(int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        /// <summary>The bomb set off by a 1009 alone (the Detonador's own would raise it first): what the foe lost.</summary>
        private static async Task<int> SetOff(FightInstance fight, Fighter rogue, Fighter foe, Fighter bomb)
        {
            var row = SpellEffects.De(13432, 3).Single(e => e.EffectId == Activate);
            int life = foe.CurrentHP;
            await FightHandler.CastEffectsAsync(null, fight, rogue, 13432, 3, bomb, bomb.CellId, false, new List<SpellEffect> { row });
            return life - foe.CurrentHP;
        }

        private static int Base(int die, int characteristic, int flat) => (int)Math.Floor((float)(die * (100 + characteristic) * 0.01)) + flat;

        /// <summary>
        /// One water bomb at VI, one at VII and one at III: +260 % for each, whichever hits. Officially
        /// 122 and 110 (a cell further) of the first, 116 of the second and 122 of the third.
        /// </summary>
        [Theory]
        [InlineData(1, 122, 129, 136)]
        [InlineData(2, 110, 116, 123)]
        public async Task Every_bomb_of_a_network_hits_with_the_combos_of_all(int distance, int low, int middle, int high)
        {
            for (int i = 0; i < 12; i++)
            {
                var (fight, rogue, foe) = Board(100, 0);
                // In a line of walls, three cells from one another: only the first reaches the foe.
                int first = Beside(foe.CellId, 0, distance);
                var bomb = Lay(fight, rogue, -10, Water, first, 6);
                Lay(fight, rogue, -9, Water, Beside(first, 0, 3), 7);
                Lay(fight, rogue, -11, Water, Beside(first, 0, 6), 3);
                int took = await SetOff(fight, rogue, foe, bomb);
                Assert.Contains(took, new[] { low, middle, high });
            }
        }

        /// <summary>Earth at III with one at VII walled to it: 114 and 102 officially, 44 × 2.6 whole and at 90 %.</summary>
        [Fact]
        public async Task The_official_earth_pair_at_III_and_VII()
        {
            for (int i = 0; i < 12; i++)
            {
                var (fight, rogue, foe) = Board(100, 0);
                int first = Beside(foe.CellId, 0, 1);
                var bomb = Lay(fight, rogue, -8, Earth, first, 3);
                Lay(fight, rogue, -7, Earth, Beside(first, 0, 4), 7);
                Assert.Contains(await SetOff(fight, rogue, foe, bomb), new[] { 104, 109, 114 });
            }
        }

        /// <summary>
        /// Three at XV: 401, 361 and 448 officially, 34 and 38 × 11.8. The falloff goes in the same
        /// factor as the combo: 401 cut to 90 % on its own would leave 360.
        /// </summary>
        [Theory]
        [InlineData(1, 401, 424, 448)]
        [InlineData(2, 361, 382, 403)]
        public async Task Three_bombs_at_XV_hit_at_eleven_point_eight_times(int distance, int low, int middle, int high)
        {
            for (int i = 0; i < 12; i++)
            {
                var (fight, rogue, foe) = Board(100, 0);
                int first = Beside(foe.CellId, 0, distance);
                var bomb = Lay(fight, rogue, -6, Air, first, 15);
                Lay(fight, rogue, -5, Air, Beside(first, 0, 4), 15);
                Lay(fight, rogue, -7, Air, Beside(first, 0, 8), 15);
                Assert.Contains(await SetOff(fight, rogue, foe, bomb), new[] { low, middle, high });
            }
        }

        /// <summary>
        /// Of any element, and reached by the explosion alone, with no wall: earth at IV, water at III and
        /// fire at III side by side made +140 % in the official game, 77 on a target two cells away.
        /// </summary>
        [Fact]
        public async Task Bombs_of_other_elements_inside_the_explosion_add_theirs_too()
        {
            for (int i = 0; i < 12; i++)
            {
                var (fight, rogue, foe) = Board(100, 0);
                int first = Beside(foe.CellId, 0, 2);
                var water = Lay(fight, rogue, -14, Water, first, 3);
                Lay(fight, rogue, -13, Fire, Beside(first, 0, 1), 3);
                Lay(fight, rogue, -15, Earth, Beside(first, 0, 2), 4);
                Assert.Contains(await SetOff(fight, rogue, foe, water), new[] { 73, 77, 82 });
            }
        }

        /// <summary>A bomb out of reach of the others neither goes off nor lends its combo.</summary>
        [Fact]
        public async Task A_bomb_outside_the_network_lends_nothing()
        {
            for (int i = 0; i < 12; i++)
            {
                var (fight, rogue, foe) = Board(100, 0);
                int first = Beside(foe.CellId, 0, 1);
                var bomb = Lay(fight, rogue, -5, Fire, first, 4);
                var apart = Lay(fight, rogue, -6, Earth, Beside(first, 0, 4), 15);
                Assert.Contains(await SetOff(fight, rogue, foe, bomb), new[] { 54, 57, 60 });
                Assert.True(apart.IsAlive);
            }
        }

        /// <summary>
        /// What a player told: three earth bombs at XV round one target, whose preview was 19,398 to
        /// 20,850, took 8,035. With 1,950 % and 138 of fixed damage a bomb hits for 548, 568 or 589
        /// before its combo, and the three for 3 × 11.8 times that.
        /// </summary>
        [Fact]
        public async Task Three_earth_bombs_at_XV_round_a_target_hit_what_the_preview_says()
        {
            var seen = new HashSet<int>();
            for (int i = 0; i < 20; i++)
            {
                var (fight, rogue, foe) = Board(1950, 138);
                var bomb = Lay(fight, rogue, -2, Earth, Beside(foe.CellId, 1, 0), 15);
                Lay(fight, rogue, -3, Earth, Beside(foe.CellId, 0, 1), 15);
                Lay(fight, rogue, -4, Earth, Beside(foe.CellId, -1, 0), 15);
                int took = await SetOff(fight, rogue, foe, bomb);
                Assert.InRange(took, 19_398, 20_850);
                seen.Add(took);
            }
            // Each bomb rolls its own dice.
            Assert.True(seen.Count > 3, string.Join(", ", seen));
        }

        /// <summary>One roll for everybody an explosion catches: 122 beside it is 110 a cell further, never 116.</summary>
        [Fact]
        public async Task An_explosion_rolls_once_for_all_it_catches()
        {
            for (int i = 0; i < 20; i++)
            {
                var (fight, rogue, foe) = Board(1000, 0);
                var other = new Fighter { Id = RogueId + 2, Breed = 8, Level = 200, MaxHP = Life, CurrentHP = Life };
                fight.AddOpponent(other);
                int cell = Beside(foe.CellId, 0, 1);
                other.CellId = Beside(cell, 1, 0);
                await SetOff(fight, rogue, foe, Lay(fight, rogue, -2, Earth, cell, 5));
                Assert.Equal(foe.CurrentHP, other.CurrentHP);
            }
        }

        /// <summary>The table: every element, 1 to 3 bombs, at I, V, X and XV, with and without characteristics.</summary>
        [Theory]
        [InlineData(0, 0)]
        [InlineData(1900, 100)]
        public async Task From_one_to_three_bombs_of_each_element_at_every_combo(int characteristic, int flat)
        {
            foreach (int template in new[] { Fire, Air, Water, Earth })
            foreach (int bombs in new[] { 1, 2, 3 })
            foreach (var (combo, percent) in new[] { (1, 0), (5, 80), (10, 190), (15, 360) })
            {
                var (fight, rogue, foe) = Board(characteristic, flat);
                var around = new[] { (1, 0), (0, 1), (-1, 0) };
                var laid = Enumerable.Range(0, bombs)
                    .Select(n => Lay(fight, rogue, -2 - n, template, Beside(foe.CellId, around[n].Item1, around[n].Item2), combo)).ToList();
                int took = await SetOff(fight, rogue, foe, laid[0]);

                int[] dice = template == Earth ? new[] { 20, 21, 22 } : new[] { 17, 18, 19 };
                var each = dice.Select(die => (int)Math.Floor((float)(Base(die, characteristic, flat) * (1.0 + bombs * percent * 0.01)))).ToList();
                var before = dice.Select(die => (int)Math.Round(Base(die, characteristic, flat) * (100 + percent) / 100.0)).ToList();
                var possible = each.SelectMany(a => bombs < 2 ? new[] { a } : each.SelectMany(b => bombs < 3 ? new[] { a + b } : each.Select(c => a + b + c)))
                                   .ToHashSet();
                Assert.Contains(took, possible);
                Assert.All(laid, bomb => Assert.False(bomb.IsAlive));
                _out.WriteLine($"{template} x{bombs} combo {combo} ({characteristic}/{flat}): now {each[0] * bombs}-{each[2] * bombs}, " +
                               $"before {before[0] * bombs}-{before[2] * bombs}, took {took}");
            }
        }
    }
}
