using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Hin (3848), the bounty of «Se busca: Hin». His behaviour (5080, level 22964) hooks 5081 --
    /// "kill every enemy at 10 cells or more" (141, zone I10) -- under TB with a delay of one:
    /// Dofus pour les noobs, «Hin OS tous les personnages qui sont à 10PO ou plus de lui au début
    /// de chacun de ses tours à partir du tour 2». Ten cells is already far: zone I10 is every
    /// cell at ten or more. In the client, Hin often plays first in round 1 and the player's
    /// first turn comes after his, so the first kill falls right after that first turn.
    /// </summary>
    [Collection("MapManager")]
    public class BountyHinTests
    {
        private const int Hin = 3848;

        [Fact]
        public async Task He_kills_whoever_is_ten_cells_away_from_round_two_on()
        {
            (int Spell, int Grade) behaviour = (0, 0);
            for (int grade = 0; grade <= 5 && behaviour.Spell == 0; grade++)
                behaviour = SpellCriteria.SpellOfLevel(DatabaseManager.GetMonsterGradeStats(Hin, grade)?.StartingSpellLevelId ?? 0);
            Assert.Equal(5080, behaviour.Spell);

            const int bossCell = 300;
            int farCell = Enumerable.Range(0, MapGeometry.MaxCells).First(c => MapGeometry.Distance(bossCell, c) == 10);
            int nearCell = Enumerable.Range(0, MapGeometry.MaxCells).First(c => MapGeometry.Distance(bossCell, c) == 9);
            var far = new Fighter
            {
                Id = 9_970_601, Name = "Far", TeamId = 0, CellId = farCell, Level = 200, MaxHP = 5000, CurrentHP = 5000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
            };
            var near = new Fighter
            {
                Id = 9_970_602, Name = "Near", TeamId = 0, CellId = nearCell, Level = 200, MaxHP = 5000, CurrentHP = 5000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
            };
            var boss = new Fighter
            {
                Id = -1, Name = "Hin", IsMonster = true, TeamId = 1, CellId = bossCell, Level = 170, MaxHP = 21000,
                CurrentHP = 21000, MaxAP = 14, CurrentAP = 14, MaxMP = 6, CurrentMP = 6, MonsterId = Hin,
            };
            var fight = new FightInstance(1, 990_003_848);
            fight.AddPlayer(far); fight.AddPlayer(near); fight.AddMonster(boss);
            fight.StartFight();
            boss.Conducta = behaviour;
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);

            var trace = new List<string>();
            int diedAt = 0;
            for (int turn = 0; turn < 4 && diedAt == 0; turn++)
            {
                while (fight.CurrentFighter != boss) fight.NextTurn();
                await FightHandler.EngancheAsync(null, fight, boss, EffectEngine.AlEmpezarElTurno);
                trace.Add($"r{fight.RoundNumber} far={far.CurrentHP} near={near.CurrentHP} hooks="
                          + string.Join(";", boss.Buffs.ActiveSpells.Select(e => $"{e.Hechizo}-{e.Grado}@{e.PuestoEnRonda}..{e.CaducaEnRonda}")));
                if (!far.IsAlive) diedAt = fight.RoundNumber;
                await FightHandler.EngancheAsync(null, fight, boss, EffectEngine.AlAcabarElTurno);
                fight.NextTurn();
            }
            Assert.True(diedAt == 2, $"far one died at round {diedAt} | {string.Join(" | ", trace)}");
            Assert.True(near.IsAlive, $"the near one died | {string.Join(" | ", trace)}");
        }
    }
}
