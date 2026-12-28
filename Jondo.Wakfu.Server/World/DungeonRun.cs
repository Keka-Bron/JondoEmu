using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>A player in a dungeon.</summary>
/// <param name="Level">How hard it plays it, of the levels of <see cref="Stasis"/>.</param>
/// <param name="Competitive">Whether it is of the dungeon's levels and plays for the better winnings.</param>
public sealed record DungeonRun(Dungeon Dungeon, int Level = Stasis.Normal, bool Competitive = false)
{
    /// <summary>Once a fight has been won it can only be made easier.</summary>
    public bool Begun { get; init; }

    /// <summary>The turns that all its fights so far have taken.</summary>
    public int Turns { get; init; }

    /// <summary>What the stele of the boss has been woken with; null while it sleeps.</summary>
    public AwakeStele? Stele { get; init; }

    /// <summary>The run of somebody that goes in, with what it asked for.</summary>
    public static DungeonRun? Into(Dungeon? dungeon, int playerLevel, int stasis, bool competitive) => dungeon is null ? null
        : new(dungeon, dungeon.HasStasis ? Stasis.Clamp(stasis) : Stasis.Normal, dungeon.HasStasis && competitive && playerLevel <= dungeon.HighestLevel);

    public long[] Team { get; init; } = [];
    public bool Unranked { get; init; }

    internal DungeonRun Register(IEnumerable<long> members)
    {
        long[] team = [.. members.Distinct().Order()];
        return Team.Length == 0 ? this with { Team = team }
            : Team.SequenceEqual(team) ? this : this with { Unranked = true };
    }

    internal static bool MayChange(IEnumerable<DungeonRun> runs, int level) =>
        level is >= Stasis.Easy and <= Stasis.Highest &&
        runs.All(run => run.Dungeon.HasStasis && (!run.Begun || level <= run.Level));

    public DungeonRun Changed(int stasis) =>
        !Dungeon.HasStasis || (Begun && stasis > Level) ? this : this with { Level = Stasis.Clamp(stasis) };

    public PlaceDifficulty Sheet => new(MaxLevel: Competitive ? Dungeon.HighestLevel : 0, Level: Level)
    {
        Available = Dungeon.HasStasis, CanBeRaised = !Begun,
    };
}
