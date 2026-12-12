using System;
using System.Collections.Generic;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// The stand-in's walk. The client draws a character's pose by rewriting the same mesh every few frames (a walk
    /// cycle is about ten poses in 0.9 s), so a copy of one pose glided, feet still, for the third of a second the
    /// character is missing at a map change. While the mod walks the character to a border, each new pose is kept (a
    /// copy of the mesh, 24 per part at most); the stand-in then goes on through the cycle from the pose it was
    /// taken in, each pose lasting as long as it did a cycle earlier.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _standWalks = true;
        private const int PoseRing = 24;

        private sealed class Pose
        {
            public Mesh Mesh;
            public float At;
            public int Verts;
            public Vector3 Centre, Size;
            public bool Same(Pose o) => o.Verts == Verts && (o.Centre - Centre).sqrMagnitude < 1e-6f && (o.Size - Size).sqrMagnitude < 1e-6f;
        }

        private sealed class PosePlay
        {
            public MeshFilter Filter;
            public List<Pose> Cycle;      // the poses after the current one, the current one last
            public float[] Lasts;
            public int Index = -1;        // -1: still on the pose the copy was taken in
            public float Next;
        }

        private static readonly Dictionary<IntPtr, List<Pose>> Poses = new Dictionary<IntPtr, List<Pose>>();
        private static readonly List<PosePlay> StandPlays = new List<PosePlay>();
        private static readonly HashSet<IntPtr> PoseSeen = new HashSet<IntPtr>();
        public static int PosesKept, StandInsWalked, StandPosesShown;

        /// <summary>Every frame of a walk to a border: keeps the character's pose when it changed.</summary>
        private static void PoseRecord(Transform pl)
        {
            if (!_standWalks) return;
            float now = Time.unscaledTime;
            PoseSeen.Clear();
            foreach (var mr in pl.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (mr == null || !mr.enabled || mr.forceRenderingOff) continue;
                var mf = mr.GetComponent<MeshFilter>();
                var sm = mf != null ? mf.sharedMesh : null;
                if (sm == null || sm.vertexCount == 0) continue;
                PoseSeen.Add(mr.Pointer);
                var b = sm.bounds;
                var pose = new Pose { At = now, Verts = sm.vertexCount, Centre = b.center, Size = b.size };
                if (!Poses.TryGetValue(mr.Pointer, out var ring)) { ring = new List<Pose>(); Poses[mr.Pointer] = ring; }
                if (ring.Count > 0 && ring[ring.Count - 1].Same(pose)) continue;
                if (ring.Count >= PoseRing) { UnityEngine.Object.Destroy(ring[0].Mesh); ring.RemoveAt(0); }
                pose.Mesh = UnityEngine.Object.Instantiate(sm);
                ring.Add(pose);
                PosesKept++;
            }
            // A character made again (a map change, a refused hop) leaves its parts' poses behind.
            if (Poses.Count > PoseSeen.Count)
                foreach (var key in new List<IntPtr>(Poses.Keys))
                    if (!PoseSeen.Contains(key)) { foreach (var p in Poses[key]) UnityEngine.Object.Destroy(p.Mesh); Poses.Remove(key); }
        }

        /// <summary>
        /// For a part of the copy: the last whole walk cycle among its kept poses, the copy put back on the cycle's last
        /// pose. The client stops the character on the border cell before it asks the change, and its last poses are
        /// then the stop's, not the walk's: the cycle is the most recent run of at least six poses that comes back to
        /// where it began (two poses in a row alike, a single vertex count repeats within a cycle). None when the walk
        /// to the border was shorter than a cycle, or the part does not change.
        /// </summary>
        private static void PosePlayFor(MeshRenderer source, MeshFilter copy)
        {
            if (!_standWalks || !Poses.TryGetValue(source.Pointer, out var ring) || ring.Count < 7) return;
            int last = ring.Count - 1;
            for (int k = last; k >= Math.Max(6, last - 10); k--)
                for (int j = k - 6; j >= 0; j--)
                {
                    if (!ring[j].Same(ring[k]) || (j > 0 && !ring[j - 1].Same(ring[k - 1]))) continue;
                    var cycle = ring.GetRange(j + 1, k - j);
                    var lasts = new float[cycle.Count];
                    for (int c = 0; c < cycle.Count - 1; c++) lasts[c] = ring[j + 2 + c].At - ring[j + 1 + c].At;
                    lasts[cycle.Count - 1] = ring[j + 1].At - ring[j].At;
                    float next;
                    if (k == last) next = ring[k].At + lasts[cycle.Count - 1];      // still walking: the pose goes on
                    else { copy.sharedMesh = ring[k].Mesh; next = Time.unscaledTime + lasts[cycle.Count - 1]; }
                    StandPlays.Add(new PosePlay { Filter = copy, Cycle = cycle, Lasts = lasts, Next = next });
                    return;
                }
        }

        /// <summary>Every frame the stand-in holds: its parts go on to their next poses when due.</summary>
        private static void StandInWalkTick()
        {
            if (StandPlays.Count == 0) return;
            float now = Time.unscaledTime;
            foreach (var play in StandPlays)
            {
                if (play.Filter == null) continue;
                int guard = 0;
                while (now >= play.Next && guard++ < 4)
                {
                    play.Index = (play.Index + 1) % play.Cycle.Count;
                    var mesh = play.Cycle[play.Index].Mesh;
                    if (mesh != null) { play.Filter.sharedMesh = mesh; StandPosesShown++; }
                    play.Next += Math.Max(0.02f, play.Lasts[play.Index]);
                }
                if (now >= play.Next) play.Next = now + Math.Max(0.02f, play.Lasts[play.Index]);
            }
        }

        /// <summary>For the trace: each part's kept poses (vertex counts), oldest first.</summary>
        private static string PosesNote()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in Poses)
            {
                sb.Append(" [");
                foreach (var p in kv.Value) sb.Append(p.Verts).Append(' ');
                sb.Append(']');
            }
            return sb.Length == 0 ? " none" : sb.ToString();
        }

        private static void PosesClear()
        {
            StandPlays.Clear();
            foreach (var ring in Poses.Values) foreach (var p in ring) if (p.Mesh != null) UnityEngine.Object.Destroy(p.Mesh);
            Poses.Clear();
        }
    }
}
