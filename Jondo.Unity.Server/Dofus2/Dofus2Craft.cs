using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The recipes: what the ingredients on the bench make, once or many times over.</summary>
internal sealed partial class Dofus2Jobs
{
    /// <summary>CraftResultEnum.</summary>
    private const uint Impossible = 0, Failed = 1, Success = 2, Neutral = 3;

    /// <summary>ExchangeReplayStopReasonEnum.</summary>
    private const int StoppedAtTheEnd = 1, StoppedByUser = 2, StoppedMissing = 3, StoppedImpossible = 4;

    /// <summary>Between two objects of a series: enough to see each one and to stop.</summary>
    private static readonly TimeSpan BetweenCrafts = TimeSpan.FromMilliseconds(500);

    /// <summary>The object a recipe makes, with its effects rolled: an equipment also gets those the server does not count yet.</summary>
    internal static Dofus2Item Craft(int gid, string? signature, Random dice)
    {
        var template = Dofus2Items.Template(gid)!;
        bool equipment = Dofus2Items.SlotsFor(gid).Length > 0;
        var effects = template.Effects
            .Where(e => Dofus2Stats.IsCharacteristic(e.EffectId) || equipment && IsRolled(e.EffectId))
            .Select(e => (e.EffectId, dice.Next(e.Min, e.Max + 1))).ToList();
        if (signature is not null) effects.Add((Forgemagic.CraftedBy, Dofus2JobStore.SignatureOf(signature)));
        return new Dofus2Item { Gid = gid, Quantity = 1, Effects = effects };
    }

    private static bool IsRolled(int effect) => Forgemagic.WeightOf(effect) != 0 && !Forgemagic.InfoOf(effect).IsWeaponDamage;

    /// <summary>The bubble over a crafter that everybody on the map sees.</summary>
    private static Task ShowResultAsync(Dofus2Player crafter, uint result, int gid) =>
        Dofus2World.BroadcastAsync(crafter.MapId, new ExchangeCraftInformationObjectMessage
        {
            CraftResult = result, ObjectGenericId = (uint)gid, PlayerId = (uint)crafter.ActorId,
        });

    private static async Task CraftAsync(Bench bench)
    {
        var (crafter, skill) = (bench.Crafter, bench.Skill);
        var signature = bench.Table.FirstOrDefault(s => IsSignature(s.Item));
        var ingredients = bench.Table.Where(s => s != signature).GroupBy(s => s.Item.Gid).ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));
        int wanted = Math.Max(1, bench.Count);
        bool series = wanted > 1;
        if (Dofus2JobData.RecipeFor(skill, ingredients) is not { } recipe || !Dofus2Items.Exists(recipe.Result) || ingredients.Count > bench.Slots)
        {
            await bench.SendAsync(new ExchangeCraftResultMessage { CraftResult = Impossible });
            if (series) await bench.SendAsync(new ExchangeItemAutoCraftStopedMessage { Reason = StoppedImpossible });
            await ShowResultAsync(crafter, Impossible, 0);
            return;
        }

        int reason = StoppedAtTheEnd, made = 0, tried = 0;
        while (tried < wanted)
        {
            if (tried > 0) await Task.Delay(BetweenCrafts);
            if (bench.StopAsked || !StillOpen(bench))
            {
                reason = StoppedByUser;
                break;
            }
            // Two stakes may be two halves of what one owner has: each must still be in his bag.
            if (bench.Table.Any(s => !s.Holds()))
            {
                reason = StoppedMissing;
                break;
            }
            if (Overloads(bench, recipe.Result))
            {
                await bench.Beneficiary.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = BagOverloaded });
                reason = StoppedImpossible;
                break;
            }
            // The price is paid as it is earned, so leaving halfway does not save it.
            if (tried++ == 0) await PayAsync(bench, bench.Always, false);
            // The payment may have been part of a stack that also lies on the table, and it took its time to send.
            if (bench.Table.Any(s => !s.Holds()))
            {
                tried--;
                reason = StoppedMissing;
                break;
            }
            if (await CraftOneAsync(bench, recipe, signature is not null) is not { } success)
            {
                tried--;
                reason = StoppedMissing;
                break;
            }
            if (success && made++ == 0) await PayAsync(bench, bench.OnSuccess, true);
            if (series) await bench.SendAsync(new ExchangeItemAutoCraftRemainingMessage { Count = (uint)(wanted - tried) });
        }
        Dofus2Log.Info(Tag, $"character {crafter.Character.Id}: {made}/{tried} of item {recipe.Result} with skill {skill.Id}");
        if (!StillOpen(bench)) return;
        // Only now: an object that leaves the table takes the client out of its series.
        if (series || tried == 0) await bench.SendAsync(new ExchangeItemAutoCraftStopedMessage { Reason = reason });
        await ClearTableAsync(bench);
    }

    private static bool Overloads(Bench bench, int result)
    {
        var to = bench.Beneficiary;
        int used = bench.Table.Where(s => s.Owner == to).Sum(s => (Dofus2Items.Template(s.Item.Gid)?.Weight ?? 0) * s.Quantity);
        return Dofus2Items.Weight(to.Inventory) - used + (Dofus2Items.Template(result)?.Weight ?? 0) > to.WeightMax;
    }

    /// <summary>One try: whether it came out, or null when what lies on the table is no longer there.</summary>
    private static async Task<bool?> CraftOneAsync(Bench bench, Dofus2Recipe recipe, bool signed)
    {
        var (crafter, skill) = (bench.Crafter, bench.Skill);
        int slots = recipe.Ingredients.Count, level = LevelOf(crafter, skill.Job);
        bool success = skill.IsForAll || Random.Shared.Next(100) < Dofus2JobData.Chance(level, slots);
        var changes = bench.Both.ToDictionary(p => p, _ => new List<NetworkMessage>());
        var result = Dofus2Ledger.Together<NetworkMessage?>(() =>
        {
            if (bench.Table.Any(s => !s.Holds())) return null;
            foreach (var stake in bench.Table) changes[stake.Owner].Add(Consume(stake.Owner, stake.Item, stake.Quantity));
            if (!success) return new ExchangeCraftResultWithObjectIdMessage { CraftResult = Failed, ObjectGenericId = (uint)recipe.Result };
            var item = Craft(recipe.Result, signed ? crafter.Character.Name : null, Random.Shared);
            changes[bench.Beneficiary].Add(Put(bench.Beneficiary, item, 1));
            return new ExchangeCraftResultWithObjectDescMessage { CraftResult = Success, ObjectInfo = Described(item) };
        }, [.. bench.Both]);
        if (result is null) return null;
        foreach (var (player, messages) in changes)
            await player.Connection.SendAsync([.. messages, Dofus2World.WeightOf(player), result]);
        await ShowResultAsync(crafter, success ? Success : Failed, recipe.Result);
        if (success) await Dofus2QuestWatch.CraftedAsync(crafter, recipe.Result, 1);
        if (success && !skill.IsForAll) await GainAsync(crafter, skill.Job, Dofus2JobData.CraftExperience(level, slots));
        return success;
    }

    private static async Task ClearTableAsync(Bench bench)
    {
        var table = bench.Table.ToList();
        bench.Table.Clear();
        foreach (var stake in table)
            await bench.SendAsync(stake.Owner, remote => new ExchangeObjectRemovedMessage { Remote = remote, ObjectUID = (uint)stake.Item.Uid });
    }
}
