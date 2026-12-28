using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// Whether one sees a cell from another. A ray goes from the eyes to the foot of the target, and to its head when that
/// one is stopped, through every cell it touches; the ground in its way stops it, and so does whoever stands there.
/// It has to be exactly what the client does, which shows the player where it can cast.
/// </summary>
/// <param name="floors">All the floors of a cell; none when nothing can be seen through it.</param>
/// <param name="isTaken">Whether somebody that is seen stands in a cell.</param>
public sealed class Sight(Func<int, int, IReadOnlyList<Ground>> floors, Func<int, int, bool> isTaken)
{
    /// <summary>How tall somebody is, and how high its eyes are.</summary>
    private const int Tall = 6, Eyes = 4;

    /// <summary>How high the eyes of somebody are by how tall it is, and up to where it is seen: never less than anybody.</summary>
    internal static int EyesAt(int height) => (int)(height * 0.8f);
    internal static int SeenUpTo(int height) => Math.Max(EyesAt(height), Tall);

    public bool IsClear(Cell from, Cell to, int eyes = Eyes, int tall = Tall) => from == to
        || Reaches((from.X, from.Y, from.Altitude + eyes), (to.X, to.Y, to.Altitude)) || Reaches((from.X, from.Y, from.Altitude + eyes), (to.X, to.Y, to.Altitude + tall));

    private bool Reaches((int X, int Y, int Z) from, (int X, int Y, int Z) to)
    {
        var ray = new Ray(this, from, to);
        int far = Math.Abs(to.X - from.X), wide = Math.Abs(to.Y - from.Y), high = Math.Abs(to.Z - from.Z);
        (int X, int Y, int Z) alongX = (Math.Sign(to.X - from.X), 0, 0), alongY = (0, Math.Sign(to.Y - from.Y), 0), alongZ = (0, 0, Math.Sign(to.Z - from.Z));
        bool clear = far >= wide && far >= high ? Go(ray, from, (far, alongX), (wide, alongY), (high, alongZ))
            : wide >= far && wide >= high ? Go(ray, from, (wide, alongY), (far, alongX), (high, alongZ))
            : Go(ray, from, (high, alongZ), (far, alongX), (wide, alongY));
        return clear && ray.IsLastClear();
    }

    /// <summary>Goes step by step along the longest way, and along the others when it is their turn.</summary>
    private static bool Go(Ray ray, (int, int, int) at, (int Length, (int, int, int) Step) longest, (int Length, (int, int, int) Step) second, (int Length, (int, int, int) Step) third)
    {
        int full = 4 * longest.Length, perSecond = 4 * second.Length, perThird = 4 * third.Length;
        int turn = perSecond / 2 - 2 * longest.Length, otherTurn = perThird / 2 - 2 * longest.Length;
        for (int left = longest.Length; left > 0; left--)
        {
            (int, int, int) before = at;
            at = Add(at, longest.Step);
            int one = Math.Sign(turn), other = Math.Sign(otherTurn);
            if (one >= 0)
            {
                turn -= full;
                at = Add(at, second.Step);
            }

            if (other >= 0)
            {
                otherTurn -= full;
                at = Add(at, third.Step);
            }

            bool clear = (one, other) switch
            {
                (1, 1) => (2 * turn - perSecond).CompareTo(2 * otherTurn - perThird) switch
                {
                    > 0 => ray.Touch(Add(before, second.Step)),
                    < 0 => ray.Touch(Add(before, third.Step)),
                    _ => true,
                } && ray.Touch(Add(Add(before, second.Step), third.Step)),
                (1, _) => ray.Touch(Add(before, second.Step)),
                (_, 1) => ray.Touch(Add(before, third.Step)),
                _ => true,
            };
            if (!clear || !ray.Touch(at))
                return false;
            turn += perSecond;
            otherTurn += perThird;
        }

        return true;
    }

    private static (int, int, int) Add((int X, int Y, int Z) one, (int X, int Y, int Z) other) => (one.X + other.X, one.Y + other.Y, one.Z + other.Z);

    /// <summary>The cell the ray is in, and between which heights it goes through it.</summary>
    private sealed class Ray(Sight sight, (int X, int Y, int Z) from, (int X, int Y, int Z) to)
    {
        private (int X, int Y)? _in;
        private int _lowest, _highest;

        public bool Touch((int X, int Y, int Z) at)
        {
            if (_in == (at.X, at.Y))
            {
                (_lowest, _highest) = (Math.Min(_lowest, at.Z), Math.Max(_highest, at.Z));
                return true;
            }

            if (_in is not null && !IsLastClear())
                return false;
            (_in, _lowest, _highest) = ((at.X, at.Y), at.Z, at.Z);
            return true;
        }

        public bool IsLastClear()
        {
            if (_in is not { } cell)
                return true;
            if (cell != (from.X, from.Y) && cell != (to.X, to.Y) && sight.IsTaken(cell.X, cell.Y))
                return false;
            IReadOnlyList<Ground> floors = sight.FloorsOf(cell.X, cell.Y);
            for (int at = 0; at < floors.Count; at++)
            {
                (int top, int bottom) = (floors[at].Altitude, floors[at].Altitude - floors[at].Height);
                if (top <= _lowest)
                    continue;
                if (bottom >= _highest)
                    return at > 0;
                if (!floors[at].SeenThrough)
                    return false;
            }

            return floors.Count > 0;
        }
    }

    private bool IsTaken(int x, int y) => isTaken(x, y);

    private IReadOnlyList<Ground> FloorsOf(int x, int y) => floors(x, y);
}
