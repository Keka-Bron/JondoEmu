using System;
using System.Collections.Generic;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Every Unity object the mod gets back from the game (GetChild, a field of a MapRenderer, .transform, .name)
    /// is a new wrapper with a GC handle in the game's heap, and the game's collector stops the whole frame for
    /// 100-250 ms when that heap fills. The paths that run each frame keep what they read instead: a transform's
    /// children until its child count (or its last child) changes, and an object's name once.
    /// </summary>
    public partial class OpenWorldMod
    {
        private sealed class Kids
        {
            public int Count = -1, Checked;
            public IntPtr Last;
            public Transform[] T = Array.Empty<Transform>();
        }
        private static readonly Dictionary<IntPtr, Kids> KidsOf = new Dictionary<IntPtr, Kids>();
        private static readonly Dictionary<IntPtr, string> NameOf = new Dictionary<IntPtr, string>();
        public static int KidsRead;
        private static readonly Dictionary<string, int> PatchCalls = new Dictionary<string, int>();

        /// <summary>The children of t as read last, read again when their count changed, when watchLast and the
        /// last child is another one, or every refresh frames (0: only on those changes).</summary>
        private static Transform[] ChildrenOf(Transform t, int refresh = 0, bool watchLast = false)
        {
            var ptr = t.Pointer;
            int n = ChildCountOf(t);
            if (!KidsOf.TryGetValue(ptr, out var k))
            {
                if (KidsOf.Count > 16384) KidsOf.Clear();
                KidsOf[ptr] = k = new Kids();
            }
            bool again = k.Count != n || (refresh > 0 && _frame - k.Checked >= refresh);
            if (!again && watchLast && n > 0)
            {
                var last = t.GetChild(n - 1);
                again = last.Pointer != k.Last;
            }
            if (!again) return k.T;
            if (k.T.Length != n) k.T = new Transform[n];
            for (int i = 0; i < n; i++) k.T[i] = t.GetChild(i);
            k.Count = n; k.Checked = _frame; k.Last = n > 0 ? k.T[n - 1].Pointer : IntPtr.Zero;
            KidsRead++;
            return k.T;
        }

        /// <summary>
        /// The children of t changed hands: read them again at the next look. Their count alone does not tell (the
        /// sprites of a map left for the second time took the place of as many that went in the same frames, and
        /// the new ones were neither placed nor ordered: a door went out of sight as the player stepped off its map).
        /// </summary>
        private static void ForgetChildren(Transform t)
        {
            if (t == null) return;
            KidsOf.Remove(t.Pointer);
            Containers.Remove(t.Pointer);
        }

        private static string NameCached(UnityEngine.Object o)
        {
            if (NameOf.TryGetValue(o.Pointer, out var s)) return s;
            if (NameOf.Count > 16384) NameOf.Clear();
            return NameOf[o.Pointer] = o.name;
        }

        // A map's roots (its decor and its objects), read once per renderer and again now and then.
        private static readonly Dictionary<IntPtr, (int at, Transform a, Transform b)> MapRootsOf = new Dictionary<IntPtr, (int, Transform, Transform)>();
        private static (Transform a, Transform b) MapRoots(MapRenderer r)
        {
            if (MapRootsOf.TryGetValue(r.Pointer, out var x) && _frame - x.at < 30 && Alive(x.a)) return (x.a, x.b);
            if (MapRootsOf.Count > 512) MapRootsOf.Clear();
            var ga = r.dfkh; var gb = r.dfkn;
            var e = (_frame, ga != null ? ga.transform : null, gb != null ? gb.transform : null);
            MapRootsOf[r.Pointer] = e;
            return (e.Item2, e.Item3);
        }
    }
}
