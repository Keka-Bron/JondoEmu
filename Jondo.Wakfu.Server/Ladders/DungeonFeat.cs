namespace Jondo.Wakfu.Server.Ladders;

/// <summary>Somebody who has done a dungeon with others, as it was then.</summary>
public sealed record FeatMember(long Character, long Account, long Guild, int Breed, int Sex, string Name);

/// <summary>A dungeon done in competition: how hard, how fast and by whom.</summary>
/// <param name="Turns">Those of all its fights, and those of the one with its boss.</param>
public sealed record DungeonFeat(long Id, int Dungeon, int Stasis, DateTimeOffset At, int Turns, int BossTurns, IReadOnlyList<FeatMember> Members)
{
    public long Score { get; init; }
}

/// <summary>Where the best runs of the dungeons are kept.</summary>
public interface IWakfuFeats
{
    /// <summary>Those of a dungeon in some time, the best first: the harder and then the faster.</summary>
    IReadOnlyList<DungeonFeat> Of(int dungeon, DateTimeOffset from, DateTimeOffset until);

    DungeonFeat Add(DungeonFeat feat);

    /// <summary>The dungeons and months, by their first day, that a character has done before some moment and not been given its shards of.</summary>
    IReadOnlyList<(int Dungeon, DateOnly Month)> Unpaid(long character, DateTimeOffset before);

    /// <summary>All that the characters of an account have done in some time, in its order.</summary>
    IReadOnlyList<DungeonFeat> OfAccount(long account, DateTimeOffset from, DateTimeOffset until);

    /// <summary>Those that its chests have not been counted for yet.</summary>
    IReadOnlyList<DungeonFeat> Uncounted(long account);

    /// <summary>The hardest a character has ever done each dungeon at.</summary>
    IReadOnlyDictionary<int, int> RecordsOf(long character);

    /// <summary>The dungeons a character has done since some moment.</summary>
    IReadOnlyCollection<int> DoneBy(long character, DateTimeOffset from);
}
