using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// What a won fight pays, shared among the players who won it: worked out once, for all of
    /// them, before anybody is shown the end.
    /// </summary>
    /// <remarks>
    /// ─── What is measured ─────────────────────────────────────────────────────────────────
    ///
    /// The follow capture ("Combate/entrar a combate con listo automatico y entrada automatica
    /// siguiendo a lider de grupo-combate-victoria") ends two fights won by two players, levels
    /// 447 and 354, and each jyg lists BOTH players' gains -- experience, kamas and items -- to
    /// both of them:
    ///
    ///   one monster     447: 11 xp,  9 kamas, 6903 and 287     354: 25 xp,  4 kamas, 287
    ///   four monsters   447: 343 xp, 30 kamas, 6898 ×2, 6903, 6902   354: 589 xp, 17 kamas, 6903, 6902
    ///
    /// So the items are rolled for each player on his own, the kamas are one sum cut in two
    /// unequal parts, and the experience is each player's own.
    ///
    /// ─── Where the experience comes from: the client ─────────────────────────────────────
    ///
    /// The client works the experience out itself, for the tooltip of a monster group (see
    /// <see cref="CombatExperience"/>): the monsters' gradeXp, the group bonus, the levels' ratio,
    /// each player's part up to two and a half times the strongest monster, and his wisdom. The
    /// challenges the fight met go on top, shared; a defeat pays nothing, as in the two captured
    /// ones. The kamas are cut by prospecting.
    /// </remarks>
    public static partial class FightHandler
    {
        /// <summary>What one player takes out of a won fight.</summary>
        internal sealed class Reward
        {
            public long Xp { get; set; }

            /// <summary>What the higher characters of his account multiplied it by (<see cref="SecondaryCharacters"/>).</summary>
            public int ExperienceMultiplier { get; set; } = 1;
            public long Kamas { get; set; }
            public Dictionary<int, int> Loot { get; set; } = new();
            public bool SoulCaptureSettled { get; set; }
            public int? CapturedSoulStone { get; set; }
            public Jondo.Unity.Protocol.Game.FightLineageExperienceData? Lineage { get; set; }

            /// <summary>The perfect pieces of the random loot inside <see cref="Loot"/>, with their exo.</summary>
            public List<RandomLoot.Drop> Perfect { get; set; } = new();

            /// <summary>
            /// What of <see cref="Loot"/> dropped for him alone -- off a row whose criterion names a
            /// quest or one he must not hold yet (<see cref="CriterionBindsToWinner"/>), a divine
            /// Truk, an NPC's harvest --: kept by the character who earned it when the loot is
            /// routed (<see cref="RouteSharedLoot"/>).
            /// </summary>
            public Dictionary<int, int> Own { get; set; } = new();
        }

        /// <summary>The group bonus to experience, by how many players count for it.</summary>
        internal static readonly double[] GroupCoefficients = CombatExperience.GroupCoefficients;

        /// <summary>Each fight's shares, from the moment it is decided to the last player's end.</summary>
        private static readonly ConcurrentDictionary<long, Dictionary<long, Reward>> _rewards = new();

        // The planned share already includes bonuses and limits. Socketless participants
        // earn the same levels and points; only connected players need the level-up packets.
        private static bool ApplyFightExperience(SessionState state, long xp)
        {
            if (xp <= 0) return false;
            state.Experience += xp;
            int level = ExperienceTable.LevelForXp(state.Experience);
            if (level <= state.CharacterLevel) return false;

            int points = 5 * (Math.Min(level, MaxLevelWithPoints) - Math.Min(state.CharacterLevel, MaxLevelWithPoints));
            state.CharacterRemainingPoints += points;
            Program.LogDebug($"[Fight] Level up! {state.CharacterLevel} -> {level} (+{points} points).");
            state.CharacterLevel = level;
            return true;
        }

        private static void GiveFightKamas(SessionState state, long kamas)
        {
            if (kamas <= 0) return;
            state.Kamas += kamas;
            CharacterStatistics.Add(state.CharacterId, CharacterStatistics.FightKamas, kamas);
        }

        /// <summary>
        /// One player's experience out of the monsters' gradeXp, alone or in a group: the
        /// client's own sum (<see cref="CombatExperience.Share"/>).
        /// </summary>
        internal static long XpShare(long baseXp, int level, IReadOnlyList<int> levels, int strongestMonster,
                                     int totalMonsterLevel, int wisdom = 0)
            => CombatExperience.Share(baseXp, level, levels, strongestMonster, totalMonsterLevel, wisdom);

        /// <summary>One player's kamas out of the fight's: his prospecting's part of the team's.</summary>
        internal static long KamasShare(long total, int prospecting, IReadOnlyList<int> prospectings)
        {
            if (total <= 0 || prospectings.Count <= 1) return Math.Max(0, total);
            long sum = prospectings.Sum(p => (long)Math.Max(1, p));
            return (long)Math.Floor((double)total * Math.Max(1, prospecting) / sum);
        }

        /// <summary>Use the same chance and temporary bonuses as the character sheet.
        /// Round once after adding all sources of chance, including scrolled points.</summary>
        internal static int ProspectingOf(GameSession session)
            => ProspectingFrom(session.State.TotalChance, Equipment.Bonuses(session),
                               Alterations.Bonuses(session.CharacterId));

        internal static int ProspectingFrom(int chance, IReadOnlyDictionary<int, long> gear,
                                              IReadOnlyDictionary<int, long> temporary)
        {
            long Bonus(int id) => gear.GetValueOrDefault(id) + temporary.GetValueOrDefault(id);
            long Total(int id) => Bonus(id) + (id == Stat.Chance ? chance : 0);
            long prospecting = CharacteristicCatalogue.Default.BaseValueOf(Stat.Prospecting)
                + CharacteristicRules.GivenByCharacteristics(Stat.Prospecting, Total) + Bonus(Stat.Prospecting);
            return (int)Math.Clamp(prospecting, int.MinValue, int.MaxValue);
        }

        /// <summary>
        /// What prospecting multiplies a drop's chance by: the client's own formula, Lua 106 of its
        /// luaformulasdataroot, which its bestiary and item tooltips apply to the prospecting above
        /// a hundred (BestiaryTabUI.GetFinalDropCoeff, Cpp2IL of 3.6.10.11). A curve that starts at
        /// ×1 for a hundred and stops at ×2.5 -- about ×2.24 at 400, ×2.47 at 600 --, the cap the
        /// game has had since 2.71 («le coeff de drop est capé à x2.5»).
        /// </summary>
        internal static double DropMultiplier(int prospecting)
        {
            const double slope = 85, half = 150, top = 117, maxMultiplier = 1.5, toOne = 0.26;
            double bonus = prospecting - 100;
            double curve = top * (1 / (1 + Math.Exp(-((bonus - half) / slope)))) / 100;
            return Math.Min(2.5, Math.Max(1, 1 + maxMultiplier * curve - toOne));
        }

        // A revived Calciné still belongs to the original group. Roll once for each
        // member, including repeated templates, and never for a summon or an illusion.
        internal static IEnumerable<Fighter> PayingMonsters(FightInstance fight)
            => fight.Rojo.Where(m => m.IsMonster && m.BeatenAsGroupMember && !m.EsIlusion
                && (!Withdrew(fight) || (!m.IsAlive && m.MonsterId != Managers.Gargandias.Titan)));

        /// <summary>
        /// The shares of a won fight against monsters, for every player who won it: each one's
        /// experience with the challenges' bonus, the kamas cut among them, and the items rolled for
        /// each one in his own session. A dream's fights are not cut: in the four-player dream
        /// capture every player gets the same experience and the same items.
        /// </summary>
        /// <remarks>
        /// And a dream's fights pay the dream's loot, not the monsters' (see <see cref="DreamLootOf"/>):
        /// in the jyg of the invitation capture (frame 5572) each of the four players has 17 dream
        /// reflections, one of them a Runa astral legendaria too, and none of them a kama or
        /// anything of the monsters'. The Fin du rêve is won once its minimum of waves has fallen,
        /// whoever is standing at its end -- the client's own words for it, "Una vez pasado el
        /// umbral, la victoria es definitiva" (1178499) -- so its players are paid then even when
        /// the last wave had the better of them.
        /// </remarks>
        internal static void PlanRewards(FightInstance fight)
        {
            if (_rewards.ContainsKey(fight.FightId)) return;
            // A tax collector's attackers share its bag; a prism pays nothing, and the defenders of
            // either win nothing but having saved it.
            if (fight.DefendingAllianceId != 0)
            {
                var shares = TaxCollectorHandler.ShareTheBag(fight);
                if (shares.Count > 0) _rewards[fight.FightId] = shares.ToDictionary(s => s.Key, s => new Reward { Loot = s.Value });
                return;
            }
            if (fight.Reglas.PagaElKoliseo)
            {
                PlanKoliseo(fight);
                return;
            }
            if (!fight.Reglas.ReparteBotin) return;

            // The tax collectors of the territory gather here, before anybody is shown the end, so
            // that each end screen lists them among the winners with what they took (it was done after,
            // in FightOverForTheWorldAsync, and they never showed).
            if (fight.SigueVivo(FightInstance.Azules)) _collectors[fight.FightId] = TaxCollectorHandler.Gather(fight);

            bool won = fight.Azul.Concat(fight.Rojo).Any(f => !f.IsMonster && !f.EsInvocado && fight.HaGanado(f.Id));
            var dream = DreamHandler.PayOf(fight, won);
            // A dream started from a code pays nothing: "sans aucune récompense (que ce soit xp ou drop)".
            if (dream is { Souvenir: true }) return;

            var winners = new List<(Fighter Fighter, GameSession Session)>();
            foreach (var fighter in fight.Azul.Concat(fight.Rojo))
            {
                if (fighter.IsMonster || fighter.EsInvocado || fighter.EsIlusion) continue;
                // Who walked out gave the fight up: his side's win is not his, nor a part of its kamas.
                if (fight.Gone.Contains(fighter.Id)) continue;
                if (!fight.HaGanado(fighter.Id) && dream?.Finished != true) continue;
                var session = SessionToPay(fight, fighter);
                if (session != null) winners.Add((fighter, session));
            }
            if (winners.Count == 0) return;

            var paying = PayingMonsters(fight).ToList();
            int extra = ChallengeWatcher.EndBonus(fight, won: true);

            // Today's Almanax raises the challenges' bonus where its day says so (type 17).
            bool inDungeon = DungeonManager.IsRoom(fight.RoleplayMapId);
            if (extra > 0)
                extra = extra * (100 + Almanax.BonusPercent(Almanax.BonusType.ChallengeBonus,
                    Almanax.ForFight(fight.RoleplayMapId, paying.Select(m => m.MonsterId), Array.Empty<int>(), inDungeon))) / 100;
            long xpBase = paying.Sum(m => (long)m.XpReward);
            long kamasAlone = ServerSettings.WithBonus(paying.Sum(m => 10L + (m.Level * 5L)),
                                                       ServerSettings.Current.KamasBonusPercent);
            int strongest = paying.Count == 0 ? 0 : paying.Max(m => m.Level);
            int monsterLevels = paying.Sum(m => m.Level);
            bool shared = !Dreams.IsDreamMap(fight.RoleplayMapId);
            var prospectings = winners.Select(w => ProspectingOf(w.Session)).ToList();

            var plan = new Dictionary<long, Reward>();
            for (int i = 0; i < winners.Count; i++)
            {
                var (fighter, session) = winners[i];
                var bonus = ChallengeHandler.BonusFor(session.State, extra);
                var perfect = new List<RandomLoot.Drop>();
                var own = new Dictionary<int, int>();
                var loot = dream != null ? DreamLootOf(session, fight, dream) : RollLoot(session, fight, bonus.Drop, perfect, own);

                // A dream pays its own, the same to everyone. Elsewhere the group is the players of
                // his side who are still in the fight -- standing or not --, not who walked out.
                long xp = ServerSettings.WithBonus(ConElExtra(xpBase, bonus.Experience), ServerSettings.Current.ExperienceBonusPercent);
                if (shared)
                {
                    var levels = fight.Aliados(fighter.Id)
                        .Where(f => !f.IsMonster && !f.EsInvocado && !f.EsIlusion && !fight.Gone.Contains(f.Id))
                        .Select(f => f.Level).ToList();
                    // Area-dependent Osatopia alterations still consult the bound character's map.
                    using var context = SessionContext.Push(session);
                    int wisdom = session.State.TotalWisdom + session.Combat.GetEquipBonus(Stat.Wisdom);
                    xp = XpShare(xpBase, session.State.CharacterLevel, levels, strongest, monsterLevels, wisdom);
                    // His bonus and his items' in one factor, as the client's tooltip has them in one
                    // figure (CombatExperience.BonusPercent): 5 + the Dofus de la Fuente's 5 is × 1.10.
                    xp = CombatExperience.WithCharacterBonus(xp, CombatExperience.BonusPercent(session.State));
                    if (CombatExperience.FightsUnderOwnPrism(fighter.Id, fight.RoleplayMapId))
                        xp = CombatExperience.WithCharacterBonus(xp, CombatExperience.AlliancePrismBonusPercent);
                    xp = ServerSettings.WithBonus(ConElExtra(xp, bonus.Experience), ServerSettings.Current.ExperienceBonusPercent);
                    xp = WithAlmanaxExperience(session, xp, paying, fight.RoleplayMapId, inDungeon);
                    // An open anomaly's zone: its 120 % (AnomalyHandler.ZoneBonusAt).
                    int zoneBonus = AnomalyHandler.ZoneBonusAt(fight.RoleplayMapId);
                    if (zoneBonus > 0)
                    {
                        long before = xp;
                        xp = AnomalyHandler.WithZoneBonus(xp, zoneBonus);
                        Program.LogDebug($"[Anomalies] The zone's {zoneBonus} % more: {before} -> {xp} experience.");
                    }
                }
                // A dream's fight pays its intensity's experience: the XP percentage the panel shows
                // under the dream's name (the izg's f22, the client's xpBonus), 50 % in a Rêve I and
                // 300 % in a Cauchemar III. Its loot already went by the room's bonus; the experience
                // went as it was, the same in every intensity. Then the character's own bonus, his
                // items' with it: a dream is no arena, and «Experiencia x105% (excepto en arenas)»
                // left out of it was the Dofus de la Fuente paying nothing in the Infinite Dream.
                else if (dream != null)
                    xp = DreamExperienceFor(xp, dream.Difficulty, session.State);
                // And last, as the client cuts its tooltip: the limit he set on what he earns.
                if (dream == null && inDungeon && MercenaryRewards.Active(fighter.Id, fight.RoleplayMapId))
                {
                    xp = ServerSettings.WithBonus(xp, MercenaryRewards.Bonus);
                    var dungeon = DungeonManager.OfRoom(fight.RoleplayMapId);
                    if (dungeon.LastRoom == fight.RoleplayMapId && paying.Any(m => dungeon.Bosses.Contains(m.MonsterId)) &&
                        MercenaryRewards.Finish(fighter.Id, dungeon) is > 0 and var chest)
                    {
                        loot[chest] = loot.GetValueOrDefault(chest) + 1;
                        own[chest] = own.GetValueOrDefault(chest) + 1;
                    }
                }
                xp = ExperienceLimit.ApplyFor(fighter.Id, xp);
                plan[fighter.Id] = new Reward
                {
                    Xp = xp,
                    ExperienceMultiplier = SecondaryCharacters.Multiplier(session.State),
                    Kamas = dream != null ? 0 : shared ? KamasShare(kamasAlone, prospectings[i], prospectings) : kamasAlone,
                    Loot = loot,
                    Perfect = perfect,
                    Own = own,
                };
            }
            if (dream == null) RouteSharedLoot(plan);
            // A Gigalodón fight's salt goes into the raid's pool, the same amount for every winner.
            if (dream == null) GuildRaidManager.ShareFightSalt(fight.FightId, plan.ToDictionary(p => p.Key, p => p.Value.Loot),
                PayingMonsters(fight).Select(m => m.MonsterId), TirarPorcentaje);
            _rewards[fight.FightId] = plan;

            if (dream != null)
            {
                Program.LogDebug($"[Dreams] Fight #{fight.FightId} pays {winners.Count} dreamer(s) at a loot bonus of " +
                                 $"{dream.LootBonus}: {Dreams.ReflectionsFor(dream.LootBonus)} reflection(s) each" +
                                 (dream.Finished ? $", {dream.Fragments} dream fragment(s) for {dream.Waves} wave(s)." : "."));
            }

            if (winners.Count > 1)
            {
                Program.LogDebug($"[Fight] Share of #{fight.FightId} among {winners.Count}: " +
                                 string.Join(", ", plan.Select(p => $"{p.Key} {p.Value.Xp} xp {p.Value.Kamas} kamas " +
                                                                    $"{p.Value.Loot.Sum(l => l.Value)} item(s)")));
            }
        }

        /// <summary>
        /// The loot of the winners a policy names (the hero mode's recipient) moved to the one who
        /// receives it, before anybody is shown the end: the end screens and the deliveries both read
        /// this plan, so an item is drawn on the line of the character it really goes to. What is
        /// his alone stays with whoever won it: <see cref="Reward.Own"/> and the items bound to a
        /// character by their template (<see cref="StaysWithWinner"/>).
        /// </summary>
        internal static void RouteSharedLoot(Dictionary<long, Reward> plan)
        {
            var recipients = FightParticipants.Policy?.SelectLootRecipients(plan.Keys.ToArray());
            if (recipients == null) return;
            foreach (var (giver, recipient) in recipients)
            {
                if (giver == recipient || !plan.TryGetValue(giver, out var reward)
                    || !plan.TryGetValue(recipient, out var destination))
                    continue;

                var kept = new Dictionary<int, int>();
                foreach (var (item, count) in reward.Loot)
                {
                    int own = StaysWithWinner(item) ? count : Math.Min(count, reward.Own.GetValueOrDefault(item));
                    if (own > 0) kept[item] = own;
                    if (count > own) destination.Loot[item] = destination.Loot.GetValueOrDefault(item) + count - own;
                }
                // A perfect piece goes with its item; one of an item kept stays with it.
                destination.Perfect.AddRange(reward.Perfect.Where(p => !kept.ContainsKey(p.Gid)));
                reward.Perfect = reward.Perfect.Where(p => kept.ContainsKey(p.Gid)).ToList();
                reward.Loot = kept;
            }
        }

        /// <summary>The item family (super type) of the quest items.</summary>
        internal const int QuestItemFamily = 14;

        /// <summary>
        /// Whether an item is bound to the character who won it whatever row it fell off: a quest
        /// item (<see cref="QuestItemFamily"/>), or one its template links to the character (effect
        /// <see cref="ItemBinding.Character"/>). Nobody else could use it or hand it in.
        /// </summary>
        /// <remarks>
        /// But the Jondo coin, the server's own pay for every monster: its template, 20440, is an
        /// event item (type 131, of the quest items' family), and it is shared like a resource.
        /// </remarks>
        internal static bool StaysWithWinner(int item)
        {
            if (item == JondoCoin.TemplateId) return false;
            var template = Forgemagic.TemplateOf(item);
            if (template == null) return false;
            return RandomLoot.FamilyOf(template.Type) == QuestItemFamily
                   || template.Lines.Any(line => line.Effect == ItemBinding.Character);
        }

        /// <summary>
        /// Whether a drop row's criterion makes what it dropped the winner's alone: one that names a
        /// quest (Qa, Qo, Qf, Qs, Qc...) -- the item his quest asks of him --, or one that lets it fall
        /// only to whom does not hold it yet (<c>PO!</c> of the item itself: a curse, a title scroll,
        /// a follower). Everything else a criterion says -- a level band (the Piwi set's
        /// <c>(SC!5|ST!5)&amp;PL&gt;0&amp;PL&lt;60</c>), a job's level, a season, a mount -- only
        /// decides who may roll the row, and what fell is shared like any other drop.
        /// </summary>
        internal static bool CriterionBindsToWinner(string criterion, int item)
        {
            if (string.IsNullOrWhiteSpace(criterion)) return false;
            if (QuestLetter.IsMatch(criterion)) return true;
            return Regex.IsMatch(criterion, $@"(?<![A-Za-z])PO!{item}(?!\d)");
        }

        private static readonly Regex QuestLetter = new(@"(?<![A-Za-z])Q[a-z]\s*[=!<>~]", RegexOptions.Compiled);

        /// <summary>
        /// What a won Koliseo pays each of its winners, planned for all of them before anybody is
        /// shown the end: the capture's jyg lists both winners' kamas, kolichas, vitorichas and
        /// experience to all four players. Paid on its own, each winner's end screen showed his
        /// partner with nothing.
        /// </summary>
        /// <remarks>
        /// No monsters pay here (see <see cref="KoliseoRewards"/>): the experience is a part of each
        /// winner's own level band, under the limit he set, and today's Almanax raises the Koliseo's
        /// experience (type 28) and its tokens (type 25).
        /// </remarks>
        private static void PlanKoliseo(FightInstance fight)
        {
            var plan = new Dictionary<long, Reward>();
            foreach (var fighter in fight.Azul.Concat(fight.Rojo))
            {
                if (fighter.IsMonster || fighter.EsInvocado || fighter.EsIlusion) continue;
                if (fight.Gone.Contains(fighter.Id) || !fight.HaGanado(fighter.Id)) continue;
                var session = SessionRegistry.FindByCharacter(fighter.Id);
                if (session == null) continue;

                var anywhere = Almanax.Where.Anywhere;
                var table = ServerSettings.Current.KoliseoPayouts;
                int mode = fight.KoliseoMode;
                bool estimate = ServerSettings.Current.EstimateKoliseoPayouts;
                int league = (estimate || table is { Count: > 0 }) && mode is >= 0 and <= 2
                    ? KoliseoLadder.Of(fighter.Id, mode, session.State.CharacterLevel).League : -1;
                var payout = KoliseoRewards.Resolve(table, mode, league, estimate);
                var loot = new Dictionary<int, int>();
                if (payout.Ovatons > 0) loot[KoliseoRewards.Vitoricha] = payout.Ovatons;
                long xp = ExperienceLimit.ApplyFor(fighter.Id,
                    Almanax.WithBonus(Almanax.BonusType.KoliseoExperience,
                        SecondaryCharacters.WithMultiplier(KoliseoRewards.Experiencia(session.State.CharacterLevel, payout.XpBasisPoints), session.State), anywhere));
                if (payout.Tokens > 0)
                    loot[KoliseoRewards.Kolicha] = (int)Almanax.WithBonus(Almanax.BonusType.KoliseoTokens,
                        payout.Tokens, anywhere);
                // «Le Kolizéum ne rapporte pas d'expérience» on an Epic server: there is no life to lose in it.
                if (EpicMode.Enabled) xp = 0;
                plan[fighter.Id] = new Reward
                {
                    Xp = xp, ExperienceMultiplier = SecondaryCharacters.Multiplier(session.State),
                    Kamas = payout.Kamas, Loot = loot,
                };
            }
            if (plan.Count > 0) _rewards[fight.FightId] = plan;
        }

        /// <summary>
        /// The experience with today's Almanax on top (type 1), monster by monster: each one's share
        /// of the fight's experience raised by the bonus its day gives for it -- its race, this place,
        /// what the character in session wears.
        /// </summary>
        internal static long WithAlmanaxExperience(GameSession session, long xp, IReadOnlyList<Fighter> paying, long mapId, bool inDungeon)
        {
            long total = paying.Sum(m => (long)m.XpReward);
            if (xp <= 0 || total <= 0) return xp;
            var worn = Equipment.WornTemplates(session);
            double raised = 0;
            foreach (var monster in paying)
            {
                int percent = Almanax.BonusPercent(Almanax.BonusType.MonsterExperience,
                    Almanax.ForFight(mapId, new[] { monster.MonsterId }, worn, inDungeon));
                raised += monster.XpReward * (100.0 + percent) / 100.0;
            }
            return (long)Math.Round(xp * raised / total);
        }

        /// <summary>
        /// A Koliseo fight is over: the ladder moves every player of both sides (see
        /// <see cref="KoliseoLadder"/>). Summons and illusions are nobody's rating.
        /// </summary>
        private static void RecordLadder(FightInstance fight)
        {
            if (!fight.Reglas.PagaElKoliseo || fight.KoliseoMode < 0) return;
            // Against JondoBots it is training: the ladder is not touched.
            if (fight.Todos.Any(f => f.IsBot)) return;
            var players = fight.Azul.Concat(fight.Rojo)
                               .Where(f => !f.IsMonster && !f.EsInvocado && !f.EsIlusion)
                               .ToList();
            var winners = players.Where(f => fight.HaGanado(f.Id)).Select(f => (f.Id, f.Level)).ToList();
            var losers = players.Where(f => !fight.HaGanado(f.Id)).Select(f => (f.Id, f.Level)).ToList();
            var after = KoliseoLadder.Record(fight.KoliseoMode, winners, losers);
            if (after.Count > 0)
            {
                Program.LogDebug($"[Koliseo] Ladder after #{fight.FightId}, mode {fight.KoliseoMode}: " +
                                 string.Join(", ", after.Select(s => $"{s.CharacterId} {s.Rating} " +
                                     (s.Placed ? $"league {s.League}" : $"{s.PlacementLeft} placement left"))));
            }
        }

        /// <summary>A dream fight's experience at its intensity's percentage (<see cref="Dreams.BonusOf"/>).</summary>
        internal static long DreamExperience(long xp, int difficulty)
            => xp * Dreams.BonusOf(difficulty) / 100;

        /// <summary>
        /// What one winner of a dream fight is paid: <see cref="DreamExperience"/>, then his own
        /// experience bonus, his worn items' included (<see cref="CombatExperience.BonusPercent"/>).
        /// </summary>
        internal static long DreamExperienceFor(long xp, int difficulty, SessionState winner)
            => CombatExperience.WithCharacterBonus(DreamExperience(xp, difficulty), CombatExperience.BonusPercent(winner));

        /// <summary>
        /// What a dream's fight drops for one of its winners: the dream's loot at the room's loot
        /// bonus (<see cref="Dreams.LootOf"/>), the Jondo coin every monster pays on this server,
        /// and, when the fight finished the dream, the dream fragments of its waves.
        /// </summary>
        private static Dictionary<int, int> DreamLootOf(GameSession session, FightInstance fight, DreamHandler.DreamPay dream)
        {
            // The winner's own letters -- a quest's Qa, Qo and PO -- are his, judged in his session.
            using var context = SessionContext.Push(session);
            var loot = Dreams.LootOf(dream.Difficulty, dream.Row, dream.LootBonus, TirarPorcentaje,
                                     Managers.PlayerCriteria.ResolverFor(fight.RoleplayMapId), dream.Souvenir);
            void Add(int item, int count)
            {
                if (count <= 0) return;
                loot.TryGetValue(item, out int had);
                loot[item] = had + count;
            }

            Add(Managers.JondoCoin.TemplateId,
                fight.Rojo.Where(m => m.IsMonster && m.BeatenAsGroupMember).Sum(m => Managers.JondoCoin.RewardFor(m.Level)));
            Add(Dreams.FragmentItem, dream.Fragments);
            return loot;
        }

        /// <summary>This player's share of the fight, if it was planned.</summary>
        internal static Reward? RewardOf(FightInstance fight, long characterId)
            => _rewards.TryGetValue(fight.FightId, out var plan) && plan.TryGetValue(characterId, out var reward)
                ? reward
                : null;

        /// <summary>Finish every capture before deciding Truks or showing anybody's results.</summary>
        internal static async Task SettleSoulCapturesAsync(FightInstance fight)
        {
            if (!_rewards.TryGetValue(fight.FightId, out var plan)) return;
            await ACadaUnoAsync(fight, async session =>
            {
                long character = session.CharacterId;
                if (!plan.TryGetValue(character, out var reward) || reward.SoulCaptureSettled
                    || !fight.HaGanado(character) || fight.Gone.Contains(character)) return;
                reward.CapturedSoulStone = await SoulCaptureHandler.FightEndedAsync(session, fight, true);
                reward.SoulCaptureSettled = true;
            });

            bool archmonsterCaptured = fight.Rojo.Any(f => f.BeatenAsGroupMember && !f.EsIlusion
                && Archimonsters.Is(f.MonsterId)) && plan.Values.Any(r => r.CapturedSoulStone.HasValue);
            foreach (var (character, reward) in plan)
            {
                if (archmonsterCaptured && reward.SoulCaptureSettled && !reward.CapturedSoulStone.HasValue
                    && fight.HaGanado(character) && !fight.Gone.Contains(character))
                {
                    reward.Loot[SoulCapture.DivineTruk] = 1;
                    reward.Own[SoulCapture.DivineTruk] = 1;
                }
            }
        }

        /// <summary>A share as the end screen shows it.</summary>
        private static FightProtocol.Spoils SpoilsOf(Reward reward)
        {
            var spoils = new FightProtocol.Spoils { Kamas = reward.Kamas };
            foreach (var kv in reward.Loot) spoils.Items.Add((kv.Value, kv.Key));
            if (reward.CapturedSoulStone is { } stone && !reward.Loot.ContainsKey(stone))
                spoils.Items.Add((1, stone));
            return spoils;
        }

        /// <summary>The fight is over for everybody: its shares go.</summary>
        private static void ForgetRewards(FightInstance fight)
        {
            _rewards.TryRemove(fight.FightId, out _);
            _collectors.TryRemove(fight.FightId, out _);
        }

        /// <summary>What each tax collector of the territory took from this fight (PlanRewards).</summary>
        private static readonly ConcurrentDictionary<long, List<(TaxCollectorStore.TaxCollector Collector, List<int> Items)>> _collectors = new();

        /// <summary>
        /// The tax collectors' rows of the end screen, among the winners: each with its alliance's block
        /// and what it took, as the real game lists them.
        /// </summary>
        private static IEnumerable<Jondo.Unity.Protocol.Game.FightResultListEntry> CollectorRows(FightInstance fight)
        {
            if (!_collectors.TryGetValue(fight.FightId, out var taken)) yield break;
            foreach (var (tc, items) in taken)
            {
                var alliance = AllianceStore.ById(tc.AllianceId);
                if (alliance == null) continue;
                var spoils = new Network.FightProtocol.Spoils();
                foreach (var g in items.GroupBy(i => i)) spoils.Items.Add((g.Count(), g.Key));
                // The row's name is the len's f3 when the client does not know the collector's entity
                // (fkv.gdl: its first and last name otherwise): the alliance's tag in brackets, «[TAG]», as
                // the game shows a collector there -- not the alliance's whole name.
                var identity = MapActorMessages.Alliance(alliance) with { Name = $"[{alliance.Tag}]" };
                yield return new(FightSettlementMessages.Loot(spoils), new(tc.ContextId, true,
                    new Jondo.Unity.Protocol.Game.FighterListEntryCaseTaxCollector(new(identity))),
                    Jondo.Unity.Protocol.Game.FightOutcome.ResultVictory);
            }
        }
    }
}
