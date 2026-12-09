using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Only what can be seen. The maps loaded are those the chosen zoom shows around the player, plus the strip the
    /// walk is heading into and the map a click aims at; a map that stays out of that, with a margin, for a few
    /// seconds is dropped. The server is asked for the live actors of the maps on screen only, and told to stop
    /// sending a map's when it leaves the screen (with a wider margin, so a map at the edge does not flicker).
    /// </summary>
    public partial class OpenWorldMod
    {
        private static bool _byView = true;
        private static float _loadMargin = 250f, _keepMargin = 500f, _actorMargin = 150f, _actorKeep = 450f, _aheadSeconds = 1.5f;
        private static int _dropAfter = 300, _mostMaps = 30;
        private static float _aspect = 16f / 9f;
        private static Vector2 _camAt;
        private static readonly Dictionary<long, int> UnneededSince = new Dictionary<long, int>();
        public static int DroppedByView, ViewsEnded;

        /// <summary>The cells a view of half height halfH around c touches, grown by margin on every side.</summary>
        private static List<(int x, int y)> CellsIn(Vector2 c, float halfH, float margin)
        {
            float halfW = halfH * _aspect;
            var a = CellAt(c.x - halfW - margin, c.y - halfH - margin);
            var b = CellAt(c.x + halfW + margin, c.y + halfH + margin);
            var cells = new List<(int, int)>();
            for (int x = a.x; x <= b.x; x++)
                for (int y = a.y; y <= b.y; y++)
                    cells.Add((x, y));
            return cells;
        }

        /// <summary>The cells to have drawn, nearest first: the chosen zoom's view, where the walk goes, the click.</summary>
        private static List<(int x, int y)> NeededCells(float margin)
        {
            var set = new HashSet<(int, int)>(CellsIn(_lastPlayer, _zoom, margin));
            if (_loadAhead && Vec.Sq(_heading) > 40f * 40f)
                foreach (var c in CellsIn(Vec.Add(_lastPlayer, Vec.Mul(_heading, _aheadSeconds)), _zoom, margin)) set.Add(c);
            if (_goal.HasValue) set.Add(CellAt(_goal.Value.x, _goal.Value.y));
            set.Remove((0, 0));
            var p = _lastPlayer;
            return set.OrderBy(c => Vec.Sq(new Vector2(c.Item1 * MapW, c.Item2 * MapH), p)).Take(_mostMaps).ToList();
        }

        /// <summary>Drawn or awaited maps out of sight for a while are dropped.</summary>
        private static void PruneByView()
        {
            if (!_byView || _handoffId != 0) return;
            var keep = new HashSet<(int, int)>(NeededCells(_keepMargin));
            foreach (var (mapId, off) in Wanted.ToList())
            {
                if (mapId == _centerId || mapId == _loadingId) continue;
                if (keep.Contains(CellOf(off))) { UnneededSince.Remove(mapId); continue; }
                if (!UnneededSince.TryGetValue(mapId, out int since)) { UnneededSince[mapId] = _frame; continue; }
                if (_frame < since + _dropAfter) continue;
                UnneededSince.Remove(mapId);
                if (ByMap.ContainsKey(mapId)) DestroyExtra(mapId);
                else
                {
                    Wanted.Remove(mapId);
                    var rest = Pending.Where(i => i != mapId).ToList();
                    Pending.Clear();
                    foreach (var i in rest) Pending.Enqueue(i);
                }
                DroppedByView++;
            }
        }

        /// <summary>The live actors of the maps on screen: asked when a map comes into view, ended when it leaves.</summary>
        private static void ViewByScreen(MapRenderer main)
        {
            var near = new HashSet<(int, int)>(CellsIn(_camAt, _zoomNow, _actorMargin));
            var wide = new HashSet<(int, int)>(CellsIn(_camAt, _zoomNow, _actorKeep));
            // One map asked at a time, the nearest first: the game builds every actor of an answer in one frame,
            // and all the neighbours' answers together stopped it for a quarter of a second after each map change.
            long next = 0; float nearest = float.MaxValue;
            foreach (var (mapId, r) in ByMap.ToList())
            {
                if (r == null || !Placed.Contains(r.Pointer) || mapId == main.dfkf || mapId == _handoffId || !Wanted.TryGetValue(mapId, out var off)) continue;
                var cell = CellOf(off);
                if (near.Contains(cell))
                {
                    if (Viewed.Contains(mapId)) continue;
                    float d = Vec.Sq(new Vector2(cell.Item1 * MapW, cell.Item2 * MapH), new Vector2(_camAt.x, _camAt.y));
                    if (d < nearest) { nearest = d; next = mapId; }
                }
                else if (!wide.Contains(cell) && Viewed.Contains(mapId)) { EndView(mapId); ViewsEnded++; }
            }
            if (next != 0 && Viewed.Add(next)) Ask(main, next);
        }

        /// <summary>Console "view [0|1] [loadMargin keepMargin actorMargin actorKeep dropAfter mostMaps]".</summary>
        internal static void ViewCommand(string[] a, StringBuilder sb)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (a.Length > 1) _byView = a[1] == "1";
            if (a.Length > 2) _loadMargin = float.Parse(a[2], inv);
            if (a.Length > 3) _keepMargin = float.Parse(a[3], inv);
            if (a.Length > 4) _actorMargin = float.Parse(a[4], inv);
            if (a.Length > 5) _actorKeep = float.Parse(a[5], inv);
            if (a.Length > 6) _dropAfter = int.Parse(a[6]);
            if (a.Length > 7) _mostMaps = int.Parse(a[7]);
            var placed = ByMap.Count(kv => kv.Value != null && Placed.Contains(kv.Value.Pointer));
            var mainNow = Main();
            if (mainNow != null) sb.AppendLine($"centre {mainNow.dfkf} instance {IsInstanceMap(mainNow.dfkf)} (centres drawn alone {InstanceCentres})");
            sb.AppendLine($"by view {_byView}; zoom chosen {_zoom:0} now {_zoomNow:0} aspect {_aspect:0.00}; needed cells {NeededCells(_loadMargin).Count}; " +
                          $"wanted {Wanted.Count} drawn {placed} pending {Pending.Count}; actors asked for {Viewed.Count} maps; " +
                          $"dropped by view {DroppedByView}, views ended {ViewsEnded}, asks {ActorAsks}; margins load {_loadMargin} keep {_keepMargin} " +
                          $"actors {_actorMargin}/{_actorKeep}; drop after {_dropAfter} frames; at most {_mostMaps} maps");
            string Cells(IEnumerable<(int x, int y)> cs) => string.Join(" ", cs.Select(c => $"{c.x},{c.y}"));
            sb.AppendLine($"camera {_camAt} player {_lastPlayer} heading {_heading}; load cells {Cells(NeededCells(_loadMargin))}; keep cells {Cells(NeededCells(_keepMargin))}");
            sb.AppendLine($"actor cells {Cells(CellsIn(_camAt, _zoomNow, _actorMargin))}; actor keep {Cells(CellsIn(_camAt, _zoomNow, _actorKeep))}; " +
                          $"drawn {Cells(Wanted.Values.Select(CellOf))}; viewed {Cells(Viewed.Where(Wanted.ContainsKey).Select(m => CellOf(Wanted[m])))}");
        }
    }
}
