using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>The cells the areas of the client's tables cover.</summary>
public static class EffectArea
{
    /// <param name="facing">The way from the caster to the target: the shapes that are not the same all round turn with it.</param>
    public static IEnumerable<(int X, int Y)> Cells(AreaShape shape, IReadOnlyList<int> size, Cell target, int facing)
    {
        (int x, int y) ahead = Step(facing);
        foreach ((int far, int aside) in Pattern(shape, size).Distinct())
            yield return (target.X + far * ahead.x - aside * ahead.y, target.Y + far * ahead.y + aside * ahead.x);
    }

    /// <summary>One cell on in one of the four ways a fighter can look.</summary>
    public static (int X, int Y) Step(int facing) => facing switch { 1 => (1, 0), 3 => (0, 1), 5 => (-1, 0), _ => (0, -1) };

    /// <summary>Cells as how far ahead and how far to a side.</summary>
    private static IEnumerable<(int, int)> Pattern(AreaShape shape, IReadOnlyList<int> size)
    {
        int At(int index, int otherwise = 0) => index < size.Count ? size[index] : otherwise;
        int first = At(0), second = At(1, first), low = Math.Min(first, second), high = Math.Max(first, second);
        return shape switch
        {
            AreaShape.Circle => Square(first, first).Where(cell => Far(cell) <= first),
            AreaShape.Ring => Square(high, high).Where(cell => Far(cell) >= low && Far(cell) <= high),
            AreaShape.Cross => Arms(first, size.Count == 4 ? second : first, At(size.Count == 4 ? 2 : 1, first), At(size.Count == 4 ? 3 : 1, first)),
            AreaShape.CrossRing => Arms(high, high, high, high).Where(cell => Far(cell) >= low),
            AreaShape.DiagonalCross => Square(first, first).Where(cell => Math.Abs(cell.Item1) == Math.Abs(cell.Item2)),
            AreaShape.Rectangle => Square(first / 2, second / 2),
            AreaShape.RectangleRing => size.Count == 4
                ? Square(At(2), At(3)).Where(cell => Math.Abs(cell.Item1) >= first || Math.Abs(cell.Item2) >= second)
                : Square(high, high).Where(cell => Math.Max(Math.Abs(cell.Item1), Math.Abs(cell.Item2)) >= low),
            AreaShape.DirectedRectangle => Square(second, first).Where(cell => cell.Item1 >= 0 && cell.Item1 < second),
            AreaShape.T => Arms(second, 0, 0, 0).Concat(Bar(second, first)),
            AreaShape.InvertedT => Arms(second, 0, 0, 0).Concat(Bar(0, first)),
            AreaShape.Cone => Enumerable.Range(0, first).SelectMany(far => Bar(far, far)),
            AreaShape.InvertedCone => Enumerable.Range(0, first).SelectMany(far => Bar(first - 1 - far, far)),
            AreaShape.FreeCells => size.Chunk(2).Where(pair => pair.Length == 2).Select(pair => (pair[0], pair[1])),
            AreaShape.Nothing => [],
            _ => [(0, 0)],
        };
    }

    private static int Far((int, int) cell) => Math.Abs(cell.Item1) + Math.Abs(cell.Item2);

    private static IEnumerable<(int, int)> Square(int far, int aside) =>
        Enumerable.Range(-far, 2 * far + 1).SelectMany(x => Bar(x, aside));

    private static IEnumerable<(int, int)> Bar(int far, int half) => Enumerable.Range(-half, 2 * half + 1).Select(aside => (far, aside));

    private static IEnumerable<(int, int)> Arms(int ahead, int behind, int left, int right) =>
        Enumerable.Range(-behind, behind + ahead + 1).Select(far => (far, 0))
            .Concat(Enumerable.Range(-left, left + right + 1).Select(aside => (0, aside)));
}
