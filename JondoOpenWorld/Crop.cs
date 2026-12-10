using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MelonLoader;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// A standing piece is drawn whole by its own map, however tall. The game never shows more of it than its
    /// map's screen: a tower on the upper rows is cut by the top of the screen, and the map above was painted
    /// without it (grass and fences where the tower would rise). Side by side the tower covers that ground and
    /// whoever walks on it. Such a piece is replaced by a copy of it, drawn whole, that turns translucent only while
    /// the character is behind it (FadeBehind), as Wakfu does. The older rule (_fadeTall off) cut the copy at its
    /// own map's edge with a short fade, and the map above kept its own sketch of the row under it, cut the other
    /// way: roofs looked cut and blurred. A piece the map above draws too (a sketch with the same box) stays whole.
    /// Ctrl+F11 draws every piece whole again, with no fade.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static bool _cropTall = true;
        private static float _tallRise = 150f;                      // a piece that rises less than this over the map above stays whole
        private static float _fadeBelow = 40f, _fadeAbove = 80f;    // the band of the fade, around the cut
        private static GameObject _cropRoot;
        // As Wakfu does: a tall piece is drawn whole, and only while the character walks behind it does it turn
        // translucent. Cutting it at its map's edge (the older rule, _fadeTall off) showed roofs cut and blurred.
        private static bool _fadeTall = true;
        private const float WholeCut = 1e7f;                        // the "cut" of a piece kept whole
        // Off (1): faded, a whole tall piece showed as a ghost of itself, and the ground painted in its sprite as a
        // pale box with straight edges over the real ground (the gate north of Astrub's tower). The game draws its
        // buildings solid. "behind 0.35" brings the fade back.
        internal static float _behindAlpha = 1f;

        internal static int _cropWatch, _cropWatchPiece;
        private sealed class Crop
        {
            public GameObject Go;
            public MeshRenderer Rend;
            public Mesh Mesh;
            public MeshRenderer Layer;      // the renderer the piece belongs to
            public Mesh LayerMesh;
            public int IndexAt;             // where the piece starts in the layer's index buffer
            public int Sub = -1;            // the submesh that holds it now
            public int Piece;               // which piece of the layer, cut where (in its map's coordinates), which side kept
            public float CutMap;
            public bool Above;
            public int Stamp;               // the last cull that asked for it
            public IntPtr MeshPtr;
            public bool Tall;               // kept whole: fades while the character is behind it
            public Material Mat;            // the material it draws with now (set by SyncCrop)
            public int MatVersion = -1;     // _matVersion when it was read
            public Color[] Base;
            public Vector3[] Verts;         // the copy's own triangles, to know whether they cover the character
            public int[] Tris;
            public float Alpha = 1f;
            public float Nudge;             // how much nearer the camera than its layer (the pieces' order, below)
            public Transform LayerT, GoT;   // kept: each read of .transform is a new object in the game's heap
            public GameObject LayerGo;
        }
        // Two pieces of one submesh (a neighbour's houses side by side, never ordered again by the client) draw in
        // the order of their indices. Their copies are renderers of their own with the same material and queue,
        // which the engine then orders by distance to the camera: all at the same depth, in no order at all, and one
        // house's front showed over the next house until the map became the current one and the client gave each
        // its own queue (a gable gone at the step). Each copy stands nearer the camera by its place in the indices.
        private const float NudgePerIndex = 2e-5f;      // a triangle apart is 6e-5: more than a float's step at the camera's 100
        private static readonly List<Crop> Crops = new List<Crop>();
        private static readonly List<string> CropNotes = new List<string>();
        private static readonly List<string> TallNotes = new List<string>();
        public static int CropFailures;
        public static string LastCropError = "";

        private struct CropVertex { public Vector3 P; public Vector2 Uv; public Color C; }

        private static CropVertex Between(CropVertex a, CropVertex b, float y)
        {
            float t = (y - a.P.y) / (b.P.y - a.P.y);
            return new CropVertex { P = Vector3.LerpUnclamped(a.P, b.P, t), Uv = Vector2.LerpUnclamped(a.Uv, b.Uv, t), C = Color.LerpUnclamped(a.C, b.C, t) };
        }

        /// <summary>The part of a polygon below (or above) a height.</summary>
        private static void Clip(List<CropVertex> poly, float y, bool below, List<CropVertex> result)
        {
            result.Clear();
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Count];
                bool ina = below ? a.P.y <= y : a.P.y >= y, inb = below ? b.P.y <= y : b.P.y >= y;
                if (ina) result.Add(a);
                if (ina != inb) result.Add(Between(a, b, y));
            }
        }

        private static int[] SubIndices(Mesh mesh, int s)
        {
            try { return Managed(mesh.GetIndices(s)); }
            catch (NotSupportedException) { return Managed(mesh.GetTriangles(s)); }
        }

        private static Color[] Colors(Mesh mesh, int count)
        {
            try
            {
                var c = Managed(mesh.colors);
                if (c != null && c.Length == count) return c;
            }
            catch { }
            try
            {
                var list = new Il2CppSystem.Collections.Generic.List<Color>();
                mesh.GetColors(list);
                if (list.Count != count) return null;
                var c = new Color[count];
                for (int i = 0; i < count; i++) c[i] = list[i];
                return c;
            }
            catch { return null; }
        }

        /// <summary>The copy of one piece of a layer, cut at a world height: what is under it, or (above) what is over
        /// it. Null when it cannot be made.</summary>
        private static Crop MakeCrop(LayerPieces l, Vector3[] verts, Vector2[] uvs, int piece, float cutWorld, bool above)
        {
            try
            {
                var mf = l.Mf; var mesh = l.Mesh; var p = l.P; var cols = p.Cols;
                var layer = mf.GetComponent<MeshRenderer>();
                if (layer == null || uvs == null || cols == null || verts == null || !p.First.TryGetValue(piece, out int start)) return null;
                var t = mf.transform;
                float cut = t.InverseTransformPoint(new Vector3(t.position.x, cutWorld, t.position.z)).y;
                float low = cut - _fadeBelow, top = cut + _fadeAbove;
                var P = new List<Vector3>(); var U = new List<Vector2>(); var C = new List<Color>(); var I = new List<int>();
                var tri = new List<CropVertex>(4); var kept = new List<CropVertex>(6); var part = new List<CropVertex>(6);
                void Emit(List<CropVertex> poly, bool fade)
                {
                    if (poly.Count < 3) return;
                    int first = P.Count;
                    foreach (var v in poly)
                    {
                        var c = v.C;
                        if (fade && top > low) c.a *= Mathf.Clamp01(above ? (v.P.y - low) / (top - low) : (top - v.P.y) / (top - low));
                        P.Add(v.P); U.Add(v.Uv); C.Add(c);
                    }
                    for (int k = 1; k + 1 < poly.Count; k++) { I.Add(first); I.Add(first + k); I.Add(first + k + 1); }
                }
                // A piece is one run of triangles.
                for (int k = start; k + 2 < p.Tris.Length && p.Comp[p.Tris[k]] == piece; k += 3)
                {
                    tri.Clear();
                    for (int n = 0; n < 3; n++)
                    {
                        int v = p.Tris[k + n];
                        tri.Add(new CropVertex { P = verts[v], Uv = uvs[v], C = cols[v] });
                    }
                    // The solid part beyond the band, then the band, where it fades.
                    Clip(tri, above ? low : top, !above, kept);
                    if (kept.Count < 3) continue;
                    Clip(kept, above ? top : low, !above, part); Emit(part, false);
                    Clip(kept, above ? top : low, above, part); Emit(part, true);
                }
                int sub = 0;
                while (sub + 1 < p.IndexStart.Length && p.SubStart[sub + 1] <= start) sub++;
                int indexAt = p.IndexStart[sub] + start - p.SubStart[sub];
                if (I.Count == 0) return null;

                var m = new Mesh { name = "OpenWorld crop" };
                m.vertices = P.ToArray();
                m.uv = U.ToArray();
                m.colors = C.ToArray();
                var indices = I.ToArray();
                try { m.SetIndices(indices, MeshTopology.Triangles, 0); }
                catch (NotSupportedException) { m.SetTriangles(indices, 0); }
                try { m.RecalculateBounds(); } catch { }

                if (_cropRoot == null) _cropRoot = new GameObject("OpenWorld Crops");
                var go = new GameObject("OpenWorld crop") { layer = mf.gameObject.layer };
                go.transform.SetParent(_cropRoot.transform, false);
                float nudge = indexAt * NudgePerIndex;
                var at0 = t.position;
                go.transform.position = new Vector3(at0.x, at0.y, at0.z - nudge);
                go.transform.rotation = t.rotation;
                go.transform.localScale = t.lossyScale;
                go.AddComponent<MeshFilter>().sharedMesh = m;
                var rend = go.AddComponent<MeshRenderer>();
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
                var crop = new Crop { Go = go, Rend = rend, Mesh = m, Layer = layer, LayerMesh = mesh, IndexAt = indexAt, Piece = piece, Above = above, MeshPtr = mesh.Pointer, Nudge = nudge };
                SyncCrop(crop, true);
                Crops.Add(crop);
                return crop;
            }
            catch (Exception ex)
            {
                CropFailures++;
                LastCropError = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }

        public static int CropMaterialsFollowed;
        private static readonly Dictionary<IntPtr, Material[]> LayerMats = new Dictionary<IntPtr, Material[]>();
        private static int _layerMatsFrame = -1;
        private static IntPtr _liveLayer;
        private static int _liveLayerFrame = -1;
        /// <summary>The current map's sortable layer, whose materials the client swaps as it orders the map.</summary>
        private static IntPtr LiveLayer()
        {
            if (_liveLayerFrame == _frame) return _liveLayer;
            _liveLayerFrame = _frame; _liveLayer = IntPtr.Zero;
            try { var m = Main(); var k = m != null ? m.dfkk : null; if (k != null) _liveLayer = k.Pointer; } catch { }
            return _liveLayer;
        }

        /// <summary>A layer's materials as they are this frame (read once a frame however many copies it has).</summary>
        private static Material[] LayerMaterials(MeshRenderer layer)
        {
            if (_layerMatsFrame != _frame) { LayerMats.Clear(); _layerMatsFrame = _frame; }
            if (!LayerMats.TryGetValue(layer.Pointer, out var mats)) LayerMats[layer.Pointer] = mats = layer.sharedMaterials;
            return mats;
        }

        /// <summary>The submesh whose range holds an index position now (the client moves the ranges as it orders the map).</summary>
        private static int SlotHolding(Mesh mesh, int indexAt, int hint)
        {
            int count = SubMeshCountOf(mesh);
            bool Holds(int s)
            {
                if (s < 0 || s >= count) return false;
                var d = SubMeshOf(mesh, s);
                return indexAt >= d.start && indexAt < d.start + d.count;
            }
            if (Holds(hint)) return hint;
            for (int s = 0; s < count; s++) if (Holds(s)) return s;
            return -1;
        }

        /// <summary>A copy draws with the material of the submesh its piece is in, so it keeps the piece's place in the depth order.</summary>
        private static void SyncCrop(Crop c, bool refresh)
        {
            int sub = SlotHolding(c.LayerMesh, c.IndexAt, c.Sub);
            if (sub != c.Sub) refresh = true;
            if (sub < 0) return;
            c.Sub = sub;
            // The client keeps two sets of materials for the current map's sortable layer and swaps them each time
            // it orders the map (every step of an actor): a copy left with the set of a moment ago drew with a
            // material now on another slot, with that slot's queue - a house over its own door. That layer's slot
            // is read every frame; a neighbour's materials change only when the mod changes them (_matVersion).
            if (refresh || c.Mat == null || c.MatVersion != _matVersion || (_liveInTick && c.Layer.Pointer == LiveLayer()))
            {
                var mats = LayerMaterials(c.Layer);
                var mat = sub < mats.Length ? mats[sub] ?? TakenMaterial(c.Layer, sub) : null;
                c.MatVersion = _matVersion;
                if (mat != null && (c.Mat == null || c.Mat.Pointer != mat.Pointer)) { c.Rend.sharedMaterial = mat; c.Mat = mat; CropMaterialsFollowed++; }
            }
            if (!refresh) return;
            if (c.Rend.sortingLayerID != c.Layer.sortingLayerID) c.Rend.sortingLayerID = c.Layer.sortingLayerID;
            if (c.Rend.sortingOrder != c.Layer.sortingOrder) c.Rend.sortingOrder = c.Layer.sortingOrder;
        }

        public static int CropsAfterOrderFixed;
        private static int _afterOrderAt = -10;      // Unity's frame count at the last call
        private static bool _liveInTick = true;

        /// <summary>
        /// Right after the current map's LateUpdate, where the client orders the map and swaps its sortable layer's
        /// two sets of materials: the copies cut from that layer take their slot's material as it is now. The mod's
        /// own LateUpdate runs before the client's, so a copy synced only there drew the frame of every swap with
        /// the other set's material (another queue), and the next one right: while a character walks the client
        /// orders the map every other frame, and a house blinked over its own door for as long as it walked.
        /// </summary>
        internal static void CropsAfterOrder(MapRenderer main)
        {
            if (_mode == 0 || (Crops.Count == 0 && OverlayCopies.Count == 0) || ReferenceEquals(main, null)) return;
            _afterOrderAt = Time.frameCount;
            IntPtr live = IntPtr.Zero;
            try { var k = main.dfkk; if (k != null) live = k.Pointer; } catch { }
            if (live == IntPtr.Zero) return;
            Material[] mats = null;
            foreach (var c in Crops)
            {
                try
                {
                    if (ReferenceEquals(c.Layer, null) || c.Layer.Pointer != live || !Alive(c.Go) || !Alive(c.LayerMesh)) continue;
                    mats ??= c.Layer.sharedMaterials;
                    int sub = SlotHolding(c.LayerMesh, c.IndexAt, c.Sub);
                    if (sub < 0) continue;
                    c.Sub = sub;
                    var mat = sub < mats.Length ? mats[sub] ?? TakenMaterial(c.Layer, sub) : null;
                    if (mat != null && (c.Mat == null || c.Mat.Pointer != mat.Pointer)) { c.Rend.sharedMaterial = mat; c.Mat = mat; CropsAfterOrderFixed++; }
                }
                catch { }
            }
            // The faded copies of that layer's overlays follow it the same way.
            foreach (var o in OverlayCopies)
            {
                try
                {
                    if (ReferenceEquals(o.Layer, null) || o.Layer.Pointer != live || o.Sub < 0 || !Alive(o.Go) || !Alive(o.LayerMesh)) continue;
                    mats ??= o.Layer.sharedMaterials;
                    int sub = SlotHolding(o.LayerMesh, o.IndexAt, o.Sub);
                    if (sub < 0) continue;
                    o.Sub = sub;
                    var mat = sub < mats.Length ? mats[sub] ?? TakenMaterial(o.Layer, sub) : null;
                    if (mat != null && (o.Mat == null || o.Mat.Pointer != mat.Pointer)) { o.Rend.sharedMaterial = mat; o.Mat = mat; CropsAfterOrderFixed++; }
                }
                catch { }
            }
        }

        /// <summary>Every frame: the copies follow their layers (shown, place, material).</summary>
        private static void CropTick()
        {
            // The current map's layer is read after the client's LateUpdate (CropsAfterOrder); here only while
            // that is not running.
            _liveInTick = Time.frameCount - _afterOrderAt > 2;
            if (_cropWatch > 0) _cropWatch--;
            Vector3? player = null;
            try { var pl = Player(); if (Alive(pl)) player = PositionOf(pl); } catch { }
            for (int i = Crops.Count - 1; i >= 0; i--)
            {
                var c = Crops[i];
                try
                {
                    if (!Alive(c.Go)) { Crops.RemoveAt(i); continue; }
                    if (!Alive(c.Layer) || !Alive(c.LayerMesh))
                    {
                        UnityEngine.Object.Destroy(c.Go);
                        if (c.Mesh != null) UnityEngine.Object.Destroy(c.Mesh);
                        Crops.RemoveAt(i);
                        continue;
                    }
                    if (ReferenceEquals(c.LayerT, null)) { c.LayerT = c.Layer.transform; c.LayerGo = c.Layer.gameObject; c.GoT = c.Go.transform; }
                    bool on = EnabledOf(c.Layer) && ActiveInHierarchyOf(c.LayerGo);
                    if (ActiveSelfOf(c.Go) != on) c.Go.SetActive(on);
                    if (!on) continue;
                    // A map change recentres the world and moves every map: the copy goes with its layer.
                    var lp = PositionOf(c.LayerT); var gp = PositionOf(c.GoT);
                    lp.z -= c.Nudge;
                    if (gp.x != lp.x || gp.y != lp.y || gp.z != lp.z) c.GoT.position = lp;
                    SyncCrop(c, (_frame + i) % 30 == 0);
                    if (_cropWatch > 0 && c.Piece == _cropWatchPiece)
                    {
                        var lm = LayerMaterials(c.Layer); var cm = c.Mat;
                        var d = SubMeshOf(c.LayerMesh, Math.Max(0, c.Sub));
                        string at = "-";
                        try
                        {
                            var ids = Managed(c.LayerMesh.GetIndices(c.Sub));
                            int o = c.IndexAt - d.start;
                            var pcs = PiecesOf(c.LayerMesh);
                            if (o >= 0 && o + 2 < ids.Length && pcs.Comp != null) at = $"{pcs.Comp[ids[o]]}/{pcs.Comp[ids[o + 1]]}/{pcs.Comp[ids[o + 2]]}";
                        }
                        catch (Exception ex) { at = ex.GetType().Name; }
                        MelonLoader.MelonLogger.Msg($"[OpenWorld] cropwatch f{_frame} piece {c.Piece} sub {c.Sub} range {d.start}+{d.count} at {c.IndexAt} holds {at} subs {lm.Length} mat {(cm != null ? cm.Pointer.ToInt64() % 100000 : 0)} q {(cm != null ? cm.renderQueue : -1)}");
                    }
                    if (c.Tall) FadeBehind(c, player);
                }
                catch (Exception ex)
                {
                    CropFailures++;
                    LastCropError = ex.GetType().Name + ": " + ex.Message;
                }
            }
        }

        /// <summary>
        /// The character stands behind a whole tall piece when the piece covers it on screen and its feet are above
        /// the piece's base (farther back): the piece eases to translucent, and back when the character comes out.
        /// </summary>
        private static void FadeBehind(Crop c, Vector3? player)
        {
            if (_behindAlpha >= 0.999f && c.Alpha >= 0.999f) return;
            float want = 1f;
            if (player.HasValue && Alive(c.Rend))
            {
                var b = BoundsOf(c.Rend); var p = player.Value;
                // Its feet farther back than the piece's base, and the piece's own triangles over its body: the box
                // alone is mostly empty around a roof or a crown, and faded houses the character only stood near.
                // Bounds.min and max are calls through the bridge: the box from its fields.
                var bc = b.m_Center; var be = b.m_Extents;
                if (p.x > bc.x - be.x && p.x < bc.x + be.x && p.y > bc.y - be.y + 20f && p.y < bc.y + be.y
                    && (Covers(c, new Vector3(p.x, p.y + 35f, p.z)) || Covers(c, new Vector3(p.x, p.y + 75f, p.z))))
                    want = _behindAlpha;
            }
            if (Math.Abs(want - c.Alpha) < 0.005f) return;
            c.Alpha = Mathf.MoveTowards(c.Alpha, want, Time.unscaledDeltaTime * 3f);
            if (c.Base == null || c.Mesh == null) return;
            var cols = new Color[c.Base.Length];
            for (int k = 0; k < cols.Length; k++) { var col = c.Base[k]; col.a *= c.Alpha; cols[k] = col; }
            c.Mesh.colors = cols;
        }

        /// <summary>Console "behind": the whole tall pieces near the character, whether they cover it, their alpha.</summary>
        internal static string Behind()
        {
            var sb = new StringBuilder();
            Vector3? player = null;
            try { var pl = Player(); if (pl != null) player = pl.position; } catch { }
            sb.AppendLine($"player {(player.HasValue ? V(player.Value) : "none")}; tall copies {Crops.Count(c => c.Tall)}");
            foreach (var c in Crops.Where(c => c.Tall && c.Rend != null))
            {
                var b = c.Rend.bounds;
                if (player.HasValue && (player.Value - b.center).magnitude > 900f) continue;
                bool cov = player.HasValue && (Covers(c, player.Value + new Vector3(0, 35f, 0)) || Covers(c, player.Value + new Vector3(0, 75f, 0)));
                sb.AppendLine($"  box {V(b.min)}..{V(b.max)} on {c.Go.activeSelf} covers {cov} alpha {c.Alpha:0.00}");
            }
            return sb.ToString();
        }

        private static bool Covers(Crop c, Vector3 world)
        {
            try
            {
                if (c.Verts == null) { c.Verts = c.Mesh.vertices; c.Tris = c.Mesh.GetIndices(0); }
                var q = c.Go.transform.InverseTransformPoint(world);
                var v = c.Verts; var t = c.Tris;
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    Vector2 a = v[t[k]], b = v[t[k + 1]], d = v[t[k + 2]];
                    float s1 = (b.x - a.x) * (q.y - a.y) - (b.y - a.y) * (q.x - a.x);
                    float s2 = (d.x - b.x) * (q.y - b.y) - (d.y - b.y) * (q.x - b.x);
                    float s3 = (a.x - d.x) * (q.y - d.y) - (a.y - d.y) * (q.x - d.x);
                    if ((s1 >= 0 && s2 >= 0 && s3 >= 0) || (s1 <= 0 && s2 <= 0 && s3 <= 0)) return true;
                }
            }
            catch { }
            return false;
        }

        private static void ClearCrops()
        {
            foreach (var c in Crops)
            {
                if (c.Go != null) UnityEngine.Object.Destroy(c.Go);
                if (c.Mesh != null) UnityEngine.Object.Destroy(c.Mesh);
            }
            Crops.Clear();
        }

        internal static void SetCropTall(bool on)
        {
            _cropTall = on;
            ClearCrops();               // made again with the settings of now
            _culledSignature = 0;       // the cull runs again
            MelonLogger.Msg($"[OpenWorld] tall pieces {(on ? "end at their map" : "whole")}");
            SavePreferences();
        }

        /// <summary>tall [0|1] [rise] [fadeBelow] [fadeAbove]: the rule's settings, then the pieces it cut at the last cull.</summary>
        /// <summary>crops: every cut copy with its layer, slot and material, and what its layer holds on that slot now.</summary>
        internal static void CropList(StringBuilder sb)
        {
            try
            {
                var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
                if (cam != null)
                    sb.AppendLine($"camera at z {cam.transform.position.z:0.###} forward {cam.transform.forward} sort {cam.transparencySortMode} axis {cam.transparencySortAxis}; " +
                                  $"settings sort {GraphicsSettings.transparencySortMode} axis {GraphicsSettings.transparencySortAxis}; pipeline {(GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.GetIl2CppType().Name : "built-in")}");
            }
            catch (Exception ex) { sb.AppendLine("camera: " + ex.Message); }
            var live = LiveLayer();
            sb.AppendLine($"frame {_frame}: {Crops.Count} copies; materials followed {CropMaterialsFollowed}, set right after the client's order {CropsAfterOrderFixed} (running {!_liveInTick}); live layer {live.ToInt64():X}");
            foreach (var c in Crops)
            {
                try
                {
                    if (!Alive(c.Go) || !Alive(c.Layer)) { sb.AppendLine($"  piece {c.Piece}: gone"); continue; }
                    string root = c.Layer.transform.parent != null ? c.Layer.transform.parent.name : "-";
                    var mats = c.Layer.sharedMaterials;
                    int sub = SlotHolding(c.LayerMesh, c.IndexAt, c.Sub);
                    var now = sub >= 0 && sub < mats.Length ? mats[sub] : null;
                    var b = c.Rend.bounds;
                    sb.AppendLine($"  piece {c.Piece} of {root}/{c.Layer.gameObject.name} tall {c.Tall} above {c.Above} on {c.Go.activeSelf} live {c.Layer.Pointer == live} " +
                                  $"slot kept {c.Sub} now {sub} of {mats.Length}; copy draws {(c.Mat != null ? c.Mat.Pointer.ToInt64().ToString("X") + " q " + c.Mat.renderQueue : "-")}; " +
                                  $"layer holds {(now != null ? now.Pointer.ToInt64().ToString("X") + " q " + now.renderQueue : "-")}; x {b.min.x:0}..{b.max.x:0} y {b.min.y:0}..{b.max.y:0} z {c.Go.transform.position.z:0.#####} index {c.IndexAt}");
                }
                catch (Exception ex) { sb.AppendLine($"  piece {c.Piece}: {ex.GetType().Name}"); }
            }
        }

        internal static void Tall(string[] a, StringBuilder sb)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            _tallNotesWanted = true;
            if (a.Length > 1) SetCropTall(a[1] == "1");
            if (a.Length > 2) _tallRise = float.Parse(a[2], inv);
            if (a.Length > 3) _fadeBelow = float.Parse(a[3], inv);
            if (a.Length > 4) _fadeAbove = float.Parse(a[4], inv);
            var main = Main();
            if (a.Length > 1 && main != null && _mode != 0) { Cull(main, null); Scenery(main); }
            sb.AppendLine($"crop {_cropTall} rise {_tallRise} fade -{_fadeBelow} +{_fadeAbove}; copies {Crops.Count} failures {CropFailures} {LastCropError}");
            sb.AppendLine($"solidity measured on a mesh whose ranges had moved: {AlphaMovedReads} times, {AlphaMovedPieces} pieces in another range; " +
                          $"layers ruled before their pictures were read {AlphaWaits}; frames a loaded map waited for them {PlacesHeld}; " +
                          $"maps shown a frame later for their rules {ShowsHeld} (forced {ShowsForced}), ghosts swapped for their map in one frame {GhostSwaps}; pictures' solidity kept {AlphaOf.Count} ({_alphaBytes >> 20} MB), let go {AlphaEvicted}, asked {AlphaReadsAsked}");
            foreach (var note in TallNotes) sb.AppendLine(note);
        }
    }
}
