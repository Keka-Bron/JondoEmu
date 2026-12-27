using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a fight is to the others of its map: the swords while it is being prepared, who may join it from them, the
/// options its leaders set, and the list of the fights going on.
/// </summary>
internal sealed partial class Dofus2Fight
{
    private const int MostInTeam = 8;
    private const int Secret = 0, PartyOnly = 1, Closed = 2, Help = 3;

    /// <summary>What the chat says when an option is set and when it is taken back (InfoMessages.d2o, type 0).</summary>
    private static readonly (int On, int Off)[] OptionLines = [(40, 39), (93, 94), (95, 96), (103, 104)];

    private static readonly ConcurrentDictionary<int, Dofus2Fight> Running = new();
    private static int _lastId;

    private readonly bool[,] _options = new bool[2, 4];
    private readonly int[] _leaders = new int[2];
    private readonly int[] _swords = new int[2];
    private readonly HashSet<Dofus2Fighter> _leftEarly = [];
    private Dofus2MonsterGroup? _group;
    private bool _swordsShown;
    private DateTime _placementEnds;

    /// <summary>What the client calls the fight by; 0, one the map is not told of (Kolizeum).</summary>
    internal int Id { get; private set; }

    internal static IEnumerable<Dofus2Fight> On(long mapId) => Running.Values.Where(f => f._mapId == mapId).OrderBy(f => f.Id);

    internal static Dofus2Fight? Get(long mapId, int fightId) =>
        Running.TryGetValue(fightId, out var fight) && fight._mapId == mapId ? fight : null;

    // ----- the swords -----------------------------------------------------------------------------------------

    /// <summary>The fight is set up: its swords stand where the two sides met, for whoever is on the map.</summary>
    private async Task OpenAsync(int challengersAt, int defendersAt)
    {
        do Id = Interlocked.Increment(ref _lastId) % 60000 + 1; while (!Running.TryAdd(Id, this));
        // An attacker walks onto the monsters' cell: one sword would cover the other and no click could join.
        if (challengersAt == defendersAt)
            challengersAt = Enumerable.Range(0, 560).Where(c => c != defendersAt && Dofus2Maps.IsWalkable(_mapId, c))
                .OrderBy(c => Math.Abs(Dofus2Maps.Distance(c, defendersAt) - 2)).FirstOrDefault(defendersAt);
        (_swords[0], _swords[1]) = (challengersAt, defendersAt);
        for (int team = 0; team < 2; team++) _leaders[team] = _fighters.First(f => f.Team == team).Id;
        _swordsShown = true;
        await Dofus2World.BroadcastAsync(_mapId, new GameRolePlayShowChallengeMessage { CommonsInfos = Swords() });
        await TellCountAsync();
    }

    private FightCommonInformations Swords() => new()
    {
        FightId = Id, FightType = (uint)_fightType, FightTeams = [TeamOf(0), TeamOf(1)],
        FightTeamsPositions = [.. _swords.Select(c => (uint)c)], FightTeamsOptions = [OptionsOf(0), OptionsOf(1)],
    };

    /// <summary>The fights of a map still being prepared, for somebody who comes onto it.</summary>
    internal static IEnumerable<FightCommonInformations> SwordsOn(long mapId) => On(mapId).Where(f => f._swordsShown).Select(f => f.Swords());

    private Task TellCountAsync() =>
        Dofus2World.BroadcastAsync(_mapId, new MapFightCountMessage { FightCount = (uint)On(_mapId).Count() });

    private async Task RemoveSwordsAsync()
    {
        if (!_swordsShown) return;
        _swordsShown = false;
        await Dofus2World.BroadcastAsync(_mapId, new GameRolePlayRemoveChallengeMessage { FightId = Id });
    }

    /// <summary>The fight is over: it leaves its map's list.</summary>
    private async Task CloseAsync()
    {
        if (Id == 0) return;
        await RemoveSwordsAsync();
        if (Running.TryRemove(Id, out _)) await TellCountAsync();
    }

    /// <summary>Over a copy: the map's lists ask for them while the fight goes on.</summary>
    private IEnumerable<Dofus2Fighter> Members(int team) => _fighters.ToArray().Where(f => f.Summoner is null && f.Team == team && !_leftEarly.Contains(f));

    /// <summary>Monsters are a side of their own; those who help a character are on his.</summary>
    private uint TypeOf(int team) => Members(team).Any(f => f.Kind is not null) && !Members(team).Any(f => f.Player is not null && team == 0) ? (uint)1 : 0;

    private FightTeamInformations TeamOf(int team) => new()
    {
        TeamId = (uint)team, LeaderId = _leaders[team], TeamSide = 0, TeamTypeId = TypeOf(team),
        TeamMembers = [.. Members(team).Select(f => f.Kind is { } kind
            ? (FightTeamMemberInformations)new FightTeamMemberMonsterInformations { Id = f.Id, MonsterId = kind.Id, Grade = (uint)f.Grade }
            : new FightTeamMemberCharacterInformations { Id = f.Id, Name = NameOf(f), Level = (uint)f.Level })],
    };

    private static string NameOf(Dofus2Fighter fighter) => fighter.Player?.Character.Name ?? fighter.Bot?.Name ?? "";

    private FightOptionsInformations OptionsOf(int team) => new()
    {
        IsSecret = _options[team, Secret], IsRestrictedToPartyOnly = _options[team, PartyOnly],
        IsClosed = _options[team, Closed], IsAskingForHelp = _options[team, Help],
    };

    // ----- the options ----------------------------------------------------------------------------------------

    private Task SendTeamAsync(int team, params NetworkMessage[] messages) =>
        Task.WhenAll(Present.Where(h => h.Team == team).ToList().Select(h => h.Player!.Connection.SendAsync(messages)));

    /// <summary>
    /// The team's leader sets an option or takes it back. Only the spectators' one still means something once the
    /// fight has begun; setting it sends away whoever was watching.
    /// </summary>
    private async Task ToggleAsync(Dofus2Fighter me, int option)
    {
        if (option is < Secret or > Help || Id == 0 || _leaders[me.Team] != me.Id || _phase is Phase.Ending or Phase.Ended) return;
        if (option != Secret && _phase != Phase.Placement) return;
        bool on = _options[me.Team, option] = !_options[me.Team, option];
        var state = new GameFightOptionStateUpdateMessage { FightId = (uint)Id, TeamId = (uint)me.Team, Option = (uint)option, State = on };
        await SendTeamAsync(me.Team, state, Info(on ? OptionLines[option].On : OptionLines[option].Off));
        await Dofus2World.BroadcastAsync(_mapId, state);
        if (option == Secret && on)
            foreach (var spectator in _spectators.Keys.ToList()) await StopWatchingAsync(spectator);
    }

    private static TextInformationMessage Info(int message, params string[] parameters) =>
        new() { MsgType = 0, MsgId = (uint)message, Parameters = [.. parameters] };

    // ----- joining --------------------------------------------------------------------------------------------

    /// <summary>Somebody on the map joins a side of the fight from its swords, or watches it (no side named).</summary>
    public static async Task JoinFromMapAsync(Dofus2Player player, int leaderId, int fightId)
    {
        if (player.Fight is not null || player.Dialog != 0) { await RefuseAsync(player, FighterRefusedReasonEnum.IM_OCCUPIED); return; }
        if (!Running.TryGetValue(fightId, out var fight)) { await RefuseAsync(player, FighterRefusedReasonEnum.TOO_LATE); return; }
        if (fight._mapId != player.MapId || !player.InWorld) { await RefuseAsync(player, FighterRefusedReasonEnum.WRONG_MAP); return; }
        if (leaderId == 0) { await fight.WatchAsync(player); return; }
        await fight.EnterAsync(player, leaderId);
    }

    private static Task RefuseAsync(Dofus2Player player, int reason) =>
        player.Connection.SendAsync(new ChallengeFightJoinRefusedMessage { PlayerId = (uint)player.ActorId, Reason = reason });

    private async Task EnterAsync(Dofus2Player player, int leaderId)
    {
        await _lock.WaitAsync();
        try
        {
            int team = Array.IndexOf(_leaders, leaderId);
            if (team < 0) team = _fighters.FirstOrDefault(f => f.Id == leaderId)?.Team ?? -1;
            if (WhyNot(player, team) is { } reason) { await RefuseAsync(player, reason); return; }
            // Back after leaving this same preparation: what is left of it then is not the one that comes in now.
            _leftEarly.RemoveWhere(f => f.Id == player.ActorId);
            _fighters.RemoveAll(f => f.Id == player.ActorId && f.Gone);
            _fallen.RemoveAll(f => f.Id == player.ActorId);
            _joined.Remove((int)player.ActorId);
            AddPlayer(player, team, fullLife: false);
            player.Fight = this;
            Dofus2World.LeaveMapForArena(player);
            var added = GrowGroup();
            added.Insert(0, FighterOf(player));
            await SendAsync([.. added.Select(f => new GameFightShowFighterMessage { Informations = f.Informations() })]);
            await TellTeamAsync(team);
            if (added.Count > 1) await TellTeamAsync(1);
            Dofus2Log.Info(Tag, $"character {player.Character.Id} joins a fight on {_mapId}");
        }
        finally { _lock.Release(); }
        await BringInAsync(player);
    }

    /// <summary>What keeps a character out of a side; null, nothing.</summary>
    private int? WhyNot(Dofus2Player player, int team)
    {
        if (_phase != Phase.Placement || team < 0) return FighterRefusedReasonEnum.TOO_LATE;
        if (TypeOf(team) != 0) return FighterRefusedReasonEnum.INSUFFICIENT_RIGHTS;
        if (Dofus2Souls.IsDead(player)) return FighterRefusedReasonEnum.GHOST_REFUSED;
        var cells = team == 0 ? _challengerCells : _defenderCells;
        if (Members(team).Count() >= Math.Min(MostInTeam, cells.Count)) return FighterRefusedReasonEnum.TEAM_FULL;
        if (_options[team, Closed]) return FighterRefusedReasonEnum.TEAM_LIMITED_BY_MAINCHARACTER;
        var leader = Members(team).FirstOrDefault(f => f.Id == _leaders[team])?.Player;
        if (_options[team, PartyOnly] && (leader is null || !Dofus2Parties.MembersOf(leader).Contains(player)))
            return FighterRefusedReasonEnum.TEAM_LIMITED_BY_MAINCHARACTER;
        if (Aggression && leader is not null && Dofus2Alignment.SideOf(leader) != Dofus2Alignment.SideOf(player))
            return FighterRefusedReasonEnum.WRONG_ALIGNMENT;
        return null;
    }

    private void AddMonster(Dofus2MonsterKind kind, int grade, int team = 1)
    {
        var g = Dofus2Monsters.GradeOf(kind, grade);
        int n = _fighters.Count(f => f.Kind is not null), times = team == 1 ? Dofus2Rules.TimesStronger : 1;
        _fighters.Add(new Dofus2Fighter
        {
            Id = -(n + 1), Team = team, Kind = kind, Grade = g.Grade, Level = g.Level, Look = times > 1 ? kind.Shown : kind.Look, Power = 100 * (times - 1),
            Cell = team == 0 ? FreeCell(0) : _defenderCells[n % _defenderCells.Count], Direction = team == 0 ? 1 : 5,
            Life = g.Life * times, MaxLife = g.Life * times, Ap = g.ActionPoints, MaxAp = g.ActionPoints,
            Mp = g.MovementPoints, MaxMp = g.MovementPoints,
            Resist = (g.Neutral, g.Earth, g.Water, g.Air, g.Fire), Initiative = g.Level,
        });
    }

    /// <summary>A dungeon room brings as many of its monsters as there are characters against them.</summary>
    private List<Dofus2Fighter> GrowGroup()
    {
        if (_group is null || !Dofus2Dungeons.IsRoom(_mapId)) return [];
        int before = _fighters.Count;
        int wanted = Math.Min(Dofus2Dungeons.GroupSize(_mapId, Members(0).Count(), _group.Monsters.Count), _defenderCells.Count);
        for (int n = _fighters.Count(f => f.Kind is not null && f.Team == 1); n < wanted; n++) AddMonster(_group.Monsters[n].Kind, _group.Monsters[n].Grade);
        return _fighters.Skip(before).ToList();
    }

    /// <summary>
    /// A side as it is now, to the map and to those in it. Never to the other side: the client takes the side the
    /// message names for its own (FightPreparationFrame).
    /// </summary>
    private async Task TellTeamAsync(int team)
    {
        if (Id == 0) return;
        var update = new GameFightUpdateTeamMessage { FightId = (uint)Id, Team = TeamOf(team) };
        await SendTeamAsync(team, update);
        if (_swordsShown) await Dofus2World.BroadcastAsync(_mapId, update);
    }

    // ----- leaving the preparation ----------------------------------------------------------------------------

    /// <summary>Somebody is no longer in the fight being prepared: off the swords, and another leads if it did.</summary>
    private async Task LeftEarlyAsync(Dofus2Fighter gone)
    {
        _leftEarly.Add(gone);
        _ready.Remove(gone.Id);
        if (Id == 0) return;
        if (_leaders[gone.Team] == gone.Id && Members(gone.Team).FirstOrDefault(f => f.Player is not null) is { } next)
            _leaders[gone.Team] = next.Id;
        var removal = new GameFightRemoveTeamMemberMessage { FightId = (uint)Id, TeamId = (uint)gone.Team, CharId = gone.Id };
        await SendAsync(removal);
        if (_swordsShown) await Dofus2World.BroadcastAsync(_mapId, removal);
        await TellTeamAsync(gone.Team);
    }

    /// <summary>The leader sends somebody of its side away before the fight begins: it goes back to the map unharmed.</summary>
    private async Task KickAsync(Dofus2Fighter me, int targetId)
    {
        if (_phase != Phase.Placement || Id == 0 || _leaders[me.Team] != me.Id || targetId == me.Id) return;
        if (Humans.FirstOrDefault(f => f.Id == targetId && f.Team == me.Team && !f.Gone) is not { } target) return;
        var player = target.Player!;
        target.Gone = true;
        _joined.Remove(target.Id);
        await LeftEarlyAsync(target);
        _fighters.Remove(target);
        player.Fight = null;
        player.Life = _lifeBefore.GetValueOrDefault(target.Id, player.Life);
        await player.Connection.SendAsync([new GameFightLeaveMessage { CharId = target.Id }, .. BackToMap(player)]);
        if (Humans.Where(h => !h.Gone).All(h => _ready.Contains(h.Id))) await BeginAsync();
    }

    private static NetworkMessage[] BackToMap(Dofus2Player player) =>
    [
        new GameContextDestroyMessage(),
        new GameContextCreateMessage { Context = GameContextEnum.ROLE_PLAY },
        new CurrentMapMessage { MapId = (uint)player.MapId, MapKey = Dofus2World.MapKey },
        Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints),
    ];

    // ----- the list of the fights -----------------------------------------------------------------------------

    internal static MapRunningFightListMessage ListOf(long mapId) => new()
    {
        Fights = [.. On(mapId).Select(f => new FightExternalInformations
        {
            FightId = f.Id, FightStart = f._phase == Phase.Placement ? 0 : (uint)new DateTimeOffset(f._begun).ToUnixTimeSeconds(),
            FightSpectatorLocked = f.WatchLocked,
            FightTeams = [f.LightTeamOf(0), f.LightTeamOf(1)], FightTeamsOptions = [f.OptionsOf(0), f.OptionsOf(1)],
        })],
    };

    private FightTeamLightInformations LightTeamOf(int team) => new()
    {
        TeamId = (uint)team, LeaderId = _leaders[team], TeamSide = 0, TeamTypeId = TypeOf(team), TeamMembersCount = (uint)Members(team).Count(),
    };

    /// <summary>
    /// Who is in it: the first side, then the second. A monster goes by its number, which the window turns into its
    /// name.
    /// </summary>
    internal MapRunningFightDetailsMessage Details()
    {
        var members = Members(0).Concat(Members(1)).ToList();
        return new MapRunningFightDetailsMessage
        {
            FightId = (uint)Id, Names = [.. members.Select(f => f.Kind is { } kind ? kind.Id.ToString() : NameOf(f))],
            Levels = [.. members.Select(f => (uint)f.Level)], TeamSwap = (uint)Members(0).Count(), Alives = [.. members.Select(f => f.Alive)],
        };
    }

    // ----- showing a cell -------------------------------------------------------------------------------------

    private Task ShowCellAsync(Dofus2Fighter me, int cell) =>
        SendTeamAsync(me.Team, new ShowCellMessage { SourceId = me.Id, CellId = (uint)cell });
}
