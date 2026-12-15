using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The contributors' statues by the Amakna village zaap (content/world/contributor_statues.json):
    /// one NPC actor each, talked to for a sign that names its contributor in the player's language.
    /// JondoFix draws the statue in place of the actor's look and gives it the login as its name.
    /// </summary>
    /// <remarks>
    /// The file is read again when it changes, so a statue can be moved without a restart: the
    /// next map load shows it where the file says.
    /// </remarks>
    public static class ContributorStatues
    {
        public const string File = "world/contributor_statues.json";

        /// <summary>The statues' actor ids, one each from here down, apart from the map's NPCs and the portals' (-980000).</summary>
        public const long ContextBase = -970000;

        public sealed class Statue
        {
            public string Login { get; init; } = "";
            public string Role { get; init; } = "";

            /// <summary>The map it stands on: its own «map», else the file's.</summary>
            public long Map { get; init; }
            public int Cell { get; init; }

            /// <summary>Its own facing, else the file's.</summary>
            public int Orientation { get; init; }
            public int Npc { get; init; }
            public long ContextId { get; init; }

            /// <summary>The message its NPC speaks its sign with, its template's own: JondoFix shows the sign in its place.</summary>
            public int Message { get; init; }

            /// <summary>What its contributor did for the project, told by the statue, by language.</summary>
            public IReadOnlyDictionary<string, string> Deeds { get; init; } = new Dictionary<string, string>();

            /// <summary>
            /// A gate's: the one reply its question offers (its template's own), which takes whoever picks it
            /// to <see cref="ToMap"/> on <see cref="ToCell"/>. 0 for a statue that only speaks.
            /// </summary>
            public int Reply { get; init; }
            public long ToMap { get; init; }
            public int ToCell { get; init; }

            /// <summary>
            /// A gate's: the words its reply is shown with, by language. The client takes a reply's words from its
            /// template; JondoFix shows these instead while the gate's question is open (it is sent as the question's
            /// second parameter).
            /// </summary>
            public IReadOnlyDictionary<string, string> ReplyText { get; init; } = new Dictionary<string, string>();

            /// <summary>Its role's look: what the client draws without JondoFix, and where it is clicked with it.</summary>
            public string Look { get; init; } = "";
        }

        public sealed class Table
        {
            public long MapId { get; init; }
            public int Orientation { get; init; }
            public string Look { get; init; } = "";
            public IReadOnlyList<Statue> Statues { get; init; } = [];
            public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Texts { get; init; }
                = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        }

        private static readonly object Gate = new();
        private static Table? _table;
        private static DateTime _readAt;

        /// <summary>The file as it is now (read again when it changed); empty when it is missing or broken.</summary>
        public static Table Current
        {
            get
            {
                string path = Paths.ContentFile(File);
                var written = System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                lock (Gate)
                {
                    if (_table != null && written == _readAt) return _table;
                    _table = Read(path);
                    _readAt = written;
                    return _table;
                }
            }
        }

        public static IEnumerable<Statue> OnMap(long mapId)
        {
            return Current.Statues.Where(s => s.Map == mapId);
        }

        public static Statue? ByContext(long mapId, long contextId)
            => OnMap(mapId).FirstOrDefault(s => s.ContextId == contextId);

        /// <summary>
        /// The sign's words for a statue, in the player's language (Spanish when the file has not that one):
        /// its role's line naming the contributor, then on a line of its own what the statue tells of their work.
        /// </summary>
        public static string Sign(Statue statue, string? language)
        {
            string key = (language ?? "").Trim().ToLowerInvariant();
            string heading = statue.Login;
            if (Current.Texts.TryGetValue(statue.Role, out var byLanguage)
                && (byLanguage.TryGetValue(key, out var format) || byLanguage.TryGetValue("es", out format)))
                heading = format.Replace("{0}", statue.Login, StringComparison.Ordinal);
            if (!statue.Deeds.TryGetValue(key, out var deeds) && !statue.Deeds.TryGetValue("es", out deeds)
                || string.IsNullOrWhiteSpace(deeds))
                return heading;
            return heading + "\n" + deeds.Replace("{0}", statue.Login, StringComparison.Ordinal);
        }

        /// <summary>A gate's reply in the player's language (Spanish when the file has not that one); empty for a statue.</summary>
        public static string ReplyWords(Statue statue, string? language)
        {
            string key = (language ?? "").Trim().ToLowerInvariant();
            return statue.ReplyText.TryGetValue(key, out var words) || statue.ReplyText.TryGetValue("es", out words) ? words : "";
        }

        internal static Table Read(string path)
        {
            if (!System.IO.File.Exists(path))
            {
                Console.WriteLine($"[Statues] {File} is not there: no contributor statue.");
                return new Table();
            }
            try
            {
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
                return Parse(doc.RootElement);
            }
            catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or FormatException)
            {
                Console.WriteLine($"[Statues] {File} could not be read: {ex.Message}");
                return new Table();
            }
        }

        internal static Table Parse(JsonElement root)
        {
            var looks = new Dictionary<string, string>();
            if (root.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Object)
                foreach (var role in roles.EnumerateObject())
                    if (role.Value.TryGetProperty("look", out var roleLook)) looks[role.Name] = roleLook.GetString() ?? "";
            string fallback = root.TryGetProperty("look", out var rootLook) ? rootLook.GetString() ?? "" : "";
            long mapId = root.TryGetProperty("map", out var m) ? m.GetInt64() : 0;
            int orientation = root.TryGetProperty("orientation", out var o) ? o.GetInt32() : 1;
            var statues = new List<Statue>();
            if (root.TryGetProperty("statues", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var row in list.EnumerateArray())
                {
                    string login = row.TryGetProperty("login", out var l) ? l.GetString() ?? "" : "";
                    if (login.Length == 0) continue;
                    string roleName = row.TryGetProperty("role", out var r) ? r.GetString() ?? "" : "";
                    statues.Add(new Statue
                    {
                        Login = login,
                        Role = roleName,
                        Look = row.TryGetProperty("look", out var itsLook) && itsLook.GetString() is { Length: > 0 } its ? its
                            : looks.TryGetValue(roleName, out var own) && own.Length > 0 ? own : fallback,
                        Map = row.TryGetProperty("map", out var itsMap) ? itsMap.GetInt64() : mapId,
                        Cell = row.TryGetProperty("cell", out var c) ? c.GetInt32() : 0,
                        Orientation = row.TryGetProperty("orientation", out var facing) ? facing.GetInt32() : orientation,
                        Reply = row.TryGetProperty("reply", out var reply) ? reply.GetInt32() : 0,
                        ToMap = row.TryGetProperty("toMap", out var toMap) ? toMap.GetInt64() : 0,
                        ToCell = row.TryGetProperty("toCell", out var toCell) ? toCell.GetInt32() : 0,
                        ReplyText = row.TryGetProperty("replyText", out var replyText) && replyText.ValueKind == JsonValueKind.Object
                            ? replyText.EnumerateObject().ToDictionary(d => d.Name, d => d.Value.GetString() ?? "")
                            : new Dictionary<string, string>(),
                        Npc = row.TryGetProperty("npc", out var n) ? n.GetInt32() : 0,
                        Message = row.TryGetProperty("message", out var message) ? message.GetInt32() : 0,
                        Deeds = row.TryGetProperty("deeds", out var deeds) && deeds.ValueKind == JsonValueKind.Object
                            ? deeds.EnumerateObject().ToDictionary(d => d.Name, d => d.Value.GetString() ?? "")
                            : new Dictionary<string, string>(),
                        ContextId = ContextBase - 1 - statues.Count,
                    });
                }
            }
            var texts = new Dictionary<string, IReadOnlyDictionary<string, string>>();
            if (root.TryGetProperty("texts", out var byRole) && byRole.ValueKind == JsonValueKind.Object)
                foreach (var role in byRole.EnumerateObject())
                    texts[role.Name] = role.Value.EnumerateObject().ToDictionary(t => t.Name, t => t.Value.GetString() ?? "");
            var table = new Table
            {
                MapId = mapId,
                Orientation = orientation,
                Look = fallback,
                Statues = statues,
                Texts = texts,
            };
            Console.WriteLine($"[Statues] {statues.Count} contributor statue(s) on map {table.MapId}.");
            return table;
        }
    }
}
