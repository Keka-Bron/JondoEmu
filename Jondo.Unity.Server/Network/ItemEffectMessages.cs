using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Network;

/// <summary>Item-owned effect values, shared by semantic snapshots and legacy item serializers.</summary>
internal sealed class ItemEffectMessages(
    Func<int, long, long, long, (int Field, long V1, long V2, long V3)> shape,
    Func<int, int>? weaponCriticalBonus = null)
{
    internal static ItemEffectMessages FromCatalogue { get; } = new(EffectFields.Shape, EffectFields.WeaponCriticalBonus);

    internal IReadOnlyList<ObjectEffect> Effects(IEnumerable<Equipment.ItemEffect> stored, string? language = null, int itemId = 0)
    {
        var hooks = ServerModHooks.All<IItemEffectPresentation>();
        if (hooks.Count == 0) return stored.Select(effect => Effect(effect, itemId)).OfType<ObjectEffect>().ToArray();

        string audience = language ?? SessionContext.Actual?.State.Language ?? "en";
        var effects = new List<ObjectEffect>();
        List<ObjectEffect>? leading = null;
        foreach (var effect in stored)
        {
            var display = Present(hooks, effect, audience);
            if (display == null)
            {
                if (Effect(effect, itemId) is { } native) effects.Add(native);
                continue;
            }
            if (display.Action <= 0 || string.IsNullOrEmpty(display.Text)) continue;
            var rendered = new ObjectEffect(display.Action, new ObjectEffectCaseValueString(display.Text));
            if (display.First) (leading ??= new()).Add(rendered);
            else effects.Add(rendered);
        }
        if (leading == null) return effects;
        leading.AddRange(effects);
        return leading;
    }

    private static ItemEffectPresentation? Present(IReadOnlyList<IItemEffectPresentation> hooks, Equipment.ItemEffect effect, string language)
    {
        foreach (var hook in hooks)
        {
            try
            {
                if (hook.Present(effect.Effect, effect.Value, effect.Text, language) is { } presentation) return presentation;
            }
            catch (Exception ex) { Console.WriteLine($"[Server mods] An item effect presentation hook failed: {ex.Message}"); }
        }
        return null;
    }

    internal ObjectEffect? Effect(Equipment.ItemEffect effect) => Effect(effect, 0);

    private ObjectEffect? Effect(Equipment.ItemEffect effect, int itemId)
    {
        // Internal smithmagic metadata is never a client effect.
        if (effect.Effect <= 0) return null;
        if (ItemBinding.IndefiniteAccountLink(effect))
            return new(ItemBinding.Account, new ObjectEffectCaseNone());
        if (!string.IsNullOrEmpty(effect.Text))
            return new(effect.Effect, new ObjectEffectCaseValueString(effect.Text));

        if (SoulCapture.IsSoulEffect(effect))
            return new(effect.Effect, new ObjectEffectCaseValueDice(new(
                checked((int)SoulCapture.MonsterOf(effect)), SoulCapture.GradeOf(effect), 0)));

        if (itemId > 0 && effect.Effect == Pets.Level && Pets.IsPet(itemId)
            && Forgemagic.TemplateOf(itemId) is { } template)
        {
            // The level line is labelled by the item type (18 or 121).
            return new(effect.Effect, new ObjectEffectCaseValueDice(new(checked((int)effect.Value), template.Type, 0)));
        }

        if (itemId > 0 && effect.Effect == Pets.Experience && Pets.IsPet(itemId))
        {
            // The native XP effect carries only the current experience and the next threshold.
            int next = checked((int)Pets.ExperienceAt(Pets.LevelFor(effect.Value) + 1));
            return new(effect.Effect, new ObjectEffectCaseValueDice(new(checked((int)effect.Value), 0, next)));
        }

        var (field, first, second, third) = shape(effect.Effect, effect.Value, effect.DiceNum, effect.DiceSide);
        if (field == EffectFields.Skip) return null;

        // With MinMax, the client treats the critical roll as fixed when its adjusted minimum
        // equals the normal maximum. Dice preserves both ends of the roll in this case.
        if (field == EffectFields.AsRange && itemId > 0 && first > second && second > 0
            && DatabaseManager.IsWeaponDamageEffect(effect.Effect) && first - second == weaponCriticalBonus?.Invoke(itemId))
            return new(effect.Effect, new ObjectEffectCaseValueDice(new(0, second, checked((int)first))));

        ObjectEffectCase value = field switch
        {
            EffectFields.NoValue => new ObjectEffectCaseNone(),
            // Selected zero remains distinct from an action-only effect.
            EffectFields.AsNumber => new ObjectEffectCaseValueInt(checked((int)first)),
            EffectFields.AsRange => new ObjectEffectCaseValueMinMax(new(checked((int)first), checked((int)second))),
            EffectFields.AsDice => new ObjectEffectCaseValueDice(new(checked((int)first), second, checked((int)third))),
            EffectFields.AsDate => new ObjectEffectCaseValueDate(Date(first)),
            _ => throw new InvalidOperationException($"Unsupported item effect shape {field}."),
        };
        return new(effect.Effect, value);
    }

    internal static ObjectEffectDateValue Date(long unixSeconds)
    {
        var when = OsavoraSeasons.InParis(DateTimeOffset.FromUnixTimeSeconds(unixSeconds));
        return new(when.Day, when.Year - 1370, when.Month, when.Minute, when.Hour);
    }

    /// <summary>Compatibility writer for item messages whose surrounding envelope is still legacy.</summary>
    internal static Pb Write(ObjectEffect effect)
    {
        var line = Pb.New();
        switch (effect.EffectCase)
        {
            case ObjectEffectCaseNone:
                break;
            case ObjectEffectCaseValueString text:
                line.Str(1, text.Value);
                break;
            case ObjectEffectCaseValueInt number:
                line.Var(4, number.Value);
                break;
            case ObjectEffectCaseValueMinMax range:
                line.Msg(5, Pb.New().VarIfNotZero(1, range.Value.Max).VarIfNotZero(2, range.Value.Min));
                break;
            case ObjectEffectCaseValueDice dice:
                line.Msg(6, Pb.New().VarIfNotZero(1, dice.Value.Const)
                    .VarIfNotZero(2, dice.Value.Num).VarIfNotZero(3, dice.Value.Side));
                break;
            case ObjectEffectCaseValueDate date:
                var when = date.Value;
                line.Msg(2, Pb.New().VarIfNotZero(1, when.Day).VarIfNotZero(2, when.Year)
                    .VarIfNotZero(3, when.Month).VarIfNotZero(4, when.Minute).VarIfNotZero(5, when.Hour));
                break;
            default:
                throw new ArgumentException("Unsupported item effect value.", nameof(effect));
        }
        return line.Var(11, effect.Action);
    }
}
