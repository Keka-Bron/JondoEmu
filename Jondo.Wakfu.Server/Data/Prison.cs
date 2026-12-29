using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Data;

/// <summary>The prison of a nation: a world with a door between its cells and those who visit, and what there is to do in them.</summary>
/// <param name="Container">Where the prisoners leave what they have broken.</param>
/// <param name="Grating">What a prisoner can file through.</param>
/// <param name="Cell">The side of the door where one is shut up.</param>
/// <param name="Outside">And the other one.</param>
/// <param name="WayOut">The teleporter that takes the visitors back to the city.</param>
public sealed record Prison(int Nation, long World, WorldElement Door, WorldElement Container, WorldElement Grating, Place Cell, Place Outside, int WayOut)
{
    /// <summary>The worlds that the client calls the prison of each nation.</summary>
    private static readonly IReadOnlyDictionary<int, long> _worlds = new Dictionary<int, long> { [30] = 1225, [31] = 1226, [32] = 1227, [33] = 1228 };

    /// <summary>What each thing is made with, by the client's table of those that do something.</summary>
    private const string ADoor = "887", AContainer = "889", AGrating = "1395";

    public static long WorldOf(int nation) => _worlds.GetValueOrDefault(nation, -1);

    public static bool IsOne(long world) => _worlds.Values.Contains(world);

    public static IReadOnlyList<Prison> All(WorldElements elements, WorldMaps maps) => [.. _worlds.Select(each => Of(each.Key, each.Value, elements, maps)).OfType<Prison>()];

    private static Prison? Of(int nation, long world, WorldElements elements, WorldMaps maps)
    {
        var all = elements.Of(world).Values;
        WorldElement? Made(string with) => all.FirstOrDefault(each => each.Kind == ElementKind.Activable && each.Parameter == with);
        if (Made(ADoor) is not { } door || Made(AContainer) is not { } container || Made(AGrating) is not { } grating
            || !int.TryParse(all.FirstOrDefault(each => each.Kind == ElementKind.Teleporter)?.Parameter, out int wayOut))
            return null;
        // The door fills its cell, with floor on both sides of it: that of the container is the one of the prisoners.
        Place[] sides = [.. new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.Select(step => new Place(world, door.X + step.Item1, door.Y + step.Item2, door.Altitude)).Where(maps.CanStand)
            .OrderBy(cell => Math.Abs(cell.X - container.X) + Math.Abs(cell.Y - container.Y))];
        return sides.Length < 2 ? null : new Prison(nation, world, door, container, grating, sides[0], sides[^1], wayOut);
    }
}
