namespace Jondo.Unity.Server.Dofus2;

/// <summary>The next thing to do in a turn: a spell on a cell, or a walk (its cells with the way each goes on).</summary>
internal sealed record Dofus2Move(int Spell, int Cell, IReadOnlyList<uint> Walk)
{
    public bool IsWalk => Walk.Count > 0;
}

/// <summary>What a simulated player reads off the board before it asks for anything, as a person reads the screen.</summary>
internal sealed partial class Dofus2Fight
{
    /// <summary>Somebody real is in it or watches it: it is theirs, whatever the simulated players in it are called away for.</summary>
    internal bool HasPeople => _fighters.ToArray().Any(f => f is { Gone: false, Player.Connection.Simulated: false }) || Watching.Any(w => !w.Connection.Simulated);

    /// <summary>
    /// What the character would best do now with the points it has left, by the monsters' own reckoning: call a summon,
    /// hurt somebody from where it stands or from a cell it can walk to, strengthen itself, or get closer. Null when
    /// there is nothing left to do, or it is not its turn.
    /// </summary>
    /// <param name="refused">A spell the fight has just turned down: not tried again in it. -1, none.</param>
    internal async Task<Dofus2Move?> AdviseAsync(Dofus2Player player, int refused = -1)
    {
        await _lock.WaitAsync();
        try
        {
            if (_phase != Phase.Turn || _turn < 0 || _fighters[_turn] is not { Alive: true } me || me.Player != player || _endsTurn || Decided) return null;
            if (refused >= 0) me.GiveUp(refused);
            if (SummonPlan(me) is { } summon) return Cast(summon);
            var attack = BestCast(me, me.Cell, Hurts);
            if (me.Mp <= 0 || Nearest(me) is not { } foe) return Cast(attack ?? BestCast(me, me.Cell));
            var reach = Reachable(me.Cell, me.Mp);
            if (BetterStand(me, reach) is { } better) return Walk(better);
            if (attack is not null) return Cast(attack);
            // Out of everybody's way still: what strengthens it is cast before it goes nearer.
            if (BestCast(me, me.Cell) is { } boost) return Cast(boost);
            int closest = Closest(me, foe, reach);
            return closest == me.Cell ? null : Walk(closest);

            Dofus2Move Walk(int to) => new(-1, to, Keys(PathTo(reach, to)));
        }
        finally { _lock.Release(); }

        static Dofus2Move? Cast(Plan? plan) => plan is null ? null : new Dofus2Move(plan.Spell.SpellId, plan.Cell, []);
    }

    /// <summary>
    /// The cell it can walk to from which the rest of its turn does clearly more harm than from where it is: many spells
    /// have a least range or go only in line, so that next to its foe it may be left with a feeble blow. The nearest of
    /// the best; null when it is well enough where it stands. What leaving a foe costs in AP counts against the cell.
    /// </summary>
    private int? BetterStand(Dofus2Fighter me, Dictionary<int, (int Previous, int Steps)> reach)
    {
        double best = Harm(me, me.Cell, me.Ap) * WorthAWalk;
        int? stand = null;
        foreach (int cell in reach.Keys.Where(c => c != me.Cell).OrderBy(c => reach[c].Steps).ThenBy(c => c))
        {
            var path = PathTo(reach, cell);
            var (steps, holds) = HoldsOn(me, path);
            if (steps != path.Count - 1) continue;
            double harm = Harm(me, cell, me.Ap - holds.Sum(h => h.Ap));
            if (harm > best) (best, stand) = (harm, cell);
        }
        return stand;
    }

    /// <summary>How much more harm makes it worth moving from where it can already hit.</summary>
    private const double WorthAWalk = 1.25;

    /// <summary>About what so many AP do to the foes from a cell: the spells that give the most for them first.</summary>
    private double Harm(Dofus2Fighter me, int from, int ap)
    {
        double harm = 0;
        var used = new HashSet<int>();
        foreach (var (plan, aimed) in Casts(me, from, Hurts).OrderByDescending(c => c.Plan.Worth))
        {
            int cost = Math.Max(1, plan.Spell.ApCost);
            int times = Math.Min(ap / cost, me.CastsLeft(plan.Spell, aimed));
            if (times <= 0 || !used.Add(plan.Spell.SpellId)) continue;
            harm += times * cost * plan.Worth;
            ap -= times * cost;
        }
        return harm;
    }

    private static bool Hurts(Dofus2SpellLevel spell) =>
        spell.Effects.Select(Dofus2Effects.Row).Any(r => Dofus2Effects.DamageElement(r.EffectId) != 0);
}
