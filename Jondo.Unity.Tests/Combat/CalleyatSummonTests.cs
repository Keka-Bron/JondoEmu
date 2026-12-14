using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Calleyat (4299) of Ush's Plateau. Its spell 6453 summons a 4314 ("181 4314") and casts its
    /// grade 6 on the newborn ("1160 6453/6" on "a,U"); grade 6 is a "141" that kills, under a turn
    /// end trigger with a delay of 1. Each summon lives about a turn, so the cats never fill the room.
    /// </summary>
    [Collection("MapManager")]
    public class CalleyatSummonTests
    {
        private const int Calleyat = 4299, Summon = 6453;

        [Fact]
        public async Task A_calleyat_summon_dies_on_its_own_a_turn_after_it_comes()
        {
            if (SpellEffects.De(Summon, 1).Count == 0 || SpellEffects.De(Summon, 6).Count == 0) return;
            var player = new Fighter
            {
                Id = 9_970_701, Name = "P", TeamId = 0, CellId = 400, Level = 200, MaxHP = 50000, CurrentHP = 50000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
            };
            var cat = new Fighter
            {
                Id = -1, Name = "Calleyat", IsMonster = true, TeamId = 1, CellId = 200, Level = 150, MaxHP = 2850,
                CurrentHP = 2850, MaxAP = 8, CurrentAP = 8, MaxMP = 4, CurrentMP = 4, MonsterId = Calleyat,
            };
            var fight = new FightInstance(1, 990_004_299);
            fight.AddPlayer(player); fight.AddMonster(cat);
            player.CellId = 400; cat.CellId = 200;
            fight.StartFight();
            while (fight.CurrentFighter != cat) fight.NextTurn();

            await FightHandler.AplicarEfectosAsync(null, fight, cat, Summon, 1, null, EffectEngine.AlLanzar, 228);
            int Summoned() => fight.Todos.Count(f => f.IsAlive && f.EsInvocado);
            var trace = new List<string> { $"cast r{fight.RoundNumber}: {Summoned()}" };
            Assert.Equal(1, Summoned());

            for (int turn = 0; turn < 12; turn++)
            {
                var who = fight.CurrentFighter;
                if (who != null && who.IsAlive)
                    await FightHandler.EngancheAsync(null, fight, who, EffectEngine.AlAcabarElTurno);
                fight.NextTurn();
                await FightHandler.ApplyDuePendingAsync(null, fight);
                if (fight.CurrentFighter is { IsAlive: true } next)
                    await FightHandler.EngancheAsync(null, fight, next, EffectEngine.AlEmpezarElTurno);
                trace.Add($"r{fight.RoundNumber} {fight.CurrentFighter?.Name}: {Summoned()}");
            }
            Assert.True(Summoned() == 0, string.Join(" | ", trace));
        }
    }
}
