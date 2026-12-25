using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Smithmagic: runes and potions on an item, with the odds, the losses and the residual magic of the 3.6
/// (Managers/Forgemagic.cs), and the crusher that turns items back into runes (Dofus2Crusher.cs).
/// </summary>
internal sealed partial class Dofus2Jobs
{
    private const int CrafterTooLow = 22, RuneTooStrong = 181;

    private static readonly TimeSpan BetweenRunes = TimeSpan.FromMilliseconds(700);

    /// <summary>The effect of the hunting rune, which only a weapon can take.</summary>
    private const int HuntingWeapon = 795;

    /// <summary>The level of smithmagic an item asks for.</summary>
    internal static int MagusLevelFor(int itemLevel) => Math.Clamp(itemLevel / 2, 1, Dofus2JobData.MaxLevel);

    /// <summary>How much of the neutral damage a potion turns, and how hard it is to get in: by the potion's level.</summary>
    internal static (int Percent, int Difficulty) PotionOf(int potionLevel) => potionLevel switch
    {
        >= 50 => (85, 350), >= 25 => (68, 175), _ => (50, 100),
    };

    internal static double PotionOdds(int jobLevel, int itemLevel, int potionLevel) =>
        Math.Clamp((double)jobLevel / (PotionOf(potionLevel).Difficulty + itemLevel), 0, 1);

    internal static Forgemagic.Template TemplateOf(Dofus2ItemTemplate item) => new()
    {
        Gid = item.Id, Level = item.Level, Type = item.TypeId,
        Lines = item.Effects.Select(e => new Forgemagic.TemplateLine(e.EffectId, e.Min, e.Max, 0)).ToList(),
    };

    internal static Forgemagic.Rune? RuneOf(Dofus2ItemTemplate? item)
    {
        if (item?.TypeId != Forgemagic.RuneType) return null;
        // The hunting rune is the one that carries no number.
        if (item.Effects.Any(e => e.EffectId == HuntingWeapon)) return new Forgemagic.Rune(item.Id, HuntingWeapon, 1);
        foreach (var (effect, _, max) in item.Effects)
            if (Forgemagic.WeightOf(effect) > 0 && max > 0) return new Forgemagic.Rune(item.Id, effect, max);
        return null;
    }

    /// <summary>What an attempt does: the result, the state of the residual magic and the effects the item is left with.</summary>
    internal sealed record Attempt(uint Result, int Pool, List<(int Effect, int Value)> Effects);

    /// <summary>One rune on an item; null when it can never go in, and then nothing is spent.</summary>
    internal static Attempt? Enchant(Dofus2Item item, Forgemagic.Rune rune, Random dice)
    {
        var template = TemplateOf(Dofus2Items.Template(item.Gid)!);
        if (rune.Effect == HuntingWeapon && (Dofus2Items.Template(item.Gid)!.SuperType != 2 || item.Effects.Any(e => e.EffectId == HuntingWeapon)))
            return null;
        var kept = item.Effects.Where(e => IsMark(e.EffectId)).ToList();
        var effects = item.Effects.Where(e => !IsMark(e.EffectId))
            .Select(e => new Equipment.ItemEffect(e.EffectId, e.Value, 0, 0)).ToList();
        var odds = Forgemagic.OddsOf(template, effects, rune);
        if (odds.Clean + odds.Partial <= 0) return null;
        var done = Forgemagic.Apply(template, effects, rune, dice);
        uint result = done.Outcome switch
        {
            Forgemagic.Outcome.Clean => Success, Forgemagic.Outcome.Partial => Neutral, _ => Failed,
        };
        return new Attempt(result, (int)done.PoolChange + 1, [.. done.Effects.Select(e => (e.Effect, (int)e.Value)), .. kept]);
    }

    /// <summary>What an item carries that weighs nothing, whatever the catalogue says.</summary>
    private static bool IsMark(int effect) => effect is Dofus2ForgedEffects.Converted or Forgemagic.CraftedBy or Forgemagic.ModifiedBy;

    /// <summary>A potion on a weapon: its neutral damage takes the element, or the potion is lost.</summary>
    internal static Attempt? Imbue(Dofus2Item item, Dofus2ItemTemplate potion, int jobLevel, Random dice)
    {
        int element = potion.Effects.Where(e => e.EffectId == Dofus2ForgedEffects.Converted).Select(e => e.Max).FirstOrDefault();
        if (!Dofus2ForgedEffects.IsElement(element) || !Dofus2ForgedEffects.HasNeutralDamage(item)) return null;
        if (dice.NextDouble() >= PotionOdds(jobLevel, Dofus2Items.Template(item.Gid)!.Level, potion.Level))
            return new Attempt(Failed, 1, [.. item.Effects]);
        return new Attempt(Success, 1, [.. item.Effects.Where(e => e.EffectId != Dofus2ForgedEffects.Converted),
            (Dofus2ForgedEffects.Converted, element * 1000 + PotionOf(potion.Level).Percent)]);
    }

    private static async Task SmithmagicAsync(Bench bench)
    {
        // "Merge all" sends the quantity -1: until the runes run out or somebody stops it.
        bool series = bench.Count != 1;
        int left = bench.Count == -1 ? int.MaxValue : Math.Max(1, bench.Count), reason = StoppedAtTheEnd;
        bool paid = false, paidForSuccess = false;
        for (bool first = true; left > 0; left--, first = false)
        {
            if (!first) await Task.Delay(BetweenRunes);
            if (bench.StopAsked || !StillOpen(bench))
            {
                reason = StoppedByUser;
                break;
            }
            var item = bench.Table.FirstOrDefault(s => SlotOf(bench.Skill, s.Item) == Slot.Item);
            var rune = bench.Table.FirstOrDefault(s => SlotOf(bench.Skill, s.Item) == Slot.Rune);
            if (!first && rune is null) break;
            if (item is null || rune is null || !item.Holds() || !rune.Holds())
            {
                if (first) await ImpossibleAsync(bench);
                reason = StoppedMissing;
                break;
            }
            if (await MergeAsync(bench, item, rune) is not { } result)
            {
                reason = StoppedImpossible;
                break;
            }
            if (!paid)
            {
                paid = true;
                await PayAsync(bench, bench.Always, false);
            }
            if (result != Failed && !paidForSuccess)
            {
                paidForSuccess = true;
                await PayAsync(bench, bench.OnSuccess, true);
            }
        }
        if (series && StillOpen(bench)) await bench.SendAsync(new ExchangeItemAutoCraftStopedMessage { Reason = reason });
    }

    private static async Task ImpossibleAsync(Bench bench, NetworkMessage? why = null)
    {
        if (why is not null) await bench.SendAsync(why);
        await bench.SendAsync(new ExchangeCraftResultMessage { CraftResult = Impossible });
        await ShowResultAsync(bench.Crafter, Impossible, 0);
    }

    /// <summary>One attempt, told to both and to the map; null when it could not even be tried.</summary>
    private static async Task<uint?> MergeAsync(Bench bench, Stake target, Stake rune)
    {
        var (crafter, item) = (bench.Crafter, target.Item);
        int level = LevelOf(crafter, bench.Skill.Job), itemLevel = Dofus2Items.Template(item.Gid)!.Level;
        if (level < MagusLevelFor(itemLevel))
        {
            await ImpossibleAsync(bench, Info(4, CrafterTooLow, itemLevel, MagusLevelFor(itemLevel)));
            return null;
        }
        // One item is worked on, not the pile it came from.
        if (item.Quantity > 1)
        {
            item = await UnstackAsync(bench, target);
            target = bench.Table.First(s => s.Item == item);
        }
        var used = Dofus2Items.Template(rune.Item.Gid)!;
        bool isRune = RuneOf(used) is not null;
        var attempt = bench.Skill.Repair ? null
            : RuneOf(used) is { } r ? Enchant(item, r, Random.Shared) : Imbue(item, used, level, Random.Shared);
        if (attempt is null)
        {
            await ImpossibleAsync(bench, isRune ? Info(1, RuneTooStrong) : null);
            return null;
        }

        var signature = bench.Table.FirstOrDefault(s => IsSignature(s.Item));
        var spent = new List<(Stake Stake, NetworkMessage Change)>();
        // The rune goes with what it did to the item, or neither happens.
        bool worked = Dofus2Ledger.Together(() =>
        {
            if (!target.Holds() || !rune.Holds() || signature is not null && !signature.Holds()) return false;
            item.Effects.Clear();
            item.Effects.AddRange(attempt.Effects);
            if (signature is not null)
            {
                item.Effects.RemoveAll(e => e.EffectId == Forgemagic.ModifiedBy);
                item.Effects.Add((Forgemagic.ModifiedBy, Dofus2JobStore.SignatureOf(crafter.Character.Name)));
            }
            Dofus2Items.Update(item);
            foreach (var stake in signature is null ? new[] { rune } : [rune, signature]) spent.Add((stake, Consume(stake.Owner, stake.Item, 1)));
            return true;
        }, [.. bench.Both]);
        if (!worked)
        {
            await ImpossibleAsync(bench);
            return null;
        }
        foreach (var (stake, _) in spent)
            if (--stake.Quantity <= 0) bench.Table.Remove(stake);
        await target.Owner.Connection.SendAsync(new ObjectModifiedMessage { Object = item.ToObjectItem() });
        await bench.SendAsync(new ExchangeCraftResultMagicWithObjectDescMessage
        {
            CraftResult = attempt.Result, ObjectInfo = Described(item), MagicPoolStatus = attempt.Pool,
        });
        foreach (var (stake, change) in spent) await SpentAsync(bench, stake, change);
        await ShowResultAsync(crafter, attempt.Result == Failed ? Failed : Success, item.Gid);
        if (attempt.Result != Failed) await GainAsync(crafter, bench.Skill.Job, Managers.JobExperience.Magus(level, itemLevel));
        return attempt.Result;
    }

    private static async Task<Dofus2Item> UnstackAsync(Bench bench, Stake stake)
    {
        var (owner, pile) = (stake.Owner, stake.Item);
        var (one, rest) = Dofus2Ledger.Together(() =>
        {
            var apart = Dofus2Items.Split(owner.Character.Id, pile, Dofus2Items.Bag);
            owner.Inventory.Add(apart);
            return (apart, Consume(owner, pile, 1));
        }, owner);
        await owner.Connection.SendAsync(rest, new ObjectAddedMessage { Object = one.ToObjectItem() });
        bench.Table.Remove(stake);
        var alone = new Stake(owner, one) { Quantity = 1 };
        bench.Table.Add(alone);
        await bench.SendAsync(owner, remote => new ExchangeObjectRemovedMessage { Remote = remote, ObjectUID = (uint)pile.Uid });
        await bench.SendAsync(owner, remote => new ExchangeObjectAddedMessage { Remote = remote, Object = alone.Shown() });
        return one;
    }

    /// <summary>Tells that one unit of what lies on the table is used up.</summary>
    private static async Task SpentAsync(Bench bench, Stake stake, NetworkMessage change)
    {
        await stake.Owner.Connection.SendAsync(change, Dofus2World.WeightOf(stake.Owner));
        await bench.SendAsync(stake.Owner, remote => stake.Quantity > 0
            ? new ExchangeObjectModifiedMessage { Remote = remote, Object = stake.Shown() }
            : new ExchangeObjectRemovedMessage { Remote = remote, ObjectUID = (uint)stake.Item.Uid });
    }

    // ----- the crusher ----------------------------------------------------------------------------------------

    /// <summary>The runes an item gives back.</summary>
    internal static Dictionary<int, int> Crushed(Dofus2Item item, Random dice) =>
        Dofus2Crusher.Crush(Dofus2Items.Template(item.Gid)!.Level, item.Effects.Where(e => !IsMark(e.EffectId)), dice);

    private static async Task CrushAsync(Bench bench)
    {
        var player = bench.Crafter;
        if (bench.Table.Count == 0 || bench.Table.Any(s => !s.Holds()))
        {
            await ImpossibleAsync(bench);
            return;
        }
        var runes = new Dictionary<int, int>();
        var changes = new List<NetworkMessage>();
        Dofus2Item? shown = null;
        bool crushed = Dofus2Ledger.Together(() =>
        {
            if (bench.Table.Any(s => !s.Holds())) return false;
            foreach (var stake in bench.Table)
            {
                for (int i = 0; i < stake.Quantity; i++)
                    foreach (var (gid, count) in Crushed(stake.Item, Random.Shared))
                        runes[gid] = runes.GetValueOrDefault(gid) + count;
                changes.Add(Consume(player, stake.Item, stake.Quantity));
            }
            foreach (var (gid, count) in runes)
            {
                var rune = Craft(gid, null, Random.Shared);
                changes.Add(Put(player, rune, count));
                changes.Add(Info(0, 21, count, gid));
                shown ??= rune;
            }
            return true;
        }, player);
        if (!crushed)
        {
            await ImpossibleAsync(bench);
            return;
        }
        await player.Connection.SendAsync([.. changes, Dofus2World.WeightOf(player)]);
        await player.Connection.SendAsync(shown is null
            ? new ExchangeCraftResultWithObjectIdMessage { CraftResult = Failed, ObjectGenericId = (uint)bench.Table[0].Item.Gid }
            : new ExchangeCraftResultWithObjectDescMessage { CraftResult = Success, ObjectInfo = Described(shown, runes[shown.Gid]) });
        await ShowResultAsync(player, shown is null ? Failed : Success, shown?.Gid ?? bench.Table[0].Item.Gid);
        await ClearTableAsync(bench);
    }
}
