using System.Diagnostics;
using System.Runtime.CompilerServices;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The things to use of the worlds. The client keeps nine squares of map around the one the server says, and knows of
/// nothing to use in them until it is told; so each player is moved from square to square, at the pace it walks and
/// not when it says where it goes, and hears of what each new one has.
/// </summary>
public sealed partial class Scenery
{
    private sealed class View
    {
        public long World { get; set; } = long.MinValue;
        public Dictionary<long, Reveal> Shown { get; } = [];
        public HashSet<long> Timers { get; } = [];
        public (int X, int Y) Square { get; set; }
        public CancellationTokenSource Walk { get; set; } = new();
        public SemaphoreSlim Turn { get; } = new(1, 1);
    }

    private readonly ConditionalWeakTable<WakfuConnection, View> _views = [];

    /// <summary>What the client's folder says there is; without it, nothing.</summary>
    public WorldElements? Elements { get; set; }

    /// <summary>What is not as the client's maps say it is made, in each copy of a world.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<(long Id, long Copy), ElementState> Changed { get; } = [];

    /// <summary>What opens and closes in the copy somebody is in; null for all the others.</summary>
    public Func<Place, WorldElement, ElementState?> Gated { get; set; } = (_, _) => null;

    /// <summary>How far from something it still works, in cells.</summary>
    private const int Reach = 6;

    /// <summary>Whether there is something of a kind near enough; everywhere, before the worlds are read.</summary>
    public bool IsBeside(Place place, ElementKind kind) => Elements is not { } elements
        || elements.Of(place.World).Values.Any(element => element.Kind == kind && Math.Max(Math.Abs(element.X - place.X), Math.Abs(element.Y - place.Y)) <= Reach);

    /// <summary>What else there is in the cells that come into sight.</summary>
    public Func<Place, Func<Place, bool>, IEnumerable<IToClient>> More { get; set; } = (_, _) => [];

    /// <summary>The world has just been loaded: the client is on its square and has nothing yet.</summary>
    public Task ArriveAsync(WakfuConnection client)
    {
        _views.GetOrCreateValue(client).World = long.MinValue;
        return JumpAsync(client);
    }

    /// <summary>The player is all at once somewhere else of its world.</summary>
    public Task JumpAsync(WakfuConnection client) =>
        client.Character is { } character ? WalkAsync(client, [character.Place], TimeSpan.Zero) : Task.CompletedTask;

    public async Task WalkAsync(WakfuConnection client, IReadOnlyList<Place> cells, TimeSpan perCell)
    {
        if (Elements is null)
            return;
        View view = _views.GetOrCreateValue(client);
        CancellationToken stop = Restart(view);
        await MoveAsync(client, view, cells[0], stop);
        if (cells.Any(cell => SquareOf(cell) != view.Square))
            _ = FollowAsync(client, view, cells, perCell, stop);
    }

    private async Task FollowAsync(
        WakfuConnection client, View view, IReadOnlyList<Place> cells, TimeSpan perCell, CancellationToken stop)
    {
        try
        {
            long began = Stopwatch.GetTimestamp();
            for (int at = 1; at < cells.Count; at++)
            {
                if (SquareOf(cells[at]) == SquareOf(cells[at - 1]))
                    continue;
                TimeSpan left = perCell * at - Stopwatch.GetElapsedTime(began);
                if (left > TimeSpan.Zero)
                    await Task.Delay(left, stop);
                await MoveAsync(client, view, cells[at], stop);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Another walk took its place, or nobody is there any more.
        }
    }

    private static CancellationToken Restart(View view)
    {
        var next = new CancellationTokenSource();
        CancellationTokenSource last;
        lock (view)
            (last, view.Walk) = (view.Walk, next);
        last.Cancel();
        return next.Token;
    }

    private async Task MoveAsync(WakfuConnection client, View view, Place place, CancellationToken stop)
    {
        await view.Turn.WaitAsync(CancellationToken.None);
        try
        {
            if (!stop.IsCancellationRequested)
                await TellAsync(client, view, place);
        }
        finally
        {
            view.Turn.Release();
        }
    }

    /// <summary>What is new to a client that comes to a square: the squares around it that were not around the last one.</summary>
    private async Task TellAsync(WakfuConnection client, View view, Place place)
    {
        (int X, int Y) square = SquareOf(place), last = view.Square;
        bool sameWorld = view.World == place.World;
        if (sameWorld && square == last)
            return;
        (view.World, view.Square) = (place.World, square);
        await client.SendAsync(new MapCenter(place.X, place.Y)); // on arrival too: its small map waits for it
        if (!sameWorld)
            view.Shown.Clear();
        else if (view.Shown.Count != 0)
            foreach (long id in view.Shown.Keys.Where(id => !Touch(SquareOf(Elements!.Of(place.World)[id].X, Elements.Of(place.World)[id].Y), square)).ToList())
                view.Shown.Remove(id);
        List<ElementState> fresh =
        [
            .. Elements!.Of(place.World).Values
                .Where(element => !Controls(place.World, element.Id) && Touch(SquareOf(element.X, element.Y), square) && !(sameWorld && Touch(SquareOf(element.X, element.Y), last)))
                .Select(element => Gated(place, element) is { } gate ? Reveals(client, element.Id) ? gate with { Visible = true, Usable = true } : gate.Visible ? gate : null
                    : IsShown(element) || Reveals(client, element.Id) ? StateOf(element, place.Copy) : null)
                .OfType<ElementState>(),
        ];
        if (fresh.Count > 0)
            await client.SendAsync(new ElementsAppear(fresh));
        await UpdateAsync(client, view);
        foreach (IToClient more in More(place, cell => SquareOf(cell) is var of && Touch(of, square) && !(sameWorld && Touch(of, last))))
            await client.SendAsync(more);
    }

    /// <summary>Something of a copy of a world is in another state, for all those that have it around.</summary>
    /// <param name="appears">It was not there for them until now.</param>
    public Task ChangeAsync(Place copy, WorldElement element, ElementState now, bool appears) =>
        TellAroundAsync(copy with { X = element.X, Y = element.Y }, appears ? new ElementsAppear([now]) : new ElementChanges(now));

    /// <summary>Tells something to all those whose client has the square of a cell.</summary>
    public Task TellAroundAsync(Place cell, IToClient news) =>
        Population.TellAsync(_seers(cell).Where(client => _views.TryGetValue(client, out View? view) && view.World == cell.World && Touch(SquareOf(cell), view.Square))
            .Select(client => (client, news)));

    private Func<Place, IEnumerable<WakfuConnection>> _seers = _ => [];

    /// <summary>Who is in a copy of a world.</summary>
    public void UsePopulation(Population population) =>
        _seers = copy => population.Everybody().Where(client => client.Character?.Place.IsWith(copy) == true);
    // Unlike public machines, quest chests and doors depend on the character, including after relogging.
    private ILookup<long, Reveal> _stages = Enumerable.Empty<Reveal>().ToLookup(rule => rule.World);
    internal void Stages(IEnumerable<Reveal> rules) => _stages = rules.Where(rule => rule.World != 0).ToLookup(rule => rule.World);
    private bool Controls(long world, long element) => _stages.Contains(world) && _stages[world].Any(rule => rule.Element == element);

    /// <summary>What a story has for something at this moment for a player; null when it is not there.</summary>
    private Reveal? RuleOf(WakfuConnection client, long world, long element) => _stages[world].FirstOrDefault(rule => rule.Element == element && Holds(client, rule.When));

    private ElementState StateBy(Reveal rule, WorldElement element, long copy)
    {
        ElementState made = StateOf(element, copy);
        return made with { State = rule.State ?? made.State, Usable = made.Usable && !rule.Idle, Blocks = !rule.Open && (made.Blocks || rule.Barrier) };
    }

    /// <summary>How something that a story shows and hides is for a player at this moment; null when it is not there.</summary>
    internal ElementState? SeenBy(WakfuConnection client, Place place, WorldElement element) =>
        RuleOf(client, place.World, element.Id) is { Trap: null } rule ? StateBy(rule, element, place.Copy) : null;

    /// <summary>What the client can draw; null before its folder is read.</summary>
    public ElementLooks? Looks { get; set; }

    internal Func<WakfuConnection, string, bool> Holds { get; set; } = (_, _) => false;
    internal bool Allows(WakfuConnection client, long world, long element) =>
        !Controls(world, element) || RuleOf(client, world, element) is { Idle: false };

    internal HashSet<Cell>? Barriers(WakfuConnection client, long world)
    {
        if (!_stages.Contains(world) || Elements is null)
            return null;
        HashSet<Cell>? result = null;
        foreach (var rule in _stages[world])
            if (rule.Barrier && Elements.Of(world).GetValueOrDefault(rule.Element) is { } gate && RuleOf(client, world, rule.Element) == rule)
                (result ??= []).Add(new Cell(gate.X, gate.Y, gate.Altitude));
        return result;
    }

    /// <summary>
    /// The cells that something takes up where a player is: the client lets nobody into the cell of a thing that blocks and is
    /// seen (Rj.bdN), such as a statue or a board, and in a fight it draws it as shut.
    /// </summary>
    internal IEnumerable<Cell> TakenUp(WakfuConnection client, Place place)
    {
        if (Elements is not { } elements)
            yield break;
        foreach (WorldElement element in elements.Of(place.World).Values)
        {
            if (!Touch(SquareOf(element.X, element.Y), SquareOf(place)))
                continue;
            ElementState? told = Controls(place.World, element.Id)
                ? SeenBy(client, place, element)
                : Gated(place, element) is { } gate ? gate with { Visible = gate.Visible || Reveals(client, element.Id) }
                : element.FromTheClient ? AsMade(element) with { Visible = element.Visible }
                : IsShown(element) || Reveals(client, element.Id) ? StateOf(element, place.Copy) : null;
            // Two kinds have it their own way, whatever their map says (bEQ and bEF).
            bool blocks = element.Kind is not ElementKind.MarketBoard && (element.Kind is ElementKind.GameCollection || told?.Blocks == true);
            if (blocks && told is { Visible: true })
                yield return new Cell(element.X, element.Y, element.Altitude);
        }
    }

    internal async Task RefreshAsync(WakfuConnection client)
    {
        if (!_views.TryGetValue(client, out var view) || !_stages.Contains(view.World))
            return;
        await view.Turn.WaitAsync();
        try { await UpdateAsync(client, view); }
        finally { view.Turn.Release(); }
    }

    private async Task UpdateAsync(WakfuConnection client, View view)
    {
        if (Elements is null || !_stages.Contains(view.World) || client.Character?.Place.World != view.World)
            return;
        List<long> gone = [];
        List<ElementState> fresh = [], changed = [];
        foreach (long id in _stages[view.World].Select(rule => rule.Element).Distinct())
        {
            if (Elements.Of(view.World).GetValueOrDefault(id) is not { } element
                || !Touch(SquareOf(element.X, element.Y), view.Square))
                continue;
            if (RuleOf(client, view.World, id) is { } rule)
            {
                bool there = view.Shown.TryGetValue(id, out Reveal? last);
                if (there && last == rule)
                    continue;
                view.Shown[id] = rule;
                ElementState now = rule.Trap is { HalfPeriodMs: > 0 } trap ? Floor(element, trap) : StateBy(rule, element, client.Character.Place.Copy);
                (there ? changed : fresh).Add(now);
                if (rule.Trap is { HalfPeriodMs: > 0 } timed && view.Timers.Add(id))
                    _ = AlternateAsync(client, view, element, timed, view.World);
            }
            else if (view.Shown.Remove(id))
                gone.Add(element.Id);
        }
        if (gone.Count > 0)
            await client.SendAsync(new ElementsGone(gone));
        if (fresh.Count > 0)
            await client.SendAsync(new ElementsAppear(fresh));
        foreach (ElementState each in changed)
            await client.SendAsync(new ElementChanges(each));
    }

    /// <summary>Whether a quest of a player shows it something that others do not see.</summary>
    public Func<WakfuConnection, long, bool> Reveals { get; set; } = (_, _) => false;

    /// <summary>What is around a player and not everybody sees.</summary>
    public IReadOnlyList<WorldElement> SecretsOf(WakfuConnection client) => client.Character is not { Place: var place } || Elements is not { } elements ? []
        : [.. elements.Of(place.World).Values.Where(element => !Controls(place.World, element.Id) && !IsShown(element) && Touch(SquareOf(element.X, element.Y), SquareOf(place)) && Reveals(client, element.Id))];

    /// <summary>A player sees some things it did not, all at once.</summary>
    public Task RevealAsync(WakfuConnection client, IReadOnlyList<WorldElement> found) =>
        found.Count > 0 ? client.SendAsync(new ElementsAppear([.. found.Select(element => StateOf(element, client.Character?.Place.Copy ?? 0))])) : Task.CompletedTask;

    /// <summary>What only runs scripts of the game's own server is left out: nobody would answer for it.</summary>
    public static bool IsShown(WorldElement element) => !element.FromTheClient && element.Kind switch
    {
        ElementKind.Trigger or ElementKind.StopTrigger or ElementKind.ZoneTrigger or ElementKind.Door => false,
        ElementKind.Zaap => true,
        ElementKind.Stele => true,                       // two begin hidden, that of Nox and that of the Wa: a scene of the game's server brings them out
        _ => element.Visible,
    };

    private ElementState StateOf(WorldElement element, long copy) => Changed.GetValueOrDefault((element.Id, copy)) ?? AsMade(element);

    public static ElementState AsMade(WorldElement element) => new(element.Id, element.State)
    {
        Usable = Travels.CanBeUsed(element), Blocks = element.Blocks, Direction = element.Direction, Sitter = element.Kind == ElementKind.Stool ? 0 : null,
    };

    private static bool Touch((int X, int Y) one, (int X, int Y) other) =>
        Math.Abs(one.X - other.X) <= 1 && Math.Abs(one.Y - other.Y) <= 1;

    /// <summary>Whether the client of somebody has the square of a cell: during a walk it has those around where it is by then.</summary>
    internal bool HasSquareOf(WakfuConnection client, Place cell) => _views.TryGetValue(client, out View? view) && view.World == cell.World
        ? Touch(SquareOf(cell), view.Square) : client.Character is { } character && IsAround(character.Place, cell);

    /// <summary>Whether somebody has the square of a cell, which is one of those around its own.</summary>
    internal static bool IsAround(Place seer, Place cell) => Touch(SquareOf(seer), SquareOf(cell));

    public static (int X, int Y) SquareOf(Place place) => SquareOf(place.X, place.Y);

    private static (int X, int Y) SquareOf(int x, int y) =>
        ((int)Math.Floor(x / (double)MapBlock.Side), (int)Math.Floor(y / (double)MapBlock.Side));
}
