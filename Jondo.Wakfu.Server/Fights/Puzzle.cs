using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>How a fight of a story is.</summary>
/// <param name="Health">What the first of them lasts; 0 is what its kind does.</param>
/// <param name="Rounds">After how many rounds it is won by whoever is still there; 0 is never.</param>
/// <param name="Damage">How much damage wins it; 0 is any that leaves nobody.</param>
public readonly record struct Ordeal(int Health, int Rounds, long Damage)
{
    /// <summary>The states of the client the monsters and the players come in, each with its level: they say what has to be done to win.</summary>
    public IReadOnlyList<IReadOnlyList<int>>? States { get; init; }
    public IReadOnlyList<IReadOnlyList<int>>? OwnStates { get; init; }

    /// <summary>The spells of the client that each of the player's side is lent for it.</summary>
    public IReadOnlyList<int>? Lends { get; init; }

    /// <summary>What the first of them says of how it is won, of the client's own texts of fights (content.47); 0 is nothing. Only a lesson has it.</summary>
    public int Says { get; init; }

    /// <summary>The monster kind fighting alongside the player, if any.</summary>
    public int Ally { get; init; }

    /// <summary>
    /// Whether it is a lesson, which says how it has to be won: whoever takes it does so alone, for the client's states give the
    /// spells and the points of the lesson to that one only. The heroes that are with it learn what it learns all the same.
    /// </summary>
    internal bool IsLesson => Says != 0 || OwnStates is { Count: > 0 };

    /// <summary>The cells where it begins, the player's first and then those of the others; what some of them ask for cannot be done from anywhere.</summary>
    public IReadOnlyList<IReadOnlyList<int>>? Starts { get; init; }

    /// <summary>The x and y of the middle of its ground and how far that goes each way; without it, as far as any other fight.</summary>
    public IReadOnlyList<int>? Ground { get; init; }
}

/// <summary>A game which the client plays as a fight: pushing crates onto some cells, or fetching things and coming back with them.</summary>
/// <param name="Start">Where the player begins: x, y and altitude. The ground is that of the same altitude around.</param>
public sealed record Puzzle(IReadOnlyList<int> Start)
{
    /// <summary>The kind of the crates, or of whatever is in the way, and where they are at first.</summary>
    public int Crate { get; init; }
    public IReadOnlyList<IReadOnlyList<int>> Crates { get; init; } = [];

    /// <summary>The cells that all have to end with a crate on.</summary>
    public IReadOnlyList<IReadOnlyList<int>> Targets { get; init; } = [];

    /// <summary>The cells where there is something to pick up with the spell of the game, before coming back to where it began.</summary>
    public IReadOnlyList<IReadOnlyList<int>> Fetch { get; init; } = [];

    /// <summary>The states of the client the player is in, with their levels: what gives it the spells of the game instead of its own, or its air.</summary>
    public IReadOnlyList<IReadOnlyList<int>> States { get; init; } = [];

    /// <summary>The same for whoever is in the way. When there is nowhere to push it and nothing to fetch, the game is to get rid of it.</summary>
    public IReadOnlyList<IReadOnlyList<int>> CrateStates { get; init; } = [];

    /// <summary>Whether it runs away from the player, after doing whatever it can to it.</summary>
    public bool Flees { get; init; }

    /// <summary>The normal (1) or arcade (2) kitchen, otherwise zero.</summary>
    public int Kitchen { get; init; }

    /// <summary>The opponent at the Bworkball field, from beginner to expert.</summary>
    public int Bworkball { get; init; }

    internal bool IsCitron => Crate == 2534 && Crates.Count > 0;

    // Reply 4180 requires an even disguise level, 4181 requires level four.
    internal int CastucLevel => Crate == 3017 && Crates.Count == 3 ? 8 : Crate switch { 3017 => 1, 3019 => 2, 3020 => 4, _ => 0 };
    internal int PieceKind(int index) => CastucLevel == 8 ? index switch { 1 => 3019, 2 => 3020, _ => Crate } : Crate;
    internal bool IsCastuc => CastucLevel != 0;

    internal bool IsDance => Crate == 2502 && Crates.Count == 1;

    internal bool IsCatching => Targets.Count + Fetch.Count == 0;

    /// <summary>What marks the cells, among the areas of the client; 0 is nothing.</summary>
    public int Mark { get; init; }

    /// <summary>The middle of all there is in it.</summary>
    internal (int X, int Y) Centre
    {
        get
        {
            if (Bworkball != 0)
                return (0, 0);
            if (Kitchen != 0)
                return (0, -6);
            List<IReadOnlyList<int>> all = [Start, .. Crates, .. Targets, .. Fetch];
            return ((all.Min(cell => cell[0]) + all.Max(cell => cell[0])) / 2, (all.Min(cell => cell[1]) + all.Max(cell => cell[1])) / 2);
        }
    }

    /// <summary>The client asks for a row of its own that leaves something; this one says nothing of it.</summary>
    internal static readonly SpellEffect Marking = new(183429, EffectAction.LeaveThing, 0);

    internal static Cell At(IReadOnlyList<int> cell) => new(cell[0], cell[1], (short)cell[2]);
}
