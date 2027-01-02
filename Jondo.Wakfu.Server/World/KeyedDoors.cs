using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Server.World;

/// <summary>A door inside a dungeon that only opens for a thing it keeps, such as that of the Mineral Tower.</summary>
/// <param name="Element">What is used to open it: what it asks for is in the client's table of what it does.</param>
/// <param name="Doors">What goes away with it.</param>
/// <param name="Shown">The moment of the scene that shows it shut, and the one that takes that away.</param>
public sealed record KeyedDoor(long World, long Element, IReadOnlyList<long> Doors, int Scene, int Shown, int Opened)
{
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

    /// <summary>How what opens it is in the copy of somebody; null for all the rest.</summary>
    public ElementState? StateOf(Place place, WorldElement element) => In(place) is not { } door || door.Element != element.Id ? null
        : IsOpen(place) ? Scenery.AsMade(element) with { Visible = false, Usable = false, Blocks = false } : Scenery.AsMade(element) with { Visible = true, Usable = true, Blocks = true };

    /// <summary>Somebody has come into the world: if its door is shut, it is shown so.</summary>
    public Task ArriveAsync(WakfuConnection client) => client.Character is { Place: var place } && In(place) is { } door && !IsOpen(place)
        ? client.SendAsync(new SceneMoment(door.Scene, door.Shown)) : Task.CompletedTask;

    /// <summary>Somebody uses one; false for all the rest.</summary>
    public async Task<bool> UseAsync(WakfuConnection client, WorldElement element, int action)
    {
        if (client.Character is not { Place: var place } character || In(place) is not { } door || door.Element != element.Id || devices.RowsOf(element) is not [var opens, ..] || action != opens.Id)
            return false;
        if (IsOpen(place) || !devices.May(client, opens) || !await items.TakeAsync(client, opens.Item, Math.Max(1, opens.Quantity)))
            return true;
        await dungeons.ChangeAsync(place, () =>
        {
            lock (_gate)
                _open.Add((place.World, place.Copy));
        });
        await scenery.ChangeAsync(place, element, StateOf(place, element)!, appears: false);
        foreach (WakfuConnection here in population.Everybody().Where(each => each.Character?.Place.IsWith(place) == true).ToList())
            await here.SendAsync(new SceneMoment(door.Scene, door.Opened));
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
