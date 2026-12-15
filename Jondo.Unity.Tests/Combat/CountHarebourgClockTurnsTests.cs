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
    /// Count Harebourg's clock run through real turns (Dofus pour les noobs, Donjon du Comte
    /// Harebourg): odd rounds are Huso's (3647 puts state 7152, a blow rotates the attacker through
    /// 3649), even rounds are Medio Tiempo's (3648 puts 7153, a blow throws the Count about the
    /// attacker through 3657, and a swap lifts his invulnerability for that round). Never both on
    /// one blow, and never 7152 beside 7153.
    /// </summary>
    [Collection("MapManager")]
    public class CountHarebourgClockTurnsTests
    {
        private readonly ITestOutputHelper _out;
        public CountHarebourgClockTurnsTests(ITestOutputHelper o) { _out = o; }

        private const int Count = 3416, Carrillon = 3642, Invulnerable = 56, Huso = 7152, Medio = 7153;

        private static Fighter Player(long id, int cell) => new()
        {
            Id = id, Name = "P", CellId = cell, Level = 200, MaxHP = 50000, CurrentHP = 50000,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
        };

        private static async Task StartTurn(FightInstance fight)
        {
            await FightHandler.ApplyDuePendingAsync(null, fight);
            FightHandler.TurnStartSweep(fight, fight.CurrentFighter);
        }

        private string Dump(FightInstance fight, Fighter boss, Fighter hitter, Fighter friend)
            => $"r{fight.RoundNumber} boss@{boss.CellId} states[{string.Join(",", boss.Buffs.Estados.OrderBy(x => x))}] " +
               $"hitter@{hitter.CellId} friend@{friend.CellId} hooks[{string.Join(",", boss.Buffs.ActiveSpells.Select(h => h.Hechizo + "/" + h.CaducaEnRonda))}]";

        [Fact]
        public async Task Odd_rounds_are_Huso_and_even_rounds_Medio_Tiempo()
        {
            if (SpellEffects.De(3648, 1).Count == 0) return;   // no spell data
            var fight = new FightInstance(Count, 990_003_416);
            var boss = new Fighter { Id = -1, TeamId = 1, IsMonster = true, MonsterId = Count, CellId = 300, Level = 200,
                MaxHP = 200000, CurrentHP = 200000, MaxAP = 12, CurrentAP = 12, MaxMP = 5, CurrentMP = 5, Initiative = 9999 };
            var hitter = Player(9_970_911, 273);
            var friend = Player(9_970_912, 400);
            fight.AddPlayer(hitter); fight.AddPlayer(friend); fight.AddMonster(boss);
            fight.StartFight();
            boss.Conducta = (Carrillon, 1);
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);
            _out.WriteLine("order: " + string.Join(",", fight.TurnOrder.Select(f => f.Id)));
            var blow = SpellEffects.De(6773, 1).First(e => e.EffectId == 97);

            for (int round = 1; round <= 5; round++)
            {
                if (round > 1)
                {
                    do fight.NextTurn(); while (fight.CurrentFighter != boss);
                    await StartTurn(fight);
                }
                bool odd = round % 2 == 1;
                _out.WriteLine("start " + Dump(fight, boss, hitter, friend));
                Assert.Equal(odd, boss.Buffs.TieneEstado(Huso));
                Assert.Equal(!odd, boss.Buffs.TieneEstado(Medio));

                while (fight.CurrentFighter != hitter) { fight.NextTurn(); await StartTurn(fight); }
                Assert.True(boss.Buffs.TieneEstado(Invulnerable), "invulnerable when the attacker's turn starts");
                // The hitter two cells from him, and the cell he would be thrown to taken by the friend.
                boss.CellId = 300; hitter.CellId = 273;
                int mirror = MapGeometry.Reflejar(boss.CellId, hitter.CellId);
                Assert.True(mirror >= 0);
                friend.CellId = mirror;
                int hitterBefore = hitter.CellId;
                fight.TriggeringAttacker = hitter;
                await FightHandler.UnGolpeAsync(null, fight, hitter, 6773, blow, 4, boss, 95, 0, false);
                fight.TriggeringAttacker = null;
                _out.WriteLine("hit   " + Dump(fight, boss, hitter, friend));
                if (odd)
                {
                    Assert.NotEqual(hitterBefore, hitter.CellId);   // Huso rotated the attacker
                    Assert.Equal(300, boss.CellId);
                    Assert.True(boss.Buffs.TieneEstado(Invulnerable));
                }
                else
                {
                    Assert.Equal(hitterBefore, hitter.CellId);      // no rotation in an even round
                    Assert.Equal(mirror, boss.CellId);              // he swapped with the friend
                    Assert.Equal(300, friend.CellId);
                    Assert.False(boss.Buffs.TieneEstado(Invulnerable));   // 3657's 952 lifted it
                }
            }
        }
    }
}
