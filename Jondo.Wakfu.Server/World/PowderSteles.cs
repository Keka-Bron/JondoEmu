using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Server.World;

/// <summary>The four steles of a dungeon of one room, each of which makes its boss harder for some Powder.</summary>
/// <param name="Elements">The stones, from the first to the last, and the state that each of them puts on the boss.</param>
/// <param name="Look">The moment of the scene for who looks at one, and the one for who wakes it.</param>
/// <param name="Prizes">What the boss only leaves when there is one awake, when there are two, and so on.</param>
public sealed record SteleSet(long World, IReadOnlyList<long> Elements, IReadOnlyList<int> States, int Scene, int Look, int Use, IReadOnlyList<IReadOnlyList<int>> Prizes)
{
    /// <summary>Whether the moment of waking one is told its state too; the towers and one more are only told how many there are.</summary>
    public bool TellsState { get; init; }
}

/// <summary>All of them.</summary>
/// <param name="Counts">The states of the client that say how many are awake, which give the players prospecting and wisdom for each: the first one, the second...</param>
public sealed record SteleSets(IReadOnlyList<int> Counts, IReadOnlyList<SteleSet> Steles)
{
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static SteleSets Load(string? content) => content is not null && Path.Combine(content, "steles.json") is var file && File.Exists(file)
        ? JsonSerializer.Deserialize<SteleSets>(File.ReadAllText(file), Format) ?? new([], []) : new([], []);
}

/// <summary>What the steles that are awake make of the fight with a boss.</summary>
/// <param name="Awake">How many there are.</param>
/// <param name="States">The states of the boss: those of the stones and those that count them.</param>
public sealed record AwakeSteles(int Awake, IReadOnlyList<int> States, IReadOnlyList<IReadOnlyList<int>> Prizes)
{
    /// <summary>A kind without the prizes that take more steles than there are awake. Where its table has the same thing more than once, each row is of one step.</summary>
    internal Monster Of(Monster kind)
    {
        Dictionary<int, int> rows = [];
        bool May(MonsterDrop drop)
        {
            int[] steps = [.. Prizes.Index().Where(step => step.Item.Contains(drop.Item)).Select(step => step.Index + 1)];
            if (steps.Length == 0)
                return true;
            int row = rows[drop.Item] = rows.GetValueOrDefault(drop.Item) + 1;
            return steps[Math.Min(row, steps.Length) - 1] <= Awake;
        }

        return kind.Drops.Any(drop => Prizes.Any(step => step.Contains(drop.Item))) ? kind with { Drops = [.. kind.Drops.Where(May)] } : kind;
    }
}

/// <summary>
/// The steles that are woken with Powder. Each copy of a dungeon has its own; when the fight is lost or the stasis changes they are asleep again, and have to be paid once more
/// (the scenes of the client say so: "Defaite du combat - Reset les steles"), and once the boss has been beaten there is nothing else to wake them for.
/// </summary>
public sealed class PowderSteles(Scenery scenery, Population population, ItemHandler items, DeviceHandler devices, Action<string> log)
{
    /// <summary>The state in which the client draws the first stone awake; the other three follow, each in the colour that its text has.</summary>
    private const short FirstAwake = 2;

    private sealed class Row
    {
        public List<long> Awake { get; } = [];
        public bool Paying { get; set; }
        public bool Done { get; set; }
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<(long World, long Copy), Row> _rows = [];
    private SteleSets _all = new([], []);

    public void UseClient(string? content) => _all = SteleSets.Load(content);

    private SteleSet? In(Place place) => place.Copy == 0 ? null : _all.Steles.FirstOrDefault(each => each.World == place.World);

    private Row RowOf(Place place)
    {
        if (!_rows.TryGetValue((place.World, place.Copy), out Row? row))
            _rows[(place.World, place.Copy)] = row = new Row();
        return row;
    }

    /// <summary>How a stele is in the copy of somebody; null for all the rest.</summary>
    public ElementState? StateOf(Place place, WorldElement element)
    {
        if (In(place) is not { } set || !set.Elements.Contains(element.Id))
            return null;
        lock (_gate)
        {
            Row row = RowOf(place);
            bool awake = row.Awake.Contains(element.Id);
            return Scenery.AsMade(element) with { State = awake ? (short)(FirstAwake + set.Elements.ToList().IndexOf(element.Id)) : element.State, Visible = true, Blocks = true, Usable = !row.Done && !awake };
        }
    }

    /// <summary>What those that are awake make of a fight; null when there is none of them in its dungeon.</summary>
    public AwakeSteles? For(MonsterGroup group)
    {
        Place place = group.Middle;
        if (group.Area is not { Boss: not 0, Dungeon: > 0, Passing: false } || In(place) is not { } set)
            return null;
        lock (_gate)
        {
            List<long> awake = RowOf(place).Awake;
            return new AwakeSteles(awake.Count, [.. _all.Counts.Take(awake.Count), .. awake.Select(each => set.States[set.Elements.ToList().IndexOf(each)])], set.Prizes);
        }
    }

    /// <summary>Somebody looks at one or wakes it; false for all the rest.</summary>
    public async Task<bool> UseAsync(WakfuConnection client, WorldElement element, int action)
    {
        if (client.Character is not { Place: var place } character || In(place) is not { } set || !set.Elements.Contains(element.Id) || devices.RowsOf(element) is not { Count: > 1 } rows)
            return false;
        int state = set.States[set.Elements.ToList().IndexOf(element.Id)], awake;
        lock (_gate)
            awake = RowOf(place).Awake.Count;
        if (action == rows[0].Id)
        {
            await client.SendAsync(new SceneMoment(set.Scene, set.Look, awake, state));
            return true;
        }

        // There is one way of paying for each dungeon, and it asks for a stasis too.
        if (rows.Skip(1).FirstOrDefault(way => devices.May(client, way)) is not { } pays || population.Monsters?.OfBoss(place) is not { Fighting: false })
        {
            log($"character {character.Id} may not wake stele {element.Id} in its dungeon as it is");
            return true;
        }

        lock (_gate)
        {
            Row row = RowOf(place);
            if (row.Paying || row.Done || row.Awake.Contains(element.Id))
                return true;
            row.Paying = true;
        }

        try
        {
            if (!await items.TakeAsync(client, pays.Item, Math.Max(1, pays.Quantity)))
                return true;
            lock (_gate)
            {
                RowOf(place).Awake.Add(element.Id);
                awake = RowOf(place).Awake.Count;
            }
        }
        finally
        {
            lock (_gate)
                RowOf(place).Paying = false;
        }

        log($"character {character.Id} wakes stele {element.Id} of world {place.World}: {awake} awake");
        await ShowAsync(place, element.Id);
        await client.SendAsync(new SceneMoment(set.Scene, set.Use, set.TellsState ? [awake, state] : [awake]));
        return true;
    }

    /// <summary>The fight with the boss has been lost: they have to be paid again.</summary>
    public Task LostAsync(MonsterGroup group) => group.Area is { Boss: not 0, Dungeon: > 0, Passing: false } ? SleepAsync(group.Middle, done: false) : Task.CompletedTask;

    /// <summary>The boss has been beaten for good.</summary>
    public Task BeatenAsync(MonsterGroup group) => group.Area is { Boss: not 0, Dungeon: > 0, Passing: false } ? SleepAsync(group.Middle, done: true) : Task.CompletedTask;

    public Task StasisChangedAsync(Place place) => SleepAsync(place, done: false);

    private async Task SleepAsync(Place place, bool done)
    {
        if (In(place) is not { } set)
            return;
        lock (_gate)
        {
            Row row = RowOf(place);
            if (row.Done || (!done && row.Awake.Count == 0))
                return;
            row.Awake.Clear();
            row.Done = done;
        }

        foreach (long element in set.Elements)
            await ShowAsync(place, element);
    }

    private async Task ShowAsync(Place place, long id)
    {
        if (scenery.Elements?.Of(place.World).GetValueOrDefault(id) is { } element && StateOf(place, element) is { } state)
            await scenery.ChangeAsync(place, element, state, appears: false);
    }

    /// <summary>A copy is gone.</summary>
    public void Forget(long world, long copy)
    {
        lock (_gate)
            _rows.Remove((world, copy));
    }
}
