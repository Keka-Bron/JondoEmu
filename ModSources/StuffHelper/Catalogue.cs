using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppCore.DataCenter;
using Il2CppCore.DataCenter.Metadata.Effect;
using Il2CppCore.DataCenter.Metadata.Effect.Instance;
using Il2CppCore.DataCenter.Metadata.Item;
using MelonLoader;
using StuffHelper.Core;

namespace StuffHelper
{
    /// <summary>One line of an item's effects. Sign: what it gives (1), what it takes (-1), or neither (0).</summary>
    internal readonly record struct EffectLine(string Text, int Sign);

    /// <summary>The client's own data: item names, recipes, and what a set gives.</summary>
    internal static class Catalogue
    {
        private const int DamageCategory = 2;

        private static Dictionary<string, (int Gid, int Family)> _wearable;
        // What the encyclopedia lists, by family.
        private static readonly Dictionary<int, List<WearableItem>> _byFamily = new Dictionary<int, List<WearableItem>>();
        // By picture and family; 0 when several items share both.
        private static readonly Dictionary<(int Icon, int Family), int> _byIcon = new Dictionary<(int, int), int>();
        private static readonly Dictionary<int, IReadOnlyList<Ingredient>> _recipes = new Dictionary<int, IReadOnlyList<Ingredient>>();

        public static string NameOf(int gid)
        {
            try { return ItemData.GetItemById(gid)?.name ?? "#" + gid; }
            catch { return "#" + gid; }
        }

        /// <summary>The items that can be worn by their folded name, or null while the client has not loaded them.</summary>
        public static Dictionary<string, (int Gid, int Family)> Wearable()
        {
            if (_wearable != null) return _wearable;
            var items = DataCenterModule.itemsDataRoot?.GetObjects();
            if (items == null || items.Count == 0) return null;

            var families = new Dictionary<int, (int Family, bool Listed)>();
            var found = new Dictionary<string, (int Gid, int Family)>();
            var listed = new HashSet<string>();
            for (int i = 0; i < items.Count; i++)
            {
                try
                {
                    var item = items[i];
                    if (item == null) continue;
                    if (!families.TryGetValue(item.typeId, out var type))
                    {
                        var data = item.GetItemType();
                        families[item.typeId] = type = data == null ? (0, false) : ((int)data.superTypeId, data.isInEncyclopedia);
                    }
                    if (!StuffSlots.IsWorn(type.Family)) continue;
                    string name = Dofusbook.Fold(item.name ?? "");
                    if (name.Length == 0) continue;
                    // Of two with the same name, the one the encyclopedia lists.
                    if (!found.ContainsKey(name) || (type.Listed && !listed.Contains(name))) found[name] = (item.id, type.Family);
                    if (type.Listed && listed.Add(name))
                    {
                        if (!_byFamily.TryGetValue(type.Family, out var family)) _byFamily[type.Family] = family = new List<WearableItem>();
                        family.Add(new WearableItem(item.id, name, item.level));
                    }
                    var picture = (item.iconId, type.Family);
                    _byIcon[picture] = _byIcon.ContainsKey(picture) ? 0 : item.id;
                }
                catch { }
            }
            return _wearable = found;
        }

        /// <summary>The items a slot takes, or null while the client has not loaded them.</summary>
        public static IReadOnlyList<WearableItem> For(int slot)
            => Wearable() == null ? null : _byFamily.TryGetValue(StuffSlots.FamilyOf(slot), out var items) ? items : new List<WearableItem>();

        /// <summary>
        /// The item of one of Huz's sets, or 0: by its name, which is French, else by its picture, so that a client in
        /// another language finds it too.
        /// </summary>
        public static int Find(HuzItem item)
        {
            var wearable = Wearable();
            if (wearable == null) return 0;
            int family = StuffSlots.FamilyOf(item.Slot);
            if (wearable.TryGetValue(Dofusbook.Fold(item.Name), out var named) && named.Family == family) return named.Gid;
            return _byIcon.TryGetValue((item.Icon, family), out int pictured) ? pictured : 0;
        }

        /// <summary>The ingredients of an item, or null when nothing makes it.</summary>
        public static IReadOnlyList<Ingredient> RecipeOf(int gid)
        {
            if (_recipes.TryGetValue(gid, out var known)) return known;
            List<Ingredient> ingredients = null;
            try
            {
                var recipe = DataCenterModule.recipesDataRoot?.GetRecipeByResultId(gid);
                if (recipe != null)
                {
                    ingredients = new List<Ingredient>();
                    for (int i = 0; i < recipe.ingredientIds.Count; i++)
                        ingredients.Add(new Ingredient(recipe.ingredientIds[i], (int)recipe.quantities[i]));
                }
            }
            catch (Exception ex) { MelonLogger.Warning($"[StuffHelper] The recipe of {gid}: {ex.Message}"); }
            return _recipes[gid] = ingredients;
        }

        /// <summary>Whether two of a ring can be worn at once: not when it is of a set.</summary>
        public static bool OnBothHands(int gid) => ItemData.GetItemById(gid)?.itemSetId <= 0;

        public static bool IsWorn(int gid)
        {
            try { return StuffSlots.IsWorn((int)(ItemData.GetItemById(gid)?.GetItemType()?.superTypeId ?? 0)); }
            catch { return false; }
        }

        /// <summary>The item's lines as the client words them, each with its icon and the range of its roll.</summary>
        public static List<EffectLine> EffectsOf(int gid)
        {
            var lines = new List<EffectLine>();
            try
            {
                var effects = ItemData.GetItemById(gid)?.possibleEffects;
                for (int i = 0; effects != null && i < effects.Count; i++)
                {
                    string line = effects[i]?.description;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var effect = EffectData.GetEffectById((long)(int)effects[i].effectId);
                    lines.Add(new EffectLine(line, effect == null || effect.category == DamageCategory ? 0 : Sign(effect)));
                }
            }
            catch (Exception ex) { MelonLogger.Warning($"[StuffHelper] The effects of {gid}: {ex.Message}"); }
            return lines;
        }

        /// <summary>
        /// What the items give together, from their worst rolls to their best, plus the bonuses of the sets they complete:
        /// one line per characteristic, worded by the client, in the client's order.
        /// </summary>
        public static List<EffectLine> TotalsOf(IEnumerable<int> gids)
        {
            var totals = new Dictionary<(int, bool), Total>();
            var sets = new Dictionary<int, int>();
            foreach (int gid in gids)
            {
                try
                {
                    var item = ItemData.GetItemById(gid);
                    if (item == null) continue;
                    Add(totals, item.possibleEffects);
                    int set = item.itemSetId;
                    if (set > 0) sets[set] = sets.TryGetValue(set, out int pieces) ? pieces + 1 : 1;
                }
                catch (Exception ex) { MelonLogger.Warning($"[StuffHelper] The characteristics of {gid}: {ex.Message}"); }
            }
            foreach (var set in sets.Where(set => set.Value > 1))
            {
                try
                {
                    var bonuses = DataCenterModule.itemSetsDataRoot?.GetObjectById(set.Key)?.effects;
                    if (bonuses == null || bonuses.Count == 0) continue;
                    // One piece gives nothing: when the list starts with an empty entry that entry is for one piece,
                    // else the list starts at two.
                    var first = bonuses[0]?.values;
                    int at = set.Value - (first == null || first.Count == 0 ? 1 : 2);
                    Add(totals, bonuses[Math.Min(at, bonuses.Count - 1)]?.values);
                }
                catch (Exception ex) { MelonLogger.Warning($"[StuffHelper] The bonus of set {set.Key}: {ex.Message}"); }
            }

            var lines = new List<(int Order, EffectLine Line)>();
            foreach (var total in totals.Values.Where(total => total.Least != 0 || total.Most != 0))
            {
                try
                {
                    var characteristic = DataCenterModule.characteristicsDataRoot?.GetObjectById(total.Characteristic);
                    if (characteristic == null || string.IsNullOrEmpty(characteristic.name)) continue;
                    lines.Add((characteristic.order, Word(total)));
                }
                catch (Exception ex) { MelonLogger.Warning($"[StuffHelper] The total of {total.Characteristic}: {ex.Message}"); }
            }
            return lines.OrderByDescending(line => line.Line.Sign).ThenBy(line => line.Order).Select(line => line.Line).ToList();
        }

        private sealed class Total
        {
            public int Characteristic, Least, Most;
            // The effects that give and take it, whose words and icon the client has.
            public EffectData Gives, Takes;
        }

        private static int Sign(EffectData effect) => effect.characteristicOperator switch { "+" => 1, "-" => -1, _ => 0 };

        /// <summary>A total as the client writes an item's line. One that only takes is written the other way round.</summary>
        private static EffectLine Word(Total total)
        {
            bool takes = total.Most <= 0 && total.Takes != null;
            var effect = takes ? total.Takes : total.Gives ?? total.Takes;
            int least = takes ? -total.Most : total.Least, most = takes ? -total.Least : total.Most;
            // The client writes one number when there is no second one.
            var roll = new EffectInstanceDice
            {
                effectId = (ActionId)effect.id, diceNum = least, diceSide = most == least ? 0 : most, displayZero = least == 0,
            };
            return new EffectLine(roll.description, takes ? -1 : 1);
        }

        private static void Add(Dictionary<(int, bool), Total> totals, Il2CppSystem.Collections.Generic.List<EffectInstanceData> effects)
        {
            for (int i = 0; effects != null && i < effects.Count; i++)
            {
                var roll = effects[i]?.TryCast<EffectInstanceDice>();
                var effect = roll == null ? null : EffectData.GetEffectById((long)(int)roll.effectId);
                // A weapon's hits are not something it gives its wearer.
                if (effect == null || effect.characteristic <= 0 || effect.category == DamageCategory) continue;
                int least = roll.diceNum, most = Math.Max(roll.diceNum, roll.diceSide);
                int sign = Sign(effect);
                if (sign == 0) continue;
                // A percentage of something is not to be added to points of it.
                var key = (effect.characteristic, effect.isInPercent);
                if (!totals.TryGetValue(key, out var total)) totals[key] = total = new Total { Characteristic = effect.characteristic };
                total.Least += sign > 0 ? least : -most;
                total.Most += sign > 0 ? most : -least;
                if (sign > 0) total.Gives ??= effect;
                else total.Takes ??= effect;
            }
        }
    }
}
