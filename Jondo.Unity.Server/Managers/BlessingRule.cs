using Jondo.Unity.Server.Network;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// One blessing at a time: an item whose use would give a blessing is refused while the
    /// character already holds one, «Vous possédez un objet incompatible.» (info 249). What a
    /// blessing is comes from content/items/blessings.json: item types (29, «Bendición», which
    /// go to the bonus slots 22 and 23) and alteration categories (21, where «En ocasiones veo
    /// muertos» is).
    /// </summary>
    /// <remarks>
    /// INFERRED. The client has no incompatibility data for items -- no field in the templates, no
    /// list anywhere -- only the two texts, 5148 «Vous possédez un objet incompatible.» and 5135
    /// «Un objet incompatible est équipé.». The rule is the guide's for «Jusqu'à leur dernier
    /// soupir» (2198): the Élixir des Trépasseurs (23598), which gives «Je vois des gens qui sont
    /// morts» for 44 fights, cannot be used «si vous avez d'autres bénédictions (cf: Souffle
    /// d'airgile)», 23635, a type 29 item. «Possédez» says held, wherever: so a held item of a
    /// blessing type counts in the bag as much as in its slot. A held alteration does not, the
    /// text speaking of an object; and an item that gives one of the item it is (its own
    /// template) is not refused by itself.
    /// </remarks>
    public static class BlessingRule
    {
        /// <summary>The file, relative to the content root.</summary>
        public const string AuthoredFile = "items/blessings.json";

        /// <summary>What the file says a blessing is.</summary>
        public sealed record Definition(IReadOnlySet<int> ItemTypes, IReadOnlySet<int> AlterationCategories)
        {
            public static readonly Definition None = new(new HashSet<int>(), new HashSet<int>());
        }

        private static Definition? _definition;
        private static readonly object _lock = new();

        public static Definition Current
        {
            get
            {
                lock (_lock) return _definition ??= Read();
            }
        }

        /// <summary>Reads the file's shape: «itemTypes» and «alterationCategories», arrays of numbers.</summary>
        internal static Definition Parse(JsonElement root)
        {
            static HashSet<int> Set(JsonElement root, string name)
            {
                var set = new HashSet<int>();
                if (root.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array)
                    foreach (var value in array.EnumerateArray())
                        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number > 0)
                            set.Add(number);
                return set;
            }
            return new Definition(Set(root, "itemTypes"), Set(root, "alterationCategories"));
        }

        private static Definition Read()
        {
            try
            {
                string path = Paths.ContentFile(AuthoredFile);
                if (!File.Exists(path)) return Definition.None;
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                return Parse(doc.RootElement);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Content] {AuthoredFile} is unreadable: {ex.Message}");
                return Definition.None;
            }
        }

        /// <summary>Read the file again.</summary>
        public static void Forget()
        {
            lock (_lock) _definition = null;
        }

        /// <summary>For tests: this definition instead of the file's, until <see cref="Forget"/>.</summary>
        internal static void Use(Definition definition)
        {
            lock (_lock) _definition = definition;
        }

        /// <summary>
        /// Whether a use is refused: it gives a blessing -- an item of a blessing type
        /// (<paramref name="givenItemTypes"/>) or an alteration whose category is or hangs from a
        /// blessing category (<paramref name="gainedCategories"/>, <paramref name="isUnder"/>) --
        /// while one of <paramref name="heldTypes"/> is a blessing type.
        /// </summary>
        public static bool Refuses(Definition rule, IEnumerable<int> givenItemTypes, IEnumerable<int> gainedCategories,
                                   IEnumerable<int> heldTypes, Func<int, int, bool>? isUnder = null)
        {
            if (rule.ItemTypes.Count == 0) return false;
            isUnder ??= (category, ancestor) => category == ancestor;
            bool gives = givenItemTypes.Any(rule.ItemTypes.Contains)
                         || gainedCategories.Any(c => rule.AlterationCategories.Any(a => isUnder(c, a)));
            return gives && heldTypes.Any(rule.ItemTypes.Contains);
        }

        /// <summary>
        /// The same for whoever is in session, using <paramref name="own"/>: the types of what he
        /// holds but the item used, and the alteration categories from the client's catalogue.
        /// </summary>
        public static bool Refuses(int own, IEnumerable<int> givenItemTypes, IEnumerable<int> gainedAlterations)
        {
            var rule = Current;
            if (rule.ItemTypes.Count == 0) return false;
            var held = Equipment.All(SessionContext.Current).Where(i => i.Quantity > 0 && i.Template != own)
                                    .Select(i => Forgemagic.TemplateOf(i.Template)?.Type ?? 0);
            var categories = gainedAlterations.Select(id => AlterationCatalogue.Of(id)?.Category ?? 0).Where(c => c > 0);
            return Refuses(rule, givenItemTypes, categories, held, AlterationCatalogue.IsUnder);
        }
    }
}
