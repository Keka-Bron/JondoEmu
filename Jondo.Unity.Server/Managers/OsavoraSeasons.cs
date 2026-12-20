using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Osavora's seasons: Naissance, Chasse and Repos, one a week, and the staging each of the
    /// dimension's maps plays for the season it is in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// DofusPourLesNoobs (Quêtes d'Osavora): «une saison par semaine», changing «tous les lundis à
    /// 8 heure», in that order. The 3.6 client plays no season by itself -- no string of its code
    /// names them -- while 146 of the dimension's 149 maps carry sequences named after them
    /// (datos/osavora_seasons_*.json, extract_osavora_seasons.py): the server plays the season's
    /// sequence, as it plays a raid's (hpm).
    /// </para>
    /// <para>
    /// INFERRED: which week is which. The weeks are counted from Monday 21 July 2025, 8:00 in
    /// Paris, the week the 3.2 update opened Osavora, taken to be a Naissance. The season is also
    /// the client's world event its weekly quests ask for (WorldEvents). What it changes in the
    /// monsters -- their passives and spread -- is not done: the guide says what, not how.
    /// </para>
    /// </remarks>
    public static class OsavoraSeasons
    {
        public enum Season { Naissance, Chasse, Repos }

        // A prey is one of three families and one of three temperaments. The
        // catalogue contains all alternatives. Exactly one catalyst, one craft
        // and its corresponding delivery belong to this character's hunt.
        internal static bool HuntApplies(int objective, int seed)
        {
            int prey = (int)((uint)seed % 9);
            return objective switch
            {
                >= 19379 and <= 19381 => objective - 19379 == prey / 3,
                >= 19382 and <= 19384 => objective - 19382 == prey % 3,
                >= 19416 and <= 19418 => objective - 19416 == prey % 3,
                _ => true,
            };
        }

        // Six ingredients to show, then one dish to make, per season. Tasting and
        // reporting back are shared by all three recipes.
        internal static bool RecipeApplies(int objective, DateTimeOffset accepted, int savedPick = 0)
        {
            int recipe = savedPick is >= 1 and <= 3 ? savedPick - 1 : (int)OfTheWeek(accepted);
            return objective switch
            {
                >= 19428 and <= 19445 => (objective - 19428) / 6 == recipe,
                >= 19449 and <= 19451 => objective - 19449 == recipe,
                _ => true,
            };
        }

        /// <summary>The first Naissance, on Paris's clock: Monday 21 July 2025, 8:00.</summary>
        public static readonly DateTime Anchor = new(2025, 7, 21, 8, 0, 0);

        private static readonly TimeZoneInfo Paris = FindParis();

        private static TimeZoneInfo FindParis()
        {
            foreach (string id in new[] { "Europe/Paris", "Romance Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }
            return TimeZoneInfo.Utc;
        }

        /// <summary>A moment on Paris's clock, the one Ankama's servers keep.</summary>
        public static DateTime InParis(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, Paris).DateTime;

        /// <summary>The Monday 8:00 in Paris the week of that moment started on, on Paris's clock.</summary>
        private static DateTime WeekStart(DateTimeOffset moment)
        {
            var local = TimeZoneInfo.ConvertTime(moment, Paris).DateTime;
            var start = local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7)).AddHours(8);
            return local < start ? start.AddDays(-7) : start;
        }

        /// <summary>When the season of that moment started: the Monday 8:00 in Paris before it.</summary>
        public static DateTimeOffset SeasonStart(DateTimeOffset moment)
        {
            var start = WeekStart(moment);
            return new DateTimeOffset(start, Paris.GetUtcOffset(start));
        }

        /// <summary>The week a moment falls in, counted from the first Naissance.</summary>
        public static long WeekOf(DateTimeOffset moment) => (long)Math.Round((WeekStart(moment) - Anchor).TotalDays / 7);

        /// <summary>The season at a moment: the one the operator holds (EventSettings), or the week's.</summary>
        public static Season At(DateTimeOffset moment) => EventSettings.Current.Osavora ?? OfTheWeek(moment);

        /// <summary>The season the week of that moment has.</summary>
        public static Season OfTheWeek(DateTimeOffset moment)
        {
            long weeks = WeekOf(moment);
            return (Season)(int)(((weeks % 3) + 3) % 3);
        }

        /// <summary>When the season after the one at that moment starts: the next Monday, 8:00 in Paris.</summary>
        public static DateTimeOffset NextChange(DateTimeOffset moment)
        {
            var next = WeekStart(moment).AddDays(7);
            return new DateTimeOffset(next, Paris.GetUtcOffset(next));
        }

        private static Dictionary<long, Dictionary<string, int>>? _maps;
        private static readonly object _lock = new();

        private static Dictionary<long, Dictionary<string, int>> Maps
        {
            get
            {
                if (_maps != null) return _maps;
                lock (_lock)
                {
                    _maps ??= Load(Paths.OsavoraSeasonsJson);
                    return _maps;
                }
            }
        }

        /// <summary>Whether a map changes with the seasons.</summary>
        public static bool IsSeasonal(long mapId) => Maps.ContainsKey(mapId);

        /// <summary>The map's sequence for a season, or 0 when it has none.</summary>
        public static int StagingOn(long mapId, Season season)
            => Maps.TryGetValue(mapId, out var named) && named.TryGetValue(season.ToString(), out int id) ? id : 0;

        private static Dictionary<long, Dictionary<string, int>> Load(string path)
        {
            var maps = new Dictionary<long, Dictionary<string, int>>();
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Osavora] {path} not found: the dimension keeps one look.");
                return maps;
            }
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(path));
                foreach (var map in json.RootElement.GetProperty("maps").EnumerateObject())
                {
                    if (!long.TryParse(map.Name, out long mapId)) continue;
                    var named = new Dictionary<string, int>();
                    foreach (var sequence in map.Value.EnumerateObject()) named[sequence.Name] = sequence.Value.GetInt32();
                    maps[mapId] = named;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Osavora] Could not read {Path.GetFileName(path)}: {ex.Message}");
            }
            Console.WriteLine($"[Osavora] {maps.Count} maps change with the seasons.");
            return maps;
        }
    }
}
