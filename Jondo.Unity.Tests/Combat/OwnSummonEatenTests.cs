using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Uwabami (6335) puts a bottle (6378) down and swallows it with 17207: the bottle dies and
    /// the serpent hits twice as hard. The bottle is a summon of its own, so nothing weighed it.
    /// </summary>
    public sealed class OwnSummonEatenTests
    {
        private const int Uwabami = 6335, Bottle = 6378, Swallow = 17207;

        private static double Best(int summon)
        {
            var stats = DatabaseManager.GetMonsterGradeStats(Uwabami, 0)!;
            var serpent = new Fighter
            {
                Id = -1, TeamId = 1, IsMonster = true, MonsterId = Uwabami, Level = stats.Level, CellId = 300,
                MaxHP = 5000, CurrentHP = 5000, MaxAP = 12, CurrentAP = 12, MaxMP = 4, CurrentMP = 4,
                SpellIds = stats.SpellIds, SpellGrades = stats.SpellGrades,
            };
            int beside = Enumerable.Range(0, MapGeometry.MaxCells).First(c => MapGeometry.Distance(300, c) == 1);
            int far = Enumerable.Range(0, MapGeometry.MaxCells).First(c => MapGeometry.Distance(300, c) == 12);
            var bottle = new Fighter { Id = -2, TeamId = 1, IsMonster = true, MonsterId = summon, Invocador = -1,
                                       CellId = beside, Level = 100, MaxHP = 500, CurrentHP = 500 };
            var enemy = new Fighter { Id = 10, TeamId = 0, CellId = far, Level = 200, MaxHP = 4000, CurrentHP = 4000 };
            var fight = new FightInstance(1, 1);
            fight.AddPlayer(enemy);
            fight.AddMonster(serpent);
            fight.AddMonster(bottle);
            var board = new MonsterTactics.Board
            {
                Fighters = new[] { serpent, bottle, enemy },
                Reach = (row, caster, from, aim) => EffectEngine.ReachOf(fight, caster, row, from, aim),
            };
            var options = MonsterTactics.Options(board, serpent, FightHandler.TacticsOf(serpent))
                .Where(o => o.Spell.Id == Swallow).ToList();
            Assert.All(options, o => Assert.Equal(beside, o.TargetCell));
            return options.Select(o => o.Score).DefaultIfEmpty(0).Max();
        }

        [Fact]
        public void The_serpent_swallows_its_bottle_and_no_other_summon()
        {
            Assert.True(Best(Bottle) > 100);
            Assert.True(Best(6379) <= 0 || Best(6379) < Best(Bottle) - 100);
        }
    }
}
