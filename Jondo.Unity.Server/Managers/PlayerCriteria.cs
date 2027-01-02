using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// A criterion judged strictly for whoever is in session: met only when every letter it asks
    /// is one this knows and holds. What the monsters' own loot tables gate their quest items with.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 8,639 rows of the monsters' «drops» carry a criterion, and most are quest items:
    /// «Qa=385&amp;PO&lt;2269,10» (quest 385 under way, fewer than ten in the bag),
    /// «Qs=1237&amp;Qo&gt;4096&amp;Qo&lt;4098&amp;PO!11683» (its step, an objective of it pending, none held yet),
    /// «(Pm=190578688|…)&amp;Qo=14179&amp;PO&lt;19756,10» (on those maps). The letters are the client's own
    /// (mw.ood, the criteria factory: PO ObjectCriterion, Qa/Qf/Qc QuestCriterion, Qo
    /// QuestObjectiveCriterion, Pm MapCriterion, PB SubareaCriterion, Po AreaCriterion, PL
    /// LevelCriterion, PZ SubscribeCriterion, HA AlterationCriterion, OA AchievementCriterion) but
    /// for Qs, which the client does not have and the data uses for a quest's step.
    /// </para>
    /// <para>
    /// In a drop, Qo asks about the objectives still to do in the quests' current steps: «Qo=14179»
    /// is «kill ten larvae» pending, and «Qo&gt;4096&amp;Qo&lt;4098» is objective 4097 among those pending
    /// -- step 1237's objectives run 4074 to 4103. INFERRED, as the order of an objective's ids.
    /// Mt is about where the fight began (a dungeon room or not) and Ms about the fight's source (see Resolve); Sc, the
    /// yearly events and content switches, only where its meaning is known (SeasonalEvents.IsKnown).
    /// The character's other letters -- the server's type and season, the date, the days an item
    /// has been held -- are asked of the achievement engine (ByCharacter). What nobody answers --
    /// Sv, the server's own letters, and the Sc only the loot carries -- leaves the row Unknown, and an Unknown row does not drop: «never dropping them is preferable to
    /// always dropping them» still holds for them.
    /// </para>
    /// <para>
    /// The meats: «Pj&gt;41,9&amp;CU&gt;0» on «Carne picada», «Pj&gt;41,19» on «Carne manida» -- job 41 is
    /// the Cazador, above level 9, 19. INFERRED: CU is a hunting weapon in hand, effect 795 «Arma
    /// de caza», which 43 weapons carry: a hunter's meat, as the game always had it.
    /// </para>
    /// </remarks>
    public static class PlayerCriteria
    {
        /// <summary>
        /// Whether whoever is in session meets the criterion, standing on <paramref name="mapId"/> --
        /// a fight's roleplay map, not its arena -- and holding what <paramref name="held"/> counts.
        /// </summary>
        public static bool Met(string criterion, long mapId, Func<int, int>? held = null, int monsterId = 0)
            => Criterion.Met(criterion, ResolverFor(mapId, held, monsterId));

        /// <summary>The resolver itself, for whoever is in session.</summary>
        /// <remarks>
        /// <paramref name="monsterId"/>: the monster whose loot is judged, for monster-specific criteria.
        /// <paramref name="playerAlive"/>: the player's actual post-fight outcome, for Ga.
        /// <paramref name="soulStoneFight"/>: whether the fight came from a soul stone, for Ms.
        /// </remarks>
        public static Criterion.Resolver ResolverFor(long mapId, Func<int, int>? held = null, int monsterId = 0,
                                                     bool? playerAlive = null, bool? soulStoneFight = null)
        {
            var session = SessionContext.Current;
            var state = session.State;
            held ??= gid => Equipment.HowMany(session, gid);
            var facts = new Facts(state, Quests.Log, Quests.Book, mapId, held, state.JobLevel, () => HuntingWeaponInHand(session),
                                  gid => Equipment.HowManyWorn(session, gid), monsterId, playerAlive, soulStoneFight,
                                  titleId => Titles.Knows(state.CharacterId, titleId),
                                  slot => Equipment.InSlot(session, slot) is { Quantity: > 0 },
                                  () => Equipment.Worn(session) == 0,
                                  MobSpawnManager.IsMonsterAliveInSubarea,
                                  () => session.IsAuthenticated
                                      && DatabaseManager.TryGetAccountRole(session.AccountId, out int role)
                                          ? role >= Jondo.Unity.Launcher.Roles.Administrador
                                          : null,
                                  KoliseoLeague: () => KoliseoLadder.HighestLeague(state.CharacterId, state.CharacterLevel),
                                  HavenBagTheme: id => session.AccountId > 0
                                      ? HavenBagAccess.OwnsTheme(session.AccountId, id) : null,
                                  FollowedLineage: () => Lineages.FollowedBy(state.CharacterId, state.Breed),
                                  CharactersOnMap: map => SessionRegistry.OnMap(map).Count,
                                  CharactersOnCell: (map, cell) => SessionRegistry.OnMap(map).Count(one => one.State.CellId == cell),
                                  Life: () => session.Combat.GetPlayerMaxHp() - RestingLife.MissingAt(state.CharacterId, DateTime.UtcNow));
            return condition => Resolve(condition, facts);
        }

        /// <summary>«Arma de caza».</summary>
        public const int HuntingWeaponEffect = 795;

        /// <summary>The weapon's slot.</summary>
        private const int WeaponSlot = 1;

        private static bool HuntingWeaponInHand(GameSession session)
            => Equipment.InSlot(session, WeaponSlot)?.Effects.Any(e => e.Effect == HuntingWeaponEffect) ?? false;

        /// <summary>Whether the roleplay map is one of the Bonta or Brakmar arenas.</summary>
        private static bool? IsBontaOrBrakmarArena(long mapId)
        {
            var map = MapManager.GetMapInfo(mapId);
            if (map == null) return null;

            string mapName = NormalizeMapName(map.Name ?? "");
            if (IsNamedCityArena(mapName)) return true;
            string subArea = NormalizeMapName(DatabaseManager.GetSubAreaName(map.SubAreaId));
            if (string.IsNullOrWhiteSpace(mapName) && string.IsNullOrWhiteSpace(subArea)) return null;
            return IsNamedCityArena(mapName + " " + subArea);
        }

        private static bool IsNamedCityArena(string identity)
        {
            bool city = identity.Contains("bonta", StringComparison.Ordinal)
                || identity.Contains("brakmar", StringComparison.Ordinal);
            bool arena = identity.Contains("arena", StringComparison.Ordinal)
                || identity.Contains("arene", StringComparison.Ordinal);
            return city && arena;
        }

        private static string NormalizeMapName(string name)
        {
            string decomposed = name.Normalize(NormalizationForm.FormD);
            var normalized = new StringBuilder(decomposed.Length);
            foreach (char character in decomposed)
                if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                    normalized.Append(char.ToLowerInvariant(character));
            return normalized.ToString();
        }

        /// <summary>What a condition asks of a character, as plain facts, so it can be answered without a session.</summary>
        internal readonly record struct Facts(SessionState? State, QuestLog? Log, QuestCatalogue? Book, long MapId,
                                              Func<int, int> Held, Func<int, int>? JobLevel = null,
                                              Func<bool>? HuntingWeapon = null, Func<int, int>? Worn = null,
                                              int MonsterId = 0, bool? PlayerAlive = null, bool? SoulStoneFight = null,
                                              Func<int, bool?>? KnownTitle = null,
                                              Func<int, bool?>? OccupiedEquipmentSlot = null,
                                              Func<bool?>? EmptyEquipment = null,
                                              Func<int, int, bool?>? LiveMonsterInSubarea = null,
                                              Func<bool?>? IsAdministrator = null,
                                              Func<int>? KoliseoLeague = null,
                                              Func<int, bool?>? HavenBagTheme = null,
                                              Func<int>? FollowedLineage = null,
                                              Func<long, int>? CharactersOnMap = null,
                                              Func<int>? Life = null,
                                              Func<long, int, int>? CharactersOnCell = null);

        internal static Answer Resolve(Condition condition, Facts facts)
        {
            char op = condition.Operator;
            long value = condition.Value;
            switch (condition.Code)
            {
                case "FC": return facts.State == null ? Answer.Unknown : Compare(FleasterHideAndSeek.RetryStatus(facts.State.CharacterId), op, value);
                case "FP": return facts.State == null ? Answer.Unknown : Truth(PuzzleMarks.Has(facts.State.CharacterId, "fleaster-letter-6", DateTimeOffset.Now), op);
                case "FM": return facts.State == null ? Answer.Unknown : Compare(FleasterCacao.Pose(facts.State), op, value);
                case "FD": return facts.State == null ? Answer.Unknown : Truth(FleasterCacao.Disguised, op);
                // How many players his party has, one for whoever goes alone («GP<2»): the bird of time tells
                // apart who challenges it on his own. The server's own code, as the ones above.
                case "GP": return facts.State == null ? Answer.Unknown
                    : Compare(Parties.Of(facts.State.CharacterId) is { } party ? Parties.MembersOf(party).Count : 1, op, value);
                case "PL": return facts.State == null ? Answer.Unknown : Compare(facts.State.CharacterLevel, op, value);
                case "Pm": return Compare(facts.MapId, op, value);
                // The cell he stands on, as the items' own criteria read it (the ritual of quest 2040).
                case "Bp" when value == 714: return facts.State == null ? Answer.Unknown : Truth(SainBallotin.Paired(facts.State, false), op);
                case "PC": return facts.State == null ? Answer.Unknown : Compare(facts.State.CellId, op, value);
                case "PB": return Compare(DatabaseManager.SubAreaOfMap(facts.MapId), op, value);
                // The life and the energy he has left, and how many characters stand on a map, his own when only the
                // number is given («MK>3», «MK>205521925,3») or on one of its cells («MK>205259265,306,0»): the spirits of
                // quest 2157. «CD» is the way he faces, 0 to 7 clockwise from the east. The server's own codes.
                case "CL": return facts.Life == null ? Answer.Unknown : Compare(facts.Life(), op, value);
                case "CE": return facts.State == null ? Answer.Unknown : Compare(Energy.Of(facts.State.CharacterId), op, value);
                case "CD": return facts.State == null ? Answer.Unknown : Compare(facts.State.Orientation, op, value);
                case "MK":
                    if (condition.Args.Count == 3)
                        return facts.CharactersOnCell is null || !long.TryParse(condition.Args[0], out long plateMap)
                               || !int.TryParse(condition.Args[1], out int plate)
                            ? Answer.Unknown : Compare(facts.CharactersOnCell(plateMap, plate), op, value);
                    if (condition.Args.Count is < 1 or > 2 || facts.CharactersOnMap is null) return Answer.Unknown;
                    long counted = facts.MapId;
                    if (condition.Args.Count == 2 && !long.TryParse(condition.Args[0], out counted)) return Answer.Unknown;
                    return Compare(facts.CharactersOnMap(counted), op, value);
                case "Po": return Compare(Interactives.AreaOfSubArea(DatabaseManager.SubAreaOfMap(facts.MapId)), op, value);

                // Every account is subscribed here (Subscription).
                case "PZ": return Compare(1, op, value);

                // The character's sex, 0 a man and 1 a woman; an attitude he knows; the pods he has free
                // (what he carries weighs nothing here, so his capacity): the guardian of the bridge of
                // death's questions.
                case "PG": return facts.State == null ? Answer.Unknown : Compare(facts.State.Breed, op, value);
                case "PS": return facts.State == null ? Answer.Unknown : Compare(facts.State.Sex, op, value);
                case "PE": return facts.State == null ? Answer.Unknown : Truth(facts.State.Emotes.Contains((int)value), op);
                case "Pw": return facts.State == null ? Answer.Unknown : Compare(Jondo.Unity.Server.Network.ConnectionProtocol.Capacity(facts.State), op, value);

                // A spell known, the way an item's criterion reads it: Tungusa hands «Le voleur d'âmes»
                // only to whoever has Captura de Almas («PT=413»). Answered for whoever is in session.
                case "OH":
                    if (value is <= 0 or > int.MaxValue || facts.HavenBagTheme is null) return Answer.Unknown;
                    bool? themeOwned = facts.HavenBagTheme((int)value);
                    return themeOwned.HasValue ? Truth(themeOwned.Value, op) : Answer.Unknown;

                case "PT": return facts.State == null || !ReferenceEquals(facts.State, SessionContext.State)
                    ? Answer.Unknown
                    : Truth(ItemCriteria.KnowsSpell((int)value), op);

                // His Koliseo league, the highest this season in 1v1, 2v2 or 3v3, against a league id
                // (datos/koliseo_ligas), both compared by rank: Glad Yator's «League > Silver III».
                // Ours, for the server's own shop conditions: no client criterion names a league.
                case "KL":
                {
                    int wanted = KoliseoLeagues.Rank((int)value);
                    if (facts.KoliseoLeague == null || wanted < 0) return Answer.Unknown;
                    return Compare(KoliseoLeagues.Rank(facts.KoliseoLeague()), op, wanted);
                }

                // The lineage he follows, by its id (Lineages): the Carne suprema de Saketsú (34871, client
                // 3.8) asks «Qo=19685&BL=5&PO!6827», Ignemikhal (lineage 5) at the Ignemikhal step of
                // «La patrulla Kanino» (2566). The client has no criterion for it: its ItemCriterionFactory
                // logs «Criterion 'BL' unknown or unused» and leaves the term out of the group (clientscan
                // on 3.8.2.5), so only the server judges it. A class without lineages follows none, 0.
                case "BL": return facts.FollowedLineage == null ? Answer.Unknown : Compare(facts.FollowedLineage(), op, value);

                // The kamas he carries: Abel Bobel's «Llorar.» is for whoever cannot pay his 3000.
                case "PK": return facts.State == null ? Answer.Unknown : Compare(facts.State.Kamas, op, value);

                // His alignment's side: 0 neutral, 1 Bonta, 2 Brakmar (Alignments).
                case "Ps": return facts.State == null ? Answer.Unknown : Compare(Alignments.CriterionSide(facts.State.CharacterId), op, value);

                // PX is categorical: A selects the administrator role. Read the account's
                // current auth-database role; neither the selector nor character data grants it.
                case "PX":
                    if (condition.Args.Count != 1 || condition.Args[0] != "A" || facts.IsAdministrator == null)
                        return Answer.Unknown;
                    bool? isAdministrator = facts.IsAdministrator();
                    return isAdministrator.HasValue ? Truth(isAdministrator.Value, op) : Answer.Unknown;

                // Its level and rank, from the quests he finished (Alignments.Progression).
                case "Pa":
                case "Pr":
                    if (facts.State == null || facts.Log == null) return Answer.Unknown;
                    {
                        var finished = facts.Log.Runs.Values.Where(r => r.Finished).Select(r => r.QuestId);
                        int side = Alignments.CriterionSide(facts.State.CharacterId);
                        return Compare(condition.Code == "Pa" ? Alignments.Index().Level(side, finished)
                                                              : Alignments.Index().Rank(side, finished), op, value);
                    }

                // Authored Rd=item checks the live harvest state on this map.
                case "Rd":
                    return condition.Args.Count == 1 && op == '=' && facts.MapId > 0 && value is > 0 and <= int.MaxValue
                        ? Bool(Resources.AllDepleted(facts.MapId, (int)value)) : Answer.Unknown;
                case "PO":
                    // Worn, «E», or not worn, «X»: the Kama Baraka asks for the Dados de la Suerte on.
                    if (condition.Operator is 'E' or 'X')
                    {
                        if (facts.Worn == null || condition.Args.Count == 0 || !int.TryParse(condition.Args[0], out int worn))
                            return Answer.Unknown;
                        return Truth(facts.Worn(worn) > 0, condition.Operator == 'E' ? '=' : '!');
                    }
                    return Holding(condition, facts.Held);

                // Pn carries an equipment slot: «Pn!1» means the weapon slot is empty. The
                // observed «Pn!-1» form is the whole-equipment-empty sentinel, not item template
                // -1. Equipment occupancy comes from the session's worn positions.
                case "Pn": return EquipmentState(condition, facts);

                // BI marks unobtainable content; compare its value against zero.
                case "BI":
                    if (condition.Args.Count != 1 || !long.TryParse(condition.Args[0], out long biValue))
                        return Answer.Unknown;
                    return Compare(0, op, biValue);

                case "Qa": return facts.Log == null ? Answer.Unknown : Truth(facts.Log.Active((int)value), op);
                case "Qf": return facts.Log == null ? Answer.Unknown : Truth(facts.Log.Finished((int)value), op);
                // Qe compares the elapsed seconds since a completed quest's saved timestamp.
                case "Qe":
                    if (facts.Log == null || condition.Args.Count != 2
                        || !int.TryParse(condition.Args[0], out int finishedQuest) || value < 0)
                        return Answer.Unknown;
                    if (!facts.Log.Runs.TryGetValue(finishedQuest, out var finishedRun) || !finishedRun.Finished)
                        return Answer.False;
                    // Completions saved before timestamps were introduced already met the cooldown.
                    return finishedRun.FinishedAt == default
                        ? Compare(long.MaxValue, op, value)
                        : Compare((long)(QuestLog.Clock() - finishedRun.FinishedAt).TotalSeconds, op, value);
                // Qc asks whether the quest can be taken now, which depends on its catalogue
                // prerequisites and this character's run/repeat state; completion is Qf.
                case "Qc":
                    if (facts.Log == null || facts.Book == null || !facts.Book.Ready
                        || value < int.MinValue || value > int.MaxValue) return Answer.Unknown;
                    int questId = (int)value;
                    var catalogueQuest = facts.Book.Of(questId);
                    if (catalogueQuest == null || catalogueQuest.Steps.Count == 0) return Truth(false, op);
                    bool available = facts.Log.CanStart(questId, out var availability);
                    return availability.FullyJudged ? Truth(available, op) : Answer.Unknown;

                // Qt compares seconds elapsed in an active timed quest attempt.
                case "Qt":
                    if (facts.Log == null || condition.Args.Count != 2
                        || !int.TryParse(condition.Args[0], out int timedQuest) || value < 0)
                        return Answer.Unknown;
                    var timedRun = facts.Log.Run(timedQuest);
                    return timedRun == null || timedRun.Finished ? Answer.False : Compare(
                        timedRun.AttemptStartedAt == 0 ? long.MaxValue :
                        new DateTimeOffset(QuestLog.Clock()).ToUnixTimeSeconds() - timedRun.AttemptStartedAt,
                        op, value);

                // How many times a quest was finished: «QF>1423,0» at least once, which Cuerbax asks
                // before his evaluations. One run is kept per quest, so it counts as once.
                case "QF":
                    if (facts.Log == null || condition.Args.Count == 0 || !int.TryParse(condition.Args[0], out int quest))
                        return Answer.Unknown;
                    return condition.Args.Count == 1
                        ? Truth(facts.Log.Finished(quest), op)
                        : Compare(facts.Log.Finished(quest) ? 1 : 0, op, value);
                case "Qs":
                    return facts.Log == null ? Answer.Unknown : Truth(facts.Log.Doing().Any(r => r.StepId == value), op);
                case "Qo": return Pending(facts, op, value);

                // A job: «PJ=28» had at all, «Pj>41,9» above a level.
                case "PJ":
                case "Pj":
                    return Job(condition, facts.JobLevel);
                case "CU":
                    return facts.HuntingWeapon == null ? Answer.Unknown : Compare(facts.HuntingWeapon() ? 1 : 0, op, value);

                case "HA":
                    return facts.State == null ? Answer.Unknown : Truth(Alterations.Has(facts.State.CharacterId, (int)value), op);
                // Ga: whether the player is alive at the end of the fight.
                case "Ga": return facts.PlayerAlive.HasValue ? Compare(facts.PlayerAlive.Value ? 1 : 0, op, value) : Answer.Unknown;
                // Mt is whether the fight began on a dungeon room map, not whether the monster is a
                // boss. Read as the boss flag, nearly every row that asks it would say nothing: of
                // the 1,308 «Mt=1» rows, 1,262 sit on bosses' own drops, and of the 496 «Mt=0»,
                // 495 on monsters that are not bosses. Read as the dungeon, each one is a rule: a
                // boss's resources only in his dungeon, not off a soul stone fought elsewhere, and
                // 410 rows of monsters that also live in dungeons only outside them. A missing
                // origin map or an unloaded dungeon catalogue leaves it unknown.
                case "Mt": return facts.MapId == 0 || !DungeonManager.IsLoaded
                    ? Answer.Unknown
                    : Compare(DungeonManager.OfRoom(facts.MapId) != null ? 1 : 0, op, value);
                // Ss asks whether this monster is currently alive in the specified subarea.
                // Its two arguments identify the monster and subarea; the operator negates or
                // asserts live presence. Spawn catalog possibilities are not live presence.
                case "Ss":
                    if (condition.Args.Count != 2
                        || !int.TryParse(condition.Args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ssMonster)
                        || !int.TryParse(condition.Args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int subAreaId)
                        || ssMonster <= 0 || subAreaId <= 0 || facts.LiveMonsterInSubarea == null)
                        return Answer.Unknown;
                    bool? live = facts.LiveMonsterInSubarea(ssMonster, subAreaId);
                    return live.HasValue ? Truth(live.Value, op) : Answer.Unknown;
                case "Ms":
                    if (!facts.SoulStoneFight.HasValue) return Answer.Unknown;
                    if (!facts.SoulStoneFight.Value) return Compare(0, op, value);
                    bool? arenaFight = IsBontaOrBrakmarArena(facts.MapId);
                    return arenaFight.HasValue ? Compare(arenaFight.Value ? 1 : 0, op, value) : Answer.Unknown;
                // OA is his own, as the client has it: it only counts those the character in play achieved.
                case "OA":
                    return facts.State?.Achievements == null ? Answer.Unknown : Truth(facts.State.Achievements.HasHimself((int)value), op);
                // Oa is the achievement points, the score the player card shows: Viejunuco hears out
                // «La grève de la fin» (1512) only from a character with 3000 of them.
                case "Oa":
                    return facts.State?.Achievements == null ? Answer.Unknown : Compare(facts.State.Achievements.Points, op, value);
                // Ot asks whether the character owns this title, not whether it exists in the catalog.
                case "Ot":
                    if (condition.Args.Count == 0 || !int.TryParse(condition.Args[0], out int titleId)
                        || facts.KnownTitle == null) return Answer.Unknown;
                    bool? knowsTitle = facts.KnownTitle(titleId);
                    return knowsTitle.HasValue ? Truth(knowsTitle.Value, op) : Answer.Unknown;
                // OO names an achievement objective, not a quest objective. The achievement log
                // judges its catalogued criterion against this character's facts.
                case "OO":
                    if (facts.State?.Achievements == null || value < int.MinValue || value > int.MaxValue)
                        return Answer.Unknown;
                    Answer objectiveState = facts.State.Achievements.ObjectiveState((int)value);
                    return objectiveState == Answer.Unknown ? Answer.Unknown : Truth(objectiveState == Answer.True, op);

                // Only 970 is identified, by quest 758 and its three note sheets.
                case "Sv":
                    if (condition.Args.Count != 2 || condition.Args[0] != "970" || value is < 1 or > 3)
                        return Answer.Unknown;
                    return Compare(VulkaniaWager.Sheet(QuestLog.Clock()), op, value);

                // A yearly event or a content switch, the client's StaticCriterion, which only the
                // real server judges: answered only where its meaning is known (SeasonalEvents.IsKnown),
                // the events by their dates and the switches the quests carry as on. The loot's own
                // stay unknown, and a met answer must still respect the operator: the bosses' shields'
                // «Sc=3049&Mt=1&PO!30414», each watched by an invisible «[!] DR» marker the real
                // server hands out with it, would otherwise drop at 100 % on every win; «Sc=947» is
                // the kings' cake, a January event; «Sc!629» guards the 3,854 global rows of
                // equipment (976 items) off every monster.
                // Ankama's server-clock hour, 0 to 23 on Paris's clock: «SH>19|SH<8» (night, 20h-8h)
                // and «SH>7&SH<20» (day, 8h-20h) in quest 679, «SH=1|SH=13» in world-graph passages.
                case "SH":
                    if (condition.Args.Count != 1
                        || !long.TryParse(condition.Args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long serverHour))
                        return Answer.Unknown;
                    return Compare(QuestCriterion.ServerHour(Almanax.Clock()), op, serverHour);

                // The server's hour, 0 to 23: only on spawns, never in the client's own criteria.
                case "Sh":
                    return Compare(Almanax.Clock().Hour, op, value);

                case "Sc":
                    return SeasonalEvents.IsKnown((int)value) ? Truth(SeasonalEvents.IsOn((int)value, Almanax.Clock()), op) : Answer.Unknown;

                default: return ByCharacter(condition, facts);
            }
        }

        /// <summary>
        /// A letter the loot does not judge itself, as the achievement engine answers it for the
        /// character in session (<see cref="Achievements.CharacterFacts"/>, which the quests and the
        /// items' criteria read too); Unknown when it does not know it either.
        /// </summary>
        /// <remarks>
        /// The 117 pieces of equipment the monsters drop to the young, «(SC!5|ST!5)&amp;PL&gt;0&amp;PL&lt;59»
        /// on the piwis and the like, never fell: SC and ST were nobody's here, and an unknown row
        /// does not drop. SC is the server's game type, ST its season (the client's
        /// ServerTypeCriterion and SeasonCriterion): not the fifth Temporis on this classic server.
        /// The same reader answers the days an item has been held («DD&lt;91,30071», false without
        /// the item), the world events' «WE» and the date's «SG»/«Sd», with the shapes
        /// <see cref="Jondo.Unity.World.Quests.QuestCriterion"/> gives them: «DD&lt;days,item»,
        /// «OP&gt;key,n» a tally compared with n, «OP=n» a number, or «OP=key» at least one held.
        /// Only for the character in session: the reader asks the session, not these facts.
        /// </remarks>
        private static Answer ByCharacter(Condition condition, Facts facts)
        {
            // Uppercase SD is a day-of-week number (Sunday=1 through Saturday=7). Keep it
            // separate from lowercase Sd, which the achievement facts use for day-of-month.
            if (condition.Code == "SD")
            {
                if (condition.Args.Count == 0 || !long.TryParse(condition.Args[0], out long day))
                    return Answer.Unknown;
                var parisDay = OsavoraSeasons.InParis(new DateTimeOffset(Almanax.Clock())).DayOfWeek;
                long today = (int)parisDay + 1;
                return Compare(today, condition.Operator, day);
            }

            if (facts.State == null || !ReferenceEquals(facts.State, SessionContext.State) || condition.Args.Count == 0)
                return Answer.Unknown;
            if (!long.TryParse(condition.Args[0], out long first)) return Answer.Unknown;
            var character = new Achievements.CharacterFacts();
            string code = condition.Code;
            char op = condition.Operator;

            // Without the item there is no date to count from: «PL<21&DD<30,21172&Sc=944», the
            // piwis' pollen, falls only to whoever holds a pollen net received less than thirty days
            // ago -- counting the days of a net he does not have as none gave it to every newcomer.
            if (code is "DD" or "DH" or "DM" && condition.Args.Count >= 2)
            {
                if (!int.TryParse(condition.Args[1], out int item)) return Answer.Unknown;
                if (facts.Held(item) == 0) return Answer.False;
                long? since = character.Count(code, item, "");
                return since.HasValue ? Compare(since.Value, op, first) : Answer.Unknown;
            }

            if (condition.Args.Count >= 2)
            {
                if (!long.TryParse(condition.Args[1], out long threshold)) return Answer.Unknown;
                long? tally = character.Count(code, first, condition.Args.Count >= 3 ? condition.Args[2] : "");
                return tally.HasValue ? Compare(tally.Value, op, threshold) : Answer.Unknown;
            }

            long? scalar = character.Scalar(code);
            if (scalar.HasValue) return Compare(scalar.Value, op, first);

            long? held = character.Count(code, first, "");
            if (!held.HasValue) return Answer.Unknown;
            return op switch
            {
                '=' => Bool(held.Value > 0),
                '!' => Bool(held.Value == 0),
                _ => Answer.Unknown,
            };
        }

        /// <summary>
        /// «PO!19649» none held, «PO=21619» one at least, «PO&lt;2269,10» fewer than ten, «PO&gt;x,n» more
        /// than n.
        /// </summary>
        private static Answer Holding(Condition condition, Func<int, int> held)
        {
            if (condition.Args.Count == 0 || !int.TryParse(condition.Args[0], out int item)) return Answer.Unknown;
            int have = held(item);
            if (condition.Args.Count == 1)
            {
                return condition.Operator switch
                {
                    '=' => Bool(have > 0),
                    '!' => Bool(have == 0),
                    _ => Answer.Unknown,
                };
            }
            return long.TryParse(condition.Args[1], out long count) ? Compare(have, condition.Operator, count) : Answer.Unknown;
        }

        private static Answer Job(Condition condition, Func<int, int>? level)
        {
            if (level == null || condition.Args.Count == 0 || !int.TryParse(condition.Args[0], out int job)) return Answer.Unknown;
            int have = level(job);
            if (condition.Args.Count == 1)
            {
                return condition.Operator switch
                {
                    '=' => Bool(have > 0),
                    '!' => Bool(have == 0),
                    _ => Answer.Unknown,
                };
            }
            return long.TryParse(condition.Args[1], out long wanted) ? Compare(have, condition.Operator, wanted) : Answer.Unknown;
        }

        /// <summary>The objectives still to do in the current steps of the quests under way, compared.</summary>
        private static Answer Pending(Facts facts, char op, long value)
        {
            if (facts.Log == null || facts.Book == null) return Answer.Unknown;
            var pending = new List<int>();
            foreach (var run in facts.Log.Doing())
            {
                var step = facts.Book.Step(run.StepId);
                if (step == null) continue;
                pending.AddRange(step.Objectives.Select(o => o.Id).Where(id => run.IncludesObjective(id) && !run.Done.Contains(id)));
            }
            return op switch
            {
                '=' => Bool(pending.Contains((int)value)),
                '!' => Bool(!pending.Contains((int)value)),
                // '>' and '<' are «done» and «not done», as the client words them (its texts
                // ui.grimoire.quest.objective done / notDone beside pending / notPending): the
                // samples of «Genio en movimiento» drop on «Qo<13805», the step's very first
                // objective, which no other reading lets through.
                '>' => Bool(facts.Log.ObjectiveDone((int)value)),
                '<' => Bool(!facts.Log.ObjectiveDone((int)value)),
                _ => Answer.Unknown,
            };
        }

        private static Answer EquipmentState(Condition condition, Facts facts)
        {
            if (condition.Args.Count != 1 || !int.TryParse(condition.Args[0], out int slot))
                return Answer.Unknown;

            if (slot == -1)
            {
                if (facts.EmptyEquipment == null) return Answer.Unknown;
                bool? empty = facts.EmptyEquipment();
                if (!empty.HasValue) return Answer.Unknown;
                return condition.Operator switch
                {
                    '!' => Bool(empty.Value),
                    '=' => Bool(!empty.Value),
                    _ => Answer.Unknown,
                };
            }

            if ((slot < 0 || slot > Equipment.LastWornSlot) && !BonusSlots.IsBonusSlot(slot))
                return Answer.Unknown;
            if (facts.OccupiedEquipmentSlot == null)
                return Answer.Unknown;

            bool? occupied = facts.OccupiedEquipmentSlot(slot);
            if (!occupied.HasValue) return Answer.Unknown;
            return condition.Operator switch
            {
                '=' => Bool(occupied.Value),
                '!' => Bool(!occupied.Value),
                _ => Answer.Unknown,
            };
        }

        private static Answer Compare(long have, char op, long value) => op switch
        {
            '=' => Bool(have == value),
            '!' => Bool(have != value),
            '>' => Bool(have > value),
            '<' => Bool(have < value),
            _ => Answer.Unknown,
        };

        private static Answer Truth(bool have, char op) => op switch
        {
            '=' => Bool(have),
            '!' => Bool(!have),
            _ => Answer.Unknown,
        };

        private static Answer Bool(bool yes) => yes ? Answer.True : Answer.False;
    }
}
