namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// In which order they play. The client works it out by itself and takes no other, so this follows its rules: the
/// sides take turns, first the one with more initiative on average, and each sends its fastest first.
/// </summary>
public static class TurnOrder
{
    public static List<Fighter> Of(int fight, IReadOnlyList<Fighter> all)
    {
        List<Fighter> fighters = [.. all.Where(each => !each.Has(FightProperty.HasNoTurns))];
        Queue<Fighter>[] sides =
        [
            .. Enumerable.Range(0, 2).Select(team => new Queue<Fighter>(fighters.Where(each => each.Team == team)
                .OrderByDescending(each => each.Who.Initiative).ThenByDescending(each => each.Who.Level)
                .ThenBy(each => Lot(fight, each)).ThenBy(each => each.Id))),
        ];
        int first = Average(sides[0]), second = Average(sides[1]);
        int next = first != second ? (first > second ? 0 : 1) : (fight % 2 != 0 ? 0 : 1);
        List<Fighter> order = [];
        for (; order.Count < fighters.Count; next = 1 - next)
            if (sides[next].TryDequeue(out Fighter? fighter))
                order.Add(fighter);
        return order;
    }

    private static int Average(Queue<Fighter> side) => side.Count == 0 ? 0 : side.Sum(each => each.Who.Initiative) / side.Count;

    /// <summary>What decides between equals: a number that looks drawn but is the same for everybody.</summary>
    private static int Lot(int fight, Fighter fighter)
    {
        int seed = (int)((fighter.Id + fight + fighter.Who.Initiative) & 0xFFFF);
        int square = unchecked(seed * seed);
        return (square & 0xFF) ^ ((square >> 16) & 0xFF00);
    }
}
