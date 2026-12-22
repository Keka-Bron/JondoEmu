using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Someone in a 2.x fight: a player, a simulated Kolizeum character, or a monster.</summary>
internal sealed partial class Dofus2Fighter
{
    private readonly int _maxLife, _maxAp, _maxMp;
    private readonly (int Neutral, int Earth, int Water, int Air, int Fire) _resist;

    public required int Id { get; init; }
    public required int Team { get; init; }
    public required EntityLook Look { get; init; }
    public required int Level { get; init; }
    public int Cell { get; set; }
    public int Direction { get; set; } = 1;
    public int Life { get; set; }
    /// <summary>The maxima and resistances count what spells give and take while they last.</summary>
    public int MaxLife { get => Math.Max(1, _maxLife + Bonus("vitality") - Eroded); init => _maxLife = value; }
    public int Ap { get; set; }
    public int MaxAp { get => Math.Max(0, _maxAp + Bonus("ap")); init => _maxAp = value; }
    public int Mp { get; set; }
    public int MaxMp { get => Math.Max(0, _maxMp + Bonus("mp")); init => _maxMp = value; }
    public bool Alive => Life > 0;
    public Dofus2Player? Player { get; init; }
    public Dofus2ArenaBot? Bot { get; init; }
    public Dofus2MonsterKind? Kind { get; init; }
    public int Grade { get; init; }
    public (int Neutral, int Earth, int Water, int Air, int Fire) Resist
    {
        get
        {
            int all = Bonus("allResist");
            return (_resist.Neutral + Bonus("neutralResist") + all, _resist.Earth + Bonus("earthResist") + all,
                    _resist.Water + Bonus("waterResist") + all, _resist.Air + Bonus("airResist") + all,
                    _resist.Fire + Bonus("fireResist") + all);
        }
        init => _resist = value;
    }

    /// <summary>A player who left the game during the fight: its turns pass.</summary>
    public bool Gone { get; set; }

    /// <summary>A player who gave the fight up: it already has its result, the end brings it nothing.</summary>
    public bool Abandoned { get; set; }

    /// <summary>
    /// Who plays first: a character's is its sheet's (the four element characteristics and the initiative of its
    /// items); the 2.07 monsters' data has none, so theirs is their level.
    /// </summary>
    public int Initiative { get; init; }

    /// <summary>
    /// The stats with the initiative: the preparation's timeline only lists the fighters whose stats carry it, and
    /// orders them by it (FightEntitiesFrame.getOrdonnedPreFighters).
    /// </summary>
    public GameFightMinimalStats Stats() => new GameFightMinimalStatsPreparation
    {
        Initiative = (uint)Math.Max(0, Initiative),
        LifePoints = (uint)Math.Max(0, Life),
        MaxLifePoints = (uint)MaxLife,
        BaseMaxLifePoints = (uint)_maxLife,
        ShieldPoints = (uint)Shield,
        ActionPoints = Ap,
        MaxActionPoints = MaxAp,
        MovementPoints = Mp,
        MaxMovementPoints = MaxMp,
        NeutralElementResistPercent = Resist.Neutral,
        EarthElementResistPercent = Resist.Earth,
        WaterElementResistPercent = Resist.Water,
        AirElementResistPercent = Resist.Air,
        FireElementResistPercent = Resist.Fire,
        // The client foresees tackles on its own path; without a rule of ours for them, nobody tackles.
        TackleEvade = (uint)(Kind is null ? 1000 : 0),
        InvisibilityState = Visibility,
    };

    public GameFightFighterInformations Informations() => Kind is null
        ? new GameFightCharacterInformations
        {
            ContextualId = Id, Look = Look,
            Disposition = new EntityDispositionInformations { CellId = Cell, Direction = (uint)Direction },
            TeamId = (uint)Team, Alive = Alive, Stats = Stats(),
            Name = Player?.Character.Name ?? Bot!.Name, Level = (uint)Level,
            AlignmentInfos = new ActorAlignmentInformations(), Breed = Player?.Character.Breed ?? Bot!.Breed,
        }
        : new GameFightMonsterInformations
        {
            ContextualId = Id, Look = Look,
            Disposition = new EntityDispositionInformations { CellId = Cell, Direction = (uint)Direction },
            TeamId = (uint)Team, Alive = Alive, Stats = Stats(),
            CreatureGenericId = (uint)Kind.Id, CreatureGrade = (uint)Grade,
        };
}

/// <summary>
/// A 2.x fight, in the order the 2012 client needs it (see JondoPlayRoot/agents/results/flash207_fight_flow.md):
/// entering, placement, turns with their sequences and the clients' turn-ready handshake, the turns the server
/// plays (monsters, simulated Kolizeum characters), and the end with its results. A fight against monsters has one
/// player; a Kolizeum fight has two teams of three, real players first and simulated characters for the rest.
/// Every player in it gets every message from its own client.
/// </summary>
internal sealed partial class Dofus2Fight
{
    private const string Tag = "fight";
    private const int FightTypeChallenge = 0, FightTypePvM = 4, FightTypeArena = 7;
    private static readonly TimeSpan TurnTime = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan PlacementTime = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan ReadyTime = TimeSpan.FromSeconds(5);

    private enum Phase { Placement, Turn, WaitingReady, Ending, Ended }

    private readonly long _mapId;
    private readonly int _fightType;
    private readonly List<Dofus2Fighter> _fighters = [];
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly DateTime _started = DateTime.UtcNow;
    private readonly List<int> _challengerCells;
    private readonly List<int> _defenderCells;
    private readonly HashSet<int> _joined = [];
    private readonly HashSet<int> _ready = [];
    private readonly HashSet<int> _waitingReady = [];
    private readonly Dictionary<int, int> _lifeBefore = [];
    private Phase _phase = Phase.Placement;
    private int _turn = -1;
    private int _round;
    private int _turnNumber;
    private int _action;

    private bool Arena => _fightType == FightTypeArena;

    /// <summary>A challenge between characters: nothing is won, and each gets the life it had back.</summary>
    private bool Duel => _fightType == FightTypeChallenge;
    private IEnumerable<Dofus2Fighter> Humans => _fighters.Where(f => f.Player is not null);
    private IEnumerable<Dofus2Fighter> Present => Humans.Where(h => !h.Gone && _joined.Contains(h.Id));

    private Dofus2Fight(long mapId, int fightType, int around)
    {
        _mapId = mapId;
        _fightType = fightType;
        (_challengerCells, _defenderCells) = PlacementCells(mapId, around);
    }

    private Dofus2Fighter FighterOf(Dofus2Player player) => _fighters.First(f => f.Player == player);

    private int FreeCell(int team)
    {
        var cells = team == 0 ? _challengerCells : _defenderCells;
        return cells.FirstOrDefault(c => _fighters.All(f => f.Cell != c), cells[0]);
    }

    private void AddPlayer(Dofus2Player player, int team, bool fullLife)
    {
        int cell = FreeCell(team);
        _fighters.Add(new Dofus2Fighter
        {
            Id = player.ActorId, Team = team, Player = player, Level = player.Level, Look = Dofus2World.LookOf(player),
            Cell = cell, Direction = team == 0 ? 1 : 5,
            Life = fullLife ? player.MaxLife : Math.Max(1, player.Life), MaxLife = player.MaxLife,
            Ap = player.ActionPoints, MaxAp = player.ActionPoints, Mp = player.MovementPoints, MaxMp = player.MovementPoints,
            Initiative = Dofus2World.InitiativeOf(player),
        });
        _lifeBefore[player.ActorId] = player.Life;
    }

    private void AddBot(Dofus2ArenaBot bot, int team)
    {
        int life = 50 + 5 * (bot.Level - 1) + bot.Power / 2;
        _fighters.Add(new Dofus2Fighter
        {
            Id = bot.Id, Team = team, Bot = bot, Level = bot.Level, Look = bot.Look,
            Cell = FreeCell(team), Direction = team == 0 ? 1 : 5,
            Life = life, MaxLife = life, Ap = 6, MaxAp = 6, Mp = 3, MaxMp = 3, Initiative = bot.Level,
        });
    }

    private Task SendAsync(params NetworkMessage[] messages) =>
        Task.WhenAll(Present.Select(h => h.Player!.Connection.SendAsync(messages)));

    // ----- entering -------------------------------------------------------------------------------------------

    /// <summary>The player walked onto a group: the fight starts, the group leaves the map.</summary>
    public static async Task StartAsync(Dofus2Player player, Dofus2MonsterGroup group)
    {
        if (player.Fight is not null || !Dofus2Monsters.Take(group)) return;
        var fight = new Dofus2Fight(player.MapId, FightTypePvM, player.CellId);
        fight.AddPlayer(player, 0, fullLife: false);
        int n = 0;
        // A dungeon room fights with as many of its monsters as the party calls for, and never more than have a cell.
        var monsters = Dofus2Dungeons.IsRoom(player.MapId)
            ? group.Monsters.Take(Math.Min(Dofus2Dungeons.GroupSize(1, group.Monsters.Count), fight._defenderCells.Count)).ToList()
            : group.Monsters;
        foreach (var (kind, grade) in monsters)
        {
            var g = Dofus2Monsters.GradeOf(kind, grade);
            fight._fighters.Add(new Dofus2Fighter
            {
                Id = -(++n), Team = 1, Kind = kind, Grade = g.Grade, Level = g.Level, Look = kind.Look,
                Cell = fight._defenderCells[(n - 1) % fight._defenderCells.Count], Direction = 5,
                Life = g.Life, MaxLife = g.Life, Ap = g.ActionPoints, MaxAp = g.ActionPoints,
                Mp = g.MovementPoints, MaxMp = g.MovementPoints,
                Resist = (g.Neutral, g.Earth, g.Water, g.Air, g.Fire), Initiative = g.Level,
            });
        }
        player.Fight = fight;
        await Dofus2World.LeaveMapForFightAsync(player, group);
        Dofus2Log.Info(Tag, $"{player.Character.Name} attacks {string.Join(", ", monsters.Select(m => $"{m.Kind.Id}/{m.Grade}"))} on {player.MapId}");
        await fight.BringInAsync(player);
    }

    /// <summary>
    /// A Kolizeum fight on <paramref name="mapId"/>: each team its real players, then its simulated characters.
    /// Everybody fights at full life and gets the life it had back afterwards.
    /// </summary>
    public static async Task StartArenaAsync(long mapId, IReadOnlyList<Dofus2Player>[] players, IReadOnlyList<Dofus2ArenaBot>[] bots)
    {
        int around = Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkableInFight(mapId, c))
            .OrderBy(c => Dofus2Maps.Distance(c, 280)).FirstOrDefault(280);
        var fight = new Dofus2Fight(mapId, FightTypeArena, around);
        // The turn order alternates the teams: player, enemy, ally, enemy...
        var teams = new[] { 0, 1 }.Select(t => players[t].Select(p => (Player: (Dofus2Player?)p, Bot: (Dofus2ArenaBot?)null))
            .Concat(bots[t].Select(b => (Player: (Dofus2Player?)null, Bot: (Dofus2ArenaBot?)b))).ToList()).ToArray();
        for (int i = 0; i < Math.Max(teams[0].Count, teams[1].Count); i++)
        {
            for (int t = 0; t < 2; t++)
            {
                if (i >= teams[t].Count) continue;
                var (p, b) = teams[t][i];
                if (p is not null) fight.AddPlayer(p, t, fullLife: true);
                else fight.AddBot(b!, t);
            }
        }
        foreach (var player in players.SelectMany(p => p)) player.Fight = fight;
        foreach (var player in players.SelectMany(p => p))
        {
            Dofus2World.LeaveMapForArena(player);
            await fight.BringInAsync(player);
        }
        _ = Task.Delay(PlacementTime).ContinueWith(async _ =>
        {
            await fight._lock.WaitAsync();
            try { if (fight._phase == Phase.Placement) await fight.BeginAsync(); }
            finally { fight._lock.Release(); }
        });
    }

    /// <summary>
    /// An accepted challenge, fought on the challenger's map: the challenger's side around it, the challenged
    /// one's facing it. Both fight with the life they have.
    /// </summary>
    public static async Task StartDuelAsync(Dofus2Player source, Dofus2Player target)
    {
        if (source.Fight is not null || target.Fight is not null) return;
        var fight = new Dofus2Fight(source.MapId, FightTypeChallenge, source.CellId);
        fight.AddPlayer(source, 0, fullLife: false);
        fight.AddPlayer(target, 1, fullLife: false);
        source.Fight = fight;
        target.Fight = fight;
        Dofus2Log.Info(Tag, $"{source.Character.Name} and {target.Character.Name} start a challenge on {source.MapId}");
        foreach (var player in new[] { source, target })
        {
            Dofus2World.LeaveMapForArena(player);
            await fight.BringInAsync(player);
        }
    }

    private Task BringInAsync(Dofus2Player player) => player.Connection.SendAsync(
        new GameContextDestroyMessage(),
        new GameContextCreateMessage { Context = GameContextEnum.FIGHT },
        new GameFightStartingMessage { FightType = (uint)_fightType },
        new CurrentMapMessage { MapId = (uint)_mapId, MapKey = Dofus2World.MapKey });

    public async Task HandleAsync(Dofus2Player player, NetworkMessage message)
    {
        if (message is GameContextQuitMessage)
        {
            await AbandonAsync(player);
            return;
        }
        await _lock.WaitAsync();
        try
        {
            var me = FighterOf(player);
            bool myTurn = _phase == Phase.Turn && _turn >= 0 && _fighters[_turn] == me;
            switch (message)
            {
                case GameContextReadyMessage when !_joined.Contains(me.Id) && _phase != Phase.Ended:
                    await JoinAsync(me);
                    break;
                case GameFightPlacementPositionRequestMessage place when _phase == Phase.Placement:
                    await PlaceAsync(me, (int)place.CellId);
                    break;
                case GameFightReadyMessage ready when _phase == Phase.Placement:
                    await ReadyAsync(me, ready.IsReady);
                    break;
                case GameMapMovementRequestMessage move when myTurn:
                    await MoveAsync(me, move);
                    break;
                case GameActionFightCastRequestMessage cast when myTurn:
                    await CastAsync(me, (int)cast.SpellId, (int)cast.CellId);
                    break;
                case GameActionFightCastOnTargetRequestMessage cast when myTurn:
                    if (_fighters.FirstOrDefault(f => f.Id == cast.TargetId && f.Alive) is { } target)
                        await CastAsync(me, (int)cast.SpellId, target.Cell);
                    break;
                case GameFightTurnFinishMessage when myTurn:
                    await EndTurnAsync();
                    break;
                case GameFightTurnReadyMessage when _phase == Phase.WaitingReady:
                    _waitingReady.Remove(me.Id);
                    if (_waitingReady.Count == 0) await NextTurnAsync();
                    break;
                case GameActionAcknowledgementMessage when _phase == Phase.Ending:
                    // A client played the blow that decided the fight: now the results.
                    await EndedAsync();
                    break;
            }
        }
        finally { _lock.Release(); }
    }

    /// <summary>The fight won at once for the character's team (the staff's .win): every foe falls.</summary>
    public async Task WinAsync(Dofus2Player player)
    {
        await _lock.WaitAsync();
        try
        {
            if (_phase is Phase.Ending or Phase.Ended) return;
            var me = FighterOf(player);
            var deaths = new List<NetworkMessage>();
            foreach (var foe in _fighters.Where(f => f.Team != me.Team && f.Alive))
            {
                foe.Life = 0;
                Forget(foe);
                deaths.Add(new GameActionFightDeathMessage { ActionId = 103, SourceId = me.Id, TargetId = foe.Id });
            }
            await SendAsync([.. deaths]);
            EndLater(TimeSpan.FromSeconds(1));
        }
        finally { _lock.Release(); }
    }

    /// <summary>A player left the game in the middle of the fight: it counts as fallen, its turns pass.</summary>
    public async Task LeaveAsync(Dofus2Player player)
    {
        await _lock.WaitAsync();
        try
        {
            var me = FighterOf(player);
            me.Gone = true;
            player.Fight = null;
            if (_phase == Phase.Ended) return;
            if (me.Alive)
            {
                me.Life = 0;
                Forget(me);
                await SendAsync(new GameActionFightDeathMessage { ActionId = 103, SourceId = me.Id, TargetId = me.Id });
            }
            if (Decided) await EndedAsync();
            else if (_phase == Phase.Turn && _fighters[_turn] == me) await EndTurnAsync();
            else if (_phase == Phase.WaitingReady && _waitingReady.Remove(me.Id) && _waitingReady.Count == 0) await NextTurnAsync();
            else if (_phase == Phase.Placement && Present.Any() && Present.All(h => _ready.Contains(h.Id))) await BeginAsync();
        }
        finally { _lock.Release(); }
    }

    /// <summary>
    /// A player gives the fight up with the banner's button: it falls, loses, and is back on its map at once; the
    /// others play on.
    /// </summary>
    private async Task AbandonAsync(Dofus2Player player)
    {
        double[] averages;
        Dofus2Fighter me;
        await _lock.WaitAsync();
        try
        {
            if (_phase is Phase.Ending or Phase.Ended) return;
            me = FighterOf(player);
            me.Abandoned = true;
            averages = Averages();
        }
        finally { _lock.Release(); }
        await LeaveAsync(player);

        if (Arena) Dofus2Arena.Finish(player, false, averages[me.Team], averages[1 - me.Team]);
        player.Life = Arena || Duel ? _lifeBefore.GetValueOrDefault(me.Id, player.Life) : 1;
        Dofus2Log.Info(Tag, $"{player.Character.Name} gives up the fight on {_mapId} in round {_round}");
        await player.Connection.SendAsync(
            new GameFightEndMessage
            {
                Duration = (uint)(DateTime.UtcNow - _started).TotalMilliseconds, AgeBonus = 0, LootShareLimitMalus = 0,
                Results = Results(1 - me.Team, []),
            },
            new GameContextDestroyMessage(),
            new GameContextCreateMessage { Context = GameContextEnum.ROLE_PLAY },
            new CurrentMapMessage { MapId = (uint)player.MapId, MapKey = Dofus2World.MapKey },
            Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        await Dofus2Parties.ShowLifeAsync(player);
        if (Arena) await player.Connection.SendAsync(Dofus2Arena.InfosOf(player));
    }

    /// <summary>Each team's average Kolizeum rating.</summary>
    private double[] Averages() => [.. new[] { 0, 1 }.Select(t => _fighters.Where(f => f.Team == t)
        .Average(f => f.Player is { } p ? Dofus2Arena.RatingOf(p) : Managers.KoliseoLadder.StartingRating(f.Level)))];

    private async Task JoinAsync(Dofus2Fighter me)
    {
        _joined.Add(me.Id);
        var messages = new List<NetworkMessage>
        {
            new GameFightJoinMessage
            {
                CanBeCancelled = false, CanSayReady = true, IsSpectator = false, IsFightStarted = false,
                TimeMaxBeforeFightStart = Arena ? (uint)(PlacementTime.TotalMilliseconds / 100) : 0, FightType = (uint)_fightType,
            },
            new GameFightPlacementPossiblePositionsMessage
            {
                PositionsForChallengers = _challengerCells.Select(c => (uint)c).ToList(),
                PositionsForDefenders = _defenderCells.Select(c => (uint)c).ToList(),
                TeamNumber = (uint)me.Team,
            },
        };
        messages.AddRange(_fighters.Select(f => (NetworkMessage)new GameFightShowFighterMessage { Informations = f.Informations() }));
        messages.AddRange(_ready.Select(id => (NetworkMessage)new GameFightHumanReadyStateMessage { CharacterId = (uint)id, IsReady = true }));
        await me.Player!.Connection.SendAsync([.. messages]);
    }

    private async Task PlaceAsync(Dofus2Fighter me, int cell)
    {
        var cells = me.Team == 0 ? _challengerCells : _defenderCells;
        if (!cells.Contains(cell) || _fighters.Any(f => f != me && f.Cell == cell))
        {
            await me.Player!.Connection.SendAsync(new GameEntityDispositionErrorMessage());
            return;
        }
        me.Cell = cell;
        await SendAsync(new GameEntitiesDispositionMessage
        {
            Dispositions = [new IdentifiedEntityDispositionInformations { CellId = cell, Direction = (uint)me.Direction, Id = me.Id }],
        });
    }

    private async Task ReadyAsync(Dofus2Fighter me, bool ready)
    {
        if (ready) _ready.Add(me.Id);
        else _ready.Remove(me.Id);
        await SendAsync(new GameFightHumanReadyStateMessage { CharacterId = (uint)me.Id, IsReady = ready });
        // The fight starts when every player in it is ready (the placement time starts it anyway).
        if (Humans.Where(h => !h.Gone).All(h => _ready.Contains(h.Id))) await BeginAsync();
    }

    /// <summary>
    /// The turn order the client foresaw in the preparation's timeline: each team by initiative scaled by life left
    /// (ties by the larger id), the teams taking turns, the one with the higher average first.
    /// </summary>
    private void OrderByInitiative()
    {
        double Init(Dofus2Fighter f) => (double)f.Initiative * Math.Max(0, f.Life) / Math.Max(1, f.MaxLife);
        var teams = new[] { 0, 1 }.Select(t => _fighters.Where(f => f.Team == t)
            .OrderByDescending(Init).ThenByDescending(f => f.Id).ToList()).ToArray();
        bool firstTeamFirst = teams[0].Count > 0 && teams[1].Count > 0
                              && teams[0].Average(Init) >= teams[1].Average(Init);
        var (first, second) = firstTeamFirst ? (teams[0], teams[1]) : (teams[1], teams[0]);
        _fighters.Clear();
        for (int i = 0; i < Math.Max(first.Count, second.Count); i++)
        {
            if (i < first.Count) _fighters.Add(first[i]);
            if (i < second.Count) _fighters.Add(second[i]);
        }
    }

    private async Task BeginAsync()
    {
        _phase = Phase.Turn;
        OrderByInitiative();
        await SendAsync(
            new GameFightStartMessage(),
            new GameFightTurnListMessage { Ids = _fighters.Select(f => f.Id).ToList(), DeadsIds = [] },
            new GameFightSynchronizeMessage { Fighters = _fighters.Select(f => f.Informations()).ToList() });
        _turn = -1;
        await NextTurnAsync();
    }

    // ----- turns ----------------------------------------------------------------------------------------------

    private async Task NextTurnAsync()
    {
        if (await EndedAsync()) return;
        do
        {
            _turn = (_turn + 1) % _fighters.Count;
            if (_turn == 0)
            {
                _round++;
                await SendAsync(new GameFightNewRoundMessage { RoundNumber = (uint)_round });
            }
        } while (!_fighters[_turn].Alive);

        var fighter = _fighters[_turn];
        _endsTurn = false;
        fighter.Punished.Clear();
        fighter.TurnCell = fighter.Cell;
        // The clients count the lasting effects down by themselves when the turn starts, as this does.
        var over = CountDown(fighter);
        fighter.Ap = fighter.MaxAp;
        fighter.Mp = fighter.MaxMp;
        int turnNumber = ++_turnNumber;
        _phase = Phase.Turn;
        if (fighter.Player is { } player && !fighter.Gone)
        {
            await SendAsync([new GameFightTurnStartMessage { Id = fighter.Id, WaitTime = (uint)(TurnTime.TotalSeconds * 10) }, .. over]);
            await EachTurnAsync(fighter);
            // After the start: whatever ran out is off the client's own sheet by then.
            await player.Connection.SendAsync(SheetOf(fighter));
            if (await PassesAsync(fighter)) return;
            _ = Task.Delay(TurnTime).ContinueWith(async _ =>
            {
                await _lock.WaitAsync();
                try
                {
                    if (_turnNumber == turnNumber && _phase == Phase.Turn) await EndTurnAsync();
                }
                finally { _lock.Release(); }
            });
            return;
        }
        await SendAsync([new GameFightTurnStartMessage { Id = fighter.Id, WaitTime = 0 }, .. over]);
        await EachTurnAsync(fighter);
        if (await PassesAsync(fighter)) return;
        await AiTurnAsync(fighter);
        if (Decided)
        {
            // No acknowledgement comes for the server's own actions: give the clients time to play the last one.
            EndLater(TimeSpan.FromSeconds(2));
            return;
        }
        await EndTurnAsync();
    }

    /// <summary>A turn that is over as it starts: what lasts on the fighter killed it, or takes its turn.</summary>
    private async Task<bool> PassesAsync(Dofus2Fighter fighter)
    {
        if (Decided) EndLater(TimeSpan.FromSeconds(2));
        else if (!fighter.Alive || fighter.Buffs.Any(b => b.EffectId == 140)) await EndTurnAsync();
        else return false;
        return true;
    }

    private async Task EndTurnAsync()
    {
        var fighter = _fighters[_turn];
        // As the clients do: whoever ends its turn has its points back.
        fighter.Ap = fighter.MaxAp;
        fighter.Mp = fighter.MaxMp;
        _phase = Phase.WaitingReady;
        _waitingReady.Clear();
        foreach (var h in Present) _waitingReady.Add(h.Id);
        int turnNumber = _turnNumber;
        await SendAsync(
            new GameFightTurnEndMessage { Id = fighter.Id },
            new GameFightTurnReadyRequestMessage { Id = fighter.Id });
        if (_waitingReady.Count == 0)
        {
            await NextTurnAsync();
            return;
        }
        // A client that does not answer does not hold the others.
        _ = Task.Delay(ReadyTime).ContinueWith(async _ =>
        {
            await _lock.WaitAsync();
            try
            {
                if (_turnNumber == turnNumber && _phase == Phase.WaitingReady) await NextTurnAsync();
            }
            finally { _lock.Release(); }
        });
    }

    // ----- moving ---------------------------------------------------------------------------------------------

    private async Task MoveAsync(Dofus2Fighter me, GameMapMovementRequestMessage move)
    {
        var cells = move.KeyMovements.Select(k => (int)(k & 0xFFF)).ToList();
        if (cells.Count < 2 || cells[0] != me.Cell)
        {
            await me.Player!.Connection.SendAsync(new GameMapNoMovementMessage());
            return;
        }
        // The keys are the corners of the path: every stretch between two of them is a straight line.
        int steps = 0;
        for (int i = 1; i < cells.Count; i++) steps += Dofus2Maps.Distance(cells[i - 1], cells[i]);
        int end = cells[^1];
        if (steps == 0 || steps > me.Mp || !Free(end))
        {
            await me.Player!.Connection.SendAsync(new GameMapNoMovementMessage());
            return;
        }
        await SendMoveAsync(me, move.KeyMovements, end, steps);
    }

    private async Task SendMoveAsync(Dofus2Fighter fighter, List<uint> keys, int end, int steps)
    {
        fighter.Cell = end;
        fighter.Direction = (int)(keys[^1] >> 12 & 7);
        fighter.Mp -= steps;
        int action = NextAction();
        await SendAsync(
            new SequenceStartMessage { SequenceType = 5, AuthorId = fighter.Id },
            new GameMapMovementMessage { KeyMovements = keys, ActorId = fighter.Id },
            new GameActionFightPointsVariationMessage { ActionId = 129, SourceId = fighter.Id, TargetId = fighter.Id, Delta = -steps },
            new SequenceEndMessage { ActionId = (uint)action, AuthorId = fighter.Id, SequenceType = 5 });
    }

    private bool Free(int cell) =>
        Dofus2Maps.IsWalkableInFight(_mapId, cell) && !_fighters.Any(f => f.Alive && f.Cell == cell);

    // ----- spells ---------------------------------------------------------------------------------------------

    private async Task CastAsync(Dofus2Fighter me, int spellId, int cell)
    {
        var player = me.Player!;
        var spell = Dofus2Spells.Level(spellId, player.Progress.SpellLevel(spellId));
        bool known = spellId == Dofus2Spells.Punch || Dofus2Spells.Known(player.Character.Breed, me.Level).Contains(spellId);
        int distance = Dofus2Maps.Distance(me.Cell, cell);
        if (spell is null || !known || spell.ApCost > me.Ap || distance < spell.MinRange || distance > ReachOf(me, spell))
        {
            if (spell is not null) await player.Connection.SendAsync(new GameActionFightNoSpellCastMessage { SpellLevelId = (uint)spell.Id });
            return;
        }
        await CastAsync(me, spell, cell);
        // The results wait until a client has played this cast (its acknowledgement), or a few seconds at most.
        if (Decided) EndLater(TimeSpan.FromSeconds(4));
        else if (_endsTurn || !me.Alive) await EndTurnAsync();
    }

    /// <summary>How far a spell goes from this fighter: its range, with the fighter's own where the spell takes it.</summary>
    private static int ReachOf(Dofus2Fighter fighter, Dofus2SpellLevel spell) =>
        spell.RangeBoosts ? Math.Max(spell.MinRange, spell.Range + Stat(fighter, "range")) : spell.Range;

    private bool TeamDown(int team) => _fighters.Where(f => f.Team == team).All(f => !f.Alive);

    private bool Decided => TeamDown(0) || TeamDown(1);

    private void EndLater(TimeSpan atMost)
    {
        _phase = Phase.Ending;
        _ = Task.Delay(atMost).ContinueWith(async _ =>
        {
            await _lock.WaitAsync();
            try { await EndedAsync(); }
            finally { _lock.Release(); }
        });
    }

    private int NextAction() => _action = (_action + 1) % 128;

    // ----- the turns the server plays -------------------------------------------------------------------------

    /// <summary>
    /// A monster walks to the nearest enemy and punches it while it has the AP; a simulated Kolizeum character walks
    /// until one of its class's damaging spells reaches, and casts the strongest ones it can afford. A player who
    /// left passes.
    /// </summary>
    private async Task AiTurnAsync(Dofus2Fighter fighter)
    {
        if (fighter.Player is not null) return;
        var target = _fighters.Where(f => f.Alive && f.Team != fighter.Team)
            .OrderBy(f => Dofus2Maps.Distance(fighter.Cell, f.Cell)).ThenBy(f => f.Life).FirstOrDefault();
        if (target is null) return;

        var spells = fighter.Bot is { } bot
            ? bot.Spells.Select(id => Dofus2Spells.Level(id, 1)).OfType<Dofus2SpellLevel>()
                .Where(s => s.Damages.Count > 0 && s.ApCost <= fighter.MaxAp)
                .OrderByDescending(s => s.Damages.Sum(d => d.Min + d.Max) / (double)Math.Max(1, s.ApCost)).ToList()
            : [];
        var punch = Dofus2Spells.Level(Dofus2Spells.Punch, Math.Clamp(fighter.Kind is null ? 1 : fighter.Grade, 1, 5));
        if (punch is not null) spells.Add(punch);
        int reach = spells.Count == 0 ? 1 : Math.Max(1, spells.Max(s => s.Range));

        if (Dofus2Maps.Distance(fighter.Cell, target.Cell) > reach && fighter.Mp > 0)
        {
            var path = PathToward(fighter.Cell, target.Cell, fighter.Mp, reach);
            if (path.Count > 1)
            {
                var keys = new List<uint>();
                for (int i = 0; i < path.Count; i++)
                {
                    int dir = i + 1 < path.Count ? Dofus2Maps.Direction(path[i], path[i + 1]) : Dofus2Maps.Direction(path[i - 1], path[i]);
                    keys.Add((uint)(dir << 12 | path[i]));
                }
                await SendMoveAsync(fighter, keys, path[^1], path.Count - 1);
            }
        }
        for (int casts = 0; casts < 6 && target.Alive && fighter.Alive && !_endsTurn && !Decided; casts++)
        {
            var spell = spells.FirstOrDefault(s => s.ApCost <= fighter.Ap && Aim(fighter, s, target) >= 0);
            if (spell is null) break;
            await CastAsync(fighter, spell, Aim(fighter, spell, target));
        }
    }

    /// <summary>The shortest walk (no diagonals, around fighters and holes) to within <paramref name="within"/> of the target.</summary>
    private List<int> PathToward(int from, int target, int maxSteps, int within)
    {
        var previous = new Dictionary<int, int> { [from] = -1 };
        var depth = new Dictionary<int, int> { [from] = 0 };
        var queue = new Queue<int>();
        queue.Enqueue(from);
        int best = from, bestDistance = Dofus2Maps.Distance(from, target);
        while (queue.Count > 0)
        {
            int cell = queue.Dequeue();
            int distance = Dofus2Maps.Distance(cell, target);
            if (distance < bestDistance) (best, bestDistance) = (cell, distance);
            if (distance <= within) { best = cell; break; }
            if (depth[cell] >= maxSteps) continue;
            var (x, y) = Dofus2Maps.Point(cell);
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int next = Dofus2Maps.CellAt(x + dx, y + dy);
                if (next < 0 || previous.ContainsKey(next) || !Free(next)) continue;
                previous[next] = cell;
                depth[next] = depth[cell] + 1;
                queue.Enqueue(next);
            }
        }
        var path = new List<int>();
        for (int c = best; c >= 0; c = previous[c]) path.Add(c);
        path.Reverse();
        return path;
    }

    // ----- the end --------------------------------------------------------------------------------------------

    private async Task<bool> EndedAsync()
    {
        if (_phase == Phase.Ended) return true;
        if (!Decided) return false;
        _phase = Phase.Ended;
        int winners = TeamDown(1) ? 0 : 1;

        // Kolizeum ratings move on each team's average, taken before anybody's changes.
        double[] averages = Averages();

        var outcomes = new Dictionary<int, (long Experience, int Levels, Dictionary<int, int> Loot)>();
        foreach (var human in Humans.Where(h => !h.Abandoned))
        {
            var player = human.Player!;
            bool won = human.Team == winners;
            long experience = 0;
            int levels = 0;
            Dictionary<int, int> loot;
            if (Arena)
            {
                Dofus2Arena.Finish(player, won, averages[human.Team], averages[1 - human.Team]);
                player.Life = _lifeBefore.GetValueOrDefault(human.Id, player.Life);
                loot = Dofus2Arena.Loot(won);
            }
            else if (Duel)
            {
                player.Life = _lifeBefore.GetValueOrDefault(human.Id, player.Life);
                loot = [];
            }
            else
            {
                player.Life = human.Alive ? human.Life : 1;
                // A win gives the monsters' experience (their grade's, from the client's data), raised by wisdom.
                experience = won
                    ? _fighters.Where(f => f.Kind is not null).Sum(f => Dofus2Monsters.GradeOf(f.Kind!, f.Grade).Experience)
                      * (100 + Math.Max(0, player.Total("wisdom"))) / 100
                    : 0;
                levels = Dofus2World.AddExperience(player, experience);
                loot = won ? Dofus2Inventory.Roll(player, _fighters.Where(f => f.Kind is not null).Select(f => (f.Kind!.Id, f.Grade))) : [];
            }
            outcomes[human.Id] = (experience, levels, loot);
        }

        var end = new GameFightEndMessage
        {
            Duration = (uint)(DateTime.UtcNow - _started).TotalMilliseconds, AgeBonus = 0, LootShareLimitMalus = 0,
            Results = Results(winners, outcomes),
        };
        foreach (var human in Humans.Where(h => !h.Abandoned))
        {
            var player = human.Player!;
            var (experience, levels, loot) = outcomes[human.Id];
            Dofus2Log.Info(Tag, $"{player.Character.Name} {(human.Team == winners ? "wins" : "loses")} on {_mapId} after {_round} rounds, +{experience} xp"
                                + (loot.Count > 0 ? ", loot " + string.Join(' ', loot.Select(l => $"{l.Key}x{l.Value}")) : ""));
            if (human.Gone)
            {
                foreach (var (gid, quantity) in loot) Dofus2Items.Give(player.Character.Id, player.Inventory, gid, quantity);
                continue;
            }
            player.Fight = null;
            bool lesson = human.Team == winners && !Arena && !Duel && Dofus2Tutorial.FoeOn(_mapId) is not null;
            if (lesson) Dofus2Tutorial.MoveAfterWin(player, _mapId);
            await player.Connection.SendAsync(
                end,
                new GameContextDestroyMessage(),
                new GameContextCreateMessage { Context = GameContextEnum.ROLE_PLAY },
                // Back on the map it was on: a Kolizeum fight is fought somewhere else.
                new CurrentMapMessage { MapId = (uint)player.MapId, MapKey = Dofus2World.MapKey },
                // The client spent AP and MP on its own side during the fight: the sheet comes back full.
                Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
            foreach (var (gid, quantity) in loot) await Dofus2Inventory.GiveAsync(player, gid, quantity);
            await Dofus2Parties.ShowLifeAsync(player);
            if (Arena) await player.Connection.SendAsync(Dofus2Arena.InfosOf(player));
            if (levels > 0) await Dofus2World.ShowLevelUpAsync(player, levels);
            if (lesson) await Dofus2Tutorial.WonAsync(player, _mapId);
            // A won dungeon room leads on to the next room, the last one out.
            if (!Arena && !Duel && human.Team == winners && Dofus2Dungeons.IsRoom(_mapId))
                Dofus2Dungeons.MoveOnLater(player, _mapId);
        }
        return true;
    }

    /// <summary>The results window's lines: who won, and what each player got.</summary>
    private List<FightResultListEntry> Results(int winners, Dictionary<int, (long Experience, int Levels, Dictionary<int, int> Loot)> outcomes)
    {
        var results = new List<FightResultListEntry>();
        foreach (var f in _fighters)
        {
            uint outcome = (uint)(f.Team == winners ? 2 : 0);
            if (f.Kind is not null)
            {
                results.Add(new FightResultFighterListEntry { Outcome = outcome, Rewards = new FightLoot(), Id = f.Id, Alive = f.Alive });
                continue;
            }
            var entry = new FightResultPlayerListEntry
            {
                Outcome = outcome, Id = f.Id, Alive = f.Alive, Level = (uint)Math.Clamp(f.Player?.Level ?? f.Level, 1, 200),
                Rewards = new FightLoot(),
            };
            if (f.Player is { } player && outcomes.TryGetValue(f.Id, out var o))
            {
                // The loot as the results window lists it: item, quantity, item, quantity...
                entry.Rewards = new FightLoot { Objects = o.Loot.SelectMany(l => new[] { (uint)l.Key, (uint)l.Value }).ToList() };
                if (_fightType == FightTypePvM)
                {
                    int level = player.Level;
                    entry.Additional.Add(new FightResultExperienceData
                    {
                        Experience = player.Progress.Experience, ShowExperience = true,
                        ExperienceLevelFloor = Dofus2Experience.Floor(level), ShowExperienceLevelFloor = true,
                        ExperienceNextLevelFloor = Dofus2Experience.NextFloor(level), ShowExperienceNextLevelFloor = true,
                        ExperienceFightDelta = (int)Math.Min(o.Experience, int.MaxValue), ShowExperienceFightDelta = true,
                    });
                }
            }
            results.Add(entry);
        }
        return results;
    }

    // ----- placement cells ------------------------------------------------------------------------------------

    /// <summary>
    /// The map's own red and blue cells when it draws them; otherwise eight cells for each side, the challengers'
    /// around a cell and the defenders' five to nine cells off.
    /// </summary>
    private static (List<int> Challengers, List<int> Defenders) PlacementCells(long mapId, int around)
    {
        var (red, blue) = Dofus2Maps.PlacementCells(mapId);
        red = red.Where(c => Dofus2Maps.IsWalkableInFight(mapId, c)).ToList();
        blue = blue.Where(c => Dofus2Maps.IsWalkableInFight(mapId, c)).ToList();
        if (red.Count > 0 && blue.Count > 0) return (red, blue);
        var walkable = Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkableInFight(mapId, c)).ToList();
        var challengers = walkable.OrderBy(c => Dofus2Maps.Distance(c, around)).ThenBy(c => c).Take(8).ToList();
        var defenders = walkable.Where(c => !challengers.Contains(c))
            .Select(c => (Cell: c, Distance: Dofus2Maps.Distance(c, around)))
            .Where(c => c.Distance is >= 5 and <= 9)
            .OrderBy(c => c.Distance).ThenBy(c => c.Cell).Select(c => c.Cell).Take(8).ToList();
        if (defenders.Count == 0)
            defenders = walkable.Where(c => !challengers.Contains(c)).OrderByDescending(c => Dofus2Maps.Distance(c, around)).Take(8).ToList();
        return (challengers, defenders);
    }
}
