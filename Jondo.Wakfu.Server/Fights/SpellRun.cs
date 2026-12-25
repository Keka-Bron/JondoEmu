using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// Carries out what a spell does, the way the client goes about it: each effect finds by itself whom it falls on, and
/// those that only gather others hand on to them the target they have found. Summons, what stays on the ground, and
/// what waits for something to happen are not done yet.
/// </summary>
internal sealed class SpellRun(Fight fight, FightSpell spell)
{
    /// <summary>How deep effects are followed inside others; the client's own never go past a few.</summary>
    private const int Deepest = 8;

    /// <summary>How somebody is hit: from the side and from behind it hurts more.</summary>
    private const float FromTheSide = 1.10f, FromBehind = 1.25f;

    /// <param name="Forced">The amount an effect hands on to another in place of its own.</param>
    /// <param name="State">The state that does it, when it is one.</param>
    private readonly record struct Scene(Fighter Caster, Cell Cell, Fighter? Target, int Level, int? Forced = null, Lasting? State = null);

    public void Go(Fighter caster, Cell cell)
    {
        foreach (SpellEffect effect in spell.Effects)
            Run(effect, new Scene(caster, cell, null, spell.Level), Deepest);
    }

    /// <summary>Gives back how much it came to, for the effects that depend on another.</summary>
    private int Run(SpellEffect effect, Scene scene, int deep, bool certain = false)
    {
        if (fight.Over || deep == 0 || effect.Critical || effect.Waits || !effect.IsAt(scene.Level))
            return 0;
        if (!certain && !fight.Luck(effect.Chance.At(scene.Level)))
            return 0;
        if (EffectAction.IsOnCells(effect))
            return Allows(effect, scene, scene.Target ?? fight.StandingAt(scene.Cell)) ? OnCell(effect, scene, deep) : 0;

        List<Fighter> targets = [.. TargetsOf(effect, scene)];
        if (effect.Action == EffectAction.GroupOnTargets && ValueOf(effect, 0, scene.Level) is > 0 and var most && targets.Count > most)
            targets = [.. targets.OrderBy(_ => fight.Next(int.MaxValue)).Take(most)];
        else if (effect.MostTargets > 0)
            targets = [.. targets.Take(effect.MostTargets)];
        return targets.Sum(target => OnTarget(effect, scene with { Target = target }, target, deep));
    }

    private IEnumerable<Fighter> TargetsOf(SpellEffect effect, Scene scene)
    {
        if (effect.Targets == EffectTargets.Anybody && scene.Target is { } given)
            return Allows(effect, scene, given) ? [given] : [];
        HashSet<(int, int)>? area = effect.Targets != EffectTargets.Anybody && !effect.Targets.HasFlag(EffectTargets.InArea)
            ? null                                       // such as the caster: wherever it is
            : [.. AreaOf(effect, scene)];
        return fight.Fighters.Where(fighter => fighter.Alive && Fits(effect.Targets, fighter, scene.Caster)
            && (area is null || area.Contains((fighter.Cell.X, fighter.Cell.Y))) && Allows(effect, scene, fighter));
    }

    private static IEnumerable<(int X, int Y)> AreaOf(SpellEffect effect, Scene scene) => EffectArea.Cells(
        effect.Area, effect.AreaSize, scene.Cell,
        scene.Cell == scene.Caster.Cell ? scene.Caster.Direction : Fight.Towards(scene.Caster.Cell, scene.Cell));

    private static bool Fits(EffectTargets marks, Fighter fighter, Fighter caster)
    {
        bool Has(EffectTargets mark) => (marks & mark) != 0;
        bool ally = fighter.Team == caster.Team;
        return !(Has(EffectTargets.Caster) && fighter != caster)
            && !(Has(EffectTargets.NotCaster) && fighter == caster)
            && !(Has(EffectTargets.Allies) && !ally)
            && !(Has(EffectTargets.OtherAllies) && (!ally || fighter == caster))
            && !(Has(EffectTargets.Enemies) && ally)
            && !(Has(EffectTargets.Players) && fighter.Id <= 0)
            && !(Has(EffectTargets.Monsters) && fighter.Id > 0)
            && !Has(EffectTargets.OnlySomethingElse);
    }

    private bool Allows(SpellEffect effect, Scene scene, Fighter? target) =>
        effect.Criterion.Length == 0
        || Criterion.Holds(effect.Criterion, new FightQuestions(fight, scene.Caster, target, scene.Cell, spell, scene.Level).Answer);

    /// <summary>What needs a place more than somebody on it.</summary>
    private int OnCell(SpellEffect effect, Scene scene, int deep)
    {
        switch (effect.Action)
        {
            case EffectAction.TeleportCaster:
                fight.Teleport(scene.Caster, scene.Caster, scene.Cell, effect);
                break;
            case EffectAction.Approach:
                fight.Approach(scene.Caster, scene.Cell, ValueOf(effect, 0, scene.Level) ?? 0, effect);
                break;
            case EffectAction.GroupOnCells:
                int most = ValueOf(effect, 0, scene.Level) ?? 0;
                bool needsSomebody = ValueOf(effect, 1, scene.Level) != 0;
                List<Cell> cells = [.. AreaOf(effect, scene).Select(at => fight.Arena.At(at.X, at.Y)).OfType<Cell>()
                    .Where(cell => !needsSomebody || fight.StandingAt(cell) is not null).OrderBy(_ => fight.Next(int.MaxValue))];
                return cells.Take(most > 0 ? most : cells.Count)
                    .Sum(cell => Children(effect, scene with { Cell = cell, Target = fight.StandingAt(cell) }, deep));
            case EffectAction.Group:                     // told to go by cells and not by targets
                return AreaOf(effect, scene).Select(at => fight.Arena.At(at.X, at.Y)).OfType<Cell>().ToList()
                    .Sum(cell => Children(effect, scene with { Cell = cell, Target = null }, deep));
        }

        return 0;
    }

    private int OnTarget(SpellEffect effect, Scene scene, Fighter target, int deep)
    {
        if (!target.Alive)
            return 0;
        Fighter caster = scene.Caster;
        int amount = scene.Forced ?? ValueOf(effect, 0, scene.Level) ?? 0;
        switch (effect.Action)
        {
            case EffectAction.Group or EffectAction.GroupOnTargets:
                return Children(effect, scene with { Cell = target.Cell }, deep);
            case EffectAction.GroupByLevel:              // the level of whoever it is, or a share of it, in place of the spell's
                int of = ValueOf(effect, 6, scene.Level) == 1 ? caster.Who.Level : target.Who.Level;
                return Children(effect, scene with { Cell = target.Cell, Level = of * (ValueOf(effect, 7, scene.Level) ?? 100) / 100 }, deep);
            case EffectAction.GroupByState:              // the level of a state in place of the spell's
                Fighter who = ValueOf(effect, 7, scene.Level) == 1 ? caster : target;
                if (who.InState(ValueOf(effect, 6, scene.Level) ?? 0) is not { } counted)
                    return 0;
                int each = ValueOf(effect, 8, scene.Level) ?? 1, from = ValueOf(effect, 9, scene.Level) ?? 0;
                return Children(effect, scene with { Cell = target.Cell, Level = from + each * counted.Level }, deep);
            case EffectAction.OneAfterAnother:
                return OneAfterAnother(effect, scene, target, deep);
            case EffectAction.Push or EffectAction.Pull:
                fight.Shove(caster, target, effect.Action == EffectAction.Push ? amount : -amount, effect);
                return 0;
            case EffectAction.Swap:
                fight.Swap(caster, target, effect);
                return 0;
            case EffectAction.ActionPointsLoss when Math.Min(amount, target.ActionPoints) is > 0 and var lost:
                target.ActionPoints -= lost;
                return fight.Show(caster, target, effect, lost);
            case EffectAction.MovementPointsLoss when Math.Min(amount, target.MovementPoints) is > 0 and var lost:
                target.MovementPoints -= lost;
                return fight.Show(caster, target, effect, lost);
            case EffectAction.ActionPointsGain when amount > 0:
                target.ActionPoints += amount;
                return fight.Show(caster, target, effect, amount);
            case EffectAction.MovementPointsGain when amount > 0:
                target.MovementPoints += amount;
                return fight.Show(caster, target, effect, amount);
            case EffectAction.WakfuPointsGain when amount > 0:
                amount = Math.Min(amount, target.Who.WakfuPoints - target.WakfuPoints);
                target.WakfuPoints += amount;
                return amount > 0 ? fight.Show(caster, target, effect, amount) : 0;
        }

        if (effect.Action == EffectAction.PutState)
            return PutState(effect, scene, target, amount);
        if (effect.Action == EffectAction.TakeState)
        {
            if (target.InState(amount) is { } state)
                fight.TakeAway(state);
            return 0;
        }

        if (effect.Action is EffectAction.ActionPointsBoost or EffectAction.MovementPointsBoost || StatChange.Of(effect.Action) is not null)
            return amount > 0 ? fight.PutOn(caster, target, effect, amount, effect.Turns.Rounded(scene.Level), scene.State) : 0;

        // Three numbers are a share of somebody's health, which is not worked out yet.
        if (effect.Values.Count is 0 or > 2)
            return 0;
        if (EffectAction.HealElement(effect.Action) is { } heals)
            return fight.Heal(caster, target, effect, scene.Forced ?? caster.WithMastery(amount, heals));
        if (effect.DamageElement is not { } element)
            return 0;
        float blow = caster.WithMastery(amount, element) * target.Left(element) * Facing(caster, target)
            * (100 + caster.Stat(FighterStat.DamageInflicted) - target.Stat(FighterStat.DamageReduction)) / 100;
        return fight.Hurt(caster, target, effect, Math.Max(1, (int)MathF.Floor(blow + 0.5f)));
    }

    /// <summary>A state is put on with its level; some add up, and some give way to one that is not lower.</summary>
    private int PutState(SpellEffect effect, Scene scene, Fighter target, int id)
    {
        int level = ValueOf(effect, 1, scene.Level) ?? 1, chance = ValueOf(effect, 2, scene.Level) ?? -1;
        if (level <= 0 || (chance >= 0 && !fight.Luck(chance)) || spell.StateOf(id) is not { } state
            || target.Lasting.Exists(each => each.State?.Immunities.Contains(id) == true))
            return 0;
        if (target.InState(id) is { } before)
        {
            if (state.Cumulative && before.Level < state.MaxLevel)
                level += before.Level;
            else if (!state.Replaceable || level < before.Level)
                return 0;
            fight.TakeAway(before);
        }

        Lasting put = fight.PutOn(scene.Caster, target, effect, state, Math.Min(level, Math.Max(1, state.MaxLevel)));
        foreach (SpellEffect inner in state.Effects.Select(spell.EffectOf).OfType<SpellEffect>())
            Run(inner, new Scene(scene.Caster, target.Cell, target, put.Level, State: put), Deepest);
        return level;
    }

    private static float Facing(Fighter caster, Fighter target)
    {
        if (caster == target || caster.Cell == target.Cell)
            return 1;
        int way = Fight.Towards(target.Cell, caster.Cell);
        return way == target.Direction ? 1 : way == (target.Direction + 4) % 8 ? FromBehind : FromTheSide;
    }

    /// <summary>The second one does as much as the first one did, or a share of it: a blow that heals who gives it.</summary>
    private int OneAfterAnother(SpellEffect effect, Scene scene, Fighter target, int deep)
    {
        List<SpellEffect> both = [.. Within(effect, scene.Level).Take(2)];
        Scene here = scene with { Cell = target.Cell };
        int done = both.Count > 0 ? Run(both[0], here, deep - 1) : 0;
        int share = Math.Max(done * (ValueOf(effect, 0, scene.Level) ?? 100) / 100, ValueOf(effect, 1, scene.Level) ?? 0);
        if (both.Count < 2 || share <= 0)
            return done;
        Fighter other = ValueOf(effect, 2, scene.Level) == 1 ? target : scene.Caster;
        Run(both[1], here with { Forced = share, Target = other, Cell = other.Cell }, deep - 1);
        return done;
    }

    /// <summary>What a group does: all of it, only so many, or some by lot; and now and then with its two people changed over.</summary>
    private int Children(SpellEffect group, Scene scene, int deep)
    {
        int Says(int index, int otherwise) => ValueOf(group, index, scene.Level) ?? otherwise;
        bool gathers = group.Action is EffectAction.Group or EffectAction.GroupByLevel or EffectAction.GroupByState;
        (int most, bool onlyDone) = gathers ? (Says(0, 0), Says(1, 0) == 1) : (0, false);
        if (gathers && Says(5, 0) is 1 or 2 && scene.Target is { } turned)
            scene = scene with { Caster = turned, Target = Says(5, 0) == 2 ? scene.Caster : turned };
        IEnumerable<SpellEffect> children = Within(group, scene.Level);
        bool byLot = gathers && Says(3, 0) == 1;
        if (byLot)
        {
            List<SpellEffect> able = [.. children.Where(child => Allows(child, scene, scene.Target))];
            float all = able.Sum(child => child.Chance.At(scene.Level));
            children = [.. able.Where(child => fight.Luck(100 * child.Chance.At(scene.Level) / all))];
        }

        int count = 0, sum = 0;
        foreach (SpellEffect child in children)
        {
            if (most > 0 && count >= most)
                break;
            int done = Run(child, scene, deep - 1, byLot);
            sum += done;
            if (!onlyDone || done > 0)
                count++;
        }

        return sum;
    }

    private IEnumerable<SpellEffect> Within(SpellEffect effect, int level) =>
        spell.Inside(effect).Where(inner => !inner.Critical && inner.IsAt(level));

    private static int? ValueOf(SpellEffect effect, int index, int level) =>
        index < effect.Values.Count ? effect.Values[index].Rounded(level) : null;
}
