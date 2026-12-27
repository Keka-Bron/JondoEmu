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
            if ((SummonPlan(me) ?? BestCast(me, me.Cell, Hurts)) is { } attack) return Cast(attack);
            if (me.Mp <= 0 || Nearest(me) is not { } foe) return Cast(BestCast(me, me.Cell));
            var reach = Reachable(me.Cell, me.Mp);
            int stop = reach.Keys.Where(c => c != me.Cell).OrderBy(c => reach[c].Steps)
                .FirstOrDefault(c => BestCast(me, c, Hurts) is not null && Arrives(me, reach, c), -1);
            // Out of everybody's way still: what strengthens it is cast before it goes nearer.
            if (stop < 0 && BestCast(me, me.Cell) is { } boost) return Cast(boost);
            if (stop < 0) stop = Closest(me, foe, reach);
            return stop == me.Cell ? null : new Dofus2Move(-1, stop, Keys(PathTo(reach, stop)));
        }
        finally { _lock.Release(); }

        static Dofus2Move? Cast(Plan? plan) => plan is null ? null : new Dofus2Move(plan.Spell.SpellId, plan.Cell, []);
    }

    private static bool Hurts(Dofus2SpellLevel spell) =>
        spell.Effects.Select(Dofus2Effects.Row).Any(r => Dofus2Effects.DamageElement(r.EffectId) != 0);
}
