using System;
using System.Collections.Generic;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// At a map change the client forgets every actor of the map it leaves (its reset destroys them), and the mod
    /// asks the server for that map again as a neighbour once the new one has settled: for a third of a second or
    /// more the map just left stood empty, its guards, monsters and players gone and back. At the request a copy of
    /// each actor is taken as it stands (its meshes and materials of that frame, as for the player's own character,
    /// Slide.cs); the copies show when the client's reset has run and go when the server's actors of that map come.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _actorStands = true;
        private static GameObject _standsRoot;
        private static readonly List<UnityEngine.Object> StandsOwned = new List<UnityEngine.Object>();
        private static readonly List<Renderer> StandsRends = new List<Renderer>();
        private static long _standsMap;
        private static int _standsFrame = -1000, _standsShownAt = -1;
        private static float _standsSince;
        public static int ActorStandsMade, ActorStandsShown, ActorStandsMet, ActorStandsTimedOut;
        public static string ActorStandsNote = "-";

        /// <summary>At the map change request: every actor of the current map but the player's, as it stands now.</summary>
        private static void ActorStandsSnapshot(long mapId)
        {
            ActorStandsClear();
            if (!_actorStands || _mode == 0 || mapId == 0 || !Alive(_entitiesRoot)) return;
            long t0 = Clock();
            try
            {
                var pl = Player();
                IntPtr player = Alive(pl) ? pl.Pointer : IntPtr.Zero;
                _standsRoot = new GameObject("OpenWorld actor stand-ins");
                _standsRoot.SetActive(false);
                var rootT = _standsRoot.transform;
                int actors = 0, parts = 0;
                var kids = ChildrenOf(_entitiesRoot);
                for (int i = 0; i < kids.Length; i++)
                {
                    var c = kids[i];
                    if (!Alive(c) || c.Pointer == player) continue;
                    var cgo = c.gameObject;
                    if (!cgo.activeInHierarchy || AliasMapOf(cgo.name) != 0) continue;
                    bool any = false;
                    foreach (var mr in c.GetComponentsInChildren<MeshRenderer>(false))
                    {
                        if (mr == null || !mr.enabled) continue;
                        var mf = mr.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null) continue;
                        var mesh = UnityEngine.Object.Instantiate(mf.sharedMesh);
                        StandsOwned.Add(mesh);
                        var src = (Material[])mr.sharedMaterials;
                        var mats = new Material[src.Length];
                        for (int k = 0; k < src.Length; k++)
                            if (src[k] != null) { mats[k] = new Material(src[k]); mats[k].renderQueue = src[k].renderQueue; StandsOwned.Add(mats[k]); }
                        var go = new GameObject("stand-in") { layer = mr.gameObject.layer };
                        var t = go.transform; var st = mr.transform;
                        t.SetParent(rootT, false);
                        t.position = st.position; t.rotation = st.rotation; t.localScale = st.lossyScale;
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var rend = go.AddComponent<MeshRenderer>();
                        rend.sharedMaterials = mats;
                        rend.sortingLayerID = mr.sortingLayerID;
                        rend.sortingOrder = mr.sortingOrder;
                        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        // The sprite shader reads the frame's place in its atlas from the renderer's property block.
                        if (mr.HasPropertyBlock())
                        {
                            var block = new MaterialPropertyBlock();
                            mr.GetPropertyBlock(block);
                            rend.SetPropertyBlock(block);
                        }
                        StandsRends.Add(rend);
                        parts++; any = true;
                    }
                    if (any) actors++;
                }
                _standsMap = mapId; _standsFrame = _frame; _standsShownAt = -1; _standsSince = Time.unscaledTime;
                ActorStandsMade += actors;
                ActorStandsNote = $"t{_frame}: {actors} actors of {mapId}, {parts} parts, {MsSince(t0):0.0} ms";
                if (_trace) TraceMain("actor stand-ins taken, " + ActorStandsNote);
                if (actors == 0) ActorStandsClear();
            }
            catch (Exception ex) { ActorStandsNote = "failed: " + ex.Message; ActorStandsClear(); }
            Spend("stands.take", t0);
        }

        /// <summary>Every frame: shown once the client's reset has taken the actors, gone when the server's come.</summary>
        private static void ActorStandsTick()
        {
            if (_standsRoot == null) return;
            if (_mode == 0 || Time.unscaledTime - _standsSince > 3f)
            {
                if (_standsShownAt >= 0) ActorStandsTimedOut++;
                if (_trace) TraceMain("actor stand-ins given up");
                ActorStandsClear(); return;
            }
            if (_standsShownAt < 0)
            {
                if (_mainResetFrame < _standsFrame) return;
                _standsRoot.SetActive(true); _standsShownAt = _frame; ActorStandsShown++;
                if (_trace) TraceMain("actor stand-ins shown");
                return;
            }
            foreach (var a in Aliased.Values)
                if (a.Map == _standsMap && a.Placed)
                {
                    ActorStandsMet++;
                    if (_trace) TraceMain($"actor stand-ins go, {_frame - _standsShownAt} frames shown: the map's actors came");
                    ActorStandsClear(); return;
                }
        }

        /// <summary>The world recentred: the copies go with their map, and take its row's sorting order.</summary>
        private static void ActorStandsShift(Vector3 shift)
        {
            if (_standsRoot == null) return;
            _standsRoot.transform.position -= shift;
            if (!_depthByRow || !Wanted.TryGetValue(_standsMap, out var off)) return;
            int order = -CellOf(off).y * 10;
            foreach (var rend in StandsRends) if (Alive(rend)) rend.sortingOrder = order;
        }

        private static void ActorStandsClear()
        {
            if (_standsRoot != null) UnityEngine.Object.Destroy(_standsRoot);
            foreach (var o in StandsOwned) if (o != null) UnityEngine.Object.Destroy(o);
            StandsOwned.Clear(); StandsRends.Clear();
            _standsRoot = null; _standsShownAt = -1; _standsMap = 0;
        }
    }
}
