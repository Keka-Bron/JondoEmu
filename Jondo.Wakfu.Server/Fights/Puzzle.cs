using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>How a fight of a story is.</summary>
/// <param name="Health">What the first of them lasts; 0 is what its kind does.</param>
/// <param name="Rounds">After how many rounds it is won by whoever is still there; 0 is never.</param>
/// <param name="Damage">How much damage wins it; 0 is any that leaves nobody.</param>
public readonly record struct Ordeal(int Health, int Rounds, long Damage);

/// <summary>A game of pushing crates onto some cells, which the client plays as a fight.</summary>
/// <param name="Crate">The kind of the crates.</param>
/// <param name="Crates">Where they are at first: x, y and altitude. The ground is that of the same altitude around.</param>
/// <param name="Targets">The cells that all have to end with a crate on.</param>
/// <param name="Start">Where the player begins.</param>
/// <param name="State">The state of the client that gives the player the spells of the game instead of its own.</param>
public sealed record Puzzle(int Crate, IReadOnlyList<IReadOnlyList<int>> Crates, IReadOnlyList<IReadOnlyList<int>> Targets, IReadOnlyList<int> Start, int State)
{
    /// <summary>What marks the cells, among the areas of the client; 0 is nothing.</summary>
    public int Mark { get; init; }

    /// <summary>The client asks for a row of its own that leaves something; this one says nothing of it.</summary>
    internal static readonly SpellEffect Marking = new(183429, EffectAction.LeaveThing, 0);

    internal static Cell At(IReadOnlyList<int> cell) => new(cell[0], cell[1], (short)cell[2]);
}
