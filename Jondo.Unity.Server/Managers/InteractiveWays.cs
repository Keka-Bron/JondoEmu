using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Elements that lead to more than one place, each way under its own name and its own
    /// condition (content/interactives/ways.json): the class temples' statues.
    /// </summary>
    /// <remarks>
    /// A statue offers «Ir a Astrub.» (the client's SkillNamesDataRoot 47) to whoever has read his
    /// temple's book and «Hacia el territorio de los dioses» (48) to whoever has quest 1938 in hand
    /// or done. Both the names and the conditions are the client's: the 2.73 world graph carries
    /// each statue's two transitions, type 32 with skill 184 and that criterion.
    /// A plain passage (TeleportManager) has one destination and no name, and offered the
    /// territory to everybody.
    /// </remarks>
    public static class InteractiveWays
    {
        public const string File = "interactives/ways.json";

        public sealed class Way
        {
            /// <summary>The skill's name, a row of the client's SkillNamesDataRoot.</summary>
            public int Name { get; init; }

            /// <summary>
            /// The way's own skill, when it has one: a lift offers each floor as a skill of its
            /// own, 240 «Hacia las salas de las salpicaduras» to 243 «Hacia el Acuadomo de
            /// Merkator» in the abyssal base. 0 for the element's skill under the way's name.
            /// </summary>
            public int Skill { get; init; }
            public long ToMap { get; init; }
            public int ToCell { get; init; }

            /// <summary>Who is offered it, in the quests' criterion language; empty for anybody.</summary>
            public string Criterion { get; init; } = "";

            /// <summary>An optional alteration awarded on use, with its own eligibility criterion.</summary>
            public int GivesAlteration { get; init; }
            public string AlterationCriterion { get; init; } = "";
        }

        public sealed class WayElement
        {
            public long MapId { get; init; }
            public int ElementId { get; init; }
            public int Cell { get; init; }
            public int Gfx { get; init; }
            public int Type { get; init; }
            public int Skill { get; init; }
            public IReadOnlyList<Way> Ways { get; init; } = Array.Empty<Way>();
        }

        private static Dictionary<(long Map, int Element), WayElement> _byElement = new();
        private static readonly object _lock = new();
        private static volatile bool _loaded;

        public static IReadOnlyCollection<WayElement> All
        {
            get { Ensure(); return _byElement.Values; }
        }

        public static WayElement? Of(long mapId, int elementId)
        {
            Ensure();
            return _byElement.TryGetValue((mapId, elementId), out var element) ? element : null;
        }

        public static bool Has(long mapId, int elementId) => Of(mapId, elementId) != null;

        /// <summary>The way an element offers under this name, or null.</summary>
        public static Way? WayOf(WayElement element, int name)
        {
            foreach (var way in element.Ways)
                if (way.Skill == 0 && way.Name == name) return way;
            return null;
        }

        /// <summary>The way behind one of the element's actions: by its own skill, or by its name.</summary>
        public static Way? WayOf(WayElement element, int skill, int name)
        {
            foreach (var way in element.Ways)
            {
                if (way.Skill != 0 ? way.Skill == skill && way.Name == name : way.Name == name) return way;
            }
            return null;
        }

        /// <summary>The skill an action of this way is declared with.</summary>
        public static int SkillOf(WayElement element, Way way) => way.Skill != 0 ? way.Skill : element.Skill;

        public static void Load() => Ensure();

        /// <summary>
        /// The file read again, for the content reload: a statue's new way (the «Rezar» of «Protección
        /// divina») is offered without restarting the server.
        /// </summary>
        public static void Forget()
        {
            lock (_lock)
            {
                Read();
                _loaded = true;
            }
        }

        private static void Ensure()
        {
            if (_loaded) return;
            lock (_lock)
            {
                if (_loaded) return;
                try { Read(); }
                finally { _loaded = true; }
            }
        }

        private static void Read()
        {
            var fresh = new Dictionary<(long Map, int Element), WayElement>();
            Read(fresh);
            _byElement = fresh;
        }

        private static void Read(Dictionary<(long Map, int Element), WayElement> into)
        {
            string path = Paths.ContentFile(File);
            if (!System.IO.File.Exists(path)) return;
            try
            {
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("elements", out var list) || list.ValueKind != JsonValueKind.Array) return;
                var absent = new List<string>();
                foreach (var row in list.EnumerateArray())
                {
                    var ways = new List<Way>();
                    if (row.TryGetProperty("ways", out var wayList) && wayList.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var way in wayList.EnumerateArray())
                        {
                            ways.Add(new Way
                            {
                                Name = (int)Number(way, "name"),
                                Skill = (int)Number(way, "skill"),
                                ToMap = Number(way, "toMap"),
                                ToCell = (int)Number(way, "toCell"),
                                Criterion = way.TryGetProperty("criterion", out var c) && c.ValueKind == JsonValueKind.String
                                    ? c.GetString() ?? "" : "",
                                GivesAlteration = (int)Number(way, "givesAlteration"),
                                AlterationCriterion = way.TryGetProperty("alterationCriterion", out var granted)
                                    && granted.ValueKind == JsonValueKind.String ? granted.GetString() ?? "" : "",
                            });
                        }
                    }
                    var element = new WayElement
                    {
                        MapId = Number(row, "map"),
                        ElementId = (int)Number(row, "element"),
                        Cell = (int)Number(row, "cell"),
                        Gfx = (int)Number(row, "gfx"),
                        Type = (int)Number(row, "type"),
                        Skill = (int)Number(row, "skill"),
                        Ways = ways,
                    };
                    // A map this world does not have (one only client 3.8 ships, the Forgelance's temple):
                    // the element standing on it, or the way leading to it, is another version's and is
                    // left out. No maps read at all (a base without them) judges nothing.
                    var world = MapManager.Maps;
                    if (world.Count > 0 && element.MapId != 0 && !world.ContainsKey(element.MapId))
                    {
                        absent.Add($"{element.ElementId}@{element.MapId}");
                        continue;
                    }
                    if (world.Count > 0 && ways.RemoveAll(way => way.ToMap != 0 && !world.ContainsKey(way.ToMap)) > 0)
                        absent.Add($"a way of {element.ElementId}@{element.MapId}");
                    if (element.MapId == 0 || element.ElementId == 0 || ways.Count == 0) continue;
                    into[(element.MapId, element.ElementId)] = element;
                }
                Console.WriteLine($"[Ways] {into.Count} element(s) with named ways.");
                if (absent.Count > 0)
                    Console.WriteLine($"[Ways] {absent.Count} left out, their map is not in this world: {string.Join(", ", absent)}.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Ways] Could not read {File}: {ex.Message}");
            }
        }

        private static long Number(JsonElement row, string name)
            => row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0;
    }
}
