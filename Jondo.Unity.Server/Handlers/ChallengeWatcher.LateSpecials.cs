using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    public static partial class ChallengeWatcher
    {
        private const int PacifistState = 218;
        private const int NecronyxState = 571;
        private const int ChocomatosisState = 952;
        private const int NeverResurrectAnEnemyMoreThanTwice = 1083;
        private const int EnemyAllySwapBetweenTurns = 1081;
        private const int MalamebaDeadline = 1077;
        private const int MalamebaMonsterId = 3822;

        private sealed class LateSpecialState
        {
            internal readonly System.Collections.Generic.Dictionary<long, int> SwapDeadline = new();
            internal readonly System.Collections.Generic.Dictionary<long, int> RequiredElement = new();
            internal bool MinaComplete;
            internal bool NowelSeparated;
            internal bool HalfKilled;
            internal int FirstHour;
            internal readonly object Gate = new object();
            internal readonly System.Collections.Generic.Dictionary<long, int> EnemyResurrections = new();
            internal readonly System.Collections.Generic.HashSet<long> Displacers = new();
            internal readonly System.Collections.Generic.Dictionary<long, int> FleaRounds = new();
            internal readonly System.Collections.Generic.Dictionary<long, SwapCycle> SwapCycles = new();
        }

        internal static void MinaHit(FightInstance fight, Fighter caster, Fighter target, int element)
        {
            // 26305 uses elemental hit events even while the boss is invulnerable.
            if (target.MonsterId != 107 || !LateSpecialInPlay(fight, 1046)) return;
            var state = LateState(fight);
            if (state.RequiredElement.TryGetValue(caster.Id, out int wanted) && wanted == element)
                state.RequiredElement.Remove(caster.Id);
        }

        internal static void MinaVulnerable(FightInstance fight)
        {
            if (LateSpecialInPlay(fight, 1046)) LateState(fight).MinaComplete = true;
        }

        private static async Task CheckMarkedHitAsync(FightInstance fight, Fighter source, Fighter target)
        {
            // Paired / unpaired glyphs both apply 4273 for one turn.
            if (LateSpecialInPlay(fight, 1047) && !target.EsInvocado && target.MonsterId != 1045 &&
                !target.Buffs.TieneEstado(4273))
                await BreakRuleAsync(fight, Challenges.BossRule.KimboGlyphFirst, "hit before disciple glyph");
            if (target.MonsterId == 4447 && LateSpecialInPlay(fight, 1082))
            {
                for (int id = 390; id <= 397; id++)
                    if (target.Buffs.TieneEstado(id) && !source.Buffs.TieneEstado(id))
                    {
                        await BreakRuleAsync(fight, Challenges.BossRule.OnlyLinkedShell, "unlinked shell hit");
                        break;
                    }
            }
            if (target.MonsterId == 872 && LateSpecialInPlay(fight, 1279) &&
                LateState(fight).NowelSeparated && !LateState(fight).HalfKilled)
                await BreakRuleAsync(fight, Challenges.BossRule.SeparatedNowel, "Papa Nowel hit after separation");
        }

        private static async Task CheckMarkedKillAsync(FightInstance fight, Fighter target)
        {
            if (LateSpecialInPlay(fight, 1279))
            {
                var state = LateState(fight);
                if (target.MonsterId == 874) state.HalfKilled = true;
                if (target.MonsterId == 872 && !state.HalfKilled)
                    await BreakRuleAsync(fight, Challenges.BossRule.SeparatedNowel, "Papa Nowel died before his half");
            }
            if (target.EsInvocado || target.EsIlusion) return;
            if (LateSpecialInPlay(fight, 1004) && !target.Buffs.TieneEstado(4308))
                await BreakRuleAsync(fight, Challenges.BossRule.PirateBarrelMark, "enemy died before barrel effect");
            if (target.MonsterId is not (3833 or 3835) && LateSpecialInPlay(fight, 1078))
            {
                var clock = fight.Rojo.FirstOrDefault(x => x.MonsterId == 3833);
                if (clock == null) return;
                int hour = Enumerable.Range(221, 12).FirstOrDefault(id => clock.Buffs.TieneEstado(id));
                if (hour == 0) return;
                var state = LateState(fight);
                if (state.FirstHour == 0) state.FirstHour = hour;
                else if (state.FirstHour != hour)
                    await BreakRuleAsync(fight, Challenges.BossRule.VortexHour, "kills at different hours");
            }
        }

        private sealed class SwapCycle
        {
            internal bool HasCompletedFirstTurn;
            internal bool InTurn;
            internal bool SwappedSinceLastTurn;
        }

        // 26032 grade 3 gives each of the five starting templates a 20% draw.
        // Copies summoned during the encounter are not additional starting dolls.
        private static bool IsDoll(Fighter f) => !f.EsInvocado && f.MonsterId is 673 or 675 or 676 or 677 or 681;
        private static bool IsLivingDoll(Fighter f) => f.IsAlive && IsDoll(f);

        internal static async Task MarkNextDollAsync(FightInstance fight, Fighter? fallen = null)
        {
            var dolls = fight.Rojo.Where(f => f != fallen && IsLivingDoll(f)).ToArray();
            if (dolls.Length == 0)
            {
                fight.ChallengeTargets.Remove(1027);
                return;
            }
            await SenalarAsync(fight, 1027, dolls[_dado.Next(dolls.Length)]);
        }

        private static async Task MarkAllyAsync(FightInstance fight, int challenge)
        {
            var allies = fight.Azul.Where(a => a.IsAlive && !a.EsInvocado && !a.IsMonster).ToArray();
            if (allies.Length != 0)
                await SenalarAsync(fight, challenge, allies[_dado.Next(allies.Length)]);
        }

        private static async Task CheckSightTargetAsync(FightInstance fight, Fighter boss)
        {
            if (!fight.ChallengeTargets.Remove(1098, out long id)) return;
            var target = fight.Buscar(id);
            if (target is { IsAlive: true })
            {
                MapManager.LosBlockingCells.TryGetValue(fight.MapId, out var walls);
                var blocked = fight.Azul.Concat(fight.Rojo)
                    .Where(f => f.IsAlive && f != target && f != boss)
                    .Select(f => f.CellId).ToHashSet();
                if (walls != null) blocked.UnionWith(walls);
                if (Jondo.Unity.World.Maps.MapGeometry.HasLineOfSight(boss.CellId, target.CellId, blocked))
                    return;
            }
            await BreakRuleAsync(fight, Challenges.BossRule.BelladonnaSight, "marked ally out of sight");
        }

        private static readonly ConditionalWeakTable<FightInstance, LateSpecialState> _lateSpecialStates = new();

        private static LateSpecialState LateState(FightInstance fight) => _lateSpecialStates.GetValue(fight, _ => new LateSpecialState());

        // Jeu du Chaloeil assigns 367..372 by fixed cells. Compare the faces
        // rather than the cell ids so moving to another identical die stays legal.
        internal static async Task CheckDieFaceAsync(FightInstance fight, int start, int end)
        {
            if (start == end) return;
            var face = SpellEffects.De(6459, 1).FirstOrDefault(row => row.EffectId == 950 &&
                row.Value is >= 367 and <= 372 && row.CeldasFijas.Contains(start));
            if (face != null && !face.CeldasFijas.Contains(end))
                await BreakRuleAsync(fight, Challenges.BossRule.SameDieFace, "ended on a different die face");
        }

        private static bool LateSpecialInPlay(FightInstance fight, int id)
        {
            foreach (var (fixedId, _) in fight.ChallengesFixed)
                if (fixedId == id && !fight.ChallengesBroken.Contains(id)) return true;
            return false;
        }

        private static async Task CheckSpecialFinishAsync(FightInstance fight, Fighter dead, Fighter killer)
        {
            if (dead.EsInvocado || dead.EsIlusion) return;
            if (LateSpecialInPlay(fight, 1006) && !dead.Buffs.TieneEstado(1362)
                && !fight.Rojo.Any(x => x.IsAlive && x.Buffs.TieneEstado(1362)))
                await BreakRuleAsync(fight, Challenges.BossRule.RequireIntrepidEnemy,
                                     "no Intrepid enemy at the kill");
            if (LateSpecialInPlay(fight, 1089) && dead.MonsterId != 5812 &&
                !dead.Buffs.TieneEstado(1199) && !dead.Buffs.TieneEstado(1203))
                await BreakRuleAsync(fight, Challenges.BossRule.MoonPhaseKills,
                                     "enemy defeated outside new or full moon");
            if (LateSpecialInPlay(fight, 1092) && dead.MonsterId is >= 5991 and <= 5995
                && fight.Rojo.Any(x => x.MonsterId == 5990 && x.IsAlive))
                await BreakRuleAsync(fight, Challenges.BossRule.MiseryFirstAndCollect,
                                     "Misery was not defeated first");
            if (LateSpecialInPlay(fight, 1096) && dead.MonsterId is not (6655 or 6689)
                && killer?.MonsterId is not (6655 or 6689))
                await BreakRuleAsync(fight, Challenges.BossRule.DemonicArmFinish,
                                     "enemy not finished by a demonic arm");
        }

        internal static async Task SpecialTriggerAsync(FightInstance fight, Fighter target, string trigger)
        {
            if (trigger == "EOFF1882" && LateSpecialInPlay(fight, 1042))
                await BreakRuleAsync(fight, Challenges.BossRule.KeepFiresOut, "a fire was rekindled");
            if (trigger == "DBE" && target.MonsterId == 5812 && LateSpecialInPlay(fight, 1089))
                await BreakRuleAsync(fight, Challenges.BossRule.MoonPhaseKills, "the lunar orb was struck");
        }

        /// <summary>Pacifist (state 218) may never be applied to an ally in Klim or Nileza.</summary>
        public static async Task LateSpecialStateAddedAsync(FightInstance fight,
                                                             Fighter target, int state)
        {
            if (state == 534 && target.TeamId == 0 && LateSpecialInPlay(fight, 1084))
                Notes(fight).Ghouled.Add(target.Id);
            if (state == 1559 && target.MonsterId == 5990 && LateSpecialInPlay(fight, 1092))
                Notes(fight).CollectionRound = fight.RoundNumber;

            if (state == PacifistState && target.TeamId == 0)
                await BreakRuleAsync(fight, Challenges.BossRule.NoPacifistAllies,
                                     $"{target.Name} enters Pacifist state");

            if (target.TeamId == 1 && state == 6311 && target.MonsterId != 8037 && LateSpecialInPlay(fight, 2086))
                await BreakRuleAsync(fight, Challenges.BossRule.OnlyHuntBoss, "altar affected another enemy");
            if (target.TeamId == 1 && state == 4258 && LateSpecialInPlay(fight, 1009))
                LateState(fight).SwapDeadline.TryAdd(target.Id, fight.RoundNumber + 2);
            if (target.MonsterId == 872 && state == 17 && LateSpecialInPlay(fight, 1279))
                LateState(fight).NowelSeparated = true;
            if (target.TeamId == 0 && state is >= 2726 and <= 2729 && LateSpecialInPlay(fight, 1046))
                LateState(fight).RequiredElement[target.Id] = state switch { 2726 => 2, 2727 => 3, 2728 => 4, _ => 1 };

            // Challenge spell 29357 removes the player's pending marker on EON952.
            if (state == ChocomatosisState && target.TeamId == 0
                && RuleInPlay(fight, Challenges.BossRule.EachAllyEntersChocomatosis))
                Notes(fight).AlliesWithoutChocomatosis?.Remove(target.Id);

            // Catalogue challenge spells 26011 and 26012 watch EON571 on non-boss enemies.
            if (state == NecronyxState && target.TeamId == 1)
            {
                foreach (int id in WithRule(fight, Challenges.BossRule.NoEarlyNecronyx))
                {
                    if (OtherThanLivingBoss(fight, target, id))
                        await BreakOneAsync(fight, id, $"{target.Name} enters Necronyx before the boss dies");
                }
            }
        }

        private static async Task CheckDiseaseDamageAsync(FightInstance fight,
                                                          Fighter source, Fighter target)
        {
            if (!RuleInPlay(fight, Challenges.BossRule.NoDiseasedAllyDamage)) return;

            // The original check (spell 26047) uses the seven disease states 1615–1621.
            if (source.Buffs.Estados.Any(state => state is >= 1615 and <= 1621))
                await BreakRuleAsync(fight, Challenges.BossRule.NoDiseasedAllyDamage,
                                     $"{source.Name} damages {target.Name} while diseased");
        }

        /// <summary>Counts successful enemy resurrections; a third resurrection breaks challenge 1083.</summary>
        public static async Task LateSpecialEnemyResurrectedAsync(FightInstance fight,
                                                                   Fighter revived)
        {
            if (revived.TeamId != 1 || revived.MonsterId == 4744
                || !LateSpecialInPlay(fight, NeverResurrectAnEnemyMoreThanTwice)) return;
            int count;
            var notes = LateState(fight);
            lock (notes.Gate)
            {
                notes.EnemyResurrections.TryGetValue(revived.Id, out count);
                count = notes.EnemyResurrections[revived.Id] = count + 1;
            }
            if (count > 2)
                await BreakOneAsync(fight, NeverResurrectAnEnemyMoreThanTwice,
                                $"{revived.Name} is resurrected for the {count}th time");
        }

        /// <summary>
        /// At each enemy turn start after its first completed turn, challenge 1081 requires that enemy
        /// to have swapped cells with an ally during the interval since its previous turn.
        /// </summary>
        public static async Task LateSpecialEnemyTurnStartedAsync(FightInstance fight,
                                                                    Fighter enemy)
        {
            if (enemy.TeamId == 0 || !enemy.IsAlive) return;
            if (enemy.MonsterId == MalamebaMonsterId && LateSpecialInPlay(fight, MalamebaDeadline))
                await BreakOneAsync(fight, MalamebaDeadline,
                                    $"{enemy.Name} starts its next turn before being defeated");

            if (!LateSpecialInPlay(fight, EnemyAllySwapBetweenTurns)) return;
            var notes = LateState(fight);
            bool failed = false;
            lock (notes.Gate)
            {
                if (!notes.SwapCycles.TryGetValue(enemy.Id, out var cycle))
                    notes.SwapCycles[enemy.Id] = cycle = new SwapCycle();
                if (cycle.HasCompletedFirstTurn && !cycle.SwappedSinceLastTurn) failed = true;
                if (cycle.HasCompletedFirstTurn) cycle.SwappedSinceLastTurn = false;
                cycle.InTurn = true;
            }
            if (failed)
                await BreakOneAsync(fight, EnemyAllySwapBetweenTurns,
                                $"{enemy.Name} starts its turn without swapping with an ally since its previous turn");
        }

        public static void LateSpecialEnemyTurnEnded(FightInstance fight, Fighter enemy)
        {
            if (enemy.TeamId == 0 || !LateSpecialInPlay(fight, EnemyAllySwapBetweenTurns)) return;
            var notes = LateState(fight);
            lock (notes.Gate)
            {
                if (!notes.SwapCycles.TryGetValue(enemy.Id, out var cycle))
                    notes.SwapCycles[enemy.Id] = cycle = new SwapCycle();
                cycle.HasCompletedFirstTurn = true;
                cycle.InTurn = false;
                cycle.SwappedSinceLastTurn = false;
            }
        }

        /// <summary>Call only for a completed position exchange, not a push or a pull.</summary>
        public static void LateSpecialPositionsSwapped(FightInstance fight, Fighter first, Fighter second)
        {
            if (first.TeamId == second.TeamId || !LateSpecialInPlay(fight, EnemyAllySwapBetweenTurns)) return;
            var enemy = first.TeamId == 1 ? first : second;
            var notes = LateState(fight);
            lock (notes.Gate)
            {
                if (notes.SwapCycles.TryGetValue(enemy.Id, out var cycle)
                    && cycle.HasCompletedFirstTurn && !cycle.InTurn)
                    cycle.SwappedSinceLastTurn = true;
            }
        }

    }
}
