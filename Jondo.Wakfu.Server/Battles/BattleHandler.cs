using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Nations;
using Jondo.Wakfu.Server.Prizes;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Battles;

/// <summary>
/// The battles of the nations for the territories. Each Saturday two of them are fought for: the citizens go in by the
/// entrance there is in each, the side with more points at the end wins, and a nation of those who attack may take the territory.
/// </summary>
public sealed partial class BattleHandler(
    IWakfuNations nations, PrizeHandler prizes, WorldEntry worlds, Population population, Scenery scenery, WorldStates states, TimeProvider clock, Action<string> log) : IAsyncDisposable
{
    public static readonly IReadOnlyList<int> Nations = [30, 31, 32, 33];

    /// <summary>As the client says: an hour, two territories at a time.</summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromMinutes(60);
    private const DayOfWeek Day = DayOfWeek.Saturday;
    private const int AtATime = 2;

    internal static DateTimeOffset Slot(DateTime saturday, int index)
    {
        var local = DateTime.SpecifyKind(saturday.Date.AddHours(index == 0 ? 11 : 22), DateTimeKind.Unspecified);
        return new DateTimeOffset(local, GameCalendar.Paris.GetUtcOffset(local));
    }

    private static readonly TimeSpan Closing = TimeSpan.FromMinutes(15);

    /// <summary>How many of each side a field takes, as the client says.</summary>
    private const int Most = 120;

    private static readonly TimeSpan Look = TimeSpan.FromSeconds(1);

    /// <summary>What the client calls the things of a field, by the number of what each does.</summary>
    internal const string AttackersDoor = "1340", DefendersDoor = "1339";

    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<int, Battle> _battles = new();
    private readonly ConcurrentDictionary<WakfuConnection, int> _near = new();
    private readonly ConcurrentDictionary<long, Place> _outside = new();
    private readonly ConcurrentDictionary<long, BattleRoads> _roads = new();
    private readonly Dictionary<long, (long World, Protector Protector)> _entrances = [];
    private IReadOnlyList<(BattleTerritory Territory, Protector Protector)> _lands = [];
    private IReadOnlyDictionary<int, Teleporter> _teleporters = new Dictionary<int, Teleporter>();
    private HashSet<long> _worlds = [];
    private Territories? _territories;
    private WorldMaps? _maps;
    private ResourceFields? _fields;
    private Task _going = Task.CompletedTask;
    private int _lastId;
    private long _lastCopy = 1L << 32;                   // far from those of the dungeons

    /// <summary>Who has a territory now, for all that have to know.</summary>
    public Func<int, int, Task> Conquered { get; set; } = (_, _) => Task.CompletedTask;
    /// <summary>Where somebody goes when nobody knows where it came from.</summary>
    public Place Home { get; init; }
    public Func<WakfuConnection, bool> IsFighting { get; set; } = _ => false;
    public Func<WakfuConnection, IReadOnlyList<int>, Fights.Ordeal, Func<WakfuConnection, bool, Task>, Task> MeetAsync { get; set; } = (_, _, _, _) => Task.CompletedTask;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["BattleListRequest"] = (client, _) => client.SendAsync(new BattleList([.. _battles.Values.Where(battle => battle.Stage != BattleStage.Closed || clock.GetUtcNow() - battle.Ends < TimeSpan.FromDays(1))
            .OrderBy(battle => battle.Starts).Select(SheetOf)]));
        handlers["BattleLeaveRequest"] = (client, _) => IsFighting(client) ? Task.CompletedTask : GoAsync(client);
    }

    public void UseClient(string folder, Territories territories, WorldMaps maps, ResourceFields fields)
    {
        if (scenery.Elements is not { } elements)
            return;
        (_territories, _maps, _fields) = (territories, maps, fields);
        _teleporters = Teleporter.All(folder);
        foreach (var (id, nation) in nations.Conquests())
            if (territories.All.FirstOrDefault(each => each.Protector.Id == id).Protector is { } taken)
                taken.Nation = nation;
        ILookup<int, Protector> byPlace = territories.All.ToLookup(each => each.Protector.Zone, each => each.Protector);
        IReadOnlyList<BattleTerritory> all = BattleTerritory.All(folder);
        _worlds = [.. all.SelectMany(each => each.Fields).Select(field => field.World)];
        foreach (long world in elements.Worlds())
            foreach (WorldElement entrance in elements.Of(world).Values.Where(each => each.Kind == ElementKind.BattleEntrance))
                if (territories.At(new Place(world, entrance.X, entrance.Y, entrance.Altitude)) is { } protector)
                    _entrances[entrance.Id] = (world, protector);
        HashSet<int> open = [.. _entrances.Values.Select(each => each.Protector.Id)];
        _lands = [.. all.Where(each => each.Fields.Count > 0 && each.Levels.Count > 0).SelectMany(each => byPlace[each.Place].Where(protector => open.Contains(protector.Id)).Take(1).Select(protector => (each, protector)))];
        foreach (long entrance in _entrances.Keys)
            scenery.Changed[(entrance, 0)] = StateOf(entrance);
        Plan();
        _going = GoOnAsync();
    }

    /// <summary>How many territories may be fought for.</summary>
    public int Count => _lands.Count;

    private Battle? Of(WakfuConnection client) => _battles.Values.FirstOrDefault(battle => battle.Inside.ContainsKey(client));

    /// <summary>Those of the side of a player in its battle, itself among them.</summary>
    public IReadOnlyList<WakfuConnection> SideOf(WakfuConnection client) =>
        Of(client) is { } battle && battle.Inside.TryGetValue(client, out BattlePlayer? player) ? [.. battle.Inside.Where(each => each.Value.Side == player.Side).Select(each => each.Key)] : [];

    /// <summary>Whether a world is a field of these battles.</summary>
    public bool IsField(long world) => _worlds.Contains(world);

    public bool IsIn(WakfuConnection client) => client.Character is { } character && _worlds.Contains(character.Place.World) && Of(client) is not null;

    private BattleRoads RoadsOf(BattleField field) => _roads.GetOrAdd(field.World, _ =>
    {
        Place Come(int teleporter) => _teleporters[teleporter].Exits.Select(exit => new Place(exit.World, exit.X, exit.Y, (short)exit.Altitude)).First();
        return new BattleRoads(_maps!, scenery.Elements!, field.World, Come(field.AttackersCome), Come(field.DefendersCome));
    });

    /// <summary>Those of the nation that has the territory defend it, and so do its allies.</summary>
    private bool IsDefender(Battle battle, int nation) => nation == battle.Owner || nations.Links(battle.Owner, wanted: false).GetValueOrDefault(nation) == 1;

    private int InField(Battle battle, int side) => battle.Inside.Count(each => each.Value.Side == side && each.Key.Character is { } character && RoadsOf(battle.Field).CampOf(character.Place) is null);

    private BattleSheet SheetOf(Battle battle)
    {
        BattleSide Side(int side) => battle.SideOf(side, nation => IsDefender(battle, nation), of => battle.Inside.Count(each => each.Value.Side == of));
        return new BattleSheet(battle.Id, battle.Field.Kind, battle.Territory.Id, battle.Level, battle.Starts, battle.Owner, Side(0), Side(1))
        {
            Winner = battle.Winner, Ends = battle.Stage >= BattleStage.Over ? battle.Ends : null,
        };
    }

    /// <summary>The battles of the next day there are some, always the same ones for each day.</summary>
    private void Plan()
    {
        DateTimeOffset now = clock.GetUtcNow();
        DateTime day = GameCalendar.Day(now).ToDateTime(TimeOnly.MinValue);
        while (day.DayOfWeek != Day || now >= Slot(day, 1) + Lasts)
            day = day.AddDays(1);
        int number = DateOnly.FromDateTime(day).DayNumber;
        if (_lands.Count == 0 || _battles.ContainsKey(number * AtATime))
            return;
        var luck = new Random(number);
        var lands = _lands.Where(land => land.Protector.Nation != 0).ToArray();
        luck.Shuffle(lands);
        for (int which = 0; which < Math.Min(AtATime, lands.Length); which++)
        {
            var start = Slot(day, which);
            int field = luck.Next(), level = luck.Next();
            if (start + Lasts > now && !_battles.ContainsKey(number * AtATime + which))
                Add(number * AtATime + which, lands[which], field, level, start);
        }
    }

    private Battle Add(int id, (BattleTerritory Territory, Protector Protector) land, int field, int level, DateTimeOffset starts)
    {
        var battle = new Battle(id, land.Protector, land.Territory, land.Territory.Fields[field % land.Territory.Fields.Count], land.Territory.Levels[level % land.Territory.Levels.Count],
            starts, Interlocked.Increment(ref _lastCopy));
        _battles[id] = battle;
        return battle;
    }

    /// <summary>The staff begins one at once in the territory where it is, or ends the one it is in; false when it can do neither.</summary>
    public bool Begin(WakfuConnection client, BattleKind? kind)
    {
        if (Of(client) is { Stage: BattleStage.Going } own)
        {
            own.Ends = clock.GetUtcNow();
            return true;
        }

        if (client.Character is not { } character || _territories?.At(character.Place) is not { } here || _lands.FirstOrDefault(land => land.Protector.Id == here.Id) is not { Territory: { } territory } land
            || _battles.Values.Any(battle => battle.Protector.Id == here.Id && battle.Stage is BattleStage.Going or BattleStage.Over))
            return false;
        int field = kind is { } wanted ? territory.Fields.ToList().FindIndex(each => each.Kind == wanted) : 0;
        Add(Interlocked.Decrement(ref _lastId) & int.MaxValue, land, Math.Max(0, field), 0, clock.GetUtcNow());
        return true;
    }

    private async Task GoOnAsync()
    {
        using var timer = new PeriodicTimer(Look, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
                foreach (Battle battle in _battles.Values)
                    try
                    {
                        await LookAtAsync(battle);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        log($"battle {battle.Id}: {e}");
                    }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task LookAtAsync(Battle battle)
    {
        DateTimeOffset now = clock.GetUtcNow();
        switch (battle.Stage)
        {
            case BattleStage.Soon when now >= battle.Starts:
                battle.Stage = BattleStage.Going;
                battle.NextMinute = now;
                log($"battle {battle.Id} ({battle.Field.Kind}, level {battle.Level}) begins for the territory of {battle.Protector.Id}, of nation {battle.Owner}");
                await PrepareAsync(battle);
                await ToAllAsync(new BattleBegins(battle.Territory.Place));
                await ShowAsync(battle);
                break;
            case BattleStage.Going when now >= battle.Ends:
                await EndAsync(battle);
                break;
            case BattleStage.Going:
                await PlayAsync(battle, now);
                break;
            case BattleStage.Over when now >= battle.Ends + Closing:
                battle.Stage = BattleStage.Closed;
                foreach (WakfuConnection client in battle.Inside.Keys)
                    await GoAsync(client);
                await ClearAsync(battle);
                await ShowAsync(battle);
                Plan();
                break;
        }

        foreach (WakfuConnection client in battle.Inside.Keys.Where(client => client.Character is { } character && Rested(character.Id, now)))
            await states.TakeAsync(client, BattleStates.Beaten);
        if (battle.Stale)
        {
            battle.Stale = false;
            await TellScoreAsync(battle);
        }

        bool Rested(long character, DateTimeOffset at) => _beaten.TryGetValue(character, out DateTimeOffset until) && at >= until && _beaten.TryRemove(character, out _);
    }

    /// <summary>The entrances of its territory change, and whoever is there is told of it.</summary>
    private async Task ShowAsync(Battle battle)
    {
        foreach (var (entrance, (world, _)) in _entrances.Where(each => each.Value.Protector.Id == battle.Protector.Id))
        {
            ElementState now = scenery.Changed[(entrance, 0)] = StateOf(entrance);
            await ToAllAsync(new ElementChanges(now), client => client.Character?.Place is { Copy: 0 } place && place.World == world);
        }

        foreach (WakfuConnection client in population.Everybody())
            await WalkedAsync(client, again: true);
    }

    private ElementState StateOf(long entrance)
    {
        var (world, protector) = _entrances[entrance];
        bool open = _battles.Values.Any(battle => battle.Protector.Id == protector.Id && battle.Stage == BattleStage.Going);
        return Scenery.AsMade(scenery.Elements!.Of(world)[entrance]) with { State = (short)(Math.Max(0, Nations.Index().FirstOrDefault(each => each.Item == protector.Nation).Index) * 2 + (open ? 1 : 0)) };
    }

    private Task ToAllAsync(IToClient what, Func<WakfuConnection, bool>? which = null) =>
        Population.TellAsync(population.Everybody().Where(client => which?.Invoke(client) != false).Select(client => (client, what)));

    private static Task ToThoseInAsync(Battle battle, IToClient what) => Population.TellAsync(battle.Inside.Keys.Select(client => (client, what)));

    /// <summary>Somebody has walked, or something has happened: its client has to know of the battle of the territory it is in.</summary>
    public Task WalkedAsync(WakfuConnection client) => WalkedAsync(client, again: false);

    private async Task WalkedAsync(WakfuConnection client, bool again)
    {
        if (client.Character is not { Place: { Copy: 0 } place } || _territories?.At(place) is not { } here
            || _battles.Values.Where(each => each.Protector.Id == here.Id && each.Stage is BattleStage.Going or BattleStage.Over).MaxBy(each => each.Starts) is not { } battle)
        {
            _near.TryRemove(client, out _);
            return;
        }

        if (!again && _near.TryGetValue(client, out int told) && told == battle.Id)
            return;
        _near[client] = battle.Id;
        await client.SendAsync(new BattleHere(SheetOf(battle)));
    }

    /// <summary>Somebody uses something; false when it has nothing to do with battles.</summary>
    public async Task<bool> UseAsync(WakfuConnection client, WorldElement element, int action)
    {
        if (element.Kind != ElementKind.BattleEntrance)
            return false;
        if (client.Character is { } character && !IsFighting(client) && _entrances.TryGetValue(element.Id, out var entrance)
            && _battles.Values.FirstOrDefault(each => each.Protector.Id == entrance.Protector.Id && each.Stage == BattleStage.Going) is { } battle)
        {
            if (!Nations.Contains(character.Nation) || Experience.LevelAt(character.Experience) < FromLevel(battle.Level))
                return true;                             // the client has said why already
            _outside[character.Id] = character.Place;
            await worlds.TravelAsync(client, ComeOf(battle, SideOf(battle, character)));
        }

        return true;
    }

    /// <summary>The lowest level a battle takes, which the client goes by too.</summary>
    private static int FromLevel(int level) => level switch { 50 => 0, 80 => 51, 110 => 81, 140 => 111, 170 => 141, 200 => 171, 230 => 201, _ => 231 };

    private int SideOf(Battle battle, WakfuCharacter character) =>
        battle.Players.TryGetValue(character.Id, out BattlePlayer? before) ? before.Side : IsDefender(battle, character.Nation) ? Battle.Defenders : Battle.Attackers;

    private Place ComeOf(Battle battle, int side) => RoadsOf(battle.Field).Come[side] with { Copy = battle.Copy };

    /// <summary>Where somebody who comes back to the game goes when it was in a battle: to its camp, or outside when it is over.</summary>
    public Place Back(WakfuCharacter character)
    {
        if (!_worlds.Contains(character.Place.World))
            return character.Place;
        Battle? battle = _battles.Values.FirstOrDefault(each => each.Stage is BattleStage.Going or BattleStage.Over && each.Players.ContainsKey(character.Id));
        return battle is not null ? ComeOf(battle, battle.Players[character.Id].Side) : OutsideOf(character);
    }

    private Place OutsideOf(WakfuCharacter character) => _outside.GetValueOrDefault(character.Id, Home);

    private Task GoAsync(WakfuConnection client) => IsIn(client) ? worlds.TravelAsync(client, OutsideOf(client.Character!)) : Task.CompletedTask;

    /// <summary>Somebody is about to go into a world: its client has to know of the battle there before the world itself.</summary>
    public Task ComingAsync(WakfuConnection client, Place place) => Open(place) is { } battle ? client.SendAsync(new BattleJoined(SheetOf(battle))) : Task.CompletedTask;

    private Battle? Open(Place place) => !_worlds.Contains(place.World) ? null
        : _battles.Values.FirstOrDefault(each => each.Copy == place.Copy && each.Stage is BattleStage.Going or BattleStage.Over);

    /// <summary>The client of somebody has loaded the world it has gone to.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Character is not { } character)
            return;
        if (!_worlds.Contains(character.Place.World))
        {
            await WalkedAsync(client, again: true);
            return;
        }

        if (Open(character.Place) is not { } battle)
        {
            await worlds.TravelAsync(client, OutsideOf(character));
            return;
        }

        BattlePlayer player = battle.Players.GetOrAdd(character.Id, _ => new BattlePlayer(character.Id, SideOf(battle, character), character.Nation) { Level = Experience.LevelAt(character.Experience), IsSimulated = client.IsSimulated });
        battle.Inside[client] = player;
        log($"character {character.Id} comes to battle {battle.Id} on side {player.Side}");
        await client.SendAsync(new BattleJoined(SheetOf(battle)));
        await states.PutAsync(client, BattleStates.Side[player.Side].Id, BattleStates.Side[player.Side].PutBy);
        await client.SendAsync(new SceneMoment(BattleScenes.All, BattleScenes.Come, battle.Protector.Id));
        await client.SendAsync(new SceneMoment(battle.Field.Scene, BattleScenes.ComeTo(battle.Field.Kind), player.Side));
        battle.Stale = true;
    }

    /// <summary>Somebody goes to another world, or out of the game.</summary>
    public async Task PartAsync(WakfuConnection client)
    {
        _near.TryRemove(client, out _);
        if (Of(client) is not { } battle || !battle.Inside.TryRemove(client, out _))
            return;
        lock (battle.Queue)
            battle.Queue.Remove(client);
        await states.TakeAsync(client, [.. client.States.Keys.Where(BattleStates.All.Contains)]);
        battle.Stale = true;
    }

    /// <summary>Through the door of a camp: out while there is room in the field, and always in.</summary>
    private async Task PassAsync(WakfuConnection client, Battle battle, BattlePlayer player)
    {
        BattleRoads roads = RoadsOf(battle.Field);
        if (roads.CampOf(client.Character!.Place) is null)
        {
            await states.TakeAsync(client, BattleStates.Carried);
            await worlds.TravelAsync(client, ComeOf(battle, player.Side));
            battle.Stale = true;
            return;
        }

        int inside = InField(battle, player.Side);
        if (battle.Stage != BattleStage.Going)
            return;
        if (inside >= Most)
        {
            int at;
            lock (battle.Queue)
            {
                if (!battle.Queue.Contains(client))
                    battle.Queue.Add(client);
                at = battle.Queue.IndexOf(client) + 1;
            }

            await client.SendAsync(new SceneMoment(BattleScenes.All, BattleScenes.Full, Most, inside, 1, inside, player.Side));
            await client.SendAsync(new SceneMoment(BattleScenes.All, BattleScenes.InLine, at));
            return;
        }

        await worlds.TravelAsync(client, roads.Outside[player.Side] with { Copy = battle.Copy });
        battle.Stale = true;
    }

    /// <summary>Those who wait at a door go as soon as somebody leaves the field.</summary>
    private async Task LetInAsync(Battle battle)
    {
        for (int side = 0; side < 2; side++)
            if (InField(battle, side) < Most)
            {
                WakfuConnection? next;
                lock (battle.Queue)
                    if ((next = battle.Queue.FirstOrDefault(each => battle.Inside.GetValueOrDefault(each)?.Side == side)) is not null)
                        battle.Queue.Remove(next);
                if (next is not null)
                    await worlds.TravelAsync(next, RoadsOf(battle.Field).Outside[side] with { Copy = battle.Copy });
            }
    }

    /// <summary>What everybody inside sees of how it goes, and those who look at it from its territory.</summary>
    private async Task TellScoreAsync(Battle battle)
    {
        BattleSheet sheet = SheetOf(battle);
        long[] Now(BattlePlayer player) => battle.Field.Kind switch
        {
            BattleKind.Escort or BattleKind.HeroicEscort =>
                [battle.Scores[0], battle.Gathered[0], battle.Scores[1], battle.Gathered[1], player.Score, player.Side, sheet.Attackers.Members, sheet.Defenders.Members],
            BattleKind.Flowers or BattleKind.HeroicFlowers =>
                [battle.Scores[0], battle.Scores[1], player.Score, player.Side, battle.Gathered[0], battle.Gathered[1], sheet.Attackers.Members, sheet.Defenders.Members],
            _ => [battle.Scores[0], battle.Scores[1], player.Score, player.Side, sheet.Attackers.Members, sheet.Defenders.Members],
        };
        await Population.TellAsync(battle.Inside.SelectMany(each => new (WakfuConnection, IToClient)[]
        {
            (each.Key, new BattleScore(false, battle.Scores[0])), (each.Key, new BattleScore(true, battle.Scores[1])),
            (each.Key, new SceneMoment(battle.Field.Scene, BattleScenes.Score(battle.Field.Kind), Now(each.Value))),
        }));
        await Population.TellAsync(_near.Where(each => each.Value == battle.Id).Select(each => (each.Key, (IToClient)new BattleCount(battle.Id, sheet.Attackers, sheet.Defenders))));
    }

    private static void Score(Battle battle, int side, int team, BattlePlayer? player = null, int own = 0)
    {
        if (battle.Stage != BattleStage.Going)
            return;
        lock (battle.Scores)
        {
            battle.Scores[side] += team;
            if (player is not null)
                player.Score += own;
        }

        battle.Stale = true;
    }

    /// <summary>Somebody has won a battle for a nation, on a side.</summary>
    public Func<WakfuConnection, int, int, Task> Won { get; init; } = (_, _, _) => Task.CompletedTask;

    /// <summary>
    /// Whether somebody is there until the end. Read from the client: what its scene does then is "only for the players still present in the instance when the
    /// battlefield ends" (2320.lua, 19485). Who lost the connection and is back by then is one of them, also while its world loads.
    /// </summary>
    private bool IsStill(Battle battle, BattlePlayer player) => battle.Inside.Values.Contains(player)
        || population.Everybody().Any(each => each.Character is { } character && character.Id == player.Id && character.Place.World == battle.Field.World && character.Place.Copy == battle.Copy);

    /// <summary>The time is over: the side with more points wins, and the prizes of those who are still there wait for them.</summary>
    private async Task EndAsync(Battle battle)
    {
        battle.Stage = BattleStage.Over;
        battle.Ends = clock.GetUtcNow();
        (bool taken, battle.Winner) = Battle.Outcome(battle.Scores, [.. battle.Players.Values], battle.Owner);
        log($"battle {battle.Id} ends {battle.Scores[0]} to {battle.Scores[1]}, won by nation {battle.Winner}");
        await TellScoreAsync(battle);
        if (battle.Winner != battle.Owner)
        {
            battle.Protector.Nation = battle.Winner;
            nations.Conquer(battle.Protector.Id, battle.Winner);
            await Conquered(battle.Protector.Id, battle.Winner);
        }

        BattleSheet sheet = SheetOf(battle);
        foreach (BattlePlayer player in battle.Players.Values.Where(each => IsStill(battle, each)).ToList())
        {
            Prize prize = BattlePrizes.For(battle.Level, battle.Territory.Id, player, won: player.Side == (taken ? Battle.Attackers : Battle.Defenders));
            if (!prize.IsEmpty)
                prize = prizes.Add(prize);
            foreach (WakfuConnection client in battle.Inside.Where(each => each.Value == player).Select(each => each.Key))
            {
                // Ours: for its own nation, and only for whoever has scored, as with the prizes. The laws do not say.
                if (player.Score > 0 && player.Side == (taken ? Battle.Attackers : Battle.Defenders))
                    await Won(client, player.Nation, player.Side);
                await Population.TellAsync([(client, new BattleOver(player.Score, sheet, prize)), (client, new SceneMoment(BattleScenes.All, BattleScenes.Closes, (long)Closing.TotalMilliseconds))]);
            }
        }

        await ShowAsync(battle);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _going;
        _stop.Dispose();
    }
}
