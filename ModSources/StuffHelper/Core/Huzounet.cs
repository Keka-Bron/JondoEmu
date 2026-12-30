using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StuffHelper.Core
{
    /// <summary>An item of a set as huzounet.fr gives it: its French name and its picture's number.</summary>
    public readonly struct HuzItem
    {
        public HuzItem(int slot, string name, int icon) { Slot = slot; Name = name; Icon = icon; }
        public int Slot { get; }
        public string Name { get; }
        public int Icon { get; }
    }

    public sealed class HuzStuff
    {
        public string Name { get; set; } = "";
        /// <summary>Its page on Dofusbook, or null.</summary>
        public string Link { get; set; }
        public List<HuzItem> Items { get; } = new List<HuzItem>();
    }

    /// <summary>
    /// The search of Huz's sets, as huzounet.fr's own page does it: one request per level and page, only when the player
    /// presses the button. Nothing of the site is kept but the set the player picks.
    /// </summary>
    public static class Huzounet
    {
        public const string Api = "https://huzounet.fr/api/equipments/search";

        public static readonly string[] Tags = { "terre", "feu", "eau", "air", "multi", "tank", "doPou", "pp" };
        public static readonly string[] Budgets = { "low", "mid", "high", "legendary" };

        // The site only has sets for these levels, and refuses any other.
        private static readonly int[] PvmLevels = { 20, 40, 60, 80, 110, 130, 160, 180, 199, 200 };
        private static readonly int[] PvpLevels = { 120, 165, 199, 200 };

        // Bellaphone (the site has it) is not in this client.
        private static readonly Dictionary<int, string> Classes = new Dictionary<int, string>
        {
            [1] = "feca", [2] = "osamodas", [3] = "enutrof", [4] = "sram", [5] = "xelor", [6] = "ecaflip", [7] = "eniripsa",
            [8] = "iop", [9] = "cra", [10] = "sadida", [11] = "sacrieur", [12] = "pandawa", [13] = "roublard", [14] = "zobal",
            [15] = "steamer", [16] = "eliotrope", [17] = "huppermage", [18] = "ouginak", [20] = "forgelance",
        };

        private static readonly Dictionary<string, int> Slots = new Dictionary<string, int>
        {
            ["am"] = StuffSlots.Amulet, ["ar"] = StuffSlots.Weapon, ["a1"] = StuffSlots.LeftRing, ["a2"] = StuffSlots.RightRing,
            ["ce"] = StuffSlots.Belt, ["bo"] = StuffSlots.Boots, ["ch"] = StuffSlots.Hat, ["ca"] = StuffSlots.Cloak,
            ["fa"] = StuffSlots.Pet, ["br"] = StuffSlots.Shield,
            ["d1"] = 9, ["d2"] = 10, ["d3"] = 11, ["d4"] = 12, ["d5"] = 13, ["d6"] = 14,
        };

        /// <summary>The site's levels in a range, the highest first; the nearest one when it has none in it.</summary>
        public static List<int> LevelsIn(int min, int max, bool pvp)
        {
            var all = pvp ? PvpLevels : PvmLevels;
            var levels = all.Where(level => level >= min && level <= max).Reverse().ToList();
            if (levels.Count == 0) levels.Add(all.OrderBy(level => Math.Min(Math.Abs(level - min), Math.Abs(level - max))).First());
            return levels;
        }

        /// <summary>Whether the site tells sets of that level apart by price.</summary>
        public static bool HasBudget(int level, bool pvp, string budget)
            => pvp ? level >= 199 && budget != "legendary" : level == 200;

        public static string SearchUrl(int breed, int level, bool pvp, string budget, IEnumerable<string> tags, int page)
        {
            var query = new List<string>();
            if (pvp) query.Add("mode=pvp");
            if (Classes.TryGetValue(breed, out string name)) query.Add("classes=" + name);
            string wanted = string.Join(",", tags.Where(Tags.Contains));
            if (wanted.Length > 0) query.Add("tags=" + wanted);
            query.Add("level=" + level.ToString(CultureInfo.InvariantCulture));
            if (Budgets.Contains(budget) && HasBudget(level, pvp, budget)) query.Add("budget=" + budget);
            if (page > 1) query.Add("page=" + page.ToString(CultureInfo.InvariantCulture));
            return Api + "?" + string.Join("&", query);
        }

        private static readonly Regex Picture = new Regex(@"/(\d{1,9})\.png$", RegexOptions.CultureInvariant);

        /// <summary>The sets of an answer, and whether there is another page. Throws when it is not one of the site's answers.</summary>
        public static (List<HuzStuff> Stuffs, bool More) Read(string json)
        {
            using var parsed = JsonDocument.Parse(json);
            var stuffs = new List<HuzStuff>();
            foreach (var doc in parsed.RootElement.GetProperty("docs").EnumerateArray())
            {
                string link = Text(doc, "link");
                var stuff = new HuzStuff { Name = Text(doc, "name"), Link = Dofusbook.IsDofusbook(link) ? link : null };
                if (doc.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object)
                    foreach (var item in items.EnumerateObject())
                    {
                        if (!Slots.TryGetValue(item.Name, out int slot) || item.Value.ValueKind != JsonValueKind.Object) continue;
                        string name = Text(item.Value, "name");
                        var picture = Picture.Match(Text(item.Value, "image_url"));
                        if (name.Length > 0) stuff.Items.Add(new HuzItem(slot, name, picture.Success ? int.Parse(picture.Groups[1].Value, CultureInfo.InvariantCulture) : 0));
                    }
                if (stuff.Items.Count > 0) stuffs.Add(stuff);
            }
            return (stuffs, parsed.RootElement.TryGetProperty("hasNextPage", out var next) && next.ValueKind == JsonValueKind.True);
        }

        private static string Text(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : "";
    }
}
