using System;
using System.Collections.Generic;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.07 client's line of sight, step for step (LosDetector and Dofus1Line). It is not the later clients' line:
/// a stricter one refuses casts this client offers, and a laxer one lets monsters hit through what it draws as cover.
/// </summary>
internal static class Dofus2Sight
{
    /// <summary>
    /// Every cell of the line must let sight through, the target's included, and nobody may stand on one before the
    /// target. A point outside the map closes nothing.
    /// </summary>
    public static bool Clear(int from, int to, Func<int, bool> open, Func<int, bool> taken)
    {
        if (from == to) return true;
        var line = Line(Dofus2Maps.Point(from), Dofus2Maps.Point(to));
        if (line.Count == 0 || line[^1] != Dofus2Maps.Point(to)) return false;
        for (int i = 0; i < line.Count; i++)
        {
            int cell = Dofus2Maps.CellAt(line[i].X, line[i].Y);
            if (cell < 0) continue;
            if (!open(cell)) return false;
            if (i > 0 && Dofus2Maps.CellAt(line[i - 1].X, line[i - 1].Y) is >= 0 and var before && taken(before)) return false;
        }
        return true;
    }

    /// <summary>The points the line goes through, the target last and the start left out; two in one step where it runs between two cells.</summary>
    internal static List<(int X, int Y)> Line((int X, int Y) from, (int X, int Y) to)
    {
        var line = new List<(int X, int Y)>();
        double x = from.X + 0.5, y = from.Y + 0.5;
        int wide = Math.Abs(from.X - to.X), high = Math.Abs(from.Y - to.Y), steps = Math.Max(wide, high);
        double stepX = to.X > from.X ? 1 : -1, stepY = to.Y > from.Y ? 1 : -1;
        if (wide > high) stepY = Slope(to.Y > from.Y, high, steps);
        else if (high > wide) stepX = Slope(to.X > from.X, wide, steps);
        for (int i = 0; i < steps; i++)
        {
            if (wide > high)
                foreach (int row in Crossed(y, stepY, steps)) line.Add(((int)Math.Floor(x + stepX), row));
            else if (high > wide)
                foreach (int column in Crossed(x, stepX, steps)) line.Add((column, (int)Math.Floor(y + stepY)));
            else line.Add(((int)Math.Floor(x + stepX), (int)Math.Floor(y + stepY)));
            x = (x * 100 + stepX * 100) / 100;
            y = (y * 100 + stepY * 100) / 100;
        }
        return line;
    }

    private static double Slope(bool up, int across, int steps) =>
        Math.Ceiling((up ? (double)across / steps : -(double)across / steps) * 100) / 100;

    /// <summary>The cells the line touches on its short axis during one step of the long one: one, or two when it runs well inside both.</summary>
    private static int[] Crossed(double at, double step, int steps)
    {
        int low = (int)(3 + steps / 2.0), high = (int)(97 - steps / 2.0);
        double start = Math.Ceiling(at * 100 + step * 50) / 100, end = Math.Floor(at * 100 + step * 150) / 100;
        double past = Math.Floor(Math.Abs(Math.Floor(start) * 100 - start * 100)) / 100;
        double left = Math.Ceiling(Math.Abs(Math.Ceiling(end) * 100 - end * 100)) / 100;
        double floor = Math.Floor(at + step), ceiling = Math.Ceiling(at + step);
        if (Math.Floor(start) == Math.Floor(end))
        {
            bool other = start == floor && end < floor || end == floor && start < floor;
            return [(int)(other ? ceiling : floor)];
        }
        if (Math.Ceiling(start) == Math.Ceiling(end))
        {
            bool other = start == ceiling && end < ceiling || end == ceiling && start < ceiling;
            return [(int)(other ? floor : ceiling)];
        }
        if ((int)(past * 100) <= low) return [(int)Math.Floor(end)];
        if ((int)(left * 100) >= high) return [(int)Math.Floor(start)];
        return [(int)Math.Floor(start), (int)Math.Floor(end)];
    }
}
