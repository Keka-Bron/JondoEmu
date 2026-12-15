using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Soul capture: an empty soul stone worn in its slot, «Captura de Almas» cast, and the souls of
    /// the beaten group in full stones at the end of a won fight.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The client's own data: the stones (type 83, super type 70, slot 31) give through their 1175
    /// the spell «Piedra de Alma Equipada» (21714…23683), which the fight's attitudes cascade casts:
    /// states 2768 «Pierre d'âme équipée» and the stone's size (2784-2788). Spell 413 asks for 2768
    /// («HS=2768») and puts 2 «Buscador de almas» on its caster for two turns -- «Permite capturar
    /// las almas de las criaturas vencidas al final del combate». A stone's 705 says «Captura de almas
    /// de nivel #3 como máximo», 50 to 1,000, its first number 100; a full stone holds its souls in
    /// 623, with the monster in its third value and its grade in the second.
    /// </para>
    /// <para>
    /// The guides (JOL, Les pierres d'âme; Dofus 2.63): «le dernier monstre du groupe doit mourir
    /// avant que l'état ne se dissipe» -- the state still on at the end --, «une pierre ne peut
    /// capturer un groupe que si son niveau dépasse celui du monstre le plus fort du groupe», and a
    /// capture that cannot be fails. INFERRED: the 705's first number is the chance, in percent; the
    /// stone is spent; archmonsters go in separate «Piedra de alma de archimonstruo» stones (10418),
    /// while every dungeon boss in that fight shares a «Piedra de alma de guardián de mazmorra»
    /// (10417). Ordinary monsters are no longer captured.
    /// </para>
    /// </remarks>
    public static class SoulCapture
    {
        /// <summary>«Captura de Almas», and the state it puts on its caster.</summary>
        public const int Spell = 413, SeekerState = 2;

        /// <summary>The slot a soul stone is worn in, and their item type.</summary>
        public const int Slot = 31, StoneType = 83;

        /// <summary>«Captura de almas de nivel #3 como máximo».</summary>
        public const int PowerEffect = 705;

        /// <summary>A full stone's soul: the monster in #3 and its grade in #2.</summary>
        public const int SoulEffect = 623;

        public const int FullStone = 7010, ArchmonsterStone = 10418, GuardianStone = 10417;

        /// <summary>One beaten monster: its id, its grade (from 1), its level, and what kind it is.</summary>
        public sealed record Soul(int Monster, int Grade, int Level, bool Archmonster, bool Guardian);

        /// <summary>A full stone to hand over: its item and the souls inside.</summary>
        public sealed record Stone(int Item, IReadOnlyList<Soul> Souls)
        {
            /// <summary>Its effects in the native «#3 (#2)» shape: one 623 a soul.</summary>
            public IReadOnlyList<Equipment.ItemEffect> Effects
                => Souls.Select(s => new Equipment.ItemEffect(SoulEffect, 0, s.Grade, s.Monster)).ToList();
        }

        /// <summary>The monster id from either the native or earlier server-generated soul effect.</summary>
        public static long MonsterOf(Equipment.ItemEffect effect)
            => effect.Effect != SoulEffect ? 0
                : effect.DiceNum > 0 ? effect.DiceSide
                : effect.Value;

        /// <summary>The one-based grade carried by a native or earlier server-generated soul entry.</summary>
        public static int GradeOf(Equipment.ItemEffect effect)
        {
            long grade = effect.Effect != SoulEffect ? 0
                : effect.DiceNum > 0 ? effect.DiceNum
                : effect.DiceSide;
            return grade is > 0 and <= int.MaxValue ? (int)grade : 0;
        }

        /// <summary>Whether an effect is a soul entry.</summary>
        public static bool IsSoulEffect(Equipment.ItemEffect effect)
            => effect.Effect == SoulEffect;

        /// <summary>A stone's power: the highest level it captures and its chance, from its 705.</summary>
        public static (int MaxLevel, int Chance) PowerOf(IEnumerable<Equipment.ItemEffect> effects)
        {
            foreach (var effect in effects)
                if (effect.Effect == PowerEffect)
                    return ((int)effect.Value, effect.DiceNum > 0 ? (int)Math.Min(100, effect.DiceNum) : 100);
            return (0, 0);
        }

        /// <summary>
        /// What a capture yields: only archmonsters and dungeon guardians can be captured.
        /// Archmonsters each get their own stone; guardians from one fight share one.
        /// </summary>
        public static IReadOnlyList<Stone> Capture(IReadOnlyList<Soul> souls, int maxLevel, int chance, Random dice)
        {
            var capturable = souls.Where(s => s.Archmonster || s.Guardian).ToList();
            if (capturable.Count == 0 || maxLevel <= 0) return Array.Empty<Stone>();
            if (capturable.Max(s => s.Level) > maxLevel) return Array.Empty<Stone>();
            if (dice.Next(100) >= chance) return Array.Empty<Stone>();

            var stones = new List<Stone>();
            foreach (var soul in capturable)
                if (soul.Archmonster) stones.Add(new Stone(ArchmonsterStone, new[] { soul }));
            var guardians = capturable.Where(s => !s.Archmonster && s.Guardian).ToList();
            if (guardians.Count > 0) stones.Add(new Stone(GuardianStone, guardians));
            return stones;
        }
    }
}
