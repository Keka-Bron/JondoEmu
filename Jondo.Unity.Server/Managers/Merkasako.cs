using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The merkasako, which is the haven bag: one's own space, entered from anywhere.
    ///
    /// Its maps are all in subzone 851 and have no coordinates —they come out as (0,0) in
    /// MapPositions— because they are not in the world. Each one is a THEME, and the client's
    /// HavenBagThemes table gives the 48 with their map: theme 1 is Kerubim's, 4 is
    /// Allister's, and so on.
    ///
    /// Almost all of them also carry a normal zaap, with the same drawing as the world's, a chest
    /// (drawing 12367, the same as in houses) and the lottery (drawing 51031, which is only here).
    ///
    /// What is spoken with the client, from the captures and the client's code:
    ///
    ///   jbo { f1 (packed): themes }    the themes one has, at world entry (egx)
    ///   jbf { f1 (rep): {f1: theme, f2: room} }   one's rooms and their themes (egx.dtk)
    ///   jbn { f2: whose }           the button and the H key
    ///   jbl { f1: room }            go to another room (erb.bbqb, «cambiar de salas»: 1, 2, 3, 0)
    ///   jbt { f1: theme }           the room's theme changed, after its popup (ere.bbrl)
    ///   jss f8 { f1 room, f2 theme, f3 rooms, f5 owner }   whose bag one stands in: the
    ///                               HavenbagManagerUI shows its menu only in one's own
    ///   jbv -> jbm                  open furniture placing mode
    ///   jbg { f2 (rep): {f1: cell, f2: furniture, f3: rotation} }   store the room
    ///   jbu { f1 (rep): {f1: cell, f2: furniture, f3: rotation} }   what is placed
    /// </summary>
    public static class Merkasako
    {
        /// <summary>The subzone where all the haven bag maps live.</summary>
        public const int SubArea = 851;

        /// <summary>The chest's drawing, the same as the houses'.</summary>
        public const int ChestGfx = 12367;

        /// <summary>The "Cofre" element type, from the client's interactives table.</summary>
        public const int ChestType = 85;

        /// <summary>The skill a chest offers. In the house capture the iwn carries f4: 104.</summary>
        public const int ChestSkill = 104;

        /// <summary>The theme one starts with, Kerubim's.</summary>
        public const int DefaultTheme = 1;

        /// <summary>
        /// The two rooms included for a new account. Purchased and legacy rooms are
        /// resolved per account by HavenBagAccess.
        /// </summary>
        public const int Rooms = HavenBagAccess.BaseRooms;

        private static readonly Dictionary<int, long> _themes = new Dictionary<int, long>();
        private static readonly Dictionary<long, int> _themeOfMap = new Dictionary<long, int>();
        private static readonly HashSet<long> _maps = new HashSet<long>();
        private static readonly HashSet<long> _furniture = new HashSet<long>();
        private static readonly Dictionary<int, Dictionary<string, string>> _names = new Dictionary<int, Dictionary<string, string>>();

        public static void Initialize()
        {
            _themes.Clear();
            _themeOfMap.Clear();
            _maps.Clear();
            _furniture.Clear();

            LoadMaps();
            LoadThemes();

            int conZaap = 0, conCofre = 0;
            foreach (long mapId in _maps)
            {
                if (Interactives.ZaapByGfx(mapId).Id != 0) conZaap++;
                if (ChestOf(mapId).Id != 0) conCofre++;
            }

            Console.WriteLine($"[Merkasako] {_maps.Count} sets ({conZaap} with a zaap, {conCofre} " +
                              $"with a chest), {_themes.Count} themes, {_furniture.Count} pieces of furniture.");
        }

        private static void LoadMaps()
        {
            try
            {
                using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                    DatabaseManager.WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT MapId FROM MapPositions WHERE SubAreaId = $sub;";
                command.Parameters.AddWithValue("$sub", SubArea);

                using var reader = command.ExecuteReader();
                while (reader.Read()) _maps.Add(reader.GetInt64(0));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not read subarea {SubArea}: {ex.Message}");
            }
        }

        private static void LoadThemes()
        {
            string path = Paths.HavenBagJson;
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Merkasako] {Path.GetFileName(path)} is missing; without it there are no themes. " +
                                  "Generate it with tools/extract_merkasako.py.");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));

                if (doc.RootElement.TryGetProperty("themes", out var temas))
                {
                    foreach (var entry in temas.EnumerateObject())
                    {
                        if (!int.TryParse(entry.Name, out int id)) continue;
                        long mapId = entry.Value.GetInt64();
                        // A theme whose map is not in the world is no use: it would lead to nothing.
                        if (!_maps.Contains(mapId)) continue;

                        _themes[id] = mapId;
                        _themeOfMap[mapId] = id;
                    }
                }

                if (doc.RootElement.TryGetProperty("names", out var names))
                {
                    foreach (var entry in names.EnumerateObject())
                    {
                        if (!int.TryParse(entry.Name, out int id)) continue;
                        var byLanguage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var name in entry.Value.EnumerateObject())
                            byLanguage[name.Name] = name.Value.GetString() ?? "";
                        _names[id] = byLanguage;
                    }
                }

                if (doc.RootElement.TryGetProperty("furniture", out var muebles))
                {
                    foreach (var entry in muebles.EnumerateObject())
                    {
                        if (long.TryParse(entry.Name, out long tipo)) _furniture.Add(tipo);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not read {Path.GetFileName(path)}: {ex.Message}");
            }
        }

        public static bool IsHavenBag(long mapId) => _maps.Contains(mapId);

        /// <summary>Every native theme with a map; ownership is resolved by HavenBagAccess.</summary>
        public static IReadOnlyList<int> Themes
        {
            get
            {
                var all = new List<int>(_themes.Keys);
                all.Sort();
                return all;
            }
        }

        /// <summary>A theme's name as the client shows it in that language («es» when it has none there).</summary>
        public static string NameOf(int theme, string? language)
        {
            if (!_names.TryGetValue(theme, out var byLanguage)) return "";
            if (language != null && byLanguage.TryGetValue(language, out var name) && name.Length > 0) return name;
            // Without its Russian text the client shows the English one.
            if (language == "ru" && byLanguage.TryGetValue("en", out var english) && english.Length > 0) return english;
            return byLanguage.TryGetValue("es", out var spanish) ? spanish : "";
        }

        /// <summary>
        /// The themes in the order of the client's «Elegir tema» menu. The menu sorts the names
        /// but keeps the ids in the order they came: sent as 1, 2 it read «Amakna» (2) as 1 and
        /// «Kerubim» (1) as 2, so choosing Kerubim sent 2 and loaded Amakna's room, and the room
        /// one stood in was never the one ticked. Sent already sorted by name, each name gets its id.
        /// </summary>
        public static IReadOnlyList<int> InMenuOrder(IEnumerable<int> themes, string? language)
            => themes.OrderBy(theme => NameOf(theme, language), StringComparer.InvariantCultureIgnoreCase)
                     .ThenBy(theme => theme)
                     .ToArray();

        /// <summary>Whether this theme exists and has a map.</summary>
        public static bool IsTheme(int theme) => _themes.ContainsKey(theme);

        /// <summary>Does that piece of furniture exist in the client's catalogue?</summary>
        public static bool IsFurniture(long typeId) => _furniture.Contains(typeId);

        /// <summary>A theme's map. If the number does not exist, the usual one.</summary>
        public static long MapOfTheme(int theme)
        {
            if (_themes.TryGetValue(theme, out long mapId)) return mapId;
            if (_themes.TryGetValue(DefaultTheme, out long porDefecto)) return porDefecto;

            foreach (var cualquiera in _themes.Values) return cualquiera;
            return 0;
        }

        /// <summary>Which theme this map belongs to.</summary>
        public static int ThemeOfMap(long mapId)
            => _themeOfMap.TryGetValue(mapId, out int theme) ? theme : DefaultTheme;

        /// <summary>
        /// The zaap of a haven bag map, recognised by the drawing just like the world's.
        ///
        /// <see cref="Interactives.ZaapOf"/> cannot be used as is because that one requires the
        /// map to be in the client's zaap table, and these are not: they are not destinations
        /// travelled to, but travelled from.
        /// </summary>
        public static Interactives.Element ZaapOf(long mapId)
            => _maps.Contains(mapId) ? Interactives.ZaapByGfx(mapId) : default;

        /// <summary>The chest of a haven bag map.</summary>
        public static Interactives.Element ChestOf(long mapId)
            => _maps.Contains(mapId) ? Interactives.ElementByGfx(mapId, ChestGfx) : default;
    }
}
