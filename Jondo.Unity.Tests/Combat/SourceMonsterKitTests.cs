using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The monsters of the Source dungeons (the 3.8 client's 209 to 220) play their whole kit: each
    /// spell the live fights never saw is cast in a staged turn. They need the 3.8 world; on the 3.6
    /// one, which has none of these monsters, they pass without asserting.
    /// </summary>
    public class SourceMonsterKitTests
    {
        private const int Here = 300;

        private static bool The38World => DatabaseManager.GetMonsterGradeStats(8375, 0) is { SpellIds.Count: > 0 }
                                          && SpellEffects.De(33018, 1).Any();

        /// <summary>A monster of the data at a grade (0 to 4, and 5 for the adventure's, scaled to 200).</summary>
        private static Fighter MonsterOf(int id, int grade, int cell, long fighterId)
        {
            var stats = DatabaseManager.GetMonsterGradeStats(id, grade)!;
            if (grade == 5) AdventureScaling.ScaleGrade(stats, AdventureScaling.RatiosOf(id), false, 200);
            return new Fighter
            {
                Id = fighterId, TeamId = 1, IsMonster = true, MonsterId = id, Level = stats.Level, CellId = cell,
                MaxHP = 5000, CurrentHP = 5000,
                MaxAP = stats.ActionPoints, CurrentAP = stats.ActionPoints,
                MaxMP = stats.MovementPoints, CurrentMP = stats.MovementPoints,
                SpellIds = stats.SpellIds.Where(s => !stats.SpellsAbsentAtGrade.Contains(s)).ToList(),
                SpellGrades = stats.SpellGrades, GradeIndex = grade + 1,
                Strength = stats.Strength, Intelligence = stats.Intelligence, Chance = stats.Chance, Agility = stats.Agility,
            };
        }

        private static int Off(int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        /// <summary>
        /// One turn of a monster, from the third round on (no spell still waiting): an enemy
        /// <paramref name="distance"/> cells off in line, and its side where given. Returns the spells
        /// it casts, in order.
        /// </summary>
        private static List<int> Turn(int id, int grade, int distance, params (int Monster, int Dx, int Dy, int Life)[] side)
        {
            var monster = MonsterOf(id, grade, Here, -1);
            var enemy = new Fighter
            {
                Id = 10, TeamId = 0, CellId = Off(Here, distance, 0), Level = 200, MaxHP = 9000, CurrentHP = 9000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            var fight = new FightInstance(1, 1);
            fight.AddPlayer(enemy);
            fight.AddMonster(monster);
            var fighters = new List<Fighter> { monster, enemy };
            long next = -2;
            foreach (var (other, dx, dy, life) in side)
            {
                var mate = MonsterOf(other, grade, Off(Here, dx, dy), next--);
                mate.CurrentHP = mate.MaxHP * life / 100;
                fight.AddMonster(mate);
                fighters.Add(mate);
            }
            var board = new MonsterTactics.Board
            {
                Fighters = fighters,
                Reach = (row, caster, from, aim) => EffectEngine.ReachOf(fight, caster, row, from, aim),
                Round = 3,
            };
            var spells = FightHandler.TacticsOf(monster);
            monster.Recarga.Clear();

            var cast = new List<int>();
            for (int step = 0; step < 10; step++)
            {
                var usable = spells.FindAll(s => SpellCriteria.Allows(monster, s.Id, s.Grade));
                var action = MonsterTactics.Next(board, monster, usable, spells.FindAll(s => !usable.Contains(s)));
                if (action == null) break;
                cast.Add(action.Spell.Id);
                monster.CurrentMP -= action.Path.Count - 1;
                monster.CellId = action.From;
                monster.CurrentAP -= action.Spell.Cost;
                monster.LanzadosEsteTurno[action.Spell.Id] = monster.LanzadosEsteTurno.GetValueOrDefault(action.Spell.Id) + 1;
                FightHandler.CountCastOn(monster, action.Spell.Id, action.Target);
                if (action.Spell.Interval > 0) monster.Recarga[action.Spell.Id] = action.Spell.Interval;
            }
            return cast;
        }

        [Fact]
        public void The_adventure_Pezcorpion_spends_its_seven_AP_on_both_of_its_blows()
        {
            // Acuapedreo (33775) costs three and goes twice on a target, Escorplof (33776) four and
            // once a turn: three and three left one AP over and Escorplof was never cast.
            if (!The38World) return;
            var turn = Turn(8375, 5, 1);
            Assert.Contains(33776, turn);
            Assert.Contains(33775, turn);
        }

        [Fact]
        public void The_adventure_Tornagon_spends_its_eight_AP_on_both_of_its_blows()
        {
            if (!The38World) return;
            var turn = Turn(8424, 5, 1);
            Assert.Contains(33708, turn);
            Assert.Contains(33707, turn);
        }

        [Fact]
        public void The_adventure_Dralamet_heals_and_powers_up_its_side_in_its_cross()
        {
            // Humidificación (33772) hurts the enemies of its cross and heals and boosts the monsters in it.
            if (!The38World) return;
            var turn = Turn(8377, 5, 2, (8375, 2, 1, 60));
            Assert.Contains(33772, turn);
        }

        [Fact]
        public void Tiama_puts_her_Clarividencia_on_the_enemy()
        {
            // Clarividencia (33369) is a mark: its echo comes at the end of the enemy's turn. Twelve
            // AP went on four blows.
            if (!The38World) return;
            Assert.Contains(33369, Turn(8378, 0, 3));
            Assert.Contains(33369, Turn(8378, 0, 1));
        }

        [Fact]
        public void The_adventure_Tiama_keeps_two_AP_for_her_mark_and_spends_the_other_six()
        {
            // Eight AP: the mark (33781) and the blows of four and two -- not the two-AP blow twice,
            // which left two over that nothing could pay for.
            if (!The38World) return;
            var turn = Turn(8378, 5, 1);
            Assert.Contains(33781, turn);
            Assert.Contains(33778, turn);
            Assert.Contains(33779, turn);
        }

        [Theory]
        [InlineData(0, 33018)]
        [InlineData(5, 33716)]
        public void The_cage_is_thrown_on_the_enemy(int grade, int cage)
        {
            // Jaula para Pájaros: its circle is a glyph for nobody; its blow is the spell cast a turn
            // later at the cell it is aimed at.
            if (!The38World) return;
            var spell = FightHandler.TacticsOf(MonsterOf(8426, grade, Here, -1)).Single(s => s.Id == cage);
            Assert.True(spell.HasRows);
            Assert.Contains(cage, Turn(8426, grade, 3));
        }

        [Fact]
        public void The_Sepulcraneo_shields_its_side_with_nobody_wounded()
        {
            // Caparazóseo (32826): its 7 % heal goes only while amalgamated («a,*E7148»); the shield is
            // what it is cast for.
            if (!The38World) return;
            Assert.Contains(32826, Turn(8389, 0, 3, (8390, -1, 0, 100), (8391, 0, 1, 100)));
        }

        [Fact]
        public void The_Kamaleombra_hides_its_side_with_nobody_wounded()
        {
            if (!The38World) return;
            // Kamaluflaje (32931): invisibility on its side in a cross, the 7 % heal the same.
            Assert.Contains(32931, Turn(8390, 0, 3, (8389, -1, 0, 100)));
        }

        [Fact]
        public void The_Amargura_heals_a_wounded_one_of_his_side_in_his_best_element()
        {
            if (!The38World) return;
            // Ereshjía (32950): 3002, a heal in his best element, on one of his side but not himself.
            Assert.Contains(32950, Turn(8394, 0, 3, (8389, -2, 0, 40)));
        }

        [Fact]
        public void A_blow_in_the_best_element_weighs_its_own_die()
        {
            // Destino Macabro (33120): 26 to 40 in the caster's best element, and no damage row of an
            // element of its own -- the data's base damage is a placeholder 5 to 10.
            if (!The38World) return;
            var spell = FightHandler.TacticsOf(MonsterOf(8394, 5, Here, -1)).Single(s => s.Id == 33120);
            Assert.True(spell.Damage >= 26, $"weighed {spell.Damage}");
        }
    }
}
