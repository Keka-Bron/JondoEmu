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
    /// What the character would best do now with the points it has left, by the same mind as whoever the server plays
    /// (Dofus2FightMind). Null when there is nothing left to do, or it is not its turn.
    /// </summary>
    /// <param name="refused">A spell the fight has just turned down: not tried again in it. -1, none.</param>
    internal async Task<Dofus2Move?> AdviseAsync(Dofus2Player player, int refused = -1)
    {
        await _lock.WaitAsync();
        try
        {
            if (_phase != Phase.Turn || _turn < 0 || _fighters[_turn] is not { Alive: true } me || me.Player != player || _endsTurn || Decided) return null;
            if (refused >= 0) me.GiveUp(refused);
            return Think(me) switch
            {
                { Cast: { } plan } => new Dofus2Move(plan.Spell.SpellId, plan.Cell, []),
                { Reach: { } reach } walk => new Dofus2Move(-1, walk.To, Keys(PathTo(reach, walk.To))),
                _ => null,
            };
        }
        finally { _lock.Release(); }
    }
}
