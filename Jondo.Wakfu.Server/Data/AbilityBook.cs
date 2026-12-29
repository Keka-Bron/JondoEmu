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

    /// <summary>
    /// What stays of those points at a level that gives fewer: in each kind the characteristic with most of them is kept first, as far
    /// as they go, and then the next one. The client only says that they are copied; which ones are left out is what players ask for.
    /// </summary>
    public IReadOnlyDictionary<int, int> Within(IReadOnlyDictionary<int, int> points, int level)
    {
        Dictionary<int, int> kept = [];
        foreach (AbilityCategory category in Categories)
        {
            int left = category.PointsAt(level);
            foreach (int id in category.Abilities.Where(Abilities.ContainsKey).OrderByDescending(id => points.GetValueOrDefault(id)))
                if (Math.Min(left, Abilities[id].Max is > 0 and var most ? Math.Min(most, points.GetValueOrDefault(id)) : points.GetValueOrDefault(id)) is > 0 and var some)
                {
                    kept[id] = some;
                    left -= some;
                }
        }

        return kept;
    }

    /// <summary>Whether those points can be put so at a level.</summary>
    public bool Allows(IReadOnlyDictionary<int, int> points, int level) =>
        points.All(each => Abilities.TryGetValue(each.Key, out Ability? ability) && each.Value >= 0 && (ability.Max == 0 || each.Value <= ability.Max))
        && Categories.All(category =>
            points.Where(each => Abilities[each.Key].Category == category.Id).Sum(each => each.Value) <= category.PointsAt(level));
}
