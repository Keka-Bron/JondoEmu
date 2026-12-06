using System.Text.Json.Nodes;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.ServerMods;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Mods;

/// <summary><see cref="IItemWorld"/> over <see cref="Forgemagic"/>, <see cref="Equipment"/> and <see cref="RecipeManager"/>.</summary>
internal sealed class ItemWorld : IItemWorld
{
    private IReadOnlyList<RuneInfo>? _runes;
    // Templates are static data: the binding check reads the world base once per item.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> _tradable = new();

    public ItemTemplate? Template(int itemId)
    {
        var template = Forgemagic.TemplateOf(itemId);
        if (template == null) return null;
        return new ItemTemplate(template.Gid, template.Type, template.Level, Forgemagic.Stacks(template), template.Lines.Select(line =>
        {
            var info = Forgemagic.InfoOf(line.Effect);
            return new ItemTemplateLine(line.Effect, line.Min, line.Max, line.Value, info.Weight, info.IsMalus, info.IsWeaponDamage);
        }).ToArray());
    }

    // Same binding rule as a marketplace listing (MarketplaceWorld.Prepare): template effects, character or account link, exchange delay.
    public bool Tradable(int itemId) => _tradable.GetOrAdd(itemId, static id =>
    {
        if (!DatabaseManager.TryGetItemTemplateEffects(id, out var effects) || effects is not { Length: > 0 }) return true;
        var parsed = Equipment.ParseEffects(effects);
        return !(ItemBinding.CharacterOnly(parsed) || ItemBinding.BlocksTransfer(parsed, DateTimeOffset.UtcNow));
    });

    public string Roll(int itemId, int seed)
    {
        var template = Forgemagic.TemplateOf(itemId) ?? throw new ArgumentException($"Unknown item {itemId}.", nameof(itemId));
        return Forgemagic.Serialize(Forgemagic.Roll(template, new Random(seed)));
    }

    public ItemGrowth? Growth(int itemId)
    {
        if (Pets.IsPet(itemId)) return new ItemGrowth(0, Pets.TopLevel);
        if (Rides.IsRide(itemId)) return new ItemGrowth(1, Breeding.MaxLevel);
        return null;
    }

    public string Grown(int itemId, int level, int seed)
    {
        var growth = Growth(itemId) ?? throw new ArgumentException($"Item {itemId} is neither a pet nor a ride.", nameof(itemId));
        if (level < growth.MinLevel || level > growth.MaxLevel)
            throw new ArgumentOutOfRangeException(nameof(level), $"Item {itemId} grows from level {growth.MinLevel} to {growth.MaxLevel}.");
        if (Pets.IsPet(itemId))
        {
            var fresh = Pets.Fresh(itemId);
            return Forgemagic.Serialize(level == growth.MinLevel ? fresh : Pets.Fed(itemId, fresh, Pets.ExperienceAt(level), out _, out _));
        }
        var ride = Rides.Fresh(itemId, new Random(seed));
        return Forgemagic.Serialize(level == growth.MinLevel ? ride : Rides.WithExperience(itemId, ride, Breeding.ExperienceAt(level)));
    }

    public string Signed(string effects, string name)
    {
        string trimmed = name?.Trim() ?? "";
        if (trimmed.Length is < 1 or > 40) throw new ArgumentException("A signature is a name of 1 to 40 characters.", nameof(name));
        return Forgemagic.Serialize(Forgemagic.Signed(Equipment.ParseEffects(effects), Forgemagic.CraftedBy, trimmed));
    }

    public string Hunting(int itemId, string effects)
    {
        var template = Forgemagic.TemplateOf(itemId) ?? throw new ArgumentException($"Unknown item {itemId}.", nameof(itemId));
        if (!template.Lines.Any(line => Forgemagic.InfoOf(line.Effect).IsWeaponDamage))
            throw new ArgumentException($"Item {itemId} deals no weapon damage: only a weapon can be a hunting weapon.", nameof(itemId));
        var parsed = Equipment.ParseEffects(effects).ToList();
        if (parsed.All(e => e.Effect != PlayerCriteria.HuntingWeaponEffect))
            parsed.Add(new Equipment.ItemEffect(PlayerCriteria.HuntingWeaponEffect, 0, 0, 0));
        return Forgemagic.Serialize(parsed);
    }

    /// <summary>Damage effects a smithmagic potion can turn neutral damage into: water, earth, air, fire.</summary>
    private static readonly int[] ElementalDamage = { 96, 97, 98, 99 };
    private const int NeutralDamage = 100;

    public string ElementChanged(int itemId, string effects, int damageEffect, int percent)
    {
        var template = Forgemagic.TemplateOf(itemId) ?? throw new ArgumentException($"Unknown item {itemId}.", nameof(itemId));
        if (!ElementalDamage.Contains(damageEffect)) throw new ArgumentOutOfRangeException(nameof(damageEffect), "Water (96), earth (97), air (98) or fire (99) damage.");
        if (percent is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(percent), "A potion keeps 1 to 100 % of the damage.");
        if (!template.Lines.Any(line => line.Effect == NeutralDamage && Forgemagic.InfoOf(line.Effect).IsWeaponDamage))
            throw new ArgumentException($"Item {itemId} deals no neutral weapon damage.", nameof(itemId));
        static long Kept(long damage, int percent) => Math.Max(1, damage * percent / 100);
        var parsed = Equipment.ParseEffects(effects).Select(e => e.Effect != NeutralDamage ? e
            // A range [100, 0, min, max] keeps its shape; a fixed damage [100, value, 0, 0] too.
            : e.DiceNum > 0 || e.DiceSide > 0
                ? new Equipment.ItemEffect(damageEffect, e.Value, Kept(e.DiceNum, percent), Math.Max(Kept(e.DiceNum, percent), Kept(e.DiceSide, percent)), e.Text)
                : new Equipment.ItemEffect(damageEffect, Kept(e.Value, percent), 0, 0, e.Text)).ToList();
        return Forgemagic.Serialize(parsed);
    }

    public string Forge(int itemId, int seed, IReadOnlyDictionary<int, int> values, IReadOnlySet<int> overEffects, IReadOnlyDictionary<int, int> addedEffects)
    {
        var template = Forgemagic.TemplateOf(itemId) ?? throw new ArgumentException($"Unknown item {itemId}.", nameof(itemId));
        var nodes = JsonNode.Parse(Forgemagic.Serialize(Forgemagic.Roll(template, new Random(seed))))?.AsArray()
            ?? throw new InvalidOperationException("The natural roll could not be read.");
        foreach (var (effect, value) in values)
        {
            var lines = template.Lines.Where(l => l.Effect == effect).ToArray();
            if (lines.Length != 1) throw new ArgumentException(lines.Length == 0 ? $"Effect {effect} is not on item {itemId}." : $"Effect {effect} is on several lines of item {itemId}.");
            var info = Forgemagic.InfoOf(effect);
            bool over = overEffects.Contains(effect);
            if (info.Weight == 0 || info.IsWeaponDamage || value < 0 || (!over && value > lines[0].Max) || (over && value <= lines[0].Max))
                throw new ArgumentException($"Effect {effect} at {value} breaks the forgemagic limits of item {itemId}.");
            var row = nodes.Select(n => n?.AsArray()).SingleOrDefault(n => n != null && n[0]!.GetValue<int>() == effect)
                ?? throw new InvalidOperationException($"The natural roll of item {itemId} has no effect {effect}.");
            if (row.Count != 4 || row[2]!.GetValue<long>() != 0 || row[3]!.GetValue<long>() != 0)
                throw new ArgumentException($"Effect {effect} of item {itemId} is a compound effect.");
            row[1] = value;
        }
        foreach (var (effect, value) in addedEffects)
        {
            var info = Forgemagic.InfoOf(effect);
            if (template.Lines.Any(l => l.Effect == effect) || nodes.Any(n => n is JsonArray a && a[0]!.GetValue<int>() == effect) ||
                info.Weight <= 0 || info.IsWeaponDamage || info.IsMalus || value <= 0)
                throw new ArgumentException($"Effect {effect} at {value} cannot be added to item {itemId}.");
            nodes.Add(new JsonArray(effect, value, 0, 0));
        }
        return Forgemagic.Serialize(Equipment.ParseEffects(nodes.ToJsonString()));
    }

    public IReadOnlyList<ItemRecipe> Recipes()
        => RecipeManager.All.Select(r => new ItemRecipe(r.ResultId, r.Ingredients.Select(i => new ItemRecipePart(i.ItemId, i.Quantity)).ToArray())).ToArray();

    public IReadOnlyList<RuneInfo> Runes()
    {
        if (_runes != null) return _runes;
        var runes = new List<RuneInfo>();
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id FROM ItemTemplates WHERE Type = $type;";
        command.Parameters.AddWithValue("$type", Forgemagic.RuneType);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            if (Forgemagic.RuneOf(reader.GetInt32(0)) is { } rune) runes.Add(new RuneInfo(rune.Gid, rune.Effect, rune.Points, rune.Weight));
        return _runes = runes;
    }
}
