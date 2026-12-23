using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The interactives that open a document when pressed: signs, books, plaques.
    /// </summary>
    /// <remarks>
    /// The client shows them with a <c>kkt</c> that only carries the document's id; neither the title nor
    /// the text travel, it has them in its own table. It is measured in the capture of opening the
    /// Feca shield book: the client sends <c>iuu</c> and the server answers
    /// <c>kkt { f2: 217 }</c>.
    ///
    /// It lives in a separate file and not in the quest bindings because it is not a quest thing:
    /// a sign can be read with or without a quest, and what it does is leave a record that it has been
    /// read. That this record then opens an NPC's reply is the dialogue's business.
    /// </remarks>
    public static class Readables
    {
        public const string File = "world/readables.json";

        /// <summary>
        /// The skill a readable is declared and used with, «Leer». Measured in the eight readings of
        /// the captures -- the tavern's job offer, the three wanted posters of Srambad, the guilds'
        /// scroll, Vulkania's notice board and charter, the temple's three books --: the iwn that
        /// answers each iwo says 184, every one.
        /// </summary>
        public const int Skill = 184;

        /// <summary>A reading: the document and, if it has one, its accept question.</summary>
        public sealed class Readable
        {
            public int Document { get; init; }

            /// <summary>Also run this element's guarded InteractiveMessages hand-out after opening.</summary>
            public bool HandOut { get; init; }

            /// <summary>Optional eligibility to open this document.</summary>
            public string Criterion { get; init; } = "";

            /// <summary>
            /// The versions a character is given one of, always the same one (<see cref="PuzzleMarks.Variant"/>):
            /// the prison's scrolls show one of 24 riddles, «différente d'une personnage à l'autre».
            /// Empty for a reading everyone gets alike, <see cref="Document"/>.
            /// </summary>
            public int[] Documents { get; init; } = System.Array.Empty<int>();

            // The same console can reveal another page while a later quest is active.
            public int ActiveQuest { get; init; }
            public int QuestDocument { get; init; }

            public int DocumentFor(long character, Func<int, bool>? active = null)
            {
                if (ActiveQuest > 0 && QuestDocument > 0 && active?.Invoke(ActiveQuest) == true)
                    return QuestDocument;
                return Documents.Length == 0 ? Document : Documents[PuzzleMarks.Variant(character, Documents.Length)];
            }

            /// <summary>The question's sentence. Zero when the reading asks nothing.</summary>
            public int Question { get; init; }

            /// <summary>The reply that accepts. It is the one that leaves a record of having read.</summary>
            public int Accept { get; init; }

            /// <summary>The one that leaves without accepting. Optional.</summary>
            public int Decline { get; init; }

            /// <summary>
            /// The element type it is declared with, when it has one of its own: the Dofusarium's
            /// six statues are 465 to 470 in the tutorial capture's jss. Zero for the quest default, -1.
            /// </summary>
            public int Type { get; init; }

            /// <summary>
            /// The sights of a spyglass, each offered by a skill of its own and opening its own
            /// picture: Incarnam's two telescopes «Look Towards Astrub» (311) and the rest, each a
            /// fullscreen document of the client's (442 «Astrub»). Empty for a plain reading.
            /// </summary>
            public View[] Views { get; init; } = System.Array.Empty<View>();

            public bool Asks => Question != 0 && Accept != 0;

            /// <summary>
            /// The sight a use picks by its skill instance: the instances run from the element's own
            /// (<see cref="ViewInstance"/>), one per sight in the row's order. A lone sight is also
            /// picked by an instance of zero, an absent proto3 field.
            /// </summary>
            public View? ViewFor(int elementId, int skillInstanceId)
            {
                if (skillInstanceId == 0 && Views.Length == 1) return Views[0];
                for (int i = 0; i < Views.Length; i++)
                    if (ViewInstance(elementId, i) == skillInstanceId) return Views[i];
                return null;
            }
        }

        /// <summary>One sight of a spyglass: the skill it is offered with and the document it opens.</summary>
        public readonly record struct View(int Skill, int Document);

        /// <summary>
        /// The skill instance of a spyglass's sight: the element's own, then the next ones, as the
        /// registry gives an element with several skills its contiguous instances.
        /// </summary>
        public static int ViewInstance(int elementId, int index) => Interactives.SkillInstanceOf(elementId) + index;

        /// <summary>
        /// Swapped whole on a reload, never changed in place: maps being built read it from other
        /// threads without the lock.
        /// </summary>
        private static volatile Dictionary<(long Map, int Element), Readable> _porElemento
            = new Dictionary<(long, int), Readable>();

        /// <summary>
        /// Whether the signs are read in and safe to use. Volatile because the fast path in
        /// <see cref="Ensure"/> reads it outside the lock, and raised LAST.
        /// </summary>
        private static volatile bool _loaded;
        private static readonly object _lock = new object();

        /// <summary>
        /// Reads the file, once per run. Kept as a separate call so the server pays for it at
        /// boot, with its log line, and not on the first sign somebody reads.
        /// </summary>
        public static void Load() => Ensure();

        /// <summary>Reads the file again (the content reload): a sign written since the start can be read.</summary>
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
                try
                {
                    Read();
                }
                finally
                {
                    _loaded = true;   // in a finally so a missing file counts as tried
                }
            }
        }

        private static void Read()
        {
            var fresh = new Dictionary<(long, int), Readable>();
            Read(fresh);
            _porElemento = fresh;
        }

        private static void Read(Dictionary<(long, int), Readable> into)
        {
            string path = Paths.ContentFile(File);

            if (!System.IO.File.Exists(path))
            {
                Console.WriteLine($"[Readables] {File} is not there: no poster can be read.");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("readables", out var list)
                    || list.ValueKind != JsonValueKind.Array)
                {
                    return;
                }

                foreach (var row in list.EnumerateArray())
                {
                    long map = Number(row, "map");
                    int element = (int)Number(row, "element");
                    int document = (int)Number(row, "document");
                    var documents = new List<int>();
                    if (row.TryGetProperty("documents", out var versions) && versions.ValueKind == JsonValueKind.Array)
                        foreach (var version in versions.EnumerateArray())
                            if (version.TryGetInt32(out int d) && d > 0) documents.Add(d);

                    var views = new List<View>();
                    if (row.TryGetProperty("views", out var sights) && sights.ValueKind == JsonValueKind.Array)
                        foreach (var sight in sights.EnumerateArray())
                        {
                            if (sight.ValueKind != JsonValueKind.Object) continue;
                            int skill = (int)Number(sight, "skill");
                            int shows = (int)Number(sight, "document");
                            if (skill > 0 && shows > 0) views.Add(new View(skill, shows));
                        }

                    if (element == 0 || (document == 0 && documents.Count == 0 && views.Count == 0)) continue;
                    into[(map, element)] = new Readable
                    {
                        Document = document != 0 ? document : documents.Count > 0 ? documents[0] : views[0].Document,
                        Criterion = row.TryGetProperty("criterion", out var criterion)
                            && criterion.ValueKind == JsonValueKind.String ? criterion.GetString() ?? "" : "",
                        ActiveQuest = (int)Number(row, "activeQuest"),
                        QuestDocument = (int)Number(row, "questDocument"),
                        HandOut = row.TryGetProperty("handOut", out var handOut) && handOut.ValueKind == JsonValueKind.True,
                        Documents = documents.ToArray(),
                        Views = views.ToArray(),
                        Question = (int)Number(row, "question"),
                        Accept = (int)Number(row, "accept"),
                        Decline = (int)Number(row, "decline"),
                        Type = (int)Number(row, "type"),
                    };
                }

                Console.WriteLine($"[Readables] {into.Count} interactive(s) with a document.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Readables] Could not read {File}: {ex.Message}");
            }
        }

        /// <summary>This element's document, or zero if it opens none.</summary>
        /// <remarks>
        /// It is asked first by the exact map and then with map zero, which means «on
        /// any». The tavern sign carries the SAME element id on the two adjacent
        /// maps, because the building takes up both cells, and without the second question the
        /// same row would have to be written twice.
        /// </remarks>
        public static Readable? Of(long mapId, int elementId)
        {
            Ensure();
            if (_porElemento.TryGetValue((mapId, elementId), out var lectura)) return lectura;
            return _porElemento.TryGetValue((0, elementId), out lectura) ? lectura : null;
        }

        /// <summary>The elements of this map that open a document.</summary>
        /// <remarks>
        /// The actor list needs it: without declaring them there the client does not draw them as
        /// pressable, and then however well the server answers the click does not matter, because none
        /// arrives. It includes the map-zero ones, which hold on any.
        /// </remarks>
        public static IEnumerable<int> OnMap(long mapId)
        {
            Ensure();
            foreach (var ((map, element), _) in _porElemento)
            {
                if (map == mapId || map == 0) yield return element;
            }
        }

        private static long Number(JsonElement row, string name)
            => row.TryGetProperty(name, out var value) && value.TryGetInt64(out long number) ? number : 0;
    }
}
