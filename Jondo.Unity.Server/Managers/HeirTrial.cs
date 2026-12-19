using System;
using System.Linq;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers
{
    internal static class HeirTrial
    {
        // The fixed cells of 11605/11608 and 11607/11606 in travel order,
        // followed by the pedestal summoned by 11686. The tracks zigzag
        // between two rows of the isometric grid.
        private static readonly int[] Light = [519, 506, 492, 507, 493, 508, 494, 509, 495, 510, 496, 511, 497, 512, 498];
        private static readonly int[] Dark = [530, 516, 501, 515, 500, 514, 499, 513, 498];

        internal static bool MissedMove(Fighter player, int round) =>
            player.CasillaAlEmpezarTurno == player.CellId || OnPattern(player, round, 0x645D6D);

        internal static bool Recharges(Fighter player, int round) =>
            player.CasillaAlEmpezarTurno != player.CellId && OnPattern(player, round, 0xF6EAB6);

        // The first pattern stays up during the opening delay. From then on
        // 11741 rotates the four grades of 11773 at the dragon's turn.
        private static int Pattern(int round) => 1 + Math.Max(0, round - 2) % 4;

        private static bool OnPattern(Fighter player, int round, int color) =>
            SpellEffects.De(11773, Pattern(round)).Any(e => e.Value == color && e.CeldasFijas.Contains(player.CellId));

        /// <summary>
        /// The four pillars' kinds under the white glyphs read round the player, one entry each: "si vous
        /// terminez votre tour en projetant un glyphe blanc sur un pilier ... vous rechargez le sort du
        /// pilier" (Dofus pour les noobs, "Un nouvel heritier"). The zones are 11742's own, a grade after
        /// the pattern's. Its rows are on the player and due at his next turn, when the dragon has already
        /// drawn the pillars again, so they are read here, before he does.
        /// </summary>
        internal static int[] Projected(FightInstance fight, Fighter player, int round)
        {
            var zone = SpellEffects.De(11742, Pattern(round) + 1).FirstOrDefault(IsProjection);
            return zone == null ? Array.Empty<int>()
                : EffectEngine.ReachOf(fight, player, zone, player.CellId, player.CellId)
                    .Select(f => f.MonsterId).Where(id => id is >= 5504 and <= 5507).ToArray();
        }

        internal static bool IsProjection(SpellEffect row) => row.EffectId == 792 && row.DiceNum == 11707;

        // The small pillars' kinds and the tall ones that hold each spell's counter.
        internal static int Tall(int small) => small switch { 5504 => 5508, 5505 => 5510, 5506 => 5512, 5507 => 5514, _ => 0 };

        internal static int RechargeSpell(int pillar) => pillar switch
        {
            5508 => 11573, 5510 => 11575, 5512 => 11578, 5514 => 11580, _ => 0
        };

        internal static int Next(int monster, int cell)
        {
            int[] path = monster switch { 5519 => Light, 5388 => Dark, _ => Array.Empty<int>() };
            int index = Array.IndexOf(path, cell);
            return index >= 0 && index + 1 < path.Length ? path[index + 1] : -1;
        }
    }
}
