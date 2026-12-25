using System.Text.Json;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// A stretch of a world where some monsters live. The client does not say where they are, so these are ours: they
/// ship with the server in <c>Content/monsters.json</c>.
/// </summary>
/// <param name="Monsters">The kinds that may come, all of them equally often.</param>
/// <param name="Groups">How many groups there are at a time.</param>
public sealed record MonsterArea(long World, int X, int Y, int Radius, int Groups, IReadOnlyList<int> Monsters)
{
    /// <summary>What it is, for whoever reads the file.</summary>
    public string Name { get; init; } = "";
    public int Smallest { get; init; } = 1;
    public int Biggest { get; init; } = 3;

    /// <summary>The highest level that comes, whatever the kind may reach; zero is no limit.</summary>
    public int MaxLevel { get; init; }

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    };

    public static string DefaultFile => Path.Combine(AppContext.BaseDirectory, "wakfu", "monsters.json");

    public static IReadOnlyList<MonsterArea> Load(string file) =>
        File.Exists(file) ? JsonSerializer.Deserialize<List<MonsterArea>>(File.ReadAllText(file), Format) ?? [] : [];
}
