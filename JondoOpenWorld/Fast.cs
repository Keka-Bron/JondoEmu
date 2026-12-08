using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Reads that run for many objects in every frame, straight through the engine's own internal calls. A
    /// call through the generated wrappers goes by il2cpp_runtime_invoke, which boxes every value it returns
    /// (32 bytes of the game's heap for a position, a count, even "x == null"); at thousands a frame the
    /// game's collector ran every few seconds and stopped the frame for 100-250 ms each time. The internal
    /// calls take the native object's address and write the value out. Where one cannot be found the wrapper
    /// is used as before.
    /// </summary>
    public partial class OpenWorldMod
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void V3Out(IntPtr self, out Vector3 v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int IntGet(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.U1)] private delegate bool BoolGet(IntPtr self);
        private static BoolGet _getEnabled, _getActiveSelf, _getActiveInHierarchy;

        private static V3Out _getPosition, _getLocalPosition;
        private static IntGet _getChildCount, _getSubMeshCount;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SubOut(IntPtr self, int index, out UnityEngine.Rendering.SubMeshDescriptor d);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BoundsOut(IntPtr self, out Bounds b);
        private static SubOut _getSubMesh;
        private static BoundsOut _getBounds;
        private static int _fastChecks;
        private static bool _fastSearched;
        internal static string FastNote = "not searched";

        private static T Resolve<T>(string name) where T : Delegate
        {
            try { return IL2CPP.ResolveICall<T>(name); } catch { return null; }
        }

        private static void FindFast()
        {
            if (_fastSearched) return;
            _fastSearched = true;
            _getPosition = Resolve<V3Out>("UnityEngine.Transform::get_position_Injected");
            _getLocalPosition = Resolve<V3Out>("UnityEngine.Transform::get_localPosition_Injected");
            _getChildCount = Resolve<IntGet>("UnityEngine.Transform::get_childCount_Injected");
            _getSubMeshCount = Resolve<IntGet>("UnityEngine.Mesh::get_subMeshCount_Injected");
            _getSubMesh = Resolve<SubOut>("UnityEngine.Mesh::GetSubMesh_Injected");
            _getBounds = Resolve<BoundsOut>("UnityEngine.Renderer::get_bounds_Injected");
            _getEnabled = Resolve<BoolGet>("UnityEngine.Renderer::get_enabled_Injected");
            _getActiveSelf = Resolve<BoolGet>("UnityEngine.GameObject::get_activeSelf_Injected");
            _getActiveInHierarchy = Resolve<BoolGet>("UnityEngine.GameObject::get_activeInHierarchy_Injected");
            FastNote = $"enabled {_getEnabled != null}, activeSelf {_getActiveSelf != null}, activeInHierarchy {_getActiveInHierarchy != null}, position {_getPosition != null}, localPosition {_getLocalPosition != null}, childCount {_getChildCount != null}, " +
                       $"subMeshCount {_getSubMeshCount != null}, subMesh {_getSubMesh != null}, bounds {_getBounds != null}";
        }

        /// <summary>The native object behind a wrapper (zero once it was destroyed): no call, no box.</summary>
        private static IntPtr Native(UnityEngine.Object o) => ReferenceEquals(o, null) ? IntPtr.Zero : o.m_CachedPtr;

        private static bool Alive(UnityEngine.Object o) => Native(o) != IntPtr.Zero;

        private static Vector3 PositionOf(Transform t)
        {
            FindFast();
            var p = Native(t);
            if (p == IntPtr.Zero) throw new NullReferenceException("destroyed");
            if (_getPosition == null) return t.position;
            _getPosition(p, out var v);
            return v;
        }

        private static Vector3 LocalPositionOf(Transform t)
        {
            FindFast();
            var p = Native(t);
            if (p == IntPtr.Zero) throw new NullReferenceException("destroyed");
            if (_getLocalPosition == null) return t.localPosition;
            _getLocalPosition(p, out var v);
            return v;
        }

        private static bool EnabledOf(Renderer r)
        {
            FindFast();
            var p = Native(r);
            if (p == IntPtr.Zero) throw new NullReferenceException("destroyed");
            return _getEnabled == null ? r.enabled : _getEnabled(p);
        }

        private static bool ActiveSelfOf(GameObject g)
        {
            FindFast();
            var p = Native(g);
            if (p == IntPtr.Zero) throw new NullReferenceException("destroyed");
            return _getActiveSelf == null ? g.activeSelf : _getActiveSelf(p);
        }

        private static bool ActiveInHierarchyOf(GameObject g)
        {
            FindFast();
            var p = Native(g);
            if (p == IntPtr.Zero) throw new NullReferenceException("destroyed");
            return _getActiveInHierarchy == null ? g.activeInHierarchy : _getActiveInHierarchy(p);
        }

        // The first answers of the newer readers are checked against the wrappers': one that disagrees is dropped.
        private static void FastCheck(bool same, string what, ref bool keep)
        {
            if (same) return;
            keep = false;
            MelonLoader.MelonLogger.Warning("[OpenWorld] fast " + what + " disagrees with the wrapper: not used");
            FastNote += "; " + what + " dropped";
        }

        private static int SubMeshCountOf(Mesh m)
        {
            FindFast();
            var p = Native(m);
            if (p == IntPtr.Zero) throw new NullReferenceException("destroyed");
            if (_getSubMeshCount == null) return m.subMeshCount;
            int n = _getSubMeshCount(p);
            if (_fastChecks < 60) { _fastChecks++; bool keep = true; FastCheck(n == m.subMeshCount, "subMeshCount", ref keep); if (!keep) { _getSubMeshCount = null; return m.subMeshCount; } }
            return n;
        }

        private static (int start, int count) SubMeshOf(Mesh m, int s)
        {
            FindFast();
            var p = Native(m);
            if (p == IntPtr.Zero) throw new NullReferenceException("destroyed");
            if (_getSubMesh == null) { var w = m.GetSubMesh(s); return (w.indexStart, w.indexCount); }
            _getSubMesh(p, s, out var d);
            if (_fastChecks < 60)
            {
                _fastChecks++;
                var w = m.GetSubMesh(s); bool keep = true;
                FastCheck(w.indexStart == d.indexStart && w.indexCount == d.indexCount, "subMesh", ref keep);
                if (!keep) { _getSubMesh = null; return (w.indexStart, w.indexCount); }
            }
            return (d.indexStart, d.indexCount);
        }

        private static Bounds BoundsOf(Renderer r)
        {
            FindFast();
            var p = Native(r);
            if (p == IntPtr.Zero) throw new NullReferenceException("destroyed");
            if (_getBounds == null) return r.bounds;
            _getBounds(p, out var b);
            if (_fastChecks < 60)
            {
                _fastChecks++;
                var w = r.bounds; bool keep = true;
                FastCheck((w.center - b.center).sqrMagnitude < 0.01f && (w.extents - b.extents).sqrMagnitude < 0.01f, "bounds", ref keep);
                if (!keep) { _getBounds = null; return w; }
            }
            return b;
        }

        private static int ChildCountOf(Transform t)
        {
            FindFast();
            var p = Native(t);
            if (p == IntPtr.Zero) throw new NullReferenceException("destroyed");
            return _getChildCount == null ? t.childCount : _getChildCount(p);
        }
    }
}
