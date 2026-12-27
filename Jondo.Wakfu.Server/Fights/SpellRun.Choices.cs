using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

internal sealed partial class SpellRun
{
    internal bool CanSelect(Fighter caster, Fighter target, SpellEffect effect) =>
        TargetsOf(effect, new Scene(caster, target.Cell, null, spell.Level)).Contains(target);

    // Predict only the direct gauge change. No reactions, rolls or spending during planning.
    internal bool NeedsSupport(Fighter caster, Fighter target, SpellEffect effect)
    {
        if (EffectAction.HealElement(effect.Action) is not null)
            return target.Health < target.MostHealth;
        if (effect.Action is EffectAction.ArmorGain or EffectAction.ArmorGift && target.Armor > 0)
            return false;
        return Amount(effect, new Scene(caster, target.Cell, target, spell.Level), target, bonus: 0) > 0;
    }

    // A boss may have no ordinary attack. Look for an immediate blow, a loss
    // of armour or a forced move on the chosen enemy. Never execute a spell
    // just to find out, or consume chance rolls while planning.
    internal bool CanAffect(Fighter caster, Fighter enemy)
    {
        var aim = new Scene(caster, enemy.Cell, null, spell.Level, Facing: Fight.Towards(caster.Cell, enemy.Cell));
        Dictionary<int, int> granted = [];
        return spell.Effects.Any(effect => Useful(effect, aim, Deepest));

        bool Useful(SpellEffect effect, Scene scene, int depth, bool hostileControl = false)
        {
            if (depth == 0 || !effect.IsAt(scene.Level) || effect.Critical || effect.Waits
                || effect.Chance.At(scene.Level) < 100 || EffectAction.IsOnCells(effect)
                || effect.Criterion.Contains("GetRandomNumber", StringComparison.OrdinalIgnoreCase))
                return false;
            Fighter target = effect.Targets.HasFlag(EffectTargets.Caster) ? caster : enemy;
            if (!TargetsOf(effect, scene).Contains(target))
                return false;
            int Says(int index, int otherwise = 0) => ValueOf(effect, index, scene.Level) ?? otherwise;
            var next = scene with { Cell = target.Cell, Target = target };
            Fighter source = Says(effect.Action is EffectAction.GroupByStat or EffectAction.GroupByHealth or EffectAction.GroupByState ? 7 : 6) == 1 ? caster : target;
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
                        if (state.Cumulative && old < state.MaxLevel)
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
                case EffectAction.GroupByState:
                    int level = source == caster && granted.TryGetValue(Says(6), out int put) ? put : source.InState(Says(6))?.Level ?? 0;
                    if (StateLevel(effect, scene.Level, level) is not { } scaled)
                        return false;
                    next = next with { Level = scaled };
                    break;
                case EffectAction.GroupByHealth:
                    int more = source.Stat(FighterStat.VirtualHealth);
                    next = next with { Level = LevelBy(effect, scene.Level, source.Health + more, source.MostHealth + more, 8) };
                    break;
                case EffectAction.GroupByStat:
                    var gauge = source.Gauge((FighterStat)Says(6));
                    next = next with { Level = LevelBy(effect, scene.Level, gauge.Now, gauge.Most, 8) };
                    break;
                case EffectAction.GroupByLevel:
                    next = next with { Level = source.Who.Level * Says(7, 100) / 100 };
                    break;
                case EffectAction.GroupByDistance:
                    float each = effect.Values.Count > 0 ? effect.Values[0].At(scene.Level) : 1;
                    next = next with { Level = (int)MathF.Floor(Arena.Distance(caster.Cell, target.Cell) * each) };
                    break;
                case EffectAction.GroupTimes when Says(0, 1) > 0:
                    break;
                case EffectAction.ArmorLoss:
                    return target == enemy && enemy.Armor > 0 && Says(0) > 0;
                case EffectAction.Push or EffectAction.Pull:
                    return target == enemy && Says(0) > 0 && fight.CanShove(caster, enemy, effect.Action == EffectAction.Pull ? -Says(0) : Says(0));
                default:
                    return target == enemy && effect.DamageElement is not null && effect.Area == AreaShape.Point && Says(0) > 0;
            }
            return Within(effect, next.Level).Any(child => Useful(child, next, depth - 1, hostileControl));
        }
    }
}
