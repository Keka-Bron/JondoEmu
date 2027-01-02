using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Finds whom to fight and fights it.</summary>
internal sealed partial class StoryPlayer
{
    private const int StrongLevel = 200, Robust = 10_000_000;

    /// <summary>Whether the fight that comes has to be lost.</summary>
    private bool _loses;

    /// <summary>Whether what it fights for only counts at some level, so that it may not grow to win.</summary>
    private bool _atItsLevel;

    /// <summary>After how many rounds it gives up finding out how somebody can be hurt.</summary>
    private const int Patience = 24, MostFights = 80;
    private int _fights;
    private readonly Dictionary<(long World, int Breed), int> _losses = [];

    /// <summary>What it skips when a fight takes too long, which chance has a say in.</summary>
    public const string RulesOfAFight = "rules of a fight";

    /// <summary>How many fights it has won.</summary>
    private int _wins;

    private static WireWriter At(WireWriter body, Cell cell) => body.Int(cell.X).Int(cell.Y).Short(cell.Altitude);

    /// <summary>Try each distinct kill counter once, or repeat a simple one while the server reports progress.</summary>
    private async Task<bool> HuntCountersAsync(QuestGoal goal, Func<bool> done)
    {
        const int maxHunts = 10;
        int budget = maxHunts;
        var counters = from name in goal.Names
                       let how = _book.Quests.Content.Counters.GetValueOrDefault(name)
                       let kills = how is { AnyKill: true, Levels: [var least, var most] }
                           ? (IReadOnlyList<int>)[.. _book.Areas.SelectMany(area => area.Monsters).Distinct().Where(kind => _book.Monsters[kind].MinLevel >= least && _book.Monsters[kind].MaxLevel <= most)] : how?.Kill
                       where kills is { Count: > 0 }
                       orderby Log.Variables.GetValueOrDefault(name),
                           _book.Areas.Any(area => area.Monsters.Any(kills.Contains)) descending,
                           kills.Min(kind => _book.Monsters.GetValueOrDefault(kind)?.MinLevel ?? int.MaxValue)
                       select (name, kills);
        foreach (var (name, kills) in counters)
        {
            for (int left = Math.Max(1, goal.Wanted); left > 0; left--)
            {
                if (budget-- == 0 || _time.Elapsed > MostTime)
                    return false;
                long before = Log.Variables.GetValueOrDefault(name);
                bool won = await HuntAsync(kills, goal.Places.FirstOrDefault().World, $"counter of goal {goal.Id}");
                if (done())
                    return true;
                if (!won || Log.Variables.GetValueOrDefault(name) <= before)
                    break;
            }
        }
        return false;
    }

    // The spawner already prepends the boss. Filtering the escort pool to the
    // requested breed would replace every escort with another boss.
    internal static IReadOnlyList<int> HuntPool(MonsterArea area, IReadOnlyList<int>? kinds) =>
        kinds is null || area.Dungeon != 0 || area.Together || area.Leader != 0 || area.Boss != 0
            ? area.Monsters : [.. area.Monsters.Where(kinds.Contains)];

    /// <summary>Fights a group of monsters that lives somewhere.</summary>
    /// <param name="kinds">One of these has to be in it; null is whoever.</param>
    /// <param name="world">Where to look first, or where it has to be when nobody is asked for; 0 is anywhere.</param>
    /// <param name="dungeon">Of which it has to be the boss.</param>
    /// <param name="lands">In which territories it has to live; none is any.</param>
    /// <param name="atLevel">Highest level eligible for the objective on each attempt, or zero if unrestricted.</param>
    private async Task<bool> HuntAsync(IReadOnlyList<int>? kinds, long world, string why, int dungeon = 0, IReadOnlyList<int>? lands = null, int atLevel = 0, IReadOnlyList<int>? guests = null)
    {
        InterventionStone? stone = guests is not { Count: > 0 } ? null : Interventions.Load(new WakfuSettings().ContentFolder).Stones
            .First(each => guests.Contains(each.Boss) && (dungeon == GoalContent.AnyDungeon || _server.Server.Parts.Population.Monsters!.Dungeons!.Of(each.World)!.Id == dungeon));
        if (stone is not null)
            dungeon = _server.Server.Parts.Population.Monsters!.Dungeons!.Of(stone.World)!.Id;
        MonsterGroups monsters = _server.Server.Parts.Population.Monsters!;
        bool Lives(Place home) => lands is not { Count: > 0 } || monsters.Territories!.At(home) is { } land && lands.Contains(land.Zone);
        bool Wanted(MonsterGroup group) => Lives(group.Monsters[0].Home) && (kinds is null || group.Monsters.Any(monster => kinds.Contains(monster.Kind.Id))) && (dungeon == 0 || group.Area.Boss != 0 && group.Area.Dungeon == dungeon);
        IEnumerable<MonsterArea> areas = _book.Areas.Concat(monsters.Dungeons!.All.SelectMany(each => monsters.Dungeons.AreasOf(each.World))).Concat(monsters.Territories!.Worlds.Distinct().SelectMany(monsters.Territories.AreasOf))
            .Concat(Dungeons.StoryMaps.SelectMany(monsters.Dungeons.AreasOf));
        List<MonsterArea> there = [.. areas.Where(area => area.Groups > 0 && Lives(new Place(area.World, area.X, area.Y, 0)) && (dungeon == 0 ? kinds is null ? area.World == world : area.Monsters.Any(kinds.Contains) || kinds.Contains(area.Boss) || kinds.Contains(area.Leader)
            : area.Dungeon == dungeon && area.Boss != 0)).OrderByDescending(area => area.World == world).ThenByDescending(area => area.World == Here.World)];
        if (there.Count == 0)
        {
            Try($"for {why} there is no {(dungeon != 0 ? $"boss of dungeon {dungeon}" : kinds is null ? $"monster in {world}" : $"monster {string.Join(',', kinds.Take(5))}")} anywhere");
            return false;
        }

        foreach (MonsterArea area in there.DistinctBy(area => area.World).Take(3))
        {
            if (Here.World != area.World)
                await GoAsync(area.World, area.X, area.Y);
            if (Here.World != area.World)
            {
                Try($"cannot stay in {area.World}: is in {Here.World}");
                continue;
            }

            await UnlockAsync();
            // In those that go room by room one gets to whoever is asked for after the others.
            if (Dungeons.StoryMaps.Contains(area.World) && kinds is not null)
                foreach (MonsterGroup before in monsters.With(Here).Where(group => group.Area is { Passing: false } own && own.Room < area.Room).OrderBy(group => group.Area.Room).ToList())
                    await AttackAsync(before, atLevel);
            if (stone is not null)
                await CallAsync(stone);
            List<MonsterGroup> groups = [.. monsters.With(Here).Where(Wanted).OrderBy(group => group.Area.Room).Take(4)];
            Task<IReadOnlyList<MonsterGroup>> BringAsync() => monsters.BringAsync(area with
            {
                Groups = 1,
                Monsters = HuntPool(area, kinds),
                Passing = true
            }, Here.Copy);
            await foreach (MonsterGroup group in CandidatesAsync(groups, BringAsync, Wanted))
            {
                if (await AttackAsync(group, atLevel))
                    return true;
            }

            Try($"the fights with {string.Join(',', groups.SelectMany(group => group.Monsters).Select(monster => monster.Kind.Id).Distinct())} in {area.World} are not won");
        }

        return false;
    }

    /// <summary>Opens the door of the dungeon it is in, with the thing that it asks for, when it has one.</summary>
    private async Task UnlockAsync()
    {
        if (_server.Server.Keyed.Asks(_me) is null)
            return;
        WorldElement element = _server.Server.Parts.Scenery.Elements!.Of(Here.World)[KeyedDoor.Load(new WakfuSettings().ContentFolder)[Here.World].Locks[0]];
        ActivableAction opens = Activable.All(MapTests.Client!)[int.Parse(element.Parameter)].Actions[0];
        await _server.Server.Items.GiveAsync(_me, opens.Item, opens.Quantity);
        await _server.Server.Keyed.UseAsync(_me, element, opens.Id);
    }

    /// <summary>Uses the stone of intervention of the dungeon it is in, with its key, in the competitive mode.</summary>
    private async Task CallAsync(InterventionStone stone)
    {
        WorldElement element = _server.Server.Parts.Scenery.Elements!.Of(stone.World)[stone.Element];
        ActivableAction use = Activable.All(MapTests.Client!)[int.Parse(element.Parameter)].Actions[1];
        _me.Run = new DungeonRun(_server.Server.Parts.Population.Monsters!.Dungeons!.Of(stone.World)!, Stasis.Normal, Competitive: true);
        await _server.Server.Items.GiveAsync(_me, use.Item, use.Quantity);
        await _server.Server.Interventions.UseAsync(_me, element, use.Id);
    }

    private async Task<bool> AttackAsync(MonsterGroup group, int atLevel)
    {
        if (_server.Server.Parts.Fights.IsDead(_me))
        {
            await SayAsync("RespawnRequest", new WireWriter());     // nobody goes to a fight before coming back
            await SettleAsync();
        }

        WorldMonster first = group.Monsters[0];
        await GoAsync(first.Place.World, first.Place.X, first.Place.Y);
        // Respawn and loss recovery can change the level between attempts on the same goal.
        if (atLevel > 0 && Experience.LevelAt(_me.Character!.Experience) > atLevel)
        {
            _notes.Add($"level {atLevel} for a capped fight");
            _me.Character = _me.Character with { Experience = Experience.Of(atLevel) };
            _server.Store.Save(_me.Character);
        }
        int wins = _wins;
        await SayAsync("FightAttackRequest", At(new WireWriter().Long(first.Id), new Cell(first.Place.X, first.Place.Y, first.Place.Altitude)));
        await SettleAsync();
        return _wins > wins;
    }

    /// <summary>Try the groups already there, then at most three draws, even when each brings another group.</summary>
    internal static async IAsyncEnumerable<MonsterGroup> CandidatesAsync(List<MonsterGroup> groups,
        Func<Task<IReadOnlyList<MonsterGroup>>> bring, Func<MonsterGroup, bool> wanted)
    {
        foreach (MonsterGroup group in groups)
            yield return group;
        for (int left = 3; left > 0; left--)
            foreach (MonsterGroup group in await bring())
                if (wanted(group))
                {
                    groups.Add(group);
                    yield return group;
                }
    }

    /// <summary>Fights to the end the fight it is in.</summary>
    private async Task FightAsync(Fight fight)
    {
        _fights++;
        var enemies = fight.Fighters.Where(f => f.Team == 1 && f.Summoner is null)
            .Select(f => (Here.World, f.Who.Breed)).Distinct().ToArray();
        // Always allow another attempt. Only fall back after two losses against each enemy breed here.
        bool exhausted = enemies.Length > 0 && enemies.All(key => _losses.GetValueOrDefault(key) >= 2);
        // Grougaloragran's scripted finisher must be allowed to end the encounter.
        bool sanctuary = Here.World == 1387 && fight.Fighters.Any(f => f.Team == 1 && f.Who.Breed == 5458);
        if (!sanctuary && fight.NestLesson is null && fight.FighterOf(_me) is { } own)
        {
            if (fight.Game is not ({ IsCastuc: true } or { Kitchen: > 0 }))
                own.SetHealth(Robust, most: true);       // whoever plays it comes with others and well dressed
            if (!fight.IsGame)
            {
                own.SetStat(FighterStat.ElementalMastery, 2000);
                own.SetPoints(true, 12, everyTurn: true);
                own.SetPoints(false, 6, everyTurn: true);
            }
        }

        if (fight.NestLesson is not null && fight.FighterOf(_me) is { } pupil
            && fight.Fighters.FirstOrDefault(f => f.Who.Breed == Fight.NannyLarva) is { } teacher)
        {
            var start = fight.Arena.All.Where(c => fight.Arena.SideOf(c) == pupil.Team && (c == pupil.Cell || fight.IsFree(c)))
                .OrderBy(c => Arena.Distance(c, teacher.Cell)).Select(c => (Cell?)c).FirstOrDefault();
            if (start is { } choice && choice != pupil.Cell)
                await FightingAsync("FightPlacementRequest", At(new WireWriter().Long(pupil.Id), choice));
        }
        await SayAsync("FightReadyRequest", new WireWriter().Bool(true));
        await PingAsync();
        _inFight = true;
        if (_loses)
        {
            await SayAsync("FightGiveUpRequest", new WireWriter());
            await PingAsync();
            _inFight = false;
            await SayAsync("FightLeft", new WireWriter());
            await PingAsync();
            return;
        }

        if (fight.IsGame)
            await SolveAsync(fight);
        HashSet<(long, Cell)> useless = [];
        int patience = Patience;
        HashSet<long> secondPhases = [];
        for (int left = Unbeaten * 12; left > 0 && !fight.Over && fight.Round < Unbeaten; left--)
        {
            // A replacement may be the last enemy. Give it its own turns before reporting a skipped fight.
            foreach (var phase in fight.Fighters.Where(f => f.Team == 1 && f.Present && f.IndependentSummon))
                if (secondPhases.Add(phase.Id))
                    patience = Math.Min(Unbeaten - 5, Math.Max(patience, fight.Round + 10));
            if ((exhausted || _fights > MostFights || fight.Round > patience && fight.NextWave is null) && fight.Current?.Id == _me.Character!.Id)
            {
                Fighter[] standing = [.. fight.Fighters.Where(each => each.Team == 1 && each.Alive && (each.Summoner is null || each.IndependentSummon))];
                if (standing.Length > 0)
                {
                    _skipped.Add($"{RulesOfAFight}: {string.Join(',', standing.Select(each => each.Who.Breed).Distinct())}");
                    _notes.Add($"fight {_fights} skipped at round {fight.Round}: {(exhausted ? "repeat losses" : _fights > MostFights ? "fight limit" : "round limit")}");
                }
                foreach (Fighter foe in standing)
                {
                    foe.Lasting.Clear();                 // nothing of theirs is set off by it
                    foe.Fall();                          // what has to be done to hurt them is for the tests of the monsters
                }
                if (!fight.OwnsTurn(_me))
                    _server.Clock.Advance(TimeSpan.FromSeconds(5)); // a turn it is made to skip ends by itself
                await SayAsync("FighterTurnEndRequest", new WireWriter().Long(_me.Character.Id).Short(fight.Round));
                await PingAsync();
                continue;
            }

            if (fight.FighterOf(_me) is not { Alive: true } me || fight.Current != me || !fight.OwnsTurn(_me)) // its own may pass without it as well
            {
                _server.Clock.Advance(TimeSpan.FromSeconds(5));
                await PingAsync();
                continue;
            }

            if (!await ActAsync(fight, me, useless))
            {
                useless.Clear();
                bool IsBad(Cell cell) => fight.Zones.Any(zone => zone.Caster.Team != me.Team && zone.Covers(cell));
                if (IsBad(me.Cell) && Ways(fight, me.Cell, me.MovementPoints, cell => fight.IsFree(cell)).Values.Where(way => way.Count > 1 && !IsBad(way[^1])).MinBy(way => way.Count) is { } away)
                    await WalkAsync(me, away);          // nobody ends its turn on what the others have left there
                if (fight.Over)
                    break;
                await SayAsync("FighterTurnEndRequest", new WireWriter().Long(me.Id).Short(fight.Round));
                await PingAsync();
            }
        }

        if (!fight.Over)
        {
            Try($"nobody wins after {fight.Round} rounds against {string.Join(',', fight.Fighters.Where(each => each.Team == 1 && each.Alive).Select(each => $"{each.Who.Breed} ({each.Health})"))}");
            await SayAsync("FightGiveUpRequest", new WireWriter());
            await PingAsync();
        }
        else if (_server.Said.Any(line => line.StartsWith($"fight {fight.Id} ends") && line.Contains(", won")))
        {
            foreach (var key in enemies) _losses.Remove(key);
            _wins++;
        }
        else
        {
            foreach (var key in enemies) _losses[key] = _losses.GetValueOrDefault(key) + 1;
            _notes.Add($"lost fight {_fights} after {fight.Round} rounds");
            Try($"beaten in {fight.Round} rounds by {string.Join(',', fight.Fighters.Where(each => each.Team == 1).Select(each => each.Who.Breed))} at level {Experience.LevelAt(_me.Character!.Experience)}");
            if (!_atItsLevel && !sanctuary && fight.Game is not { Kitchen: > 0 } && Experience.LevelAt(_me.Character.Experience) < StrongLevel)
            {
                _notes.Add($"level {StrongLevel} to win a fight");
                _me.Character = _me.Character with { Experience = Experience.Of(StrongLevel) };
                _server.Store.Save(_me.Character);
            }
        }

        _inFight = false;
        await SayAsync("FightLeft", new WireWriter());
        await PingAsync();
    }

    private bool _inFight;

    /// <summary>How many blows in a row have done nothing to each.</summary>
    private readonly Dictionary<(int Fight, long Foe), int> _inVain = [];

    // Each request moves either the player or the dummy. Re-evaluate the glyph after every cast.
    private async Task<bool> MoveDummyAsync(Fight fight, Fighter me, Fighter bag, int stage)
    {
        const int pull = 7972, push = 7973, jump = 7974, swap = 7975;
        if (fight.Zones.FirstOrDefault(z => z.Row.Id == 1807) is not { } marker)
            return false;
        Cell glyph = marker.Cell;
        var tools = me.Castable.ToDictionary(s => s.Id);
        if (stage == 4 && me.Cell == glyph)
            return tools.TryGetValue(swap, out var exchange) && await PlayAsync(fight, me, exchange, bag.Cell);

        bool Advances(Cell from, FightSpell tool)
        {
            int sign = tool.Id == push ? 1 : -1;
            Cell to = new(bag.Cell.X + sign * Math.Sign(bag.Cell.X - from.X),
                bag.Cell.Y + sign * Math.Sign(bag.Cell.Y - from.Y), bag.Cell.Altitude);
            return to != from && (from.X == bag.Cell.X || from.Y == bag.Cell.Y)
                && Arena.Distance(to, glyph) < Arena.Distance(bag.Cell, glyph)
                && fight.InReach(me, tool, from, bag.Cell);
        }

        var moves = tools.Values.Where(s => (s.Id == push && stage != 2) || (s.Id == pull && stage != 1)).ToList();
        if (stage != 4 && moves.FirstOrDefault(t => Advances(me.Cell, t)) is { } move)
            return await PlayAsync(fight, me, move, bag.Cell);
        if (stage < 3 || !tools.TryGetValue(jump, out var leap))
            return false;
        Cell[] goals = stage == 4 ? [glyph] : [.. fight.Arena.All.Where(c => fight.IsFree(c) && moves.Any(t => Advances(c, t)))];
        if (goals.Length == 0) return false;
        var landing = fight.Arena.All.Where(c => fight.IsFree(c) && fight.CanCast(me, leap, me.Cell, c))
            .OrderBy(c => goals.Min(g => Arena.Distance(c, g))).Select(c => (Cell?)c);
        return landing.FirstOrDefault() is { } dest && await PlayAsync(fight, me, leap, dest);
    }

    /// <summary>Attack or reposition. Return false to end the turn.</summary>
    private async Task<bool> ActAsync(Fight fight, Fighter me, HashSet<(long, Cell)> useless)
    {
        if (fight.Fighters.FirstOrDefault(f => f.Team != me.Team && f.Present && f.Who.Breed == 5466) is { } bag)
        {
            if (bag.InState(7884) is not null && !Blow.IsFromBehind(me, bag))
            {
                var rear = Ways(fight, me.Cell, me.MovementPoints, fight.IsFree).Values
                    .Where(p => p.Count > 1 && Fight.Towards(bag.Cell, p[^1]) == (bag.Direction + 4) % 8)
                    .MinBy(p => p.Count);
                if (rear is null) return false;
                var origin = me.Cell;
                await WalkAsync(me, rear);
                return me.Cell != origin;
            }
            if (bag.InState(8011) is { } stage)
                return await MoveDummyAsync(fight, me, bag, stage.Level);
            if (bag.InState(8007) is not null)
            {
                // A shape can cover the four dummies even when its centre is empty.
                foreach (var shape in me.Castable)
                    foreach (var at in fight.Arena.All.OrderBy(c => Arena.Distance(c, bag.Cell)))
                        if (!useless.Contains((shape.Uid, at)) && await PlayAsync(fight, me, shape, at))
                        {
                            useless.Add((shape.Uid, at));
                            return true;
                        }
                return false;
            }
            if (bag.InState(8012) is not null && me.Castable.FirstOrDefault(s => s.Id == 7967) is { } strike)
            {
                bool close = bag.InState(8013) is not null;
                bool position = close || bag.InState(8014) is not null;
                int color = bag.InState(8015) is not null ? 1103 : 1102;
                bool Correct(Cell c) => position
                    ? close ? Arena.Distance(c, bag.Cell) == 1 : Arena.Distance(c, bag.Cell) >= 6
                    : fight.InReach(me, strike, c, bag.Cell) && fight.Zones.Any(z => z.Row.Id == color && z.Covers(c));
                if (Correct(me.Cell))
                    return !position && await PlayAsync(fight, me, strike, bag.Cell);
                var practicePath = Ways(fight, me.Cell, me.MovementPoints, fight.IsFree).Values
                    .Where(p => p.Count > 1 && Correct(p[^1])).MinBy(p => p.Count);
                if (practicePath is null) return false;
                var start = me.Cell;
                await WalkAsync(me, practicePath);
                return me.Cell != start;
            }
        }
        // Astrub sewers: pick up the barrel charge, line up with a trap, then
        // tenderise, arm and push the nanny. No special server commands.
        if (fight.Fighters.FirstOrDefault(f => f.Team != me.Team && f.Present && f.Who.Breed == Fight.NannyLarva) is { } nanny
            && me.Castable.Any(s => s.Id == 4622))
        {
            async Task<bool> Use(int id, Cell target)
            {
                if (me.Castable.FirstOrDefault(s => s.Id == id) is not { } spell ||
                    !fight.CanCast(me, spell, me.Cell, target) || !useless.Add((spell.Uid, target))) return false;
                await FightingAsync("FightSpellCastRequest", At(new WireWriter().Long(me.Id).Long(spell.Uid), target));
                return true;
            }

            var routes = Ways(fight, me.Cell, 100, fight.IsFree);
            async Task<bool> Approach(Func<Cell, bool> suitable)
            {
                if (me.MovementPoints <= 0 || routes.Values.Where(path => suitable(path[^1])).MinBy(path => path.Count) is not { Count: > 1 } route)
                    return false;
                var origin = me.Cell;
                await WalkAsync(me, route.Take(me.MovementPoints + 1));
                return origin != me.Cell;
            }

            if (nanny.InState(3135) == null && me.InState(3135) == null)
            {
                var barrels = fight.Zones.Where(z => z.Row.Id == 789).Select(z => z.Cell).ToArray();
                foreach (var barrel in barrels)
                    if (await Use(4622, barrel)) return true;
                return await Approach(cell => barrels.Any(b => Arena.Distance(cell, b) == 1));
            }
            // The trap can fire on either step of the push.
            var traps = fight.Zones.Where(z => z.Row.Id == 790).Select(z => z.Cell).ToArray();
            bool InLine(Cell cell) => Arena.Distance(cell, nanny.Cell) == 1 && traps.Any(t =>
                (t.X == nanny.Cell.X || t.Y == nanny.Cell.Y)
                && Arena.Distance(t, nanny.Cell) is 1 or 2
                && Arena.Distance(t, cell) == Arena.Distance(t, nanny.Cell) + 1
                && (t.X == cell.X || t.Y == cell.Y));
            if (!InLine(me.Cell))
            {
                if (routes.Keys.Any(InLine)) return await Approach(InLine);
                // Leave a clear lane for the nanny to approach from the trap side.
                bool Bait(Cell cell) => traps.Any(t =>
                {
                    int length = Arena.Distance(cell, t);
                    if (length is not (2 or 3) || (cell.X != t.X && cell.Y != t.Y)) return false;
                    for (int i = 1; i < length; i++)
                        if (fight.Arena.At(cell.X + Math.Sign(t.X - cell.X) * i,
                            cell.Y + Math.Sign(t.Y - cell.Y) * i) is not { } middle
                            || (middle != nanny.Cell && !fight.IsFree(middle))) return false;
                    return true;
                });
                return await Approach(Bait);
            }
            if (nanny.InState(3045) == null) return me.ActionPoints >= 6 && await Use(4535, nanny.Cell);
            return await Use(nanny.InState(3135) == null ? 4623 : 4624, nanny.Cell);
        }

        // Minibulia is protected again on each player turn. Walk onto a shell before spending AP.
        if (me.MovementPoints > 0 && fight.Fighters.FirstOrDefault(f => f.Team != me.Team && f.Present
            && f.Who.Breed == 4211 && f.InState(4599) is not null) is { } dragon)
        {
            var pickups = fight.Zones.Where(z => z.Row.Id == 1208).Select(z => z.Cell).ToHashSet();
            var route = Ways(fight, me.Cell, me.MovementPoints, fight.IsFree).Values
                .Where(path => path.Count > 1 && pickups.Contains(path[^1]))
                .MinBy(path => (Arena.Distance(path[^1], dragon.Cell), path.Count));
            if (route is not null)
            {
                var from = me.Cell;
                await WalkAsync(me, route);
                if (me.Cell != from) return true;
            }
        }
        // What it is lent for the fight takes something off the other one, and no blow does anything before. Nobody casts what the client has not been told of.
        foreach (FightSpell lent in me.Lasting.Where(each => each.Shown).Select(each => each.Lends).OfType<FightSpell>().ToList())
        {
            int[] ends = [.. lent.Effects.Where(effect => effect.Action == EffectAction.TakeState && effect.Values.Count > 0).Select(effect => (int)effect.Values[0].Base)];
            if (fight.Fighters.FirstOrDefault(each => each.Team != me.Team && each.Present && ends.Any(state => each.InState(state) is not null)) is not { } covered)
                continue;
            foreach (Cell at in fight.Arena.All.Where(cell => Arena.Distance(cell, covered.Cell) <= 2 && Arena.Distance(cell, me.Cell) > 2).OrderBy(cell => Arena.Distance(cell, covered.Cell)))
                if (await PlayAsync(fight, me, lent, at))
                    return true;
        }

        List<Fighter> foes = [.. fight.Fighters.Where(each => each.Team != me.Team && each.Alive && each.CarriedBy is null).OrderBy(each => _inVain.GetValueOrDefault((fight.Id, each.Id))).ThenBy(each => Arena.Distance(me.Cell, each.Cell))]; // first those that can be hurt
        FightSpell[] spells = [.. me.Castable.Where(spell => spell.Hurts && !spell.IsItem).OrderByDescending(spell => spell.Power)];
        // Nodkokos explode on their own countdown. Stay near Koko to draw them
        // into the 1–2 cell ring of spell 5554, then use the opening immediately.
        if (foes.FirstOrDefault(f => f.Who.Breed == 3865) is { } koko)
        {
            foes.RemoveAll(f => f.Who.Breed == 3878);
            foes.Remove(koko);
            if (koko.InState(4009) is null)
                foes.Insert(0, koko);
            else if (foes.Count == 0)
            {
                // A hit turns a Nodkoko towards its attacker. Lure one on
                // the far side of the boss towards the boss before it bursts.
                foreach (var nut in fight.Fighters.Where(f => f.Present && f.Who.Breed == 3878
                    && f.InState(4007) != null && f.DistanceTo(koko) is >= 3 and <= 6
                    && Fight.Towards(f.Cell, me.Cell) == Fight.Towards(f.Cell, koko.Cell)
                    && f.Direction != Fight.Towards(f.Cell, me.Cell)).OrderBy(f => f.DistanceTo(koko)))
                {
                    var shot = spells.FirstOrDefault(hit => !useless.Contains((hit.Uid, nut.Cell))
                        && fight.CanCast(me, hit, me.Cell, nut.Cell));
                    if (shot is null) continue;
                    useless.Add((shot.Uid, nut.Cell));
                    await FightingAsync("FightSpellCastRequest", At(new WireWriter().Long(me.Id).Long(shot.Uid), nut.Cell));
                    return true;
                }
                if (me.MovementPoints <= 0 || me.DistanceTo(koko) <= 1) return false;
                var chase = fight.Arena.Way(me.Cell, c => Arena.Distance(c, koko.Cell) == 1,
                    c => !fight.IsFree(c));
                if (chase is not { Count: > 1 }) return false;
                var from = me.Cell;
                await WalkAsync(me, chase.Take(me.MovementPoints + 1));
                return me.Cell != from;
            }
        }
        // Quarantine: break only one adjacent cask each round and let the patient drink.
        if (fight.Arena.World == 720 && foes.FirstOrDefault(f => f.Who.Breed == 2803) is { } patient)
        {
            async Task Lure()
            {
                var barrels = fight.Zones.Where(z => z.Row.Id == 630).Select(z => z.Cell).ToArray();
                if (me.MovementPoints <= 0 || barrels.Length == 0) return;
                var route = Ways(fight, me.Cell, me.MovementPoints, fight.IsFree).Values
                    .MinBy(path => (barrels.Sum(b => Arena.Distance(b, path[^1])), path.Count));
                if (route is { Count: > 1 }) await WalkAsync(me, route);
            }
            var casks = fight.Zones.Where(z => z.Row.Id == 630 && Math.Abs(z.Cell.X - patient.Cell.X) <= 1
                && Math.Abs(z.Cell.Y - patient.Cell.Y) <= 1).Select(z => z.Cell).ToArray();
            if (casks.Length == 0)
            {
                await Lure();
                return false;
            }
            foreach (var target in casks.OrderBy(c => Arena.Distance(c, me.Cell)))
                foreach (var hit in spells)
                    if (!useless.Contains((hit.Uid, target)) && fight.CanCast(me, hit, me.Cell, target))
                    {
                        int level = patient.InState(2365)?.Level ?? 0;
                        await SayAsync("FightSpellCastRequest", At(new WireWriter().Long(me.Id).Long(hit.Uid), target));
                        await PingAsync();
                        useless.Add((hit.Uid, target));
                        if (!patient.Alive) return false;
                        if ((patient.InState(2365)?.Level ?? 0) == level) return true;
                        await Lure();
                        return false;
                    }
            if (me.MovementPoints <= 0) return false;
            var step = Ways(fight, me.Cell, me.MovementPoints, fight.IsFree).Values
                .Where(path => path.Count > 1 && casks.Any(c => spells.Any(hit =>
                    !useless.Contains((hit.Uid, c)) && fight.CanCast(me, hit, path[^1], c))))
                .MinBy(path => path.Count);
            if (step is null) return false;
            var start = me.Cell;
            await WalkAsync(me, step);
            return me.Cell != start;
        }
        // Crypt state 3338 negates non-melee hits. Its guardian plants (3339) cannot be damaged.
        if (fight.Arena.World == 889 && foes.FirstOrDefault(f => f.Who.Breed == 3511) is { } summoner)
        {
            foes.RemoveAll(f => f.Who.Breed == 3510);
            if (me.DistanceTo(summoner) > 2)
            {
                if (me.MovementPoints <= 0) return false;
                var approach = fight.Arena.Way(me.Cell, c => Arena.Distance(c, summoner.Cell) <= 2,
                    c => !fight.IsFree(c));
                if (approach is not { Count: > 1 }) return false;
                var origin = me.Cell;
                await WalkAsync(me, approach.Take(me.MovementPoints + 1));
                return me.Cell != origin;
            }
        }
        foreach (Fighter foe in foes)
            foreach (FightSpell spell in spells)
                if (!useless.Contains((spell.Uid, foe.Cell)) && fight.CanCast(me, spell, me.Cell, foe.Cell))
                {
                    (int points, int health, Cell cell) = (me.ActionPoints, foe.Health + foe.Armor, foe.Cell);
                    await SayAsync("FightSpellCastRequest", At(new WireWriter().Long(me.Id).Long(spell.Uid), foe.Cell));
                    await PingAsync();
                    bool inVain = foe.Alive && foe.Health + foe.Armor >= health;
                    if (me.ActionPoints == points || inVain)
                        useless.Add((spell.Uid, cell));
                    _inVain[(fight.Id, foe.Id)] = inVain ? _inVain.GetValueOrDefault((fight.Id, foe.Id)) + 1 : 0;
                    return true;
                }

        if (me.MovementPoints <= 0 || foes.Count == 0)
            return false;
        Dictionary<Cell, IReadOnlyList<Cell>> ways = new() { [me.Cell] = [me.Cell] };
        Queue<Cell> open = new([me.Cell]);
        while (open.TryDequeue(out Cell at))
            if (ways[at].Count <= me.MovementPoints)
                foreach (Cell next in fight.Arena.Around(at))
                    if (fight.IsFree(next) && !ways.ContainsKey(next))
                    {
                        ways[next] = [.. ways[at], next];
                        open.Enqueue(next);
                    }

        Cell? good = ways.Keys.Where(cell => cell != me.Cell && foes.Any(foe => spells.Any(spell => !useless.Contains((spell.Uid, foe.Cell)) && fight.CanCast(me, spell, cell, foe.Cell)))).OrderBy(cell => ways[cell].Count).Select(cell => (Cell?)cell).FirstOrDefault();
        if (good is null)
        {
            int Far(Cell cell) => foes.Min(foe => fight.Arena.Way(cell, foe.Cell, taken => taken != foe.Cell && !fight.IsFree(taken))?.Count ?? 1000 + Arena.Distance(cell, foe.Cell));
            Cell near = ways.Keys.OrderBy(cell => Arena.Distance(cell, foes[0].Cell)).Take(12).MinBy(Far);
            if (near != me.Cell && Far(near) < Far(me.Cell))
                good = near;
        }

        if (good is not { } goal)
            return false;
        Cell before = me.Cell;
        WireWriter path = new WireWriter().Long(me.Id);
        foreach (Cell cell in ways[goal])
            At(path, cell);
        await SayAsync("FighterPathRequest", path);
        await PingAsync();
        return me.Cell != before;
    }

    // ---- games

    private Task WalkAsync(Fighter me, IEnumerable<Cell> way) => FightingAsync("FighterPathRequest", way.Aggregate(new WireWriter().Long(me.Id), At));

    private async Task FightingAsync(string name, WireWriter body)
    {
        await SayAsync(name, body);
        await PingAsync();
    }

    /// <summary>Casts what it has of that range on a cell; false when it cannot.</summary>
    private async Task<bool> PlayAsync(Fight fight, Fighter me, FightSpell spell, Cell cell)
    {
        if (fight.Over || !fight.CanCast(me, spell, me.Cell, cell))
            return false;
        await FightingAsync("FightSpellCastRequest", At(new WireWriter().Long(me.Id).Long(spell.Uid), cell));
        return true;
    }

    /// <summary>Plays the games of the client, each by its own rules.</summary>
    private async Task SolveAsync(Fight fight)
    {
        Fighter me = fight.FighterOf(_me)!;
        Puzzle game = fight.Game!;
        if (game.Kitchen > 0)
            await CookAsync(fight, me);
        else if (game.IsDance)
            await DanceAsync(fight, me);
        else if (game.IsCitron)
            await GobbleAsync(fight, me);
        else if (game.Bworkball > 0)
            await RunWithBallAsync(fight, me);
        else if (game.IsCastuc)
            await TalkCastucAsync(fight, me);
        else if (game.Targets.Count > 0)
            await PushAsync(fight, me, game);
        else
            for (int turn = 0; turn < 40 && !fight.Over; turn++)
            {
                await (game.Fetch.Count > 0 ? FetchAsync(fight, me, game) : CatchAsync(fight, me));
                if (!fight.Over)
                    await FightingAsync("FighterTurnEndRequest", new WireWriter().Long(me.Id).Short(fight.Round));
            }

        if (fight.Over)
            return;
        Try($"a game not solved, with {string.Join(',', me.Castable.Select(spell => $"{spell.Id}:{spell.MinRange}-{spell.MaxRange}"))}");
        await FightingAsync("FightGiveUpRequest", new WireWriter());
    }

    /// <summary>The floor of the Bilby Club: in the order of its states, it goes onto the light of each colour and does there the step it asks for.</summary>
    private async Task DanceAsync(Fight fight, Fighter me)
    {
        const int dances = 1932, boxes = 1942, danced = 3701, boxed = 3713, lights = 527, colours = 4;
        for (int left = colours; left > 0 && !fight.Over; left--)
        {
            if (Enumerable.Range(0, colours).Select(colour => (colour, me.InState(dances + colour) ?? me.InState(boxes + colour))).Where(each => each.Item2 is not null).OrderBy(each => each.Item2!.Level).Select(each => (int?)each.colour).FirstOrDefault() is not { } next
                || fight.Zones.FirstOrDefault(zone => zone.Row.Id == lights + next) is not { } light)
                break;
            if (me.Cell != light.Cell)
            {
                IReadOnlyList<Cell> way = Ways(fight, me.Cell, me.MovementPoints, fight.IsFree)[light.Cell];
                await WalkAsync(me, way);
            }

            int points = me.ActionPoints;
            int asked = me.InState(dances + next) is not null ? danced + next : boxed + next;
            if (me.Castable.FirstOrDefault(spell => spell.Id == asked) is { } step)
                await PlayAsync(fight, me, step, me.Cell);
            if (me.ActionPoints == points)
                break;
        }

        if (!fight.Over)
            _notes.Add($"dance: at {me.Cell} with {me.ActionPoints} and {me.MovementPoints} points, states {string.Join(',', Enumerable.Range(1932, 14).Where(state => me.InState(state) is not null).Select(state => $"{state}:{me.InState(state)!.Level}"))}, zones {string.Join(',', fight.Zones.Select(zone => $"{zone.Row.Id}@{zone.Cell}"))}, spells {string.Join(" | ", me.Castable.Select(spell => $"{spell.Id}:{spell.MinRange}-{spell.MaxRange} {spell.Cost} {spell.Criterion}"))}");
    }

    /// <summary>The maze of Dimension Citron: it eats all the orbs out of the reach of the jellies, which it hunts itself while they are frightened.</summary>
    private async Task GobbleAsync(Fight fight, Fighter me)
    {
        const int frightened = 2451, longest = 150;
        for (int turn = 0; turn < longest && !fight.Over; turn++)
        {
            for (int left = 12; left > 0 && !fight.Over; left--)
            {
                Fighter[] jellies = [.. fight.Fighters.Where(each => each.Team != me.Team && each.Present)];
                bool pressed = false;
                foreach (Fighter prey in jellies.Where(each => each.Who.Breed == frightened))
                    foreach (FightSpell press in me.Castable.ToList())
                        pressed = pressed || await PlayAsync(fight, me, press, prey.Cell);
                if (pressed)
                    continue;
                if (me.MovementPoints <= 0)
                    break;

                Dictionary<Cell, int> From(Cell cell) => Ways(fight, cell, 400, each => fight.Arena.At(each.X, each.Y) == each).ToDictionary(each => each.Key, each => each.Value.Count - 1);
                HashSet<Cell> orbs = [.. fight.Zones.Where(zone => zone.Row.Id is Pacgelax.Point or Pacgelax.Bonus).Select(zone => zone.Cell)];
                HashSet<Cell> big = [.. fight.Zones.Where(zone => zone.Row.Id == Pacgelax.Bonus).Select(zone => zone.Cell)];
                var hunters = jellies.Where(each => each.Who.Breed != frightened).Select(each => (Far: From(each.Cell), each.Who.MovementPoints)).ToList();
                var prizes = jellies.Where(each => each.Who.Breed == frightened).Select(each => From(each.Cell)).ToList();
                var near = Ways(fight, me.Cell, me.MovementPoints, fight.IsFree);
                double Worth(Cell cell)
                {
                    IReadOnlyList<Cell> way = near[cell];
                    int eats = way.Skip(1).Count(orbs.Contains);
                    bool scares = way.Skip(1).Any(big.Contains);
                    var far = From(cell);
                    double safe = scares ? 0 : hunters.Select(each => each.Far.GetValueOrDefault(cell, 99) - each.MovementPoints - 1).Select(spare => spare <= 0 ? -10_000 + spare : spare < 6 ? -30.0 * (6 - spare) : 0).Sum();
                    int next = orbs.Where(orb => !way.Contains(orb)).Select(orb => far.GetValueOrDefault(orb, 99)).DefaultIfEmpty(0).Min();
                    int refuge = big.Select(orb => far.GetValueOrDefault(orb, 99)).DefaultIfEmpty(0).Min();
                    double chase = prizes.Select(each => each.GetValueOrDefault(cell, 99)).DefaultIfEmpty(0).Min();
                    return safe + 60 * eats - next - (jellies.Length > 0 && prizes.Count == 0 ? 3 * refuge : 0) - 8 * chase;
                }

                Cell goal = near.Keys.MaxBy(Worth);
                if (goal == me.Cell)
                    break;
                Cell before = me.Cell;
                await WalkAsync(me, near[goal]);
                if (me.Cell == before)
                    break;
            }

            if (!fight.Over)
                await FightingAsync("FighterTurnEndRequest", new WireWriter().Long(me.Id).Short(fight.Round));
            for (int left = 20; left > 0 && !fight.Over && !fight.OwnsTurn(_me); left--)
            {
                _server.Clock.Advance(TimeSpan.FromSeconds(1));
                await PingAsync();
            }
        }
    }

    /// <summary>The language of the Castucs: whatever phrase one of them has said is answered with its own reply, until all of them are content.</summary>
    private async Task TalkCastucAsync(Fight fight, Fighter me)
    {
        const int asks = 2608, replies = 4177, phrases = 5, longest = 60;
        for (int turn = 0; turn < longest && !fight.Over; turn++)
        {
            if (!fight.OwnsTurn(_me))
            {
                _server.Clock.Advance(TimeSpan.FromSeconds(1));
                await PingAsync();
                continue;
            }

            foreach (Fighter speaker in fight.Fighters.Where(each => each.Team != me.Team && each.Present).ToList())
                for (int phrase = 0; phrase < phrases && !fight.Over; phrase++)
                    if (speaker.InState(asks + phrase) is not null && me.Castable.FirstOrDefault(spell => spell.Id == replies + phrase) is { } reply && !await PlayAsync(fight, me, reply, speaker.Cell)
                        && Ways(fight, me.Cell, me.MovementPoints, fight.IsFree).Where(way => fight.CanCast(me, reply, way.Key, speaker.Cell)).Select(way => way.Value).MinBy(way => way.Count) is { Count: > 1 } way)
                    {
                        await WalkAsync(me, way);
                        await PlayAsync(fight, me, reply, speaker.Cell);
                    }

            if (!fight.Over && fight.OwnsTurn(_me))
                await FightingAsync("FighterTurnEndRequest", new WireWriter().Long(me.Id).Short(fight.Round));
        }
    }

    /// <summary>Bworkball: it calls its mates, whom it plays as well, and whoever is nearest takes the ball, or takes it back, and runs with it to the other end.</summary>
    private async Task RunWithBallAsync(Fight fight, Fighter captain)
    {
        const int passes = 4025, takes = 4026, scores = 4045, throwsIn = 4044, sprints = 4023, tackles = 4024, bench = 635, longest = 300;
        int[] calls = [4027, 4028, 4029];                // each brings a mate of another sort, onto its own line
        int called = 0;
        bool reported = false;
        for (int turn = 0; turn < longest && !fight.Over; turn++)
        {
            if (!fight.OwnsTurn(_me) || fight.Current is not { Present: true } me)
            {
                _server.Clock.Advance(TimeSpan.FromSeconds(1));
                await PingAsync();
                continue;
            }

            async Task<bool> TryAsync(int id, Cell cell) => me.Castable.FirstOrDefault(spell => spell.Id == id) is { } spell && await PlayAsync(fight, me, spell, cell);
            if (me == captain)
                foreach (Cell place in fight.Zones.Where(zone => zone.Row.Id == bench).Select(zone => zone.Cell).Where(fight.IsFree).ToList())
                    if (await TryAsync(calls[called % calls.Length], place))
                        called++;
            for (int left = 12; left > 0 && !fight.Over && fight.Current == me; left--)
            {
                Cell before = me.Cell, ball = fight.Ball!.Cell;
                bool holds = fight.BallHolder == me, ours = fight.BallHolder?.Team == me.Team;
                if (holds && (await TryAsync(scores, me.Cell) || await TryAsync(throwsIn, ball)))
                    break;
                if (!ours && await TryAsync(takes, ball))
                    continue;
                bool tackled = false;
                foreach (Fighter rival in fight.Fighters.Where(each => each.Team != me.Team && each.Present && each != fight.Ball && !holds).ToList())
                    tackled = tackled || await TryAsync(tackles, rival.Cell);
                if (tackled)
                    continue;
                // The captain can pass to a runner ahead instead of waiting for
                // another turn in a scrum. Prefer a receiver already in goal.
                int Forward(Cell cell) => me.Team == 0 ? cell.X : -cell.X;
                if (holds)
                {
                    bool passed = false;
                    foreach (var mate in fight.Fighters.Where(f => f.Team == me.Team && f.Present && f != me
                        && f != fight.Ball && Forward(f.Cell) > Forward(me.Cell))
                        .OrderByDescending(f => Fight.InGoal(me.Team, f.Cell)).ThenByDescending(f => Forward(f.Cell)).ToArray())
                    {
                        if (!await TryAsync(passes, mate.Cell)) continue;
                        passed = fight.BallHolder == mate;
                        if (passed)
                        {
                            if (!reported) _notes.Add($"Bworkball: first forward pass in round {fight.Round}");
                            reported = true;
                            break;
                        }
                    }
                    if (passed) break;
                }
                Cell[] rivals = [.. fight.Fighters.Where(each => each.Team != me.Team && each.Present && each != fight.Ball).Select(each => each.Cell)];
                var routes = Ways(fight, me.Cell, 200, fight.IsFree);
                IReadOnlyList<Cell>? way = routes.Where(each => holds ? Fight.InGoal(me.Team, each.Key)
                    : ours ? rivals.Any(rival => Arena.Distance(each.Key, rival) == 1)
                    : Arena.Distance(each.Key, ball) == 1).Select(each => each.Value).MinBy(each => each.Count);
                if (ours && !holds && fight.BallHolder is { } carrier && me != captain)
                    way = routes.Values.Where(path => path.Count <= me.MovementPoints + 1
                            && Arena.Distance(path[^1], carrier.Cell) is >= 2 and <= 5 && path[^1].Y != carrier.Cell.Y)
                        .OrderByDescending(path => Forward(path[^1])).ThenBy(path => path.Count).FirstOrDefault() ?? way;
                if (way is { Count: > 1 } && way.Count - 1 > me.MovementPoints && (holds || !ours))
                    await TryAsync(sprints, me.Cell);
                if (way is not { Count: > 1 } || me.MovementPoints <= 0)
                    break;
                await WalkAsync(me, way.Take(me.MovementPoints + 1));
                if (me.Cell == before)
                    break;
            }

            if (!fight.Over && fight.Current == me)
                await FightingAsync("FighterTurnEndRequest", new WireWriter().Long(me.Id).Short(fight.Round));
        }
    }

    private const int ArcadeTarget = 400;
    private int _arcadePoints;

    /// <summary>Cook the orders with movement and the four chef spells. No direct score or death effects.</summary>
    private async Task CookAsync(Fight fight, Fighter me)
    {
        const int tenderize = 4535, push = 4536, garnish = 4537, pickUp = 4538;
        const int tender = 3045, firstTopping = 3046, score = 3050, baked = 3123;
        int[] recipes = [3051, 3053, 3054, 3055, 3056, 3057, 3058, 3059, 3060];
        Dictionary<long, bool> lanes = [];
        bool Ready(Fighter larva) => Enumerable.Range(firstTopping, 3).Any(id => larva.InState(id) != null);
        async Task Cast(int id, Cell target) => await PlayAsync(fight, me, me.Castable.Single(s => s.Id == id), target);
        async Task Go(Cell cell)
        {
            if (cell != me.Cell && me.MovementPoints > 0 && Ways(fight, me.Cell, 20, fight.IsFree).TryGetValue(cell, out var way))
                await WalkAsync(me, way.Take(me.MovementPoints + 1));
        }

        int points = 0;
        for (int turn = 0; turn < 90 && !fight.Over; turn++)
        {
            // Remember which way each larva entered. At a crossing either lane fits the coordinates.
            var larvae = fight.Fighters.Where(f => f.Team == 1 && f.Present && f.InState(baked) == null).ToList();
            foreach (var larva in larvae)
                lanes.TryAdd(larva.Id, larva.Cell.X is -4 or 2);
            points = Math.Max(points, (me.InState(score)?.Level ?? 0) * 5);
            // Arcade ends after three missed orders. In story mode finish every order instead.
            if (points < ArcadeTarget || fight.Game!.Kitchen == 1)
            {
                foreach (var larva in larvae)
                {
                    var cell = larva.Cell;
                    // Highest scoring order of this colour first. Garnish a surplus larva before pushing it away.
                    int first = larva.Who.Breed switch { 3206 => 0, 3239 => 3, 3240 => 6, _ => throw new InvalidOperationException("Unknown kitchen colour") };
                    int recipe = Array.FindLastIndex(recipes, first + 2, 3, id => me.InState(id) != null);
                    int topping = Math.Max(0, recipe) % 3;
                    bool Carrying() => me.InState(firstTopping + topping) != null;
                    if (!Ready(larva) && !Carrying() && me.ActionPoints >= 2)
                    {
                        var shelf = fight.Zones.Single(z => z.Row.Id == 769 + topping).Cell;
                        await Go(shelf with { Y = shelf.Y + 1 });
                        await Cast(pickUp, shelf);
                    }
                    if (!Ready(larva) && larva.InState(tender) != null && Carrying())
                        await Cast(garnish, cell);

                    var side = lanes[larva.Id] ? cell with { X = cell.X + (cell.X < 0 ? 1 : -1) }
                        : cell with { Y = cell.Y + (cell.Y < -7 ? 1 : -1) };
                    await Go(side);
                    if (me.Cell != side)
                        break;
                    bool oven = fight.Zones.Any(z => z.Row.Id == 772 && z.Cell.X == cell.X * 2 - side.X && z.Cell.Y == cell.Y * 2 - side.Y);
                    if (!Ready(larva) && larva.InState(tender) == null)
                        await Cast(tenderize, cell);
                    if (!Ready(larva) && larva.InState(tender) != null && Carrying())
                        await Cast(garnish, cell);
                    if (oven && Ready(larva))
                        await Cast(push, cell);
                    if (fight.Over)
                        break;
                    if (larva.InState(baked) != null)
                        continue;
                    // Slow it a single tile if a full move would pass the next oven.
                    if (!oven && larva.InState(tender) == null && (lanes[larva.Id] ? cell.Y : cell.X - 6) is -10 or -7 or -4)
                        await Cast(tenderize, cell);
                    break;
                }
            }
            if (!fight.Over)
                await FightingAsync("FighterTurnEndRequest", new WireWriter().Long(me.Id).Short(fight.Round));
        }
        if (fight.Game!.Kitchen == 2)
        {
            _arcadePoints = points;
            _notes.Add($"Arcade kitchen: {points} points after {fight.Round} rounds");
        }
    }

    /// <summary>What a fighter can walk to with so many points, and how.</summary>
    private static Dictionary<Cell, IReadOnlyList<Cell>> Ways(Fight fight, Cell from, int points, Func<Cell, bool> free)
    {
        Dictionary<Cell, IReadOnlyList<Cell>> ways = new() { [from] = [from] };
        Queue<Cell> open = new([from]);
        while (open.TryDequeue(out Cell at))
            if (ways[at].Count <= points)
                foreach (Cell next in fight.Arena.Around(at).Where(next => free(next) && !ways.ContainsKey(next)))
                {
                    ways[next] = [.. ways[at], next];
                    open.Enqueue(next);
                }

        return ways;
    }

    /// <summary>Goes for what is to be fetched, and back to where it began once it has it all.</summary>
    private async Task FetchAsync(Fight fight, Fighter me, Puzzle game)
    {
        FightSpell takes = me.Castable.First();
        Cell[] left = [.. game.Fetch.Select(cell => new Cell(cell[0], cell[1], (short)cell[2])).Where(cell => !_fetched.Contains((fight.Id, cell)))];
        var home = new Cell(game.Start[0], game.Start[1], (short)game.Start[2]);
        IReadOnlyList<Cell>? way = Ways(fight, me.Cell, int.MaxValue - 1, fight.IsFree).Where(each => left.Length == 0 ? each.Key == home : left.Any(cell => Arena.Distance(each.Key, cell) == 1))
            .Select(each => each.Value).MinBy(each => each.Count);
        if (way is { Count: > 1 } && me.MovementPoints > 0)
            await WalkAsync(me, way.Take(me.MovementPoints + 1));
        foreach (Cell cell in left)
            if (await PlayAsync(fight, me, takes, cell))
                _fetched.Add((fight.Id, cell));
    }

    private readonly HashSet<(int, Cell)> _fetched = [];

    /// <summary>Makes the beast run until it is tired, holds it, and then goes beside it to harness it and, tired still, to catch it.</summary>
    private async Task CatchAsync(Fight fight, Fighter me)
    {
        const int endurance = 2999, panic = 3000, harnessed = 3002, tired = 3003, hurries = 4476, calms = 4477, catches = 4478, harnesses = 4479, holds = 4480;
        Fighter beast = fight.Fighters.First(each => each.Team != me.Team);
        int Level(Fighter who, int state) => who.InState(state)?.Level ?? 0;
        FightSpell Of(int id) => me.Castable.First(spell => spell.Id == id);
        async Task<bool> GoAndAsync(int id, int costs)
        {
            FightSpell spell = Of(id);
            foreach (bool hurry in (bool[])[false, true])
            {
                int points = Math.Min(me.MovementPoints + (hurry ? 2 : 0), Level(me, endurance) - costs - (hurry ? 1 : 0));
                if (points < 0 || hurry && !fight.CanCast(me, Of(hurries), me.Cell, me.Cell))
                    continue;
                IReadOnlyList<Cell>? way = Ways(fight, me.Cell, points, fight.IsFree).Where(each => each.Value.Count <= points + 1 && Arena.Distance(each.Key, beast.Cell) is >= 1 and var far && far <= spell.MaxRange)
                    .Select(each => each.Value).MinBy(each => each.Count);
                if (way is null)
                    continue;
                if (hurry)
                    await PlayAsync(fight, me, Of(hurries), me.Cell);
                if (way.Count > 1)
                    await WalkAsync(me, way);
                return await PlayAsync(fight, me, spell, beast.Cell);
            }

            return false;
        }

        bool ready = Level(beast, harnessed) > 0;
        if (ready && Level(beast, tired) >= 12 && await GoAndAsync(catches, 5) || fight.Over)
            return;
        if (Level(beast, tired) >= 8 && Level(me, endurance) >= 12 && await GoAndAsync(holds, 3))
            return;
        if (!ready && Level(beast, tired) >= 10 && Level(me, endurance) >= 12 && await GoAndAsync(harnesses, 5))
            return;
        if (Level(beast, panic) >= 12 && await GoAndAsync(calms, 4))
            return;
        if (ready && Level(beast, tired) >= 16 && Level(me, endurance) < 20)
            return;                                      // it gets its breath back while the beast is worn out
        if (Level(beast, tired) >= 10)
        {
            // where the beast cannot get far from
            IReadOnlyList<Cell> corner = Ways(fight, me.Cell, Math.Min(me.MovementPoints, Math.Max(0, Level(me, endurance) - 10)), fight.IsFree).Values
                .MinBy(way => (Ways(fight, beast.Cell, 5, cell => cell != way[^1] && (cell == me.Cell || fight.IsFree(cell))).Keys.Max(cell => Arena.Distance(cell, way[^1])), way.Count))!;
            if (corner.Count > 1)
                await WalkAsync(me, corner);
            return;
        }

        if (Level(me, endurance) > 4 && fight.Arena.Way(me.Cell, beast.Cell, cell => cell != beast.Cell && !fight.IsFree(cell)) is { } after && after.Count > (Level(beast, tired) >= 10 ? 5 : 8))
            await WalkAsync(me, after.Take(Math.Min(me.MovementPoints, Level(me, endurance) - 4) + 1));
    }

    /// <summary>Pushes every crate to its place, by the shortest way there is.</summary>
    private async Task PushAsync(Fight fight, Fighter me, Puzzle game)
    {
        HashSet<(int, int)> targets = [.. game.Targets.Select(cell => (cell[0], cell[1]))];
        FightSpell pushes = me.Castable.First(spell => spell.MaxRange == 1);
        (int, int) Key(Cell cell) => (cell.X, cell.Y);
        Cell[] crates = [.. fight.Fighters.Where(each => each.Team != me.Team && each.Alive).Select(each => each.Cell).OrderBy(cell => (cell.X, cell.Y))];
        string Name(Cell at, Cell[] set) => $"{Ways(fight, at, 60, cell => !set.Contains(cell)).Keys.Min(Key)} {string.Join(' ', set.Select(Key))}";
        HashSet<string> seen = [Name(me.Cell, crates)];
        Queue<(Cell Me, Cell[] Crates, (Cell From, Cell Crate)[] Done)> open = new([(me.Cell, crates, [])]);
        while (open.TryDequeue(out var now) && seen.Count < 60_000)
        {
            if (targets.All(target => now.Crates.Any(crate => Key(crate) == target)))
            {
                foreach (var (from, crate) in now.Done)
                {
                    if (me.Cell != from)
                        await WalkAsync(me, Ways(fight, me.Cell, 60, fight.IsFree)[from]);
                    await PlayAsync(fight, me, pushes, crate);
                }

                return;
            }

            var ways = Ways(fight, now.Me, 60, cell => !now.Crates.Contains(cell));
            foreach (Cell crate in now.Crates)
                foreach (Cell from in fight.Arena.Around(crate).Where(ways.ContainsKey))
                    if (fight.Arena.At(2 * crate.X - from.X, 2 * crate.Y - from.Y) is { } to && !now.Crates.Contains(to) && fight.Arena.Around(crate).Contains(to))
                    {
                        Cell[] next = [.. now.Crates.Select(each => each == crate ? to : each).OrderBy(cell => (cell.X, cell.Y))];
                        if (seen.Add(Name(from, next)))
                            open.Enqueue((from, next, [.. now.Done, (from, crate)]));
                    }
        }

        _notes.Add($"no way to push {string.Join(' ', crates)} from {me.Cell} to {string.Join(' ', targets)}, of {seen.Count} looked at");
    }
}
