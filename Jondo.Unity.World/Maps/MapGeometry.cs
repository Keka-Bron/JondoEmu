using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.World.Maps
{
    /// <summary>
    /// Geometry of the Dofus isometric grid, for COMBAT.
    ///
    /// A map is 560 cells numbered in "half rows" of 14. Every cell has exactly four real
    /// neighbors -- the ones sharing an edge -- and those are the only cells a single MP step
    /// can reach. Expressed as cell numbers:
    ///
    ///     even row   (cell/14 even) :  -15, -14, +13, +14
    ///     odd row                   :  -14, -13, +14, +15
    ///
    /// The +1 and +28 offsets are NOT one step: they are two. +1 is (+14) followed by (-13),
    /// and +28 is (+14) twice. They used to be treated as direct neighbors -- eight neighbors
    /// instead of four -- and that produced three bugs at once: monsters walked twice as many
    /// cells as their MP allowed, they moved diagonally, and spell range came up short. In the
    /// session that was analyzed, the piou attacked from a real distance of 10 with a range-6
    /// spell, because the eight-neighbor metric scored that distance as 6.
    ///
    /// Converted to (x, y) coordinates, the four neighbors are (x±1, y) and (x, y±1), so combat
    /// distance is simply |dx| + |dy|. That is the very metric Dofus uses for spell range.
    ///
    /// Note: roleplay does allow all eight directions. This class is used by combat only.
    /// </summary>
    public static class MapGeometry
    {
        public const int MapWidth = 14;
        public const int MapHeight = 40;
        public const int MaxCells = 560;

        private static readonly int[] PointX = new int[MaxCells];
        private static readonly int[] PointY = new int[MaxCells];
        private static readonly Dictionary<(int X, int Y), int> CellByPoint = new Dictionary<(int, int), int>(MaxCells);
        private static readonly int[][] Neighbors = new int[MaxCells][];

        static MapGeometry()
        {
            for (int cell = 0; cell < MaxCells; cell++)
            {
                int row = cell / MapWidth;
                int col = cell % MapWidth;
                int x = col + (row + 1) / 2;
                int y = col - row / 2;
                PointX[cell] = x;
                PointY[cell] = y;
                CellByPoint[(x, y)] = cell;
            }

            for (int cell = 0; cell < MaxCells; cell++)
            {
                int x = PointX[cell], y = PointY[cell];
                var list = new List<int>(4);
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    if (CellByPoint.TryGetValue((x + dx, y + dy), out int n)) list.Add(n);
                }
                Neighbors[cell] = list.ToArray();
            }

            RunSelfTest();
        }

        public static bool IsValid(int cell) => cell >= 0 && cell < MaxCells;

        public static (int X, int Y) CellToPoint(int cell)
            => IsValid(cell) ? (PointX[cell], PointY[cell]) : (int.MinValue, int.MinValue);

        public static int PointToCell(int x, int y)
            => CellByPoint.TryGetValue((x, y), out int c) ? c : -1;

        /// <summary>
        /// The cell symmetric to another relative to a pivot: the other side, at the same distance.
        /// </summary>
        /// <remarks>
        /// The catalogue's four symmetric teleports ask for it —1104 relative to the target,
        /// 1105 relative to the caster, 1106 and 1100—, which between them touch 54 class spells.
        ///
        /// It is done in map coordinates and not on the cell number: the Dofus grid
        /// runs diagonally, so adding to or subtracting from the cell's index gives a place that has
        /// nothing to do with the reflection. With (x, y) it is a subtraction and that is it.
        ///
        /// Returns -1 when the reflection falls off the board, so that the caller decides what to
        /// do instead of sending someone to a cell that does not exist.
        /// </remarks>
        public static int Reflejar(int casilla, int pivote)
        {
            if (!IsValid(casilla) || !IsValid(pivote)) return -1;

            var (cx, cy) = CellToPoint(casilla);
            var (px, py) = CellToPoint(pivote);

            int destino = PointToCell(2 * px - cx, 2 * py - cy);
            return IsValid(destino) ? destino : -1;
        }

        /// <summary>The four cells one step (1 MP) away. Never diagonal.</summary>
        public static IEnumerable<int> GetNeighbors(int cell)
            => IsValid(cell) ? Neighbors[cell] : Array.Empty<int>();

        /// <summary>
        /// Combat distance: the minimum number of steps, ignoring obstacles. This is what the
        /// game uses for spell range.
        /// </summary>
        public static int Distance(int cellA, int cellB)
        {
            if (!IsValid(cellA) || !IsValid(cellB)) return 999;
            return Math.Abs(PointX[cellA] - PointX[cellB]) + Math.Abs(PointY[cellA] - PointY[cellB]);
        }

        /// <summary>
        /// The distance a spell's range is counted in: <see cref="Distance"/>, except on a diagonal
        /// for a spell cast diagonally, where each diagonal step counts one unless its diagonal is
        /// proportional.
        /// </summary>
        /// <remarks>
        /// The client draws the range of a spell cast in line and diagonally as a star ('*'), of one
        /// cast only diagonally as a diagonal cross ('+'), and hands either shape the level's
        /// proportionalDiagonal (flh.bgic). Without it a range of one takes in the four diagonal
        /// neighbours, two steps away: the Gatito rabioso's «Alma Felina» (1 to 1, line and
        /// diagonal) was offered on them and refused here.
        /// </remarks>
        public static int CastDistance(int cellA, int cellB, bool diagonal, bool proportionalDiagonal)
        {
            int distance = Distance(cellA, cellB);
            if (!diagonal || proportionalDiagonal || distance == 999) return distance;
            int dx = Math.Abs(PointX[cellA] - PointX[cellB]);
            int dy = Math.Abs(PointY[cellA] - PointY[cellB]);
            return dx == dy ? dx : distance;
        }

        /// <summary>
        /// Is there line of sight between two cells? Walks the segment joining their centers and
        /// fails if it crosses any cell flagged as opaque. The endpoints do not count: caster and
        /// target never block themselves.
        ///
        /// <paramref name="blockers"/> comes from map_fight_cells.json, from the `los` field of
        /// the client map data. When there is no data for that map, sight is assumed clear, which
        /// is preferable to blocking legitimate casts.
        /// </summary>
        public static bool HasLineOfSight(int fromCell, int toCell, HashSet<int> blockers)
            => HasLineOfSight(fromCell, toCell, (IReadOnlySet<int>)blockers);

        public static bool HasLineOfSight(int fromCell, int toCell, IReadOnlySet<int> blockers)
        {
            if (blockers == null || blockers.Count == 0) return true;
            return HasLineOfSight(fromCell, toCell, blockers.Contains);
        }

        /// <summary>
        /// The same walk, with whatever blocks sight asked cell by cell: the map's opaque cells
        /// and, in a fight, the fighters standing between.
        /// </summary>
        public static bool HasLineOfSight(int fromCell, int toCell, Func<int, bool> opaque)
        {
            if (!IsValid(fromCell) || !IsValid(toCell) || fromCell == toCell) return true;

            // Every cell the line crosses before the target must be clear; the target itself
            // never blocks (a fighter standing on it is what is being aimed at). A point of the
            // line that falls outside the map has no cell and blocks nothing.
            bool clear = true;
            WalkSightLine(fromCell, toCell, cell =>
            {
                if (cell == toCell) return false;
                if (cell >= 0 && opaque(cell)) { clear = false; return false; }
                return true;
            });
            return clear;
        }

        /// <summary>
        /// The cells the client's sight line crosses from one cell to another, in order and with
        /// the target last; -1 for a point outside the map. See <see cref="WalkSightLine"/>.
        /// </summary>
        public static List<int> SightLine(int fromCell, int toCell)
        {
            var line = new List<int>();
            if (!IsValid(fromCell) || !IsValid(toCell) || fromCell == toCell) return line;
            WalkSightLine(fromCell, toCell, cell => { line.Add(cell); return true; });
            return line;
        }

        /// <summary>
        /// The client's own sight line, step for step (oh.owy in the 3.6 client; the fight's
        /// sight test, enq.babb, then asks every cell of it but the last whether something stands
        /// on it or the map closes it). It is a grid traversal in single precision over the
        /// cells' (x, y) points: each axis is due again every |1 / direction| along the line,
        /// starting half a step in; the axis due first moves, and when both are due at once
        /// (within 0.0001) the line steps diagonally, so it never squeezes between two cells
        /// that only touch at a corner -- an exact diagonal crosses only the cells on it.
        ///
        /// It has to be this walk and no other: a laxer one let the server cast at cells the
        /// client shows as out of sight (a monster's blow through a wall, or through the fighter
        /// standing in front of its target), and a stricter one would refuse casts the client
        /// offers.
        /// </summary>
        private static void WalkSightLine(int fromCell, int toCell, Func<int, bool> visit)
        {
            int x = PointX[fromCell], y = PointY[fromCell];
            int x1 = PointX[toCell], y1 = PointY[toCell];
            int dx = x1 - x, dy = y1 - y;

            float length = MathF.Sqrt(dx * dx + dy * dy);
            float ux = dx / length, uy = dy / length;
            float deltaX = Math.Abs(1f / ux), deltaY = Math.Abs(1f / uy);
            int stepX = ux < 0 ? -1 : 1, stepY = uy < 0 ? -1 : 1;
            float dueX = deltaX * 0.5f, dueY = deltaY * 0.5f;

            for (int guard = 0; guard < 4 * MaxCells && (x != x1 || y != y1); guard++)
            {
                if (Math.Abs(dueX - dueY) < 0.0001)
                {
                    dueX += deltaX; x += stepX;
                    dueY += deltaY; y += stepY;
                }
                else if (dueY <= dueX)
                {
                    dueY += deltaY; y += stepY;
                }
                else
                {
                    dueX += deltaX; x += stepX;
                }

                if (!visit(PointToCell(x, y))) return;
            }
        }

        public static List<int> FindShortestPath(int startCell, int targetCell, HashSet<int> walkableCells = null, HashSet<int> occupiedCells = null)
            => FindShortestPath(startCell, targetCell, (IReadOnlySet<int>)walkableCells, occupiedCells);

        public static List<int> FindShortestPath(int startCell, int targetCell, IReadOnlySet<int> walkableCells, HashSet<int> occupiedCells = null)
        {
            if (startCell == targetCell) return new List<int> { startCell };
            if (!IsValid(startCell) || !IsValid(targetCell)) return new List<int>();

            var parentMap = new Dictionary<int, int>();
            var visited = new HashSet<int> { startCell };
            var queue = new Queue<int>();
            queue.Enqueue(startCell);

            bool found = false;

            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                if (current == targetCell)
                {
                    found = true;
                    break;
                }

                foreach (int n in GetNeighbors(current))
                {
                    if (visited.Contains(n)) continue;
                    if (walkableCells != null && !walkableCells.Contains(n)) continue;
                    if (occupiedCells != null && occupiedCells.Contains(n) && n != targetCell) continue;

                    visited.Add(n);
                    parentMap[n] = current;
                    queue.Enqueue(n);
                }
            }

            if (!found) return new List<int>();

            var path = new List<int>();
            int curr = targetCell;
            while (curr != startCell)
            {
                path.Add(curr);
                curr = parentMap[curr];
            }
            path.Add(startCell);
            path.Reverse();

            return path;
        }

        /// <summary>
        /// Turns the list of vertices sent by the client (direction changes only) into the
        /// cell-by-cell path. Each leg is resolved through the real shortest path, so a vertex
        /// that is two steps away costs two MP and not one.
        /// </summary>
        public static List<int> ExpandPath(List<int> vertices, HashSet<int> walkableCells = null,
                                           HashSet<int> occupiedCells = null)
            => ExpandPath(vertices, (IReadOnlySet<int>)walkableCells, occupiedCells);

        public static List<int> ExpandPath(List<int> vertices, IReadOnlySet<int> walkableCells,
                                           HashSet<int> occupiedCells = null)
        {
            if (vertices == null || vertices.Count == 0) return new List<int>();
            if (vertices.Count == 1) return new List<int> { vertices[0] };

            var fullPath = new List<int> { vertices[0] };

            for (int i = 0; i < vertices.Count - 1; i++)
            {
                int fromCell = vertices[i];
                int toCell = vertices[i + 1];

                // Occupied cells cut too: without stepping over them, the path goes through the
                // other fighters and also comes out shorter than what is really walked.
                var stepPath = FindShortestPath(fromCell, toCell, walkableCells, occupiedCells);
                if (stepPath.Count > 1)
                {
                    fullPath.AddRange(stepPath.Skip(1));
                }
                else if (fromCell != toCell)
                {
                    // No walkable path: try again ignoring walkability so the fighter is not left
                    // stuck in place.
                    var raw = FindShortestPath(fromCell, toCell);
                    if (raw.Count > 1) fullPath.AddRange(raw.Skip(1));
                    else fullPath.Add(toCell);
                }
            }

            return fullPath;
        }

        private static void RunSelfTest()
        {
            // Real combat steps observed in the 2026-08-04 session (deltas +14 and +15).
            int[][] combatSteps =
            {
                new[] { 189, 204, 218, 233, 247, 261 },
                new[] { 274, 289 },
            };

            foreach (var path in combatSteps)
            {
                for (int i = 0; i < path.Length - 1; i++)
                {
                    int d = Distance(path[i], path[i + 1]);
                    if (d != 1)
                        throw new Exception($"[MapGeometry] Distance({path[i]}, {path[i + 1]}) = {d}, expected 1.");
                }
            }

            // Diagonals are worth two steps, not one.
            foreach (var (a, b) in new[] { (100, 101), (100, 99), (100, 128), (100, 72) })
            {
                if (Distance(a, b) != 2)
                    throw new Exception($"[MapGeometry] Distance({a}, {b}) = {Distance(a, b)}, expected 2 (diagonal).");
            }

            for (int cell = 0; cell < MaxCells; cell++)
            {
                if (Neighbors[cell].Length > 4)
                    throw new Exception($"[MapGeometry] cell {cell} has {Neighbors[cell].Length} neighbors; the maximum is 4.");
            }
        }
    }
}
