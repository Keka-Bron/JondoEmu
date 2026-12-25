using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.07 dungeons (content/dofus2/dungeons.json): the guardian takes the keys and lets you into the first room; each
/// room keeps its own group; winning a room's fight takes you to the next room, and the last one out of the dungeon.
/// The 2.07 rooms have no doors or borders between them, so the end of the fight is the way on. A dungeon with several
/// boss rooms has a hall after its last common room, where an NPC takes the character to the one it chooses.
/// </summary>
internal static class Dofus2Dungeons
{
    private const string Tag = "dungeons";

    /// <summary>How long the character stays in the won room before it is moved on (the fight's end screen).</summary>
    private static readonly TimeSpan MoveOnDelay = TimeSpan.FromSeconds(2);

    /// <summary>A room and its group; Exit is a way out of its own, and Whole a group that is met entire by however few.</summary>
    internal sealed record Room(long Map, int Cell, List<(Dofus2MonsterKind Kind, int Grade)> Monsters, long Exit = 0, bool Whole = false);

    internal sealed record Dungeon(int Id, string Name, long Entrance, long Exit, List<int> Keys, List<Room> Rooms,
        long Hall, List<Room> Branches);

    private static Dictionary<int, Dungeon> _byId = [];
    /// <summary>Every room by its map; the index is its place in the run, or -1 for a boss room chosen in the hall.</summary>
    private static Dictionary<long, (Dungeon Dungeon, Room Room, int Index)> _byRoom = [];

    public static IReadOnlyCollection<Dungeon> All => _byId.Values;

    public static void Open()
    {
        var byId = new Dictionary<int, Dungeon>();
        var quiet = new List<long>();
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/dungeons.json"))).RootElement;
            foreach (var d in root.GetProperty("dungeons").EnumerateArray())
            {
                if (d.TryGetProperty("quiet", out var still)) quiet.AddRange(still.EnumerateArray().Select(m => m.GetInt64()));
                var rooms = Rooms(d, "rooms");
                if (rooms.Count == 0) continue;
                int id = d.GetProperty("id").GetInt32();
                byId[id] = new Dungeon(id, d.GetProperty("name").GetString() ?? "", d.GetProperty("entrance").GetInt64(),
                    d.GetProperty("exit").GetInt64(), d.GetProperty("keys").EnumerateArray().Select(k => k.GetInt32()).ToList(), rooms,
                    d.TryGetProperty("then", out var hall) && Dofus2Maps.Exists(hall.GetInt64()) ? hall.GetInt64() : 0, Rooms(d, "branches"));
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the dungeons could not be read: {ex.Message}");
        }
        _byId = byId;
        var byRoom = new Dictionary<long, (Dungeon, Room, int)>();
        foreach (var dungeon in byId.Values)
        {
            for (int i = 0; i < dungeon.Rooms.Count; i++) byRoom.TryAdd(dungeon.Rooms[i].Map, (dungeon, dungeon.Rooms[i], i));
            foreach (var branch in dungeon.Branches) byRoom.TryAdd(branch.Map, (dungeon, branch, -1));
        }
        _byRoom = byRoom;
        Dofus2Monsters.KeepQuiet(byRoom.Keys.Concat(byId.Values.Select(d => d.Hall).Where(h => h > 0)).Concat(quiet)
            .Concat(byRoom.Values.Select(r => r.Item2.Exit).Where(e => e > 0)));
        Dofus2Log.Info(Tag, $"{byId.Count} dungeons, {byRoom.Count} rooms");
    }

    private static List<Room> Rooms(JsonElement dungeon, string name) =>
        !dungeon.TryGetProperty(name, out var list) ? [] : list.EnumerateArray().Select(r => new Room(
            r.GetProperty("map").GetInt64(),
            r.TryGetProperty("cell", out var cell) ? cell.GetInt32() : -1,
            r.GetProperty("monsters").EnumerateArray()
                .Select(m => (Kind: Dofus2Monsters.Kind(m[0].GetInt32()), Grade: m[1].GetInt32()))
                .Where(m => m.Kind is { Look.BonesId: > 0 })
                .Select(m => (m.Kind!, m.Grade)).ToList(),
            r.TryGetProperty("exit", out var exit) ? exit.GetInt64() : 0,
            r.TryGetProperty("whole", out var whole) && whole.GetBoolean()))
            .Where(r => Dofus2Maps.Exists(r.Map)).ToList();

    public static Dungeon? Get(int id) => _byId.GetValueOrDefault(id);

    public static bool IsRoom(long mapId) => _byRoom.ContainsKey(mapId);

    /// <summary>The dungeon a room is of and its place in the run (-1 for one chosen in the hall), or null when the map is no room.</summary>
    public static (Dungeon Dungeon, int Index)? At(long mapId) => _byRoom.TryGetValue(mapId, out var at) ? (at.Dungeon, at.Index) : null;

    /// <summary>The room's own group, or null when the map is no dungeon room.</summary>
    public static Room? RoomOf(long mapId) => _byRoom.TryGetValue(mapId, out var at) ? at.Room : null;

    /// <summary>A party of up to four meets four of the room's eight monsters; each further member brings one more.</summary>
    public static int GroupSize(int players, int members) => Math.Min(Math.Clamp(players, 4, 8), members);

    /// <summary>The same for the group of one room, which may be one that always comes whole.</summary>
    public static int GroupSize(long roomMap, int players, int members) =>
        RoomOf(roomMap) is { Whole: true } ? members : GroupSize(players, members);

    public static bool HasKeys(Dofus2Player player, int dungeonId) =>
        Get(dungeonId) is { } dungeon && dungeon.Keys.All(key => player.Inventory.Any(i => i.Gid == key && i.Position == Dofus2Items.Bag));

    /// <summary>The guardian's reply: the keys go, and the character stands in the first room.</summary>
    public static async Task EnterAsync(Dofus2Player player, int dungeonId, bool called = false)
    {
        if (Get(dungeonId) is not { } dungeon || !HasKeys(player, dungeonId)) return;
        foreach (int key in dungeon.Keys)
        {
            var item = player.Inventory.First(i => i.Gid == key && i.Position == Dofus2Items.Bag);
            await Dofus2Inventory.DestroyAsync(player, item.Uid, 1);
        }
        Dofus2Log.Info(Tag, $"character {player.Character.Id} enters {dungeon.Name} ({dungeon.Id})");
        await Dofus2World.TeleportAsync(player, dungeon.Rooms[0].Map, ArrivalCell(dungeon.Rooms[0]));
        if (!called) await Dofus2Parties.OfferDungeonAsync(player, dungeonId);
    }

    /// <summary>One of the boss rooms, chosen from the hall of the dungeon it belongs to.</summary>
    public static async Task BranchAsync(Dofus2Player player, long roomMap)
    {
        if (!_byRoom.TryGetValue(roomMap, out var at) || at.Index >= 0 || player.MapId != at.Dungeon.Hall) return;
        await Dofus2World.TeleportAsync(player, roomMap, ArrivalCell(at.Room));
    }

    /// <summary>Out of the dungeon from its hall, without a last fight.</summary>
    public static async Task LeaveAsync(Dofus2Player player, int dungeonId)
    {
        if (Get(dungeonId) is not { Hall: > 0 } dungeon || player.MapId != dungeon.Hall) return;
        await ExitAsync(player, dungeon);
    }

    private static Task ExitAsync(Dofus2Player player, Dungeon dungeon, long own = 0)
    {
        Dofus2DungeonBonus.Over(player.Character.Id);
        long exit = Dofus2Maps.Exists(own) ? own : Dofus2Maps.Exists(dungeon.Exit) ? dungeon.Exit : dungeon.Entrance;
        return Dofus2World.TeleportAsync(player, exit, Dofus2Maps.NearestWalkable(exit, 300));
    }

    /// <summary>After a won room's fight, once the end screen had its moment: the next room, the hall, or out.</summary>
    public static void MoveOnLater(Dofus2Player player, long roomMap) => _ = Task.Run(async () =>
    {
        await Task.Delay(MoveOnDelay);
        try
        {
            if (player.Fight is not null || player.MapId != roomMap || !_byRoom.TryGetValue(roomMap, out var at)) return;
            if (at.Index >= 0 && at.Index + 1 < at.Dungeon.Rooms.Count)
            {
                var next = at.Dungeon.Rooms[at.Index + 1];
                await Dofus2World.TeleportAsync(player, next.Map, ArrivalCell(next));
            }
            else if (at.Index >= 0 && at.Dungeon.Hall > 0)
            {
                // Without branches behind it, the hall is only the way out.
                if (at.Dungeon.Branches.Count == 0) Dofus2DungeonBonus.Over(player.Character.Id);
                await Dofus2World.TeleportAsync(player, at.Dungeon.Hall, Dofus2Maps.NearestWalkable(at.Dungeon.Hall, 300));
            }
            else
            {
                Dofus2Log.Info(Tag, $"character {player.Character.Id} finishes {at.Dungeon.Name} ({at.Dungeon.Id})");
                await ExitAsync(player, at.Dungeon, at.Room.Exit);
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"moving character {player.Character.Id} on from {roomMap}: {ex.Message}");
        }
    });

    /// <summary>Where one comes into a room: a walkable cell well away from the room's group, that the group can be walked to from.</summary>
    internal static int ArrivalCell(Room room)
    {
        var cells = Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkable(room.Map, c) && !Dofus2Maps.IsMapChange(room.Map, c)).ToList();
        if (cells.Count == 0) return Dofus2Maps.NearestWalkable(room.Map, 300);
        int group = room.Cell >= 0 ? room.Cell : 300;
        // Some rooms are split in parts that do not touch.
        var near = Dofus2Maps.Reachable(room.Map, group);
        if (cells.Any(near.Contains)) cells.RemoveAll(c => !near.Contains(c));
        // Far from the group but not on the very edge: the cell at about seven steps that is nearest the middle.
        return cells.OrderBy(c => Math.Abs(Dofus2Maps.Distance(c, group) - 7)).ThenBy(c => Dofus2Maps.Distance(c, 300)).First();
    }
}
