using System.Text.Json;

namespace Jondo.Wakfu.Server.World;

/// <summary>What players have told of a room of a dungeon, in <c>content/wakfu/rooms.json</c>: it goes before all that is drawn and all that the other files say of it.</summary>
/// <param name="Monsters">Who waits there, as many times as there are of each; empty when it is not told.</param>
/// <param name="Cells">The ground with the cells of each side; null when it is not told.</param>
internal sealed record ToldRoom(IReadOnlyList<int> Monsters, Placement? Cells)
{
    /// <summary>What lies on its ground from the first turn on: the client's area, and where.</summary>
    public IReadOnlyList<(int Area, int X, int Y)> Laid { get; init; } = [];

    /// <summary>The states that are the rules of the fight with its boss, each at one of its two levels by lot.</summary>
    public IReadOnlyList<int> Drawn { get; init; } = [];

    /// <summary>All of them, by the world of their dungeon and their place in it: 1 is the first group one gets to, and that of the boss is the last.</summary>
    public static IReadOnlyDictionary<(long World, int Room), ToldRoom> Load(string? contentFolder)
    {
        Dictionary<(long, int), ToldRoom> all = [];
        if (contentFolder is null || Path.Combine(contentFolder, "rooms.json") is var file && !File.Exists(file))
            return all;
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        foreach (JsonElement each in document.RootElement.GetProperty("rooms").EnumerateArray())
        {
            long world = each.GetProperty("world").GetInt64();
            int room = each.GetProperty("room").GetInt32();
            all.Add((world, room), new ToldRoom(
                each.TryGetProperty("monsters", out JsonElement who) ? [.. who.EnumerateArray().SelectMany(one => Enumerable.Repeat(one[0].GetInt32(), one[1].GetInt32()))] : [],
                each.TryGetProperty("ground", out _) ? Placement.Drawn(each, world, room) : null)
            {
                Laid = each.TryGetProperty("laid", out JsonElement laid) ? Placement.Three(laid) : [],
                Drawn = each.TryGetProperty("drawn", out JsonElement drawn) ? [.. drawn.EnumerateArray().Select(state => state.GetInt32())] : [],
            });
        }

        return all;
    }
}
