using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The prisons a fight holds (4040, FightAddGlyphPrison): their walls stop a walk, a slide and
    /// a spell, each by the prison's own rule, while the glyph lies.
    /// </summary>
    /// <remarks>
    ///   THE CLIENT (3.8.2.5). Each cell's CellMarkData keeps six sets of prison ids, filled from every
    ///   prison mark that covers it (CellMarkData.vyf through gbc.bjct..bjcy) by its walking rule
    ///   (FightMark param1) and its spell rule (param2):
    ///     walking 0, 1, 2   m_movePrisonIds              spells 0, 1, 2   m_spellPrisonIds
    ///     walking 0, 2      m_forbiddenEntryPrisonIds    spells 0, 1      m_forbiddenSpellCastIntoPrisonIds
    ///     walking 0, 1      m_forbiddenExitPrisonIds     spells 0, 2      m_forbiddenSpellCastOutOfPrisonIds
    ///   A step or a cast from one cell to another is stopped (FightState.wmw for walking, wmx for spells,
    ///   CellMarkData.vxv..vxy) when the arrival forbids coming in, or the departure going out, for a
    ///   prison the other cell is not in. Of several prisons on a cell, the one with the lowest id is
    ///   the one asked (CellMarkData.vya). The same test cuts a spell's area: a cell of its zone across
    ///   a wall from the zone's origin is not in the zone (SpellZoneShapeBehavior.vay), unless the
    ///   origin is -1.
    ///
    ///   THE DATA. Zuhul's Turquoise square (33376 o5/o6) lays two prisons with dice 0/0: barred both
    ///   ways, walking and spells. Dofus pour les noobs, «Zuhul, gardien de la Source»: «La prison est
    ///   indépendante du reste du combat, il n'est pas possible de soigner ou d'aider ces personnages
    ///   d'une quelconque manière». His Ébène rupture (33148, 33400, 33633...) lays two halves of the
    ///   board with dice 1/2: nobody walks out of his half, nor casts out of it. The spell levels the
    ///   client marks ignorePrisonGlyph (SpellEffects.GoesThroughPrisons: the Titans' machinery, the
    ///   kill of the square) are cast through the walls. No spell state does any of it: the prisoner's
    ///   7309 («[!] pjPrison») and the pair's 7308 carry no flag. No level that goes through the walls
    ///   pushes or pulls, so a slide never crosses one.
    ///
    ///   INFERRED: a zone's origin is its caster's cell (the line from the caster draws from there).
    ///   NOT DONE: teleports across a wall are left to the spells that make them.
    /// </remarks>
    public static class FightPrisons
    {
        /// <summary>A prison's rule that bars both ways (FightMark param1 or param2 at 0).</summary>
        public const int BothWays = 0;

        /// <summary>A walking rule that bars the way out (param1 1), and a spell rule the casts in (param2 1).</summary>
        public const int OutOrInto = 1;

        /// <summary>A walking rule that bars the way in (param1 2), and a spell rule the casts out (param2 2).</summary>
        public const int InOrOutOf = 2;

        /// <summary>The prisons lying in the fight, the lowest id first.</summary>
        public static List<Glifo> Of(FightInstance fight)
            => fight?.Glifos.Where(g => g.Tipo == EffectSupport.PrisonGlyph && g.Casillas.Count > 0)
                            .OrderBy(g => g.Id).ToList()
               ?? new List<Glifo>();

        /// <summary>Whether a fighter may step from one cell to the next: see the remarks.</summary>
        public static bool MayWalk(FightInstance fight, int from, int to) => MayWalk(Of(fight), from, to);

        /// <summary>The same, against prisons already gathered (<see cref="Of"/>).</summary>
        public static bool MayWalk(IReadOnlyList<Glifo> prisons, int from, int to)
            => prisons.Count == 0
               || !(Stops(prisons, to, from, p => p.PrisonWalking is BothWays or InOrOutOf, p => p.PrisonWalking)
                    || Stops(prisons, from, to, p => p.PrisonWalking is BothWays or OutOrInto, p => p.PrisonWalking));

        /// <summary>Whether a spell cast from one cell reaches the other through the prisons' walls: see the remarks.</summary>
        public static bool SpellCrosses(IReadOnlyList<Glifo> prisons, int from, int to)
            => prisons.Count == 0
               || !(Stops(prisons, to, from, p => p.PrisonSpells is BothWays or OutOrInto, p => p.PrisonSpells)
                    || Stops(prisons, from, to, p => p.PrisonSpells is BothWays or InOrOutOf, p => p.PrisonSpells));

        /// <summary>
        /// Whether a cast of a spell grade from one cell may be aimed at the other: always for a
        /// level that goes through prisons, and for any when the world cannot tell those levels.
        /// </summary>
        public static bool MayCast(FightInstance fight, int spell, int grade, int from, int to)
        {
            if (from < 0 || to < 0 || from == to) return true;
            var prisons = Of(fight);
            if (prisons.Count == 0 || !SpellRuleHolds(spell, grade)) return true;
            return SpellCrosses(prisons, from, to);
        }

        /// <summary>Whether the prisons' spell rule applies to this spell grade (see <see cref="MayCast"/>).</summary>
        public static bool SpellRuleHolds(int spell, int grade)
            => SpellEffects.KnowsWhoGoesThroughPrisons() && !SpellEffects.GoesThroughPrisons(spell, grade);

        /// <summary>
        /// The cells of a spell's zone its walls leave in: those its origin reaches (see the remarks).
        /// The same list when no prison lies, or when the spell goes through them.
        /// </summary>
        public static List<int> ZoneWithinTheWalls(FightInstance fight, int spell, int grade, int origin, List<int> zone)
        {
            if (zone == null || zone.Count == 0 || origin < 0) return zone;
            var prisons = Of(fight);
            if (prisons.Count == 0 || !SpellRuleHolds(spell, grade)) return zone;
            return zone.Where(cell => SpellCrosses(prisons, origin, cell)).ToList();
        }

        /// <summary>
        /// The client's test (CellMarkData.vya): <paramref name="ruled"/>'s cell has prisons that
        /// forbid the move, and the lowest of them does not hold <paramref name="other"/> under the
        /// same rule kind (a prison with a walking or spell rule of 0, 1 or 2 holds its cells).
        /// </summary>
        private static bool Stops(IReadOnlyList<Glifo> prisons, int ruled, int other,
                                  System.Func<Glifo, bool> forbids, System.Func<Glifo, int> rule)
        {
            var lowest = prisons.FirstOrDefault(p => p.Casillas.Contains(ruled) && forbids(p));
            if (lowest == null) return false;
            return !(lowest.Casillas.Contains(other) && rule(lowest) is BothWays or OutOrInto or InOrOutOf);
        }

        /// <summary>
        /// The ground a fighter standing on <paramref name="from"/> may walk or be slid over: the
        /// fight's ground less every cell a wall keeps him from. The same set when none lies.
        /// </summary>
        public static IReadOnlySet<int> GroundFrom(FightInstance fight, IReadOnlySet<int> ground, int from)
        {
            var prisons = Of(fight);
            if (ground == null || prisons.Count == 0) return ground;
            return ground.Where(c => MayWalk(prisons, from, c)).ToHashSet();
        }

        /// <summary>A path cut before its first step a prison's wall stops.</summary>
        public static IReadOnlyList<int> CutAtTheBars(FightInstance fight, IReadOnlyList<int> path)
        {
            if (path == null || path.Count < 2) return path;
            var prisons = Of(fight);
            if (prisons.Count == 0) return path;
            for (int i = 1; i < path.Count; i++)
            {
                if (MayWalk(prisons, path[i - 1], path[i])) continue;
                Program.LogDebug($"[Fight] A prison's border stops the walk from {path[0]} at cell {path[i - 1]}.");
                return path.Take(i).ToList();
            }
            return path;
        }
    }
}
