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
    private int _cell;
    public int Cell { get => CarriedBy?.Cell ?? _cell; set => _cell = value; }
    public int Direction { get; set; } = 1;
    public int Life { get; set; }
    /// <summary>Life the end of a vitality bonus would have taken below one, which the clients took: told them at the next turn.</summary>
    public int Forgiven { get; set; }
    /// <summary>The maxima and resistances count what spells give and take while they last.</summary>
    public int MaxLife { get => Math.Max(1, _maxLife + Bonus("vitality") - Eroded); init => _maxLife = value; }
    public int Ap { get; set; }
    public int MaxAp { get => Math.Max(0, _maxAp + Bonus("ap")); init => _maxAp = value; }
    public int Mp { get; set; }
    public int MaxMp { get => Math.Max(0, _maxMp + Bonus("mp")); init => _maxMp = value; }
    public bool Alive => Life > 0;
    public Dofus2Player? Player { get; set; }
    public Dofus2ArenaBot? Bot { get; init; }
    public Dofus2MonsterKind? Kind { get; init; }
    public int Grade { get; init; }

    /// <summary>What a monster hits with besides its spells, in hundredths: nothing, but where the operator wants them hard.</summary>
    public int Power { get; init; }

    /// <summary>A guild's collector fighting as a monster of its own: the client names it by these.</summary>
    public (uint First, uint Last)? CollectorNames { get; init; }
    public (int Neutral, int Earth, int Water, int Air, int Fire) Resist
    {
        get
        {
            int all = Bonus("allResist");
            // A copy is born with its caster's, items and all.
            var gear = Player?.Gear;
            int Of(int own, string stat) => own + (gear?.GetValueOrDefault(stat) ?? 0) + Bonus(stat) + all;
            return (Of(_resist.Neutral, "neutralResist"), Of(_resist.Earth, "earthResist"), Of(_resist.Water, "waterResist"),
                    Of(_resist.Air, "airResist"), Of(_resist.Fire, "fireResist"));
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
        NeutralElementReduction = Stat("neutralReduction"),
        EarthElementReduction = Stat("earthReduction"),
        WaterElementReduction = Stat("waterReduction"),
        AirElementReduction = Stat("airReduction"),
        FireElementReduction = Stat("fireReduction"),
        CriticalDamageFixedResist = Stat("criticalResist"),
        PushDamageFixedResist = Stat("pushResist"),
        DodgePALostProbability = (uint)ApDodge,
        DodgePMLostProbability = (uint)MpDodge,
        // The client foresees the tackles on the path it draws, by these.
        TackleEvade = (uint)TackleEvade,
        TackleBlock = (uint)TackleBlock,
        InvisibilityState = Visibility,
        Summoner = Summoner?.Id ?? 0,
        Summoned = Summoner is not null,
    };

    public GameFightFighterInformations Informations() => Kind is null
        ? new GameFightCharacterInformations
        {
            ContextualId = Id, Look = CurrentLook, Disposition = Disposition,
            TeamId = (uint)Team, Alive = Alive, Stats = Stats(),
            Name = Original.Player?.Character.Name ?? Original.Bot!.Name, Level = (uint)Level,
            AlignmentInfos = Original.Player is { } sworn ? Dofus2Alignment.Of(sworn) : new ActorAlignmentInformations(),
            Breed = Original.Player?.Character.Breed ?? Original.Bot!.Breed,
        }
        : CollectorNames is { } names ? new GameFightTaxCollectorInformations
        {
            ContextualId = Id, Look = CurrentLook, Disposition = Disposition,
            TeamId = (uint)Team, Alive = Alive, Stats = Stats(),
            FirstNameId = names.First, LastNameId = names.Last, Level = (uint)Level,
        }
        : new GameFightMonsterInformations
        {
            ContextualId = Id, Look = CurrentLook, Disposition = Disposition,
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
    private const int FightTypeChallenge = 0, FightTypeAggression = 1, FightTypePvM = 4, FightTypeArena = 7;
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

    /// <summary>An assault between characters of the sides: its honour is counted, and the life lost stays lost.</summary>
    private bool Aggression => _fightType == FightTypeAggression;
    private IEnumerable<Dofus2Fighter> Humans => _fighters.Where(f => f.Player is not null);
    private IEnumerable<Dofus2Fighter> Present => Humans.Where(h => !h.Gone && _joined.Contains(h.Id));

    private Dofus2Fight(long mapId, int fightType, int around)
    {
        _mapId = mapId;
        _fightType = fightType;
        (_challengerCells, _defenderCells) = PlacementCells(mapId, around);
    }

    /// <summary>A fight with these fighters where they stand, its turns not yet started.</summary>
    internal static Dofus2Fight Of(long mapId, params Dofus2Fighter[] fighters)
    {
        var fight = new Dofus2Fight(mapId, FightTypePvM, fighters[0].Cell);
        fight._fighters.AddRange(fighters);
        return fight;
    }

    private Dofus2Fighter FighterOf(Dofus2Player player) => _fighters.First(f => f.Player == player);

    private int FreeCell(int team)
    {
        var cells = team == 0 ? _challengerCells : _defenderCells;
        return cells.FirstOrDefault(c => _fighters.All(f => !f.Alive || f.Cell != c), cells[0]);
    }

    private void AddPlayer(Dofus2Player player, int team, bool fullLife)
    {
        int cell = FreeCell(team);
        Dofus2Transformations.FightStarts(player);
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

    /// <summary>To every player there, and to whoever watches; then what the challenges had to say of it.</summary>
    private async Task SendAsync(params NetworkMessage[] messages)
    {
        await Task.WhenAll(Present.Select(h => h.Player!.Connection.SendAsync(ToSide(h.Team, messages)))
            .Concat(Watching.Select(w => w.Connection.SendAsync(messages))).ToList());
        await TellNewsAsync();
    }

    // ----- entering -------------------------------------------------------------------------------------------

    /// <summary>The player walked onto a group: the fight starts, the group leaves the map.</summary>
    public static async Task StartAsync(Dofus2Player player, Dofus2MonsterGroup group)
    {
        if (player.Fight is not null || Dofus2Souls.IsDead(player) || !group.OpenTo(player) || !Dofus2Monsters.Take(group)) return;
        var fight = new Dofus2Fight(player.MapId, FightTypePvM, player.CellId) { _group = group };
        fight.AddPlayer(player, 0, fullLife: false);
        // A dungeon room fights with as many of its monsters as the party calls for, and never more than have a cell.
        var monsters = Dofus2Dungeons.IsRoom(player.MapId)
            ? group.Monsters.Take(Math.Min(Dofus2Dungeons.GroupSize(player.MapId, 1, group.Monsters.Count), fight._defenderCells.Count)).ToList()
            : group.Monsters;
        foreach (var (kind, grade) in monsters) fight.AddMonster(kind, grade);
        foreach (var (kind, grade) in group.Allies) fight.AddMonster(kind, grade, team: 0);
        player.Fight = fight;
        await Dofus2World.LeaveMapForFightAsync(player, group);
        Dofus2Log.Info(Tag, $"character {player.Character.Id} attacks {string.Join(", ", monsters.Select(m => $"{m.Kind.Id}/{m.Grade}"))} on {player.MapId}");
        if (Dofus2Tutorial.FoeOn(player.MapId) is null)
        {
            await fight.OpenAsync(player.CellId, group.CellId);
            fight.BeginAfterPlacement();
        }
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
        fight.BeginAfterPlacement();
    }

    /// <summary>
    /// One character has assaulted another: a fight on that map between the two, for their honour, that starts by
    /// itself once the placement time is over. What it costs in life stays lost.
    /// </summary>
    public static async Task StartAggressionAsync(Dofus2Player source, Dofus2Player target)
    {
        if (source.Fight is not null || target.Fight is not null) return;
        var fight = new Dofus2Fight(source.MapId, FightTypeAggression, source.CellId);
        fight.AddPlayer(source, 0, fullLife: false);
        fight.AddPlayer(target, 1, fullLife: false);
        source.Fight = fight;
        target.Fight = fight;
        Dofus2Log.Info(Tag, $"character {source.Character.Id} assaults character {target.Character.Id} on {source.MapId}");
        fight.BeginAfterPlacement();
        foreach (var player in new[] { source, target }) Dofus2World.LeaveMapForArena(player);
        await fight.OpenAsync(source.CellId, target.CellId);
        foreach (var player in new[] { source, target }) await fight.BringInAsync(player);
    }

    /// <summary>The fight begins when the placement time is over, ready or not.</summary>
    private void BeginAfterPlacement()
    {
        _placementEnds = DateTime.UtcNow + PlacementTime;
        Later(PlacementTime, () => _phase == Phase.Placement ? BeginAsync() : Task.CompletedTask);
    }

    /// <summary>Something the fight does after a time. Nobody waits for it, so what goes wrong in it is told here.</summary>
    private void Later(TimeSpan time, Func<Task> what)
    {
        _ = Task.Delay(time).ContinueWith(async _ =>
        {
            await _lock.WaitAsync();
            try { await what(); }
            catch (Exception e) { Dofus2Log.Warn(Tag, $"the fight on {_mapId} failed in round {_round}: {e}"); }
            finally { _lock.Release(); }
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
        Dofus2Log.Info(Tag, $"character {source.Character.Id} and character {target.Character.Id} start a challenge on {source.MapId}");
        foreach (var player in new[] { source, target }) Dofus2World.LeaveMapForArena(player);
        await fight.OpenAsync(source.CellId, target.CellId);
        foreach (var player in new[] { source, target }) await fight.BringInAsync(player);
    }

    private async Task BringInAsync(Dofus2Player player)
    {
        await Dofus2Social.FightBeginsAsync(player);
        await player.Connection.SendAsync(
            new GameContextDestroyMessage(),
            new GameContextCreateMessage { Context = GameContextEnum.FIGHT },
            new GameFightStartingMessage { FightType = (uint)_fightType },
            new CurrentMapMessage { MapId = (uint)_mapId, MapKey = Dofus2World.MapKey });
    }

    /// <summary>The players that hear what is said in the fight, with their team.</summary>
    internal async Task<List<(Dofus2Player Player, int Team)>> ListenersAsync()
    {
        await _lock.WaitAsync();
        try { return Present.Select(h => (h.Player!, h.Team)).ToList(); }
        finally { _lock.Release(); }
    }

    internal bool IsArena => Arena;

    public async Task HandleAsync(Dofus2Player player, NetworkMessage message)
    {
        if (IsSpectator(player))
        {
            await HandleSpectatorAsync(player, message);
            return;
        }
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
                case GameFightOptionToggleMessage toggle:
                    await ToggleAsync(me, (int)toggle.Option);
                    break;
                case GameContextKickMessage kick:
                    await KickAsync(me, kick.TargetId);
                    break;
                case ShowCellRequestMessage show:
                    await ShowCellAsync(me, (int)show.CellId);
                    break;
                case ChallengeTargetsListRequestMessage targets:
                    await ShowTargetsAsync(player, (int)targets.ChallengeId);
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
            if (_phase is Phase.Ending or Phase.Ended || IsSpectator(player)) return;
            var me = FighterOf(player);
            var deaths = new List<NetworkMessage>();
            foreach (var foe in _fighters.Where(f => f.Team != me.Team && f.Alive))
            {
                foe.Life = 0;
                Forget(foe);
                deaths.Add(new GameActionFightDeathMessage { ActionId = 103, SourceId = me.Id, TargetId = foe.Id });
            }
            await SequenceAsync(me, deaths);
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
            bool early = _phase == Phase.Placement;
            // Once a side has won, going while the last blow is still being shown changes nothing.
            if (me.Alive && !Decided)
            {
                me.Life = 0;
                var messages = new List<NetworkMessage>();
                Died(me, me, messages);
                // The client only takes a death inside a sequence, and before the fight begins it takes none.
                await (early ? SendAsync([.. messages]) : SequenceAsync(me, messages));
                // Whoever it carried may have been let down on a trap.
                if (!early) await SpringAsync();
            }
            if (early && !Decided) await LeftEarlyAsync(me);
            if (Decided) await EndedAsync();
            else if (_phase == Phase.Turn && _fighters[_turn] == me) await EndTurnAsync();
            else if (_phase == Phase.WaitingReady && _waitingReady.Remove(me.Id) && _waitingReady.Count == 0) await NextTurnAsync();
            else if (_phase == Phase.Placement && !_holding && Present.Any() && Present.All(h => _ready.Contains(h.Id))) await BeginAsync();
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
            // With others left on its side the fight is not lost yet, and neither is its honour.
            if (Main.All(f => f == me || f.Team != me.Team || !f.Alive)) SettleHonour(1 - me.Team);
        }
        finally { _lock.Release(); }
        await LeaveAsync(player);
        List<FightResultListEntry> results;
        await _lock.WaitAsync();
        try { results = Results(1 - me.Team, []); }
        finally { _lock.Release(); }

        if (Arena) Dofus2Arena.Finish(player, false, averages[me.Team], averages[1 - me.Team]);
        player.Life = Arena || Duel ? _lifeBefore.GetValueOrDefault(me.Id, player.Life) : 1;
        Dofus2Log.Info(Tag, $"character {player.Character.Id} gives up the fight on {_mapId} in round {_round}");
        await player.Connection.SendAsync(
            new GameFightEndMessage
            {
                Duration = (uint)(DateTime.UtcNow - _started).TotalMilliseconds, AgeBonus = 0, LootShareLimitMalus = 0,
                Results = results,
            },
            new GameContextDestroyMessage(),
            new GameContextCreateMessage { Context = GameContextEnum.ROLE_PLAY },
            new CurrentMapMessage { MapId = (uint)player.MapId, MapKey = Dofus2World.MapKey },
            Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        await Dofus2Parties.ShowLifeAsync(player);
        if (Arena) await player.Connection.SendAsync(Dofus2Arena.InfosOf(player));
        if (Aggression || _guardian is not null) await TellHonourAsync(player);
        // The ending passes over who gave up, and the client warned that it loses the fight: it pays for the defeat here.
        if (Hunt && Dofus2Tutorial.FoeOn(_mapId) is null) await Dofus2Souls.DefeatedAsync(player, there: true);
        // A quest that asks for a defeat takes this one too.
        if (Hunt) await Dofus2AlignFights.OverAsync(player, _group, [], won: false);
    }

    /// <summary>Each team's average Kolizeum rating.</summary>
    private double[] Averages() => [.. new[] { 0, 1 }.Select(t => Main.Where(f => f.Team == t)
        .Average(f => f.Player is { } p ? Dofus2Arena.RatingOf(p) : Managers.KoliseoLadder.StartingRating(f.Level)))];

    private async Task JoinAsync(Dofus2Fighter me)
    {
        if (_phase != Phase.Placement)
        {
            await ResumeAsync(me);
            return;
        }
        _joined.Add(me.Id);
        var messages = new List<NetworkMessage>
        {
            new GameFightJoinMessage
            {
                CanBeCancelled = false, CanSayReady = true, IsSpectator = false, IsFightStarted = false,
                TimeMaxBeforeFightStart = TimeBeforeStart, FightType = (uint)_fightType,
            },
            new GameFightPlacementPossiblePositionsMessage
            {
                PositionsForChallengers = _challengerCells.Select(c => (uint)c).ToList(),
                PositionsForDefenders = _defenderCells.Select(c => (uint)c).ToList(),
                TeamNumber = (uint)me.Team,
            },
        };
        messages.AddRange(_fighters.Where(f => !_leftEarly.Contains(f)).Select(f => (NetworkMessage)new GameFightShowFighterMessage { Informations = f.Informations() }));
        messages.AddRange(_ready.Select(id => (NetworkMessage)new GameFightHumanReadyStateMessage { CharacterId = (uint)id, IsReady = true }));
        if (Id != 0)
        {
            messages.Add(new GameFightUpdateTeamMessage { FightId = (uint)Id, Team = TeamOf(me.Team) });
            for (int option = Secret; option <= Help; option++)
                if (_options[me.Team, option])
                    messages.Add(new GameFightOptionStateUpdateMessage { FightId = (uint)Id, TeamId = (uint)me.Team, Option = (uint)option, State = true });
        }
        await me.Player!.Connection.SendAsync([.. messages]);
    }

    private async Task PlaceAsync(Dofus2Fighter me, int cell)
    {
        var cells = me.Team == 0 ? _challengerCells : _defenderCells;
        if (!cells.Contains(cell) || _fighters.Any(f => f != me && f.Alive && f.Cell == cell))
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
        if (!_holding && Humans.Where(h => !h.Gone).All(h => _ready.Contains(h.Id))) await BeginAsync();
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
        _begun = DateTime.UtcNow;
        // Whoever left while it was being prepared is in nobody's way.
        _fighters.RemoveAll(f => _leftEarly.Contains(f));
        OrderByInitiative();
        await RemoveSwordsAsync();
        DrawChallenges();
        await SendAsync(
            new GameFightStartMessage(),
            TurnList(),
            new GameFightSynchronizeMessage { Fighters = _fighters.Select(f => f.Informations()).ToList() });
        _turn = -1;
        await StartSpellsAsync();
        await NextTurnAsync();
    }

    // ----- turns ----------------------------------------------------------------------------------------------

    /// <summary>The round after which a fight that no player is in any more is called off.</summary>
    private const int LastRound = 100;

    /// <summary>Nobody is there to finish it: the side with less of its life left falls.</summary>
    private void CallOff()
    {
        double Left(int team) => Main.Where(f => f.Team == team).Sum(f => (double)Math.Max(0, f.Life)) / Math.Max(1, Main.Where(f => f.Team == team).Sum(f => f.MaxLife));
        int falls = Left(0) < Left(1) ? 0 : 1;
        Dofus2Log.Info(Tag, $"the fight on {_mapId} is called off after {_round - 1} rounds without a player");
        foreach (var fighter in _fighters.Where(f => f.Team == falls)) fighter.Life = 0;
    }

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
                if (_round > LastRound && !Present.Any())
                {
                    CallOff();
                    await EndedAsync();
                    return;
                }
            }
        } while (!_fighters[_turn].Alive || _fighters[_turn].Still);

        var fighter = _fighters[_turn];
        _endsTurn = false;
        fighter.Punished.Clear();
        fighter.StartTurn();
        GrowCombos(BombsOf(fighter));
        fighter.TurnCell = fighter.Cell;
        TurnStarted(fighter);
        // The clients count the lasting effects down by themselves when the turn starts, as this does.
        var over = CountDown(fighter);
        fighter.Ap = fighter.MaxAp;
        fighter.Mp = fighter.MaxMp;
        over.AddRange(CountDownMarks(fighter));
        _turnNumber++;
        _phase = Phase.Turn;
        if (fighter.Player is { } player && !fighter.Gone && !fighter.Away)
        {
            if (Dofus2Log.Verbose) Dofus2Log.Info(Tag, $"turn of actor {fighter.Id} with {fighter.Ap} AP");
            await SendAsync([new GameFightTurnStartMessage { Id = fighter.Id, WaitTime = (uint)(TurnTime.TotalSeconds * 10) }, .. over]);
            await LastingAsync(fighter);
            // After the start: whatever ran out is off the client's own sheet by then.
            await player.Connection.SendAsync(SheetOf(fighter));
            if (await PassesAsync(fighter)) return;
            EndTurnAfter(TurnTime);
            return;
        }
        await SendAsync([new GameFightTurnStartMessage { Id = fighter.Id, WaitTime = 0 }, .. over]);
        await LastingAsync(fighter);
        if (await PassesAsync(fighter)) return;
        if (fighter.Away)
        {
            await AwayTurnAsync(fighter);
            return;
        }
        try { await AiTurnAsync(fighter); }
        catch (Exception e) { Dofus2Log.Warn(Tag, $"the turn of {fighter.Kind?.Id ?? fighter.Id} on {_mapId} failed: {e}"); }
        if (Decided)
        {
            // No acknowledgement comes for the server's own actions: give the clients time to play the last one.
            EndLater(TimeSpan.FromSeconds(2));
            return;
        }
        await EndTurnAsync();
    }

    /// <summary>What lasts on the fighter, and what lies under it, as its turn starts.</summary>
    private Task LastingAsync(Dofus2Fighter fighter) => EffectsAsync(fighter, async () =>
    {
        await EachTurnAsync(fighter);
        await GlyphsAsync(fighter, LayGlyph);
        await TellKamasAsync();
    });

    /// <summary>An effect that fails as a turn starts or ends is written down: the turns go on without it.</summary>
    private async Task EffectsAsync(Dofus2Fighter fighter, Func<Task> effects)
    {
        try { await effects(); }
        catch (Exception e) { Dofus2Log.Warn(Tag, $"the lasting effects of {fighter.Id} on {_mapId} failed in round {_round}: {e}"); }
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
        if (fighter.Alive)
        {
            await EffectsAsync(fighter, async () =>
            {
                await GlyphsAsync(fighter, LayEndGlyph);
                await FusesAsync(fighter);
                await LastEffectsAsync(fighter);
                await TellKamasAsync();
            });
            if (Decided)
            {
                EndLater(TimeSpan.FromSeconds(4));
                return;
            }
        }
        TurnOver(fighter);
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
            // With nobody left to answer, one turn would call the next one ever deeper on the same stack.
            await Task.Yield();
            await NextTurnAsync();
            return;
        }
        // A client that does not answer does not hold the others.
        Later(ReadyTime, () => _turnNumber == turnNumber && _phase == Phase.WaitingReady ? NextTurnAsync() : Task.CompletedTask);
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
        bool straight = cells.Zip(cells.Skip(1)).All(s => Dofus2Maps.Point(s.First) is var (x, y) && Dofus2Maps.Point(s.Second) is var (toX, toY)
            && (x == toX || y == toY));
        // Somebody unseen may stand there: the client could not know, and it only stops the walk.
        if (steps == 0 || !straight || steps > me.Mp || !Free(end) && At(end) is not { Visibility: not 3 })
        {
            await me.Player!.Connection.SendAsync(new GameMapNoMovementMessage());
            return;
        }
        await SendMoveAsync(me, move.KeyMovements, end, steps);
        // A trap on the way may have robbed somebody, or ended the turn.
        await TellKamasAsync();
        if (Decided) EndLater(TimeSpan.FromSeconds(4));
        else if (_endsTurn || !me.Alive) await EndTurnAsync();
    }

    internal async Task SendMoveAsync(Dofus2Fighter fighter, List<uint> keys, int end, int steps)
    {
        // A trap, somebody unseen or whoever holds it on the way: it stops there, and pays for no more.
        var path = UpToObstacle(UpToTrap([.. keys.Select(k => (int)(k & 0xFFF))], fighter), out var unseen);
        var (left, holds) = HoldsOn(fighter, path);
        if (left < path.Count - 1) (path, unseen) = (path[..(left + 1)], null);
        end = path[^1];
        steps = path.Count - 1;
        var messages = new List<NetworkMessage> { new SequenceStartMessage { SequenceType = 5, AuthorId = fighter.Id } };
        fighter.Ap -= holds.Sum(h => h.Ap);
        fighter.Mp -= holds.Sum(h => h.Mp) + steps;
        if (fighter.CarriedBy is not null && steps > 0)
        {
            // It gets off its carrier onto the first cell of its way, and walks the rest.
            messages.AddRange(WalkOf(fighter, path[..1], 0, [.. holds.Where(h => h.Step == 0)]));
            Drop(fighter, path[1], messages);
            messages.AddRange(WalkOf(fighter, path, 1, [.. holds.Where(h => h.Step > 0)]));
        }
        else messages.AddRange(WalkOf(fighter, path, 0, holds));
        // Its client waits for an answer to the walk it asked for.
        if (steps == 0 && fighter.Player is { } waiting) await waiting.Connection.SendAsync(new GameMapNoMovementMessage());
        if (steps > 0)
        {
            fighter.Cell = end;
            fighter.Direction = Dofus2Maps.Direction(path[^2], end);
            _moved.Add(fighter);
            Walked(fighter, steps);
            messages.Add(new GameActionFightPointsVariationMessage { ActionId = 129, SourceId = fighter.Id, TargetId = fighter.Id, Delta = -steps });
        }
        messages.Add(new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = fighter.Id, SequenceType = 5 });
        await SendAsync([.. messages]);
        // "An invisible force stops you."
        if (unseen is not null && fighter.Player is { } stopped)
            await stopped.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 161, Parameters = [] });
        var paid = new List<NetworkMessage>();
        Spent(fighter, OnMpSpent, steps, paid);
        Left(fighter, path, paid);
        if (paid.Count > 0) await SequenceAsync(fighter, paid);
        await SpringAsync();
    }

    /// <summary>A path cell by cell, as the keys of a movement; nothing for a single cell.</summary>
    private static List<uint> Keys(List<int> path) => path.Count < 2 ? []
        : [.. path.Select((c, i) => (uint)(Dofus2Maps.Direction(path[Math.Min(i, path.Count - 2)], path[Math.Min(i, path.Count - 2) + 1]) << 12 | c))];

    private bool Free(int cell) =>
        Dofus2Maps.IsWalkableInFight(_mapId, cell) && !_fighters.Any(f => f.Alive && f.Cell == cell);

    // ----- spells ---------------------------------------------------------------------------------------------

    /// <summary>A player's cast follows the rules the monsters' do, and nobody aims at a cell nobody can stand on.</summary>
    internal bool CanCast(Dofus2Fighter me, Dofus2SpellLevel spell, int cell) =>
        WhyNot(me, spell, cell) is null;

    /// <summary>The rule that refuses a cast, in a word for the log, or null when nothing does.</summary>
    internal string? WhyNot(Dofus2Fighter me, Dofus2SpellLevel spell, int cell) =>
        !Dofus2Maps.IsWalkableInFight(_mapId, cell) ? "cell"
        : spell.ApCost > me.Ap ? "action points"
        : !me.StatesAllow(spell) ? "states"
        : !me.Ready(spell) ? "cooldown"
        : !me.ReadyOn(spell, At(cell)) ? "casts per target"
        : !HasSlotFor(me, spell) ? "summon slots"
        : !CanAim(me, spell, me.Cell, cell) ? "aim"
        : null;

    private async Task CastAsync(Dofus2Fighter me, int spellId, int cell)
    {
        var player = me.Player!;
        var spell = spellId == Dofus2Spells.Punch ? Dofus2Weapons.BlowOf(player) : player.SpellOf(spellId);
        bool known = spellId == Dofus2Spells.Punch || Dofus2Belongings.SpellsOf(player).Contains(spellId);
        string? refusal = spell is null || !known ? "not known" : WhyNotWield(player, spell) ?? WhyNot(me, spell, cell);
        if (Dofus2Log.Verbose) Dofus2Log.Info(Tag, $"actor {me.Id} casts {spellId} on {cell} from {me.Cell}: {refusal ?? "done"}");
        if (spell is null || refusal is not null)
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

    private bool TeamDown(int team) => Main.Where(f => f.Team == team).All(f => !f.Alive)
        || team == 0 && _group is { AlliesMustLive: true } && Main.Any(f => f.Team == 0 && f.Kind is not null && !f.Alive);

    internal IReadOnlyList<Dofus2Fighter> Everybody => _fighters;

    internal bool Decided => TeamDown(0) || TeamDown(1);

    private void EndLater(TimeSpan atMost)
    {
        _phase = Phase.Ending;
        Later(atMost, EndedAsync);
    }

    private int NextAction() => _action = (_action + 1) % 128;

    // ----- the end --------------------------------------------------------------------------------------------

    private async Task<bool> EndedAsync()
    {
        if (_phase == Phase.Ended) return true;
        if (!Decided) return false;
        _phase = Phase.Ended;
        int winners = TeamDown(1) ? 0 : 1;
        // The fight is over from here on: whatever fails below must not keep anybody in it.
        await EndingAsync("its last news", async () =>
        {
            JudgeEnd(winners == 0);
            await TellNewsAsync();
            await TellKamasAsync();
        });
        await EndingAsync("its last sequence", CloseAsync);

        // Kolizeum ratings move on each team's average, taken before anybody's changes.
        double[] averages = Averages();
        await EndingAsync("its honour", () =>
        {
            SettleHonour(winners);
            return Task.CompletedTask;
        });
        if (_guardian is not null && winners == 0)
            await EndingAsync("its spoils", () =>
            {
                _spoils = _guardian.Spoils(Humans.Where(h => h.Team == 0 && !h.Abandoned).Select(h => h.Player!).ToList());
                return Task.CompletedTask;
            });

        var outcomes = new Dictionary<int, (long Experience, int Levels, Dictionary<int, int> Loot)>();
        foreach (var human in Humans.Where(h => !h.Abandoned))
        {
            outcomes[human.Id] = (0, 0, []);
            await EndingAsync($"the prize of actor {human.Id}", () => RewardAsync(human));
        }

        async Task RewardAsync(Dofus2Fighter human)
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
                // A vitality boost ends with the fight, and what it held of the life goes with it.
                player.Life = human.Alive ? Math.Min(human.Life, player.MaxLife) : 1;
                (experience, loot) = won ? await PrizeOf(human) : (0, []);
                levels = Dofus2World.AddExperience(player, experience);
                experience -= Dofus2Estates.Of(player).MountShare;
            }
            outcomes[human.Id] = (experience, levels, loot);
        }
        if (Hunt && winners == 0)
            await EndingAsync("its captures", () => Dofus2Captures.SettleAsync(_mapId, Humans.Where(h => h.Team == 0 && h.Alive && !h.Abandoned).Select(h => new Dofus2Captures.Hunter(h.Player!,
                h.Holds(Dofus2Captures.SoulSeeker), h.Holds(Dofus2Captures.Tamer), outcomes[h.Id].Loot, !h.Gone && !h.Away)), Beaten, _group?.Called == true, Random.Shared));

        if (Aggression)
            await EndingAsync("its bounties", () => Dofus2Bounties.SettleAsync(
                Humans.Where(h => h.Team == winners && !h.Abandoned).Select(h => h.Player!).ToList(),
                Humans.Where(h => h.Team != winners).Select(h => h.Player!).ToList()));

        var end = new GameFightEndMessage
        {
            Duration = (uint)(DateTime.UtcNow - _started).TotalMilliseconds, AgeBonus = 0, LootShareLimitMalus = 0,
            Results = [],
        };
        await EndingAsync("its results", () =>
        {
            end.Results = Results(winners, outcomes);
            return Task.CompletedTask;
        });
        if (Hunt && winners == 0)
            await EndingAsync("the collector's share", async () =>
            {
                if (await Dofus2Guilds.GatherAsync(_mapId, Beaten, ExperienceOf(Beaten)) is { } gathered) end.Results.Add(gathered);
            });
        // What fails for one of them does not leave the others in a fight that is over.
        foreach (var human in Humans.Where(h => !h.Abandoned).ToList())
            await EndingAsync($"the way out of actor {human.Id}", () => SettleAsync(human, human.Team == winners, end, outcomes[human.Id]));
        await EndingAsync("its audience", () => EndWatchingAsync(end));
        if (_guardian is not null) await EndingAsync("its guardian", () => _guardian.OverAsync(defended: winners == 1));
        return true;
    }

    /// <summary>One step of the ending. What fails is told in the log and the ones after it still run.</summary>
    private async Task EndingAsync(string what, Func<Task> step)
    {
        try { await step(); }
        catch (Exception e) { Dofus2Log.Warn(Tag, $"the end of the fight on {_mapId}: {what} failed: {e}"); }
    }

    /// <summary>One of the characters has its results and its prize, and is back on its map.</summary>
    private async Task SettleAsync(Dofus2Fighter human, bool won, GameFightEndMessage end, (long Experience, int Levels, Dictionary<int, int> Loot) outcome)
    {
        var player = human.Player!;
        var (experience, levels, loot) = outcome;
        Dofus2Log.Info(Tag, $"character {player.Character.Id} {(won ? "wins" : "loses")} on {_mapId} after {_round} rounds, +{experience} xp"
                            + (loot.Count > 0 ? ", loot " + string.Join(' ', loot.Select(l => $"{l.Key}x{l.Value}")) : ""));
        long kamas = _spoils.GetValueOrDefault(player.Character.Id).Kamas;
        if (kamas > 0) Dofus2Commerce.Pay(player, kamas);
        bool beaten = Hunt && !won && Dofus2Tutorial.FoeOn(_mapId) is null;
        if (human.Gone || human.Away)
        {
            Awaited.TryRemove(player.Character.Id, out _);
            foreach (var (gid, quantity) in loot) Dofus2Items.Give(player.Character.Id, player.Inventory, gid, quantity);
            if (beaten) await Dofus2Souls.DefeatedAsync(player, there: false);
            Dofus2World.Save(player);
            return;
        }
        player.Fight = null;
        Dofus2JobTrials.FightOver(player, this, won);
        bool lesson = won && Hunt && Dofus2Tutorial.FoeOn(_mapId) is not null;
        if (lesson) Dofus2Tutorial.MoveAfterWin(player, _mapId);
        await player.Connection.SendAsync(
            end,
            new GameContextDestroyMessage(),
            new GameContextCreateMessage { Context = GameContextEnum.ROLE_PLAY },
            // Back on the map it was on: a Kolizeum fight is fought somewhere else.
            new CurrentMapMessage { MapId = (uint)player.MapId, MapKey = Dofus2World.MapKey },
            // The client spent AP and MP on its own side during the fight: the sheet comes back full.
            Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        // The boosts it fought with wear off first: one won here (a bounty's trophy) is for the next fights.
        if (!Arena && !Duel) await Dofus2Boosts.AfterFightAsync(player);
        foreach (var (gid, quantity) in loot) await Dofus2Inventory.GiveAsync(player, gid, quantity);
        if (kamas > 0) await player.Connection.SendAsync(new KamasUpdateMessage { KamasTotal = (int)player.Progress.Kamas });
        await Dofus2Parties.ShowLifeAsync(player);
        if (Arena) await player.Connection.SendAsync(Dofus2Arena.InfosOf(player));
        if (Arena && won)
            await player.Connection.SendAsync(Dofus2Arena.WonNotice(kamas, loot.Values.Sum()));
        if (levels > 0) await Dofus2World.ShowLevelUpAsync(player, levels);
        await TellHonourAsync(player);
        if (beaten) await Dofus2Souls.DefeatedAsync(player, there: true);
        await Dofus2Dopeuls.FightOverAsync(player, this, won);
        if (Hunt) await Dofus2QuestWatch.FightOverAsync(player, this, won, _mapId, Beaten);
        if (Hunt) await Dofus2AlignFights.OverAsync(player, _group, Beaten, won);
        if (lesson) await Dofus2Tutorial.WonAsync(player, _mapId);
        // A won dungeon room leads on to the next room, the last one out.
        if (Hunt && Dofus2Dungeons.At(_mapId) is { } room)
        {
            if (!won) Dofus2DungeonBonus.Over(player.Character.Id);
            else
            {
                if (Dofus2DungeonBonus.Won(player.Character.Id, room.Dungeon.Id, room.Index, ChallengeBonus) is { } stacked)
                    await player.Connection.SendAsync(stacked);
                Dofus2Dungeons.MoveOnLater(player, _mapId);
            }
        }
    }

    /// <summary>
    /// What the fallen monsters are worth to one of the winners, its wisdom counted: all of it alone, its share of the
    /// group's otherwise.
    /// </summary>
    private long ExperienceOf(Dofus2Fighter human)
    {
        var fallen = Main.Where(f => f.Kind is not null && f.Team == 1).ToList();
        long total = ExperienceOf(Beaten);
        int wisdom = Math.Max(0, human.Player!.Total("wisdom"));
        var side = Humans.Where(h => h.Team == human.Team && !h.Abandoned).Select(h => h.Level).ToList();
        return side.Count <= 1 || fallen.Count == 0 ? total * (100 + wisdom) / 100
            : Managers.CombatExperience.Share(total, human.Level, side, fallen.Max(f => f.Level), fallen.Sum(f => f.Level), wisdom);
    }

    private Dictionary<long, Dofus2Alignment.Outcome>? _honour;

    /// <summary>An aggression's honour, once: a fighter that gives up has lost already, before the end.</summary>
    private void SettleHonour(int winners)
    {
        if (_honour is not null) return;
        if (_guardian is not null)
        {
            _honour = _guardian.Settle(Side(0), Side(1), attackersWon: winners == 0);
            return;
        }
        if (!Aggression) return;
        _honour = Dofus2Alignment.Settle(Side(winners), Side(1 - winners), attackersWon: winners == 0);

        // Whoever gave up shares the defeat of its side, and not its victory.
        List<Dofus2Player> Side(int team) =>
            Humans.Where(h => h.Team == team && (team != winners || !h.Abandoned)).Select(h => h.Player!).ToList();
    }

    private async Task TellHonourAsync(Dofus2Player player)
    {
        var lines = Dofus2Alignment.LinesOf(player, _honour?.GetValueOrDefault(player.Character.Id)).ToArray();
        if (lines.Length > 0) await player.Connection.SendAsync(lines);
    }

    /// <summary>The results window's lines: who won, and what each player got.</summary>
    private List<FightResultListEntry> Results(int winners, Dictionary<int, (long Experience, int Levels, Dictionary<int, int> Loot)> outcomes)
    {
        var results = new List<FightResultListEntry>();
        foreach (var f in Main)
        {
            uint outcome = (uint)(f.Team == winners ? 2 : 0);
            if (f.Kind is not null)
            {
                var line = _guardian?.Line(f) ?? new FightResultFighterListEntry { Id = f.Id };
                (line.Outcome, line.Rewards, line.Alive) = (outcome, new FightLoot(), f.Alive);
                results.Add(line);
                continue;
            }
            var entry = new FightResultPlayerListEntry
            {
                Outcome = outcome, Id = f.Id, Alive = f.Alive, Level = (uint)Math.Clamp(f.Player?.Level ?? f.Level, 1, 200),
                Rewards = new FightLoot(),
            };
            if ((Aggression || _honour is not null) && f.Player is { } fighter)
                entry.Additional.Add(Dofus2Alignment.ResultOf(fighter, _honour?.GetValueOrDefault(fighter.Character.Id)));
            if (f.Player is { } player && outcomes.TryGetValue(f.Id, out var o))
            {
                // The loot as the results window lists it: item, quantity, item, quantity...
                entry.Rewards = new FightLoot { Objects = o.Loot.SelectMany(l => new[] { (uint)l.Key, (uint)l.Value }).ToList(),
                    Kamas = (uint)_spoils.GetValueOrDefault(player.Character.Id).Kamas };
                if (Hunt)
                {
                    int level = player.Level;
                    entry.Additional.Add(new FightResultExperienceData
                    {
                        Experience = player.Progress.Experience, ShowExperience = true,
                        ExperienceLevelFloor = Dofus2Experience.Floor(level), ShowExperienceLevelFloor = true,
                        ExperienceNextLevelFloor = Dofus2Experience.NextFloor(level), ShowExperienceNextLevelFloor = true,
                        ExperienceFightDelta = (int)Math.Min(o.Experience, int.MaxValue), ShowExperienceFightDelta = true,
                        ExperienceForGuild = (uint)_givenToGuild.GetValueOrDefault(f.Id), ShowExperienceForGuild = _givenToGuild.ContainsKey(f.Id),
                        ExperienceForMount = (uint)Dofus2Estates.Of(player).MountShare, ShowExperienceForMount = Dofus2Estates.Of(player).MountShare > 0,
                        RerollExperienceMul = _family.GetValueOrDefault(f.Id),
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
