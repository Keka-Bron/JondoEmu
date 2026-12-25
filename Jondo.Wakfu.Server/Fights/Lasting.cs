using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Something put on a fighter that stays for a while: a state, or a characteristic that is not its own.</summary>
public sealed class Lasting(long uid, SpellEffect effect, Fighter caster, Fighter holder, int turns)
{
    /// <summary>The number the clients know it by.</summary>
    public long Uid { get; } = uid;

    public SpellEffect Effect { get; } = effect;
    public Fighter Caster { get; } = caster;
    public Fighter Holder { get; } = holder;

    /// <summary>How many turns are left to it; below zero it does not end by itself.</summary>
    public int Turns { get; set; } = turns;

    /// <summary>Whose turns count.</summary>
    public Fighter Clock { get; init; } = holder;

    /// <summary>Whether it goes when a turn of its clock ends, and not when it starts.</summary>
    public bool EndsWithTurn { get; init; }

    public int Value { get; init; }

    /// <summary>The state it is, if it is one.</summary>
    public SpellState? State { get; init; }
    public int Level { get; init; }

    /// <summary>The state that brought it: they go together.</summary>
    public Lasting? Source { get; init; }
}
