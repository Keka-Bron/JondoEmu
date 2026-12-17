using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Il2CppInterop.Runtime;
using HarmonyLib;
using MelonLoader;
using UnityEngine;

namespace JondoFix
{
    /// <summary>
    /// The contributors' statues by the Amakna village zaap (content/world/contributor_statues.json,
    /// the file the server reads): the server places one NPC actor per statue, and this draws the
    /// statue in place of the actor's look and names it with the contributor's login.
    ///
    /// The statue is a gfx of the client's own (the Goultarminator Hall of Champions'), loaded from
    /// its map texture bundle at run time. It is drawn at the actor's feet with the actor's own
    /// render queue and sorting, so the client's ordering of the map (decor and entities by cell)
    /// puts it behind or before whatever stands there, as it does the actor.
    /// </summary>
    internal static class ContributorStatues
    {
        /// <summary>The server's ContributorStatues.ContextBase: the statues' actor ids go down from one below it.</summary>
        private const long ContextBase = -970000;

        private sealed class Row
        {
            public string Login = "";
            public long ContextId;
            public long Map;
            public int Cell;
            public int Gfx;
            public float Scale = 1f;
            public Color Tint = Color.white;
            public bool Flip;
        }

        private sealed class Drawn
        {
            public GameObject Entity;
            public GameObject Holder;
            public SpriteRenderer Statue;
            public Renderer[] Own = Array.Empty<Renderer>();
            public long Map;
            public int Cell;
            public int Queue = -1;
        }

        /// <summary>A piece of decoration of the statues' map: a map gfx drawn on a cell, with no actor of its own.</summary>
        private sealed class Decor
        {
            public long Map;
            public int Gfx;
            public int Cell;
            public float Scale = 1f;
            public Color Tint = Color.white;
            public bool Flip;
            /// <summary>Pixels the picture is raised (at scale 1) over its cell, else a pedestal's quarter width.</summary>
            public float? Lift;
            /// <summary>Added to its cell's render queue: drawn over (positive) or under (negative) what stands there.</summary>
            public int Layer;
            public GameObject Holder;
            public SpriteRenderer Renderer;
        }

        private static MelonLogger.Instance _log;
        private static string _path;
        private static DateTime _readAt;
        private static Dictionary<long, Row> _rows = new Dictionary<long, Row>();
        private static List<Decor> _decor = new List<Decor>();
        private static readonly Dictionary<long, Drawn> Shown = new Dictionary<long, Drawn>();
        private static readonly Dictionary<int, Sprite> Sprites = new Dictionary<int, Sprite>();
        private static readonly HashSet<int> Missing = new HashSet<int>();
        private static bool _dumped;

        /// <summary>The NPC messages the statues speak their sign with, one each.</summary>
        internal static HashSet<int> SignMessages = new HashSet<int>();

        /// <summary>The sign of the question just asked with that message (its first parameter), until the next question.</summary>
        internal static string PendingSign;

        /// <summary>
        /// The words the server sent for the reply of the gate whose question is open now, and until when they are put
        /// on the reply's label: the client writes its template's own words there as the window builds.
        /// </summary>
        internal static string PendingReply;
        internal static float ReplyUntil;

        /// <summary>Reads the file and gives each statue's NPC its contributor's login as its name.</summary>
        internal static void Load(MelonLogger.Instance log, string path)
        {
            _log = log;
            _path = path;
            Read();
        }

        private static void Read()
        {
            var rows = new Dictionary<long, Row>();
            var decor = new List<Decor>();
            try
            {
                if (!System.IO.File.Exists(_path))
                {
                    _log?.Msg($"[JondoFix] There is no {Path.GetFileName(_path)}: no contributor statue.");
                    _rows = rows;
                    return;
                }
                _readAt = System.IO.File.GetLastWriteTimeUtc(_path);
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(_path));
                var root = doc.RootElement;
                var roles = new Dictionary<string, (float scale, Color tint)>();
                if (root.TryGetProperty("roles", out var byRole))
                    foreach (var role in byRole.EnumerateObject())
                    {
                        float scale = role.Value.TryGetProperty("scale", out var s) ? s.GetSingle() : 1f;
                        var tint = Color.white;
                        if (role.Value.TryGetProperty("tint", out var t) && t.GetArrayLength() == 3)
                            tint = new Color(t[0].GetSingle(), t[1].GetSingle(), t[2].GetSingle(), 1f);
                        roles[role.Name] = (scale, tint);
                    }
                var messages = new HashSet<int>();
                long map = root.TryGetProperty("map", out var m) ? m.GetInt64() : 0;
                int index = 0;
                foreach (var statue in root.GetProperty("statues").EnumerateArray())
                {
                    string login = statue.TryGetProperty("login", out var l) ? l.GetString() ?? "" : "";
                    if (login.Length == 0) continue;
                    var row = new Row
                    {
                        Login = login,
                        ContextId = ContextBase - 1 - index++,
                        Gfx = statue.TryGetProperty("statue", out var g) ? g.GetInt32() : 0,
                        Map = statue.TryGetProperty("map", out var itsMap) ? itsMap.GetInt64() : map,
                        Cell = statue.TryGetProperty("cell", out var cell) ? cell.GetInt32() : 0,
                    };
                    string role = statue.TryGetProperty("role", out var r) ? r.GetString() ?? "" : "";
                    if (roles.TryGetValue(role, out var look)) { row.Scale = look.scale; row.Tint = look.tint; }
                    // A statue's own size, metal and facing, over its role's: the more a contributor gave, the
                    // larger and brighter, and no two neighbours cast alike.
                    if (statue.TryGetProperty("scale", out var size)) row.Scale = size.GetSingle();
                    if (statue.TryGetProperty("tint", out var own) && own.GetArrayLength() == 3)
                        row.Tint = new Color(own[0].GetSingle(), own[1].GetSingle(), own[2].GetSingle(), 1f);
                    row.Flip = statue.TryGetProperty("flip", out var flip) && flip.ValueKind == JsonValueKind.True;
                    if (statue.TryGetProperty("nameId", out var nameId)) JondoRenames.AddName(nameId.GetInt32(), login);
                    // The message its NPC speaks with: the sign the server sends with it is shown in its place.
                    if (statue.TryGetProperty("message", out var message)) messages.Add(message.GetInt32());
                    rows[row.ContextId] = row;
                }
                SignMessages = messages;
                if (root.TryGetProperty("decor", out var pieces) && pieces.ValueKind == JsonValueKind.Array)
                    foreach (var piece in pieces.EnumerateArray())
                    {
                        var d = new Decor
                        {
                            Map = piece.TryGetProperty("map", out var dm) ? dm.GetInt64() : map,
                            Gfx = piece.TryGetProperty("gfx", out var dg) ? dg.GetInt32() : 0,
                            Cell = piece.TryGetProperty("cell", out var dc) ? dc.GetInt32() : -1,
                            Scale = piece.TryGetProperty("scale", out var ds) ? ds.GetSingle() : 1f,
                            Flip = piece.TryGetProperty("flip", out var df) && df.ValueKind == JsonValueKind.True,
                            Lift = piece.TryGetProperty("lift", out var dl) ? dl.GetSingle() : (float?)null,
                            Layer = piece.TryGetProperty("layer", out var dy) ? dy.GetInt32() : 0,
                        };
                        if (piece.TryGetProperty("tint", out var dt) && dt.GetArrayLength() >= 3)
                            d.Tint = new Color(dt[0].GetSingle(), dt[1].GetSingle(), dt[2].GetSingle(),
                                dt.GetArrayLength() > 3 ? dt[3].GetSingle() : 1f);
                        if (d.Gfx > 0 && d.Cell >= 0) decor.Add(d);
                    }
                _log?.Msg($"[JondoFix] {rows.Count} contributor statue(s), {decor.Count} piece(s) of decoration.");
            }
            catch (Exception ex) { _log?.Warning($"[JondoFix] The statues could not be read: {ex.Message}"); }
            _rows = rows;
            // Drawn again with what the file says now.
            foreach (var d in Shown.Values) if (d.Holder != null) UnityEngine.Object.Destroy(d.Holder);
            Shown.Clear();
            foreach (var d in _decor) if (d.Holder != null) UnityEngine.Object.Destroy(d.Holder);
            _decor = decor;
        }

        /// <summary>Each frame after the client's: statues drawn for the actors that came, gone with those that left.</summary>
        internal static void Tick()
        {
            if (_path == null) return;
            int frame = Time.frameCount;
            if (frame % 120 == 0)
            {
                try
                {
                    if (System.IO.File.Exists(_path) && System.IO.File.GetLastWriteTimeUtc(_path) != _readAt) Read();
                }
                catch (Exception) { }
            }
            if (_rows.Count == 0) return;

            // The ones whose actor is gone (another map, a reload).
            List<long> gone = null;
            // And those whose sprite went with a bundle the client unloaded: drawn again, read anew.
            foreach (var pair in Shown)
                if (pair.Value.Entity == null || pair.Value.Holder == null || !pair.Value.Entity.activeInHierarchy
                    || pair.Value.Statue == null || pair.Value.Statue.sprite == null)
                    (gone ??= new List<long>()).Add(pair.Key);
            if (gone != null)
                foreach (long id in gone)
                {
                    if (Shown[id].Holder != null) UnityEngine.Object.Destroy(Shown[id].Holder);
                    Shown.Remove(id);
                }

            if (frame % 15 == 0) Find();
            foreach (var d in Shown.Values) Follow(d);
            Decorate();
            if (PendingReply != null && Time.realtimeSinceStartup < ReplyUntil) ShowReply();
        }

        /// <summary>A gate's one reply, on its label, in the words the server sent.</summary>
        private static void ShowReply()
        {
            try
            {
                var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UnityEngine.UIElements.UIDocument>());
                for (int i = 0; i < documents.Length; i++)
                {
                    var root = documents[i]?.TryCast<UnityEngine.UIElements.UIDocument>()?.rootVisualElement;
                    if (root == null) continue;
                    var label = UnityEngine.UIElements.UQueryExtensions.Q(root, "lbl_textReply", (string)null)
                        ?.TryCast<UnityEngine.UIElements.TextElement>();
                    if (label != null && label.text != PendingReply) label.text = PendingReply;
                }
            }
            catch (Exception) { }
        }

        /// <summary>
        /// The decoration of the map the statues stand on, while they do. Where a cell is on the scene and how
        /// deep it is drawn are read off the statues' own actors there: the grid's columns and rows go straight
        /// along x and y (a row half a column to the right every other one), and an actor's render queue (the 3.6
        /// client) or its order in the layer (the 3.8 one) is a base plus so much a cell. Nothing is drawn with fewer
        /// than two rows and two columns to measure.
        /// </summary>
        private static void Decorate()
        {
            long map = 0;
            int layer = 0;
            var points = new List<(float U, float V, Vector3 Pos, int Queue, int Order, int Cell)>();
            foreach (var d in Shown.Values)
            {
                if (d.Entity == null || d.Queue < 0) continue;
                if (map == 0) map = d.Map;
                if (d.Map != map) continue;
                int row = d.Cell / 14, col = d.Cell % 14;
                points.Add((col + (row & 1) / 2f, row, d.Entity.transform.position, d.Queue, d.Statue.sortingOrder, d.Cell));
                layer = d.Statue.sortingLayerID;
            }
            foreach (var piece in _decor)
                if (piece.Holder != null && piece.Map != map) { UnityEngine.Object.Destroy(piece.Holder); piece.Holder = null; }
            if (map == 0 || points.Count < 2) return;
            if (!Line(points.Select(p => (p.U, p.Pos.x)), out float x0, out float xu)) return;
            if (!Line(points.Select(p => (p.V, p.Pos.y)), out float y0, out float yv)) return;
            // The client orders a map's pictures by their cells, an actor among them: a cell's place in that order is
            // read between the statues standing before and after it.
            var queues = points.Select(p => (p.Cell, p.Queue)).Distinct().OrderBy(p => p.Cell).ToList();
            var orders = points.Select(p => (p.Cell, p.Order)).Distinct().OrderBy(p => p.Cell).ToList();
            bool ordered = orders.Any(p => p.Order != orders[0].Order);
            float z = points[0].Pos.z;
            // Placed again every time: the statues' actors are put on their cells a moment after they appear, so the
            // first fit, from a few of them, may be off; the more stand where they should, the truer it gets.
            foreach (var piece in _decor)
            {
                if (piece.Map != map) continue;
                if (piece.Holder == null)
                {
                    var sprite = SpriteOf(piece.Gfx);
                    if (sprite == null) continue;
                    var holder = new GameObject($"jondo_decor_{piece.Gfx}_{piece.Cell}");
                    var renderer = holder.AddComponent<SpriteRenderer>();
                    renderer.sprite = sprite;
                    renderer.color = piece.Tint;
                    renderer.flipX = piece.Flip;
                    holder.transform.localScale = new Vector3(piece.Scale, piece.Scale, 1f);
                    piece.Holder = holder;
                    piece.Renderer = renderer;
                }
                if (piece.Renderer == null || piece.Renderer.sprite == null) continue;
                int row = piece.Cell / 14, col = piece.Cell % 14;
                var rect = piece.Renderer.sprite.rect;
                float lift = piece.Lift ?? (rect.height / 2f - rect.width / 4f);
                if (piece.Lift.HasValue) lift += rect.height / 2f;
                piece.Holder.transform.position = new Vector3(x0 + xu * (col + (row & 1) / 2f), y0 + yv * row + lift * piece.Scale, z);
                int order = DepthAt(orders, piece.Cell) + (ordered ? piece.Layer : 0);
                if (piece.Renderer.sortingLayerID != layer) piece.Renderer.sortingLayerID = layer;
                if (piece.Renderer.sortingOrder != order) piece.Renderer.sortingOrder = order;
                int queue = DepthAt(queues, piece.Cell) + piece.Layer;
                try { if (piece.Renderer.material.renderQueue != queue) piece.Renderer.material.renderQueue = queue; } catch (Exception) { }
            }
            ReportDecor(map, points.Count);
        }

        /// <summary>How much of a map's decoration is up, once all of it is or now and then while it is not.</summary>
        private static void ReportDecor(long map, int statues)
        {
            int all = 0, drawn = 0, missing = 0;
            foreach (var piece in _decor)
            {
                if (piece.Map != map) continue;
                all++;
                if (piece.Holder != null) drawn++;
                else if (Missing.Contains(piece.Gfx)) missing++;
            }
            if (map == _decorReported && drawn == all) return;
            if (drawn < all && Time.frameCount % 600 != 0) return;
            _decorReported = drawn == all ? map : 0;
            _log?.Msg($"[JondoFix] Decoration of map {map}: {drawn} of {all} piece(s) drawn ({missing} without a picture), placed by {statues} statue(s).");
        }

        private static long _decorReported;

        /// <summary>
        /// A cell's depth: between those of the statues on the cells around it, in proportion; before the first or
        /// after the last, as much a cell from it as between those two.
        /// </summary>
        private static int DepthAt(List<(int Cell, int Depth)> order, int cell)
        {
            var first = order[0];
            var last = order[order.Count - 1];
            double step = last.Cell == first.Cell ? 0 : (last.Depth - first.Depth) / (double)(last.Cell - first.Cell);
            if (cell <= first.Cell) return first.Depth - (int)Math.Round(step * (first.Cell - cell));
            if (cell >= last.Cell) return last.Depth + (int)Math.Round(step * (cell - last.Cell));
            for (int i = 1; i < order.Count; i++)
            {
                if (order[i].Cell < cell) continue;
                var (c0, q0) = order[i - 1];
                var (c1, q1) = order[i];
                return c1 == c0 ? q0 : q0 + (int)Math.Round((q1 - q0) * (cell - c0) / (double)(c1 - c0));
            }
            return last.Depth;
        }

        /// <summary>The straight line through the points by least squares (y = a + b·x); false when x does not vary.</summary>
        private static bool Line(IEnumerable<(float X, float Y)> points, out float a, out float b)
        {
            var list = points.ToList();
            a = b = 0f;
            float mx = list.Average(p => p.X), my = list.Average(p => p.Y);
            float sxx = list.Sum(p => (p.X - mx) * (p.X - mx)), sxy = list.Sum(p => (p.X - mx) * (p.Y - my));
            if (sxx < 1e-3f) return false;
            b = sxy / sxx;
            a = my - b * mx;
            return true;
        }

        /// <summary>The statues' actors among the scene's entities, named by their id.</summary>
        private static void Find()
        {
            var entities = GameObject.Find("entities");
            if (entities == null) return;
            var t = entities.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                var c = t.GetChild(i);
                if (!c.name.StartsWith(ClientNames.ActorPrefix, StringComparison.Ordinal)) continue;
                int cut = c.name.LastIndexOf(ClientNames.BeforeActorId);
                if (cut < 0 || !long.TryParse(c.name.Substring(cut + 1), out long id)) continue;
                if (id > 0) id = -id;
                if (!_rows.TryGetValue(id, out var row) || Shown.ContainsKey(id)) continue;
                var sprite = SpriteOf(row.Gfx);
                if (sprite == null) continue;
                if (!_dumped)
                {
                    _dumped = true;
                    try { _log?.Msg("[JondoFix] Statue actor: " + SceneDump.Describe("entities", c.name)); } catch (Exception) { }
                }
                var holder = new GameObject("jondo_statue_" + row.Login);
                var statue = holder.AddComponent<SpriteRenderer>();
                statue.sprite = sprite;
                statue.color = row.Tint;
                statue.flipX = row.Flip;
                holder.transform.localScale = new Vector3(row.Scale, row.Scale, 1f);
                Shown[id] = new Drawn
                {
                    Entity = c.gameObject,
                    Holder = holder,
                    Statue = statue,
                    Own = c.GetComponentsInChildren<Renderer>(true).ToArray(),
                    Map = row.Map,
                    Cell = row.Cell,
                };
                Follow(Shown[id]);
            }
        }

        /// <summary>The statue at the actor's feet, with its queue and sorting; the actor's own look hidden.</summary>
        private static void Follow(Drawn d)
        {
            if (d.Entity == null || d.Holder == null) return;
            var rect = d.Statue.sprite.rect;
            float scale = d.Holder.transform.localScale.x;
            // The pedestal's centre on the actor's cell: about a quarter of its width above the picture's bottom.
            var feet = d.Entity.transform.position;
            d.Holder.transform.position = new Vector3(feet.x, feet.y + (rect.height / 2f - rect.width / 4f) * scale, feet.z);
            Renderer model = null;
            foreach (var own in d.Own)
            {
                if (own == null) continue;
                model ??= own;
                if (own.enabled) own.enabled = false;
            }
            if (model == null) return;
            if (d.Statue.sortingLayerID != model.sortingLayerID) d.Statue.sortingLayerID = model.sortingLayerID;
            if (d.Statue.sortingOrder != model.sortingOrder) d.Statue.sortingOrder = model.sortingOrder;
            try
            {
                int queue = model.sharedMaterial != null ? model.sharedMaterial.renderQueue : -1;
                d.Queue = queue;
                if (queue > 0 && d.Statue.material.renderQueue != queue) d.Statue.material.renderQueue = queue;
            }
            catch (Exception) { }
        }

        /// <summary>A texture bundle being read, and the statues' sprites being read out of it.</summary>
        private sealed class Loading
        {
            public AssetBundleCreateRequest Request;
            public AssetBundle Bundle;
            /// <summary>The client's own, already loaded when it was asked for: never unloaded here.</summary>
            public bool Borrowed;
            /// <summary>The loaded bundles being asked for one sprite, to find the client's among them.</summary>
            public List<(AssetBundle Bundle, AssetBundleRequest Request)> Probes;
            public int ProbeGfx;
            public readonly Dictionary<int, AssetBundleRequest> Assets = new Dictionary<int, AssetBundleRequest>();
        }

        private static readonly Dictionary<int, Loading> Bundles = new Dictionary<int, Loading>();
        private static int[] _bundleStarts;

        /// <summary>
        /// A map gfx as the client's 1x texture bundles hold it («…/textures/gfx/1x/<gfx>.png»), or null
        /// while it is being read. Read the way the client reads its own (LoadFromFileAsync, LoadAssetAsync):
        /// the synchronous calls are stripped from its build. Once every statue's sprite is out, the bundle
        /// is let go (its loaded objects stay) for the client to load it again whenever it wants.
        /// </summary>
        private static Sprite SpriteOf(int gfx)
        {
            if (Sprites.TryGetValue(gfx, out var known) && known != null) return known;
            if (gfx <= 0 || Missing.Contains(gfx)) return null;
            string folder = Path.Combine(Application.streamingAssetsPath, "Content", "Map", "Textures", "1x");
            try
            {
                int start = BundleOf(folder, gfx);
                if (start < 0) throw new FileNotFoundException("no texture bundle for it");
                if (!Bundles.TryGetValue(start, out var loading))
                {
                    Bundles[start] = new Loading
                    {
                        Request = AssetBundle.LoadFromFileAsync(Path.Combine(folder, $"mapgfx_1x_{start}_assets_all.bundle")),
                    };
                    return null;
                }
                if (loading.Bundle == null && loading.Probes == null)
                {
                    if (loading.Request == null || !loading.Request.isDone) return null;
                    loading.Bundle = loading.Request.assetBundle;
                    loading.Request = null;
                    if (loading.Bundle == null)
                    {
                        // Unity loads a bundle once: when the client has it open (its map draws from it) the
                        // request comes back empty. The client's bundles go by hashed names, so each one it
                        // has loaded is asked for this sprite, and the one that has it is read from.
                        loading.Probes = Probe(AssetPath(gfx));
                        loading.ProbeGfx = gfx;
                        return null;
                    }
                }
                if (loading.Bundle == null)
                {
                    foreach (var probe in loading.Probes) if (!probe.Request.isDone) return null;
                    foreach (var probe in loading.Probes)
                        if (probe.Request.asset != null && probe.Request.asset.TryCast<Sprite>() != null)
                        {
                            loading.Bundle = probe.Bundle;
                            loading.Borrowed = true;
                            loading.Assets[loading.ProbeGfx] = probe.Request;
                            break;
                        }
                    loading.Probes = null;
                    if (loading.Bundle == null) throw new FileNotFoundException($"its texture bundle ({start}) did not load");
                }
                if (!loading.Assets.TryGetValue(gfx, out var request))
                {
                    loading.Assets[gfx] = loading.Bundle.LoadAssetAsync(AssetPath(gfx), Il2CppType.Of<Sprite>());
                    return null;
                }
                if (!request.isDone) return null;
                var sprite = request.asset != null ? request.asset.TryCast<Sprite>() : null;
                if (sprite == null) throw new FileNotFoundException("no such sprite in its bundle");
                sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                if (sprite.texture != null) sprite.texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                Sprites[gfx] = sprite;
                LetGo(folder, start, loading);
                return sprite;
            }
            catch (Exception ex)
            {
                Missing.Add(gfx);
                _log?.Warning($"[JondoFix] Statue gfx {gfx}: {ex.Message}");
                return null;
            }
        }

        /// <summary>The bundle unloaded once no statue's sprite is still to be read out of it.</summary>
        private static void LetGo(string folder, int start, Loading loading)
        {
            foreach (int gfx in _rows.Values.Select(r => r.Gfx).Concat(_decor.Select(d => d.Gfx)))
                if (BundleOf(folder, gfx) == start && !Sprites.ContainsKey(gfx) && !Missing.Contains(gfx)) return;
            try { if (!loading.Borrowed) loading.Bundle?.Unload(false); }
            catch (Exception ex) { _log?.Warning($"[JondoFix] Statue bundle {start}: {ex.Message}"); }
            loading.Bundle = null;
            loading.Request = null;
            loading.Borrowed = false;
            Bundles.Remove(start);
        }

        private static string AssetPath(int gfx) => $"Assets/BuiltAssets/textures/gfx/1x/{gfx}.png";

        /// <summary>Every bundle the game has loaded asked for one asset (those of scenes left out).</summary>
        private static List<(AssetBundle Bundle, AssetBundleRequest Request)> Probe(string asset)
        {
            var probes = new List<(AssetBundle, AssetBundleRequest)>();
            var all = Resources.FindObjectsOfTypeAll(Il2CppType.Of<AssetBundle>());
            for (int i = 0; all != null && i < all.Length; i++)
            {
                var bundle = all[i]?.TryCast<AssetBundle>();
                if (bundle == null) continue;
                try
                {
                    if (bundle.isStreamedSceneAssetBundle) continue;
                    probes.Add((bundle, bundle.LoadAssetAsync(asset, Il2CppType.Of<Sprite>())));
                }
                catch (Exception) { }
            }
            return probes;
        }

        /// <summary>The bundle a gfx is in: the one with the largest first id not above it.</summary>
        private static int BundleOf(string folder, int gfx)
        {
            if (_bundleStarts == null)
            {
                var starts = new List<int>();
                foreach (string file in Directory.GetFiles(folder, "mapgfx_1x_*_assets_all.bundle"))
                {
                    string[] parts = Path.GetFileName(file).Split('_');
                    if (parts.Length > 2 && int.TryParse(parts[2], out int from)) starts.Add(from);
                }
                _bundleStarts = starts.ToArray();
            }
            int best = -1;
            foreach (int from in _bundleStarts) if (from <= gfx && from > best) best = from;
            return best;
        }
    }

    /// <summary>
    /// The statues' sign. The server asks a statue's question with its NPC message and the sign, in the
    /// player's language, as the question's first parameter;
    /// the message's own words have no place for it, so the bubble shows the sign instead of them.
    /// </summary>
    [HarmonyPatch(typeof(Il2CppCore.UILogic.NpcDialog.NpcDialog), "OnNpcDialogQuestion")]
    internal static class SignQuestionPatch
    {
        private static void Prefix(NpcQuestion param)
        {
            ContributorStatues.PendingSign = null;
            ContributorStatues.PendingReply = null;
            try
            {
                if (param == null || !ContributorStatues.SignMessages.Contains(param.MessageId())) return;
                var words = param.Words();
                if (words != null && words.Count > 0) ContributorStatues.PendingSign = words[0];
                if (words != null && words.Count > 1 && !string.IsNullOrEmpty(words[1]))
                {
                    ContributorStatues.PendingReply = words[1];
                    ContributorStatues.ReplyUntil = UnityEngine.Time.realtimeSinceStartup + 3f;
                }
            }
            catch (Exception) { }
        }
    }

    [HarmonyPatch(typeof(Il2CppCore.UILogic.NpcDialog.NpcDialog), "DisplayBubbleOnNpc")]
    internal static class SignBubblePatch
    {
        private static void Prefix(int messageId, ref string text)
        {
            if (ContributorStatues.SignMessages.Contains(messageId) && !string.IsNullOrEmpty(ContributorStatues.PendingSign))
                text = ContributorStatues.PendingSign;
        }
    }
}
