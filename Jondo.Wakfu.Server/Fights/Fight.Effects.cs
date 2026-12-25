using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What effects do to those in the fight, told to the clients as it happens.</summary>
public sealed partial class Fight
{
    /// <summary>What decides by lot; a test may put its own.</summary>
    internal Random Lots { private get; init; } = Random.Shared;

    internal int Next(int below) => Lots.Next(below);

    internal bool Luck(float percent) => percent >= 100 || Lots.NextSingle() * 100 < percent;

    /// <summary>Tells of an effect and gives back how much it came to.</summary>
    internal int Show(Fighter caster, Fighter target, SpellEffect effect, int value)
    {
        Tell(Of(caster, target, effect, value));
        return value;
    }

    internal int Hurt(Fighter caster, Fighter target, SpellEffect effect, int amount)
    {
        int taken = target.Hurt(amount);
        if (taken > 0)
            Show(caster, target, effect, taken);
        if (!target.Alive)
            Tell(new FighterDeath(Id, NextNumber(), target.Id));
        return taken;
    }

    internal int Heal(Fighter caster, Fighter target, SpellEffect effect, float amount) =>
        target.Heal((int)MathF.Floor(amount + 0.5f)) is > 0 and var given ? Show(caster, target, effect, given) : 0;

    /// <summary>Pushes somebody away from another, or pulls it closer with a number below zero, until something is in the way.</summary>
    internal void Shove(Fighter from, Fighter who, int cells, SpellEffect effect)
    {
        if (from.Cell == who.Cell)
            return;
        (int x, int y) = EffectArea.Step(cells > 0 ? Towards(from.Cell, who.Cell) : Towards(who.Cell, from.Cell));
        Slide(from, who, effect, Math.Abs(cells), at => (at.X + x, at.Y + y));
    }

    /// <summary>Brings somebody near a cell, as far as it can and leaving some cells between.</summary>
    internal void Approach(Fighter who, Cell cell, int left, SpellEffect effect) =>
        Slide(who, who, effect, Math.Max(0, Arena.Distance(who.Cell, cell) - left), at =>
        {
            (int x, int y) = EffectArea.Step(Towards(at, cell));
            return (at.X + x, at.Y + y);
        });

    private void Slide(Fighter caster, Fighter who, SpellEffect effect, int most, Func<Cell, (int X, int Y)> next)
    {
        List<Cell> path = [];
        for (Cell at = who.Cell; path.Count < most; path.Add(at))
        {
            (int x, int y) = next(at);
            if (Arena.At(x, y) is not { } cell || !Arena.Around(at).Contains(cell) || StandingAt(cell) is not null)
                break;
            at = cell;
        }

        if (path.Count == 0)
            return;
        who.Cell = path[^1];
        Tell(Of(caster, who, effect, path.Count) with { Path = path });
    }

    internal void Teleport(Fighter caster, Fighter who, Cell cell, SpellEffect effect)
    {
        if (StandingAt(cell) is not null)
            return;
        who.Cell = cell;
        Tell(Of(caster, who, effect, 0) with { Lands = cell });
    }

    internal void Swap(Fighter caster, Fighter other, SpellEffect effect)
    {
        if (caster == other)
            return;
        (caster.Cell, other.Cell) = (other.Cell, caster.Cell);
        Tell(Of(caster, other, effect, 0) with { Lands = caster.Cell, OtherLands = other.Cell });
    }

    private EffectExecution Of(Fighter caster, Fighter target, SpellEffect effect, int value) =>
        new(Id, NextNumber(), effect.Action, effect.Id, caster.Id, target.Id, value);
}
