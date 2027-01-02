using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Watching somebody else's fight: the swords of the map's fight list (kay with a fight and no
    /// fighter, SpectatorUi.JoinFightAsSpectator) or a friend's, guild mate's or alliance mate's
    /// fight from their lists (kal { f2 the character }, fhs.egi).
    /// </summary>
    /// <remarks>
    /// <para>
    /// After loading the arena, the client asks for the current board. The spectator join puts it
    /// in spectator mode; the snapshot contains the public fight state without the private player
    /// controls sent on reconnection. The spectator then receives the fight's public updates.
    /// </para>
    /// <para>
    /// A spectator is no fighter: FightOf does not find him, so nothing he sends plays. His
    /// session carries the fight's id, as a fighter's does, so that he hears the fight and not the
    /// map around it; and his roleplay map is kept where a fighter's is, so a client closed while
    /// watching comes back where it was.
    /// </para>
    /// </remarks>
    public static partial class FightHandler
    {
        /// <summary>Who watches each fight: fight → characters.</summary>
        private static readonly ConcurrentDictionary<long, ConcurrentDictionary<long, byte>> _spectators = new();

        /// <summary>The sessions watching a fight.</summary>
        internal static List<GameSession> SpectatorsOf(FightInstance fight)
        {
            var sessions = new List<GameSession>();
            if (!_spectators.TryGetValue(fight.FightId, out var watching)) return sessions;
            foreach (long id in watching.Keys)
            {
                var session = SessionRegistry.FindByCharacter(id);
                if (session != null && session.State.SpectatingFightId == fight.FightId) sessions.Add(session);
                else watching.TryRemove(id, out _);
            }
            return sessions;
        }

        /// <summary>Those of them who already have the board: what happens before it is on it.</summary>
        private static IEnumerable<GameSession> WatchingNow(FightInstance fight)
            => SpectatorsOf(fight).Where(session => !session.State.SpectatorBoardPending);

        // 3.6 help texts 1120362 and 1176656 direct spectators to the Koliseo.
        // Never put arena fights in FightsOnMap: those fights have no joinable swords.
        private const long KoliseoHall = 81788928;
        private static bool IsKoliseoHall(long map)
            => map == KoliseoHall && Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal);

        private static List<FightInstance> SpectatorList(long map)
        {
            var result = FightsOnMap(map);
            if (IsKoliseoHall(map))
                result.AddRange(_activeFights.Values.Where(f => f.Reglas.PagaElKoliseo &&
                    f.State == FightState.Ongoing).OrderBy(f => f.FightId));
            return result;
        }

        // 3.6 echoes only the low 16 bits from the fight window (7100087 -> 22199).
        // Only resolve IDs actually shown to this session. Ambiguous rows are never guessed.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameSession, Dictionary<ushort, long>>
            HallRows = new();

        private static FightInstance? ListedFight(GameSession session, int id)
        {
            if (IsKoliseoHall(session.MapId) && id is >= short.MinValue and <= ushort.MaxValue &&
                HallRows.TryGetValue(session, out var rows) && rows.TryGetValue(unchecked((ushort)id), out long full))
                return full == 0 ? null : FightById(full);
            return FightById(id);
        }

        private static Task UpdateHallCountAsync()
            => IsKoliseoHall(KoliseoHall)
                ? SessionRegistry.BroadcastToMapAsync(KoliseoHall, new Game.MapFightCountEvent(SpectatorList(KoliseoHall).Count), fightId: 0)
                : Task.CompletedTask;

        /// <summary>Why this character may not watch that fight, or null when he may.</summary>
        internal static string? WhyNotWatch(FightInstance? fight, SessionState who, bool fromTheMap)
        {
            if (who == null || who.CharacterId <= 0) return "no character";
            if (fight == null) return "no such fight";
            if (fight.State != FightState.Ongoing) return "the fight has not started";
            if (fight.Reglas.PagaElKoliseo && !IsKoliseoHall(who.MapId)) return "not in the koliseo hall";
            if (who.IsInFight || who.FightId != 0 || who.SpectatingFightId != 0 || FightOf(who.CharacterId) != null)
                return "already in a fight";
            if (fight.OptionOn(FightInstance.Azules, FightInstance.OptionSecret)
                || fight.OptionOn(FightInstance.Rojos, FightInstance.OptionSecret))
                return "the fight takes no spectators";
            if (fromTheMap && !fight.Reglas.PagaElKoliseo && who.MapId != fight.RoleplayMapId) return "not on the map of the fight";
            return null;
        }

        /// <summary>
        /// The fight that character is in, watched from wherever one
        /// stands -- the lists that offer it are the friends', the guild's and the alliance's.
        /// </summary>
        internal static async Task WatchCharacterAsync(GameSession session, Game.FightSpectatePlayerRequest request)
        {
            var fight = FightOf(request.PlayerId);
            if (fight == null) return;
            // The dispatcher owns the session turn. Recheck membership after taking the fight turn.
            await InTurnAsync(fight, async () =>
            {
                if (FightById(fight.FightId) != fight || fight.Gone.Contains(request.PlayerId)
                    || !fight.Todos.Any(f => f.Id == request.PlayerId)) return;
                await WatchAsync(session, fight, fromTheMap: false);
            });
        }

        private static async Task WatchAsync(GameSession me, FightInstance? fight, bool fromTheMap)
        {
            string? why = WhyNotWatch(fight, me.State, fromTheMap);
            if (why != null)
            {
                Program.LogDebug($"[Fight] {me.State.CharacterName} does not watch fight #{fight?.FightId}: {why}.");
                return;
            }

            var state = me.State;
            _spectators.GetOrAdd(fight!.FightId, _ => new ConcurrentDictionary<long, byte>())[me.CharacterId] = 0;

            // Off the map he stands on, as somebody going into a fight goes off it.
            await me.Map.SendAsync(new Jondo.Unity.Protocol.Game.ContextRemoveElementEvent(me.CharacterId),
                me.Id, fightId: 0);

            await OpenWindows.CloseAllAsync(me);
            state.RoleplayMapId = state.MapId;
            state.RoleplayCellId = state.CellId;
            state.SpectatingFightId = fight.FightId;
            state.SpectatorBoardPending = true;
            state.FightId = fight.FightId;
            state.MapId = fight.MapId;

            await me.SendAsync(new Game.ContextDestroyEvent());
            await me.SendAsync(new Game.ContextCreationEvent(Game.GameContext.Fight));
            await me.SendAsync(new Game.MapCurrentEvent(fight.MapId));
            await me.SendAsync(ServerTimeMessages.Snapshot());
            Program.LogDebug($"[Fight] {state.CharacterName} watches fight #{fight.FightId}.");
        }

        /// <summary>The fight this session still owes its spectator's board, once its client asked for it.</summary>
        internal static FightInstance? PendingSpectatorBoard(GameSession session)
        {
            var state = session.State;
            if (!state.SpectatorBoardPending || state.SpectatingFightId == 0) return null;
            var fight = FightById(state.SpectatingFightId);
            return fight != null && fight.State == FightState.Ongoing ? fight : null;
        }

        /// <summary>The ongoing board, privately to the spectator, under their session turn and the fight turn.</summary>
        internal static async Task SendSpectatorBoardAsync(GameSession session, FightInstance fight)
        {
            if (PendingSpectatorBoard(session) != fight) return;
            session.State.SpectatorBoardPending = false;

            await session.SendAsync(new Game.FightPingsEvent(new Dictionary<int, int>(), new Dictionary<long, int>()));

            var monsters = fight.Reglas.EnfrenteHayMonstruos && fight.TaxCollectorUuid == null
                ? fight.Rojo.Where(f => f.IsMonster).Select(f => f.MonsterId).ToArray() : [];
            var type = FightTypeOf(fight);
            await session.SendAsync(new Game.FightStartingEvent(false, type, monsters, checked((int)fight.FightId), 0));
            // The nested spectator summary historically has the first flag set and the fourth unset.
            // Preserve that combination; the outer message selects spectator mode.
            await session.SendAsync(new Game.FightSpectatorJoinEvent(new(
                IsTeamPhase: true, IsFightStarted: false, TimeMaxBeforeFightStart: 0,
                FightType: fight.Reglas.KaaConCuentaAtras ? type : Game.FightType.Challenge)));

            var fighters = TodosLosCombatientes(fight).ToArray();
            var snapshots = new Dictionary<Fighter, Game.ActorPositionInformation>();
            Game.ActorPositionInformation Snapshot(Fighter fighter)
            {
                if (!snapshots.TryGetValue(fighter, out var actor))
                    snapshots[fighter] = actor = BoardFighter(fight, fighter, ongoing: true);
                return actor;
            }

            foreach (var fighter in fighters)
                await session.SendAsync(new Game.FightFighterShowEvent(Snapshot(fighter)));

            await session.SendAsync(new Game.EntitiesDispositionEvent(fighters.Where(f => f.IsAlive)
                .Select(f => PlacementSpot(fight, f)).ToArray()));
            await session.SendAsync(new Game.FightSynchronizeEvent(FightersInPlayOrder(fight)
                .Select(Snapshot).ToArray()));

            if (ResumedTurn(fight) is { } turn) await session.SendAsync(turn);

            await session.SendAsync(new Game.FightNewRoundEvent(0, fight.RoundNumber));
            await session.SendAsync(OptionUpdate(fight, FightInstance.Azules, FightInstance.OptionSecret,
                fight.OptionOn(FightInstance.Azules, FightInstance.OptionSecret)));
            await session.SendAsync(FightTimeline(fight));
            await session.SendAsync(FightBuffSnapshot(fight));
            await session.SendAsync(FightMapSnapshot(fight));
            await session.SendAsync(new Game.AreaFightModifierUpdateEvent([]));
        }

        private static Game.FightTurnEvent? ResumedTurn(FightInstance fight)
        {
            var announced = fight.LastAnnouncedTurn;
            if (!announced.Announced) return null;
            int remaining = announced.RemainingDeciseconds(DateTime.UtcNow);
            return new(announced.FighterId, announced.Deciseconds, AdditionalId: "", RemainingDeciseconds: announced.Carried,
                TurnTimeOverrideDeciseconds: remaining > 0 ? remaining : null, TurnOrder: 0);
        }

        private static Game.FightEffectsRefreshEvent FightBuffSnapshot(FightInstance fight)
            => new(LiveBuffs(fight).Select(row => BoardEffect(row.Target, row.Buff)).ToArray());

        /// <summary>
        /// The fight's turn list. A fallen monster or player keeps his place in it, marked, and the turns' numbers
        /// count him; a fallen summon leaves it.
        /// </summary>
        /// <param name="justFallen">Sent for a death: whoever has fallen since the last one is left out of it, and
        /// comes back marked in the next, as the real server tells it.</param>
        internal static Game.FightTurnListEvent FightTimeline(FightInstance fight, bool justFallen = false)
        {
            var turns = new List<Game.FightTurnEntity>();
            var extra = fight.AdditionalShown;
            var alive = CarouselOrder(fight);
            var fallen = fight.State == FightState.Placement ? []
                : fight.TurnOrder.Where(f => !f.IsAlive && !f.EsInvocado && (!justFallen || fight.FallenTold.Contains(f.Id))).Select(f => f.Id).ToHashSet();
            foreach (long id in fight.TurnOrder.Select(f => f.Id).Where(id => fallen.Contains(id) || alive.Contains(id)).Concat(alive).Distinct())
            {
                turns.Add(new Game.FightTurnEntityCaseWithFlag(new(fallen.Contains(id), id)));
                if (extra?.After != id) continue;
                turns.Add(new Game.FightTurnEntityCaseWithAdditionalId(new(extra.Fighter.Id, extra.Id)));
                extra = null;
            }
            if (extra != null) turns.Add(new Game.FightTurnEntityCaseWithAdditionalId(new(extra.Fighter.Id, extra.Id)));
            return new(turns);
        }

        private static Game.FightRemovableEffectExtendedInformation BoardEffect(Fighter target, Buff buff)
        {
            var (category, boost) = DatabaseManager.EffectFamily(buff.EffectId);
            var kind = FightProtocol.FamiliaDelEmbrujo(buff.EffectId, category, boost) switch
            {
                2 => Game.FightEffectKind.State,
                4 => Game.FightEffectKind.Unknown4,
                FightProtocol.HiddenFamily => Game.FightEffectKind.Triggered,
                _ => Game.FightEffectKind.Unknown0,
            };
            var trigger = FightProtocol.WireTrigger(buff.Disparador);
            var (param1, param2, param3) = BoardEffectParameters(buff);
            return new(new(param1, target.Id, buff.Numero, buff.NivelOrigen, new(buff.CaducaEnRonda, 0),
#if JONDO_MODERN_PROTOCOL
                new Game.FightEffectTrigger(null, [], trigger),
#else
                trigger,
#endif
                 buff.EffectUid, buff.Critico, param3, new(-1, -1), param2, buff.HechizoOrigen,
                 kind, Game.EffectDissipationState.Dissipated), buff.Quien, buff.EffectId);
        }

        private static (int Param1, int Param2, int Param3) BoardEffectParameters(Buff buff)
        {
            if (buff.AnnouncedParameters is { } announced) return announced;

            // Engine-created damage-taken rows can have only the resolved percentage. The
            // client multiplies by Param1 for effect 1163; placing it in Param3 makes previews zero.
            if (buff.EffectId == Buffs.DanoSufridoPorCiento) return (buff.Cuanto, 0, 0);
            if (buff.Dado != 0 || buff.Cara != 0 || buff.Valor != 0) return (buff.Dado, buff.Cara, buff.Valor);

            return (0, 0, buff.Estado != 0 && buff.Cuanto == 0 ? buff.Estado : buff.Cuanto);
        }

        /// <summary>
        /// A spectator's kme: out of the fight, back where he was. False when the session watches
        /// nothing, so the kme is a fighter's.
        /// </summary>
        public static async Task<bool> StopWatchingAsync(GameSession me)
        {
            if (me.State.SpectatingFightId == 0) return false;
            await SendSpectatorHomeAsync(me);
            return true;
        }

        /// <summary>The rows of the end screen as one of the fight sees them, or, with no character, as whoever watched it does.</summary>
        internal static List<Network.FightProtocol.FightResult> EndScreenOf(FightInstance fight, bool azulGana, ViewerResult? viewer = null)
        {
            var results = new List<Network.FightProtocol.FightResult>();
            foreach (var f in fight.Azul)
            {
                if (f.EsInvocado || f.EsIlusion) continue;
                results.Add(FinDe(f, azulGana, viewer, RewardOf(fight, f.Id)));
            }
            int lastWave = fight.Rojo.Count == 0 ? 0 : fight.Rojo.Max(f => f.Wave);
            // A monster of the group brought back by another is still one of the group: Sylargh
            // killed and revived by a zombie was missing from the end screen's enemies.
            foreach (var f in fight.Rojo)
            {
                if (!f.BeatenAsGroupMember || f.EsIlusion) continue;
                if (FellInAnEarlierWave(f, lastWave)) continue;
                results.Add(FinDe(f, !azulGana, viewer, RewardOf(fight, f.Id)));
            }

            // An aggression between the cities: each one's honour, in the end screen's honour column.
            foreach (var result in results) result.Pvp = AlignmentWar.ResultOf(fight, result.Fighter);
            // And the tax collectors of the territory, among the winners, with what they took.

            // The tax collector that was fought is a row on its side, the same for both sides, with
            // its level: the client names it after its first and last name, which it knows from the
            // fight. A bare entry, with no level, was «???», level 0; told again as monster 3859
            // before the end, the screen drew it as an enemy's icon on the losers' side whatever it
            // did -- under the defenders' winners and the attackers' losers alike. Its head stays a
            // «?»: the client draws one for a player only.
            if (fight.TaxCollectorUuid != null)
            {
                foreach (var result in results)
                {
                    var collector = fight.Buscar(result.Fighter);
                    if (collector == null || collector.TaxCollectorFirstName <= 0) continue;
                    result.Level = Math.Max(1, collector.Level);
                    result.Xp = ExperienceTable.LevelFloor(result.Level);
                }
            }

            return results;
        }

        /// <summary>The end screen, to those who watch: everybody's rows, and nothing of theirs in it.</summary>
        private static async Task SpectatorsSeeTheEndAsync(FightInstance fight, bool azulGana)
        {
            var watching = WatchingNow(fight).ToList();
            if (watching.Count == 0) return;
            int duration = (int)Math.Max(0, (DateTime.UtcNow - fight.StartedAt).TotalMilliseconds);
            var end = new Game.FightEndEvent(null, EndScreenOf(fight, azulGana).Select(FightSettlementMessages.Row)
                .Concat(CollectorRows(fight)).ToArray(), [], duration, 0, null, -1);
            foreach (var session in watching)
            {
                try
                {
                    await session.SendAsync(end);
                    session.State.SpectatorSawTheEnd = true;
                }
                catch (Exception ex) { Program.LogDebug($"[Fight] Could not show {session.Id} the end: {ex.Message}"); }
            }
        }

        /// <summary>A fight over: its spectators go back where they were.</summary>
        private static async Task SpectatorsHomeAsync(FightInstance fight)
        {
            foreach (var session in SpectatorsOf(fight))
            {
                try { await SendSpectatorHomeAsync(session); }
                catch (Exception ex) { Program.LogDebug($"[Fight] Could not send spectator {session.CharacterId} home: {ex.Message}"); }
            }
            _spectators.TryRemove(fight.FightId, out _);
        }

        /// <summary>A side closing itself to spectators (OptionSecret) sends those watching home.</summary>
        internal static Task SpectatorsOutAsync(FightInstance fight) => SpectatorsHomeAsync(fight);

        /// <summary>One spectator out: a placement's way out, jxa, kml, kmp and the map he was on.</summary>
        private static async Task SendSpectatorHomeAsync(GameSession me)
        {
            var state = me.State;
            long fightId = state.SpectatingFightId;
            if (_spectators.TryGetValue(fightId, out var watching)) watching.TryRemove(me.CharacterId, out _);
            bool boardShown = !state.SpectatorBoardPending, sawTheEnd = state.SpectatorSawTheEnd;
            state.SpectatingFightId = 0;
            state.SpectatorBoardPending = false;
            state.SpectatorSawTheEnd = false;
            state.FightId = 0;
            BackToRoleplayMap(me);

            // An end with no results is how the client knows that a spectator goes: it puts away
            // the panel of the fighter in play, which stayed over the bar of whoever left before.
            if (boardShown && !sawTheEnd) await me.SendAsync(new Game.FightEndEvent(null, [], [], 0, 0, null, 0));
            await SendLeaveContextAsync(me);
            await me.SendAsync(new Game.MapCurrentEvent(me.MapId));
            await me.SendAsync(ServerTimeMessages.Snapshot());
            // His own life and points again: after the end screen his bar kept those of the last fighter he saw.
            await me.SendAsync(CharacteristicsMessages.Live.Snapshot(me));
            await BackOnTheMapAsync(me);
            Program.LogDebug($"[Fight] {state.CharacterName} stops watching fight #{fightId}.");
        }

        // ─── The spectator window's lists ───────────────────────────────────────

        private static async Task SendLeaveContextAsync(GameSession session)
        {
            await session.SendAsync(new Game.FightEndKickedEvent());
            await session.SendAsync(new Game.ContextDestroyEvent());
            await session.SendAsync(new Game.ContextCreationEvent(Game.GameContext.RolePlay));
        }

        /// <summary>
        /// The map's fights (jrv → jyc), as SpectatorUi lists them: each with its kind, its start,
        /// whether it takes spectators, and each side's size, mean level and options.
        /// </summary>
        internal static async Task RunningFightsAsync(GameSession session, int uid)
        {
            var listed = new List<Game.RunningFightInformation>();
            foreach (var fight in SpectatorList(session.MapId))
            {
                await InTurnAsync(fight, () =>
                {
                    if (FightById(fight.FightId) == fight && fight.State != FightState.Ended)
                    {
                        bool secret = fight.OptionOn(FightInstance.Azules, FightInstance.OptionSecret)
                                      || fight.OptionOn(FightInstance.Rojos, FightInstance.OptionSecret);
                        var arena = fight.Reglas.PagaElKoliseo && fight.KoliseoMode is >= 0 and <= 3
                            ? ArenaMessages.TypeFor(fight.KoliseoMode) : (Game.ArenaType?)null;
                        listed.Add(new(arena, new(checked((int)fight.FightId), FightTypeOf(fight),
                            fight.StartedAt.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                            secret, [ListTeam(fight, FightInstance.Azules), ListTeam(fight, FightInstance.Rojos)])));
                    }
                    return Task.CompletedTask;
                });
            }
            if (IsKoliseoHall(session.MapId))
            {
                var rows = new Dictionary<ushort, long>();
                foreach (var row in listed)
                {
                    int id = row.FightExternalInformation!.FightId;
                    var key = unchecked((ushort)id);
                    if (!rows.TryAdd(key, id)) rows[key] = 0;
                }
                HallRows.AddOrUpdate(session, rows);
            }
            await session.SendAsync(new Game.MapRunningFightsResponse(listed), uid);
        }

        private static IEnumerable<Fighter> ListedFighters(FightInstance fight, int team)
            => fight.Bando(team).Where(f => !f.EsInvocado && f.IsAlive);

        private static Game.FightTeamsWithOptions ListTeam(FightInstance fight, int team)
        {
            var (type, leader) = MapTeamLeader(fight, team);
            var side = ListedFighters(fight, team).ToArray();
            int mean = side.Length == 0 ? 0 : (int)side.Average(f => f.Level);
            // The spectator window consumes the light case, not the map's member-list case.
            var light = new Game.FightTeamLightInformation(false, false, side.Length, false, false, false, mean);
            return new(new(type, leader, Game.Alignment.Without, TeamIdentity(team), 0,
                           new Game.FightTeamInformationCaseLightInformation(light)),
                       new(false, fight.OptionOn(team, FightInstance.OptionPartyOnly), false, false));
        }

        /// <summary>One fight's people, for the spectator window's detail.</summary>
        internal static async Task FightDetailsAsync(GameSession session, Game.MapRunningFightDetailsRequest request, int uid)
        {
            var fight = ListedFight(session, request.FightId);
            if (fight == null) return;

            Game.MapRunningFightDetailsResponse? details = null;
            await InTurnAsync(fight, () =>
            {
                if (FightById(fight.FightId) == fight &&
                    (!fight.Reglas.PagaElKoliseo || (IsKoliseoHall(session.MapId) && fight.State == FightState.Ongoing)))
                    details = new(ListedFighters(fight, FightInstance.Rojos).Select(FighterDetail).ToArray(),
                                  ListedFighters(fight, FightInstance.Azules).Select(FighterDetail).ToArray());
                return Task.CompletedTask;
            });
            if (details != null) await session.SendAsync(details, uid);
        }

        private static Game.FighterLightInformation FighterDetail(Fighter fighter)
        {
            const int monsterBreed = -2; // The spectator portrait uses the monster ID for this breed.
            if (fighter.TaxCollectorFirstName != 0 || fighter.TaxCollectorLastName != 0)
                return new(Game.Gender.Male, fighter.IsAlive, fighter.Id, 0, fighter.Level, fighter.Wave,
                    new Game.FighterLightInformationCaseTaxCollectorInformation(
                        new(fighter.TaxCollectorFirstName, fighter.TaxCollectorLastName)));
            if (fighter.IsCompanion)
                return new(Game.Gender.Male, fighter.IsAlive, fighter.Id, fighter.Breed, fighter.Level, fighter.Wave,
                    new Game.FighterLightInformationCaseEntityInformation(new(fighter.DrivenBy, fighter.CompanionId)));
            if (fighter.IsMonster && fighter.MonsterId != 0)
                return new(Game.Gender.Male, fighter.IsAlive, fighter.Id, monsterBreed, fighter.Level, fighter.Wave,
                    new Game.FighterLightInformationCaseMonsterInformation(new(fighter.MonsterId)));

            // A character's gender comes from its stored row; a bot carries its own.
            int sex = fighter.IsMonster ? 0 : fighter.IsBot ? fighter.Sex : DatabaseManager.GetCharacterById(fighter.Id)?.Sex ?? 0;
            return new(sex == 1 ? Game.Gender.Female : Game.Gender.Male, fighter.IsAlive, fighter.Id,
                fighter.Breed, fighter.Level, fighter.Wave, new Game.FighterLightInformationCaseNamedInformation(new(fighter.Name ?? "")));
        }

        /// <summary>A spectator gone: off the fight's list. His map is put back by the save on the way out.</summary>
        public static void ForgetSpectator(GameSession me)
        {
            long fightId = me.State.SpectatingFightId;
            if (fightId == 0) return;
            if (_spectators.TryGetValue(fightId, out var watching)) watching.TryRemove(me.CharacterId, out _);
            me.State.SpectatingFightId = 0;
            me.State.SpectatorBoardPending = false;
            me.State.SpectatorSawTheEnd = false;
            me.State.FightId = 0;
        }
    }
}
