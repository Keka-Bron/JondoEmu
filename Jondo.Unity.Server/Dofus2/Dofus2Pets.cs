using System.Collections;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Pets and their food. What each eats is the 2.7.6 client's own list (Pets.d2o); how it grows is the shared rule and
/// table (<see cref="Pets"/>), which no 2.7.6 file has.
/// </summary>
internal static class Dofus2Pets
{
    private const int PetSuperType = 12, RefusedFood = 8, NewbornLife = 10;

    /// <summary>The pet row whose food every pet eats.</summary>
    private const int Everybody = -1;

    private static Dictionary<int, (HashSet<int> Items, HashSet<int> Types)> _food = [];

    public static void Open(string clientFolder)
    {
        static HashSet<int> Ints(object? list) => (list as IList)?.Cast<object>().Select(Convert.ToInt32).ToHashSet() ?? [];
        _food = D2oFile.Open(Path.Combine(clientFolder, "data", "common", "Pets.d2o")).ReadAll()
            .ToDictionary(p => Convert.ToInt32(p["id"]), p => (Ints(p["foodItems"]), Ints(p["foodTypes"])));
    }

    public static bool IsPet(Dofus2Item item) => Dofus2Items.Template(item.Gid)?.SuperType == PetSuperType;

    /// <summary>Whether an effect of a pet that grows comes from its meals: any characteristic, and whatever its row of the shared table raises.</summary>
    public static bool Grows(int gid, int effect) => Pets.IsPet(gid) && (Dofus2Stats.IsCharacteristic(effect)
        || (effect is not (Pets.Level or Pets.Experience)
            && Pets.Fed(gid, Pets.Fresh(gid), Pets.ExperienceAt(Pets.TopLevel), out _, out _).Any(e => e.Effect == effect)));

    /// <summary>The state of a new pet, on top of what its template gives.</summary>
    public static void Born(int gid, List<(int EffectId, int Value)> effects)
    {
        effects.Add((Dofus2ItemEffects.LifePoints, NewbornLife));
        effects.Add((Dofus2ItemEffects.Corpulence, 0));
        effects.Add((Dofus2ItemEffects.LastFood, 0));
        effects.Add((Dofus2ItemEffects.LastMeal, Dofus2ItemEffects.Now()));
        if (!Pets.IsPet(gid)) return;
        // One that grows starts from nothing: what its template shows is where it gets to.
        effects.RemoveAll(e => Grows(gid, e.EffectId));
        effects.AddRange(Pets.Fresh(gid).Select(e => (e.Effect, (int)e.Value)));
    }

    // ----- improvement ----------------------------------------------------------------------------------------

    /// <summary>
    /// How much more an improved pet gives: the one pet the client's data has in both states gives 10 % more improved
    /// (6604: 20 prospecting and 200 initiative; 11104: 22 and 220).
    /// </summary>
    private const int ImprovedPercent = 110;

    /// <summary>An improvement potion on the pet it is for, the worn one first: once in its life. Null when there is none.</summary>
    public static Dofus2Item? Improve(Dofus2Player player, int potion, List<NetworkMessage>? messages = null)
    {
        var pet = player.Inventory.OrderBy(i => i.Position == Dofus2Items.Bag).FirstOrDefault(i =>
            Dofus2ItemNames.IsPetOf(i.Gid, potion) && Dofus2ItemEffects.Get(i, Dofus2ItemEffects.Improved) == 0);
        if (pet is null) return null;
        pet = Dofus2Items.Single(player.Character.Id, player.Inventory, pet, messages);
        if (Pets.IsPet(pet.Gid))
        {
            var better = Better(pet.Gid, Shared(pet), Pets.ExperienceOf(Shared(pet)));
            pet.Effects.Clear();
            pet.Effects.AddRange(better.Select(e => (e.Effect, (int)e.Value)));
        }
        else
        {
            for (int i = 0; i < pet.Effects.Count; i++)
                if (Dofus2Stats.IsCharacteristic(pet.Effects[i].EffectId))
                    pet.Effects[i] = (pet.Effects[i].EffectId, pet.Effects[i].Value * ImprovedPercent / 100);
        }
        Dofus2ItemEffects.Set(pet, Dofus2ItemEffects.Improved, 1);
        Dofus2Items.Update(pet);
        return pet;
    }

    private static List<Equipment.ItemEffect> Shared(Dofus2Item pet) =>
        pet.Effects.Select(e => new Equipment.ItemEffect(e.EffectId, e.Value, 0, 0)).ToList();

    /// <summary>An improved pet at so much experience: what it would have by then, raised.</summary>
    private static List<Equipment.ItemEffect> Better(int gid, List<Equipment.ItemEffect> effects, long experience) =>
        [.. effects.Where(e => !Grows(gid, e.Effect) && e.Effect is not (Pets.Level or Pets.Experience)),
         .. Pets.Fed(gid, Pets.Fresh(gid), experience, out _, out _).Select(e =>
             Grows(gid, e.Effect) ? new Equipment.ItemEffect(e.Effect, e.Value * ImprovedPercent / 100, 0, 0) : e)];

    // ----- food -----------------------------------------------------------------------------------------------

    /// <summary>The most units of a food in one meal.</summary>
    private const int MostPerMeal = 50;

    public static bool Eats(int pet, int food) => _food.TryGetValue(pet, out var own)
        && (own.Items.Contains(food) || own.Types.Contains(Dofus2Items.Template(food)?.TypeId ?? -1)
            || (_food.TryGetValue(Everybody, out var common) && common.Items.Contains(food)));

    public static async Task FeedAsync(Dofus2Player player, Dofus2Item pet, Dofus2Item food, int quantity)
    {
        if (food.Position != Dofus2Items.Bag || quantity <= 0 || !Eats(pet.Gid, food.Gid))
        {
            await player.Connection.SendAsync(new ObjectErrorMessage { Reason = RefusedFood });
            return;
        }
        quantity = Math.Min(Math.Min(quantity, food.Quantity), MostPerMeal);
        var effects = Shared(pet);
        if (Pets.IsPet(pet.Gid))
        {
            if (Pets.LevelOf(effects) >= Pets.TopLevel)
            {
                await player.Connection.SendAsync(Dofus2Belongings.Line(0, 26));
                return;
            }
            // Food it likes always counts for something, even one the shared table has no worth for.
            long gained = Math.Max(quantity, (long)Pets.ExperienceOfFood(food.Gid, quantity));
            effects = Dofus2ItemEffects.Get(pet, Dofus2ItemEffects.Improved) == 0
                ? Pets.Fed(pet.Gid, effects, gained, out _, out _)
                : Better(pet.Gid, effects, Pets.ExperienceOf(effects) + gained);
        }
        // The meal is for one of a stack of newborns, not for all of them.
        var messages = new List<NetworkMessage>();
        int gid = food.Gid;
        Dofus2Ledger.Together(() =>
        {
            var one = Dofus2Items.Single(player.Character.Id, player.Inventory, pet, messages);
            one.Effects.Clear();
            one.Effects.AddRange(effects.Select(e => (e.Effect, (int)e.Value)));
            Dofus2ItemEffects.Set(one, Dofus2ItemEffects.LastFood, gid);
            Dofus2ItemEffects.Set(one, Dofus2ItemEffects.LastMeal, Dofus2ItemEffects.Now());
            Dofus2ItemEffects.Set(one, Dofus2ItemEffects.Corpulence, 0);
            Dofus2Items.Update(one);
            messages.Add(new ObjectModifiedMessage { Object = one.ToObjectItem() });
            Dofus2Inventory.Take(player, food, quantity, messages);
        }, player);
        messages.Add(Dofus2Belongings.Line(0, 353, quantity, gid));
        messages.Add(Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        messages.Add(Dofus2World.WeightOf(player));
        messages.AddRange(Dofus2ShortcutBars.Follow(player));
        await player.Connection.SendAsync([.. messages]);
    }
}
