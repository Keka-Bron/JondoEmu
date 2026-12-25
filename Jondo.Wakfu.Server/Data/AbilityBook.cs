namespace Jondo.Wakfu.Server.Data;

/// <summary>The characteristics a character puts its points in, and how many points there are of each kind.</summary>
public sealed class AbilityBook(string clientFolder)
{
    private readonly Lazy<IReadOnlyDictionary<int, Ability>> _abilities = new(() =>
        GameTable.Open(clientFolder, TableId.Ability).Rows(Ability.Read, whole: true).ToDictionary(ability => ability.Id));
    private readonly Lazy<IReadOnlyList<AbilityCategory>> _categories = new(() =>
        [.. GameTable.Open(clientFolder, TableId.AbilityCategory).Rows(AbilityCategory.Read, whole: true)]);

    public IReadOnlyDictionary<int, Ability> Abilities => _abilities.Value;
    public IReadOnlyList<AbilityCategory> Categories => _categories.Value;

    /// <summary>Whether those points can be put so at a level.</summary>
    public bool Allows(IReadOnlyDictionary<int, int> points, int level) =>
        points.All(each => Abilities.TryGetValue(each.Key, out Ability? ability) && each.Value >= 0 && (ability.Max == 0 || each.Value <= ability.Max))
        && Categories.All(category =>
            points.Where(each => Abilities[each.Key].Category == category.Id).Sum(each => each.Value) <= category.PointsAt(level));
}
