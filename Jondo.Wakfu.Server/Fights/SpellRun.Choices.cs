using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

internal sealed partial class SpellRun
{
    internal bool CanSelect(Fighter caster, Fighter target, SpellEffect effect) =>
        ProjectedTargets(caster, target.Cell, effect).Contains(target);

    // Predict only the direct gauge change. No reactions, rolls or spending during planning.
    internal bool NeedsSupport(Fighter caster, Fighter target, SpellEffect effect)
    {
        if (EffectAction.HealElement(effect.Action) is not null)
            return !HurtsInstead(effect, target) && target.Health < target.MostHealth;
        if (effect.Action is EffectAction.ArmorGain or EffectAction.ArmorGift && target.Armor > 0)
            return false;
        return Amount(effect, new Scene(caster, target.Cell, target, spell.Level), target, bonus: 0, preview: true) > 0;
    }

    /// <summary>Whether there is somebody, or somewhere, for some of what a spell does, by the conditions that hold now. A state that would change nothing does not count.</summary>
    internal bool FindsSomebody(Fighter caster, Cell cell)
    {
        return spell.Effects.Any(effect => Finds(effect, new Scene(caster, cell, null, spell.Level), Deepest));

        bool Finds(SpellEffect effect, Scene scene, int depth)
        {
            if (depth == 0 || effect.Critical || !effect.IsAt(scene.Level) || effect.Action is EffectAction.Nothing or EffectAction.NothingOnCell)
                return false;
            if (EffectAction.IsOnCells(effect) || TestsEachCell(effect))
                return true;
            return ProjectedTargets(effect, scene).Any(target =>
                EffectAction.Gathers(effect.Action) || effect.Action == EffectAction.GroupOnTargets
                    ? Within(effect, scene.Level).Any(child => Finds(child, scene with { Cell = target.Cell, Target = target }, depth - 1))
                    : effect.Action != EffectAction.PutState || spell.StateOf(ValueOf(effect, 0, scene.Level) ?? 0) is { } state
                        && (target.InState(state.Id) is not { } has || state.Cumulative && has.Level < state.MaxLevel));
        }
    }

    /// <summary>
    /// Whether it may be cast there and would do nothing, because the conditions are of what it does and not of the spell itself: the Foggernaut's Charring only burns whoever
    /// it does not see, and as it is the dearest of its first ones, one of level 20 or 35 cast it at somebody in front of it turn after turn and never hurt anybody.
    /// </summary>
    internal bool DoesNothing(Fighter caster, Cell cell)
    {
        var scene = new Scene(caster, cell, fight.StandingAt(cell), spell.Level);
        SpellEffect[] all = [.. spell.Effects.Where(effect => !effect.Critical && effect.IsAt(spell.Level))];
        return all.Length > 0 && all.All(effect => effect is { Area: AreaShape.Point, Criterion.Length: > 0 } && !effect.Criterion.Contains("GetRandomNumber", StringComparison.OrdinalIgnoreCase)
            && !Allows(effect, scene, effect.Targets.HasFlag(EffectTargets.Caster) ? caster : scene.Target));
    }

    // A boss may have no ordinary attack. Look for an immediate blow, a loss
    // of armour or a forced move on the chosen enemy. Never execute a spell
    // just to find out, or consume chance rolls while planning.
    internal bool CanAffect(Fighter caster, Fighter enemy)
    {
        var aim = new Scene(caster, fight.NearestOf(enemy, caster.Cell), null, spell.Level, Facing: Fight.Towards(caster.Cell, enemy.Cell));
        Dictionary<int, int> granted = [];
        return spell.Effects.Any(effect => Useful(effect, aim, Deepest));

        bool Useful(SpellEffect effect, Scene scene, int depth, bool hostileControl = false)
        {
            if (depth == 0 || !effect.IsAt(scene.Level) || effect.Critical || effect.Waits
                || effect.Chance.At(scene.Level) < 100
                || (EffectAction.IsOnCells(effect) && effect.Action is not (EffectAction.GroupByDistance or EffectAction.GroupByLot or EffectAction.GroupTimes))
                || effect.Criterion.Contains("GetRandomNumber", StringComparison.OrdinalIgnoreCase))
                return false;
            Fighter target = effect.Targets.HasFlag(EffectTargets.Caster) ? caster : enemy;
            if (!ProjectedTargets(effect, scene).Contains(target))
                return false;
            int Says(int index, int otherwise = 0) => ValueOf(effect, index, scene.Level) ?? otherwise;
            var next = scene with { Cell = target.Cell, Target = target };
            if (EffectAction.Gathers(effect.Action) && (Says(0) != 0 || Says(3) != 0 || Says(5) != 0))
                return false;
            switch (effect.Action)
            {
                case EffectAction.Group:
                    // A hostile pull can also mark its target at contact. Preview only
                    // deterministic sibling effects, without treating any buff as an attack.
                    hostileControl = target == enemy && effect.Targets.HasFlag(EffectTargets.Enemies)
                        && Within(effect, scene.Level).Any(child => child.Action is EffectAction.Pull or EffectAction.Push
                            && !child.Waits && child.Criterion.Length == 0 && ValueOf(child, 0, scene.Level) > 0);
                    break;
                case EffectAction.GroupOnTargets:
                    break;
                case EffectAction.OneAfterAnother:
                    // The second effect depends on what the first actually took.
                    return Within(effect, scene.Level).FirstOrDefault() is { } first && Useful(first, next, depth - 1);
                case EffectAction.PutState:
                    if (Says(2, -1) is not (-1 or 100) || Says(1, 1) <= 0 || spell.StateOf(Says(0)) is not { } state
                        || state.IsInstant || target.Lasting.Any(each => each.State?.Immunities.Contains(state.Id) == true))
                        return false;
                    int old = target == caster && granted.TryGetValue(state.Id, out int seen) ? seen : target.InState(state.Id)?.Level ?? 0;
                    int wanted = Says(1, 1);
                    if (old > 0)
                    {
                        if (state.Cumulative && (old < state.MaxLevel || state.RenewedAtMost))
                            wanted += old;
                        else if (!state.Replaceable || wanted < old)
                            return false;
                    }
                    int applied = Math.Min(Math.Max(1, state.MaxLevel), wanted);
                    if (target == enemy)
                        return hostileControl && applied > old;
                    granted[state.Id] = applied;
                    return false;
                case EffectAction.TakeState when target == caster:
                    int remaining = granted.GetValueOrDefault(Says(0), caster.InState(Says(0))?.Level ?? 0);
                    granted[Says(0)] = Says(1) > 0 ? Math.Max(0, remaining - Says(1)) : 0;
                    return false;
                case EffectAction.GroupByState or EffectAction.GroupByHealth or EffectAction.GroupByStat or EffectAction.GroupByLevel or EffectAction.GroupByDistance:
                    break;
                case EffectAction.GroupTimes when Says(0, 1) > 0:
                    break;
                case EffectAction.ArmorLoss:
                    return target == enemy && enemy.Armor > 0 && Says(0) > 0;
                case EffectAction.Push or EffectAction.Pull:
                    return target == enemy && Says(0) > 0 && Shove(effect, scene, enemy, Says(0), depth, preview: true);
                default:
                    return target == enemy && effect.DamageElement is not null && effect.Area == AreaShape.Point && Says(0) > 0;
            }
            next = LevelOf(effect, next, target, (holder, state) => holder == caster && granted.TryGetValue(state, out int put) ? put : null) is { } own
                ? next with { Level = own } : effect.Has(EffectMark.HandsOnLevel) ? next : next with { Level = next.Container };
            return Within(effect, next.Level).Any(child => Useful(child, next, depth - 1, hostileControl));
        }
    }
}
