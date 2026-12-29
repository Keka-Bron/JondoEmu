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
            internal readonly HashSet<long> Mirrors = new();
            internal readonly HashSet<long> Lotus = new();
            internal readonly HashSet<long> Restored = new();
            internal readonly Dictionary<long, HashSet<long>> Copies = new();
            internal readonly HashSet<long> Jars = new();
            internal readonly Dictionary<long, long> BombVictims = new();
            internal (int Round, int Turn, long Victim)? TanukiKill;
        }

        private static readonly ConditionalWeakTable<FightInstance, AreaProgress> _areas = new();
        private static AreaProgress ProgressInArea(FightInstance fight) => _areas.GetValue(fight, _ => new AreaProgress());

        internal static async Task AreaSummonedAsync(FightInstance fight, Fighter summoner, Fighter summon)
        {
            if (summon.MonsterId is 6655 or 6689 && LateSpecialInPlay(fight, 534))
                await BreakOneAsync(fight, 534, "demonic arm summoned");
            if (summoner.MonsterId is 6390 or 2483 && summon.MonsterId == 6396 && LateSpecialInPlay(fight, 500))
            {
                var history = ProgressInArea(fight).Copies;
                if (!history.TryGetValue(summoner.Id, out var copies))
                    history[summoner.Id] = copies = new HashSet<long>();
                if (copies.Add(summon.Id) && copies.Count >= 8)
                    await MeetOneAsync(fight, 500, "eight copies by the same Bakazako");
            }
        }

        private static async Task AreaAllyEndAsync(FightInstance fight, Fighter ally)
        {
            if (!ally.IsAlive) return;
            if (LateSpecialInPlay(fight, 488))
            {
                int distance = fight.Rojo.Where(x => x.IsAlive)
                    .Select(x => MapGeometry.Distance(ally.CellId, x.CellId)).DefaultIfEmpty(3).Min();
                if (distance is < 2 or > 5)
                    await BreakOneAsync(fight, 488, "nearest enemy outside the two to five cell range");
            }
            if (LateSpecialInPlay(fight, 475) && ally.Buffs.TieneEstado(3458)
                && fight.Rojo.Any(x => x.IsAlive && x.MonsterId is 6222 or 2527
                    && MapGeometry.Distance(x.CellId, ally.CellId) == 1))
                await MeetOneAsync(fight, 475, "teapot next to Parashukoui");
            if (LateSpecialInPlay(fight, 487) && fight.RoundNumber >= 2 && !ally.Buffs.TieneEstado(1896))
                await BreakOneAsync(fight, 487, "ended outside Firefoux glyph");
            if (LateSpecialInPlay(fight, 507) && !ally.Buffs.TieneEstado(2020))
                await BreakOneAsync(fight, 507, "ended outside lantern glyph");
        }

        internal static Task AreaControlTakenAsync(FightInstance fight, Fighter monster)
            => monster.MonsterId is 6655 or 6689 && monster.SeizedByAFoe && LateSpecialInPlay(fight, 537)
                ? MeetOneAsync(fight, 537, "player took control of a demonic arm") : Task.CompletedTask;

        internal static Task AreaTrapTriggeredAsync(FightInstance fight)
            => LateSpecialInPlay(fight, 470) ? BreakOneAsync(fight, 470, "Stratus triggered") : Task.CompletedTask;

        private static async Task AreaRegeneratedAsync(FightInstance fight, Fighter target)
        {
            if (LateSpecialInPlay(fight, 524)) await BreakOneAsync(fight, 524, "Yokianzhi regenerated");
            if (LateSpecialInPlay(fight, 523) && target.CurrentHP >= target.MaxHP)
                ProgressInArea(fight).Restored.Add(target.Id);
        }

        private static async Task AreaAllyStartAsync(FightInstance fight, Fighter ally)
        {
            if (!ally.IsAlive || ally.EsInvocado) return;
            if (LateSpecialInPlay(fight, 476)
                && fight.Glifos.Any(g => !g.Gastado && g.Hechizo == 17054 && g.Centro == ally.CellId))
                await MeetOneAsync(fight, 476, "started at the centre of the stone garden");
            if (fight.RoundNumber >= 2 && LateSpecialInPlay(fight, 477)
                && fight.Rojo.Any(x => x.IsAlive && x.MonsterId is 6221 or 2414)
                && !ally.Buffs.TieneEstado(1976))
                await BreakOneAsync(fight, 477, "no percussion before ally turn");
        }

        private static async Task AreaTurnAsync(FightInstance fight, Fighter enemy)
        {
            if (enemy.EsInvocado || !enemy.IsAlive) return;
            if (LateSpecialInPlay(fight, 473) && enemy.MonsterId is 6218 or 6219 or 6220 or 6221 or 6222 or 6223 or 2598 or 2434 or 2527 or 2414
                && fight.Glifos.Any(g => !g.Gastado && (g.Hechizo == 17032 || g.Hechizo is >= 16708 and <= 16712 or 16787)
                    && g.Casillas.Contains(enemy.CellId)))
                await BreakOneAsync(fight, 473, "Tanuki started in a geoglyph");
            if (enemy.MonsterId == 6219 && LateSpecialInPlay(fight, 479) && ProgressInArea(fight).Mirrors.Remove(enemy.Id))
                await BreakOneAsync(fight, 479, "mirror caster took no damage");
            if (enemy.MonsterId == 6393 && fight.RoundNumber >= 2 && LateSpecialInPlay(fight, 505)
                && !enemy.Buffs.TieneEstado(2071))
                await BreakOneAsync(fight, 505, "Onigori did not change direction");
            if (enemy.MonsterId is >= 6467 and <= 6478)
            {
                int challenge = enemy.MonsterId < 6473 ? 529 : 522;
                if (LateSpecialInPlay(fight, challenge) && ProgressInArea(fight).Lotus.Remove(enemy.Id)
                    && fight.Rojo.Any(x => x != enemy && x.IsAlive && !x.EsInvocado
                        && x.MonsterId is >= 6467 and <= 6478 && (x.MonsterId < 6473) == (enemy.MonsterId < 6473)
                        && !x.Buffs.TieneEstado(2114)))
                    await BreakOneAsync(fight, challenge, "another Yokianzhi has not become a Lotus");
            }
            if (enemy.MonsterId is 6391 or 2470 && LateSpecialInPlay(fight, 502)
                && fight.Rojo.Any(x => x.IsAlive && x.MonsterId == 6401 && x.Invocador == enemy.Id))
                await BreakOneAsync(fight, 502, "offering still alive at summoner's turn");
            if (enemy.MonsterId is 6392 or 2477 && LateSpecialInPlay(fight, 504))
            {
                MapManager.LosBlockingCells.TryGetValue(fight.MapId, out var walls);
                var blocked = fight.Azul.Concat(fight.Rojo).Where(f => f.IsAlive && f != enemy)
                    .Select(f => f.CellId).ToHashSet();
                if (walls != null) blocked.UnionWith(walls);
                if (fight.Azul.Any(a => a.IsAlive && !MonsterTactics.IsInvisible(a)
                    && MapGeometry.HasLineOfSight(enemy.CellId, a.CellId, blocked)))
                    await BreakOneAsync(fight, 504, "Tsume-bozu sees an opponent");
            }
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
            if (target.MonsterId == 6219 && LateSpecialInPlay(fight, 479))
                ProgressInArea(fight).Mirrors.Remove(target.Id);
            // The second pupil (2025) replaces the first marker (2024).
            if (target.MonsterId is 6389 or 2564 && LateSpecialInPlay(fight, 497)
                && !target.Buffs.TieneEstado(2025))
                await BreakOneAsync(fight, 497, "Madura lacks the second pupil");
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

        private static bool RequiresAreaSuccess(int id) => id is 452 or 461 or 474 or 475 or 476 or 480 or 500 or 501 or 537;

        internal static bool IsKwapa(int id)
            => id is 6203 or 6229 or 6230 or 6231 or 6247 or 2590 or 2591 or 2592 or 2510;

        private static async Task KwapaDeathAsync(FightInstance fight, Fighter victim, Fighter? killer)
        {
            int source = killer?.MonsterId ?? 0;
            if (LateSpecialInPlay(fight, 451) && source != 6233)
                await BreakOneAsync(fight, 451, "not defeated by the explosive Bombombre");
            if (LateSpecialInPlay(fight, 452) && killer != victim && IsKwapa(source))
                await MeetOneAsync(fight, 452, "Kwapa killed another Kwapa");
            // 16873 treats the normal and rare forms as the same family.
            foreach (var (id, _) in fight.ChallengesFixed.ToArray())
            {
                if (fight.ChallengesBroken.Contains(id)) continue;
                bool wrong = id switch
                {
                    457 => source is not (6203 or 2590),
                    458 => source is not (6229 or 2592),
                    459 => source is not (6230 or 2591),
                    460 => source is not (6231 or 2510),
                    _ => false
                };
                if (wrong) await BreakOneAsync(fight, id, "wrong family of Kwapa");
            }

            // Bombombres are consumed on explosion. Two different summoned
            // bombs of the same template must not count as one explosion.
            if (LateSpecialInPlay(fight, 461) && killer is { MonsterId: 6233 })
            {
                var history = ProgressInArea(fight).BombVictims;
                if (!history.TryAdd(killer.Id, victim.Id) && history[killer.Id] != victim.Id)
                    await MeetOneAsync(fight, 461, "two different Kwapas with the same bomb");
            }
        }

        private static async Task AreaDeathAsync(FightInstance fight, Fighter victim, Fighter? killer)
        {
            if (victim.MonsterId is 6233 or 6234 && killer is { TeamId: 0 } && LateSpecialInPlay(fight, 453))
                await BreakOneAsync(fight, 453, "ally killed a Bombombre");
            if (victim.MonsterId == 6225 && killer is { TeamId: 0 } && LateSpecialInPlay(fight, 474)
                && ProgressInArea(fight).Jars.Add(victim.Id) && ProgressInArea(fight).Jars.Count >= 10)
                await MeetOneAsync(fight, 474, "ten different jars");
            if (victim.MonsterId == 6396 && LateSpecialInPlay(fight, 499) && !victim.Buffs.TieneEstado(2020))
                await BreakOneAsync(fight, 499, "copy defeated without lantern");
            if (victim.EsInvocado) return;
            if (victim.MonsterId is >= 6467 and <= 6478 && LateSpecialInPlay(fight, 523)
                && !ProgressInArea(fight).Restored.Contains(victim.Id))
                await BreakOneAsync(fight, 523, "defeated without a complete Lotus regeneration");
            if (victim.MonsterId is 6389 or 2564 && LateSpecialInPlay(fight, 498)
                && (victim.Buffs.TieneEstado(2024) || victim.Buffs.TieneEstado(2025)))
                await BreakOneAsync(fight, 498, "Madura still has a pupil");
            if (victim.MonsterId is 6392 or 2477 && LateSpecialInPlay(fight, 503)
                && !victim.Buffs.TieneEstado(2042))
                await BreakOneAsync(fight, 503, "Tsume-bozu below maximum size");
            if (victim.MonsterId is 6383 or 2370 or 6460 or 6459 && LateSpecialInPlay(fight, 511)
                && !victim.Buffs.TieneEstado(2084))
                await BreakOneAsync(fight, 511, "Tsukinochi missing reflective crescent");
            if (victim.MonsterId is 6321 or 2415 && LateSpecialInPlay(fight, 482)
                && !victim.Buffs.TieneEstado(1988))
                await BreakOneAsync(fight, 482, "Bulbuisson killed without return damage");
            if (IsKwapa(victim.MonsterId)) await KwapaDeathAsync(fight, victim, killer);
            if (victim.MonsterId is 6219 or 6220 or 6221 or 6222 or 6223 or 2598 or 2434 or 2527 or 2414
                && killer is { TeamId: 0 } && LateSpecialInPlay(fight, 480))
            {
                var state = ProgressInArea(fight);
                if (state.TanukiKill is { } prior && prior.Round == fight.RoundNumber
                    && prior.Turn == fight.TurnSlot && prior.Victim != victim.Id)
                    await MeetOneAsync(fight, 480, "two Tanukis in one turn");
                state.TanukiKill = (fight.RoundNumber, fight.TurnSlot, victim.Id);
            }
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
