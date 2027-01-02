using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Server.World;

/// <summary>A door inside a dungeon that only opens for a thing it keeps, such as that of the Mineral Tower.</summary>
/// <param name="Locks">What is used to open it, any of them: what it asks for is in the client's table of what it does.</param>
/// <param name="Doors">What keeps the way shut: the locks too, when they stand in it.</param>
/// <param name="Opened">The moment of the scene for when it opens.</param>
public sealed record KeyedDoor(long World, IReadOnlyList<long> Locks, IReadOnlyList<long> Doors, int Scene, int Opened)
{
    /// <summary>The moment for who comes while it is shut, where the scene draws it so; and the one for who comes when it is open, where it is the map that has it shut.</summary>
    public int Shown { get; init; }

    public int Entered { get; init; }

    /// <summary>The state in which the client draws the locks once it is open; null where there is nothing to be seen in them.</summary>
    public short? After { get; init; }

    /// <summary>What those moments are told: "boss", "lock", or a number.</summary>
    public IReadOnlyList<string> ShownTells { get; init; } = [];

    public IReadOnlyList<string> OpenedTells { get; init; } = [];

    private sealed record Told(IReadOnlyList<KeyedDoor>? Keyed);

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static IReadOnlyDictionary<long, KeyedDoor> Load(string? contentFolder) =>
        contentFolder is not null && Path.Combine(contentFolder, "dungeons.json") is var file && File.Exists(file)
            ? (JsonSerializer.Deserialize<Told>(File.ReadAllText(file), Format)?.Keyed ?? []).ToDictionary(each => each.World) : new Dictionary<long, KeyedDoor>();
}

/// <summary>
/// The doors that ask for a thing. Each copy of a dungeon has its own, and it stays open there until that copy is gone: whoever goes out and in again pays once more, as the
/// client's own help says ("If you come back out, your Incantation will be lost").
/// </summary>
public sealed class KeyedDoors(Scenery scenery, Population population, ItemHandler items, DeviceHandler devices, DungeonDoors dungeons, Action<string> log)
{
    private readonly Lock _gate = new();
    private readonly HashSet<(long World, long Copy)> _open = [];
    private IReadOnlyDictionary<long, KeyedDoor> _doors = new Dictionary<long, KeyedDoor>();

    public void UseClient(string? content) => _doors = KeyedDoor.Load(content);

    private KeyedDoor? In(Place place) => place.Copy == 0 ? null : _doors.GetValueOrDefault(place.World);

    private bool IsOpen(Place place)
    {
        lock (_gate)
            return _open.Contains((place.World, place.Copy));
    }

    /// <summary>Whether one of them keeps a gate of a dungeon shut; null for the gates that are of none.</summary>
    public bool? Keeps(Place place, DungeonGate gate) => In(place) is { } door && gate.Elements.Any(each => door.Doors.Contains(each.Id)) ? !IsOpen(place) : null;

    private SceneMoment Moment(KeyedDoor door, int moment, IReadOnlyList<string> tells, Place place, long used) => new(door.Scene, moment, [.. tells.Select(each => each switch
    {
        "boss" => population.Monsters?.OfBoss(place)?.Monsters.FirstOrDefault(one => one.Kind.Id == population.Monsters.OfBoss(place)!.Area.Boss)?.Id ?? 0,
        "lock" => used,
        _ => long.Parse(each, System.Globalization.CultureInfo.InvariantCulture),
    })]);

    /// <summary>What to tell somebody whom one of them keeps from going on or from fighting; null where there is none, or it is open.</summary>
    public string? Asks(WakfuConnection client) => client.Character is { Place: var place } && In(place) is { } door && !IsOpen(place)
        && scenery.Elements?.Of(place.World).GetValueOrDefault(door.Locks[0]) is { } element && devices.RowsOf(element) is [var opens, ..]
        && items.Names?.Of(opens.Item, client.Language) is { Length: > 0 } name ? Texts.DoorAsks(client.Language, name) : null;

    /// <summary>How what opens it is in the copy of somebody; null for all the rest.</summary>
    public ElementState? StateOf(Place place, WorldElement element)
    {
        if (In(place) is not { } door || !door.Locks.Contains(element.Id))
            return null;
        ElementState made = Scenery.AsMade(element);
        if (!IsOpen(place))
            return made with { Visible = true, Usable = true };
        bool inTheWay = door.Doors.Contains(element.Id);
        return made with { State = door.After ?? made.State, Visible = !inTheWay || door.After is not null, Usable = false, Blocks = !inTheWay && made.Blocks };
    }

    /// <summary>Somebody has come into the world: its door is shown to it as it is.</summary>
    public Task ArriveAsync(WakfuConnection client) => client.Character is not { Place: var place } || In(place) is not { } door ? Task.CompletedTask
        : IsOpen(place) ? door.Entered == 0 ? Task.CompletedTask : client.SendAsync(Moment(door, door.Entered, [], place, 0))
        : door.Shown == 0 ? Task.CompletedTask : client.SendAsync(Moment(door, door.Shown, door.ShownTells, place, 0));

    /// <summary>Somebody uses one; false for all the rest.</summary>
    public async Task<bool> UseAsync(WakfuConnection client, WorldElement element, int action)
    {
        if (client.Character is not { Place: var place } character || In(place) is not { } door || !door.Locks.Contains(element.Id) || devices.RowsOf(element) is not [var opens, ..] || action != opens.Id)
            return false;
        if (IsOpen(place))
            return true;
        if (!devices.May(client, opens) || !await items.TakeAsync(client, opens.Item, Math.Max(1, opens.Quantity)))
        {
            log($"character {character.Id} may not open door {element.Id} of world {place.World}, or has no item {opens.Item}");
            return true;
        }

        await dungeons.ChangeAsync(place, () =>
        {
            lock (_gate)
                _open.Add((place.World, place.Copy));
        });
        foreach (WorldElement other in door.Locks.Select(each => scenery.Elements?.Of(place.World).GetValueOrDefault(each)).OfType<WorldElement>())
            await scenery.ChangeAsync(place, other, StateOf(place, other)!, appears: false);
        foreach (WakfuConnection here in population.Everybody().Where(each => each.Character?.Place.IsWith(place) == true).ToList())
            await here.SendAsync(Moment(door, door.Opened, door.OpenedTells, place, element.Id));
        log($"character {character.Id} opens door {element.Id} of world {place.World} for item {opens.Item}");
        return true;
    }

    /// <summary>A copy is gone.</summary>
    public void Forget(long world, long copy)
    {
        lock (_gate)
            _open.Remove((world, copy));
    }
}
