using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Jondo.Unity.World.Fights
{
    public enum FightState
    {
        Placement,
        Ongoing,
        Ended
    }

    public class FightInstance
    {
        public long FightId { get; set; }

        /// <summary>This fight's rules: what changes compared to fighting monsters.</summary>
        /// <remarks>
        /// They were two flags, <c>IsDuel</c> and <c>IsKoliseo</c>, and the engine looked at them in sixteen
        /// places spread over five methods. See <see cref="FightRules"/> for why this and not
        /// two engines.
        /// </remarks>
        public FightRules Reglas { get; set; } = FightRules.ContraMonstruos;

        /// <summary>
        /// A character's turn in this fight, in tenths, when the group fought sets one
        /// (groups.json «playerTurn»): the guided tutorial's Puch celestial gives ten minutes.
        /// 0 leaves it to <see cref="Reglas"/>.
        /// </summary>
        public int PlayerTurn { get; set; }

        /// <summary>
        /// Whether this monster fight began from a soul stone, or null when its origin is unknown.
        /// Soul-stone fights are marked to keep their quest and capture rules distinct.
        /// </summary>
        public bool? SoulStoneFight { get; set; } = false;

        private readonly HashSet<long> _soulCapturers = new();

        public bool TryClaimSoulCapture(long characterId, bool shared = false)
        {
            lock (_soulCapturers)
                return (shared || _soulCapturers.Count == 0) && _soulCapturers.Add(characterId);
        }

        public void ReleaseSoulCapture(long characterId)
        {
            lock (_soulCapturers) _soulCapturers.Remove(characterId);
        }

        /// <summary>Whether there are people opposite and not monsters. The same IsDuel said.</summary>
        public bool EsPvp => !Reglas.EnfrenteHayMonstruos;

        public long MapId { get; set; }
        /// <summary>Who in this fight has already received the preparation.</summary>
        /// <remarks>
        /// This was <c>HasLoadedMap</c>, ONE boolean for the whole fight, and it worked while
        /// there was only one person inside: against monsters, the only player set it and that was it.
        /// In a challenge there are two, and the flow is the same for each one through his own socket:
        ///
        /// <code>
        ///   C-&gt;S  kmv          «I am on the fight map now, give me the actors»
        ///   S-&gt;C  the preparation: jxg of each fighter, kba, jzu, kam, kaa, kae...
        /// </code>
        ///
        /// With the shared flag, the FIRST to send the kmv set it and the second was
        /// answered that there was no preparation pending any more. His client stayed in roleplay mode —with
        /// his spell bar, without fighters and without a ready button— looking at the previous map.
        /// Whether one or the other launched the challenge changed nothing: the second to
        /// load the map always failed, which is a race and not a role.
        ///
        /// Per fighter and not per fight, and with a lock because the two clients arrive through two
        /// connections at once.
        /// </remarks>
        private readonly HashSet<long> _preparados = new HashSet<long>();

        /// <summary>The last turn whose «confirm to me» was already handled, as round and position.</summary>
        private (int Ronda, int Puesto, long Quien) _turnoAtendido = (-1, -1, -1);

        /// <summary>Its own lock: it shares nothing with the preparation's.</summary>
        private readonly object _candadoDelTurno = new object();

        /// <summary>
        /// The fight's turn: one at a time touches it.
        /// </summary>
        /// <remarks>
        /// A fight is shared: a party, a challenge, the koliseo, the defenders of a tax collector
        /// all act on it from their own connections, and its clocks from the pool's threads. The
        /// session's own lock (GameSession.UnoCadaVez) only kept ONE connection from trampling
        /// itself, so two people pressing ready at once started the fight twice, two of a party
        /// took one placement cell, and a turn clock armed from one session passed the turn while
        /// the player whose turn it was cast from his. Whoever acts on a fight from outside it --
        /// what the client sends about the fight, its clocks, somebody joining or leaving it --
        /// takes this first, after his session's own lock and never before it.
        ///
        /// It is not reentrant: it is taken where the work comes in, never inside it.
        /// </remarks>
        public SemaphoreSlim Turno { get; } = new SemaphoreSlim(1, 1);

        /// <summary>Placement offers by request ID. Access only under this instance's fight turn.</summary>
        public Dictionary<int, (long Requester, long Requested)> PlacementSwaps { get; } = new();

        private int _arrancado;

        /// <summary>
        /// Whether this is the first call to start the fight for real: the burst that opens it goes
        /// out once, whoever asks for it second.
        /// </summary>
        public bool TryClaimStart() => Interlocked.Exchange(ref _arrancado, 1) == 0;

        private int _settlementStarted;

        /// <summary>Only the first completion signal may settle this fight.</summary>
        public bool TryClaimSettlement() => Interlocked.Exchange(ref _settlementStarted, 1) == 0;

        /// <summary>
        /// Lets through ONE single confirmation per turn.
        /// </summary>
        /// <remarks>
        /// The server sends a «confirm to me» (jxh) before each turn and the client answers with its
        /// jwz. With a single person in the fight that is one question and one answer; in a
        /// challenge the question goes to both and both answer, and what hangs from the answer
        /// —undoing expired summons, sweeping fulfilled buffs, giving back points— has to
        /// happen once and not twice. This is where it is decided which of the two answers does the
        /// work; the other is just ignored.
        /// </remarks>
        /// <param name="fighterId">
        /// Whose turn it is. The index alone is not a turn: a death or a summon in the middle of a
        /// round rebuilds the order and moves everybody's index, and the next turn can land on
        /// the index of the last one confirmed. Measured: the Ocra's own turn at index 2 of round
        /// R, a fighter before him gone, his Arakna summoned at index 2 -- and her turn, "round R,
        /// index 2", was taken for the one already opened. No jzc went out, the fight stood still
        /// and the client's clock ran into the negatives.
        /// </param>
        public bool AtenderElTurnoUnaVez(int round, int turnIndex, long fighterId = 0)
        {
            lock (_candadoDelTurno)
            {
                if (_turnoAtendido == (round, turnIndex, fighterId)) return false;
                _turnoAtendido = (round, turnIndex, fighterId);
                LastTurnBegun = (round, fighterId);
                return true;
            }
        }

        /// <summary>
        /// Whether the turn at hand has been announced (jzc) or is still waiting for a client to
        /// confirm it (jxh sent, jwz not back). A fight whose only human closed the game parks
        /// here, and somebody reconnecting needs to know which of the two he is walking into.
        /// </summary>
        /// <summary>
        /// The round and the fighter of the last turn whose start was confirmed, whatever its index
        /// has become since: summons put on or taken off during a turn move the index, not this.
        /// </summary>
        public (int Round, long Fighter) LastTurnBegun { get; private set; }

        public bool TurnAwaitingConfirmation
        {
            get { lock (_candadoDelTurno) return _turnoAtendido != (RoundNumber, TurnSlot, CurrentFighter?.Id ?? 0); }
        }

        private (int Round, int Slot, long Fighter) _turnoConfirmandose;
        private readonly HashSet<long> _quienesConfirmaron = new();

        /// <summary>
        /// Someone's client confirmed this turn (jwz): whether, with him, everyone of
        /// <paramref name="awaited"/> has. A turn opens only once every client has shown what came
        /// before it.
        /// </summary>
        /// <remarks>
        /// The first jwz used to open it. With two clients, one in the background answered at once
        /// while the other was still drawing the tax collector's spells: the next player's clock
        /// started under his animations, his actions were blocked and his turn ran short (fight
        /// #1001, the tax collector's turn handed on 185 ms after it began).
        /// </remarks>
        public bool ConfirmTurn(int round, int turnSlot, long fighterId, long who, IEnumerable<long> awaited)
        {
            lock (_candadoDelTurno)
            {
                if (_turnoConfirmandose != (round, turnSlot, fighterId))
                {
                    _turnoConfirmandose = (round, turnSlot, fighterId);
                    _quienesConfirmaron.Clear();
                }
                _quienesConfirmaron.Add(who);
                return awaited.All(_quienesConfirmaron.Contains);
            }
        }

        /// <summary>
        /// The last turn that went out as a jzc: who, at what index and round, for how long, and
        /// when. It is what a reconnecting client is told first, so that his carousel and his
        /// clock line up with everybody else's. Measured in the reconnection capture: the burst
        /// carries the jzc of the turn IN PROGRESS with f6 = what is left of it, 132 tenths where
        /// 21.8 seconds of a 350 turn had gone by.
        /// </summary>
        public AnnouncedTurn LastAnnouncedTurn { get; set; }

        /// <param name="Carried">The tenths carried from the fighter's last turn, on top of <paramref name="Deciseconds"/>.</param>
        public readonly record struct AnnouncedTurn(long FighterId, int Index, int Round,
                                                    int Deciseconds, DateTime StartedUtc, int Carried = 0)
        {
            public bool Announced => FighterId != 0;

            /// <summary>What is left of it, carried time and all, in tenths of a second; never below zero.</summary>
            public int RemainingDeciseconds(DateTime nowUtc)
            {
                if (!Announced) return 0;
                long gone = (long)(nowUtc - StartedUtc).TotalMilliseconds / 100;
                return (int)Math.Max(0, Deciseconds + Carried - gone);
            }
        }

        /// <summary>Whether this one has already been sent the preparation.</summary>
        public bool HasPrepared(long fighterId)
        {
            lock (_preparados) return _preparados.Contains(fighterId);
        }

        /// <summary>Records him as prepared. Returns false if he already was.</summary>
        /// <remarks>
        /// Recording and checking in the same call is what keeps two frames from the same
        /// client —the kmv and the kkr arrive almost together— from sending the preparation twice.
        /// </remarks>
        public bool MarkPrepared(long fighterId)
        {
            lock (_preparados) return _preparados.Add(fighterId);
        }

        /// <summary>Unrecords him, to send him the preparation again from scratch.</summary>
        public void ForgetPreparation(long fighterId)
        {
            lock (_preparados) _preparados.Remove(fighterId);
        }
        public FightState State { get; private set; } = FightState.Placement;

        // ═══════════════════════════════════════════════════════════════════
        //  The two sides
        // ═══════════════════════════════════════════════════════════════════
        //
        // They were called Team0 and Team1, and next to them it said «// Players» and «// Monsters». A hundred and five
        // references later that had stopped being a comment and was a belief: half the
        // engine took for granted that the one playing is on blue and on red there are creatures.
        //
        // Against monsters it is true. In a challenge it is true for one of the two, and from there came
        // a whole class of bugs -- the red one could not reposition, did not receive his initial
        // waits, could not abandon, and his «ready» did not count -- that carried no «if»
        // because nobody knew they were assumptions.
        //
        // Blue and Red are the colours of the placement cells and promise nothing about who
        // is inside. Below are the three questions the engine asked by hand in sixty places.

        /// <summary>The side that starts: whoever provokes the fight, or whoever challenges.</summary>
        public const int Azules = 0;

        /// <summary>The other: the monsters, or the challenged.</summary>
        public const int Rojos = 1;

        public List<Fighter> Azul { get; } = new List<Fighter>();
        public List<Fighter> Rojo { get; } = new List<Fighter>();

        /// <summary>The Koliseo mode this fight was matched in, for the ladder; -1 for none.</summary>
        public int KoliseoMode { get; set; } = -1;

        /// <summary>The uuid of the tax collector being attacked, or null when this is not such a fight.</summary>
        public string TaxCollectorUuid { get; set; }

        /// <summary>
        /// The alliance whose tax collector or prism is attacked, or zero. Its side takes people
        /// although it has a monster on it: the members of that alliance who come to defend.
        /// </summary>
        public long DefendingAllianceId { get; set; }

        public List<int> BluePlacementCells { get; } = new List<int>();
        public List<int> RedPlacementCells { get; } = new List<int>();

        /// <summary>Those of the side given.</summary>
        public List<Fighter> Bando(int equipo) => equipo == Rojos ? Rojo : Azul;

        /// <summary>That side's placement cells.</summary>
        public List<int> CasillasDe(int equipo) => equipo == Rojos ? RedPlacementCells : BluePlacementCells;

        /// <summary>Everyone, from both sides.</summary>
        public IEnumerable<Fighter> Todos => Azul.Concat(Rojo);

        /// <summary>Anyone in the fight, whichever side. Null if not there.</summary>
        public Fighter Buscar(long fighterId)
            => Azul.FirstOrDefault(f => f.Id == fighterId)
               ?? Rojo.FirstOrDefault(f => f.Id == fighterId);

        /// <summary>Which side he is on, or -1 if he is not in the fight.</summary>
        public int EquipoDe(long fighterId)
        {
            if (Azul.Exists(f => f.Id == fighterId)) return Azules;
            if (Rojo.Exists(f => f.Id == fighterId)) return Rojos;
            return -1;
        }

        /// <summary>The side opposite the one given.</summary>
        public static int Contrario(int equipo) => equipo == Rojos ? Azules : Rojos;

        /// <summary>Those on his side, himself included. Empty if he is not in the fight.</summary>
        public List<Fighter> Aliados(long fighterId)
        {
            int suyo = EquipoDe(fighterId);
            return suyo < 0 ? new List<Fighter>() : Bando(suyo);
        }

        /// <summary>Those on the other side. Empty if he is not in the fight.</summary>
        public List<Fighter> Enemigos(long fighterId)
        {
            int suyo = EquipoDe(fighterId);
            return suyo < 0 ? new List<Fighter>() : Bando(Contrario(suyo));
        }

        /// <summary>Whether that side still has someone standing.</summary>
        /// <remarks>
        /// This was written by hand as <c>Team0.Exists(f =&gt; f.IsAlive)</c> and called
        /// «alliesAlive», which is only true if whoever asks is on blue. With the side
        /// up front it can no longer be written the wrong way round without noticing.
        /// </remarks>
        public bool SigueVivo(int equipo)
        {
            var side = Bando(equipo);
            // A side with players on it falls with its last player: the allied monsters of a quest
            // fight (Artand beside the character against the Bear-Man) do not keep it going alone.
            // The same rule as CheckFightEnd; without it the fight was marked ended while the
            // handler still saw the side standing, and nobody was ever told.
            bool hasPlayers = false;
            foreach (var f in side)
            {
                if (f.EsInvocado || f.IsMonster || f.TurnsOnTheOtherSide > 0) continue;
                if (f.IsAlive) return true;
                hasPlayers = true;
            }
            // Summons do not keep a side up either (SideStands): a wanted criminal dead with his
            // invulnerable summon still standing left the fight marked ended here and standing there,
            // and nobody was ever told (the Moblibli notice, quest 1926).
            return !hasPlayers && side.Exists(f => f.IsAlive && !f.EsInvocado && f.TurnsOnTheOtherSide <= 0);
        }

        /// <summary>Whether whoever asks won. Also false for whoever was not there.</summary>
        public bool HaGanado(long fighterId)
        {
            int suyo = EquipoDe(fighterId);
            if (WonByRoundLimit) return suyo == WinnerTeamId;
            return suyo >= 0 && SigueVivo(suyo);
        }

        /// <summary>Who opened the fight, even if the first fighter on the side later changes.</summary>
        public long OpenerId { get; init; }

        // A scripted stake belongs to the opener alone, even if settlement is retried.
        private int _stake;
        public bool TryStake(int amount, long balance)
            => amount > 0 && amount <= balance && System.Threading.Interlocked.CompareExchange(ref _stake, amount, 0) == 0;

        public long SettleStake(long character, bool won)
        {
            if (character != OpenerId || character <= 0) return 0;
            int stake = System.Threading.Interlocked.Exchange(ref _stake, -1);
            return won && stake > 0 ? 2L * stake : 0;
        }
        public long ChallengerLeaderId => Azul.FirstOrDefault()?.Id ?? 0;
        public long DefenderLeaderId { get; set; } = -20000;

        /// <summary>
        /// How many times each one has cast each spell in the current turn.
        /// </summary>
        /// <remarks>
        /// THE FIGHT'S, and with the caster in the key. They were in two STATIC dictionaries of
        /// FightHandler indexed only by the spell id, so with two clients fighting at
        /// once one's casts counted against the other's as soon as they shared a spell
        /// —spell ids repeat between players—.
        ///
        /// And worse: they were never emptied. The only thing that cleared them was inside a method with not a
        /// single caller, so on the PROCESS's third cast —adding up all the players and
        /// all the fights— the spell was rejected with «already spent this turn» for every-
        /// body until the server restarted.
        /// </remarks>
        public Dictionary<(long Caster, long Spell), int> CastsThisTurn { get; }
            = new Dictionary<(long, long), int>();

        /// <summary>The same, per target: the cap on casts on the same creature.</summary>
        public Dictionary<(long Caster, long Spell, long Target), int> CastsPerTargetThisTurn { get; }
            = new Dictionary<(long, long, long), int>();

        public List<Fighter> TurnOrder { get; private set; } = new List<Fighter>();
        public int CurrentTurnIndex { get; private set; } = 0;
        // A request queued behind the fight lock can identify its turn without reading
        // the changing turn order. Rebuilding the order does not start another turn.
        private int _turnNumber;
        public int TurnNumber => Volatile.Read(ref _turnNumber);
        public Fighter CurrentFighter => PlayingAdditional?.Fighter ?? OnTheOrder;

        /// <summary>The fighter at the order's current place: the current one but for an additional turn (4059).</summary>
        private Fighter OnTheOrder => TurnOrder.Count > 0 ? TurnOrder[CurrentTurnIndex] : null;

        /// <summary>
        /// What tells this turn from the others of its round, for attending it once: its place in
        /// the order, or past it for an additional turn -- which may come at its own fighter's place.
        /// </summary>
        public int TurnSlot => PlayingAdditional != null ? -1 - CurrentTurnIndex : CurrentTurnIndex;

        public int WinnerTeamId { get; private set; } = -1;
        private bool WonByRoundLimit { get; set; }

        public long RoleplayMapId { get; set; }

        /// <summary>
        /// The Gigalodón's darkness: the tier spell of Pensamientos Oscuros this fight's floor gives
        /// its monsters, or 0 for none. The dispatcher casts all its tiers; only this one goes through.
        /// </summary>
        public int DarknessTier { get; set; }

        /// <summary>The band of light, 0 to 4, of the Gigalodón's floor this fight began on, or -1 outside one.</summary>
        public int RaidLight { get; set; } = -1;

        /// <summary>The most people a side may have in this fight, or 0 for the usual (the Santuario's guardians: 4).</summary>
        public int PeopleCap { get; set; }

        /// <summary>
        /// Who stands for the fight's SCENE, or null. Some monster fights are scripted from the scene
        /// itself, a carrier on neither side: their rows aim at it with "Sce" and at the sides with
        /// "Def" and "Atq". This server has no such carrier, so a fighter of the fight carries the
        /// scene's spells and is the one "Sce" names (the Santuario's Vigilante and Guardián).
        /// </summary>
        public Fighter SceneStandIn { get; set; }

        /// <summary>
        /// The states the fight's scene carries, whoever stands for it: Osabana's season
        /// (Managers.OsavoraFights), which its monsters' spells read off the scene.
        /// </summary>
        public HashSet<int> SceneStates { get; } = new HashSet<int>();

        /// <summary>
        /// The counters the fight's scene keeps (a 4070-4073 on "Sce"), by number. They are the
        /// scene's and not its stand-in's, so they go over to whoever stands for it next when he dies
        /// (Managers.EffectEngine.PassTheScene). The Archivos de la Corteza count their monsters'
        /// forms so (33571, 33574-33576).
        /// </summary>
        public HashSet<int> SceneCounters { get; } = new HashSet<int>();
        public long ArenaMapId { get; set; }

        /// <summary>
        /// When the real fighting started, to know how long it lasted: the end-of-fight
        /// screen shows it at the top right and without this it came out 00:00.
        /// </summary>
        public DateTime StartedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// The number the next buff gets. It belongs to the FIGHT, not to each fighter: in the
        /// capture the player's and the monster's go in the same series, and it is the number with
        /// which each one is later removed.
        /// </summary>
        private int _ultimoEmbrujo;
        public int SiguienteEmbrujo() => ++_ultimoEmbrujo;

        /// <summary>The number the last buff got.</summary>
        public int UltimoEmbrujo => _ultimoEmbrujo;

        /// <summary>The number the last buff had got when this round began: the later ones were put in it.</summary>
        public int LastBuffBeforeThisRound { get; private set; }

        /// <summary>
        /// The number the last buff put as the fight began had got: the rows of its passives,
        /// attitudes and behaviour spells, before anybody's first turn. Zero until the start is over.
        /// </summary>
        public int LastBuffOfTheStart { get; private set; }

        /// <summary>The fight's start is over: what was put so far was put before its first turn.</summary>
        public void CloseTheStart() => LastBuffOfTheStart = _ultimoEmbrujo;

        /// <summary>
        /// Whoever is playing has ended his turn although the turn has not changed yet: what the
        /// turn-end glyph under him makes him cast (793) is put outside his turn, so a one-turn
        /// state it gives him lasts through his next turn, as the Riveteuse's glyph needs (124 at
        /// one turn end, then 125 at the next one on it).
        /// </summary>
        public void CloseTheTurn()
        {
            if (CurrentFighter == null) return;
            CurrentFighter.UltimoEmbrujoDeSuTurno = _ultimoEmbrujo;
            _turnClosed = true;
        }
        private bool _turnClosed;

        /// <summary>
        /// The number the last buff had got when this turn began: the later ones were put at its
        /// start or in it, the earlier ones in the turns before.
        /// </summary>
        public int LastBuffBeforeThisTurn { get; set; }

        /// <summary>
        /// The spell being cast at the top of the resolution now, and the last buff number
        /// before it began: what its own 406 on itself must leave alone (EffectEngine).
        /// </summary>
        public int CastRootSpell { get; set; }

        /// <summary>
        /// The kinds of the blow that is killing somebody right now (D, DR, DS, DE...), for his
        /// death's "X" triggers -- XD, XDS, XDR... --, or null: a death not by a blow.
        /// </summary>
        public IReadOnlyCollection<string>? GolpeMortal { get; set; }
        public int CastRowsAfter { get; set; } = int.MaxValue;

        public CancellationTokenSource PlacementTimerCts { get; set; }
        public CancellationTokenSource TurnTimerCts { get; set; }

        /// <summary>
        /// A sequence the clients are owed but that has not been opened yet: it opens right
        /// before the next frame of the fight goes out, and never opens at all when no frame
        /// follows. The attitude sequences hang on this, because whether an attitude will
        /// announce anything is only known once its effects have run, and the real server
        /// never sends an empty jto/jwi pair -- not one in 264 captures.
        /// </summary>
        public Func<Task> SequenceToOpen { get; set; }

        /// <summary>The end-of-fight numbers of each person, by character id.</summary>
        private readonly Dictionary<long, FightStatistics> _statistics = new Dictionary<long, FightStatistics>();

        /// <summary>Who already has this fight in his lifetime statistics, whichever way he left it.</summary>
        public HashSet<long> LifetimeRecorded { get; } = new HashSet<long>();

        /// <summary>This person's numbers so far, started at zero the first time they are asked for.</summary>
        public FightStatistics StatisticsOf(long characterId)
        {
            if (!_statistics.TryGetValue(characterId, out var stats))
            {
                stats = new FightStatistics();
                _statistics[characterId] = stats;
            }
            return stats;
        }

        /// <summary>
        /// Where the blows being dealt right now come from. A glyph going off sets it to
        /// Glyph for as long as it resolves; everything else is Direct.
        /// </summary>
        public DamageSource CurrentDamageSource { get; set; } = DamageSource.Direct;

        /// <summary>
        /// The kind of glyph going off right now (its effect: 400 a trap, 401 a glyph...), zero
        /// the rest of the time: a trap's blow sets off "DT" on whoever it hurts.
        /// </summary>
        public int CurrentGlyphType { get; set; }

        /// <summary>
        /// Who dealt the blow whose triggers are firing right now, for as long as they fire;
        /// null the rest of the time. It is what the target mask letter "O" points at: the
        /// push of Remisión, "repele a sus atacantes", goes to whoever hit the bearer in melee,
        /// who is nowhere near the aimed cell of the spell that pushes.
        /// </summary>
        public Fighter TriggeringAttacker { get; set; }

        /// <summary>
        /// The caster of the spell whose "cast this spell" row made the fighter now casting cast,
        /// for as long as that child resolves; null the rest of the time. The Venerable
        /// Durmiente's mount (8120) dies and makes him cast 31358 on himself, "a,P,F8047":
        /// P read from the mount, whose summoner he is.
        /// </summary>
        public Fighter ChainedFrom { get; set; }

        /// <summary>
        /// Set by the fight while it resolves a cast it is about to apply row by row: a child cast
        /// written after a summon waits, as a held outcome, until the newborn is on the board.
        /// Callers that read the outcomes without applying them leave it off and get them inline.
        /// </summary>
        public bool HoldChildrenForBirth { get; set; }

        public FightInstance(long fightId, long mapId, long arenaMapId = 0)
        {
            FightId = fightId;
            RoleplayMapId = mapId;
            ArenaMapId = arenaMapId != 0 ? arenaMapId : mapId;
            MapId = ArenaMapId;
        }

        public void CancelPlacementTimer()
        {
            try
            {
                PlacementTimerCts?.Cancel();
                PlacementTimerCts?.Dispose();
            }
            catch { }
            finally
            {
                PlacementTimerCts = null;
            }
        }

        public void CancelTurnTimer()
        {
            try
            {
                TurnTimerCts?.Cancel();
                TurnTimerCts?.Dispose();
            }
            catch { }
            finally
            {
                TurnTimerCts = null;
            }
        }

        /// <summary>Eight per side: below this there is no room to place two teams.</summary>
        public const int PlacesForBothTeams = 16;

        /// <summary>
        /// The placement cells as they are, when the map already brings them.
        /// </summary>
        /// <remarks>
        /// The koliseo arenas mark them in the client itself, side by side, so there
        /// there is nothing to split: <see cref="GeneratePlacementCells"/> cuts a list of walkable
        /// cells in half because in an ordinary arena there is nothing else.
        /// </remarks>
        public void SetPlacementCells(IEnumerable<int> blue, IEnumerable<int> red)
        {
            BluePlacementCells.Clear();
            RedPlacementCells.Clear();
            BluePlacementCells.AddRange(blue);
            RedPlacementCells.AddRange(red);
        }

        /// <summary>
        /// Both teams' placement cells on these walkable cells: drawn anew with <paramref name="dice"/>,
        /// as every fight is (see <see cref="Maps.PlacementLayout"/>), or the same every time without
        /// it, for whoever has to tell beforehand where a fight will stand (a dream's room).
        /// </summary>
        public void GeneratePlacementCells(List<int> walkableCells, Random dice)
        {
            if (dice != null && walkableCells != null && walkableCells.Count >= PlacesForBothTeams
                && Maps.PlacementLayout.Draw(walkableCells, dice) is { } drawn)
            {
                SetPlacementCells(drawn.Blue, drawn.Red);
                return;
            }
            GeneratePlacementCells(walkableCells);
        }

        public void GeneratePlacementCells(List<int> walkableCells)
        {
            BluePlacementCells.Clear();
            RedPlacementCells.Clear();

            // Fewer than sixteen does not give two teams of eight, and cutting them in half would give
            // one or two slots per side: with a single red cell the five monsters are
            // placed on top of each other, and hitting that cell wounds one and not the rest.
            // The bar was "zero", which is exactly the case that did not happen: on arena 188752387
            // TWO arrived, and two is not zero.
            if (walkableCells == null || walkableCells.Count < PlacesForBothTeams)
            {
                BluePlacementCells.AddRange(new[] { 286, 298, 326, 271, 285, 299, 312, 313 });
                RedPlacementCells.AddRange(new[] { 411, 424, 439, 397, 410, 426, 438, 453 });
                return;
            }

            var defaultBlue = new[] { 286, 298, 326, 271, 285, 299, 312, 313 };
            var defaultRed = new[] { 411, 424, 439, 397, 410, 426, 438, 453 };

            if (defaultBlue.All(c => walkableCells.Contains(c)) && defaultRed.All(c => walkableCells.Contains(c)))
            {
                BluePlacementCells.AddRange(defaultBlue);
                RedPlacementCells.AddRange(defaultRed);
                return;
            }

            var sorted = walkableCells.OrderBy(c => c).ToList();
            var team0Candidates = sorted.Take(sorted.Count / 2).ToList();
            var team1Candidates = sorted.Skip(sorted.Count / 2).ToList();

            BluePlacementCells.AddRange(team0Candidates.Take(8));
            RedPlacementCells.AddRange(team1Candidates.Take(8));
        }

        public void AddPlayer(Fighter player)
        {
            player.TeamId = 0;
            if (BluePlacementCells.Count > 0)
                player.CellId = BluePlacementCells[Azul.Count % BluePlacementCells.Count];
            Azul.Add(player);
            UpdateTurnOrder();
        }

        /// <summary>
        /// Puts a PLAYER on the opposing team. It is what makes a fight a duel.
        /// </summary>
        /// <remarks>
        /// <see cref="AddPlayer"/> forces team zero, because until now the only fight that
        /// existed was one against monsters and all the players went on the same side. In a
        /// challenge there is one person on each side, and the cell comes from the red side for the same reason: two
        /// players on the blue cells would start stuck together.
        /// </remarks>
        public void AddOpponent(Fighter player)
        {
            player.TeamId = 1;
            if (RedPlacementCells.Count > 0)
                player.CellId = RedPlacementCells[Rojo.Count % RedPlacementCells.Count];
            Rojo.Add(player);
            UpdateTurnOrder();
        }

        public void AddMonster(Fighter monster)
        {
            monster.TeamId = 1;
            // Past the flagged cells, a cell of his own the caller found for him stays his;
            // cycling through them again would start two monsters on one cell.
            bool ownCell = Rojo.Count >= RedPlacementCells.Count && monster.CellId > 0
                           && !Rojo.Any(f => f.CellId == monster.CellId);
            if (RedPlacementCells.Count > 0 && !ownCell)
                monster.CellId = RedPlacementCells[Rojo.Count % RedPlacementCells.Count];
            Rojo.Add(monster);
            UpdateTurnOrder();
        }

        /// <summary>
        /// The next free identifier for a summon.
        ///
        /// Fighters that are not players carry a negative number and are handed out one by
        /// one: in the Cra captures the pious are -1 and -2 and the first beacon comes out with -3,
        /// the second with -4, and so on. What is already there is looked at so as not to step on anyone.
        /// </summary>
        public long SiguienteIdDeInvocado()
        {
            long menor = 0;
            foreach (var f in Azul) if (f.Id < menor) menor = f.Id;
            foreach (var f in Rojo) if (f.Id < menor) menor = f.Id;
            return menor - 1;
        }

        /// <summary>
        /// A monster that comes into the fight once it has started -- a wave of the Fin du rêve.
        /// Not a summon: nobody summoned it, it pays like any monster, and it plays its own turn.
        /// </summary>
        public void Join(Fighter fighter)
        {
            fighter.TeamId = 1;
            Rojo.Add(fighter);
            RebuildTurnOrderKeepingCurrent();
        }

        /// <summary>
        /// <see cref="Join"/> on the players' side: a monster that comes in with a wave to fight
        /// beside them, the Refuerzo steamers of «Mas alla de la costa». It plays its own turn
        /// from the order rebuilt here.
        /// </summary>
        public void JoinBeside(Fighter fighter)
        {
            fighter.TeamId = 0;
            Azul.Add(fighter);
            RebuildTurnOrderKeepingCurrent();
        }

        /// <summary>
        /// Puts a summon in the fight, on the summoner's side, and rebuilds the turn
        /// order so that it gets to play.
        /// </summary>
        public void Invocar(Fighter invocado, Fighter dueno)
        {
            invocado.Invocador = dueno.Id;
            invocado.TeamId = dueno.TeamId;
            invocado.DrivenBy = dueno.DrivenBy;
            (dueno.TeamId == 0 ? Azul : Rojo).Add(invocado);

            // The one playing right now keeps playing: the list is rebuilt but whose turn it is
            // is kept, otherwise the turn goes to the next one in the middle of an action.
            RebuildTurnOrderKeepingCurrent();
        }

        /// <summary>
        /// Takes a fighter off the board for good -- an illusion that is gone. Not a death: no
        /// list keeps him, the carousel never had him, and the turn order is rebuilt around
        /// whoever is playing.
        /// </summary>
        public void Quitar(Fighter fighter)
        {
            if (fighter == null) return;
            fighter.CurrentHP = 0;
            Azul.Remove(fighter);
            Rojo.Remove(fighter);
            RebuildTurnOrderKeepingCurrent();
        }

        // A summon can shift the timeline during start-of-turn effects, after the
        // client already confirmed. Move only the matching turn's bookkeeping.
        // During an additional turn the anchor and the acting fighter differ.
        private void RelocateTurn(Fighter anchor)
        {
            lock (_candadoDelTurno)
            {
                long actor = PlayingAdditional?.Fighter.Id ?? anchor.Id;
                var before = (RoundNumber, TurnSlot, actor);
                CurrentTurnIndex = TurnOrder.IndexOf(anchor);
                if (_turnoAtendido == before)
                    _turnoAtendido = (RoundNumber, TurnSlot, actor);
                if (_turnoConfirmandose == before)
                    _turnoConfirmandose = (RoundNumber, TurnSlot, actor);
            }
        }

        public void UpdateTurnOrder()
        {
            TurnOrder = BuildTurnOrder();
        }

        /// <summary>
        /// Rebuilds the turn list keeping whose turn it is right now.
        /// </summary>
        /// <remarks>
        /// What is needed when someone LEAVES the list mid-round. Grouping filters by
        /// IsAlive, so rebuilding it removes him and everyone behind shifts one slot; without
        /// re-pointing CurrentTurnIndex, the turn would go to the next one in the middle of an action.
        ///
        /// It is the same <see cref="Invocar"/> already did for the opposite case, when someone
        /// ENTERS. Taken out here so that the two directions cannot drift apart.
        /// </remarks>
        public void RebuildTurnOrderKeepingCurrent()
        {
            var jugando = OnTheOrder;
            var before = TurnOrder;
            var order = BuildTurnOrder();
            // One who leaves the list in his own turn -- a summon that falls in it -- is still the one playing,
            // behind whoever he had before him, until the turn is passed: without him the index pointed at the
            // next one, who was passed over.
            if (jugando != null && !order.Contains(jugando))
            {
                int behind = before.Take(before.IndexOf(jugando)).Select(f => order.IndexOf(f)).DefaultIfEmpty(-1).Max();
                order.Insert(behind + 1, jugando);
            }
            TurnOrder = order;
            if (jugando != null) RelocateTurn(jugando);
        }

        /// <summary>
        /// A side in playing order: the usual ones by initiative, and behind each one those
        /// they have summoned, the newest first: a summon goes in right behind its summoner.
        ///
        /// The Giant Kralamoure's four tentacles show it. They come out one a turn, Quaternary,
        /// Tertiary, Secondary and Primary, and the Primary's blow gives the Secondary a state its
        /// own asks for, his the Tertiary's, his the Quaternary's and that one the boss's. The
        /// guides have the four strike one after the other in the same turn and the boss open the
        /// next (dofus.jeuxonline.info «Antre du Kralamoure Géant», Dofus pour les noobs): only
        /// with the last one out playing first. Read from there for every summoner, players too.
        ///
        /// The summons that play no turn are left out of the list, but they are still in
        /// the fight: they can be hit and they count for the board.
        /// </summary>
        private static List<List<Fighter>> Agrupar(List<Fighter> bando, Func<Fighter, (int Place, int Initiative)> orderKey)
        {
            var salida = new List<List<Fighter>>();
            var puestos = new HashSet<long>();
            // Behind each one, his summons, and behind each summon its own: a zombie Sylargh's
            // zombie brought back plays after it. Taken for loose, it went to the side's end and
            // came round to its first turn after the player had killed it -- without the turn
            // start that hooks its Zombidule.
            void ConLosSuyos(Fighter dueno, List<Fighter> grupo)
            {
                for (int i = bando.Count - 1; i >= 0; i--)
                {
                    var suyo = bando[i];
                    if (!suyo.IsAlive || !suyo.EsInvocado || suyo.Invocador != dueno.Id || !puestos.Add(suyo.Id)) continue;
                    if (suyo.JuegaTurno) grupo.Add(suyo);
                    ConLosSuyos(suyo, grupo);
                }
            }
            foreach (var quien in bando.Where(f => f.IsAlive && !f.EsInvocado)
                                       .OrderBy(orderKey))
            {
                var grupo = new List<Fighter> { quien };
                puestos.Add(quien.Id);
                ConLosSuyos(quien, grupo);
                salida.Add(grupo);
            }

            // A summon gone over to the other side keeps its turns, on its own: the Flor Maldita in
            // the players' camp heals them at its turn's end.
            // One whose line goes up to somebody of this side who is not a summon is not loose,
            // even with that one fallen: it plays no more, as before.
            var porId = bando.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
            bool conDueno(Fighter f)
            {
                var visto = new HashSet<long>();
                var arriba = f;
                while (arriba.EsInvocado && visto.Add(arriba.Id))
                {
                    if (!porId.TryGetValue(arriba.Invocador, out var dueno)) return false;
                    arriba = dueno;
                }
                return !arriba.EsInvocado;
            }
            foreach (var suelto in bando.Where(f => f.IsAlive && f.EsInvocado && f.JuegaTurno && !puestos.Contains(f.Id) && !conDueno(f))
                                        .OrderByDescending(f => f.Initiative))
            {
                salida.Add(new List<Fighter> { suelto });
            }
            return salida;
        }

        /// <summary>
        /// A fighter goes over to a side for real (3107 where its fight says so: the Flor Maldita):
        /// out of its list into the other's, its team the new one, the order rebuilt keeping whose
        /// turn it is, and the timeline told.
        /// </summary>
        public void SwitchSide(Fighter fighter, int team)
        {
            if (fighter == null || fighter.TeamId == team) return;
            (fighter.TeamId == Azules ? Azul : Rojo).Remove(fighter);
            fighter.TeamId = team;
            (team == Azules ? Azul : Rojo).Add(fighter);
            RebuildTurnOrderKeepingCurrent();
            _timelineChanged = true;
        }

        /// <summary>
        /// Takes the ready flag back. The real server does it for whoever reconnects during the
        /// placement: the capture shows him pressing ready again before the fight starts.
        /// </summary>
        public void ForgetReady(long fighterId)
        {
            var f = Buscar(fighterId);
            if (f != null) f.IsReady = false;
        }

        /// <summary>Someone declares himself ready. Returns whether with that everyone is.</summary>
        /// <remarks>
        /// It only looked at blue, in both halves. In a challenge that meant the fight
        /// started as soon as the CHALLENGER pressed ready, without waiting for the other —his side was
        /// all ready because it was just him— and that the challenged's «ready» was recorded
        /// nowhere. It is what was seen as «one is already fighting and the other is still in placement».
        ///
        /// A monster presses nothing, so for counting only people count; if a
        /// side has none —the usual case against monsters— that side is ready.
        ///
        /// A defended fight -- a tax collector's or a prism's -- waits for its clock all the same:
        /// its alliance is told of the attack and comes through its fights' list, and the lone
        /// attacker pressing ready five seconds in started it before anybody could. Only the
        /// clock running out, <paramref name="clockRanOut"/>, starts it.
        /// </remarks>
        public bool SetFighterReady(long fighterId, bool clockRanOut = false)
        {
            if (!MarkFighterReady(fighterId, clockRanOut)) return false;
            CancelPlacementTimer();
            StartFight();
            return true;
        }

        /// <summary>Record readiness without starting: the server announces every ready before opening the fight.</summary>
        public bool MarkFighterReady(long fighterId, bool clockRanOut = false)
        {
            var f = Buscar(fighterId);
            if (f == null) return false;
            f.IsReady = true;
            return (DefendingAllianceId == 0 || clockRanOut) && Todos.All(p => p.IsMonster || p.EsInvocado || p.IsReady);
        }

        // ═══════════════════════════════════════════════════════════════════
        //  Somebody joins during the placement
        // ═══════════════════════════════════════════════════════════════════
        //
        // Measured in «Combate/meterse en combate de otra persona haciendo click en la espadita»
        // (a player clicks the swords of a fight on the map), «Combate/entrar a combate con listo
        // automatico y entrada automatica siguiendo a lider de grupo» (a party member pulled in
        // behind his leader) and «Busqueda grupo/busqueda automatica de grupo...» (four players
        // into one dungeon fight, the monster side rebuilt at every arrival). What travels is in
        // the server's fight join handler; this is only who fits where.

        /// <summary>When the placement opened: what the kaa of a late joiner counts down from.</summary>
        public DateTime PlacementOpenedUtc { get; } = DateTime.UtcNow;

        /// <summary>
        /// What is left of a placement of <paramref name="totalDeciseconds"/>, in tenths, never
        /// below zero. Measured: the follower's kaa said 442 at 0.7 s into a 450 placement, the
        /// fourth player of the dungeon fight 403 at 4.6 s.
        /// </summary>
        public int PlacementDecisecondsLeft(int totalDeciseconds, DateTime nowUtc)
        {
            long gone = (long)(nowUtc - PlacementOpenedUtc).TotalMilliseconds / 100;
            return (int)Math.Max(0, totalDeciseconds - gone);
        }

        /// <summary>Why somebody cannot come into this fight.</summary>
        // ─── Options: who may come in, and who may watch ──────────────────────────────

        /// <summary>No spectators: jzx with no option, kau { f4: 1 } with no f3.</summary>
        public const int OptionSecret = 0;

        /// <summary>Only the side's party: kau { f3: 1 }, on by itself when a party opens it.</summary>
        public const int OptionPartyOnly = 1;

        /// <summary>Nobody else: jzx { f1: 2 }, with lqn 95.</summary>
        public const int OptionClosed = 2;

        /// <summary>Asking for help: jzx { f1: 3 }.</summary>
        public const int OptionHelp = 3;

        private readonly bool[,] _options = new bool[2, 4];

        /// <summary>Whether a side has an option on.</summary>
        public bool OptionOn(int team, int option)
        {
            if (team is < 0 or > 1 || option is < 0 or > 3) return false;
            lock (_options) return _options[team, option];
        }

        /// <summary>Turns a side's option on or off.</summary>
        public void SetOption(int team, int option, bool on)
        {
            if (team is < 0 or > 1 || option is < 0 or > 3) return;
            lock (_options) _options[team, option] = on;
        }

        public enum JoinRefusal
        {
            None,

            /// <summary>The side is closed: nobody else comes in.</summary>
            Closed,

            /// <summary>The placement is over: the swords are gone from the map (hpr).</summary>
            NotInPlacement,

            /// <summary>The team asked for is not one of the two.</summary>
            NoSuchTeam,

            /// <summary>A person does not join the monsters' side.</summary>
            MonsterTeam,

            /// <summary>No room: as many people as a team takes, or no free placement cell.</summary>
            TeamFull,
        }

        /// <summary>The people of a side, summons and monsters left out.</summary>
        public int PeopleIn(int team) => Bando(team).Count(f => !f.IsMonster && !f.EsInvocado);

        /// <summary>Combat places taken by players and their equipped companions.</summary>
        public int CombatSlotsIn(int team) => Bando(team).Count(f => !f.EsInvocado && (!f.IsMonster || f.IsCompanion));

        /// <summary>
        /// Whether one more person fits in <paramref name="team"/>. The cap is the caller's: it is
        /// not a property of the fight but of the game (eight, see FightJoin).
        /// </summary>
        public JoinRefusal CanJoin(int team, int maxPeoplePerTeam)
        {
            if (State != FightState.Placement) return JoinRefusal.NotInPlacement;
            if (team != Azules && team != Rojos) return JoinRefusal.NoSuchTeam;
            // A companion does not make a side the monsters': its master's friends join him. Nor does
            // a monster fighting beside the players (Joris against Zuhul): a side with people is theirs.
            if (DefendingAllianceId == 0 && PeopleIn(team) == 0
                && Bando(team).Exists(f => f.IsMonster && !f.EsInvocado && !f.IsCompanion))
                return JoinRefusal.MonsterTeam;
            if (OptionOn(team, OptionClosed)) return JoinRefusal.Closed;
            if (CombatSlotsIn(team) >= maxPeoplePerTeam) return JoinRefusal.TeamFull;
            if (FreePlacementCell(team) < 0) return JoinRefusal.TeamFull;
            return JoinRefusal.None;
        }

        /// <summary>
        /// The first placement cell of that side nobody stands on, or -1.
        /// </summary>
        /// <remarks>
        /// In the order of the kba, which is the order the real server fills: the joiner of the
        /// sword capture landed on 216, the first red cell, next to the leader on 260, the second.
        /// <see cref="AddPlayer"/> picks by index instead, which is right only while nobody has
        /// moved.
        /// </remarks>
        public int FreePlacementCell(int team)
        {
            foreach (int cell in CasillasDe(team))
            {
                if (!Todos.Any(f => f.IsAlive && f.CellId == cell)) return cell;
            }
            return -1;
        }

        /// <summary>
        /// Puts a person who joins into <paramref name="team"/>, on its first free cell. False,
        /// and nothing changed, when <see cref="CanJoin"/> says no.
        /// </summary>
        public bool JoinTeam(Fighter person, int team, int maxPeoplePerTeam)
        {
            if (person == null || CanJoin(team, maxPeoplePerTeam) != JoinRefusal.None) return false;

            person.TeamId = team;
            person.CellId = FreePlacementCell(team);
            Bando(team).Add(person);
            UpdateTurnOrder();
            return true;
        }

        /// <summary>
        /// Removes a participant during placement, or ends the fight if their side cannot continue.
        /// </summary>
        public bool LeavePlacement(long fighterId)
        {
            if (State != FightState.Placement) return false;
            var who = Buscar(fighterId);
            if (who == null || who.IsMonster) return false;

            // His companion and the heroes he plays go with him: nobody would play them.
            bool GoesWithHim(Fighter f) => f != who && f.DrivenBy == fighterId
                                           && (f.IsCompanion || f.IsPlayedAlly && f.IsCharacter);

            var side = Bando(EquipoDe(fighterId));
            if (!side.Any(f => f != who && f.IsAlive && !f.EsInvocado && !GoesWithHim(f)))
            {
                // Keep the forfeiting side on the roster for settlement and both clients' result rows.
                foreach (var fighter in side) fighter.CurrentHP = 0;
                CheckFightEnd();
                return true;
            }

            Azul.Remove(who);
            Rojo.Remove(who);
            ForgetPreparation(fighterId);
            DeDondeVenian.Remove(fighterId);
            foreach (var companion in Todos.Where(GoesWithHim).ToList())
            {
                Azul.Remove(companion);
                Rojo.Remove(companion);
                ForgetPreparation(companion.Id);
                DeDondeVenian.Remove(companion.Id);
                CompanionsGone.Add(companion.Id);
            }
            UpdateTurnOrder();
            return true;
        }

        /// <summary>The companions taken off with their master as he left the placement, to tell the clients.</summary>
        public List<long> CompanionsGone { get; } = new List<long>();

        /// <summary>
        /// The monster side rebuilt from scratch: every monster that is not a summon goes, and
        /// <paramref name="count"/> new ones come, built by <paramref name="build"/> from their
        /// position in the group, their id and their cell.
        /// </summary>
        /// <remarks>
        /// What the dungeon capture shows at every arrival, even when the number does not change:
        /// with two players the -1..-4 are taken off (jzw) and -5..-8 put on (kae), with three
        /// -5..-8 give way to -9..-12, with four -9..-12 to -13..-16. So the new ids carry on
        /// below the old ones -- which is why they are drawn before anything is removed -- and
        /// the cells are the red ones in order, the same four (487, 444, 485, 486) every time.
        /// </remarks>
        public (List<Fighter> Removed, List<Fighter> Added) ReplaceMonsters(
            int count, Func<int, long, int, Fighter> build)
        {
            var added = new List<Fighter>();
            if (State != FightState.Placement || build == null) return (new List<Fighter>(), added);

            var removed = Rojo.Where(f => f.IsMonster && !f.EsInvocado).ToList();
            long firstId = SiguienteIdDeInvocado();
            foreach (var gone in removed) Rojo.Remove(gone);

            for (int i = 0; i < count; i++)
            {
                int cell = RedPlacementCells.Count > 0
                    ? RedPlacementCells[i % RedPlacementCells.Count]
                    : 0;
                var monster = build(i, firstId - i, cell);
                if (monster == null) continue;
                monster.Id = firstId - i;
                monster.TeamId = Rojos;
                monster.CellId = cell;
                Rojo.Add(monster);
                added.Add(monster);
            }

            UpdateTurnOrder();
            return (removed, added);
        }

        /// <summary>Repositions during the placement phase, each one on his side's cells.</summary>
        public void ChangePlacementCell(long fighterId, int newCellId)
        {
            if (State != FightState.Placement) return;

            int suyo = EquipoDe(fighterId);
            if (suyo < 0) return;

            var f = Buscar(fighterId);
            if (f != null && CasillasDe(suyo).Contains(newCellId))
            {
                // Nobody on top of anybody. With one person per side this could not happen; with
                // a party on one side it can, and two fighters on one cell is one target for two.
                if (Todos.Any(o => o != f && o.IsAlive && o.CellId == newCellId)) return;
                f.CellId = newCellId;
            }
        }

        /// <summary>What is laid on the ground of this arena: glyphs, traps and runes.</summary>
        /// <remarks>
        /// It lives in the fight and not in a global registry on purpose: two fights at once in the
        /// same instance arena would have different glyphs, and a per-map registry would
        /// mix them.
        /// </remarks>
        public List<Glifo> Glifos { get; } = new List<Glifo>();

        /// <summary>
        /// The cells taken off this fight's board ("Desactiva la casilla objetivo", 4076) until a
        /// 4075 gives them back: nobody walks onto them, nothing is put or sent there.
        /// </summary>
        public HashSet<int> DisabledCells { get; } = new HashSet<int>();

        /// <summary>
        /// The cells this fight added to its board ("FightEnableCell", 4075, on a cell the board's
        /// ground lacks) until a 4076 takes them off again: walked on, stood on and put on as ground.
        /// The Titan Zuhul's Turquoise prison is so: a 3x3 square at the top left of «Zuhul's
        /// Terrace» that the client's map has mov=0, opened for the two he shuts in it.
        /// </summary>
        public HashSet<int> EnabledCells { get; } = new HashSet<int>();

        /// <summary>
        /// Who a bomb wall has already caught during the turn in progress.
        /// </summary>
        /// <remarks>
        /// The wall only catches a DISPLACED fighter once a turn, and this is the list that
        /// remembers it. From the class sheet: "Si esta entidad ya ha sufrido los efectos del muro
        /// durante su turno y vuelven a mandarla a el, su desplazamiento no se detendra ni sufrira
        /// los danos. No obstante, caminar en el muro no se ve afectado por este limite."
        ///
        /// MEASURED, and it is what tells the two apart. Of the eight displacements in the
        /// captures that land on a wall cell, five are on fighters that are not the Rogue bombs;
        /// four of those five set the wall off, and the one that does not -- frame 8281, -1 pulled
        /// from 231 to 216 -- is the only one whose fighter had ALREADY been caught in that same
        /// turn, at frame 8250. Nothing else separates it from the other four.
        ///
        /// Cleared at every turn start, whoever the turn belongs to.
        /// </remarks>
        public HashSet<long> WallHitThisTurn { get; } = new HashSet<long>();

        /// <summary>
        /// An effect of the cast in progress asked for the caster's turn to end (1031, "Hace
        /// pasar de turno"). Raised by the effect loop, consumed by the cast once its sequence
        /// has closed.
        /// </summary>
        public bool EndTurnRequested { get; set; }

        /// <summary>
        /// The team an effect ended the fight for (3402), or -1: raised by the effect loop,
        /// consumed once the action that set it off is over (FightHandler.EffectEndedTheFightAsync).
        /// </summary>
        public int WonByEffect { get; set; } = -1;

        /// <summary>
        /// The monsters fighting on the players' side must all live: one of them falling loses the
        /// fight. The tourists of «Six pieds sous terre» (content/fights/npc_fights.json).
        /// </summary>
        public bool AlliesMustLive { get; set; }

        /// <summary>The template of the required ally, and the round when its turn ends the fight.</summary>
        public int ProtectedAlly { get; set; }
        public int SurviveUntilRound { get; set; }

        public bool IsProtectedAlly(Fighter fighter)
            => ProtectedAlly != 0 && fighter is { TeamId: Azules, IsMonster: true, EsInvocado: false }
                && fighter.MonsterId == ProtectedAlly;

        public bool ProtectedAllyReachedSurvivalTurn()
            => SurviveUntilRound > 0 && RoundNumber >= SurviveUntilRound
                && CurrentFighter is { IsAlive: true } current && IsProtectedAlly(current)
                && SigueVivo(Azules);

        /// <summary>
        /// Monster templates whose falling to half their life ends the fight in the players' favour
        /// (content/monsters/half_life_ends.json): Rathrosk's trial in «En las fauces del dragón».
        /// </summary>
        public HashSet<int> EndsAtHalfLife { get; } = new HashSet<int>();

        /// <summary>
        /// Losing costs nothing -- no energy, no life missing, no way back to the save point -- and
        /// leaves the players on the map they fought from: an NPC fight's «defeatFree».
        /// </summary>
        public bool DefeatFree { get; set; }

        /// <summary>A quest's fight the character plays as somebody else, not with his own spells and equipment.</summary>
        public bool Tactical { get; set; }

        /// <summary>
        /// A wave of monsters still to come in a fight whose waves come by the clock: it arrives
        /// <see cref="Turns"/> rounds after the one before it, or at once when the board is cleared.
        /// With it, the monsters that come in on the players' side (<see cref="Allies"/>).
        /// </summary>
        public sealed record TimedWave(int Turns, IReadOnlyList<(int Monster, int Grade)> Monsters)
        {
            /// <summary>
            /// Monsters that come in with the wave on the players' side, played by the AI against
            /// the other side: the two Refuerzo steamers of «Mas alla de la costa», at wave 3.
            /// </summary>
            public IReadOnlyList<(int Monster, int Grade)> Allies { get; init; } = Array.Empty<(int, int)>();
        }

        /// <summary>
        /// The waves still to come, in order: Dark Vlad's chafers in «Ver a Dark Vlad y morir... o
        /// no» (Dofus pour les noobs: «Vague 2 : 1 x Archer décati + 1 x Chafer décati (dans 3
        /// tours)»). Empty for every other fight.
        /// </summary>
        public List<TimedWave> TimedWaves { get; } = new List<TimedWave>();

        /// <summary>
        /// The rules a quest's fight adds to the data, none for every other fight: the spells the
        /// player is lent, the monsters' own passives and states, and the state that wins it.
        /// </summary>
        /// <param name="Grants">Spells on the player's bar for the fight: the Yokai Nana of «En la
        /// encrucijada de los mundos» (16932), «un sort temporaire».</param>
        /// <param name="Passives">A monster's attitude, cast at the start like its own: Master
        /// Kuatinbe's Pandasiman (17066), «lancé dès le début du combat».</param>
        /// <param name="States">A monster's state from the start, for good: the library's yokais
        /// are invulnerable (56).</param>
        /// <param name="WinState">The state every enemy must hold at once for the fight to be won,
        /// or zero: the five yokais Somnolent (1923) «durant le même tour».</param>
        public sealed record QuestRules(IReadOnlyList<int> Grants,
                                        IReadOnlyList<(int Monster, int Spell)> Passives,
                                        IReadOnlyList<(int Monster, int State)> States,
                                        int WinState)
        {
            /// <summary>No rules at all.</summary>
            public static readonly QuestRules None = new(Array.Empty<int>(), Array.Empty<(int, int)>(), Array.Empty<(int, int)>(), 0);

            /// <summary>
            /// The ally that dies in the player's place («sacrifice»: { ally, message }): the blow
            /// that would kill him kills that ally instead and the fight is won. The bodyguard of
            /// «La bande des Toxines», «le garde du corps vous sauvera en se sacrifiant lui-même au
            /// dernier moment» (Dofus pour les noobs). Zero for none.
            /// </summary>
            public int SacrificeAlly { get; init; }

            /// <summary>The info message the sacrifice ends the fight with (855), or zero.</summary>
            public int SacrificeMessage { get; init; }
            /// <summary>The follower item the sacrificed ally was, taken when he dies (zero for none).</summary>
            public int SacrificeTakes { get; init; }

            /// <summary>The info message a win without the sacrifice ends with («winMessage»), or zero.</summary>
            public int WinMessage { get; init; }

            /// <summary>
            /// The allies no blow of their own side hurts («allyProof»): the same bodyguard,
            /// «immunisé contre les dommages subis par un allié».
            /// </summary>
            public IReadOnlyList<int> AllyProof { get; init; } = Array.Empty<int>();

            /// <summary>
            /// An item held into the fight that makes the player immune to some spells («antidotes»:
            /// [{ item, spells }]): Otomai's toxin immunity potion (19507) against Toxina's poison.
            /// </summary>
            public IReadOnlyList<(int Item, IReadOnlyList<int> Spells)> Antidotes { get; init; }
                = Array.Empty<(int, IReadOnlyList<int>)>();

            /// <summary>
            /// The monster whose fall wins the fight at once («winOnFall»), or zero: Djo Lyndien of
            /// «Pour quelques kamas de plus», «tuer Joe Lyndien suffit pour terminer le combat».
            /// </summary>
            public int WinOnFall { get; init; }

            public UniformStateWin? UniformWin { get; init; }

            /// <summary>
            /// The monsters whose being the last ones standing ends the fight for the players
            /// («endsWhenOnly»): Tiama's sisters fall until Utu alone is left, and the fight is
            /// over then (Dofus pour les noobs, «La Bellaphone endormie»).
            /// </summary>
            public IReadOnlyList<int> EndsWhenOnly { get; init; } = Array.Empty<int>();

            /// <summary>Whether there is nothing to apply.</summary>
            public bool IsEmpty => Grants.Count == 0 && Passives.Count == 0 && States.Count == 0 && WinState == 0
                                   && SacrificeAlly == 0 && WinMessage == 0 && AllyProof.Count == 0 && Antidotes.Count == 0
                                   && WinOnFall == 0 && UniformWin == null && EndsWhenOnly.Count == 0;
        }

        /// <summary>The monster whose fall wins the fight, the others still standing (<see cref="QuestRules.WinOnFall"/>), or zero.</summary>
        public int WinOnFall { get; set; }

        /// <summary>Whether this monster's fall wins the fight: one of the group itself, not a summon of his kind.</summary>
        public bool WinsByTheFallOf(Fighter? fallen)
            => WinOnFall != 0 && fallen is { IsMonster: true, EsInvocado: false } && fallen.MonsterId == WinOnFall && fallen.TeamId == Rojos;

        /// <summary>The ally that dies in the player's place (<see cref="QuestRules.SacrificeAlly"/>), or zero.</summary>
        public int SacrificeAlly { get; set; }

        /// <summary>The message <see cref="SacrificeAlly"/>'s sacrifice ends the fight with, or zero.</summary>
        public int SacrificeMessage { get; set; }
        /// <summary>The follower item <see cref="SacrificeAlly"/> was, taken once he has died in the player's place.</summary>
        public int SacrificeTakes { get; set; }

        /// <summary>The message a win ends with when nobody was sacrificed, or zero.</summary>
        public int WinMessage { get; set; }

        /// <summary>Whether <see cref="SacrificeAlly"/> has died in the player's place.</summary>
        public bool Sacrificed { get; set; }

        /// <summary>The state every enemy must hold at once to win (<see cref="QuestRules.WinState"/>), or zero.</summary>
        public int WinState { get; set; }

        /// <summary>Fighters matching a template must share one of the named states to win.</summary>
        public sealed record UniformStateWin(IReadOnlyList<int> Monsters, IReadOnlyList<int> States,
                                             int MinimumFighters);

        public UniformStateWin? UniformWin { get; set; }

        public bool MatchingFightersShareAWinState()
        {
            if (UniformWin is not { } rule) return false;
            var fighters = Azul.Concat(Rojo).Where(f => f.IsAlive && rule.Monsters.Contains(f.MonsterId)).ToArray();
            return fighters.Length >= rule.MinimumFighters
                   && rule.States.Any(state => fighters.All(f => f.Buffs.TieneEstado(state)));
        }

        /// <summary>
        /// Whether the enemies have lost by <see cref="WinState"/>: every living one, summons apart,
        /// holds it at the same moment. False with no such state or nobody left.
        /// </summary>
        public bool EnemiesAllHoldTheWinState()
        {
            if (FoeAtHalfLife()) return true;
            if (OnlyTheLastOnesStand()) return true;
            if (WinState == 0) return false;
            var standing = Rojo.Where(f => f.IsAlive && !f.EsInvocado).ToList();
            return standing.Count > 0 && standing.All(f => f.Buffs.TieneEstado(WinState));
        }

        /// <summary>The monsters whose being the last ones standing ends the fight (<see cref="QuestRules.EndsWhenOnly"/>).</summary>
        public HashSet<int> EndsWhenOnly { get; } = new HashSet<int>();

        /// <summary>Guards the single native ending of Tiama's sisters memory.</summary>
        public bool SourceSistersEndingStarted { get; set; }
        public bool ErdnasylEndingStarted { get; set; }

        /// <summary>
        /// Whether every enemy still standing, summons apart, is one of <see cref="EndsWhenOnly"/>:
        /// the others have all fallen. False with no such monsters or nobody left.
        /// </summary>
        public bool OnlyTheLastOnesStand()
        {
            if (EndsWhenOnly.Count == 0) return false;
            var standing = Rojo.Where(f => f.IsAlive && !f.EsInvocado).ToList();
            return standing.Count > 0 && standing.All(f => f.IsMonster && EndsWhenOnly.Contains(f.MonsterId));
        }

        /// <summary>
        /// Whether a monster of <see cref="EndsAtHalfLife"/> stands at half its life or less, which
        /// wins the fight for the players without a kill.
        /// </summary>
        public bool FoeAtHalfLife() =>
            EndsAtHalfLife.Count > 0
            && Rojo.Exists(f => f.IsMonster && f.IsAlive && EndsAtHalfLife.Contains(f.MonsterId)
                                && f.MaxHP > 0 && f.CurrentHP * 2 <= f.MaxHP);

        /// <summary>The wave last brought in: zero for the monsters the fight started with.</summary>
        public int WaveNumber { get; set; }

        /// <summary>The round at whose start the next of <see cref="TimedWaves"/> comes in.</summary>
        public int NextWaveRound { get; set; }

        /// <summary>
        /// The state every monster of a later wave comes in with, until the end of its first turn;
        /// zero for none. A dimension dungeon's (Managers.DimensionDungeons): Dofus pour les noobs
        /// has each newcomer invulnerable until its first turn is over.
        /// </summary>
        public int WaveArrivalState { get; set; }

        /// <summary>
        /// How much of its life a monster of a later wave comes in with, in percent: a dimension
        /// dungeon's come with a quarter less from the second wave on.
        /// </summary>
        public int WaveLifePercent { get; set; } = 100;

        /// <summary>
        /// The newcomers still under <see cref="WaveArrivalState"/>, by fighter: the number of the
        /// row that holds it, taken away when that fighter's first turn ends.
        /// </summary>
        public Dictionary<long, int> ArrivalShields { get; } = new Dictionary<long, int>();

        /// <summary>
        /// Where winning leaves the players, when not the map they fought from: the trap room of
        /// «¡Cuidado con la bestia!», whose false floor has given way once the creature is down
        /// (content/fights/npc_fights.json, «winMap»). Zero for every other fight.
        /// </summary>
        public long WinMapId { get; set; }

        /// <summary>The cell <see cref="WinMapId"/> is reached on.</summary>
        public int WinCellId { get; set; }

        /// <summary>
        /// Where LOSING leaves the players, when a quest scripts the defeat instead of sending them
        /// to their save point: overpowered and thrown into a cell («loseMap»). Zero for every other fight.
        /// </summary>
        public long LoseMapId { get; set; }

        /// <summary>The cell <see cref="LoseMapId"/> is reached on.</summary>
        public int LoseCellId { get; set; }

        /// <summary>
        /// A mark the win leaves on each winner, among the elements it has used, for a reply's
        /// «afterElement»: the moguis guarding a heap of filings, once beaten, let it be taken
        /// (content/fights/npc_fights.json, «marks»). Zero for every other fight.
        /// </summary>
        public int WinMarks { get; set; }

        /// <summary>
        /// A mark a lost fight leaves on the character (npc_fights.json «loseMarks»): the nightmare
        /// hunter of «Partida de caza», beaten at a search place, goes back to Astrub to be fetched.
        /// Zero for every other fight.
        /// </summary>
        public int LoseMarks { get; set; }

        /// <summary>Items each winner is given, one of each (groups.json and npc_fights.json «winItems»).</summary>
        public IReadOnlyList<int> WinItems { get; set; } = Array.Empty<int>();

        /// <summary>
        /// How deep the triggers set off by other triggers go right now. A hit fires "D", "D"
        /// casts a spell that hits, and that hit fires "D" again: past a few levels it is a loop
        /// in the data, not a mechanic, and it stops there.
        /// </summary>
        public int TriggerDepth { get; set; }

        /// <summary>
        /// The hooked spells going off right now, by spell and the trigger they answer, and how
        /// many of them: while one is resolving, what it sets off does not set off another of
        /// the same spell for the same trigger. The Cerdo serrano's Flecha Dolorosa leaves «6 a
        /// 10 de daños de aire» on whoever suffers air damage; that blow is air damage too, and
        /// four of them on one character, one from each serrano, answered each other down to the
        /// depth limit -- 134 blows in one cast. Another trigger of the same spell still answers:
        /// the Osavora season's counter, hooked on the blows, reaches its last state, and the
        /// hook on that state coming into force casts the season's reaction. And so does the same
        /// spell on another bearer: each zombie Sylargh's Zombidule kills explodes in its turn.
        /// </summary>
        public Dictionary<(int Spell, string Trigger, long Bearer), int> HooksResolving { get; } = new();

        /// <summary>
        /// How many times each armed "cast a spell" row with a cap of its own has gone off, and in
        /// which turn (round and slot): its value caps it per turn. See FightHandler.WithinTheTurnCap.
        /// </summary>
        public Dictionary<(long Bearer, int Spell, int Grade, int Row), ((int Round, int Slot) Turn, int Times)> CappedHookGoOffs { get; } = new();

        /// <summary>
        /// The telefrags of the spell being resolved: who swapped cells with whom through a
        /// teleport, both ways. The client's own sheet on the Xelor says it -- "se generan cuando
        /// dos entidades intercambian posiciones debido a los efectos de teletransportación de un
        /// hechizo" -- and the masks' T names them for the rows that follow in the same spell.
        /// </summary>
        public Dictionary<long, long> Telefrags { get; set; } = new Dictionary<long, long>();

        /// <summary>
        /// The pairs a teleport swapped in the whole cast being resolved, its sub-casts' included,
        /// the lower id first. Each sub-cast has its own <see cref="Telefrags"/>, and Arenas del
        /// Tiempo's bounce swapped back at once the two its blow had just swapped.
        /// </summary>
        public HashSet<(long, long)> SwapsOfTheCast { get; set; } = new HashSet<(long, long)>();

        /// <summary>
        /// Whom each spell and grade that passes itself on has reached in the cast under way, so that
        /// one link of the chain is spent per fighter and no more.
        /// </summary>
        public HashSet<(int Spell, int Grade, long Fighter)> ReachedByTheChain { get; set; } = new HashSet<(int, int, long)>();

        /// <summary>
        /// The dead, in the order they fell: "Invoca al último aliado muerto" (780, 1034) brings
        /// back the last of the caster's side.
        /// </summary>
        public List<Fighter> Muertos { get; } = new List<Fighter>();

        /// <summary>The "EC" counts that have come true, per fighter, so each goes off once until it is false again.</summary>
        public HashSet<(long, string)> RecuentosCumplidos { get; } = new HashSet<(long, string)>();

        /// <summary>
        /// The damage of the blow that set the triggers off, while they go off: "% de los daños
        /// iniciales sufridos" (1123-1128) and "Cura #1% de los daños sufridos" read it.
        /// </summary>
        public int DanoDelDisparo { get; set; }

        /// <summary>
        /// The same blow before an invulnerability took it all: what "% de los daños iniciales
        /// sufridos" (1123-1128) reads. Null, and <see cref="DanoDelDisparo"/> stands, unless a shield ate it.
        /// </summary>
        public int? DanoInicialDelDisparo { get; set; }

        /// <summary>
        /// The life that blow really took, past the life left and any threshold: what "Cura #1% de
        /// los daños sufridos" (2020) heals a share of. Null outside a blow, and the damage stands.
        /// </summary>
        public int? VidaQuitadaPorElDisparo { get; set; }

        /// <summary>
        /// What «Castigo» (788) has already given each fighter in a round, by (fighter, round):
        /// the blows he takes add to it until the effect's cap for the round.
        /// </summary>
        public Dictionary<(long, int), int> PunishmentGained => _punishmentGained ??= new Dictionary<(long, int), int>();
        private Dictionary<(long, int), int> _punishmentGained;

        /// <summary>
        /// The element of that same blow: a share of it returned (1223, 1123) goes out in it --
        /// the Xelor's cómplice returns a 92 of air as a 69 of air, "jwe 1225".
        /// </summary>
        public int ElementoDelDisparo { get; set; }

        /// <summary>
        /// Who began the resolution going on right now -- the caster of the cast, or the owner of
        /// the hook that a trigger set off -- whatever sub-casts it runs through. A share of a
        /// blow returned is his: Masacre's 30% goes out in the Yopuka's name although the enemy
        /// who carries it casts the spell that returns it.
        /// </summary>
        public Fighter RootCaster { get; set; }

        /// <summary>
        /// While above zero, a cast's triggered rows are not armed on anybody: an attitude fires
        /// its own rows itself, and a player's passives keep the hooks their captures measured.
        /// </summary>
        public int SinArmar { get; set; }

        /// <summary>
        /// The fighters a teleport of the spell being resolved could not land -- the mirror cell
        /// off the board or not walkable. The masks' W names them: Conde Kontatrás's clock kills a
        /// whole side when his mirror cell does not exist, as the guide says.
        /// </summary>
        public HashSet<long> TeleportsFallidos { get; set; } = new HashSet<long>();

        /// <summary>
        /// The fighters a "kill the target" row (141) of the cast being resolved has struck down.
        /// The rows of a cast are all resolved before any of them is applied, so whoever such a
        /// row kills still counts as alive for the rows after it: Salto Astral kills the fire it
        /// is aimed at and then teleports the shadow onto its cell, which looked taken, and the
        /// doomed fire still answered the jump's later rows as if it were there.
        /// </summary>
        public HashSet<long> StruckDownThisCast { get; set; } = new HashSet<long>();

        /// <summary>
        /// The creatures a monster spell's own summon rows brought out, while its later rows are
        /// resolved (FightHandler.LanzarPorOrdenAsync): who cast it, which spell and grade, and
        /// the newborns' ids. Null outside such a cast.
        /// </summary>
        public sealed record CastNewborns(long Caster, int Spell, int Grade, HashSet<long> Ids);

        /// <summary>See <see cref="CastNewborns"/>.</summary>
        public CastNewborns BornOfTheCast { get; set; }

        /// <summary>
        /// The newborns of <see cref="BornOfTheCast"/> while the engine resolves that very cast's
        /// own rows (depth 0), and null under its sub-casts: an immediate row of the spell that
        /// summoned them picks among the fighters that were there as it went off, not them. The
        /// Black Wo Wabbit's «Aspiwation» summons a Cawotte and then strikes down "a,P,F3458" on
        /// the whole board, the previous Cawotte: it struck down the new one too.
        /// </summary>
        public IReadOnlySet<long> NewbornsOutOfReach { get; set; }

        /// <summary>
        /// The states a fighter held just before the rows that expire at the start of ITS turn were
        /// swept, for as long as the glyphs under it are fired (null otherwise). A glyph's state
        /// conditions (E, e) read them as held: Karnhell's «Tu m'attraperas pas !» climbs her from
        /// Chasseur chassé I to V by "state I -> II" rows that last ONE round, so the glyph has to
        /// see the I that falls at this very turn start, or she is back at I every turn and the
        /// guide's «la monter en état V» is out of reach. The hooks of the same turn start read the
        /// states that fell there the same way (FightHandler.TurnStartHooksAsync): Tiama's cycle of
        /// one-turn states (7312-7315) moves on through them.
        /// </summary>
        public (long Id, HashSet<int> States)? StatesBeforeTheSweep { get; set; }

        /// <summary>
        /// Whether the cast being resolved went through a portal: what the masks' R and r ask,
        /// set for as long as a spell cast at a portal is resolved at the other end.
        /// </summary>
        public bool CastThroughPortal { get; set; }

        /// <summary>
        /// The monster whose behaviour is going on through a hook it re-arms every turn, for as
        /// long as that hook's cast is resolved (zero: none): what that cast leaves waiting is the
        /// behaviour's when it comes (Buff.DeConducta), as from a hook for good. Zuhul V's 33184
        /// arms 33185 at each of his turn starts, for that turn; at its end 33185 casts 33186,
        /// whose wait is the Ruptura Ébano (33147 then 33148, whose «EK» rows on the Vestigios
        /// end it).
        /// </summary>
        public long BehaviourWaitsOf { get; set; }

        /// <summary>
        /// The bonus, in percent, of the damage and the healing of the cast being resolved when it
        /// went through portals (PortalNetwork.BonusPercent); zero the rest of the time.
        /// </summary>
        public int PortalBonusPercent { get; set; }

        /// <summary>
        /// The cell of the portal a cast came out of, while a cast that went through portals is
        /// resolved; -1 the rest of the time. The spell leaves from there: a pull through the
        /// portals draws its target towards that portal, not towards the Selatrop.
        /// </summary>
        public int ProjectedFrom { get; set; } = -1;

        /// <summary>Whose cast it is that came out at <see cref="ProjectedFrom"/>, and the cell it landed on; 0 and -1 outside one.</summary>
        public long ProjectedBy { get; private set; }
        public int ProjectedOnto { get; private set; } = -1;

        /// <summary>A cast goes through the portals: whose it is, the chain it crosses and where it lands.</summary>
        public void Project(long caster, IReadOnlyList<Portal> chain, int landing)
        {
            CastThroughPortal = true;
            PortalBonusPercent = PortalNetwork.BonusPercent(chain);
            ProjectedFrom = chain[chain.Count - 1].Cell;
            ProjectedBy = caster;
            ProjectedOnto = landing;
        }

        /// <summary>The cast that went through the portals is over, or this one goes through none.</summary>
        public void EndProjection()
        {
            CastThroughPortal = false;
            PortalBonusPercent = 0;
            ProjectedFrom = -1;
            ProjectedBy = 0;
            ProjectedOnto = -1;
        }

        /// <summary>
        /// The cell an area aimed at <paramref name="aimed"/> is turned from: where its caster
        /// stands, or the way out of the portals for the cast that came through them.
        /// </summary>
        /// <remarks>
        /// The client turns a projected zone by the way from the caster to the portal aimed at
        /// (flj.bgic, 3.6.10.11), which is the way from the way out to where it lands, the two
        /// being one vector; and a line from the caster starts at the way out
        /// (SpellZoneShapeLineFromCasterBehavior.blif). Turned from the caster's own cell to the
        /// landing one, Rayon de Wakfu's line ran any other way and missed who stood behind.
        /// </remarks>
        public int AreaOrigin(Fighter caster, int aimed)
            => ProjectedFrom >= 0 && aimed >= 0 && aimed == ProjectedOnto && caster.Id == ProjectedBy
                ? ProjectedFrom : caster.CellId;

        /// <summary>
        /// Where every fighter stood as a cast landed, before its blows: who caster, which spell,
        /// and each one's cell by id. Null outside a cast. See <see cref="CellsAtCast"/>.
        /// </summary>
        public CastSnapshot CastLanded { get; set; }

        /// <summary>
        /// The states everybody carried as the cast being resolved in parts (some rows ahead of the
        /// blows, the blows, the rest) landed. Null outside one. See <see cref="StateSnapshot"/>.
        /// </summary>
        public StateSnapshot StatesAtCast { get; set; }

        /// <summary>
        /// Whose cast of which spell grade, on which trigger, and each fighter's states by id as it
        /// landed: the game picks whom every row of a cast reaches before any of them has run.
        /// </summary>
        public sealed record StateSnapshot(long Caster, int Spell, int Grade, string Trigger,
                                           IReadOnlyDictionary<long, HashSet<int>> States);

        /// <summary>
        /// Where every fighter stood as a cast landed, kept for its rows after the blows: a blow
        /// can set off a hook that moves the one it hit, and the rest of the spell still reaches
        /// him there.
        /// </summary>
        /// <remarks>
        /// "hechizos trascendencia y resonancia", frames 176-193: Shock lands on -1 at 425, the blow
        /// sets off Resonancia, whose Teleportal takes him out at 526, and Shock's pull still moves
        /// him, from 526 to 513 -- the one cell from 425 towards Shock's centre on 411.
        /// </remarks>
        public sealed record CastSnapshot(long Caster, int Spell, IReadOnlyDictionary<long, int> Cells);

        /// <summary>The cells of the cast <paramref name="caster"/> is resolving of <paramref name="spell"/>, or null.</summary>
        public IReadOnlyDictionary<long, int> CellsAtCast(long caster, int spell)
            => CastLanded is { } landed && landed.Caster == caster && landed.Spell == spell ? landed.Cells : null;

        /// <summary>
        /// Where each fighter stood as the cast being resolved found him -- as it landed, before
        /// its blows' hooks moved anybody: a push or pull of the same spell is judged from there,
        /// whatever its earlier rows or those hooks did to him since. Null outside a cast.
        /// </summary>
        public IReadOnlyDictionary<Fighter, int> CellsTheCastFound { get; set; }

        /// <summary>
        /// Whether a halo or a counter has been put on anybody in this fight (<see cref="Halos"/>,
        /// <see cref="Counters"/>): nothing of theirs is looked for before.
        /// </summary>
        public bool HasHalosOrCounters { get; set; }

        /// <summary>
        /// The halos and counters as the cast being resolved found them, which is what its masks are
        /// judged against, as they are against the states of that moment. Null outside a cast.
        /// </summary>
        public HalosFound HalosTheCastFound { get; set; }

        /// <summary>
        /// Who stands in each halo: the halo, who put it and the one inside, with the cell its bearer
        /// had when he came in. What a halo gives lasts while its line is here (FightHalos.cs).
        /// </summary>
        public HashSet<(int Halo, long Caster, long Inside)> InsideHalos { get; } = new();

        /// <summary>How many casts are being applied one inside another: the halos wait for the last.</summary>
        public int CastsUnderWay { get; set; }

        /// <summary>The portals of this fight (effect 1181): see <see cref="PortalNetwork"/>.</summary>
        public PortalNetwork Portales { get; } = new PortalNetwork();

        /// <summary>
        /// Who stands on a cell -- alive, and not carried on somebody else's -- or zero: what keeps
        /// a portal off.
        /// </summary>
        public long OccupantOf(int cell)
        {
            foreach (var f in Todos)
            {
                if (f != null && f.IsAlive && !f.EstaCargado && f.CellId == cell) return f.Id;
            }
            return 0;
        }

        /// <summary>
        /// Whom the caster of the spell being resolved carried as it began, for the masks' K:
        /// a Pandawa's throw lands the one he carried before its rows hurt or heal him.
        /// </summary>
        public (long Caster, long Carried) CarriedAtCast { get; set; }

        private int _siguienteGlifo;

        /// <summary>Lays something on the ground and gives it its identifier.</summary>
        public Glifo Poner(Glifo glifo)
        {
            glifo.Id = ++_siguienteGlifo;
            glifo.LaidInSequence = _openSequences > 0 ? _sequence : 0;
            Glifos.Add(glifo);
            return glifo;
        }

        private int _openSequences, _sequence;

        /// <summary>The client was told a sequence starts: those inside it are part of the same one.</summary>
        public void SequenceOpened() { if (_openSequences++ == 0) _sequence++; }

        /// <summary>The client was told a sequence ends.</summary>
        public void SequenceClosed() { if (_openSequences > 0) _openSequences--; }

        /// <summary>A turn starts: no sequence of the one before is left open.</summary>
        public void SequencesOver() => _openSequences = 0;

        /// <summary>
        /// Whether a mark was laid by the sequence the client is still being told. It draws the mark
        /// when it plays that sequence, so until then it does not know it: told to set it off, it
        /// does nothing.
        /// </summary>
        public bool LaidInThisSequence(Glifo glifo) => _openSequences > 0 && glifo.LaidInSequence == _sequence;

        /// <summary>
        /// A mark number for a portal. Glyphs and portals go out through the same jwe 401 and 310,
        /// so they are numbered from one count -- INFERRED: no capture lays both in one fight.
        /// </summary>
        public int SiguienteMarca() => ++_siguienteGlifo;

        /// <summary>What fires with someone stepping on that cell.</summary>
        public List<Glifo> LosQuePisa(int casilla)
        {
            var salen = new List<Glifo>();
            foreach (var g in Glifos)
            {
                if (g.SeDisparaAlPisar && g.Cubre(casilla)) salen.Add(g);
            }
            return salen;
        }

        /// <summary>What goes off with somebody ending his turn there.</summary>
        public List<Glifo> LosQueAcaban(int casilla)
        {
            var salen = new List<Glifo>();
            foreach (var g in Glifos)
            {
                if (g.SeDisparaAlAcabarElTurno && g.Cubre(casilla)) salen.Add(g);
            }
            return salen;
        }

        /// <summary>What fires with someone starting his turn there.</summary>
        public List<Glifo> LosQueEmpiezan(int casilla)
        {
            var salen = new List<Glifo>();
            foreach (var g in Glifos)
            {
                if (g.SeDisparaAlEmpezarElTurno && g.Cubre(casilla)) salen.Add(g);
            }
            return salen;
        }

        /// <summary>Removes the ones spent or fulfilled. Returns how many it took away.</summary>
        public List<Glifo> BarrerLosGlifos()
        {
            var caidos = new List<Glifo>();
            // Only the spent ones here. A glyph's time is its caster's: it falls at the start of
            // his turn once its round has come, the way the rows he puts do -- see
            // QuitarLosGlifosCaducados. Falling at whoever's turn came first, the time glyph of a
            // boss who plays last was gone before any player started a turn in it.
            foreach (var g in Glifos)
            {
                if (g.Gastado) caidos.Add(g);
            }

            foreach (var muerto in caidos) Glifos.Remove(muerto);
            return caidos;
        }

        /// <summary>
        /// The glyphs whose time is up at this turn start, taken off: the ones whose round has come
        /// and whose time runs on this fighter's turns (<paramref name="suTiempoCorre"/>), and the
        /// ones whose caster is gone, which do not outlive him.
        /// </summary>
        public List<Glifo> QuitarLosGlifosCaducados(Func<Glifo, bool> suTiempoCorre, Func<Glifo, bool> sinDueno)
        {
            var caidos = new List<Glifo>();
            foreach (var g in Glifos)
            {
                bool cumplido = g.CaducaEnRonda > 0 && RoundNumber >= g.CaducaEnRonda && suTiempoCorre(g);
                if (cumplido || sinDueno(g)) caidos.Add(g);
            }
            foreach (var muerto in caidos) Glifos.Remove(muerto);
            return caidos;
        }

        public void StartFight()
        {
            CancelPlacementTimer();
            PlacementSwaps.Clear();
            State = FightState.Ongoing;
            StartedAt = DateTime.UtcNow;
            if (TurnOrder.Count == 0)
            {
                TurnOrder = BuildAlternatingTurnOrder();
            }
            FreezeTurnOrder();
            CurrentTurnIndex = 0;

            if (CurrentFighter != null)
            {
                CurrentFighter.StartTurn(RoundNumber);
            }
        }

        /// <summary>
        /// Whether the blue side plays first whatever the initiatives: a dream's "Viento a
        /// Favor", "Garantiza que el equipo aliado tome la iniciativa del combate".
        /// </summary>
        public bool BlueTakesInitiative { get; set; }

        /// <summary>
        /// Each fighter's place in the order the fight started with, and which side opened it:
        /// set once, at the start, and kept. Null before.
        /// </summary>
        private Dictionary<long, int>? _startingPlaces;
        private bool _blueOpened;

        /// <summary>
        /// The places of the order, each with whoever heads it -- a fighter, his summons behind him --, from the
        /// start of the fight on. Null before.
        /// </summary>
        private List<long>? _slots;

        /// <summary>The fallen whose going the client has been told of with a turn list: from then on it names them, marked.</summary>
        public HashSet<long> FallenTold { get; } = new();

        /// <summary>
        /// The order is the one the fight starts with, whatever the initiatives do after.
        /// </summary>
        /// <remarks>
        /// It was rebuilt by the initiatives of the moment every time someone came in or went:
        /// a summon, a death, an illusion gone. In a dream, where the dreamer's sheet is brought
        /// to his dreamer level, an attitude's summon before the first turn rebuilt it with the
        /// new initiatives, the first monster -1 slid from place 0 to 3 keeping its turn, and the
        /// three who came before it -- the Osamodas among them -- lost theirs in the first round
        /// (fight #1031: «first -1», then «Turn of -1, position 3»). The order the client is told
        /// at the start (the jxb, in play order) is the one played.
        /// </remarks>
        private void FreezeTurnOrder()
        {
            if (_startingPlaces != null) return;
            _startingPlaces = new Dictionary<long, int>();
            for (int i = 0; i < TurnOrder.Count; i++) _startingPlaces[TurnOrder[i].Id] = i;
            _blueOpened = TurnOrder.Count > 0 && TurnOrder[0].TeamId == Azules;
            _slots = Heads(TurnOrder);
        }

        /// <summary>Who heads each group of the sides, in the order given.</summary>
        private List<long> Heads(List<Fighter> order)
        {
            var heads = Agrupar(Azul, OrderKey).Concat(Agrupar(Rojo, OrderKey)).Select(group => group[0].Id).ToHashSet();
            return order.Select(f => f.Id).Where(heads.Contains).ToList();
        }

        /// <summary>
        /// The order as it stands. Once the fight has started everybody keeps his place, dead or alive, and his
        /// summons go behind him; whoever comes in later takes one behind the fighter he would follow with the
        /// sides taking turns.
        /// </summary>
        /// <remarks>
        /// The sides were interleaved again with the ones left at each death and each summon, and the others
        /// moved: with a1 b1 a2 b2 b3, b1 falling in b2's turn made a2 play twice in the round. In the real
        /// game's captures (the jzu sent after each death and each summon, over three hundred of them) nobody
        /// left ever changes his place: a fallen monster or player keeps his, marked in the list, and the turns'
        /// numbers (the jzc's f7) count him; only a fallen summon leaves.
        /// </remarks>
        private List<Fighter> BuildTurnOrder()
        {
            if (_slots == null) return BuildAlternatingTurnOrder();
            var groups = Agrupar(Azul, OrderKey).Concat(Agrupar(Rojo, OrderKey)).ToDictionary(group => group[0].Id);
            if (groups.Keys.Any(head => !_slots.Contains(head)))
            {
                long before = 0;
                foreach (long head in Heads(BuildAlternatingTurnOrder()))
                {
                    if (!_slots.Contains(head)) _slots.Insert(_slots.IndexOf(before) + 1, head);
                    before = head;
                }
            }
            var order = new List<Fighter>();
            foreach (long head in _slots)
            {
                if (groups.TryGetValue(head, out var group)) order.AddRange(group);
                else if (Todos.FirstOrDefault(f => f.Id == head) is { IsAlive: false, EsInvocado: false } fallen) order.Add(fallen);
            }
            return order;
        }

        /// <summary>
        /// A fighter's key in his side's order: his starting place once the fight has started, and
        /// behind every one of those whoever came in later, by initiative.
        /// </summary>
        private (int Place, int Initiative) OrderKey(Fighter fighter)
            => _startingPlaces != null && _startingPlaces.TryGetValue(fighter.Id, out int place)
                ? (place, 0)
                : (int.MaxValue, -fighter.Initiative);

        public List<Fighter> BuildAlternatingTurnOrder()
        {
            // Summons are NOT ordered by initiative: they go stuck to whoever placed them, and only those
            // that have something to do at the start of their turn. It is what is seen in the captures, with
            // the Baliza de Supervivencia always playing right behind its Cra.
            // GROUPS are interleaved, not loose fighters: each group is one of the usual ones
            // with their summons behind. Interleaving one by one, the beacon got separated from its
            // Cra and played after the monster, when in the capture it goes immediately behind.
            var team0Sorted = Agrupar(Azul, OrderKey);
            var team1Sorted = Agrupar(Rojo, OrderKey);

            var result = new List<Fighter>();
            int maxCount = Math.Max(team0Sorted.Count, team1Sorted.Count);

            int team0BestInit = team0Sorted.FirstOrDefault()?[0].Initiative ?? 0;
            int team1BestInit = team1Sorted.FirstOrDefault()?[0].Initiative ?? 0;
            bool team0First = _startingPlaces != null
                ? _blueOpened
                : BlueTakesInitiative || team0BestInit >= team1BestInit;

            for (int i = 0; i < maxCount; i++)
            {
                if (team0First)
                {
                    if (i < team0Sorted.Count) result.AddRange(team0Sorted[i]);
                    if (i < team1Sorted.Count) result.AddRange(team1Sorted[i]);
                }
                else
                {
                    if (i < team1Sorted.Count) result.AddRange(team1Sorted[i]);
                    if (i < team0Sorted.Count) result.AddRange(team0Sorted[i]);
                }
            }
            return result;
        }

        /// <summary>
        /// The round THIS fight is on.
        ///
        /// It lived as a static integer of the handler, one for the whole server, so two
        /// players fighting at once shared the counter: when one moved to the next round, the other saw
        /// his buffs expire. Each fight carries its own.
        /// </summary>
        public int RoundNumber { get; private set; } = 1;

        /// <summary>
        /// The action number, which is what the client acknowledges on closing each sequence. It also
        /// was single for the whole server, and one player's client acknowledged numbers that
        /// another's fight had used up.
        /// </summary>
        private int _ultimaAccion;
        public int SiguienteAccion() => System.Threading.Interlocked.Increment(ref _ultimaAccion);

        // ─── The challenges ─────────────────────────────────────────────────────
        //
        // They go here and not in a static field of the handler for the same reason as the round: two
        // players fighting at once would have the same challenges, and whoever chose one would
        // change it for the other.

        /// <summary>How many have to be chosen. One in a normal fight, two in a dungeon.</summary>
        public int ChallengesToPick { get; set; } = 1;

        /// <summary>The two on the table right now. Empty if the list has not been asked for.</summary>
        public List<int> ChallengesOffered { get; } = new List<int>();
        public long ChallengeOfferDeadlineMs { get; set; }

        /// <summary>Which of the two the player has marked, even if he has not validated it yet.</summary>
        public int ChallengeMarked { get; set; }

        /// <summary>The ones already fixed, with the percentage they were fixed with.</summary>
        public List<(int Id, int Percent)> ChallengesFixed { get; } = new List<(int, int)>();

        /// <summary>Are there challenges left to choose?</summary>
        public bool ChallengesPending => ChallengesFixed.Count < ChallengesToPick;

        // ─── What is needed to WATCH them ───────────────────────────────────────

        /// <summary>
        /// THIS fight's end is waiting for the client to acknowledge a sequence. Zero
        /// when none is waiting.
        ///
        /// It lived as a static of the handler, one for the whole server, and it was the most
        /// expensive fault there was: with two fights at once, one's acknowledgement closed the other's. And
        /// closing it is not cosmetic — it hands out the experience, the kamas and the loot on the session
        /// of whoever sent the acknowledgement, and writes it to the base. So one player was paid
        /// another's fight, and the owner never got his end screen.
        /// </summary>
        public int FinPendiente { get; set; }

        /// <summary>
        /// What <see cref="FinPendiente"/> holds when the end waits for the client's jwz, not for
        /// the jti of a sequence of its own: a monster's blows are not the client's to acknowledge,
        /// and no jti reaches this number.
        /// </summary>
        public const int WaitsForTheJwz = int.MaxValue;

        /// <summary>
        /// The ones already settled: broken, or met before the end (<see cref="ChallengesMet"/>).
        /// It is reported once and not looked at again.
        /// </summary>
        public HashSet<int> ChallengesBroken { get; } = new HashSet<int>();

        /// <summary>
        /// The ones met before the end, because nothing left could break them: «First» once its
        /// target has fallen first. They are in <see cref="ChallengesBroken"/> too, so nobody
        /// watches them any more, and the end counts them as met.
        /// </summary>
        public HashSet<int> ChallengesMet { get; } = new HashSet<int>();

        /// <summary>Where whoever has the turn now started it.</summary>
        public int TurnStartCell { get; set; }

        /// <summary>
        /// The MP the fighter whose turn it is has used walking this turn, the challenges' TM (Zombi's
        /// criterion is "TM=1"). Counted as they are used: worked out from what he had and what he has,
        /// an Enutrof who walked one and was given two by a spell came out as having used minus one.
        /// What a tackle takes is no MP he used (1008205).
        /// </summary>
        public int TurnUsedMp { get; set; }

        /// <summary>The tackles that took something off him this turn, the challenges' TT.</summary>
        public int TurnTackles { get; set; }

        /// <summary>Whom to finish off before hitting another (Focus, challenge 31).</summary>
        public long ChallengeFocus { get; set; }

        /// <summary>The spells already used in the WHOLE fight, for the Ahorrador.</summary>
        public HashSet<int> SpellsEverUsed { get; } = new HashSet<int>();

        /// <summary>Who has finished someone off, for the Reparto.</summary>
        public HashSet<long> Killers { get; } = new HashSet<long>();

        /// <summary>The element each fighter hit with the first time, for the Elemental: each one keeps to their own.</summary>
        public Dictionary<long, int> DamageElements { get; } = new();

        /// <summary>Julith's fixed challenge tracks each fighter separately, including neutral (0).</summary>
        public Dictionary<long, int> JulithElements { get; } = new();

        /// <summary>Enemies that have been hit and are still alive, for the Blitzkrieg.</summary>
        public HashSet<long> Wounded { get; } = new HashSet<long>();

        /// <summary>
        /// People who gave up while the fight went on without them: they lie dead on its board and
        /// hear no more of it, they had their end and went back to their map.
        /// </summary>
        public HashSet<long> Gone { get; } = new HashSet<long>();

        /// <summary>
        /// Whom each challenge points at: challenge → fighter. There are challenges that demand killing a specific one
        /// first, or last, or concentrating the attacks on him, and that «specific one» is chosen by the
        /// server and told to the client so it puts the mark on him.
        /// </summary>
        public Dictionary<int, long> ChallengeTargets { get; } = new Dictionary<int, long>();

        /// <summary>Who attacked each enemy first, for the Duelo.</summary>
        public Dictionary<long, long> FirstAttacker { get; } = new Dictionary<long, long>();

        /// <summary>In which round each enemy fell, for the Dum.</summary>
        public Dictionary<long, int> KilledOnRound { get; } = new Dictionary<long, int>();

        /// <summary>Where the one playing has finished someone off, for the Conquistador.</summary>
        public HashSet<int> KillCells { get; } = new HashSet<int>();

        /// <summary>Where each player came from on entering the fight, to return him there.</summary>
        public Dictionary<long, (long Mapa, int Casilla)> DeDondeVenian { get; }
            = new Dictionary<long, (long, int)>();
        public bool StartsNewRound { get; private set; } = false;

        public Fighter NextTurn()
        {
            Interlocked.Increment(ref _turnNumber);
            CancelTurnTimer();
            StartsNewRound = false;

            // Whoever was playing ends his turn: the rows he puts from now on are put outside it.
            // If the turn was already closed before its turn-end glyphs, those rows stay outside it.
            if (CurrentFighter != null && !_turnClosed) CurrentFighter.UltimoEmbrujoDeSuTurno = _ultimoEmbrujo;
            _turnClosed = false;
            LastBuffBeforeThisTurn = _ultimoEmbrujo;

            // This is where the turn really changes, so this is where the counters are emptied. Before,
            // they were emptied in ResetTurnCastCounters, which only HandleTurnReadyAck calls, which nobody
            // calls: they were the only written proof of an intention that was not fulfilled.
            CastsThisTurn.Clear();
            CastsPerTargetThisTurn.Clear();
            CheckFightEnd();
            if (State == FightState.Ended) return null;

            // An additional turn just played: the order goes on from where it stood.
            if (PlayingAdditional != null)
            {
                PlayingAdditional = null;
                _timelineChanged = true;
            }

            int attempts = 0;
            do
            {
                // An additional turn comes behind the fighter it follows -- or where that one, dead,
                // would have played --, and at the latest before the round turns over.
                if (Additional is { } extra && (OnTheOrder?.Id == extra.After || CurrentTurnIndex + 1 >= TurnOrder.Count))
                {
                    Additional = null;
                    if (extra.Fighter.IsAlive)
                    {
                        PlayingAdditional = extra;
                        extra.Fighter.PrimerEmbrujoDeSuTurno = _ultimoEmbrujo;
                        extra.Fighter.StartTurn(RoundNumber);
                        return extra.Fighter;
                    }
                    _timelineChanged = true;
                }

                CurrentTurnIndex++;
                if (CurrentTurnIndex >= TurnOrder.Count)
                {
                    CurrentTurnIndex = 0;
                    RoundNumber++;
                    LastBuffBeforeThisRound = _ultimoEmbrujo;
                    StartsNewRound = true;

                    // Surviving the timed escape is a victory. Preserve both sides' health, which
                    // the raid needs to determine the actual damage dealt to the Gigalodon.
                    if (Reglas.EndsAtRound > 0 && RoundNumber >= Reglas.EndsAtRound)
                    {
                        WonByRoundLimit = true;
                        SetWinner(Azules);
                        return null;
                    }

                    // No shield drops here. Its points go with its 1040 row (Buffs.AlIrse), and the row
                    // falls at its CASTER's turn start in the round it ends, not at the change of
                    // round: dropping the points here left the Wey Wabbit's row on his panel through
                    // the players' turns of round 10 with nothing behind it, and a 914 hit went
                    // straight to his life.
                }
                attempts++;
            } while (!CurrentFighter.IsAlive && attempts < TurnOrder.Count);

            if (!CurrentFighter.IsAlive)
            {
                CheckFightEnd();
                return null;
            }

            CurrentFighter.PrimerEmbrujoDeSuTurno = _ultimoEmbrujo;
            CurrentFighter.StartTurn(RoundNumber);
            ScheduleAdditional(CurrentFighter);
            return CurrentFighter;
        }

        // ─── Turns played twice a round (4059) ──────────────────────────────────

        /// <summary>
        /// A fighter's additional turn in a round: who plays it, behind whose turn it comes, and the
        /// id the client's timeline knows it by (jzu's additional entry, jzc's f3).
        /// </summary>
        public sealed record AdditionalTurn(Fighter Fighter, long After, string Id);

        /// <summary>The fighters who play twice a round, by how far into the rest of the round their second turn comes, in percent.</summary>
        public Dictionary<long, int> TwiceARound { get; } = new();

        /// <summary>The additional turn still to come this round, or null.</summary>
        public AdditionalTurn Additional { get; private set; }

        /// <summary>The additional turn being played now, or null.</summary>
        public AdditionalTurn PlayingAdditional { get; private set; }

        /// <summary>The additional turn the timeline shows: to come, or being played.</summary>
        public AdditionalTurn AdditionalShown => PlayingAdditional ?? Additional;

        private bool _timelineChanged;

        /// <summary>Whether an additional turn came into the timeline or left it since the last time this was asked.</summary>
        public bool TakeTimelineChange()
        {
            bool changed = _timelineChanged;
            _timelineChanged = false;
            return changed;
        }

        /// <summary>A fighter plays twice a round from now on, its second turn that far, in percent, into the rest of the round.</summary>
        public void PlayTwiceARound(long fighterId, int percent) => TwiceARound[fighterId] = Math.Clamp(percent, 0, 100);

        /// <summary>
        /// A fighter who plays twice a round starts its turn: its second comes behind the fighter
        /// that far into the rest of the round -- after two of four, at 50 % -- and right behind
        /// its own when there is nobody between.
        /// </summary>
        private void ScheduleAdditional(Fighter fighter)
        {
            if (fighter == null || !TwiceARound.TryGetValue(fighter.Id, out int percent)) return;
            var rest = TurnOrder.Skip(CurrentTurnIndex + 1).Where(f => f.IsAlive && f.Id != fighter.Id).ToList();
            int between = (int)Math.Round(rest.Count * percent / 100.0, MidpointRounding.AwayFromZero);
            Additional = new AdditionalTurn(fighter, between == 0 ? fighter.Id : rest[between - 1].Id, $"{fighter.Id}_{RoundNumber}");
            _timelineChanged = true;
        }

        public bool RebuildTurnOrderOnFighterDeath()
        {
            var oldOrder = TurnOrder.ToList();
            RebuildTurnOrderKeepingCurrent();
            return !oldOrder.SequenceEqual(TurnOrder);
        }

        public void CheckFightEnd()
        {
            if (WonByRoundLimit) return;
            // Summons do NOT count for knowing whether a side is still standing: killing the rival's
            // beacon does not win a fight. When whoever placed them dies they all drop on the
            // spot, so in practice this is a belt on top of the braces.
            // Nor does one turned to the other side (Domi Reversi): "si l'ennemi ciblé est le seul
            // monstre en vie, vous gagnez automatiquement le combat".
            // A side with players on it falls with its last player: the allied monsters of a quest
            // fight (the protective Yokianzhi of the Chtiger's Fist) do not keep it going alone.
            bool team0Alive = SideStands(Azul);
            bool team1Alive = SideStands(Rojo);

            if (!team1Alive) SetWinner(Azules);
            else if (!team0Alive) SetWinner(Rojos);
        }

        private void SetWinner(int team)
        {
            CancelPlacementTimer();
            CancelTurnTimer();
            State = FightState.Ended;
            WinnerTeamId = team;
        }

        private static bool SideStands(IEnumerable<Fighter> side)
        {
            var standing = side.Where(f => !f.EsInvocado && f.TurnsOnTheOtherSide <= 0).ToList();
            var players = standing.Where(f => !f.IsMonster).ToList();
            return (players.Count > 0 ? players : standing).Any(f => f.IsAlive);
        }
    }
}
