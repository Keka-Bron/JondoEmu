using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Rows that reach more fighters than the official fight takes, the server choosing which: the
    /// client's row names the whole lot and nothing in it -- no cap, no chance, no criterion -- picks
    /// the ones the guide says. The pair of <see cref="ChosenCasts"/>, for targets instead of spells.
    /// </summary>
    /// <remarks>
    ///   The Titan Zuhul's Turquoise matrix (33376, his advanced mode's Turquoise reinforcement) casts
    ///   «1160 33377» on every enemy player over the whole board, value 999: the prisoner's state and
    ///   the teleport into his prison. «Elle emprisonne les 2 personnages avec le plus de PV et les
    ///   téléporte hors de la map en haut à gauche» (Dofus pour les noobs, «Zuhul, gardien de la
    ///   Source»): the two with the most life, the most first -- the first lands on the prison's centre.
    /// </remarks>
    public static class ChosenTargets
    {
        /// <summary>The Turquoise matrix, the spell it has cast on the ones it shuts in, and how many.</summary>
        public const int TurquoiseMatrix = 33376, Prisoner = 33377, Prisoners = 2;

        /// <summary>The fighters a row of <paramref name="spell"/> goes on, out of the ones its zone and mask reach.</summary>
        public static IEnumerable<Fighter> Narrow(int spell, SpellEffect row, IEnumerable<Fighter> reached)
        {
            if (spell == TurquoiseMatrix && row.EffectId == EffectSupport.TriggerSpell && row.DiceNum == Prisoner)
                return reached.OrderByDescending(f => f.CurrentHP).Take(Prisoners).ToList();
            return reached;
        }
    }
}
