using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The creatures whose only blow is for the players of their own side: the parasite Ecaflipuce
    /// (4367) of «Se piquer au jeu» (1713), whose 6552 steals life from «h,m,d».
    /// </summary>
    /// <remarks>
    /// «Une Ecaflipuce vous accompagnera dans chacun de vos combats mais elle ne vous aidera pas, elle
    /// vous frappera en vous volant des PVs et vous retirera 2PA si elle peut accéder à votre CàC»
    /// (Dofus pour les noobs). Handed to its owner to play, as any summon with a spell is, it did
    /// nothing; and weighed as any blow, it was aimed at the enemies, whom it cannot hurt. So it
    /// plays on its own (<see cref="Fighter.Autonomous"/>), walks to whoever it can reach of its side,
    /// its bearer first, and bites.
    ///
    /// Read off the spells: nothing here names a monster. The creatures whose blow names its whole
    /// side («a», «g») are left as they were: the Marionetita (3522) and the Bichicoral (6033)
    /// come out on a monster's side, and nothing read so far says whom they strike.
    /// </remarks>
    public static class OwnSideBiters
    {
        /// <summary>
        /// Whom a spell's blow names, when every row of it names players of the caster's side and
        /// none names an enemy; null for any other spell.
        /// </summary>
        public static string? BlowOf(int spell, int grade)
        {
            string? mask = null;
            foreach (var row in SpellEffects.De(spell, grade))
            {
                if (row.EffectId is < EffectSupport.FirstDamage or > EffectSupport.LastDamage) continue;
                var names = (row.TargetMask ?? "").Split(',').Select(t => t.Trim().TrimStart('*')).ToList();
                if (names.Any(t => t is "A" or "H" or "L" or "M" or "a" or "g") || !names.Any(t => t is "h" or "l")) return null;
                mask = row.TargetMask;
            }
            return mask;
        }

        /// <summary>Whether these are the spells of such a creature: at least one, and all of them so.</summary>
        public static bool Is(IEnumerable<(int Spell, int Grade)>? spells)
        {
            var all = spells?.ToList();
            return all is { Count: > 0 } && all.All(s => BlowOf(s.Spell, s.Grade) != null);
        }

        /// <summary>Whom it would bite, its owner first and then the nearest.</summary>
        internal static List<Fighter> Prey(MonsterTactics.Board board, Fighter biter, IReadOnlyList<MonsterTactics.Spell> spells)
            => board.Fighters.Where(f => f.IsAlive && f != biter
                                         && spells.Any(s => s.OwnSideBlow != null && EffectEngine.CumpleLaMascara(biter, f, s.OwnSideBlow)))
                             .OrderByDescending(f => f.Id == biter.Invocador)
                             .ThenBy(f => MapGeometry.Distance(biter.CellId, f.CellId))
                             .ToList();
    }
}
