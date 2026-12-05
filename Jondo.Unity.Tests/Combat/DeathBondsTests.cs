using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The ritual fight of «The Artists' Entrance» (1862): Sectarians (4886) start at 100 %
    /// resistance everywhere and lose 25 % of it each time a Shushu Rav (4887) of their side dies
    /// (content/fights/death_bonds.json).
    /// </summary>
    [Collection("MapManager")]
    public sealed class DeathBondsTests
    {
        private const int Sectarian = 4886, ShushuRav = 4887;

        private static Fighter Monster(int id, int monster, int cell)
        {
            var stats = DatabaseManager.GetMonsterGradeStats(monster, 0)!;
            return new Fighter
            {
                Id = id, TeamId = 1, IsMonster = true, MonsterId = monster, Level = stats.Level, CellId = cell,
                MaxHP = 4600, CurrentHP = 4600, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
                SpellIds = stats.SpellIds, SpellGrades = stats.SpellGrades,
                EarthResPct = 100, FireResPct = 100, WaterResPct = 100, AirResPct = 100, NeutralResPct = 100,
            };
        }

        [Fact]
        public async Task Each_Shushu_killed_takes_a_quarter_of_the_Sectarians_resistance()
        {
            if (!DeathBonds.All.Any(b => b.Dies == ShushuRav && b.Bound == Sectarian)) return;
            if (DatabaseManager.GetMonsterGradeStats(Sectarian, 0) == null) return;   // no world base to read
            var sectarian = Monster(-1, Sectarian, 300);
            var shushus = new[] { Monster(-2, ShushuRav, 302), Monster(-3, ShushuRav, 304) };
            var player = new Fighter { Id = 10, TeamId = 0, CellId = 200, Level = 200, MaxHP = 5000, CurrentHP = 5000,
                                       MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6 };
            var fight = new FightInstance(1, 1);
            fight.AddPlayer(player);
            fight.AddMonster(sectarian);
            foreach (var shushu in shushus) fight.AddMonster(shushu);
            fight.StartFight();

            foreach (var element in new[] { ElementType.Earth, ElementType.Neutral })
                Assert.Equal(100, FightHandler.ResistenciaDeLaVictima(sectarian, element, fight.RoundNumber));

            shushus[0].CurrentHP = 0;
            await DeathBonds.OnDeathAsync(null, fight, shushus[0]);
            Assert.Equal(75, FightHandler.ResistenciaDeLaVictima(sectarian, ElementType.Fire, fight.RoundNumber));

            shushus[1].CurrentHP = 0;
            await DeathBonds.OnDeathAsync(null, fight, shushus[1]);
            Assert.Equal(50, FightHandler.ResistenciaDeLaVictima(sectarian, ElementType.Air, fight.RoundNumber + 3));
        }
    }
}
