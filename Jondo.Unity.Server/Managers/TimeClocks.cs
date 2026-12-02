using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The Xelorium's watches: the «Reloj adelantado» (15910, effect 1177) moves its holder one era
    /// forward, the «Reloj retrasado» (15909, effect 1178) one era back.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The three eras are three subareas of the Xelorium (area 55) laid on the same world map, five
    /// rows apart: «Caminos del Ayer» (836), «Día Presente» (837) and «Futuros Inciertos» (838). The
    /// same place in the next era is the same column five rows up, in the next subarea: the past's
    /// [3,6] is the present's [3,1] and the future's [3,-4]. 19 of the 21 squares of the past, all 19
    /// of the present and 19 of the 21 of the future have their twin; the others have none and the
    /// watch does nothing there, nor past the last era on either side.
    /// </para>
    /// <para>
    /// A square with several maps (the outpost's rooms on the past's [1,6]) goes to the open-air map
    /// of the other era, the one whose id lies in the block of 2^18 ids most of that era's maps share
    /// (the world map's own squares; interiors are numbered elsewhere), and after that to the id
    /// nearest the one left, moved by a block.
    /// </para>
    /// </remarks>
    public static class TimeClocks
    {
        public const int ForwardEffect = 1177;
        public const int BackEffect = 1178;

        /// <summary>The eras, oldest first.</summary>
        public static readonly int[] Eras = { 836, 837, 838 };

        /// <summary>The rows between an era and the next.</summary>
        public const int RowsPerEra = 5;

        private const int BlockBits = 18;

        /// <summary>+1 for the forward watch, -1 for the back one, 0 for anything else.</summary>
        public static int StepOf(int effectId) => effectId switch
        {
            ForwardEffect => 1,
            BackEffect => -1,
            _ => 0,
        };

        /// <summary>
        /// The map the watch takes the holder to from <paramref name="here"/>, or 0 when it takes
        /// them nowhere: outside the eras, past the last one, or a square without its twin.
        /// </summary>
        public static long Destination(MapInfo here, int step, IEnumerable<MapInfo> world)
        {
            if (here == null || step == 0) return 0;
            int era = Array.IndexOf(Eras, here.SubAreaId);
            if (era < 0) return 0;
            int next = era + step;
            if (next < 0 || next >= Eras.Length) return 0;

            int subArea = Eras[next];
            var eraMaps = world.Where(m => m.SubAreaId == subArea).ToList();
            var twins = eraMaps.Where(m => m.PosX == here.PosX && m.PosY == here.PosY - step * RowsPerEra).ToList();
            if (twins.Count == 0) return 0;

            long block = eraMaps.GroupBy(m => m.MapId >> BlockBits).OrderByDescending(g => g.Count()).First().Key;
            long wanted = here.MapId - ((long)step << BlockBits);
            return twins
                .OrderByDescending(m => m.MapId >> BlockBits == block)
                .ThenByDescending(m => m.Outdoor)
                .ThenBy(m => Math.Abs(m.MapId - wanted))
                .First().MapId;
        }
    }
}
