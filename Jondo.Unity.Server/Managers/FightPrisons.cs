using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The prisons a fight holds (4040, FightAddGlyphPrison): cells nobody walks into from outside
    /// and nobody walks out of, nor is slid across, while the glyph lies.
    /// </summary>
    /// <remarks>
    ///   THE CLIENT (3.8.2.5): each cell's CellMarkData keeps m_movePrisonIds,
    ///   m_forbiddenEntryPrisonIds and m_forbiddenExitPrisonIds, filled from every prison mark by its
    ///   walking rule (FightMark param1: 0 both ways, the others one way each), beside the spell sets
    ///   (param2). The Titan Zuhul's Turquoise square (33376 o5/o6) lays two with dice 0/0: barred both
    ///   ways. Dofus pour les noobs, «Zuhul, gardien de la Source»: «La prison est indépendante du reste
    ///   du combat, il n'est pas possible de soigner ou d'aider ces personnages d'une quelconque manière».
    ///   No spell state does it: the prisoner's 7309 («[!] pjPrison») and the pair's 7308 carry no flag.
    ///
    ///   Slides: no spell level that the client marks ignorePrisonGlyph (179 of them, the Titan's and
    ///   the Reina's machinery) pushes or pulls, so a push or a pull never crosses a prison's border.
    ///
    ///   NOT DONE: the one-way rules (1, 2: the Ébène lines' 4040 rows, dice 1/2) and the spell rule,
    ///   which needs SpellLevelData.ignorePrisonGlyph, a field world.db does not import yet; teleports
    ///   across a border are left to the spells that make them.
    /// </remarks>
    public static class FightPrisons
    {
        /// <summary>A prison's rule that bars both ways (FightMark param1 or param2 at 0).</summary>
        public const int BothWays = 0;

        /// <summary>The prisons lying in the fight that bar walking both ways.</summary>
        public static List<Glifo> Shut(FightInstance fight)
            => fight?.Glifos.Where(g => g.Tipo == EffectSupport.PrisonGlyph && g.PrisonWalking == BothWays
                                        && g.Casillas.Count > 0).ToList()
               ?? new List<Glifo>();

        /// <summary>Whether two cells are on the same side of every shut prison: inside both or outside both.</summary>
        public static bool SameSide(FightInstance fight, int from, int to) => SameSide(Shut(fight), from, to);

        /// <summary>The same, against prisons already gathered (<see cref="Shut"/>).</summary>
        public static bool SameSide(IReadOnlyList<Glifo> shut, int from, int to)
            => shut.All(p => p.Casillas.Contains(from) == p.Casillas.Contains(to));

        /// <summary>
        /// The ground a fighter standing on <paramref name="from"/> may walk or be slid over: the
        /// fight's ground less every cell across a shut prison's border. The same set when none lies.
        /// </summary>
        public static HashSet<int> GroundFrom(FightInstance fight, HashSet<int> ground, int from)
        {
            var shut = Shut(fight);
            if (ground == null || shut.Count == 0) return ground;
            return ground.Where(c => shut.All(p => p.Casillas.Contains(c) == p.Casillas.Contains(from))).ToHashSet();
        }

        /// <summary>A path cut before its first step across a shut prison's border.</summary>
        public static IReadOnlyList<int> CutAtTheBars(FightInstance fight, IReadOnlyList<int> path)
        {
            if (path == null || path.Count < 2) return path;
            var shut = Shut(fight);
            if (shut.Count == 0) return path;
            int from = path[0];
            for (int i = 1; i < path.Count; i++)
            {
                if (shut.All(p => p.Casillas.Contains(path[i]) == p.Casillas.Contains(from))) continue;
                Program.LogDebug($"[Fight] A prison's border stops the walk from {from} at cell {path[i - 1]}.");
                return path.Take(i).ToList();
            }
            return path;
        }
    }
}
