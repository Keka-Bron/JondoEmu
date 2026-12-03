using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The time explosives of «La expansión godélica» (content/quests/time_explosives.json).
    /// </summary>
    /// <remarks>
    /// The outpost's workshop makes one kind of explosive at a time, a different one each time
    /// (Dofus pour les noobs: «l'atelier ne propose qu'un seul type d'explosif, choisi au
    /// hasard»). Each kind is set off with its own detonator; whoever carries more than one
    /// explosive, or uses the wrong detonator, is thrown out of the dimension. The last place is
    /// guarded: the guardians come out on the first explosive, and the detonator is set off once
    /// they are beaten.
    /// </remarks>
    public static class TimeExplosives
    {
        public const string File = "quests/time_explosives.json";

        /// <summary>One kind: the workshop skill that makes it, the explosive, its detonator skill and item.</summary>
        public sealed record Kind(int CraftSkill, int Explosive, int DetonatorSkill, int Detonator);

        /// <summary>
        /// A place an explosive is set off at, the objective it closes, and for a guarded one the
        /// objective of beating its guardians and the mark their defeat leaves.
        /// </summary>
        public sealed record Place(long Map, int Element, int Objective, int GuardedBy, int BeatenMark);

        /// <summary>Who comes out of a guarded place: the first monster and the rest of its group.</summary>
        public sealed record Guardians(int Monster, int[] With);

        public sealed record Book(int Quest, long WorkshopMap, int[] WorkshopElements, Kind[] Kinds,
                                  Place[] Places, Guardians Guardians, long ExpelMap, int ExpelCell)
        {
            public static readonly Book Empty = new Book(0, 0, Array.Empty<int>(), Array.Empty<Kind>(),
                                                         Array.Empty<Place>(), new Guardians(0, Array.Empty<int>()), 0, 0);
        }

        /// <summary>What a detonator used on a place comes to.</summary>
        public enum Verdict
        {
            /// <summary>Nothing to set off, or no such detonator: nothing happens.</summary>
            Nothing,
            /// <summary>More than one explosive carried, or the wrong detonator: out of the dimension.</summary>
            Expel,
            /// <summary>One explosive and its own detonator: it goes off.</summary>
            Detonate,
        }

        private static volatile Book _book = Book.Empty;
        private static volatile bool _loaded;
        private static readonly object _lock = new object();

        /// <summary>The workshop skill each character is offered now, rolled when first asked.</summary>
        private static readonly ConcurrentDictionary<long, int> _rolled = new ConcurrentDictionary<long, int>();

        public static Book Current
        {
            get { Ensure(); return _book; }
        }

        public static void Forget()
        {
            lock (_lock) _loaded = false;
        }

        /// <summary>Replaces the book; for the tests.</summary>
        public static void Use(Book book)
        {
            lock (_lock)
            {
                _book = book;
                _loaded = true;
            }
            _rolled.Clear();
        }

        public static bool IsWorkshop(long map, int element)
        {
            var book = Current;
            return book.WorkshopMap == map && Array.IndexOf(book.WorkshopElements, element) >= 0;
        }

        public static Place PlaceAt(long map, int element)
            => Current.Places.FirstOrDefault(p => p.Map == map && p.Element == element);

        public static Kind OfDetonatorSkill(int skill) => Current.Kinds.FirstOrDefault(k => k.DetonatorSkill == skill);

        /// <summary>Whether a workshop skill is one that makes an explosive.</summary>
        public static bool IsCraftSkill(int skill) => Current.Kinds.Any(k => k.CraftSkill == skill);

        /// <summary>The workshop skill this character is offered, rolled the first time.</summary>
        public static int RolledFor(long characterId, Random random = null)
        {
            var kinds = Current.Kinds;
            if (kinds.Length == 0) return 0;
            return _rolled.GetOrAdd(characterId, _ => kinds[(random ?? Random.Shared).Next(kinds.Length)].CraftSkill);
        }

        /// <summary>
        /// Another kind after an explosive went off: never the same one twice in a row, so that what
        /// is left over from before cannot be set off again.
        /// </summary>
        public static int Reroll(long characterId, Random random = null)
        {
            var kinds = Current.Kinds;
            if (kinds.Length == 0) return 0;
            _rolled.TryGetValue(characterId, out int before);
            var others = kinds.Where(k => k.CraftSkill != before).ToArray();
            if (others.Length == 0) others = kinds;
            int next = others[(random ?? Random.Shared).Next(others.Length)].CraftSkill;
            _rolled[characterId] = next;
            return next;
        }

        /// <summary>
        /// A detonator used: <paramref name="held"/> says how many of each explosive is carried.
        /// Nothing without an explosive or without that detonator; thrown out with more than one
        /// explosive or with another kind's; set off with exactly its own.
        /// </summary>
        public static Verdict Judge(Kind used, Func<int, int> held, bool hasDetonator)
        {
            if (used == null || !hasDetonator) return Verdict.Nothing;
            int total = Current.Kinds.Sum(k => held(k.Explosive));
            if (total == 0) return Verdict.Nothing;
            return total == 1 && held(used.Explosive) == 1 ? Verdict.Detonate : Verdict.Expel;
        }

        /// <summary>Reads the book from JSON text; public for the tests.</summary>
        public static Book Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            int quest = root.GetProperty("quest").GetInt32();
            var workshop = root.GetProperty("workshop");
            var kinds = root.GetProperty("kinds").EnumerateArray().Select(k => new Kind(
                k.GetProperty("craftSkill").GetInt32(), k.GetProperty("explosive").GetInt32(),
                k.GetProperty("detonatorSkill").GetInt32(), k.GetProperty("detonator").GetInt32())).ToArray();
            var places = root.GetProperty("places").EnumerateArray().Select(p => new Place(
                p.GetProperty("map").GetInt64(), p.GetProperty("element").GetInt32(), p.GetProperty("objective").GetInt32(),
                p.TryGetProperty("guardedBy", out var g) ? g.GetInt32() : 0,
                p.TryGetProperty("beatenMark", out var m) ? m.GetInt32() : 0)).ToArray();
            var guardians = root.GetProperty("guardians");
            var expel = root.GetProperty("expelTo");
            var book = new Book(quest, workshop.GetProperty("map").GetInt64(),
                workshop.GetProperty("elements").EnumerateArray().Select(e => e.GetInt32()).ToArray(),
                kinds, places,
                new Guardians(guardians.GetProperty("monster").GetInt32(),
                              guardians.GetProperty("with").EnumerateArray().Select(e => e.GetInt32()).ToArray()),
                expel.GetProperty("map").GetInt64(), expel.GetProperty("cell").GetInt32());
            if (book.Places.Any(p => p.GuardedBy != 0 && p.BeatenMark == 0))
                throw new FormatException("a guarded place needs the mark its guardians' defeat leaves");
            if (book.Kinds.Select(k => k.CraftSkill).Distinct().Count() != book.Kinds.Length
                || book.Kinds.Select(k => k.DetonatorSkill).Distinct().Count() != book.Kinds.Length)
                throw new FormatException("each kind needs a workshop skill and a detonator skill of its own");
            return book;
        }

        private static void Ensure()
        {
            if (_loaded) return;
            lock (_lock)
            {
                if (_loaded) return;
                string path = Paths.ContentFile(File);
                var book = Book.Empty;
                if (System.IO.File.Exists(path))
                {
                    try { book = Parse(System.IO.File.ReadAllText(path)); }
                    catch (Exception e) { Console.WriteLine($"[Content] {File}: {e.Message}"); }
                }
                _book = book;
                _loaded = true;
            }
        }
    }
}
