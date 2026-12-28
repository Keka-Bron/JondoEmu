using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Where a capture has measured that a character lands on crossing into a map, which wins over
    /// the cell worked out from the border it left by.
    /// </summary>
    /// <remarks>
    /// The rule mirrors the cell it left from across the border, and it holds between maps that
    /// really touch. The guided tutorial's rooms do not: each is its own island, and the capture of
    /// the whole tutorial lands the character on cell 84 facing 1 on every one of them, whatever
    /// cell of the previous room's right edge it walked off from. The rule put it on 412.
    ///
    /// A room crossed into from both sides lands on a different cell from each, so an arrival can
    /// name the map it comes from («from»): the Celestial Temple's middle room is entered on cell 84
    /// from the Dofusarium and on 475 from the room of the exit, its two borders. One without
    /// «from» holds for any arrival the others do not name, teleports included.
    /// </remarks>
    public static class MeasuredArrivals
    {
        /// <summary>The file, relative to the content root.</summary>
        public const string AuthoredFile = "maps/arrivals.json";

        private static Dictionary<(long Map, long From), (int Cell, int Orientation)>? _arrivals;
        private static Dictionary<(long Map, int Saved), int>? _recoveries;
        private static Dictionary<(long Map, long From), int>? _parts;
        private static readonly object _lock = new();

        /// <summary>The measured landing on a map crossed into, if there is one.</summary>
        public static bool TryGet(long mapId, out int cell, out int orientation)
            => TryGet(mapId, 0, out cell, out orientation);

        /// <summary>
        /// The measured landing on a map crossed into from another: the one written for that map
        /// of origin, else the map's own.
        /// </summary>
        public static bool TryGet(long mapId, long fromMapId, out int cell, out int orientation)
        {
            Load();
            if ((fromMapId != 0 && _arrivals!.TryGetValue((mapId, fromMapId), out var arrival))
                || _arrivals!.TryGetValue((mapId, 0), out arrival))
            {
                cell = arrival.Cell;
                orientation = arrival.Orientation;
                return true;
            }
            cell = -1;
            orientation = -1;
            return false;
        }

        /// <summary>Repair an explicitly documented, stranded saved cell on the same map.
        /// Never relocate a character serving a jail sentence.</summary>
        internal static bool TryRecover(long mapId, int savedCell, bool jailed, out int cell)
        {
            cell = savedCell;
            if (jailed) return false;
            Load();
            if (!_recoveries!.TryGetValue((mapId, savedCell), out int destination)) return false;
            cell = destination;
            return true;
        }

        /// <summary>
        /// The part of a map cut in two that a border leads into, as one of its cells, or -1 when the
        /// cell across the border says it all.
        /// </summary>
        internal static int PartEnteredFrom(long mapId, long fromMapId)
        {
            Load();
            return _parts!.TryGetValue((mapId, fromMapId), out int cell) ? cell : -1;
        }

        /// <summary>For the tests: read the file again.</summary>
        internal static void Forget()
        {
            lock (_lock) _arrivals = null;
        }

        private static void Load()
        {
            lock (_lock)
            {
                if (_arrivals != null) return;
                var arrivals = new Dictionary<(long, long), (int, int)>();
                var recoveries = new Dictionary<(long, int), int>();
                var parts = new Dictionary<(long, long), int>();
                try
                {
                    string path = Paths.ContentFile(AuthoredFile);
                    if (File.Exists(path))
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(path));
                        foreach (var entry in doc.RootElement.GetProperty("arrivals").EnumerateArray())
                        {
                            long map = entry.GetProperty("map").GetInt64();
                            int cell = entry.GetProperty("cell").GetInt32();
                            int orientation = entry.TryGetProperty("orientation", out var facing) ? facing.GetInt32() : -1;
                            long from = entry.TryGetProperty("from", out var origin) ? origin.GetInt64() : 0;
                            if (map > 0 && cell >= 0 && cell < 560) arrivals[(map, from)] = (cell, orientation);
                        }
                        if (doc.RootElement.TryGetProperty("parts", out var halves))
                            foreach (var entry in halves.EnumerateArray())
                                parts[(entry.GetProperty("map").GetInt64(), entry.GetProperty("from").GetInt64())] =
                                    entry.GetProperty("cell").GetInt32();
                        if (doc.RootElement.TryGetProperty("recoveries", out var repairs))
                            foreach (var entry in repairs.EnumerateArray())
                            {
                                long map = entry.GetProperty("map").GetInt64();
                                int cell = entry.GetProperty("cell").GetInt32();
                                if (map <= 0 || cell < 0 || cell >= 560) continue;
                                foreach (var old in entry.GetProperty("cells").EnumerateArray())
                                {
                                    int saved = old.GetInt32();
                                    if (saved >= 0 && saved < 560 && saved != cell)
                                        recoveries[(map, saved)] = cell;
                                }
                            }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Content] {AuthoredFile} is unreadable: {ex.Message}");
                }
                _recoveries = recoveries;
                _parts = parts;
                _arrivals = arrivals;
            }
        }
    }
}
