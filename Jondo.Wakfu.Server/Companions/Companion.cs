using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Companions;

/// <summary>One of those an account can take to its fights.</summary>
/// <param name="Kind">Its row in the table of monsters.</param>
public sealed record Companion(long Uid, long Account, int Kind, long Experience, string Name)
{
    /// <summary>What it is in a party, where the client wants its number below zero, and whose its items are.</summary>
    public long MemberId => -Uid;

    /// <summary>
    /// What it is in a fight: another one, for the client looks for the members of a party among the actors and takes
    /// all it finds for players.
    /// </summary>
    public long FighterId => -Uid - Apart;

    private const long Apart = 1_000_000_000_000;

    /// <summary>It is never of a higher level than who brings it.</summary>
    public int LevelWith(long experience) => Math.Min(Data.Experience.LevelAt(Experience), Data.Experience.LevelAt(experience));
}
