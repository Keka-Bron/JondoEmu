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
    /// 623 (4058 for named stones), with the monster in value and its grade in diceNum.
    /// </para>
    /// <para>
    /// The guides (JOL, Les pierres d'âme; Dofus 2.63): «le dernier monstre du groupe doit mourir
    /// avant que l'état ne se dissipe» -- the state still on at the end --, «une pierre ne peut
    /// capturer un groupe que si son niveau dépasse celui du monstre le plus fort du groupe», and a
    /// capture that cannot be fails. INFERRED: the 705's first number is the chance, in percent; the
    /// stone is spent; all eligible souls from one fight share one stone.
    /// Ordinary monsters are no longer captured.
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

        /// <summary>The client resolves the monster from value and its level from the diceNum grade.</summary>
        public const int SoulEffect = 623, NamedSoulEffect = 4058;

        public const int GuardianType = 327, ArchmonsterType = 328;

        public const int FullStone = 7010, ArchmonsterStone = 10418, GuardianStone = 10417;

        public const int DivineTruk = 26264;

        private static readonly int[] StandardPowers = [50, 100, 150, 190, 1000];

        internal static int MinimumPowerFor(int level)
            => StandardPowers.FirstOrDefault(power => power >= level);

        /// <summary>One beaten monster: its id, its grade (from 1), its level, and what kind it is.</summary>
        public sealed record Soul(int Monster, int Grade, int Level, bool Archmonster, bool Guardian);

        /// <summary>A full stone to hand over: its item and the souls inside.</summary>
        public sealed record Stone(int Item, IReadOnlyList<Soul> Souls)
        {
            public int SoulAction { get; init; } = SoulEffect;
            public IReadOnlyList<Equipment.ItemEffect> OtherEffects { get; init; } = Array.Empty<Equipment.ItemEffect>();

            public IReadOnlyList<Equipment.ItemEffect> Effects
                => OtherEffects.Concat(Souls.Select(s => new Equipment.ItemEffect(SoulAction, s.Monster, s.Grade, 0))).ToList();
        }

        internal static Stone WithTemplate(Stone stone, Forgemagic.Template template)
            => stone with
            {
                Item = template.Gid,
                SoulAction = NamedSoulEffect,
                OtherEffects = template.Lines.Where(l => l.Effect is not (SoulEffect or NamedSoulEffect))
                    .Select(l => new Equipment.ItemEffect(l.Effect, l.Value, l.Min, l.Max)).ToList(),
            };

        /// <summary>The monster id from either the native or earlier server-generated soul effect.</summary>
        public static long MonsterOf(Equipment.ItemEffect effect)
            => !IsSoulEffect(effect) ? 0 : effect.Value > 0 ? effect.Value : effect.DiceSide;

        /// <summary>The one-based grade carried by a native or earlier server-generated soul entry.</summary>
        public static int GradeOf(Equipment.ItemEffect effect)
        {
            long grade = !IsSoulEffect(effect) ? 0
                : effect.DiceNum > 0 ? effect.DiceNum
                : effect.DiceSide;
            return grade is > 0 and <= int.MaxValue ? (int)grade : 0;
        }

        /// <summary>Whether an effect is a soul entry.</summary>
        public static bool IsSoulEffect(Equipment.ItemEffect effect)
            => effect.Effect is SoulEffect or NamedSoulEffect;

        internal sealed record StonePortion(long Uid, int Quantity, int Position, IReadOnlyList<Equipment.ItemEffect> Effects);
        internal sealed record StoneChange(Equipment.Item Original, IReadOnlyList<StonePortion> Remaining);

        internal static IReadOnlyList<StoneChange>? PlanHandOver(
            IEnumerable<Equipment.Item> inventory, int monster, int wanted, Func<long> nextUid)
        {
            var stones = inventory.Where(i => i.Quantity > 0 && i.Effects.Any(e => MonsterOf(e) == monster))
                .OrderBy(i => i.Effects.Count(IsSoulEffect)).ToList();
            if (stones.Sum(i => (long)i.Quantity * i.Effects.Count(e => MonsterOf(e) == monster)) < wanted)
                return null;

            var changes = new List<StoneChange>();
            int still = wanted;
            foreach (var stone in stones)
            {
                if (still == 0) break;
                int perStone = stone.Effects.Count(e => MonsterOf(e) == monster);
                int full = Math.Min(stone.Quantity, still / perStone);
                int partial = full < stone.Quantity ? still - full * perStone : 0;
                int untouched = stone.Quantity - full - (partial > 0 ? 1 : 0);
                var portions = new List<StonePortion>();

                void Keep(int quantity, IReadOnlyList<Equipment.ItemEffect> effects)
                {
                    if (quantity == 0 || !effects.Any(IsSoulEffect)) return;
                    portions.Add(new StonePortion(portions.Count == 0 ? stone.Uid : nextUid(), quantity,
                        portions.Count == 0 ? stone.Position : Equipment.Bag, effects));
                }

                List<Equipment.ItemEffect> Without(int count)
                {
                    var remaining = new List<Equipment.ItemEffect>();
                    foreach (var effect in stone.Effects)
                    {
                        if (count > 0 && MonsterOf(effect) == monster) count--;
                        else remaining.Add(effect);
                    }
                    return remaining;
                }

                Keep(untouched, stone.Effects.ToList());
                Keep(full, Without(perStone));
                if (partial > 0) Keep(1, Without(partial));
                still -= full * perStone + partial;
                changes.Add(new StoneChange(stone, portions));
            }
            return changes;
        }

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
        /// All eligible souls share a single stone, including groups with multiple bosses or archmonsters.
        /// </summary>
        public static IReadOnlyList<Stone> Capture(IReadOnlyList<Soul> souls, int maxLevel, int chance, Random dice)
            => Capture(souls, maxLevel, chance, dice, 0);

        internal static IReadOnlyList<Stone> Capture(IReadOnlyList<Soul> souls, int maxLevel, int chance, Random dice, int questItem)
        {
            var capturable = souls.Where(s => s.Archmonster || s.Guardian).ToList();
            if (souls.Count == 0 || (capturable.Count == 0 && questItem == 0) || maxLevel <= 0) return Array.Empty<Stone>();
            if (souls.Max(s => s.Level) > maxLevel) return Array.Empty<Stone>();
            if (dice.Next(100) >= chance) return Array.Empty<Stone>();

            if (questItem != 0) return new[] { new Stone(questItem, Array.Empty<Soul>()) };
            return new[] { new Stone(capturable.Any(s => s.Guardian) ? GuardianStone : ArchmonsterStone, capturable) };
        }
    }
}
