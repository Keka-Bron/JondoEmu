using System.Collections.Generic;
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
    /// The toad of «Le crapaud de la discorde» (3916). His behaviour (5224) makes him invulnerable,
    /// summons hordemons around at each of his turn ends and kills him twelve turns in: the player
    /// wins by holding out, not by beating him.
    /// </summary>
    [Collection("MapManager")]
    public class DiscordToadTests
    {
        private const int Toad = 3916;

        [Fact]
        public async Task The_toad_is_invulnerable_summons_and_dies_on_his_own_twelve_turns_in()
        {
            var behaviour = SpellCriteria.SpellOfLevel(DatabaseManager.GetMonsterGradeStats(Toad, 0)?.StartingSpellLevelId ?? 0);
            if (behaviour.Spell == 0) return;
            Assert.Equal(5224, behaviour.Spell);

            var player = new Fighter
            {
                Id = 9_970_602, Name = "P", TeamId = 0, CellId = 400, Level = 200, MaxHP = 50000, CurrentHP = 50000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
            };
            var toad = new Fighter
            {
                Id = -1, Name = "Toad", IsMonster = true, TeamId = 1, CellId = 200, Level = 200, MaxHP = 5500,
                CurrentHP = 5500, MaxAP = 1, CurrentAP = 1, MaxMP = 3, CurrentMP = 3, MonsterId = Toad,
            };
            var fight = new FightInstance(1, 990_003_916);
            fight.AddPlayer(player); fight.AddMonster(toad);
            fight.StartFight();
            toad.Conducta = behaviour;
            await FightHandler.LanzarLaConductaAsync(null, fight, toad);
            Assert.Contains(56, toad.Buffs.Estados);

            var trace = new List<string>();
            int diedAt = 0, mostSummons = 0;
            for (int turn = 0; turn < 3000 && toad.IsAlive && fight.RoundNumber <= 14; turn++)
            {
                await FightHandler.ApplyDuePendingAsync(null, fight);
                if (fight.CurrentFighter == toad && toad.IsAlive)
                {
                    await FightHandler.EngancheAsync(null, fight, toad, EffectEngine.AlEmpezarElTurno);
                    await FightHandler.EngancheAsync(null, fight, toad, EffectEngine.AlAcabarElTurno);
                }
                int summons = fight.Rojo.Count(f => f.IsAlive && f.EsInvocado);
                mostSummons = System.Math.Max(mostSummons, summons);
                if (fight.CurrentFighter == toad) trace.Add($"r{fight.RoundNumber} hp={toad.CurrentHP} summons={summons}");
                if (!toad.IsAlive) { diedAt = fight.RoundNumber; break; }
                fight.NextTurn();
            }
            Assert.True(mostSummons > 0, string.Join(" | ", trace));
            Assert.False(toad.IsAlive, string.Join(" | ", trace));
            Assert.Equal(13, diedAt);
        }

        [Fact]
        public async Task The_toad_kills_a_summon_of_his_beside_the_player()
        {
            var stats = DatabaseManager.GetMonsterGradeStats(Toad, 0);
            var burst = SpellCriteria.SpellOfLevel(DatabaseManager.GetMonsterGradeStats(3921, 0)?.StartingSpellLevelId ?? 0);
            if (stats == null || burst.Spell == 0) return;

            var player = new Fighter
            {
                Id = 9_970_603, Name = "P", TeamId = 0, CellId = 300, Level = 200, MaxHP = 5000, CurrentHP = 5000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
            };
            var toad = new Fighter
            {
                Id = -1, Name = "Toad", IsMonster = true, TeamId = 1, CellId = 200, Level = stats.Level, MaxHP = 5500,
                CurrentHP = 5500, MaxAP = 1, CurrentAP = 1, MaxMP = 3, CurrentMP = 3, MonsterId = Toad,
                SpellIds = stats.SpellIds, SpellGrades = stats.SpellGrades,
            };
            int beside = Enumerable.Range(0, Jondo.Unity.World.Maps.MapGeometry.MaxCells)
                                   .First(c => Jondo.Unity.World.Maps.MapGeometry.Distance(300, c) == 1
                                            && Jondo.Unity.World.Maps.MapGeometry.Distance(200, c) <= 6);
            var hordemon = new Fighter
            {
                Id = -2, Name = "Hordemon", IsMonster = true, TeamId = 1, CellId = beside, Level = stats.Level, MaxHP = 300,
                CurrentHP = 300, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, MonsterId = 3921, Invocador = toad.Id,
            };
            var fight = new FightInstance(1, 990_003_917);
            fight.AddPlayer(player); fight.AddMonster(toad); fight.AddMonster(hordemon);
            hordemon.Conducta = burst;
            await FightHandler.LanzarLaConductaAsync(null, fight, hordemon);

            var board = new MonsterTactics.Board
            {
                Fighters = new[] { toad, player, hordemon },
                Reach = (row, caster, from, aim) => EffectEngine.ReachOf(fight, caster, row, from, aim),
            };
            var options = MonsterTactics.Options(board, toad, FightHandler.TacticsOf(toad)).ToList();
            Assert.Contains(options, o => o.Spell.Id == 5225 && o.TargetCell == beside && o.Score > 0);
            var next = MonsterTactics.Next(board, toad, FightHandler.TacticsOf(toad));
            Assert.Equal(5225, next?.Spell.Id);
            Assert.Equal(beside, next!.TargetCell);
        }
    }
}
