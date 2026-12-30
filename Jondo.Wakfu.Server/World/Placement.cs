using System.Text.Json;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The cells each side starts from in a room of a dungeon, as pictures of the game show them: the client's files have
/// none, the server of the game tells them. Those of <c>content/wakfu/placements.json</c>; other rooms have none.
/// </summary>
/// <param name="Exact">Whether the cells are those of the picture; otherwise sides and shape are, and the whole may be a few cells off.</param>
public sealed record Placement(long World, int Room, bool Exact, IReadOnlyList<(int X, int Y)> Players, IReadOnlyList<(int X, int Y)> Monsters)
{
    /// <summary>Breed assigned to the first monster cell, when the room has a fixed start.</summary>
    public int FirstMonster { get; init; }

    /// <summary>The lowest Y of the ground, where the picture shows it to end before the room does.</summary>
    public int? FirstRow { get; init; }

    /// <summary>Where the ground of the fight is taken from: one of the cells, the nearest to the middle of them all.</summary>
    public Place Start { get; init; }

    /// <summary>The middle of the cells of both sides.</summary>
    public (int X, int Y) Middle => MiddleOf([.. Players, .. Monsters]);

    /// <summary>The middle of some cells: the one between the farthest each way, so that all of them are as near as they can be.</summary>
    public static (int X, int Y) MiddleOf(IReadOnlyList<(int X, int Y)> cells) =>
        ((cells.Min(cell => cell.X) + cells.Max(cell => cell.X)) / 2, (cells.Min(cell => cell.Y) + cells.Max(cell => cell.Y)) / 2);

    /// <summary>All of them, by world, in the order of the file: that in which the groups of a room are met.</summary>
    public static ILookup<long, Placement> Load(string? contentFolder)
    {
        List<Placement> all = [];
        if (contentFolder is not null && Path.Combine(contentFolder, "placements.json") is var file && File.Exists(file))
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (JsonElement each in document.RootElement.GetProperty("rooms").EnumerateArray())
                all.Add(new Placement(each.GetProperty("world").GetInt64(), each.GetProperty("room").GetInt32(), each.GetProperty("exact").GetBoolean(),
                    Cells(each, "players"), Cells(each, "monsters"))
                {
                    FirstMonster = each.TryGetProperty("firstMonster", out var breed) ? breed.GetInt32() : 0
                });
        }

        return all.ToLookup(placement => placement.World);

        static (int, int)[] Cells(JsonElement room, string name) => [.. room.GetProperty(name).EnumerateArray().Select(cell => (cell[0].GetInt32(), cell[1].GetInt32()))];
    }
}
