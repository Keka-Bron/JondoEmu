using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Something put on a fighter that stays for a while: a state, a characteristic that is not its own, or what waits for something.</summary>
public sealed class Lasting(long uid, SpellEffect effect, Fighter caster, Fighter holder, int turns)
{
    /// <summary>The number the clients know it by.</summary>
    public long Uid { get; } = uid;

    public SpellEffect Effect { get; } = effect;

    /// <summary>Whether another effect has taken away the property it gives.</summary>
    public bool Undone { get; set; }

    public Fighter Caster { get; } = caster;

    /// <summary>Whom it was cast on, which is not always who has it.</summary>
    public Fighter Target { get; init; } = holder;
    public Fighter Holder { get; } = holder;

    /// <summary>How many turns it is put on for; below zero it does not end by itself.</summary>
    public int Turns { get; } = turns;

    /// <summary>The round in which it goes, at the start or at the end of the turn of its clock; nothing when it does not end by itself.</summary>
    public int? Until { get; set; }

    /// <summary>Whose turns count: those of whom it was cast on, unless its row says that they are those of who has cast it (feg.fUH of the client).</summary>
    public Fighter Clock { get => field ?? (Effect.CountsCasterTurns ? Caster : Target); init; }

    /// <summary>Whether it goes when a turn of its clock ends, and not when it starts.</summary>
    public bool EndsWithTurn { get; init; }

    public int Value { get; init; }

    /// <summary>The state it is, if it is one.</summary>
    public SpellState? State { get; init; }
    public int Level { get; init; }

    /// <summary>The level of the spell or the state it comes from, for what it gathers.</summary>
    internal int Container { get; init; }

    /// <summary>The state that brought it: they go together.</summary>
    public Lasting? Source { get; init; }

    /// <summary>The side somebody was of before.</summary>
    public int Before { get; internal set; }

    public FightSpell? Lends { get; init; }

    /// <summary>All the spells there are while it lasts, instead of its own.</summary>
    public IReadOnlyList<FightSpell>? Instead { get; init; }
    public StatCopy? Copy { get; init; }

    /// <summary>What its caster had, as it began to wait, of what it is to copy.</summary>
    internal (int Now, int Most)? Had { get; init; }

    /// <summary>What it adds to each characteristic, for what changes more than one.</summary>
    public IReadOnlyDictionary<FighterStat, int>? Adds { get; init; }

    /// <summary>What the clients are told of it besides its amount.</summary>
    public IReadOnlyList<(int Field, long Value)> Detail { get; init; } = [];

    /// <summary>The cell an order is about.</summary>
    internal Jondo.Wakfu.Protocol.Messages.Cell? Goal { get; init; }

    /// <summary>What it keeps on the ground, if it does.</summary>
    internal Zone? Zone { get; init; }

    /// <summary>What on the ground has put it on.</summary>
    internal Zone? From { get; init; }

    /// <summary>What carries it out when something sets it off.</summary>
    internal SpellRun? Run { get; init; }

    /// <summary>The bonus of the gauge it comes from, by the number of its effect; 0 is none.</summary>
    internal int Bonus { get; set; }

    /// <summary>How many times more it can be set off; below zero there is no end.</summary>
    public int Times { get; set; } = -1;

    // A reaction can itself cause another event before we know if it used a charge.
    internal int Pending { get; set; }

    public bool Waits => Run is not null;

    /// <summary>Whether the clients know of it: what only waits, or is only there to be asked for, is the server's.</summary>
    public bool Shown { get; internal set; } = true;
}

/// <summary>A characteristic that has more for as much as somebody has of another one.</summary>
/// <param name="Share">How much of it, in hundredths.</param>
/// <param name="Most">No more than this; zero is no limit.</param>
/// <param name="Every">One for each so many of the other, in place of a share; zero is not so.</param>
public sealed record StatCopy(Fighter Whose, FighterStat From, FighterStat To, int Share, int Most, int Least, int Every = 0)
{
    public int Of(FighterStat stat) => stat != To ? 0 : ShareOf(Whose.Stat(From));

    internal int ShareOf(int amount) =>
        Math.Max(Least, Math.Min(Most > 0 ? Most : int.MaxValue, Every > 0 ? amount / Every : Blow.TruncatedPercent(amount, Share)));
}
