using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.07 dungeons (content/dofus2/dungeons.json): the guardian takes the keys and lets you into the first room; each
/// room keeps its own group; winning a room's fight takes you to the next room, and the last one out of the dungeon.
/// The 2.07 rooms have no doors or borders between them, so the end of the fight is the way on.
/// </summary>
internal static class Dofus2Dungeons
{
    private const string Tag = "dungeons";

    /// <summary>How long the character stays in the won room before it is moved on (the fight's end screen).</summary>
    private static readonly TimeSpan MoveOnDelay = TimeSpan.FromSeconds(2);

    internal sealed record Room(long Map, int Cell, List<(Dofus2MonsterKind Kind, int Grade)> Monsters);

    internal sealed record Dungeon(int Id, string Name, long Entrance, long Exit, List<int> Keys, List<Room> Rooms);

    private static Dictionary<int, Dungeon> _byId = [];
    private static Dictionary<long, (Dungeon Dungeon, int Index)> _byRoom = [];

    public static IReadOnlyCollection<Dungeon> All => _byId.Values;

    public static void Open()
    {
        var byId = new Dictionary<int, Dungeon>();
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/dungeons.json"))).RootElement;
            foreach (var d in root.GetProperty("dungeons").EnumerateArray())
            {
                var rooms = d.GetProperty("rooms").EnumerateArray().Select(r => new Room(
                    r.GetProperty("map").GetInt64(),
                    r.TryGetProperty("cell", out var cell) ? cell.GetInt32() : -1,
                    r.GetProperty("monsters").EnumerateArray()
                        .Select(m => (Kind: Dofus2Monsters.Kind(m[0].GetInt32()), Grade: m[1].GetInt32()))
                        .Where(m => m.Kind is { Look.BonesId: > 0 })
                        .Select(m => (m.Kind!, m.Grade)).ToList()))
                    .Where(r => Dofus2Maps.Exists(r.Map)).ToList();
                if (rooms.Count == 0) continue;
                int id = d.GetProperty("id").GetInt32();
                byId[id] = new Dungeon(id, d.GetProperty("name").GetString() ?? "", d.GetProperty("entrance").GetInt64(),
                    d.GetProperty("exit").GetInt64(), d.GetProperty("keys").EnumerateArray().Select(k => k.GetInt32()).ToList(), rooms);
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the dungeons could not be read: {ex.Message}");
        }
        _byId = byId;
        var byRoom = new Dictionary<long, (Dungeon, int)>();
        foreach (var dungeon in byId.Values)
            for (int i = 0; i < dungeon.Rooms.Count; i++) byRoom.TryAdd(dungeon.Rooms[i].Map, (dungeon, i));
        _byRoom = byRoom;
        Dofus2Monsters.KeepQuiet(byRoom.Keys);
        Dofus2Log.Info(Tag, $"{byId.Count} dungeons, {byRoom.Count} rooms");
    }

    public static Dungeon? Get(int id) => _byId.GetValueOrDefault(id);

    public static bool IsRoom(long mapId) => _byRoom.ContainsKey(mapId);

    /// <summary>The room's own group, or null when the map is no dungeon room.</summary>
    public static Room? RoomOf(long mapId) => _byRoom.TryGetValue(mapId, out var at) ? at.Dungeon.Rooms[at.Index] : null;

    public static bool HasKeys(Dofus2Player player, int dungeonId) =>
        Get(dungeonId) is { } dungeon && dungeon.Keys.All(key => player.Inventory.Any(i => i.Gid == key && i.Position == Dofus2Items.Bag));

    /// <summary>The guardian's reply: the keys go, and the character stands in the first room.</summary>
    public static async Task EnterAsync(Dofus2Player player, int dungeonId)
    {
        if (Get(dungeonId) is not { } dungeon || !HasKeys(player, dungeonId)) return;
        foreach (int key in dungeon.Keys)
        {
            var item = player.Inventory.First(i => i.Gid == key && i.Position == Dofus2Items.Bag);
            await Dofus2Inventory.DestroyAsync(player, item.Uid, 1);
        }
        Dofus2Log.Info(Tag, $"{player.Character.Name} enters {dungeon.Name} ({dungeon.Id})");
        await Dofus2World.TeleportAsync(player, dungeon.Rooms[0].Map, ArrivalCell(dungeon.Rooms[0]));
    }

    /// <summary>After a won room's fight, once the end screen had its moment: the next room, or out after the last.</summary>
    public static void MoveOnLater(Dofus2Player player, long roomMap) => _ = Task.Run(async () =>
    {
        await Task.Delay(MoveOnDelay);
        try
        {
            if (player.Fight is not null || player.MapId != roomMap || !_byRoom.TryGetValue(roomMap, out var at)) return;
            if (at.Index + 1 < at.Dungeon.Rooms.Count)
            {
                var next = at.Dungeon.Rooms[at.Index + 1];
                await Dofus2World.TeleportAsync(player, next.Map, ArrivalCell(next));
            }
            else
            {
                Dofus2Log.Info(Tag, $"{player.Character.Name} finishes {at.Dungeon.Name} ({at.Dungeon.Id})");
                long exit = Dofus2Maps.Exists(at.Dungeon.Exit) ? at.Dungeon.Exit : at.Dungeon.Entrance;
                await Dofus2World.TeleportAsync(player, exit, Dofus2Maps.NearestWalkable(exit, 300));
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"moving {player.Character.Name} on from {roomMap}: {ex.Message}");
        }
    });

    /// <summary>Where one comes into a room: a walkable cell well away from the room's group.</summary>
    private static int ArrivalCell(Room room)
    {
        var cells = Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkable(room.Map, c) && !Dofus2Maps.IsMapChange(room.Map, c)).ToList();
        if (cells.Count == 0) return Dofus2Maps.NearestWalkable(room.Map, 300);
        int group = room.Cell >= 0 ? room.Cell : 300;
        // Far from the group but not on the very edge: the cell at about seven steps that is nearest the middle.
        return cells.OrderBy(c => Math.Abs(Dofus2Maps.Distance(c, group) - 7)).ThenBy(c => Dofus2Maps.Distance(c, 300)).First();
    }
}
