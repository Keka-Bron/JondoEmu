using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The zones the world map's anomalies panel lists, read off an official server's answer
    /// (content/anomalies/bonus_zones.json): the panel fills itself with every one of them, and the
    /// window of the map would not open on a list holding the anomalies' zones alone.
    /// </summary>
    public static class AnomalyZones
    {
        public const string AuthoredFile = "anomalies/bonus_zones.json";

        private static IReadOnlyList<int>? _subAreas;
        private static readonly object _lock = new();

        public static IReadOnlyList<int> SubAreas
        {
            get
            {
                if (_subAreas != null) return _subAreas;
                lock (_lock)
                {
                    if (_subAreas != null) return _subAreas;
                    var list = new List<int>();
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(AuthoredFile)));
                        list.AddRange(doc.RootElement.GetProperty("subareas").EnumerateArray().Select(v => v.GetInt32()));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Anomalies] Could not read {AuthoredFile}: {ex.Message}");
                    }
                    _subAreas = list;
                    return _subAreas;
                }
            }
        }

        /// <summary>The most a zone's bonus reaches, and what it holds for one hour before falling back to 0.</summary>
        public const int HighestBonus = 120;

        /// <summary>
        /// What a zone's bonus gains each hour. OURS: the rule says it rises every hour, from 0 to 120 %,
        /// and falls back to 0 after an hour at the top («Dofus pour les noobs», temporal anomalies), but
        /// not by how much; nor is the slowing down by the fights won there kept.
        /// </summary>
        public const int HourlyRise = 5;

        private static volatile bool _running;

        /// <summary>Whether the zones' bonuses rise: from the server's start, never in a bare fight of the tests.</summary>
        public static bool Running => _running;

        public static void Start() => _running = true;

        /// <summary>
        /// A listed zone's bonus at an hour, 0 for any other zone. Each zone starts its round at an hour
        /// of its own, taken from its id, so that a restart of the server moves nothing.
        /// </summary>
        public static int BonusAt(int subAreaId, DateTimeOffset now)
        {
            if (subAreaId <= 0 || !SubAreas.Contains(subAreaId)) return 0;
            const int hoursOfARound = HighestBonus / HourlyRise + 1;
            long hour = now.ToUnixTimeSeconds() / 3600 + subAreaId * 7L;
            return (int)(hour % hoursOfARound) * HourlyRise;
        }
    }
}
