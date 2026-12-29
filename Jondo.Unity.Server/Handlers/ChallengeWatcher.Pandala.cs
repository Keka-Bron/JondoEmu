using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Handlers
{
    public static partial class ChallengeWatcher
    {
        private sealed class AreaProgress
        {
            internal readonly Dictionary<long, int> Elements = new();
            internal readonly HashSet<long> RangedHits = new();
        }

        private static readonly ConditionalWeakTable<FightInstance, AreaProgress> _areas = new();
        private static AreaProgress ProgressInArea(FightInstance fight) => _areas.GetValue(fight, _ => new AreaProgress());

        private static async Task AreaTurnAsync(FightInstance fight, Fighter enemy)
        {
            if (enemy.EsInvocado || !enemy.IsAlive) return;
            if (enemy.MonsterId is 6386 or 2374 or 6458 && LateSpecialInPlay(fight, 514))
            {
                bool attacked = ProgressInArea(fight).RangedHits.Remove(enemy.Id);
                if (fight.RoundNumber >= 2 && !attacked)
                    await BreakOneAsync(fight, 514, "no ranged hit since the last turn");
            }
            if (fight.RoundNumber < 2) return;
            if (enemy.MonsterId is 6323 or 2593 && LateSpecialInPlay(fight, 481)
                && !fight.Azul.Any(a => a.IsAlive && MapGeometry.Distance(a.CellId, enemy.CellId) is >= 3 and <= 7))
                await BreakOneAsync(fight, 481, "no ally three to seven cells away");
            if (enemy.MonsterId is 6384 or 2469 && LateSpecialInPlay(fight, 512)
                && fight.Azul.Any(a => a.IsAlive && MapGeometry.Distance(a.CellId, enemy.CellId) <= 6))
                await BreakOneAsync(fight, 512, "ally too close at turn start");
        }

        private static async Task AreaDamageAsync(FightInstance fight, Fighter target, Fighter? source, int element)
        {
            if (target.TeamId != 1) return;
            if (LateSpecialInPlay(fight, 471) && target.Buffs.TieneEstado(1959))
                await BreakOneAsync(fight, 471, "hit through Wind Armour");
            if (source is not { TeamId: 0 }) return;
            if (target.MonsterId is 6386 or 2374 or 6458 && LateSpecialInPlay(fight, 514)
                && element != PushElement && MapGeometry.Distance(source.CellId, target.CellId) > 1)
                ProgressInArea(fight).RangedHits.Add(target.Id);
            if (element is < 1 or > 4) return;
            if (LateSpecialInPlay(fight, 484))
            {
                var history = ProgressInArea(fight).Elements;
                history[target.Id] = history.GetValueOrDefault(target.Id) | (1 << (element - 1));
            }
            if (LateSpecialInPlay(fight, 483))
            {
                // 17071/17075 check the one-turn states applied to the individual
                // attacker by the area's spells. Neutral is not among the four.
                int marker = element switch { 1 => 1989, 2 => 1991, 3 => 1992, _ => 1990 };
                if (!source.Buffs.TieneEstado(marker))
                    await BreakOneAsync(fight, 483, "attacker lacks the corresponding elemental memory");
            }
        }

        private static bool IsKin(int id) => id is 6204 or 6214 or 6215 or 2511 or 2398;
        private static bool IsKang(int id) => id is 6212 or 6213 or 6216 or 6217 or 2512 or 2412;

        private static async Task AreaDeathAsync(FightInstance fight, Fighter victim)
        {
            if (victim.EsInvocado) return;
            if (IsKin(victim.MonsterId))
            {
                if (LateSpecialInPlay(fight, 468) && fight.Rojo.Any(f => !f.EsInvocado && f.IsAlive && IsKang(f.MonsterId)))
                    await BreakOneAsync(fight, 468, "Kang-Fu disciple still alive");
                if (LateSpecialInPlay(fight, 469) && victim.MonsterId is 6215 or 2398
                    && !victim.Buffs.TieneEstado(1958) && !MonsterTactics.IsInvisible(victim))
                    await BreakOneAsync(fight, 469, "visible Kurookin");
                if (LateSpecialInPlay(fight, 478) && !victim.Buffs.TieneEstado(1965))
                    await BreakOneAsync(fight, 478, "Wukin disciple without Headwind");
            }
            if (IsKang(victim.MonsterId))
            {
                if (LateSpecialInPlay(fight, 467) && fight.Rojo.Any(f => !f.EsInvocado && f.IsAlive && IsKin(f.MonsterId)))
                    await BreakOneAsync(fight, 467, "Kin-Fu disciple still alive");
                if (LateSpecialInPlay(fight, 472) && !victim.Buffs.TieneEstado(1960))
                    await BreakOneAsync(fight, 472, "Kang-Fu disciple without Rinku");
            }
            if (LateSpecialInPlay(fight, 484) && ProgressInArea(fight).Elements.GetValueOrDefault(victim.Id) != 15)
                await BreakOneAsync(fight, 484, "missing an element on the defeated monster");
        }
    }
}
