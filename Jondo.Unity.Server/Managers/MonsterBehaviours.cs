using System.Linq;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// What a monster does while a behaviour (effect 2188, «Cambia el comportamiento del monstruo»)
    /// is on it. The row carries the behaviour's number; the last one put wins.
    /// </summary>
    /// <remarks>
    /// Only the apathetic one is modelled: «Dans l'état Apathique, [les monstres] ne peuvent pas
    /// utiliser leurs sorts» (Dofus pour les noobs, Breuil du Vénérable), put by the herds'
    /// Apático (31049) and taken off with the rest of that spell when they are alerted (406).
    /// The others (Agresivo 1, En Pánico 2, Protector 6...) carry their bonuses in the rows
    /// around them and leave the AI as it is.
    /// </remarks>
    public static class MonsterBehaviours
    {
        /// <summary>The behaviour of a monster that keeps still and casts nothing.</summary>
        public const int Apathetic = 5;

        /// <summary>The behaviour a fighter carries now, 0 for none.</summary>
        public static int Of(Fighter fighter)
        {
            var buff = fighter?.Buffs.Puestos.LastOrDefault(b => b.EffectId == EffectSupport.MonsterBehaviour && !b.Pendiente);
            if (buff == null) return 0;
            return buff.Valor != 0 ? buff.Valor : buff.Dado;
        }

        /// <summary>Whether the monster may cast its spells as it stands.</summary>
        public static bool MayCast(Fighter fighter) => Of(fighter) != Apathetic;
    }
}
