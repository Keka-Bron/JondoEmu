using System.Text.Json.Nodes;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.ServerMods;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Mods;

/// <summary><see cref="IItemWorld"/> over <see cref="Forgemagic"/>, <see cref="Equipment"/> and <see cref="RecipeManager"/>.</summary>
internal sealed class ItemWorld : IItemWorld
{
    private IReadOnlyList<RuneInfo>? _runes;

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

    public string Roll(int itemId, int seed)
    {
        var template = Forgemagic.TemplateOf(itemId) ?? throw new ArgumentException($"Unknown item {itemId}.", nameof(itemId));
        return Forgemagic.Serialize(Forgemagic.Roll(template, new Random(seed)));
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
