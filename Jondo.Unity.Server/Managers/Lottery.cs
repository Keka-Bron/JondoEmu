using Jondo.Unity.Server.Network;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The haven bag lottery: the machine next to the chest, with drawing 51031, which only
    /// exists inside the haven bag and on one more map in the whole world.
    ///
    /// It gives once a day to each account (<see cref="Handlers.LotteryHandler"/>), and what it drops is not junk: it takes a real piece of equipment
    /// from the game's catalogue and brings it out with exaggerated effects. A ring with +3 AP and +3 MP, a
    /// cape with 500 of an element, that sort of thing. The effects are the real ones —111 is AP,
    /// 128 MP, 118 strength and so on— with values no item of the game carries.
    ///
    /// The item that comes out is OURS: it is given a uid from the high range so it does not clash with anything in
    /// the database, and it is written to the inventory like any other.
    /// </summary>
    public static class Lottery
    {
        /// <summary>The machine's drawing.</summary>
        public const int Gfx = 51031;

        /// <summary>
        /// The type it is declared with, and the skill it offers. Both come from the real captures
        /// of using the machine, not from guessing:
        ///
        ///   client   iwo { f1: skill uid, f2: 516925 }
        ///   server   iwn { f1: 1, f2: 516925, f4: 184, f5: who }
        ///
        /// The skill is 184. And the type is -1: crossing all the jss of the captures, the
        /// elements offering 184 always come out with the type at -1, 198 times among them all.
        /// Giving it 85, the client called it "Cofre" and offered "Abrir", which is what is next
        /// to it, not it.
        /// </summary>
        public const int Type = -1;

        public const int Skill = 184;

        /// <summary>The shared die: several fights and sessions draw from it at once, and a plain
        /// Random used from two threads breaks for good and draws zeros.</summary>
        private static readonly Random _rand = Random.Shared;

        /// <summary>A prize: which effect and between which values, all above what exists.</summary>
        private readonly record struct Prize(int Effect, int Min, int Max);

        /// <summary>
        /// The big effects, with their real identifiers. The first two are the ones that make
        /// an item unthinkable: AP and MP do not go above +1 in the real game.
        /// </summary>
        private static readonly Prize[] Exotic =
        {
            new Prize(111, 3, 3),      // PA
            new Prize(128, 3, 3),      // PM
            new Prize(158, 200, 400),  // pods
            new Prize(138, 300, 600),  // power
            new Prize(115, 50, 100),   // % critical
            new Prize(182, 5, 8),      // summons
            new Prize(117, 3, 3),      // range
            new Prize(176, 100, 200),  // prospecting
        };

        /// <summary>The five characteristics, which come out over the top.</summary>
        private static readonly Prize[] Elemental =
        {
            new Prize(118, 400, 700),   // fuerza
            new Prize(123, 400, 700),   // suerte
            new Prize(126, 400, 700),   // inteligencia
            new Prize(119, 400, 700),   // agilidad
            new Prize(124, 200, 400),   // wisdom
            new Prize(125, 1000, 2500), // vitalidad
        };

        /// <summary>
        /// Who signs what comes out. An exomaged item carries the smithmage's name, and the effect
        /// that draws it is 988: "Fabricado por: #4", where the #4 is this string.
        /// </summary>
        public const string Forgemage = "#LOTTERY#";

        /// <summary>The effect that carries that name.</summary>
        private const int SignatureEffect = 988;

        public static Interactives.Element Of(long mapId)
            => Merkasako.IsHavenBag(mapId) ? Interactives.ElementByGfx(mapId, Gfx) : default;

        /// <summary>
        /// One roll. Returns the item already written to the database and to the inventory, or null
        /// if it could not be done.
        /// </summary>
        public static HavenBagStore.StoredItem? Draw(GameSession session)
        {
            // Any slot: the six it knew left out weapons, shields, dofus and pets, which never came out.
            int gid = RandomLoot.AnyWearable(_rand);
            if (gid == 0) return null;

            var effects = Effects(gid);

            long uid = NextUid();
            string json = ItemBinding.OnPurchase(Serialise(effects), DateTimeOffset.UtcNow);

            if (!DatabaseManager.InsertCharacterItem(uid, session.CharacterId, gid, 1, Equipment.Bag, json))
                return null;

            Equipment.Add(session, uid, gid, 1, Equipment.Bag, json);

            Console.WriteLine($"[Lottery] Item {gid} comes out (uid {uid}) with {effects.Count} effects.");

            return new HavenBagStore.StoredItem
            {
                Uid = uid,
                Gid = gid,
                Quantity = 1,
                Effects = json,
            };
        }

        /// <summary>What a piece comes out with: its own lines and the prizes on top.</summary>
        internal static List<int[]> Effects(int gid)
        {
            var effects = OwnLines(gid);

            // One or two of the impossible ones, and two or three characteristics in a big way.
            var exotic = new List<Prize>(Exotic);
            int howManyExotic = _rand.Next(1, 3);
            for (int i = 0; i < howManyExotic && exotic.Count > 0; i++)
            {
                int pick = _rand.Next(exotic.Count);
                Win(effects, exotic[pick]);
                exotic.RemoveAt(pick);
            }

            var elemental = new List<Prize>(Elemental);
            int howManyStats = _rand.Next(2, 4);
            for (int i = 0; i < howManyStats && elemental.Count > 0; i++)
            {
                int pick = _rand.Next(elemental.Count);
                Win(effects, elemental[pick]);
                elemental.RemoveAt(pick);
            }
            return effects;
        }

        /// <summary>
        /// What the piece keeps of its own under the prize: a weapon's damage lines, and that it hunts,
        /// without which it would be a weapon that cannot hit; all of a dofus, which is what it does; a
        /// pet's level and growth. Everything else is the prize's.
        /// </summary>
        internal static List<int[]> OwnLines(int gid)
        {
            if (Pets.IsPet(gid)) return Lines(Pets.Fresh(gid));
            if (Forgemagic.TemplateOf(gid) is not { } template) return new List<int[]>();
            bool dofus = template.Type == RandomLoot.DofusType;
            return Lines(Forgemagic.Roll(template, _rand)
                .Where(e => dofus || e.Effect == HuntingWeapon || Forgemagic.InfoOf(e.Effect).IsWeaponDamage));
        }

        private static List<int[]> Lines(IEnumerable<Equipment.ItemEffect> effects) => effects
                .Select(e => new[] { e.Effect, (int)e.Value, (int)e.DiceNum, (int)e.DiceSide }).ToList();

        /// <summary>«Arma de caza».</summary>
        private const int HuntingWeapon = 795;

        /// <summary>Puts a prize on the piece: onto its own line of that effect when it has one.</summary>
        internal static void Win(List<int[]> effects, int effect, int value)
        {
            if (effects.Find(e => e[0] == effect && e[2] == 0 && e[3] == 0) is { } own) own[1] += value;
            // [effect, value, die, side]: without dice, which is what a fixed bonus carries.
            else effects.Add(new[] { effect, value, 0, 0 });
        }

        private static void Win(List<int[]> effects, Prize prize)
            => Win(effects, prize.Effect, _rand.Next(prize.Min, prize.Max + 1));

        /// <summary>
        /// The effects as the database stores them, and the signature at the end.
        ///
        ///   [[118,650,0,0], ..., [988,0,0,0,"#LOTTERY#"]]
        ///
        /// The signature's fifth element is the string: it is what tells a text effect apart from
        /// a number one, and what makes the item look exomaged and not freshly out of an
        /// anonymous workshop.
        /// </summary>
        private static string Serialise(List<int[]> effects)
        {
            var sb = new StringBuilder("[");
            foreach (var e in effects)
            {
                if (sb.Length > 1) sb.Append(',');
                sb.Append('[').Append(e[0]).Append(',').Append(e[1]).Append(',').Append(e[2]).Append(',').Append(e[3]).Append(']');
            }
            if (sb.Length > 1) sb.Append(',');
            sb.Append('[').Append(SignatureEffect).Append(",0,0,0,\"").Append(Forgemage).Append("\"]");
            return sb.Append(']').ToString();
        }

        /// <summary>The prize's uid. DatabaseManager hands it out, one for the whole server.</summary>
        private static long NextUid() => DatabaseManager.NextItemUid();
    }
}
