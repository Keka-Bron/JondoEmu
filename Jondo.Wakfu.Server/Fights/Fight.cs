using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>How a fight ended.</summary>
public sealed record FightResult(Fight Fight, IReadOnlyList<Fighter> Winners, IReadOnlyList<Fighter> Losers)
{
    public TimeSpan Lasted { get; init; }
    public int Rounds { get; init; }

    /// <summary>Those who died, one after another.</summary>
    public IReadOnlyList<Fighter> Fallen { get; init; } = [];

    /// <summary>Zero outside a boss room. A rift can award loot without a group in the world.</summary>
    internal int DungeonBoss => Fight.Against?.Area.Boss ?? 0;
}

/// <summary>
/// One fight, from taking places to its end. Whatever happens in it happens one thing at a time, and the clients hear
/// of it in the same order.
/// </summary>
public sealed partial class Fight
{
    public static readonly TimeSpan PlacementTime = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan TurnTime = TimeSpan.FromSeconds(30);

    /// <summary>Ours: how long there is to think in a game that is no fight.</summary>
    private static readonly TimeSpan GameTime = TimeSpan.FromMinutes(10);

    /// <summary>What the clients take to draw a turn before theirs begins, on top of its time.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(5);

    private const int CellsToStart = 12;

    /// <summary>How many players fit in a side.</summary>
    public const int MostPlayers = 6;

    /// <summary>How many there may be on the side of the players when the last one to come is played by the server (fgO.Ub, by fgq.a).</summary>
    public const int MostWithAlly = 8;

    /// <summary>In the order of the turns, before the first of a round.</summary>
    private const int NobodyYet = -1;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeProvider _clock;
    private readonly Func<FightResult, Task> _ended;
    private readonly List<Fighter> _fighters = [];
    private readonly List<(IToClient What, WakfuConnection? Only, WakfuConnection? But, bool Outside)> _news = [];
    private readonly ConcurrentDictionary<WakfuConnection, byte> _onlookers = new(), _watchers = new();
    private readonly bool[] _locked = new bool[2], _calling = new bool[2];
    private readonly long _started;

    /// <summary>How long it has been going on, the placement included.</summary>
    public TimeSpan Lasted => _clock.GetElapsedTime(_started);
    private List<Fighter> _order = [];
    internal IReadOnlyList<Fighter> Order => _order;
    private int _turn = -1;
    private bool _skippingTurn;
    private int _turns;
    private int _number;
    private short _round;
    private int _step;
    private FightPhase _phase = FightPhase.Placement;

    private enum FightPhase
    {
        Placement,
        Going,
        Over,
    }

    public Fight(
        int id, Arena arena, IReadOnlyList<Challenger> attackers, IReadOnlyList<Challenger> defenders,
        TimeProvider clock, Func<FightResult, Task> ended, Puzzle? puzzle = null, bool startsInPlace = false, Placement? placement = null, RoomDraw? drawnOnce = null)
    {
        _puzzle = puzzle;
        (Id, Arena, _clock, _ended, Middle) = (id, arena, clock, ended, attackers[0].Place);
        _started = clock.GetTimestamp();
        Cell first = Where(attackers[0], null), second = Where(defenders[0], first);
        _own = startsInPlace || puzzle is not null ? [] : placement?.Own ?? [];
        if (startsInPlace)
        {
            TakeOwn(attackers, 0);
            TakeOwn(defenders, 1);
        }
        else if (puzzle is not null)
            arena.Share(first, second, CellsToStart);
        else if (placement is not null && arena.Share(placement) is { } told)
            (first, second) = told;
        else if (drawnOnce is not null && arena.Nearest(new Cell(drawnOnce.Middle.X, drawnOnce.Middle.Y, drawnOnce.Middle.Altitude)).FirstOrDefault() is { } middle)
        {
            _lots = Places();
            _drawn = arena.Share(middle, middle, CellsToStart, Math.Max(attackers.Count, defenders.Count), new Random(drawnOnce.Lot));
        }
        else
            _drawn = arena.Share(first, second, CellsToStart, Math.Max(attackers.Count, defenders.Count), _lots = Places());
        if (_drawn && drawnOnce is { First: > 0 })
            _itsOwn = (drawnOnce.First, [.. arena.All.Where(cell => arena.SideOf(cell) == 1).OrderBy(cell => cell.X).ThenBy(cell => cell.Y)], drawnOnce.Lot);
        Take(attackers.Skip(startsInPlace ? attackers.Count : 0).ToList(), 0, first);
        // Who has a cell of its own takes it before the others, and keeps its place among them.
        int leader = startsInPlace ? 0 : _itsOwn?.Breed ?? placement?.Leader ?? 0;
        int own = leader != 0 ? defenders.ToList().FindIndex(each => each.Kind == ActorKind.Monster && each.Breed == leader) : -1;
        if (own > 0)
            Take([defenders[own]], 1, second, authored: placement is not null && !_drawn && puzzle is null);
        // So does a big one that a stone has brought: the others stand around it.
        int big = !startsInPlace && puzzle is null && !_drawn && placement is { Guest: > 0, Meddler: not null } ? defenders.ToList().FindIndex(each => each.Kind == ActorKind.Monster && each.Breed == placement.Guest && each.Radius > 0) : -1;
        if (big >= 0 && (Arena.At(placement!.Meddler!.Value.X, placement.Meddler.Value.Y) is not { } centre || !HasRoom(new Fighter(defenders[big], 1, centre), centre)))
            big = -1;
        if (big >= 0)
        {
            var guest = new Fighter(defenders[big], 1, Arena.At(placement!.Meddler!.Value.X, placement.Meddler.Value.Y)!.Value);
            foreach (Cell part in guest.Body(guest.Cell).Select(part => Arena.At(part.X, part.Y)).OfType<Cell>())
                Arena.Give(part, null);
            Arena.Give(guest.Cell, 1);
            _fighters.Add(guest);
        }

        Take(defenders.Where((_, at) => !startsInPlace && (own <= 0 || at != own) && at != big).ToList(), 1, second, authored: placement is not null && !_drawn && puzzle is null);
        if (big >= 0)
        {
            Fighter guest = _fighters.First(each => each.Who == defenders[big]), leading = _fighters.FirstOrDefault(each => own > 0 && each.Who == defenders[own]) ?? guest;
            _fighters.Remove(guest);
            _fighters.Insert(_fighters.Count(each => each.Team == 0) + (own > 0 && leading != guest && big < own ? big + 1 : big), guest);
        }
        if (own > 0)
        {
            Fighter owner = _fighters[attackers.Count];
            _fighters.RemoveAt(attackers.Count);
            _fighters.Insert(attackers.Count + own, owner);
        }
        if (!startsInPlace && puzzle is null && !_drawn && placement is { FirstMonster: > 0 })
            PlaceDefenders(placement);
        // Where nobody has a cell of its own, any of them begins in any of the cells told for its side: of fifteen in one room, three pictures of the game have them in three ways.
        if (!startsInPlace && puzzle is null && !_drawn && placement is { FirstMonster: 0, Leader: 0, Own.Count: 0 } && _fighters.Where(each => each.Team == 1).ToArray() is var all && all.All(each => each.Radius == 0))
            foreach (var (fighter, cell) in all.Zip(Arena.All.Where(cell => Arena.SideOf(cell) == 1).OrderBy(_ => Random.Shared.Next())))
                fighter.Cell = cell;
        if (!startsInPlace && puzzle is null && !_drawn && placement is { Guest: > 0, Meddler: { } its })
            PlaceGuest(placement.Guest, its);
        foreach (Fighter fighter in _fighters)
            fighter.Direction = Towards(fighter.Cell, _drawn ? _fighters.Where(each => each.Team != fighter.Team).MinBy(each => Arena.Distance(each.Cell, fighter.Cell))!.Cell : fighter.Team == 0 ? second : first);
    }

    /// <summary>Who always stands in the same cell of those drawn for its side, and the number by which that one is drawn too.</summary>
    private readonly (int Breed, IReadOnlyList<Cell> Cells, int Lot)? _itsOwn;

    /// <summary>The cells where only some kind of monster begins, as told for the room.</summary>
    private readonly IReadOnlyList<(int Kind, int X, int Y)> _own;

    /// <summary>Whoever a stone has brought takes the cell told for it; if somebody had it, they change places.</summary>
    private void PlaceGuest(int breed, (int X, int Y) cell)
    {
        if (_fighters.FirstOrDefault(each => each.Team == 1 && each.Who.Kind == ActorKind.Monster && each.Who.Breed == breed) is not { Radius: 0 } guest || Arena.At(cell.X, cell.Y) is not { } own)
            return;
        Fighter? there = StandingAt(own);
        if (there == guest || there is { Radius: > 0 })
            return;
        if (there is not null)
            there.Cell = guest.Cell;
        guest.Cell = own;
    }

    // Preserve the initiative order and only reshuffle cells in this authored room.
    private void PlaceDefenders(Placement placement)
    {
        Fighter[] side = [.. _fighters.Where(f => f.Team == 1)];
        if (side.FirstOrDefault(f => f.Who.Kind == ActorKind.Monster && f.Who.Breed == placement.FirstMonster) is not { } boss
            || side.Any(f => f != boss && f.Radius != 0))
            return;
        Arena.Share(placement);                          // a big one has taken those under it away, and there they are
        var (x, y) = placement.Monsters[0];
        if (Arena.At(x, y) is not { } start || Arena.SideOf(start) != 1)
            return;
        HashSet<(int X, int Y)> itsBody = [.. boss.Body(start)];
        Cell[] rest = [.. Arena.All.Where(cell => cell != start && !itsBody.Contains((cell.X, cell.Y)) && Arena.SideOf(cell) == 1)];
        if (rest.Length < side.Length - 1)
            return;
        Random.Shared.Shuffle(rest);
        int next = 0;
        foreach (Fighter fighter in side)
            fighter.Cell = fighter == boss ? start : rest[next++];
    }

    /// <summary>Each one starts from where it is told, and there are no other cells to choose from.</summary>
    private void TakeOwn(IReadOnlyList<Challenger> side, int team)
    {
        foreach (Challenger who in side)
        {
            Cell cell = Arena.Nearest(new Cell(who.Place.X, who.Place.Y, who.Place.Altitude)).First(each => StandingAt(each) is null);
            Arena.Give(cell, team);
            _fighters.Add(new Fighter(who, team, cell));
        }
    }

    /// <summary>What draws the cells from which each side starts.</summary>
    internal static Func<Random> Places { get; set; } = () => Random.Shared;
    private readonly Random _lots = Random.Shared;

    /// <summary>Whether the cells were drawn by lot; then who stands on which is too.</summary>
    private readonly bool _drawn;

    /// <summary>The game it is, when it is no fight.</summary>
    private readonly Puzzle? _puzzle;

    public bool IsGame => _puzzle is not null;
    internal Puzzle? Game => _puzzle;

    public int Id { get; }
    public Action<string> Log { private get; init; } = _ => { };
    public Arena Arena { get; }

    // The guardian plants fire at players but are not kill targets. Defeat their summoner.
    private bool IsCryptGuardian(Fighter fighter) => Arena.World == 889 && fighter.Team == 1
        && fighter.Who is { Kind: ActorKind.Monster, Breed: 3510 }
        && _fighters.Any(f => f.Team == 1 && f.Who is { Kind: ActorKind.Monster, Breed: 3511 });
    public FightKind Kind { get; init; } = FightKind.Monsters;

    /// <summary>The player that has begun it of its own will; null when a story or a place has.</summary>
    public WakfuConnection? StartedBy { get; init; }

    /// <summary>The players that have killed another of their own side.</summary>
    internal HashSet<WakfuConnection> Betrayers { get; } = [];

    /// <summary>What the players are taught for the fight against the Nanny Larva; null in any other.</summary>
    internal FightSpell? NestLesson { get; init; }

    /// <summary>The monsters of the world it is against; null in a duel.</summary>
    public MonsterGroup? Against { get; init; }

    internal static bool SoloEncounter(MonsterGroup? group) =>
        group is { Ordeal.IsLesson: true } or { Area.World: 954, Monsters: [{ Kind.Id: 3603 }] };

    /// <summary>What it is about when its boss is one that is only scored, and that boss.</summary>
    internal Contest? Contest => DungeonRun is { } run ? Contest.Of(run.Dungeon.Id) : null;
    internal Fighter? Scored => Contest is { } contest ? _fighters.Find(f => f.Team == 1 && f.Summoner == null && f.Who.Breed == contest.Boss) : null;

    /// <summary>All that has been done to that boss, by everybody together: the number that the client shows as the score.</summary>
    internal long Score { get; private set; }

    private void ShowScore(bool again = false)
    {
        if (Contest is { } contest && Scored is { } boss)
            Tell(new SceneMoment(contest.Scene, again || contest.Counts == 0 ? contest.Shows : contest.Counts, [.. contest.Told(boss, _fighters, Score, _round)]));
    }

    /// <summary>What puts somebody in a state of the client, with its level.</summary>
    internal Func<int, int, FightSpell>? Being { get; init; }

    /// <summary>The score that it takes to beat such a boss; 0 where there is none.</summary>
    internal long LeastScore => Contest?.Least(DungeonRun?.Stele?.Tiers ?? 0) ?? 0;

    private Fighter[] Contenders => [.. _fighters.Where(f => f is { Team: 0, Summoner: null, Gone: false, Who.Kind: ActorKind.Player })];

    /// <summary>What a score makes of both sides as it grows, and the boss once it is enough.</summary>
    private void ScoreGrows(Fighter boss, long before)
    {
        if (Contest is not { } contest || Being is not { } being)
            return;
        if (Score / Contest.Step - before / Contest.Step is > 0 and var levels)
            foreach (var (onBoss, state) in contest.Growing)
                foreach (Fighter fighter in onBoss ? [boss] : Contenders)
                    new SpellRun(this, being(state, (int)Math.Min(short.MaxValue, levels))).Stand(fighter);
        if (contest.Reached != 0 && before < LeastScore && Score >= LeastScore)
            new SpellRun(this, being(contest.Reached, 1)).Stand(boss);
    }

    /// <summary>What the scene of the game's server puts on such a boss, and on those against it, as it begins.</summary>
    private void OpenContest()
    {
        if (Contest is not { } contest || Scored is not { } boss || Being is not { } being)
            return;
        Fighter[] players = Contenders;
        if (contest.StrengthAgainst(players.Select(f => f.Who.Level).DefaultIfEmpty().Max()) is not 100 and var strength)
            boss.Who = boss.Who with { Strength = boss.Who.Strength * strength / 100 };
        foreach (var (onBoss, state, level) in contest.Opening(players.Select(f => f.Who.Level).DefaultIfEmpty().Max(), DungeonRun?.Stele?.Tiers ?? 0, _lots))
            foreach (Fighter fighter in onBoss ? [boss] : players)
                new SpellRun(this, being(state, level)).Stand(fighter);
        if (contest.Scatters != 0 && boss.Who.Passives is [.., var rules] && rules.EffectOf(contest.Scatters) is { } scatter)
            new SpellRun(this, rules with { Effects = [scatter] }).Go(boss, boss.Cell);
    }

    internal DungeonRun? DungeonRun { get; init; }

    // Both monster scaling and the conditions of their effects belong to this
    // encounter, even when the player still has a run in a different dungeon.
    internal static DungeonRun? RunFor(MonsterGroup? group, DungeonRun? run) =>
        run is not null && group is { Area.Dungeon: > 0 } && group.Area.Dungeon == run.Dungeon.Id ? run : null;

    /// <summary>What the conditions ask that is not about the fight, such as the quests of a player.</summary>
    public Func<WakfuConnection, string, IReadOnlyList<CriterionValue>, double> Elsewhere { get; init; } = (_, _, _) => 0;

    /// <summary>What a room asks for besides winning.</summary>
    internal World.FightWatch? Watch { get; init; }

    /// <summary>Where it broke out.</summary>
    public Place Middle { get; }
    public IReadOnlyList<Fighter> Fighters => _fighters;
    // Opening passives run before the first turn and can ask who is playing.
    public Fighter? Current => _phase == FightPhase.Going && _turn >= 0 && _turn < _order.Count ? _order[_turn] : null;

    internal Fighter? NextInTimeline()
    {
        if (Current is null)
            return null;
        for (int offset = 1; offset < _order.Count; offset++)
        {
            Fighter next = _order[(_turn + offset) % _order.Count];
            if (next.Present)
                return next;
        }
        return null;
    }

    public bool Over => _phase == FightPhase.Over;
    public int Round => _round;

    /// <summary>
    /// What the client calls a side, in what it is told, in the conditions of the effects and in their values: against
    /// monsters these are 0, the side that a room full of them may fill without end (fgO.fZy), and the players 1, without
    /// whom the waves are over (fht.d); between players whoever attacks is 0. Nothing else decides the colours: the client
    /// paints the starting cells and the rings of 0 orange and those of 1 blue (aJT.c, bgY.a). It reads both ways.
    /// </summary>
    internal int NumberOf(int team) => Kind == FightKind.Monsters ? 1 - team : team;

    private Cell Where(Challenger who, Cell? taken) =>
        Arena.Nearest(new Cell(who.Place.X, who.Place.Y, who.Place.Altitude)).First(cell => cell != taken);

    private void Take(IReadOnlyList<Challenger> side, int team, Cell middle, bool authored = false)
    {
        foreach (Challenger who in side)
        {
            var fighter = new Fighter(who, team, middle);
            if (_puzzle is not null && Arena.At(who.Place.X, who.Place.Y) is { } own)
                fighter.Cell = own;
            else
                Take(fighter, middle, authored);
            _fighters.Add(fighter);
        }
    }

    /// <summary>Puts somebody on the nearest cell of its side with room for it, or on any when they were drawn; a big one makes a place of its own.</summary>
    private void Take(Fighter fighter, Cell middle, bool authored)
    {
        if (fighter is { Team: 1, Radius: 0, Who.Kind: ActorKind.Monster }
            && _own.Where(each => each.Kind == fighter.Who.Breed).Select(each => Arena.At(each.X, each.Y)).OfType<Cell>().FirstOrDefault(cell => StandingAt(cell) is null) is { } own && Arena.SideOf(own) == 1)
        {
            fighter.Cell = own;
            return;
        }

        Cell[] order = [.. Arena.Nearest(middle).Where(cell => !Arena.IsApart(cell) && !_own.Any(each => (each.X, each.Y) == (cell.X, cell.Y)))];
        if (_drawn)
            _lots.Shuffle(order);
        if (_itsOwn is var (breed, cells, lot) && fighter.Team == 1 && fighter.Who.Breed == breed)
        {
            Cell[] same = [.. cells];
            new Random(lot).Shuffle(same);
            order = [.. same, .. order.Except(same)];
        }
        bool IsOwn(Cell cell) => Arena.SideOf(cell) == fighter.Team;
        Cell FreeOne() => order.Where(cell => StandingAt(cell) is null).OrderBy(cell => IsOwn(cell) ? 0 : !Arena.MayStart(cell) ? 3 : Arena.SideOf(cell) is null ? 1 : 2).First();
        if (fighter.Radius == 0)
        {
            fighter.Cell = FreeOne();
            Arena.Give(fighter.Cell, fighter.Team);
            return;
        }

        bool IsClear(Cell cell) => HasRoom(fighter, cell) && fighter.Body(cell).All(part => Arena.At(part.X, part.Y) is not { } at || Arena.SideOf(at) is null || IsOwn(at));
        // Keep a large defender on a marked centre, leaving as many starts as possible for its pack.
        List<Cell> wide = authored
            ? [.. order.Where(cell => IsOwn(cell) && IsClear(cell)).OrderBy(cell =>
                fighter.Body(cell).Count(xy => Arena.At(xy.X, xy.Y) is { } part && IsOwn(part))).Take(1)]
            : [];
        if (wide.Count == 0)
            wide = [.. order.Where(IsClear).Take(1)];
        if (wide.Count == 0)
            wide = [.. order.Where(cell => HasRoom(fighter, cell)).OrderBy(cell => fighter.Body(cell).Count(part => Arena.At(part.X, part.Y) is { } at && Arena.SideOf(at) is not null && !IsOwn(at))).Take(1)];
        fighter.Cell = wide.Count > 0 ? wide[0] : FreeOne();
        foreach (Cell part in fighter.Body(fighter.Cell).Select(part => Arena.At(part.X, part.Y)).OfType<Cell>().Where(part => Arena.SideOf(part) is not null).ToList())
            Arena.Give(part, null);
        Arena.Give(fighter.Cell, fighter.Team);
    }

    /// <summary>Who is on a cell; not somebody whom another one there has taken up.</summary>
    public Fighter? StandingAt(Cell cell) => _fighters.FirstOrDefault(fighter => fighter.Alive && !fighter.Gone && fighter.CarriedBy is null && fighter.Covers(cell));

    /// <summary>Whether somebody could go to a cell.</summary>
    public bool IsFree(Cell cell) => IsFreeFor(cell, null, null);

    /// <summary>Whether a cell is one of the fight, walked on or not, with nobody and nothing on it (QN.a of the client).</summary>
    /// <param name="leaving">Who is not there any more, for one that thinks of casting from somewhere else.</param>
    internal bool IsEmpty(int x, int y, Fighter? leaving = null) => Arena.Aimed(x, y) is { } cell
        && !_fighters.Exists(each => each != leaving && each.Alive && !each.Gone && each.CarriedBy is null && each.Covers(cell))
        && !_zones.Exists(zone => zone.Fills && zone.Covers(cell));

    /// <summary>Whether the cells that the effects of a spell ask to be empty are so: with one of them that is not, the client does not let it be cast (fgy.a, tJW).</summary>
    private bool HasItsRoom(Fighter fighter, FightSpell spell, Cell from, Cell target) => spell.Effects.All(effect => !effect.WantsEmpty || !effect.IsAt(spell.Level)
        || EffectArea.Cells(effect.EmptyArea, effect.EmptySize, target, from == target ? fighter.Direction : Towards(from, target))
            .All(cell => IsEmpty(cell.X, cell.Y, from == fighter.Cell ? null : fighter)));

    private bool IsFreeFor(Cell cell, Fighter? who, Fighter? leaving) => Arena.At(cell.X, cell.Y) == cell
        && !_fighters.Exists(each => each != who && each != leaving && each.Alive && !each.Gone && each.CarriedBy is null && each.Covers(cell))
        && !_zones.Exists(zone => zone.Blocks && zone.Covers(cell));

    /// <summary>Whether somebody has room for the whole of its body with its middle on a cell; what it takes now is no hindrance.</summary>
    /// <param name="leaving">Somebody that goes away at the same time.</param>
    internal bool HasRoom(Fighter who, Cell cell, Fighter? leaving = null) => who.Radius == 0 ? leaving is null ? IsFree(cell) : IsFreeFor(cell, null, leaving)
        : who.Body(cell).All(each => Arena.At(each.X, each.Y) is { } part && Math.Abs(part.Altitude - cell.Altitude) <= Arena.Uneven && IsFreeFor(part, who, leaving));

    /// <summary>The cell of the body of somebody that is the nearest to another one: where a blow finds it first.</summary>
    internal Cell NearestOf(Fighter who, Cell from) => who.Radius == 0 ? who.Cell
        : Arena.At(Math.Clamp(from.X, who.Cell.X - who.Radius, who.Cell.X + who.Radius), Math.Clamp(from.Y, who.Cell.Y - who.Radius, who.Cell.Y + who.Radius)) ?? who.Cell;

    public Fighter? FighterOf(WakfuConnection client) => _fighters.FirstOrDefault(fighter => fighter.Who.Client == client && !fighter.Gone);

    /// <summary>The companions and the heroes there are, who come into sight before the fight says that they are in it.</summary>
    private void Bring(WakfuConnection? only = null, bool outside = false) => Show(_fighters.Where(fighter => !fighter.Gone), only, outside);

    /// <summary>The client of a player has its own heroes from before and puts them in by itself; it knows nothing of those of the others.</summary>
    private void Show(IEnumerable<Fighter> who, WakfuConnection? only, bool outside)
    {
        foreach (var some in who.GroupBy(fighter => fighter.Who.Hero is null ? null : fighter.Who.Client))
            if ((some.Key is null || some.Key != only) && some.Select(fighter => fighter.Arrival(Arena.World)).OfType<SpawnedActor>().ToList() is { Count: > 0 } arrivals)
                Tell(new ActorSpawn(arrivals), only: only, but: some.Key, outside: outside);
    }

    /// <summary>The companions, the heroes of others and the players who are cut off, for one who will not see them any more.</summary>
    public ActorDespawn? PartingsFor(WakfuConnection client) =>
        _fighters.Where(fighter => fighter.Who.Kind == ActorKind.Companion || fighter.Who.FromWave || _seenLate && fighter.Summoner is not null || IsPlayerThatGoes(fighter, client))
            .Select(fighter => (IsPlayerThatGoes(fighter, client) ? ActorKind.Player : ActorKind.Monster, fighter.Id)).ToList() is { Count: > 0 } gone ? new ActorDespawn(gone) : null;

    private bool IsPlayerThatGoes(Fighter fighter, WakfuConnection client) => fighter.Who.Hero is not null ? fighter.Who.Client != client : IsCutOff(fighter);

    private bool IsCutOff(Fighter fighter) => fighter.Who.Kind == ActorKind.Player && IsAbsent(fighter.Who.Client);

    public Task StartAsync() => DoAsync(() =>
    {
        Bring();
        Tell(Creation());
        Tell(new FightPlacementStart(Id, (int)PlacementTime.TotalMilliseconds));
        Tell(new FightCreationEnd(Id));                  // lets go of all said since the creation
        foreach (Fighter early in _fighters.Where(each => each.Ready && each.Who.Client is not null))
            Tell(new FighterReady(Id, early.Id, true));  // said before there was a fight to show it in
        if (_puzzle is not null)
            Begin();
        else
            AfterAsync(PlacementTime, Begin);
    });

    public Task PlaceAsync(WakfuConnection client, long who, Cell wanted) => DoAsync(() =>
    {
        if (!CanPlace(client) || _fighters.Find(each => each.Id == who && each.Who.Client == client) is not { Ready: false } fighter
            || Arena.At(wanted.X, wanted.Y) is not { } cell || Arena.SideOf(cell) != fighter.Team || cell == fighter.Cell)
            return;
        Fighter? there = StandingAt(cell);
        if (there is not null && there.Who.Client != client) // a player's own change places, nobody else's
            return;
        (Cell before, fighter.Cell) = (fighter.Cell, cell);
        Tell(new FighterPlaced(Id, fighter.Id, cell));
        if (there is null)
            return;
        there.Cell = before;
        Tell(new FighterPlaced(Id, there.Id, before));
    });

    public Task ReadyAsync(WakfuConnection client, bool ready) => DoAsync(() =>
    {
        if (!CanPlace(client))
            return;
        foreach (Fighter fighter in _fighters.Where(each => each.Who.Client == client && !each.Gone))
        {
            fighter.Ready = ready;
            Tell(new FighterReady(Id, fighter.Id, ready));
        }

        if (_fighters.All(each => each.Ready))
            Begin();
    });

    /// <summary>Somebody comes to help one of those who are taking place.</summary>
    /// <param name="mayEnter">Whether the players of a locked side let it in.</param>
    /// <returns>Zero, or why not: one of <see cref="FightJoinError"/>.</returns>
    public async Task<int> JoinAsync(Challenger who, long beside, Func<IEnumerable<WakfuConnection>, bool> mayEnter)
    {
        int error = 0;
        await DoAsync(() => error = Join(who, beside, mayEnter));
        return error;
    }

    private int Join(Challenger who, long beside, Func<IEnumerable<WakfuConnection>, bool> mayEnter)
    {
        // Rift parties enter together. Their bonuses already reflect the admitted roster.
        if (_phase != FightPhase.Placement || RiftBattle is not null)
            return FightJoinError.OnlyDuringPlacement;
        if (IsGame || SoloEncounter(Against))
            return FightJoinError.Full;                  // for one only, whose spells are those of the game
        if (_fighters.Find(fighter => fighter.Id == beside && fighter.Present) is not { } friend)
            return FightJoinError.NotInFight;
        // Departed fighters keep their slot for the result. Never allocate a second one for the same id.
        if (_fighters.Exists(fighter => fighter.Id == who.Id))
            return FightJoinError.NoRoom;
        List<WakfuConnection> side = [.. PlayersOf(friend.Team)];
        if (side.Count == 0)
            return FightJoinError.MonsterTeam;
        if (_fighters.Count(fighter => fighter.Team == friend.Team && !fighter.Gone) >= MostPlayers)
            return FightJoinError.Full;
        if (_locked[friend.Team] && !mayEnter(side))
            return FightJoinError.Locked;
        List<Cell> free = [.. Arena.Nearest(friend.Cell).Where(cell => Arena.SideOf(cell) == friend.Team && StandingAt(cell) is null).Take(1)];
        if (free.Count == 0)
            return FightJoinError.NoRoom;
        var fighter = new Fighter(who, friend.Team, free[0]) { Direction = friend.Direction };
        _fighters.Add(fighter);
        if (!who.IsPlayer)
        {
            fighter.Ready = _fighters.Exists(each => each.Who.IsPlayer && each.Who.Client == who.Client && each.Ready);
            Show([fighter], only: null, outside: true);
            Tell(new FightJoin(Id, fighter.Id, NumberOf(fighter.Team), SheetOf(fighter).Pack(_fighters.Count - 1)), outside: true);
            return 0;
        }

        Forget(who.Client!);
        Bring(only: who.Client);
        Tell(new FightJoin(Id, fighter.Id, NumberOf(fighter.Team), SheetOf(fighter).Pack(_fighters.Count - 1)), but: who.Client, outside: true);
        ShowPlacement(who.Client!);
        return 0;
    }

    /// <summary>Tells a player of a fight whose places are being taken.</summary>
    private void ShowPlacement(WakfuConnection client)
    {
        Tell(Creation(), only: client);
        Tell(new FightPlacementStart(Id, PlacementLeft()), only: client);
        Tell(new FightCreationEnd(Id), only: client);
        foreach (Fighter ready in _fighters.Where(each => !each.Gone && each.Ready && each.Who.Client is not null))
            Tell(new FighterReady(Id, ready.Id, true), only: client);
    }

    private int PlacementLeft() => (int)Math.Max(0, (PlacementTime - _clock.GetElapsedTime(_started)).TotalMilliseconds);

    // A hero can change sides while its player still controls another fighter.
    // Broadcasts and acknowledgements count connections across the whole fight.
    private IEnumerable<WakfuConnection> PlayersOf(int? team = null) =>
        _fighters.Where(fighter => !fighter.Gone && (team is null || fighter.Team == team))
            .Select(fighter => fighter.Who.Client).OfType<WakfuConnection>().Distinct();

    /// <summary>Who answers for the side of somebody.</summary>
    public async Task<WakfuConnection?> LeaderAsync(long beside)
    {
        WakfuConnection? leader = null;
        await DoAsync(() => leader = _fighters.Find(fighter => fighter.Id == beside) is { } friend ? PlayersOf(friend.Team).FirstOrDefault() : null);
        return leader;
    }

    /// <param name="byItself">By an option of the player, and not by its hand.</param>
    public Task LockAsync(WakfuConnection client, bool locked, bool byItself = false) => DoAsync(() =>
    {
        if (FighterOf(client) is not { } fighter || !CanPlace(client) || _locked[fighter.Team] == locked)
            return;
        _locked[fighter.Team] = locked;
        Tell(new FightLock(Id, locked, fighter.Id, NumberOf(fighter.Team), byItself), outside: true);
    });

    /// <summary>Marks a cell for those of the side of a player, or takes the mark away.</summary>
    public Task MarkAsync(WakfuConnection client, Cell cell, byte shape, bool stays) => DoAsync(() =>
    {
        if (FighterOf(client) is not { } marker)
            return;
        foreach (WakfuConnection friend in _fighters.Where(each => each.Team == marker.Team).Select(each => each.Who.Client).OfType<WakfuConnection>().Distinct())
            Tell(new FightMark(Id, cell, marker.Id, shape, stays), only: friend);
    });

    public Task ShowAsync(WakfuConnection client, Cell cell) => DoAsync(() =>
    {
        if (FighterOf(client) is { } by && Arena.At(cell.X, cell.Y) is { } shown)
            foreach (WakfuConnection friend in PlayersOf(by.Team).ToList())
                Tell(new CellShown(Id, shown, by.Id), only: friend);
    });

    public Task CallAsync(WakfuConnection client, bool calling) => DoAsync(() =>
    {
        if (FighterOf(client) is not { } fighter || !CanPlace(client))
            return;
        _calling[fighter.Team] = calling;
        Tell(new FightHelpCall(Id, fighter.Id, calling), outside: true);
    });

    /// <summary>Somebody who is not in it comes to see it, or goes out of sight of it.</summary>
    public Task LookAsync(WakfuConnection client, bool near)
    {
        if (near == _onlookers.ContainsKey(client) || _watchers.ContainsKey(client))
            return Task.CompletedTask;
        return DoAsync(() =>
        {
            if (!near && _onlookers.TryRemove(client, out _))
            {
                Tell(new FightEnd(Id, NextNumber(), [], []), only: client);
                if (PartingsFor(client) is { } gone)
                    Tell(gone, only: client);
            }
            else if (near && _phase != FightPhase.Over && _fighters.All(fighter => fighter.Who.Client != client) && _onlookers.TryAdd(client, 0))
            {
                Bring(only: client);
                Tell(Outside(), only: client);
                // With this its client offers to go there too, when somebody of its party is in it.
                if (_phase == FightPhase.Placement)
                    Tell(new FightPlacementStart(Id, PlacementLeft()), only: client);
                Tell(new FightCreationEnd(Id), only: client);
            }
        });
    }

    /// <summary>One of those who look on wants to see all of it.</summary>
    public Task WatchAsync(WakfuConnection client) => DoAsync(() =>
    {
        if (_phase == FightPhase.Over || !_onlookers.TryRemove(client, out _) || !_watchers.TryAdd(client, 0))
            return;
        _seenLate = true;
        Bring(only: client);
        Tell(new FightWatched(Creation() with { Timeline = Now() }, _phase == FightPhase.Placement ? FightStage.Placement : FightStage.Going, Speed()), only: client);
    });

    /// <summary>Somebody has seen enough, and is one of those around again.</summary>
    /// <returns>Whether it was watching.</returns>
    public bool StopWatching(WakfuConnection client) => _watchers.TryRemove(client, out _) && _onlookers.TryAdd(client, 0);

    public bool IsWatching(WakfuConnection client) => _watchers.ContainsKey(client);

    /// <summary>Somebody is no longer there to be told anything.</summary>
    public void Forget(WakfuConnection client)
    {
        _onlookers.TryRemove(client, out _);
        _watchers.TryRemove(client, out _);
    }

    private long FirstOn(int team) => _fighters.Find(fighter => fighter.Team == team && fighter.Present && fighter.Summoner is null)?.Id
        ?? _fighters.Find(fighter => fighter.Team == team && !fighter.Gone)?.Id ?? 0;

    /// <summary>The ground, with the starting cells of each side under the number the client knows it by.</summary>
    private FightGround Describe(IReadOnlyList<Cell> standing)
    {
        FightGround ground = Arena.Describe(standing);
        return ground with { Sides = [.. ground.Sides.Select(side => side == FightGround.NoSide ? side : (byte)NumberOf(side))] };
    }

    internal OutsideFight Outside() => new(
        Id, Kind, _phase == FightPhase.Placement ? FightStage.Placement : FightStage.Going, Describe([]),
        [.. _fighters.Where(fighter => fighter.Present && fighter.Summoner is null).Select(fighter => (fighter.Id, NumberOf(fighter.Team)))],
        FirstOn(0), FirstOn(1))
    {
        Locked = [_locked[NumberOf(0)], _locked[NumberOf(1)]], Calling = [_calling[NumberOf(0)], _calling[NumberOf(1)]], Round = _round, Border = BorderArea, Since = _clock.GetUtcNow() - _clock.GetElapsedTime(_started),
    };

    public Task WalkAsync(WakfuConnection client, IReadOnlyList<Cell> path) => DoAsync(() =>
    {
        if (Mine(client) is not { } fighter || path.Count == 0)
        {
            StayPut(client);
            return;
        }

        List<Cell> way = path[0] == fighter.Cell ? [.. path] : [fighter.Cell, .. path];
        if (!Walk(fighter, way))
            StayPut(client);
        else if (Current is { Alive: false })
            EndTurn();
    });

    public Task CastAsync(WakfuConnection client, long spellUid, Cell target) => DoAsync(() =>
    {
        if (Mine(client) is { } fighter
            && fighter.Castable.FirstOrDefault(spell => spell.Uid == spellUid) is { } spell
            && Arena.Aimed(target.X, target.Y) is { } cell && Cast(fighter, spell, cell))
        {
            if (Current is { Alive: false } || IsCutShort)   // some give themselves up for others
                EndTurn();
            return;
        }

        Log($"fight {Id}: spell {spellUid} at {target.X},{target.Y} is not cast: {WhyNot(Mine(client), spellUid, target)}");
    });

    public Task UseItemAsync(WakfuConnection client, long uid, Cell target) => DoAsync(() =>
    {
        if (Mine(client) is { } fighter && fighter.Who.Weapons.FirstOrDefault(weapon => weapon.Uid == uid) is { } weapon
            && Arena.Aimed(target.X, target.Y) is { } cell && Cast(fighter, weapon, cell))
        {
            if (Current is { Alive: false } || IsCutShort)
                EndTurn();
            return;
        }
        Log($"fight {Id}: item {uid} is not used at {target.X},{target.Y}");
    });

    public Task PassAsync(WakfuConnection client) => DoAsync(() =>
    {
        if (Mine(client) is not null)
            EndTurn();
    });

    /// <summary>The server plays the turn of one of its own players, as it does those of the monsters, and ends it.</summary>
    /// <returns>Whether it was its turn.</returns>
    internal async Task<bool> PlayAsync(WakfuConnection client)
    {
        bool played = false;
        await DoAsync(() =>
        {
            if (Mine(client) is not { } fighter)
                return;
            played = true;
            MonsterMind.Play(this, fighter);
            if (_phase == FightPhase.Going)
                EndTurn();
        });
        return played;
    }

    /// <summary>Tells a client that has lost track of the turns how they stand.</summary>
    public async Task RecoverAsync(WakfuConnection client)
    {
        FightTimeline? now = null;
        await DoAsync(() => now = Now());
        await client.SendAsync(new FightTimelineNow(Id, now!));
    }

    /// <summary>A player goes away from the fight, or from the game: it counts as beaten.</summary>
    /// <returns>How it was when it went, if the fight goes on without it.</returns>
    public async Task<Fighter?> LeaveAsync(WakfuConnection client)
    {
        Fighter? gone = null;
        await DoAsync(() =>
        {
            if (_phase == FightPhase.Over || FighterOf(client) is not { } fighter)
                return;
            List<Fighter> all = [.. _fighters.Where(each => each.Who.Client == client && !each.Gone)];
            // Surrender is final for the whole party, even if a death reaction
            // tries to revive the player or a hero before the fight is resolved.
            _outOfPlay.UnionWith(all);
            foreach (Fighter each in all.Where(each => each.Alive))
            {
                each.Fall();
                Dies(each, each);
            }

            if (Finish())
                return;
            gone = fighter;
            foreach (Fighter each in all)
            {
                (each.Gone, each.Ready) = (true, true);
                Tell(new FighterFled(Id, NextNumber(), each.Id), outside: true);
            }

            Tell(new FightEnd(Id, NextNumber(), [.. _fighters.Where(each => !all.Contains(each) && each.Alive && each.Summoner is null).Select(each => each.Id)], [.. all.Select(each => each.Id)]), only: client);
            if (_phase == FightPhase.Placement && _fighters.All(each => each.Ready))
                Begin();
            else if (!_between && Current is { Alive: false })
                EndTurn();
        });
        return gone;
    }

    /// <summary>
    /// A client that has asked for a walk takes no other until it is told of one, or of where its fighter is (ffP and ffQ of dbZ, and
    /// aVz, in the client): without this a refused step leaves it standing for the rest of the turn.
    /// </summary>
    private void StayPut(WakfuConnection client)
    {
        if ((OwnsTurn(client) ? Current : FighterOf(client)) is { Gone: false } fighter)
            Tell(new FighterPlaced(Id, fighter.Id, fighter.Cell), only: client);
    }

    /// <summary>Walks as much of a way as can be walked; false when it cannot even start.</summary>
    public bool Walk(Fighter fighter, IReadOnlyList<Cell> way)
    {
        if (Over || !fighter.Alive || fighter.Gone || fighter.Has(FightProperty.DoesNotMove)
            || way.Count < 2 || way[0] != fighter.Cell)
            return false;
        bool rides = Rides(fighter, way);
        if (!rides && fighter.Has(FightProperty.OnlyOnRails))
            return false;
        _setOff = 0;
        int start = 0;
        while (start < way.Count - 1 && !Over && fighter.Alive && !fighter.Gone
            && !fighter.Has(FightProperty.DoesNotMove) && fighter.Cell == way[start])
        {
            int moved = WalkSegment(fighter, way, start, rides, out bool interrupted);
            if (moved == 0)
                break;
            start += moved;
            if (interrupted)
                break;
        }
        return start > 0;
    }

    // Keep an ordinary walk in one packet. Stop at a ground transition to
    // resolve its effects before committing to the rest of the path.
    private int WalkSegment(Fighter fighter, IReadOnlyList<Cell> way, int start, bool rides, out bool interrupted)
    {
        interrupted = false;
        // On rails it is the whole way that is rounded, whatever stops there are in it.
        int Price(int steps) => rides ? RailCost(fighter, start + steps) - RailCost(fighter, start) : steps;
        if (way.Count == 2 && way[1] != fighter.Cell && fighter.WakfuPoints >= DialCost && IsOnOwnHour(fighter, way[0]) && IsOnOwnHour(fighter, way[1]) && IsFree(way[1]))
            return GoByDial(fighter, way[1]) ? 1 : 0;
        List<Cell> done = [fighter.Cell];
        List<Fighter> lockers = [], escaped = [];
        int lostAction = 0, lostMovement = 0, reach = rides ? fighter.MovementPoints : fighter.Reach;
        bool byGate = way.Count == 2 && !Arena.Around(fighter.Cell).Contains(way[1]) && fighter.MovementPoints > 0 && IsFree(way[1])
            && !fighter.Has(FightProperty.CannotUseGates) && GateAt(fighter.Cell) is { } gate && GateAt(way[1])?.Caster.Team == gate.Caster.Team;
        if (byGate)
        {
            // The way through a portal is one cell more, from which whoever holds one takes its toll as from any other.
            (lostAction, lostMovement) = LossAt(fighter, fighter.Cell);
            if (lostAction > fighter.ActionPoints || lostMovement + 1 > fighter.MovementPoints)
                return 0;
            if (lostAction + lostMovement > 0 && LockedBy(fighter, fighter.Cell).FirstOrDefault() is { } keeps)
                lockers.Add(keeps);
            done.Add(way[1]);
        }
        bool crossing = false;
        for (int i = start + 1; !byGate && i < way.Count; i++)
        {
            Cell next = way[i];
            (int action, int movement) = LossAt(fighter, done[^1]);
            if (!Arena.Around(done[^1]).Contains(next) || !HasRoom(fighter, next) || lostAction + action > fighter.ActionPoints || lostMovement + movement + Price(done.Count) > reach)
                break;
            (lostAction, lostMovement) = (lostAction + action, lostMovement + movement);
            if (LockedBy(fighter, done[^1]).FirstOrDefault() is { } holds)
                (action + movement > 0 ? lockers : escaped).Add(holds);
            done.Add(next);
            if (i + 1 < way.Count && lostMovement + Price(done.Count) <= reach
                && CrossesGround(fighter, done[^2], next) && Arena.Around(next).Contains(way[i + 1]) && HasRoom(fighter, way[i + 1]))
            {
                crossing = true;
                break;
            }
        }

        if (done.Count < 2)
            return 0;
        int spent = byGate ? 1 + lostMovement : rides ? Price(done.Count - 1) + lostMovement : fighter.CostOf(done.Count - 1 + lostMovement);
        fighter.MovementPoints -= spent;
        fighter.ActionPoints -= lostAction;
        Cell before = fighter.Cell;
        fighter.Cell = done[^1];
        if (!byGate)
            (fighter.Direction, fighter.HasWalkedLast) = (Towards(done[^2], done[^1]), true);
        Tell(new FighterMove(Id, NextNumber(), fighter.Id, fighter.Direction, done) { Way = byGate ? FighterMove.ThroughGate : rides ? FighterMove.OnRails : FighterMove.Walking });
        Tell(EffectExecution.Spend(Id, NextNumber(), fighter.Id, lostAction, spent, 0));
        PutDown(fighter.CarriedBy);
        if (!byGate)
            Step(fighter, done);
        RaisePaid(fighter, 0, done.Count - 1, 0, null);
        RaiseLockCost(fighter, lostAction, lostMovement);
        foreach (Fighter holds in lockers.Where(holds => holds.Present && fighter.Present))
            Raise(FightEvent.Locked, holds, fighter);
        foreach (Fighter holds in escaped.Where(holds => holds.Present && fighter.Present))
            Raise(FightEvent.Escapes, fighter, holds);
        if (byGate && fighter.Present)
            Raise(FightEvent.ThroughGate, fighter, fighter);
        // A displacement during payment has already resolved its own landing.
        if (fighter.Present && fighter.Cell == done[^1])
            Moved(fighter, before, stops: !crossing);
        if (crossing && fighter.Present && fighter.Cell == done[^1] && !Over)
        {
            var loss = LossAt(fighter, fighter.Cell);
            interrupted = fighter.Has(FightProperty.DoesNotMove) || fighter.ActionPoints < loss.Action
                || (rides ? fighter.MovementPoints < loss.Movement + Price(done.Count) - Price(done.Count - 1) : fighter.Reach <= loss.Movement) || !HasRoom(fighter, way[start + done.Count]);
            if (interrupted)
                StoppedAtCrossing(fighter, before);
        }
        Tell(new FightActionsEnd(Id));
        Finish();
        return done.Count - 1;
    }

    /// <summary>What waits for each step is set off on each of the cells of a way, one after another.</summary>
    private void Step(Fighter fighter, List<Cell> way)
    {
        var step = Happening.Of(FightEvent.Steps, fighter, fighter);
        if (!Holders.Any(holder => holder.Lasting.Exists(each => each.Waits && Meets(each.Effect, (int)Moment.Event, step))))
            return;
        foreach (Cell cell in way.Skip(1))
        {
            fighter.Cell = cell;
            Raise(step, Moment.Event);
            if (!fighter.Present || fighter.Cell != cell)
                return;
        }
    }

    public bool CanCast(Fighter fighter, FightSpell spell, Cell from, Cell target) =>
        LegalPlay(fighter, spell.Id, target) && CanPay(fighter, spell, target) && InReach(fighter, spell, from, target)
            && (from != fighter.Cell || MeetsCondition(fighter, spell, target));

    internal bool CanPay(Fighter fighter, FightSpell spell, Cell target) =>
        !(fighter == _patient && spell.Id == 4057 && _zones.Exists(z => z.Row.Id == 630))
        && !Over && fighter.Alive && !fighter.Gone && !fighter.Has(FightProperty.CannotCast) && Arena.Aimed(target.X, target.Y) == target
            && fighter.ActionPoints >= spell.Cost && fighter.MovementPoints >= spell.MovementCost && fighter.WakfuPoints >= spell.WakfuCost
            && (spell.StasisCost <= 0 || fighter.Stat(FighterStat.StasisPoints) >= spell.StasisCost) && fighter.HasBreezeFor(spell)
            && (!spell.OnFreeCellOnly || IsFree(target)) && fighter.HasLeft(spell, target, StandingAt(target));

    internal bool InReach(Fighter fighter, FightSpell spell, Cell from, Cell target) =>
        (Reaches(fighter, spell, from, target, from != fighter.Cell ? fighter : null) || ExitGate(fighter, spell, from, target) is not null) && HasItsRoom(fighter, spell, from, target);

    internal bool MeetsCondition(Fighter fighter, FightSpell spell, Cell target) =>
        spell.Criterion.Length == 0 || Holds(fighter, spell, target);

    /// <summary>What a refused spell lacked, for the log.</summary>
    private string WhyNot(Fighter? fighter, long spellUid, Cell target) =>
        fighter is null ? "it is not its turn"
        : fighter.Castable.FirstOrDefault(each => each.Uid == spellUid) is not { } spell ? "not one of its spells"
        : !LegalPlay(fighter, spell.Id, target) ? "ineligible Bworkball target or possession"
        : !Reaches(fighter, spell = ResolveCast(fighter, spell, target), fighter.Cell, target) ? $"out of reach{(Sees(fighter.Cell, target) ? "" : " or of sight")}"
        : spell.OnFreeCellOnly && !IsFree(target) ? "the cell is taken"
        : !HasItsRoom(fighter, spell, fighter.Cell, target) ? "a cell that it wants empty is taken"
        : !fighter.HasLeft(spell, target, StandingAt(target)) ? "cast enough already"
        : spell.Criterion.Length > 0 && !Holds(fighter, spell, target) ? "its condition does not hold"
        : "not enough points";

    /// <summary>Whether what a spell asks to be cast holds, for whoever is on the cell or for something left there.</summary>
    private bool Holds(Fighter fighter, FightSpell spell, Cell target)
    {
        bool gate = spell.Criterion.Contains("UseGateEffect", StringComparison.OrdinalIgnoreCase) && OriginFor(fighter, spell, target) is not null;
        return _zones.Where(zone => zone.Cell == target).Select(zone => zone.Body).Prepend(StandingAt(target))
            .Any(each => Criterion.Holds(spell.Criterion, new FightQuestions(this, fighter, each, target, spell, spell.Level, viaGate: gate).Answer));
    }

    private bool Reaches(Fighter fighter, FightSpell spell, Cell from, Cell target, Fighter? leaving = null)
    {
        int far = Arena.Distance(from, target);
        int most = Math.Max(spell.MinRange, spell.MaxRange + (spell.RangeCanGrow ? fighter.Stat(FighterStat.Range) : 0));
        return (far == 0 ? spell.OnItself || spell.MinRange == 0 : far >= spell.MinRange && far <= most)
            && spell.IsAligned(from, target)
            && (!spell.NeedsSight || Sees(from, target, leaving));
    }

    private Zone? GateAt(Cell cell) => _zones.Find(zone => zone.IsGate && zone.Cell == cell);

    /// <summary>Where a spell comes out when it goes in by a portal of one's side within its reach: another one from which it reaches the cell.</summary>
    private Zone? ExitGate(Fighter fighter, FightSpell spell, Cell from, Cell target)
    {
        if (_zones.Count == 0 || fighter.Has(FightProperty.CannotUseGates))
            return null;
        List<Zone> gates = [.. _zones.Where(zone => zone.IsGate && zone.Caster.Team == fighter.Team && IsFree(zone.Cell))];
        return gates.Where(way => way.Cell != target && Reaches(fighter, spell, way.Cell, target)
            && gates.Exists(entry => entry.Cell != way.Cell && Reaches(fighter, spell, from, entry.Cell))).MinBy(way => Arena.Distance(way.Cell, target));
    }

    internal Cell? OriginFor(Fighter fighter, FightSpell spell, Cell target) =>
        _zones.Count == 0 || Reaches(fighter, spell, fighter.Cell, target) ? null : ExitGate(fighter, spell, fighter.Cell, target)?.Cell;

    /// <summary>Where the spell being cast comes out of a portal, if it goes by one.</summary>
    internal Cell? CastFrom { get; private set; }

    public bool Cast(Fighter fighter, FightSpell spell, Cell target)
    {
        spell = ResolveCast(fighter, spell, target);
        if (!CanCast(fighter, spell, fighter.Cell, target))
            return false;
        CastChecked(fighter, spell, target);
        return true;
    }

    // Execute the selected cast after checking cost, reach and condition. Do not roll it again.
    internal void CastChecked(Fighter fighter, FightSpell spell, Cell target)
    {
        Cell? cameFrom = CastFrom;
        CastFrom = OriginFor(fighter, spell, target);
        bool critical = spell.CriticalEffects.Count > 0 && Luck(fighter.Stat(FighterStat.CriticalHit));
        FightSpell? before = Casting;
        (Casting, _setOff) = (spell, 0);
        if (target != fighter.Cell)
            (fighter.Direction, fighter.HasWalkedLast) = (Towards(fighter.Cell, target), false);
        Tell(spell.IsItem ? new FightItemUse(Id, NextNumber(), fighter.Id, spell.Id, spell.Level, target) { Critical = critical }
            : new SpellCast(Id, NextNumber(), fighter.Id, spell.Uid, spell.Id, spell.Level, target) { Critical = critical });
        if (!spell.IsItem)
            Tell(new SpellCastNotice(Id, NextNumber(), fighter.Id, spell.Uid, spell.Id, spell.Level, target) { Critical = critical });
        try
        {
            (Cell, Fighter?) aimed = (target, StandingAt(target));
            Happening CastEvent(int id) => new(new HashSet<int> { id }, fighter, fighter)
                { Aimed = aimed, Spell = spell, Critical = critical };
            Happening start = CastEvent(spell.IsItem ? FightEvent.BeforeWeapon : FightEvent.BeforeCast);
            Raise(start, Moment.Event); // with all its points still, which the Hand of the Xelor counts
            if (start.Elsewhere is { } elsewhere)
                (target, aimed) = (elsewhere, (elsewhere, StandingAt(elsewhere)));
            fighter.Spend(spell, target, aimed.Item2);
            TellCost(fighter, spell);
            RaisePaid(fighter, spell.Cost, spell.MovementCost, spell.WakfuCost, spell);
            if (fighter.Alive && !fighter.Gone && !Over)
            {
                if (critical)
                    Raise(CastEvent(FightEvent.CriticalHit), Moment.Event);
                if (!spell.IsItem)
                    Raise(new Happening(new HashSet<int> { FightEvent.SpellBegins }, fighter, StandingAt(target)) { Spell = spell, Critical = critical }, Moment.BeforeWorkingOut);
                if (!PlayBall(fighter, spell.Id, target))
                    new SpellRun(this, spell, critical).Go(fighter, target);
                Raise(CastEvent(spell.IsItem ? FightEvent.AfterWeapon : FightEvent.AfterCast), Moment.Event);
            }
        }
        finally
        {
            (Casting, CastFrom) = (before, cameFrom);
        }
        Tell(new FightActionsEnd(Id));
        Finish();
    }

    // A nested effect uses its own resolved costs and identity. It neither
    // starts a player action nor resets the reaction budget of its parent.
    internal bool CastWithin(Fighter fighter, FightSpell spell, Cell cell, bool pays)
    {
        if (_castsWithin >= MostCastsWithin)
            return false;
        var parent = (Casting, CastFrom);
        _castsWithin++;
        try
        {
            CastFrom = null;
            Casting = ResolveCast(fighter, spell, cell);
            if (pays)
            {
                if (fighter.ActionPoints < Casting.Cost || fighter.MovementPoints < Casting.MovementCost || fighter.WakfuPoints < Casting.WakfuCost
                    || Casting.StasisCost > 0 && fighter.Stat(FighterStat.StasisPoints) < Casting.StasisCost || !fighter.HasBreezeFor(Casting))
                    return false;
                // Paid monster reactions such as Forced Escape use their own cooldown.
                // Reserve it before payment listeners can trigger another cast.
                if (fighter.Who.Kind == ActorKind.Monster && Casting.Cooldown > 0)
                {
                    var target = StandingAt(cell);
                    if (!fighter.HasLeft(Casting, cell, target))
                        return false;
                    fighter.Spend(Casting, cell, target);
                    TellCost(fighter, Casting);
                    RaisePaid(fighter, Casting.Cost, Casting.MovementCost, Casting.WakfuCost, Casting);
                }
                else
                    Pay(fighter, Casting);
                if (!fighter.Alive || fighter.Gone || Over)
                    return false;
            }
            // Its client does nothing by itself with an effect that casts (fdo, whose method eKt.a is empty there): without being told of the
            // cast it only shows the blows, and whoever gives them stands still. INFERRED for the players' own, which stay as they were.
            if (fighter.Who.Kind == ActorKind.Monster)
            {
                Tell(new SpellCast(Id, NextNumber(), fighter.Id, Casting.Uid, Casting.Id, Casting.Level, cell));
                Tell(new SpellCastNotice(Id, NextNumber(), fighter.Id, Casting.Uid, Casting.Id, Casting.Level, cell));
            }
            new SpellRun(this, Casting).Go(fighter, cell);
            return true;
        }
        finally
        {
            _castsWithin--;
            (Casting, CastFrom) = parent;
        }
    }

    /// <summary>How many spells are being cast by one another, and how many may be: each of them is played whole.</summary>
    private const int MostCastsWithin = 4;
    private int _castsWithin;

    /// <summary>A spell as it is cast now: some cost or reach something else while a condition holds.</summary>
    internal FightSpell ResolveCast(Fighter fighter, FightSpell spell, Cell target)
    {
        FightSpell now = spell;
        foreach (var (criterion, cast) in spell.Others)
            if (Criterion.Holds(criterion, new FightQuestions(this, fighter, StandingAt(target), target, spell, spell.Level).Answer))
                now = cast;
        return now;
    }

    internal bool OwnsTurn(WakfuConnection client) => !_between && !_skippingTurn && Current is { } fighter && PlayerOf(fighter) == client;

    private Fighter? Mine(WakfuConnection client) => OwnsTurn(client) && !IsAbsent(client) ? Current : null;

    /// <summary>
    /// The bag of a lesson says how it is won. The client has the words and not when they are said, and what is seen of the game has no order to it, now in the
    /// first round and now in the third: here it is in the first one and in every other one after it, for who does not find out.
    /// </summary>
    private void SayTheLesson()
    {
        if (Against?.Ordeal.Says is > 0 and var text && _round % 2 == 1 && _fighters.Find(each => each.Team == 1 && each.Present) is { } bag)
            Tell(new FighterSays(Id, NextNumber(), bag.Id, text, false));
    }

    private void Begin()
    {
        if (_phase != FightPhase.Placement)
            return;
        _phase = FightPhase.Going;
        _order = TurnOrder.Of(this, [.. _fighters.Where(each => each.Present)]);
        Tell(new FightPlacementEnd(Id), outside: true);
        Tell(new FightStart(Id, 0));
        DrawEdge();
        LayWhatWasThere();
        foreach (Fighter fighter in _fighters.ToList())
            foreach (FightSpell passive in fighter.Who.Passives)
                if (fighter.Present && _puzzle is not { IsDance: true } and not { IsCitron: true })
                    new SpellRun(this, passive).Stand(fighter);
        OpenContest();
        HideMimic();
        if (_puzzle is { IsCitron: true })
            OpenCitron();
        if (_puzzle is { Mark: > 0 } && _fighters[0].Who.Passives is [.., var game] && game.AreaOf(_puzzle.Mark) is { } mark)
            foreach (IReadOnlyList<int> cell in _puzzle.Targets.Concat(_puzzle.Fetch))
                Leave(new SpellRun(this, game), Puzzle.Marking, mark, _fighters[0], Puzzle.At(cell), 1, 0, null, null);
        if (_puzzle is { Kitchen: > 0 })
            OpenKitchen();
        if (_puzzle is { Bworkball: > 0 })
            OpenField();
        if (NestLesson is { } lesson && _fighters.Find(f => f.Team == 1 && f.Who.Breed == NannyLarva) is { } nanny)
            OpenNest(lesson, nanny);
        foreach (var carrier in _fighters.Where(IsCrateCarrier))
            carrier.CarriesConvoyCrate = true;
        OpenHideout();
        OpenQuarantine();
        OfferChallenges();
        OfferArtifacts(0);
        foreach (IToClient said in Watch?.Opens ?? [])
            Tell(said);
        Broadcast(FightEvent.FightStart);
        if (Finish())
            return;
        NewRound();
        if (!Finish())
            NextTurn();
    }

    /// <summary>What makes the start of a turn of somebody, or its end, go by as if it was not one (the flags 1 and 2 of fbu in the client).</summary>
    private static Lasting? Quiet(Fighter fighter, bool atStart) =>
        fighter.Lasting.Find(each => each.Effect.Action == EffectAction.QuietTurn && each.Value == (atStart ? QuietStart : QuietEnd));

    internal const int QuietStart = 1, QuietEnd = 2;

    /// <summary>Whether somebody plays again before the round is over.</summary>
    internal bool PlaysAgain(Fighter fighter) => _order.FindIndex(_turn + 1, each => each == fighter) >= 0;

    /// <summary>
    /// One turn more for somebody in this round, so many places after another; nothing when that place has gone by.
    /// </summary>
    internal bool PlayMore(Fighter fighter, Fighter caster, SpellEffect effect, int after, SummonedAfter from)
    {
        if (Current is not { } now || !fighter.Present || fighter.Has(FightProperty.HasNoTurns))
            return false;
        List<int> places = [.. _order.Index().Where(each => each.Item.Present).Select(each => each.Index)];
        int first = _order.IndexOf(caster);
        int start = from switch { SummonedAfter.Current => places.IndexOf(_turn), SummonedAfter.Caster => places.IndexOf(first), _ => 0 };
        int place = start + after;
        if (start < 0 || place > places.Count || place <= places.IndexOf(_turn))
            return false;
        _order.Insert(place == places.Count ? _order.Count : places[place], fighter);
        Show(caster, fighter, effect, after);
        return true;
    }

    /// <summary>The one who plays has cast something that ends its turn at once.</summary>
    internal bool IsCutShort => _cutShort && !Over;
    private bool _cutShort;

    /// <summary>
    /// A turn to skip that is over before its next one, for who is in the middle of one: it can only be this one that ends, as when the
    /// Sram lets its Double play before it goes on.
    /// </summary>
    internal bool CutShort(Fighter fighter) =>
        !_between && Casting is not null && Current == fighter && PlayerOf(fighter) is not null && (_cutShort = true);

    internal void NewRound()
    {
        _round++;
        if (_citron != null && !_citron.Frightened(_round))
            ChangeJellies(false);
        Tell(new FightRound(Id, NextNumber(), _round, Timeline(NobodyYet)), outside: true);
        AgeOfTheFallen();
        Tell(new FightActionsEnd(Id));
        Broadcast(FightEvent.RoundStart);
        SayTheLesson();
        ShowScore(again: true);
        if (_round == 1 && _puzzle is { Kitchen: 1 })
            Tell(new SceneMoment(1719, 14916));
        // Joining before FightRound gives the new fighter a turn in the previous round on the client.
        if (_round > 1 && _puzzle is { Kitchen: > 0 })
            SendLarva();
    }

    private void EndTurn()
    {
        if (_round == 1 && _puzzle is { Kitchen: 1 })
            Tell(new SceneMoment(1719, 14917));
        Fighter ended = Current!;
        CloseTurn(ended);
        if (Watch?.TurnOver(ended) is { } said)
            Tell(said);
        if (!Finish())
            WaitForPlayers();
    }

    /// <summary>How long a turn that is over is waited for, until every client has shown it.</summary>
    internal static TimeSpan ShowTime { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>The ends of turns each player has still to say it has shown.</summary>
    private readonly Dictionary<WakfuConnection, int> _toShow = [];
    private bool _between;

    /// <summary>
    /// Goes on to the next turn once every client has shown the last one: a client that is told of a turn while somebody
    /// still falls in the one before counts the fallen one in, and loses the order of the turns.
    /// </summary>
    private void WaitForPlayers()
    {
        _between = true;
        if (!HaveAllShown())
            AfterAsync(ShowTime, _toShow.Clear);         // whoever is still falling is waited for all the same
    }

    private bool HaveAllShown() => PlayersOf().All(player => _absent.ContainsKey(player) || _toShow.GetValueOrDefault(player) <= 0);

    /// <summary>
    /// How long a client goes on with somebody who falls after it has said that the turn is shown. Meanwhile it still counts
    /// the fallen one in, and a turn that is told to it then is not the one it expects: it asks for the whole fight again.
    /// </summary>
    internal static TimeSpan BuryingTime { get; set; } = TimeSpan.FromSeconds(1);
    internal TimeSpan Burying { get; init; } = BuryingTime;

    private bool _someoneFell, _burying;

    private bool IsBurying()
    {
        if (_someoneFell && !_burying && Burying > TimeSpan.Zero)
        {
            _burying = true;
            _ = BuryAsync();
        }

        _someoneFell = false;
        return _burying;
    }

    private async Task BuryAsync()
    {
        await Task.Delay(Burying, _clock);
        await DoAsync(() =>
        {
            _burying = false;
            // A client may go on counting the fallen one in, above all with several of its own fighters. This makes it take the order
            // as it is, and drop whatever it had not shown yet, before the next turn is told.
            if (_between && _phase == FightPhase.Going)
                Tell(new FightTimelineNow(Id, Now()));
        });
    }

    /// <summary>The client of a player has shown the end of a turn.</summary>
    public Task ShownAsync(WakfuConnection client) => DoAsync(() =>
    {
        if (_toShow.GetValueOrDefault(client) > 0)
            _toShow[client]--;
    });

    private void CloseTurn(Fighter fighter)
    {
        _setOff = 0;
        _cutShort = false;
        KeepTime(fighter);
        Lasting? goesOn = Quiet(fighter, atStart: false);
        if (fighter.Present && goesOn is null)
            Raise(FightEvent.TurnEnding, fighter);
        // What lasts until the end of the turn is still there when it is about to end, and no longer once it has ended: by the rows of
        // the client what waits for this second moment never ends with the turn, and what is put on then "for the next turn" ends with one.
        Age(fighter, starting: false);
        _playing = null;
        // The client dates the states by itself, from whether it has been told that the turn is over (SZ.a): told of them before, it would
        // take away a turn early those that are put on now. It gives the points back at once too (fgm.y), so what is lost now is lost of
        // the new ones; but what waits for this moment asks for those that were left.
        Tell(TurnEndOf(fighter));
        if (goesOn is null)
        {
            var (action, movement) = fighter.Spent;
            if (fighter.Present)
                OnTurnGround(fighter, starting: false);
            if (fighter.Present)
                Raise(FightEvent.TurnEnd, fighter);
            var (actionNow, movementNow) = fighter.Spent;
            fighter.Rest(Math.Max(0, actionNow - action), Math.Max(0, movementNow - movement));
        }

        if (goesOn is not null)
            TakeAway(goesOn);
        _skippingTurn = false;
        if (fighter == Scored)
            ShowScore();
        Tell(new FightActionsEnd(Id));
        foreach (WakfuConnection player in PlayersOf().Where(player => !_absent.ContainsKey(player)))
            _toShow[player] = _toShow.GetValueOrDefault(player) + 1;
    }

    /// <summary>Goes on to the next one alive; those the server plays do it at once, until a player's turn comes.</summary>
    private void NextTurn()
    {
        _between = false;
        while (_phase == FightPhase.Going)
        {
            // Some scenarios include objects that stay alive without turns.
            // With no remaining participant to act, no timer can advance the fight.
            if (!_order.Exists(each => each.Present))
            {
                if (!Finish() && !_order.Exists(each => each.Present))
                    End(winner: -1);
                if (!Over)
                    continue;
                return;
            }
            if (++_turn >= _order.Count)
            {
                Broadcast(FightEvent.RoundEnd);
                if (Finish(roundEnded: true))
                    return;

                _turn = 0;
                _order = [.. _order.Distinct()];         // a turn more was for that round only
                NewRound();
                if (Finish())
                    return;
            }

            Fighter fighter = _order[_turn];
            if (!fighter.Present)
                continue;
            _turns++;
            LookAtTrees();
            // The one-turn tenderising state expires when Age runs.
            bool tender = _puzzle is { Kitchen: > 0 } && fighter.InState(3045) is not null;
            Lasting? goesOn = Quiet(fighter, atStart: true);
            if (goesOn is null)
                fighter.StartTurn();
            Age(fighter, starting: true);
            _playing = _last = fighter;
            bool shortTurn = Unattended(fighter) || fighter.Has(FightProperty.SkipsTurn);
            _wholeTurn = TimeOf(fighter);
            _turnTime = fighter.Has(FightProperty.SkipsTurn) ? AbsentTurn : shortTurn ? UnplayedTurn : _wholeTurn;
            long duration = (long)_turnTime.TotalMilliseconds;
            Tell(new FighterTurnReady(Id, NextNumber(), fighter.Id, duration));
            Tell(new FighterTurnStart(Id, NextNumber(), fighter.Id, duration));
            (_setOff, _turnBegan) = (0, _clock.GetTimestamp());
            if (goesOn is not null)
                TakeAway(goesOn);
            if (fighter.Present)
                StartDelayed(fighter);
            // In this order: some look at the start of their turn at what only lasts until "a turn starts", such as Lunatic II.
            if (fighter.Present && goesOn is null)
                Raise(FightEvent.TurnStart, fighter);
            if (fighter.Present && goesOn is null)
                Raise(FightEvent.AnyTurnStart, fighter);
            if (_puzzle is { IsDance: true } && fighter == _fighters[0] && _round == 1)
                OpenDanceFloor();
            if (fighter.Present && goesOn is null)
                OnTurnGround(fighter, starting: true);
            Tell(new FightActionsEnd(Id));
            if (Finish())
                return;
            if (!fighter.Present)                        // what waited for its turn has killed it
            {
                CloseTurn(fighter);
                WaitForPlayers();
                return;
            }

            if (PlayerOf(fighter) is not null)
            {
                // Start-of-turn effects have settled. Keep the decision through expiry and reconnects.
                // Use the short unattended timer so two skipped players cannot spin through rounds.
                _skippingTurn = fighter.Has(FightProperty.SkipsTurn);
                bool unattended = Unattended(fighter);
                _turnTime = _skippingTurn ? AbsentTurn : unattended ? UnplayedTurn : _wholeTurn;
                if (shortTurn && !unattended)            // the client would think it over too soon; the other way round it is told of its end
                    Tell(new FightTimelineNow(Id, Now()));
                if (!unattended)
                    OfferBonus(fighter);
                AfterAsync(unattended ? _turnTime : _wholeTurn + Slack, EndTurn);
                return;
            }

            if (_citron != null)
                MoveJelly(fighter);
            else if (_puzzle is { Kitchen: > 0 })
                CrossKitchen(fighter, tender);
            else if (_puzzle is { IsCastuc: true })
            {
                // Initiative can split a round around the player's turn. Count unanswered
                // questions across that boundary: two six-AP replies in the chief's trial.
                static bool Waiting(Fighter speaker) => Enumerable.Range(2608, 5).Any(id => speaker.InState(id) != null);
                var phrases = fighter.Castable.Where(s => s.Id is >= 4172 and <= 4176).ToArray();
                if (fighter.InState(2613) is null && fighter.Castable.FirstOrDefault(s => s.Id == 4184) is { } angry)
                    Cast(fighter, angry, fighter.Cell);
                else if (phrases.Length > 0 && !Waiting(fighter)
                    && _fighters.Count(f => f.Team == fighter.Team && f.Alive && !f.Gone && Waiting(f)) < 2)
                    Cast(fighter, phrases[Random.Shared.Next(phrases.Length)], fighter.Cell);
            }
            else if (IsCrateCarrier(fighter))
                AdvanceCrate(fighter);
            else if (_puzzle is not { IsDance: true } && !fighter.Has(FightProperty.SkipsTurn) && fighter.ActsAlone != false)
                MonsterMind.Play(this, fighter);
            if (_phase != FightPhase.Going)
                return;
            CloseTurn(fighter);
            if (!Finish())
                WaitForPlayers();
            return;
        }
    }

    /// <summary>Ends the fight once only one side is left standing.</summary>
    internal bool DefendingMilo => Arena.World == 1098 && Against?.Ordeal is { Ally: 4152, Rounds: > 0 };

    private bool IsCrateCarrier(Fighter who) => Arena.World == 947 && Against?.Ordeal.Ally == 3700
        && who.Team == 1 && who.Who is { Kind: ActorKind.Monster, Breed: 3589 or 3711 };

    // The carrier has zero MP. Model its scripted advance separately from the attackers' AI.
    private void AdvanceCrate(Fighter carrier)
    {
        Cell from = carrier.Cell;
        foreach (int dx in new[] { 0, -1, 1, -2, 2 })
        {
            if (Arena.At(from.X + dx, from.Y - 1) is not { } next || !IsFree(next))
                continue;
            carrier.Cell = next;
            Tell(new FighterMove(Id, NextNumber(), carrier.Id, Towards(from, next), [from, next]));
            Moved(carrier, from);
            break;
        }
        if (carrier.Cell.Y <= -14 && !Over)
            End(winner: 1);
    }

    private bool Finish(bool roundEnded = false)
    {
        if (_phase == FightPhase.Going && _puzzle is { } game)
        {
            Fighter player = _fighters[0];
            if (game.IsCitron)
            {
                if (player.Present && _citron is { Won: false, Bitten: false }) return false;
                End(player.Present && _citron is { Won: true } ? 0 : 1);
                return true;
            }
            if (game.IsDance)
                return DanceFinished(player, roundEnded);
            if (game.Bworkball > 0)
            {
                if (_touchdown is null && player.Present && _ball is { Present: true })
                    return false;
                End(_touchdown ?? 1);
                return true;
            }
            if (game.Kitchen > 0)
                return KitchenFinished(player);
            // the client's own rules take the crates away once every one of them is in its place
            bool done = game.Fetch.Count == 0 && !_fighters.Exists(each => each.Team == 1 && each.Alive) || !game.IsCatching && game.Targets.All(cell => StandingAt(Puzzle.At(cell)) is { Team: 1 }) && !(game.Fetch.Count > 0 && _zones.Exists(zone => zone.Row.Id == game.Mark))
                && (game.Fetch.Count == 0 || player.Cell == Puzzle.At(game.Start));
            if (player.Alive && !done)
                return false;
            End(winner: player.Alive ? 0 : 1);
            return true;
        }

        if (_phase == FightPhase.Going && DefendingMilo)
        {
            var milo = _fighters.Find(f => f.Team == 0 && f.Who.Breed == 4152 && f.Summoner is null);
            if (milo is not { Present: true } || !_fighters.Exists(f => f.Team == 0 && f.Present && f.Who.Kind == ActorKind.Player))
                End(winner: 1);
            else if (roundEnded && milo.InState(4489)?.Level >= Against!.Ordeal.Rounds)
                End(winner: 0);
            else if (_fighters.Exists(f => f.Team == 1 && f.Present && f.Summoner is null) || ComesAnotherWave())
                return false;
            else
                End(winner: 1);
            return true;
        }

        if (_phase == FightPhase.Going && Against?.Ordeal is { } ordeal && _fighters.Exists(each => each.Team == 0 && each.Present && each.Summoner is null)
            && (ordeal.Rounds > 0 && _round > ordeal.Rounds || ordeal.Damage > 0 && _fighters.Where(each => each.Team == 1).Sum(each => each.Suffered) >= ordeal.Damage))
        {
            End(winner: 0);
            return true;
        }

        // The alarm is an objective timer. Only the Raskaw guards keep the warehouse fight going.
        bool IsAlarm(Fighter who) => Arena.World == 953 && who.Team == 1 && who.Who.Breed == 3602;
        bool Standing(int team) => _fighters.Any(each => each.Team == team && each.Present && (each.Summoner is null || each.IndependentSummon || StaysForIt(each)) && !IsCryptGuardian(each) && !IsCrateCarrier(each) && !IsAlarm(each));
        if (_phase == FightPhase.Over)
            return false;
        // Resolve final round effects before deciding survival, without
        // creating another wave after the rift has expired.
        bool expired = roundEnded && ((NextWave is not null && _round >= RiftRounds) || (Contest is { } contest && Scored is { } boss && _round >= contest.RoundsWith(boss)));
        bool players = Standing(0);
        if (players && !expired)
        {
            if (Standing(1))
                return false;
            if (ComesAnotherWave())
            {
                // Entry passives can eliminate the last player.
                if (Standing(0))
                    return false;
                players = false;
            }
        }
        End(players && (!expired || Score >= LeastScore) ? 0 : 1);
        return true;
    }

    private void End(int winner)
    {
        RaiseEnd();
        _phase = FightPhase.Over;
        _step++;
        if (Contest is { Hides: > 0 } shown)
            Tell(new SceneMoment(shown.Scene, shown.Hides));
        SettleChallenges(won: winner == 0);
        LeaveBehind();
        CleanTheGround();
        ILookup<bool, Fighter> sides = _fighters.Where(fighter => fighter.Summoner is null).ToLookup(fighter => fighter.Team == winner && !fighter.Gone);
        Tell(new FightEnd(Id, NextNumber(), [.. sides[true].Select(each => each.Id)], [.. sides[false].Select(each => each.Id)]), outside: true);
        Tell(new FightActionsEnd(Id));
        foreach (WakfuConnection onlooker in _onlookers.Keys.Concat(_watchers.Keys))
            if (PartingsFor(onlooker) is { } gone)
                Tell(gone, only: onlooker);
        Result = new FightResult(this, [.. sides[true]], [.. sides[false]])
        {
            Lasted = Lasted, Rounds = _round, Fallen = [.. _fallen],
        };
    }

    private readonly List<Fighter> _fallen = [];

    private FightResult? Result { get; set; }

    /// <summary>
    /// What the client is told of a fighter. It has its own passives on in the world, but in a fight it only has what
    /// this sheet says, and it is not told of them when it begins: so before that they are put on it somewhere else.
    /// </summary>
    internal FighterSheet SheetOf(Fighter fighter)
    {
        if (_phase != FightPhase.Placement || fighter.Who.Passives.Count == 0)
            return fighter.Sheet(Id, Arena.World);
        var nowhere = new Place(0, 0, 0, 0);
        var trial = new Fight(Id, new Arena(nowhere, null), [fighter.Who with { Client = null, Place = nowhere }],
            [new Challenger(long.MinValue, ActorKind.Monster, 0, 1, nowhere with { X = 8 })], _clock, _ => Task.CompletedTask);
        Fighter then = trial._fighters[0];
        foreach (FightSpell passive in then.Who.Passives)
            if (then.Present)
                new SpellRun(trial, passive).Stand(then);
        return fighter.SheetLike(then, Id, Arena.World);
    }

    internal FightCreation Creation()
    {
        FightGround ground = Describe([.. _fighters.Select(fighter => fighter.Cell)]);
        // FightJoin uses the original slot, even when an earlier fighter has left.
        ground = ground with { Standing = [.. ground.Standing.Where(each => !_fighters[each.Slot].Gone)] };
        return new FightCreation(Id, Kind, ground, Timeline(NobodyYet),
            [.. ground.Standing.Select(each =>
            {
                Fighter fighter = _fighters[each.Slot];
                return new FightMember(fighter.Id, NumberOf(fighter.Team), SheetOf(fighter).Pack(each.Slot))
                {
                    Effects = _phase == FightPhase.Going ? [.. fighter.Lasting.Where(what => what is { Shown: true, Undone: false }).Select(Of)] : [],
                };
            })],
            FirstOn(0), FirstOn(1)) { Border = BorderArea, Things = _phase == FightPhase.Going ? [.. _zones.Where(zone => !zone.IsEdge).Select(zone => zone.Told)] : [] };
    }

    /// <summary>The turns as they stand, in the middle of one or before the first.</summary>
    private FightTimeline Now() => Now(_clock.GetUtcNow() + TurnLeft());

    /// <summary>Whoever is no longer there counts no more: when it has fallen in its own turn, the one before it is the last to have played.</summary>
    private FightTimeline Now(DateTimeOffset ends)
    {
        int current = Current is null ? NobodyYet : _order.Take(_turn + 1).Count(each => each.Present) - 1;
        return Timeline(current) with { Between = _between, TurnEnds = _between || current == NobodyYet ? 0 : ends.ToUnixTimeMilliseconds() };
    }

    private FightTimeline Timeline(int current) => new(
        _round, _turns,
        [.. (_order.Count > 0 ? _order : TurnOrder.Of(this, _fighters)).Where(each => each.Present).Select(each => (each.Id, each.Who.Initiative))],
        current)
    {
        Waiting = [.. _order.Index().Where(each => !each.Item.Present && !each.Item.Alive && CanBeRaised(each.Item))
            .Select(each => (each.Item.Id, (short)(each.Index <= _turn ? _round + 1 : _round), _order.Take(each.Index).Count(before => before.Present)))],
    };

    internal int NextNumber() => ++_number;

    /// <summary>Hears all that the clients are told.</summary>
    internal Action<IToClient>? Overheard { get; init; }

    /// <summary>To all the players in it, unless it says whom; and to those who look at it when it is <paramref name="outside"/>.</summary>
    private void Tell(IToClient what, WakfuConnection? only = null, WakfuConnection? but = null, bool outside = false)
    {
        _news.Add((what, only, but, outside));
        Overheard?.Invoke(what);
    }

    /// <summary>Does something once some time has gone by without the fight going on to its next step.</summary>
    private async void AfterAsync(TimeSpan time, Action then)
    {
        int step = ++_step;
        await Task.Delay(time, _clock);
        try
        {
            await DoAsync(() =>
            {
                if (step == _step && _phase != FightPhase.Over)
                    then();
            });
        }
        catch (Exception wrong)                          // nobody waits for this: without it the whole server would go down
        {
            Log($"fight {Id}: a step has failed: {wrong}");
        }
    }

    private async Task DoAsync(Action what)
    {
        FightResult? result;
        await _gate.WaitAsync();
        try
        {
            what();
            while (_between && _phase == FightPhase.Going && HaveAllShown() && !IsBurying())
                NextTurn();
            List<WakfuConnection> inside = [.. PlayersOf(), .. _watchers.Keys];
            List<(IToClient What, WakfuConnection? Only, WakfuConnection? But, bool Outside)> told = [.. _news];
            _news.Clear();
            await Population.TellAsync(told.SelectMany(news =>
                (news.Only is { } one ? [one] : news.Outside ? inside.Concat(_onlookers.Keys) : inside).Where(client => client != news.But && !_absent.ContainsKey(client)).Select(client => (client, news.What))).ToList());
            (result, Result) = (Result, null);
        }
        finally
        {
            _gate.Release();
        }

        if (result is not null)
            await _ended(result);
    }

    /// <summary>The way to look from a cell to another, as the client counts them (aBO.bp); in a fight there are four. On an exact diagonal
    /// it is x for the two where both go the same way and y for the other two: so what an area lays aside falls on the line itself.</summary>
    public static int Towards(Cell from, Cell to)
    {
        (int x, int y) = (to.X - from.X, to.Y - from.Y);
        return Math.Abs(x) >= Math.Abs(y) && (x != -y || x == 0) ? (x >= 0 ? 1 : 5) : (y >= 0 ? 3 : 7);
    }
}
