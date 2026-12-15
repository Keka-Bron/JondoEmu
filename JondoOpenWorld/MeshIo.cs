using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Vertices and texture coordinates go to a mesh through an array of the game's that is kept per mesh and
    /// filled in place: handing Unity a managed array made a new one in the game's heap each time (a quarter of a
    /// megabyte for a layer), dozens per cull and per map change, and the game's collector stopped the frame.
    /// The array kept also says what the mesh holds now, so a shift is made in it without reading the mesh back.
    /// </summary>
    public partial class OpenWorldMod
    {
        private sealed class MeshBuffers
        {
            public Il2CppStructArray<Vector3> Verts;
            public Il2CppStructArray<Vector2> Uv;
            public bool VertsCurrent;       // the mesh holds exactly Verts (written from it last)
            public int Id;                  // the mesh's instance id: another mesh may come at a freed address
        }
        private static readonly Dictionary<IntPtr, MeshBuffers> Buffers = new Dictionary<IntPtr, MeshBuffers>();
        public static int BufferWrites, BufferShifts;
        public static long ShiftedVerts;
        private static int _shiftsAtPerf, _writesAtPerf;
        private static long _vertsAtPerf;
        private const UnityEngine.Rendering.MeshUpdateFlags ShiftFlags =
            UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds | UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices;

        private static IntPtr DataOf(Il2CppArrayBase a) => a.Pointer + 4 * IntPtr.Size;     // past the array's header

        /// <summary>
        /// A game array as a managed one, copied as one block. The interop's own conversion reads it element by
        /// element, each read asking the game for the array's length (some 100 ns an element: 11 ms for the
        /// indices of a big layer, in the frame a neighbour was first read).
        /// </summary>
        internal static unsafe T[] Managed<T>(Il2CppStructArray<T> a) where T : unmanaged
        {
            if (ReferenceEquals(a, null) || a.Pointer == IntPtr.Zero) return null;
            int n = a.Length;
            var r = new T[n];
            if (n > 0) { long bytes = (long)n * sizeof(T); fixed (T* dst = r) Buffer.MemoryCopy((void*)DataOf(a), dst, bytes, bytes); }
            return r;
        }

        private static MeshBuffers BuffersOf(Mesh mesh)
        {
            int id = mesh.GetInstanceID();
            if (Buffers.TryGetValue(mesh.Pointer, out var b) && b.Id == id) return b;
            if (Buffers.Count > 4096) Buffers.Clear();
            return Buffers[mesh.Pointer] = new MeshBuffers { Id = id };
        }

        private static unsafe void SetVertices(Mesh mesh, Vector3[] v)
        {
            var b = BuffersOf(mesh);
            if (b.Verts == null || b.Verts.Length != v.Length) b.Verts = new Il2CppStructArray<Vector3>(v.Length);
            long bytes = (long)v.Length * sizeof(Vector3);
            fixed (Vector3* src = v) Buffer.MemoryCopy(src, (void*)DataOf(b.Verts), bytes, bytes);
            mesh.vertices = b.Verts;
            b.VertsCurrent = true;
            BufferWrites++;
        }

        private static unsafe void SetUv(Mesh mesh, Vector2[] uv)
        {
            var b = BuffersOf(mesh);
            if (b.Uv == null || b.Uv.Length != uv.Length) b.Uv = new Il2CppStructArray<Vector2>(uv.Length);
            long bytes = (long)uv.Length * sizeof(Vector2);
            fixed (Vector2* src = uv) Buffer.MemoryCopy(src, (void*)DataOf(b.Uv), bytes, bytes);
            mesh.uv = b.Uv;
        }

        // Scratch arrays of an exact length, lent for one piece of work and given back: a layer's vertices copied
        // for each cull write or depth reading were a new array each time (a quarter of a megabyte for a big
        // layer), on the large object heap, and every few dozen of them a full collection of the mod's heap
        // stopped a frame. One array is kept per length; a second one lent of the same length is a new one.
        private static readonly Dictionary<int, Vector3[]> ScratchV3 = new Dictionary<int, Vector3[]>();
        private static readonly Dictionary<int, Vector2[]> ScratchV2 = new Dictionary<int, Vector2[]>();
        public static int ScratchLent, ScratchMade;
        private static T[] Lend<T>(Dictionary<int, T[]> pool, int n)
        {
            ScratchLent++;
            if (pool.Remove(n, out var a)) return a;
            ScratchMade++;
            return new T[n];
        }
        private static void GiveBack<T>(Dictionary<int, T[]> pool, T[] a)
        {
            if (a == null) return;
            if (pool.Count >= 512) pool.Clear();
            pool[a.Length] = a;
        }
        private static T[] LentCopy<T>(Dictionary<int, T[]> pool, T[] from)
        {
            if (from == null) return null;
            var a = Lend(pool, from.Length);
            Array.Copy(from, a, from.Length);
            return a;
        }

        /// <summary>The mesh's vertices now, in a lent array: give it back to ScratchV3 when done.</summary>
        private static unsafe Vector3[] GetVerticesLent(Mesh mesh)
        {
            if (Buffers.TryGetValue(mesh.Pointer, out var b) && b.VertsCurrent && b.Verts != null && b.Id == mesh.GetInstanceID() && b.Verts.Length == mesh.vertexCount)
            {
                var v = Lend(ScratchV3, b.Verts.Length);
                long bytes = (long)v.Length * sizeof(Vector3);
                fixed (Vector3* dst = v) Buffer.MemoryCopy((void*)DataOf(b.Verts), dst, bytes, bytes);
                return v;
            }
            return Managed(mesh.vertices);
        }

        /// <summary>The mesh's vertices now: from the kept array when the mesh was last written from it.</summary>
        private static unsafe Vector3[] GetVertices(Mesh mesh)
        {
            if (Buffers.TryGetValue(mesh.Pointer, out var b) && b.VertsCurrent && b.Verts != null && b.Id == mesh.GetInstanceID() && b.Verts.Length == mesh.vertexCount)
            {
                var v = new Vector3[b.Verts.Length];
                long bytes = (long)v.Length * sizeof(Vector3);
                fixed (Vector3* dst = v) Buffer.MemoryCopy((void*)DataOf(b.Verts), dst, bytes, bytes);
                return v;
            }
            return Managed(mesh.vertices);
        }

        /// <summary>Moves every vertex of the mesh by delta: in the kept array when it is current, else read once.</summary>
        private static unsafe void ShiftVertices(Mesh mesh, Vector3 delta)
        {
            if (Buffers.TryGetValue(mesh.Pointer, out var b) && b.VertsCurrent && b.Verts != null && b.Id == mesh.GetInstanceID() && b.Verts.Length == mesh.vertexCount)
            {
                var p = (Vector3*)DataOf(b.Verts);
                float dx = delta.x, dy = delta.y, dz = delta.z;
                // The length read once: each read of it goes through the bridge (14 ns a vertex, 9 ms a map change).
                int n = b.Verts.Length;
                for (int i = 0; i < n; i++) { p[i].x += dx; p[i].y += dy; p[i].z += dz; }
                ShiftedVerts += n;
                // The triangles do not change and the bounds are moved by the caller: Unity checks and measures nothing.
                mesh.SetVertices(b.Verts, 0, n, ShiftFlags);
                BufferShifts++;
                return;
            }
            var v = Managed(mesh.vertices);
            Add(v, delta);
            SetVertices(mesh, v);
        }
    }
}
