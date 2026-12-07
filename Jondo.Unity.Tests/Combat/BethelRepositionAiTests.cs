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
    /// End-of-turn positioning of the Tower of Bethel monsters (MonsterTactics.Reposition).
    ///
    /// - Zombruto (5111) hits hardest in melee with its self-centred Cumul des Mandales (9452,
    ///   G1 around itself, 61-80 / 4 AP) and carries a weaker ranged Siphon (9453, 6-12,
    ///   51-60 / 4 AP). Excluding every OnSelf spell from Reposition's attack pick hid 9452,
    ///   classified Zombruto as ranged at 12+ cells and made it flee out of Aquazomb's 6-cell
    ///   range.
    /// - Macrab (5115) carries 9464 (range 1-10, 41-60 / 3 AP) whose damage row only hits targets
    ///   in state 872 ("A,E872", set by Mortisparo's 9461 and dispelled by 9464 itself), alongside
    ///   its unconditional Coup de Pince (9465, range 3-5, 41-50 / 3 AP). Picking the attack
    ///   without checking DamageMasks made Macrab kite to 10+ cells even when no enemy carried
    ///   state 872.
    /// </summary>
    public class BethelRepositionAiTests
    {
        private const int Zombruto = 5111, Funespadon = 5113, Macrab = 5115;
        private const int MorlusqueState = 872;
        private const int Centre = 300;

        private static bool HasData(int monsterId)
            => DatabaseManager.GetMonsterGradeStats(monsterId, 0)?.SpellIds.Count > 0;

        private static int CellAt(int from, int distance)
            => Enumerable.Range(0, MapGeometry.MaxCells)
                         .First(c => MapGeometry.Distance(from, c) == distance);

        private static (Fighter Monster, Fighter Player, MonsterTactics.Board Board) Duel(int monsterId, int distance)
        {
            var stats = DatabaseManager.GetMonsterGradeStats(monsterId, 0)!;
            var monster = new Fighter
            {
                Id = -1, TeamId = 1, IsMonster = true, MonsterId = monsterId, Level = stats.Level,
                CellId = Centre, MaxHP = 6000, CurrentHP = 6000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 5, CurrentMP = 5,
                SpellIds = stats.SpellIds, SpellGrades = stats.SpellGrades,
            };
            var player = new Fighter
            {
                Id = 9_970_911, TeamId = 0, CellId = CellAt(Centre, distance), Level = 200,
                MaxHP = 5000, CurrentHP = 5000, MaxAP = 12, CurrentAP = 12, MaxMP = 3, CurrentMP = 3,
            };
            var fight = new FightInstance(monsterId, 990_009_451);
            fight.AddPlayer(player);
            fight.AddMonster(monster);
            var board = new MonsterTactics.Board
            {
                Fighters = new[] { monster, player },
                Reach = (row, caster, from, aim) => EffectEngine.ReachOf(fight, caster, row, from, aim),
            };
            return (monster, player, board);
        }

        [Fact]
        public void Zombruto_closes_into_melee_for_its_stronger_self_centred_blow()
        {
            if (!HasData(Zombruto)) return;
            var (zombruto, player, board) = Duel(Zombruto, 5);

            var path = MonsterTactics.Reposition(board, zombruto, FightHandler.TacticsOf(zombruto));

            Assert.Equal(1, MapGeometry.Distance(path[^1], player.CellId));
        }

        [Fact]
        public void Macrab_holds_its_unconditional_range_when_no_enemy_has_morlusque_state()
        {
            if (!HasData(Macrab)) return;
            var (macrab, player, board) = Duel(Macrab, 5);

            var path = MonsterTactics.Reposition(board, macrab, FightHandler.TacticsOf(macrab));

            Assert.Equal(5, MapGeometry.Distance(path[^1], player.CellId));

            // Once an enemy carries state 872, 9464 can deal damage and its 10-cell reach applies.
            player.Buffs.PonerEstado(MorlusqueState);
            var gated = MonsterTactics.Reposition(board, macrab, FightHandler.TacticsOf(macrab));
            Assert.Equal(10, MapGeometry.Distance(gated[^1], player.CellId));
        }

        [Fact]
        public void Funespadon_closes_into_melee()
        {
            if (!HasData(Funespadon)) return;
            var (funespadon, player, board) = Duel(Funespadon, 5);

            var path = MonsterTactics.Reposition(board, funespadon, FightHandler.TacticsOf(funespadon));

            Assert.Equal(1, MapGeometry.Distance(path[^1], player.CellId));
        }

        [Fact]
        public void A_wide_or_inverted_self_centred_aoe_does_not_classify_a_ranged_monster_as_melee()
        {
            var monster = new Fighter
            {
                Id = -1, TeamId = 1, IsMonster = true, CellId = Centre, Level = 200,
                MaxHP = 5000, CurrentHP = 5000, MaxAP = 12, CurrentAP = 12, MaxMP = 5, CurrentMP = 5,
            };
            var player = new Fighter
            {
                Id = 9_970_912, TeamId = 0, CellId = CellAt(Centre, 3), Level = 200,
                MaxHP = 5000, CurrentHP = 5000, MaxAP = 12, CurrentAP = 12, MaxMP = 3, CurrentMP = 3,
            };
            var board = new MonsterTactics.Board { Fighters = new[] { monster, player } };

            var mapWide = new MonsterTactics.Spell
            {
                Id = 1, Grade = 1, Cost = 3, MinRange = 0, MaxRange = 0, Damage = 100, Zone = 63,
                ZoneRow = new SpellEffect { EffectId = 96, Forma = 'C', Tamano = 63 },
            };
            var inverted = new MonsterTactics.Spell
            {
                Id = 2, Grade = 1, Cost = 3, MinRange = 0, MaxRange = 0, Damage = 100, Zone = 2,
                ZoneRow = new SpellEffect { EffectId = 96, Forma = 'I', Tamano = 2 },
            };
            var bow = new MonsterTactics.Spell
            {
                Id = 3, Grade = 1, Cost = 4, MinRange = 2, MaxRange = 7, Damage = 60,
            };

            var wideStand = MonsterTactics.Reposition(board, monster, new[] { mapWide, bow });
            Assert.Equal(7, MapGeometry.Distance(wideStand[^1], player.CellId));

            var invStand = MonsterTactics.Reposition(board, monster, new[] { inverted, bow });
            Assert.Equal(7, MapGeometry.Distance(invStand[^1], player.CellId));
        }
    }
}
