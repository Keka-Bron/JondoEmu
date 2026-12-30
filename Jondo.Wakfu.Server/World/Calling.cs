using System.Text.Json;

namespace Jondo.Wakfu.Server.World;

/// <summary>What the players have to keep up at the end of each of their turns in some rooms, and the chest that opens for it in each.</summary>
/// <param name="Stat">Which of the two the client asks for: wakfu points, or hundredths of the health.</param>
/// <param name="Begins">The moment of the scene with which the client shows it, room by room; so with those that tell it is won.</param>
/// <param name="Opened">The moment a chest is seen to open with.</param>
public sealed record CallingOrdeal(string Stat, int Least, IReadOnlyList<int> Rooms, IReadOnlyList<int> Begins, int Lost, int Won,
    IReadOnlyList<long> Chests, IReadOnlyList<int> Gives, IReadOnlyList<int> Opened)
{
    public const string Wakfu = "wakfu", Health = "health";

    /// <summary>The state a chest is seen in when it is shut, and once somebody has opened it.</summary>
    public short Shut { get; init; } = 1;
    public short Empty { get; init; } = 1;
}

/// <summary>An urn where one votes for who comes or for a treasure.</summary>
/// <param name="ForCall">The way of using it that votes for the archmonster, by the client's number.</param>
/// <param name="Paper">What each vote costs, and what whoever has voted for the archmonster has instead.</param>
/// <param name="NoPaper">The moments that say that one has no paper.</param>
/// <param name="Decided">Those that tell who has won, first the archmonster.</param>
public sealed record CallingUrn(long Element, int ForCall, int ForTreasure, int Votes, int Paper, int Voted, IReadOnlyList<int> NoPaper, IReadOnlyList<int> Decided, IReadOnlyList<long> Treasure);

/// <summary>Levers that have to be pulled in their order, and the shoal that is behind them.</summary>
/// <param name="Room">The room that has to be done before.</param>
public sealed record CallingLevers(IReadOnlyList<long> Elements, int Room, int Moment, int After, int Resource, int Step, IReadOnlyList<int> Shoal);

/// <summary>A seed that only grows in one place.</summary>
public sealed record CallingSeed(int Item, IReadOnlyList<IReadOnlyList<int>> Cells);

/// <summary>Something that wants to be given what the chests have.</summary>
/// <param name="Room">The room that has to be done before.</param>
public sealed record CallingOffering(long Element, int Room);

/// <summary>An archmonster that is only in a dungeon when the players call it, and how they do it.</summary>
/// <param name="With">Who comes with it.</param>
/// <param name="At">Where it comes.</param>
public sealed record Calling(long World, int Scene, int Leader, IReadOnlyList<int> With, IReadOnlyList<int> At)
{
    /// <summary>The moment of the scene in which it comes; 0 when it has none.</summary>
    public int Comes { get; init; }

    /// <summary>What opens when it can be got to, and once it has been beaten.</summary>
    public IReadOnlyList<long> Opens { get; init; } = [];
    public IReadOnlyList<long> Behind { get; init; } = [];

    /// <summary>What the players get for it in the dungeon, which stays there.</summary>
    public IReadOnlyList<int> Things { get; init; } = [];

    public CallingOrdeal? Ordeal { get; init; }
    public CallingUrn? Urn { get; init; }
    public CallingLevers? Levers { get; init; }
    public CallingSeed? Seed { get; init; }
    public CallingOffering? Offering { get; init; }

    private sealed record Told(IReadOnlyList<Calling> Callings);

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static IReadOnlyDictionary<long, Calling> Load(string? contentFolder) =>
        contentFolder is not null && Path.Combine(contentFolder, "callings.json") is var file && File.Exists(file)
            ? JsonSerializer.Deserialize<Told>(File.ReadAllText(file), Format)!.Callings.ToDictionary(each => each.World) : new Dictionary<long, Calling>();
}
