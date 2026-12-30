using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

public sealed partial class Fight
{
    // Each client barrel has its own ring, breed criterion and execution effect.
    private List<(Fighter Guard, Zone Barrel, Zone Ring, int Execution)>? _hideout;

    internal void OpenHideout()
    {
        if (Arena.World != 948 || Against?.Ordeal.Starts is not { Count: 4 })
            return;

        _hideout = new(3);
        foreach (var (breed, area, execution, x, y) in new[]
        {
            (3595, 903, 153117, 4, -13),
            (3596, 905, 153119, 8, -12),
            (3597, 907, 153121, 12, -13)
        })
        {
            if (_fighters.Find(f => f.Team == 1 && f.Who.Breed == breed) is not { } guard
                || guard.Castable.FirstOrDefault() is not { } spell
                || spell.AreaOf(area) is not { } barrel || spell.AreaOf(area + 1) is not { } ring
                || Arena.At(x, y) is not { } cell)
                continue;
            var run = new SpellRun(this, spell);
            var centre = Leave(run, Puzzle.Marking, barrel, guard, cell, 1, 0, null, null);
            var perimeter = Leave(run, Puzzle.Marking, ring, guard, cell, 1, 0, null, null);
            _hideout.Add((guard, centre, perimeter, execution));
        }
    }

    internal bool IsHideoutGuard(Fighter target) => _hideout?.Exists(pair => pair.Guard == target) == true;

    private bool BlocksHideoutKill(Fighter target, int effect) =>
        _hideout?.Exists(pair => pair.Guard == target && pair.Execution != effect) == true;

    private bool StrikeHideoutBarrel(Fighter caster, Fighter target)
    {
        if (_hideout is null || target.Who.Kind != ActorKind.Ground)
            return false;
        foreach (var pair in _hideout)
        {
            if (pair.Barrel.Body != target && pair.Ring.Body != target)
                continue;
            if (pair.Barrel.Body == target && caster.Who.Kind == ActorKind.Player
                && pair.Guard.Present && pair.Ring.Touches(pair.Guard)
                && pair.Barrel.Run.Spell.EffectOf(pair.Execution) is { } defeat)
            {
                Clear(pair.Ring);
                Clear(pair.Barrel);
                Kill(caster, pair.Guard, defeat);
            }
            return true;
        }
        return false;
    }
}
