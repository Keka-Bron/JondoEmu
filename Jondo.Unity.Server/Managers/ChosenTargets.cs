using System;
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
    ///
    ///   His own Turquoise matrix (33089) casts «1160 33090», the shell, on every enemy player in the same way.
    ///   It shuts one in: «le personnage avec le moins de PV» in the temple's fight, his sixth grade (the same
    ///   page), and a random one in the quests', where he fights beside Joris («Un vent de liberté»).
    /// </remarks>
    public static class ChosenTargets
    {
        /// <summary>The Turquoise matrix, the spell it has cast on the ones it shuts in, and how many.</summary>
        public const int TurquoiseMatrix = 33376, Prisoner = 33377, Prisoners = 2;

        /// <summary>Zuhul's Turquoise matrix and the shell it has cast on the one it shuts in.</summary>
        public const int ShellMatrix = 33089, Shell = 33090;

        /// <summary>Zuhul's grade in the temple's fight; the ones below are the quests'.</summary>
        private const int TempleGrade = 5;

        /// <summary>The fighters a row of <paramref name="spell"/> goes on, out of the ones its zone and mask reach.</summary>
        public static IEnumerable<Fighter> Narrow(int spell, SpellEffect row, IEnumerable<Fighter> reached, Fighter caster)
        {
            if (spell == TurquoiseMatrix && row.EffectId == EffectSupport.TriggerSpell && row.DiceNum == Prisoner)
                return reached.OrderByDescending(f => f.CurrentHP).Take(Prisoners).ToList();
            if (spell == ShellMatrix && row.EffectId == EffectSupport.TriggerSpell && row.DiceNum == Shell)
                return caster.GradeIndex >= TempleGrade
                    ? reached.OrderBy(f => f.CurrentHP).Take(1).ToList()
                    : reached.OrderBy(_ => Random.Shared.Next()).Take(1).ToList();
            return reached;
        }
    }
}
